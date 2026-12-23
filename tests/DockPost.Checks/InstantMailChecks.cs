using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using DockPost.Engine;
using DockPost.Mail;

namespace DockPost.Checks
{
    /// <summary>
    /// Ricevi la posta appena arriva: un server IMAP finto sul computer, con o senza IDLE, che può far "arrivare"
    /// messaggi e chiudere le connessioni. Si prova la sorveglianza della Posta in arrivo e il suo uso nella sessione.
    /// </summary>
    internal static class InstantMailChecks
    {
        /// <summary>Server IMAP minimo: accesso, LIST, SELECT/EXAMINE, IDLE e NOOP che segnalano i messaggi nuovi.</summary>
        internal sealed class FakeImap : IDisposable
        {
            private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
            private readonly List<TcpClient> _open = new();
            private readonly bool _idle;
            public int Count = 1;
            public int Connections;
            /// <summary>True: SEARCH e FETCH rispondono con messaggi finti (UID da 1 a <see cref="Count"/>).</summary>
            public bool Mailbox;
            public readonly List<string> Commands = new();
            /// <summary>Il server sa eliminare per numero (UID EXPUNGE).</summary>
            public bool UidPlus;
            /// <summary>Rifiuta l'accesso con questa risposta.</summary>
            public string? Refuse;
            /// <summary>A questo UID c'è un messaggio diverso da prima.</summary>
            public int Changed;
            /// <summary>Messaggio segnato per l'eliminazione da un altro programma.</summary>
            public int MarkedByOthers { set { lock (_deleted) _deleted.Add(value); } }
            private readonly HashSet<int> _deleted = new();
            /// <summary>I messaggi eliminati per sempre.</summary>
            public readonly HashSet<int> Gone = new();

            public FakeImap(bool idle)
            {
                _idle = idle;
                _listener.Start();
                _ = Task.Run(async () =>
                {
                    try
                    {
                        while (true)
                        {
                            var c = await _listener.AcceptTcpClientAsync();
                            lock (_open) _open.Add(c);
                            int n = Interlocked.Increment(ref Connections);
                            _ = Task.Run(() => Serve(c, n));
                        }
                    }
                    catch { /* fine prova */ }
                });
            }

            public int Port => ((IPEndPoint)_listener.LocalEndpoint).Port;
            private string Caps => "IMAP4rev1" + (_idle ? " IDLE" : "") + (UidPlus ? " UIDPLUS" : "");

            public bool Saw(Func<string, bool> test) { lock (Commands) return Commands.Any(test); }

            public void DropAll()
            {
                lock (_open) { foreach (var c in _open) try { c.Close(); } catch { } _open.Clear(); }
            }

            private async Task Serve(TcpClient tcp, int number)
            {
                try
                {
                    using var stream = tcp.GetStream();
                    var reader = new StreamReader(stream, new UTF8Encoding(false));
                    var writer = new StreamWriter(stream, new UTF8Encoding(false)) { NewLine = "\r\n", AutoFlush = true };
                    await writer.WriteLineAsync($"* OK [CAPABILITY {Caps}] prova pronta");
                    int known = Count;
                    while (true)
                    {
                        var line = await reader.ReadLineAsync();
                        if (line == null) return;
                        var parts = line.Split(' ', 3);
                        if (parts.Length < 2) continue;
                        var tag = parts[0];
                        var cmd = parts[1].ToUpperInvariant();
                        var rest = parts.Length > 2 ? parts[2] : "";
                        if (cmd == "UID" && rest.Length > 0) cmd = "UID " + rest.Split(' ')[0].ToUpperInvariant();
                        lock (Commands) Commands.Add($"{number} {cmd} {rest}");
                        switch (cmd)
                        {
                            case "CAPABILITY":
                                await writer.WriteLineAsync($"* CAPABILITY {Caps}");
                                await writer.WriteLineAsync($"{tag} OK fatto");
                                break;
                            case "LOGIN" when Refuse != null:
                                await writer.WriteLineAsync($"{tag} NO [AUTHENTICATIONFAILED] {Refuse}");
                                break;
                            case "STATUS":
                                await writer.WriteLineAsync($"* STATUS INBOX (MESSAGES {Count})");
                                await writer.WriteLineAsync($"{tag} OK fatto");
                                break;
                            case "LOGIN":
                                await writer.WriteLineAsync($"{tag} OK [CAPABILITY {Caps}] dentro");
                                break;
                            case "LIST":
                                await writer.WriteLineAsync(rest.Contains("\"\" \"\"") ? "* LIST (\\Noselect) \"/\" \"\"" : "* LIST (\\HasNoChildren) \"/\" INBOX");
                                await writer.WriteLineAsync($"{tag} OK fatto");
                                break;
                            case "SELECT":
                            case "EXAMINE":
                                known = Count;
                                await writer.WriteLineAsync($"* {known} EXISTS");
                                await writer.WriteLineAsync("* 0 RECENT");
                                await writer.WriteLineAsync("* FLAGS (\\Seen \\Flagged)");
                                await writer.WriteLineAsync("* OK [PERMANENTFLAGS (\\Seen \\Flagged \\Deleted)] ok");
                                await writer.WriteLineAsync("* OK [UIDVALIDITY 7] ok");
                                await writer.WriteLineAsync($"* OK [UIDNEXT {known + 1}] ok");
                                await writer.WriteLineAsync($"{tag} OK [{(cmd == "SELECT" ? "READ-WRITE" : "READ-ONLY")}] aperta");
                                break;
                            case "NOOP":
                                if (Count != known) { known = Count; await writer.WriteLineAsync($"* {known} EXISTS"); }
                                await writer.WriteLineAsync($"{tag} OK fatto");
                                break;
                            case "IDLE":
                                await writer.WriteLineAsync("+ in ascolto");
                                var done = reader.ReadLineAsync();
                                while (!done.IsCompleted)
                                {
                                    if (Count != known) { known = Count; await writer.WriteLineAsync($"* {known} EXISTS"); }
                                    await Task.WhenAny(done, Task.Delay(30));
                                }
                                if (await done == null) return;
                                await writer.WriteLineAsync($"{tag} OK fine ascolto");
                                break;
                            case "LOGOUT":
                                await writer.WriteLineAsync("* BYE ciao");
                                await writer.WriteLineAsync($"{tag} OK fatto");
                                return;
                            case "UID SEARCH" when Mailbox && rest.Contains("DELETED"):
                                var except = rest.Contains("NOT UID ") ? Uids(rest[(rest.IndexOf("NOT UID ") + 8)..].Split(' ')[0]).ToHashSet() : new HashSet<int>();
                                lock (_deleted) line = "* SEARCH " + string.Join(" ", _deleted.Where(d => !except.Contains(d)));
                                await writer.WriteLineAsync(line);
                                await writer.WriteLineAsync($"{tag} OK fatto");
                                break;
                            case "UID SEARCH":
                            case "SEARCH":
                                await writer.WriteLineAsync("* SEARCH" + (Mailbox ? " " + string.Join(" ", Uids(rest.Split(' ').Skip(1).FirstOrDefault(p => p.Contains(':')) ?? "1:*")) : ""));
                                await writer.WriteLineAsync($"{tag} OK fatto");
                                break;
                            case "UID STORE" when Mailbox && rest.Contains("\\Deleted"):
                                lock (_deleted)
                                    foreach (var uid in Uids(rest.Split(' ')[1]))
                                        if (rest.Contains("-FLAGS")) _deleted.Remove(uid); else _deleted.Add(uid);
                                await writer.WriteLineAsync($"{tag} OK fatto");
                                break;
                            case "EXPUNGE" when Mailbox:
                            case "UID EXPUNGE" when Mailbox:
                                lock (_deleted)
                                {
                                    var only = cmd == "EXPUNGE" ? _deleted.ToList() : Uids(rest.Split(' ')[1]).Where(_deleted.Contains).ToList();
                                    foreach (var uid in only) { _deleted.Remove(uid); Gone.Add(uid); }
                                }
                                await writer.WriteLineAsync($"{tag} OK fatto");
                                break;
                            case "UID FETCH" when Mailbox && rest.Contains("BODY.PEEK[]"):
                                foreach (var uid in Uids(rest.Split(' ')[1]))
                                {
                                    var eml = $"From: Anna <anna@example.com>\r\nTo: Giulia <giulia@example.com>\r\nSubject: Messaggio {uid}\r\nDate: Tue, 01 Dec 2026 10:00:00 +0000\r\nMessage-ID: <{uid}@example.com>\r\nContent-Type: text/plain\r\n\r\nTesto {uid}\r\n";
                                    await writer.WriteAsync($"* {uid} FETCH (UID {uid} BODY[] {{{eml.Length}}}\r\n{eml})\r\n");
                                }
                                await writer.WriteLineAsync($"{tag} OK fatto");
                                break;
                            case "UID FETCH" when Mailbox:
                                var sb = new StringBuilder();
                                foreach (var uid in Uids(rest.Split(' ')[1]))
                                {
                                    sb.Append($"* {uid} FETCH (UID {uid} FLAGS (\\Seen)");
                                    if (rest.Contains("ENVELOPE"))
                                        sb.Append($" INTERNALDATE \"01-Dec-2026 10:00:00 +0000\" RFC822.SIZE 500 ENVELOPE (\"Tue, 01 Dec 2026 10:00:00 +0000\" \"Messaggio {uid}\" ((\"Anna\" NIL \"anna\" \"example.com\")) NIL NIL ((\"Giulia\" NIL \"giulia\" \"example.com\")) NIL NIL NIL \"<{(uid == Changed ? "altra" : uid)}@example.com>\") BODYSTRUCTURE (\"TEXT\" \"PLAIN\" (\"CHARSET\" \"utf-8\") NIL NIL \"7BIT\" 0 0)");
                                    sb.Append(")\r\n");
                                }
                                await writer.WriteAsync(sb.ToString());
                                await writer.WriteLineAsync($"{tag} OK fatto");
                                break;
                            default:
                                await writer.WriteLineAsync($"{tag} OK fatto");
                                break;
                        }
                    }
                }
                catch { /* connessione chiusa */ }
            }

            private IEnumerable<int> Uids(string set) => set.Split(',').SelectMany(part =>
            {
                var ends = part.Split(':').Select(p => p == "*" || !int.TryParse(p, out var n) ? Count : n).ToArray();
                int low = Math.Min(ends[0], ends[^1]), high = Math.Min(Count, Math.Max(ends[0], ends[^1]));
                return low > high ? Enumerable.Empty<int>() : Enumerable.Range(low, high - low + 1);
            });

            public void Dispose()
            {
                DropAll();
                _listener.Stop();
            }
        }

        internal static Account AccountFor(FakeImap server, string id) => new()
        {
            Id = id, DisplayName = "Prova", Email = id + "@example.com", UserName = id,
            Imap = new ServerSettings("127.0.0.1", server.Port, Security.None),
        };

        private static bool WaitFor(Func<bool> condition, int ms = 5000)
        {
            var until = DateTime.UtcNow.AddMilliseconds(ms);
            while (DateTime.UtcNow < until) { if (condition()) return true; Thread.Sleep(25); }
            return condition();
        }

        public static void Run(Action<bool, string> check, Func<string, string> tempFolder)
        {
            var folder = tempFolder("istantanea");
            var secrets = new MemorySecretStore();
            try
            {
                // con IDLE: il server avvisa e la posta arriva subito
                using (var server = new FakeImap(idle: true))
                {
                    var account = AccountFor(server, "idle");
                    secrets.Write(account.SecretKey, "segreta");
                    var store = new MailStore(Path.Combine(folder, "a"));
                    var client = new MailClient(account, store, secrets, null);
                    var watcher = new InboxWatcher(client.ConnectAsync) { FirstRetryDelay = TimeSpan.FromMilliseconds(200) };
                    int arrived = 0;
                    bool listening = false;
                    watcher.Arrived += () => Interlocked.Increment(ref arrived);
                    watcher.Listening += on => listening = on;
                    using var stop = new CancellationTokenSource();
                    var run = Task.Run(() => watcher.RunAsync(stop.Token));
                    check(WaitFor(() => listening && server.Saw(c => c.Contains(" IDLE"))), "in ascolto sulla Posta in arrivo, con IDLE");
                    check(watcher.UsesIdle && server.Saw(c => c.Contains("EXAMINE")), "Posta in arrivo aperta in sola lettura (EXAMINE)");
                    var sent = DateTime.UtcNow;
                    server.Count = 2;
                    check(WaitFor(() => arrived == 1, 3000), $"messaggio nuovo: avviso subito ({(DateTime.UtcNow - sent).TotalMilliseconds:0} ms)");
                    server.Count = 1;
                    Thread.Sleep(300);
                    check(arrived == 1, "messaggio tolto: nessun avviso");

                    // connessione caduta (rete, sospensione): si ricollega da sola e continua ad ascoltare
                    server.DropAll();
                    check(WaitFor(() => watcher.Connections >= 2 && listening, 5000), $"connessione caduta: si ricollega ({watcher.Connections} connessioni)");
                    Thread.Sleep(200);
                    server.Count = 3;
                    check(WaitFor(() => arrived == 2, 3000), "dopo la ricollegata: la posta nuova arriva ancora");
                    stop.Cancel();
                    check(run.Wait(3000), "spenta: si ferma subito");
                    client.DisposeAsync().AsTask().Wait(2000);
                }

                // server senza IDLE: si guarda a intervalli
                using (var server = new FakeImap(idle: false))
                {
                    var account = AccountFor(server, "noidle");
                    secrets.Write(account.SecretKey, "segreta");
                    var store = new MailStore(Path.Combine(folder, "b"));
                    var client = new MailClient(account, store, secrets, null);
                    var watcher = new InboxWatcher(client.ConnectAsync) { PollInterval = TimeSpan.FromMilliseconds(300) };
                    int arrived = 0;
                    watcher.Arrived += () => Interlocked.Increment(ref arrived);
                    using var stop = new CancellationTokenSource();
                    var run = Task.Run(() => watcher.RunAsync(stop.Token));
                    check(WaitFor(() => server.Saw(c => c.Contains("EXAMINE"))) && !watcher.UsesIdle, "server senza IDLE: controllo a intervalli");
                    server.Count = 2;
                    check(WaitFor(() => arrived == 1, 3000), "server senza IDLE: la posta nuova arriva al controllo dopo");
                    stop.Cancel();
                    run.Wait(3000);
                    client.DisposeAsync().AsTask().Wait(2000);
                    check(new InboxWatcher(_ => throw new InvalidOperationException()).PollInterval == TimeSpan.FromSeconds(30), "senza IDLE: ogni 30 secondi");
                }

                // nella sessione: l'avviso scarica la Posta in arrivo; Offline e opzione spenta fermano l'ascolto
                using (var server = new FakeImap(idle: true))
                {
                    var session = new MailSession(Path.Combine(folder, "sessione"), secrets, null)
                    {
                        WatcherFactory = connect => new InboxWatcher(connect) { FirstRetryDelay = TimeSpan.FromMilliseconds(200) },
                        ArrivalDelay = TimeSpan.FromMilliseconds(100),
                    };
                    var account = AccountFor(server, "sessione");
                    session.AddAccount(account, "segreta");
                    session.Store.UpsertFolder(account.Id, "INBOX", "Inbox", FolderKind.Inbox, '/');
                    check(session.WatchedAccounts == 0, "opzione spenta: nessun ascolto");
                    session.InstantMail = true;
                    check(session.WatchedAccounts == 1 && WaitFor(() => server.Saw(c => c.Contains(" IDLE"))), "opzione accesa: un ascolto per account");
                    int changed = 0;
                    session.Changed += () => Interlocked.Increment(ref changed);
                    server.Count = 2;
                    // la sorveglianza è la connessione 1; lo scaricamento usa quella normale, la 2
                    check(WaitFor(() => server.Saw(c => c.StartsWith("2 UID SEARCH")) && changed > 0, 5000),
                          $"posta nuova: DockPost scarica subito la Posta in arrivo, sulla connessione normale ({changed} aggiornamenti)");
                    session.WorkOffline = true;
                    check(session.WatchedAccounts == 0, "Lavora offline: l'ascolto si ferma");
                    session.WorkOffline = false;
                    check(session.WatchedAccounts == 1, "di nuovo online: riprende");
                    session.InstantMail = false;
                    check(session.WatchedAccounts == 0, "opzione spenta: l'ascolto si ferma");
                    session.DisposeAsync().AsTask().Wait(3000);
                }
                var sample = new MailSession(Path.Combine(folder, "prova"), secrets, null, offline: true);
                sample.Accounts.Add(new Account { Id = "x", Email = "x@example.com", UserName = "x" });
                sample.InstantMail = true;
                check(sample.WatchedAccounts == 0, "casella di prova: nessuna connessione");
                sample.DisposeAsync().AsTask().Wait(2000);
            }
            finally { try { Directory.Delete(folder, true); } catch { } }
        }
    }
}
