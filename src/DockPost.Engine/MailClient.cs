using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Threading;
using System.Threading.Tasks;
using MailKit;
using MailKit.Net.Imap;
using MailKit.Net.Smtp;
using MailKit.Search;
using MailKit.Security;
using MimeKit;

namespace DockPost.Engine
{
    public enum MailErrorKind
    {
        /// <summary>Server irraggiungibile, connessione caduta, nessuna rete.</summary>
        Network,
        /// <summary>Nome utente o password non accettati.</summary>
        Authentication,
        /// <summary>Il certificato del server non è valido.</summary>
        Certificate,
        /// <summary>Serve rientrare con l'account Microsoft.</summary>
        SignIn,
        /// <summary>Il server ha rifiutato il comando.</summary>
        Server,
    }

    /// <summary>Errore spiegabile all'utente: il tipo sceglie il testo, il messaggio originale resta per i dettagli.</summary>
    public sealed class MailException : Exception
    {
        public MailException(MailErrorKind kind, string server, Exception inner) : base(inner.Message, inner)
        {
            Kind = kind;
            Server = server;
        }

        public MailErrorKind Kind { get; }
        public string Server { get; }
        /// <summary>Errore del server di invio (SMTP): quello di ricezione può avere lo stesso nome.</summary>
        public bool Outgoing { get; private init; }

        /// <summary>Come <see cref="Wrap"/>, per il server di invio.</summary>
        public static MailException WrapOutgoing(Exception ex, string server) =>
            ex is MailException ? Wrap(ex, server) : new(Wrap(ex, server).Kind, server, ex) { Outgoing = true };

        public static MailException Wrap(Exception ex, string server) => ex switch
        {
            MailException m => m,
            SignInRequiredException => new(MailErrorKind.SignIn, server, ex),
            MailKit.Security.AuthenticationException => new(MailErrorKind.Authentication, server, ex),
            SslHandshakeException => new(MailErrorKind.Certificate, server, ex),
            System.Security.Authentication.AuthenticationException => new(MailErrorKind.Certificate, server, ex),
            ImapCommandException or SmtpCommandException => new(MailErrorKind.Server, server, ex),
            GraphException g => new(g.NeedsSignIn ? MailErrorKind.SignIn : MailErrorKind.Server, server, ex),
            _ => new(MailErrorKind.Network, server, ex),
        };
    }

    public sealed record SyncProgress(string AccountId, string Folder, int Done, int Total);

    /// <summary>
    /// Connessione di un account: sincronizza le cartelle IMAP nell'archivio locale, scarica i messaggi aperti,
    /// porta sul server letto/contrassegnato/spostato/eliminato e invia con SMTP. Una sola operazione IMAP alla volta
    /// per account; la connessione resta aperta e si riapre se cade.
    /// </summary>
    public sealed class MailClient : IAsyncDisposable
    {
        private const int Batch = 250;
        /// <summary>Messaggi scaricati per cartella la prima volta: i più vecchi del periodo arrivano ai giri dopo.</summary>
        private const int FirstSyncLimit = 5000;
        /// <summary>Messaggi più vecchi recuperati per cartella a ogni sincronizzazione (gli altri al giro dopo).</summary>
        private const int BackfillLimit = 2000;

        /// <summary>
        /// Cartelle già confrontate con il server per il periodo scelto (<see cref="Account.DaysToKeep"/>), in questa
        /// esecuzione: il confronto si rifà all'avvio e quando il periodo cambia.
        /// </summary>
        private readonly Dictionary<long, int> _backfilled = new();
        private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(60);

        private readonly ISecretStore _secrets;
        private readonly MicrosoftSignIn? _microsoft;
        private readonly SemaphoreSlim _gate = new(1, 1);
        private ImapClient? _imap;

        public MailClient(Account account, MailStore store, ISecretStore secrets, MicrosoftSignIn? microsoft)
        {
            Account = account;
            Store = store;
            _secrets = secrets;
            _microsoft = microsoft;
        }

        public Account Account { get; }
        public MailStore Store { get; }

        private static SecureSocketOptions Options(Security s) => s switch
        {
            Security.Tls => SecureSocketOptions.SslOnConnect,
            Security.StartTls => SecureSocketOptions.StartTls,
            _ => SecureSocketOptions.None,
        };

        private async Task<SaslMechanism?> OAuth(CancellationToken cancel)
        {
            if (Account.Auth != AuthKind.Microsoft) return null;
            if (_microsoft == null) throw new SignInRequiredException("Microsoft sign-in unavailable");
            var token = await _microsoft.AccessTokenAsync(Account.UserName, cancel);
            return new SaslMechanismOAuth2(Account.UserName, token);
        }

        private Task<string> GraphToken(CancellationToken cancel) =>
            _microsoft?.GraphTokenAsync(Account.UserName, cancel) ?? throw new SignInRequiredException("Microsoft sign-in unavailable");

        private string Password() =>
            _secrets.Read(Account.SecretKey) ?? throw new MailKit.Security.AuthenticationException("No saved password");

        private async Task<ImapClient> Imap(CancellationToken cancel)
        {
            if (_imap is { IsConnected: true, IsAuthenticated: true }) return _imap;
            if (_imap != null) { try { _imap.Dispose(); } catch { } }
            return _imap = await ConnectAsync(cancel);
        }

        /// <summary>Una connessione IMAP nuova e già autenticata, tutta per chi la chiede (la sorveglianza della Posta in arrivo).</summary>
        public async Task<ImapClient> ConnectAsync(CancellationToken cancel)
        {
            var client = new ImapClient { Timeout = (int)Timeout.TotalMilliseconds };
            try
            {
                await client.ConnectAsync(Account.Imap.Host, Account.Imap.Port, Options(Account.Imap.Security), cancel);
                if (await OAuth(cancel) is { } sasl) await client.AuthenticateAsync(sasl, cancel);
                else await client.AuthenticateAsync(Account.UserName, Password(), cancel);
            }
            catch
            {
                client.Dispose();
                throw;
            }
            return client;
        }

        /// <summary>Esegue un'operazione IMAP; se la connessione era caduta la riprova una volta su una nuova.</summary>
        private async Task<T> WithImap<T>(Func<ImapClient, Task<T>> action, CancellationToken cancel)
        {
            await _gate.WaitAsync(cancel);
            try
            {
                for (int attempt = 0; ; attempt++)
                {
                    try
                    {
                        return await action(await Imap(cancel));
                    }
                    catch (Exception ex) when (attempt == 0 && ex is IOException or SocketException or ImapProtocolException or ServiceNotConnectedException)
                    {
                        try { _imap?.Dispose(); } catch { }
                        _imap = null;
                    }
                    catch (OperationCanceledException) { throw; }
                    catch (Exception ex) { throw MailException.Wrap(ex, Account.Imap.Host); }
                }
            }
            catch (OperationCanceledException) { throw; }
            catch (Exception ex) { throw MailException.Wrap(ex, Account.Imap.Host); }
            finally { _gate.Release(); }
        }

        /// <summary>Prova IMAP e SMTP con le impostazioni dell'account (prima di salvarlo).</summary>
        public async Task TestAsync(CancellationToken cancel)
        {
            await WithImap(async c => { await c.Inbox.StatusAsync(StatusItems.Count, cancel); return 0; }, cancel);
            if (Account.Auth == AuthKind.Microsoft)
            {
                // con Microsoft si invia con Graph: basta che ci sia il permesso di invio
                try { await GraphToken(cancel); }
                catch (OperationCanceledException) { throw; }
                catch (Exception ex) { throw MailException.Wrap(ex, GraphMail.Host); }
                return;
            }
            try
            {
                using var smtp = await Smtp(cancel);
                await smtp.DisconnectAsync(true, cancel);
            }
            catch (OperationCanceledException) { throw; }
            catch (Exception ex) { throw MailException.WrapOutgoing(ex, Account.Smtp.Host); }
        }

        // ---- Cartelle e sincronizzazione ------------------------------------------------------------------

        public static FolderKind KindOf(IMailFolder folder, ImapClient client)
        {
            if (folder == client.Inbox || folder.FullName.Equals("INBOX", StringComparison.OrdinalIgnoreCase)) return FolderKind.Inbox;
            var a = folder.Attributes;
            if (a.HasFlag(FolderAttributes.Sent)) return FolderKind.Sent;
            if (a.HasFlag(FolderAttributes.Drafts)) return FolderKind.Drafts;
            if (a.HasFlag(FolderAttributes.Trash)) return FolderKind.Trash;
            if (a.HasFlag(FolderAttributes.Junk)) return FolderKind.Junk;
            if (a.HasFlag(FolderAttributes.Archive)) return FolderKind.Archive;
            return KindFromName(folder.Name);
        }

        /// <summary>Tipo dal nome, per i server che non dicono a cosa serve la cartella.</summary>
        public static FolderKind KindFromName(string name) => name.Trim().ToLowerInvariant() switch
        {
            "sent" or "sent items" or "sent messages" or "sent mail" or "posta inviata" or "inviata" or "inviati" or "elementi inviati" => FolderKind.Sent,
            "drafts" or "draft" or "bozze" => FolderKind.Drafts,
            "trash" or "deleted" or "deleted items" or "deleted messages" or "cestino" or "posta eliminata" or "elementi eliminati" => FolderKind.Trash,
            "junk" or "spam" or "junk e-mail" or "junk email" or "posta indesiderata" => FolderKind.Junk,
            "archive" or "archives" or "archivio" => FolderKind.Archive,
            _ => FolderKind.Other,
        };

        /// <summary>Elenco delle cartelle sincronizzabili, con la Posta in arrivo per prima.</summary>
        private async Task<List<IMailFolder>> ListFolders(ImapClient client, CancellationToken cancel)
        {
            var ns = client.PersonalNamespaces.Count > 0 ? client.PersonalNamespaces[0] : new FolderNamespace('/', "");
            var all = await client.GetFoldersAsync(ns, StatusItems.None, subscribedOnly: false, cancel);
            var list = all.Where(f => !f.Attributes.HasFlag(FolderAttributes.NoSelect) &&
                                      !f.Attributes.HasFlag(FolderAttributes.NonExistent) &&
                                      // "Tutti i messaggi" di Gmail ripete ogni messaggio delle altre cartelle
                                      !f.Attributes.HasFlag(FolderAttributes.All)).ToList();
            if (!list.Contains(client.Inbox)) list.Insert(0, client.Inbox);
            return list.OrderBy(f => f == client.Inbox ? 0 : 1).ToList();
        }

        /// <summary>
        /// Porta l'archivio locale allo stato del server: cartelle, messaggi nuovi (la prima volta solo gli ultimi
        /// <see cref="Account.DaysToKeep"/> giorni), letti/contrassegnati e messaggi spariti.
        /// </summary>
        public Task<int> SyncAsync(IProgress<SyncProgress>? progress, CancellationToken cancel) =>
            WithImap(async client =>
            {
                var folders = await ListFolders(client, cancel);
                var paths = new List<string>();
                var ids = new List<(IMailFolder Folder, long Id)>();
                foreach (var f in folders)
                {
                    var kind = KindOf(f, client);
                    var name = kind == FolderKind.Inbox ? "Inbox" : f.Name;
                    ids.Add((f, Store.UpsertFolder(Account.Id, f.FullName, name, kind, f.DirectorySeparator)));
                    paths.Add(f.FullName);
                }
                Store.RemoveFoldersExcept(Account.Id, paths);

                int added = 0;
                for (int i = 0; i < ids.Count; i++)
                {
                    cancel.ThrowIfCancellationRequested();
                    progress?.Report(new SyncProgress(Account.Id, ids[i].Folder.Name, i, ids.Count));
                    try { added += await SyncFolder(ids[i].Folder, ids[i].Id, cancel); }
                    catch (ImapCommandException) { /* una cartella che non si apre non ferma le altre */ }
                    catch (FolderNotFoundException) { }
                }
                progress?.Report(new SyncProgress(Account.Id, "", ids.Count, ids.Count));
                return added;
            }, cancel);

        /// <summary>Aggiorna cartella: solo quella indicata (messaggi nuovi, letti/contrassegnati, spariti).</summary>
        public Task<int> SyncFolderAsync(long folderId, IProgress<SyncProgress>? progress, CancellationToken cancel) =>
            WithImap(async client =>
            {
                var info = Store.FolderById(folderId) ?? throw new FolderNotFoundException("?");
                var folder = await client.GetFolderAsync(info.Path, cancel);
                progress?.Report(new SyncProgress(Account.Id, folder.Name, 0, 1));
                int added = await SyncFolder(folder, folderId, cancel);
                progress?.Report(new SyncProgress(Account.Id, "", 1, 1));
                return added;
            }, cancel);

        private async Task<int> SyncFolder(IMailFolder folder, long id, CancellationToken cancel)
        {
            await folder.OpenAsync(FolderAccess.ReadOnly, cancel);
            try
            {
                var info = Store.FolderById(id)!;
                if (info.UidValidity != folder.UidValidity)
                {
                    Store.ResetFolder(id, folder.UidValidity);
                    info = Store.FolderById(id)!;
                }
                if (folder.Count == 0)
                {
                    var gone = Store.Uids(id);
                    if (gone.Count > 0) Store.RemoveUids(id, gone);
                    return 0;
                }

                // messaggi nuovi
                IList<UniqueId> fresh;
                if (info.LastUid == 0)
                {
                    var query = Account.DaysToKeep > 0
                        ? MailKit.Search.SearchQuery.DeliveredAfter(DateTime.Today.AddDays(-Account.DaysToKeep))
                        : MailKit.Search.SearchQuery.All;
                    fresh = (await folder.SearchAsync(query, cancel)).ToList();
                    if (fresh.Count > FirstSyncLimit) fresh = fresh.Skip(fresh.Count - FirstSyncLimit).ToList();
                }
                else
                {
                    var range = new UniqueIdRange(new UniqueId(info.LastUid + 1), UniqueId.MaxValue);
                    fresh = (await folder.SearchAsync(range, MailKit.Search.SearchQuery.All, cancel)).Where(u => u.Id > info.LastUid).ToList();
                }

                int added = 0;
                // dal più recente, così la posta nuova arriva subito
                foreach (var chunk in fresh.Reverse().Chunk(Batch))
                {
                    cancel.ThrowIfCancellationRequested();
                    var summaries = await folder.FetchAsync(chunk.ToList(),
                        MessageSummaryItems.UniqueId | MessageSummaryItems.Envelope | MessageSummaryItems.Flags |
                        MessageSummaryItems.Size | MessageSummaryItems.BodyStructure | MessageSummaryItems.PreviewText |
                        MessageSummaryItems.InternalDate, cancel);
                    added += Store.AddMessages(id, summaries.Select(ToHeader));
                }
                if (fresh.Count > 0) Store.SetLastUid(id, fresh.Max(u => u.Id));

                // messaggi più vecchi che mancano: dopo aver allargato il periodo (es. da 90 giorni a "Tutta la posta"),
                // o quelli rimasti fuori la prima volta. Una ricerca sul server all'avvio e a ogni cambio di periodo.
                if (info.LastUid != 0 && (!_backfilled.TryGetValue(id, out var doneFor) || doneFor != Account.DaysToKeep))
                    added += await Backfill(folder, id, cancel);

                // letti/contrassegnati e messaggi spariti, per quelli che abbiamo
                var known = Store.Uids(id);
                if (known.Count > 0)
                {
                    var present = new HashSet<uint>();
                    var flags = new List<(uint, bool, bool, bool)>();
                    var knownList = known.Select(u => new UniqueId(folder.UidValidity, u)).ToList();
                    foreach (var chunk in knownList.Chunk(2000))
                    {
                        var states = await folder.FetchAsync(chunk.ToList(), MessageSummaryItems.UniqueId | MessageSummaryItems.Flags, cancel);
                        foreach (var s in states)
                        {
                            present.Add(s.UniqueId.Id);
                            var f = s.Flags ?? MessageFlags.None;
                            flags.Add((s.UniqueId.Id, f.HasFlag(MessageFlags.Seen), f.HasFlag(MessageFlags.Flagged), f.HasFlag(MessageFlags.Answered)));
                        }
                    }
                    Store.ApplyFlags(id, flags);
                    var gone = known.Where(u => !present.Contains(u)).ToList();
                    if (gone.Count > 0) Store.RemoveUids(id, gone);
                }

                // una volta sola per cartella: la graffetta sui messaggi già in archivio (prima della 1.8.4 mancava per gli
                // allegati non dichiarati)
                if (!Store.AttachmentsChecked(id))
                {
                    foreach (var chunk in Store.UidsWithoutAttachments(id).Select(u => new UniqueId(folder.UidValidity, u)).Chunk(500))
                    {
                        cancel.ThrowIfCancellationRequested();
                        var parts = await folder.FetchAsync(chunk.ToList(), MessageSummaryItems.UniqueId | MessageSummaryItems.BodyStructure, cancel);
                        Store.SetHasAttachments(id, parts.Where(HasAttachments).Select(p => p.UniqueId.Id));
                    }
                    Store.SetAttachmentsChecked(id);
                }
                return added;
            }
            finally
            {
                if (folder.IsOpen) await folder.CloseAsync(false, cancel);
            }
        }

        private async Task<int> Backfill(IMailFolder folder, long id, CancellationToken cancel)
        {
            var window = Account.DaysToKeep > 0
                ? MailKit.Search.SearchQuery.DeliveredAfter(DateTime.Today.AddDays(-Account.DaysToKeep))
                : MailKit.Search.SearchQuery.All;
            var onServer = await folder.SearchAsync(window, cancel);
            var have = Store.Uids(id);
            var missing = onServer.Where(u => !have.Contains(u.Id)).OrderByDescending(u => u.Id).ToList();
            // tutto quello che c'è nel periodo scelto, a blocchi
            var now = missing.Take(BackfillLimit).ToList();
            int added = 0;
            foreach (var chunk in now.Chunk(Batch))
            {
                cancel.ThrowIfCancellationRequested();
                var summaries = await folder.FetchAsync(chunk.ToList(),
                    MessageSummaryItems.UniqueId | MessageSummaryItems.Envelope | MessageSummaryItems.Flags |
                    MessageSummaryItems.Size | MessageSummaryItems.BodyStructure | MessageSummaryItems.PreviewText |
                    MessageSummaryItems.InternalDate, cancel);
                added += Store.AddMessages(id, summaries.Select(ToHeader));
            }
            // finito solo quando non resta nulla: altrimenti si continua alla sincronizzazione successiva
            if (missing.Count <= now.Count) _backfilled[id] = Account.DaysToKeep;
            return added;
        }

        private static string Addresses(InternetAddressList? list) =>
            list == null ? "" : Composer.ToText(list);

        /// <summary>
        /// Allegati, anche quelli con un nome ma senza la dichiarazione "allegato" (programmi che mandano report).
        /// Le immagini nel testo no: hanno un Content-Id.
        /// </summary>
        public static bool HasAttachments(IMessageSummary s)
        {
            if (s.Attachments?.Any() == true) return true;
            return s.BodyParts?.Any(p => p is BodyPartMessage
                || !string.IsNullOrEmpty(p.FileName) && p != s.HtmlBody && p != s.TextBody
                   && !(p.ContentType.IsMimeType("image", "*") && !string.IsNullOrEmpty(p.ContentId))) == true;
        }

        public static MessageHeader ToHeader(IMessageSummary s)
        {
            var env = s.Envelope;
            var from = env?.From.Mailboxes.FirstOrDefault();
            var flags = s.Flags ?? MessageFlags.None;
            var date = env?.Date ?? s.InternalDate ?? DateTimeOffset.Now;
            bool attachments = HasAttachments(s);
            return new MessageHeader(
                s.UniqueId.Id,
                env?.MessageId,
                env?.InReplyTo,
                env?.Subject ?? "",
                from?.Name ?? "",
                from?.Address ?? "",
                Addresses(env?.To),
                Addresses(env?.Cc),
                date,
                flags.HasFlag(MessageFlags.Seen),
                flags.HasFlag(MessageFlags.Flagged),
                flags.HasFlag(MessageFlags.Answered),
                s.Size ?? 0,
                attachments,
                Blocks.Preview(s.PreviewText ?? ""));
        }

        // ---- Azioni su un messaggio -------------------------------------------------------------------------

        private async Task<IMailFolder> OpenFolder(ImapClient client, long folderId, FolderAccess access, CancellationToken cancel)
        {
            var info = Store.FolderById(folderId) ?? throw new FolderNotFoundException("?");
            var folder = await client.GetFolderAsync(info.Path, cancel);
            if (!folder.IsOpen || folder.Access < access) await folder.OpenAsync(access, cancel);
            return folder;
        }

        /// <summary>Scarica il messaggio completo (se non c'è già) e restituisce il percorso del file .eml.</summary>
        public async Task<string> BodyAsync(MessageRow row, CancellationToken cancel)
        {
            if (Store.BodyPath(row.Id) is { } existing) return existing;
            var bytes = await WithImap(async client =>
            {
                var folder = await OpenFolder(client, row.FolderId, FolderAccess.ReadOnly, cancel);
                using var message = await folder.GetMessageAsync(new UniqueId(row.Uid), cancel);
                using var ms = new MemoryStream();
                await message.WriteToAsync(ms, cancel);
                return ms.ToArray();
            }, cancel);
            string text;
            try
            {
                using var ms = new MemoryStream(bytes);
                text = MessageContent.From(await MimeMessage.LoadAsync(ms, cancel)).PlainText;
            }
            catch (FormatException) { text = ""; }
            return Store.SaveBody(row.Id, bytes, text);
        }

        /// <summary>Messaggi più grandi di così (di solito per gli allegati) non si scaricano in sottofondo.</summary>
        public const long PrefetchMaxSize = 10L * 1024 * 1024;

        /// <summary>
        /// Scarica in sottofondo il contenuto dei messaggi che non sono ancora stati aperti, così la ricerca trova
        /// anche le parole nel testo. Uno alla volta: le azioni dell'utente (aprire un messaggio) passano in mezzo.
        /// Restituisce quanti ne ha scaricati.
        /// </summary>
        public async Task<int> PrefetchBodiesAsync(int max, CancellationToken cancel)
        {
            var rows = Store.MissingBodies(Account.Id, max, PrefetchMaxSize);
            int done = 0, failures = 0;
            foreach (var row in rows)
            {
                cancel.ThrowIfCancellationRequested();
                try
                {
                    await BodyAsync(row, cancel);
                    done++;
                    failures = 0;
                }
                catch (OperationCanceledException) { throw; }
                catch (MailException ex) when (ex.Kind is MailErrorKind.Server)
                {
                    // un messaggio sparito o illeggibile non ferma gli altri
                    if (++failures >= 5) break;
                }
            }
            return done;
        }

        public Task SetFlagsAsync(MessageRow row, bool? seen, bool? flagged, CancellationToken cancel) => SetFlagsAsync(new[] { row }, seen, flagged, cancel);

        /// <summary>I messaggi sono tutti della stessa cartella; lo stesso vale per <see cref="MoveAsync(IReadOnlyList{MessageRow}, long, CancellationToken)"/> e l'eliminazione.</summary>
        public async Task SetFlagsAsync(IReadOnlyList<MessageRow> rows, bool? seen, bool? flagged, CancellationToken cancel)
        {
            if (rows.Count == 0) return;
            foreach (var row in rows) Store.SetFlags(row.FolderId, row.Uid, seen, flagged);
            await WithImap(async client =>
            {
                var folder = await OpenFolder(client, rows[0].FolderId, FolderAccess.ReadWrite, cancel);
                var uid = UidsOf(rows);
                if (seen == true) await folder.AddFlagsAsync(uid, MessageFlags.Seen, true, cancel);
                if (seen == false) await folder.RemoveFlagsAsync(uid, MessageFlags.Seen, true, cancel);
                if (flagged == true) await folder.AddFlagsAsync(uid, MessageFlags.Flagged, true, cancel);
                if (flagged == false) await folder.RemoveFlagsAsync(uid, MessageFlags.Flagged, true, cancel);
                return 0;
            }, cancel);
        }

        public async Task MarkAnsweredAsync(long folderId, uint uid, CancellationToken cancel)
        {
            Store.SetFlags(folderId, uid, answered: true);
            await WithImap(async client =>
            {
                var folder = await OpenFolder(client, folderId, FolderAccess.ReadWrite, cancel);
                await folder.AddFlagsAsync(new UniqueId(uid), MessageFlags.Answered, true, cancel);
                return 0;
            }, cancel);
        }

        /// <summary>Sposta nella cartella indicata (sul server e poi nell'archivio locale, alla prossima sincronizzazione).</summary>
        private static List<UniqueId> UidsOf(IReadOnlyList<MessageRow> rows) => rows.Select(r => new UniqueId(r.Uid)).ToList();

        public Task MoveAsync(MessageRow row, long targetFolderId, CancellationToken cancel) => MoveAsync(new[] { row }, targetFolderId, cancel);

        public async Task MoveAsync(IReadOnlyList<MessageRow> rows, long targetFolderId, CancellationToken cancel)
        {
            if (rows.Count == 0) return;
            await WithImap(async client =>
            {
                var target = Store.FolderById(targetFolderId) ?? throw new FolderNotFoundException("?");
                var folder = await OpenFolder(client, rows[0].FolderId, FolderAccess.ReadWrite, cancel);
                var destination = await client.GetFolderAsync(target.Path, cancel);
                await folder.MoveToAsync(UidsOf(rows), destination, cancel);
                return 0;
            }, cancel);
            Store.RemoveUids(rows[0].FolderId, rows.Select(r => r.Uid).ToList());
        }

        /// <summary>
        /// Elimina: dal Cestino (o se il Cestino non c'è) per sempre, altrimenti spostando nel Cestino.
        /// Restituisce true se il messaggio è sparito per sempre.
        /// </summary>
        /// <summary>Segna come letti tutti i messaggi della cartella (sul server e nell'archivio).</summary>
        public async Task MarkAllReadAsync(long folderId, CancellationToken cancel)
        {
            var unread = Store.Messages(folderId).Where(r => !r.Seen).Select(r => r.Uid).ToList();
            if (unread.Count == 0) return;
            Store.ApplyFlags(folderId, Store.Messages(folderId).Select(r => (r.Uid, true, r.Flagged, r.Answered)));
            await WithImap(async client =>
            {
                var folder = await OpenFolder(client, folderId, FolderAccess.ReadWrite, cancel);
                await folder.AddFlagsAsync(unread.Select(u => new UniqueId(u)).ToList(), MessageFlags.Seen, true, cancel);
                return 0;
            }, cancel);
        }

        public Task<bool> DeleteAsync(MessageRow row, CancellationToken cancel, bool permanent = false) => DeleteAsync(new[] { row }, cancel, permanent);

        public async Task<bool> DeleteAsync(IReadOnlyList<MessageRow> rows, CancellationToken cancel, bool permanent = false)
        {
            if (rows.Count == 0) return true;
            var folders = Store.Folders(Account.Id);
            var trash = folders.FirstOrDefault(f => f.Kind == FolderKind.Trash);
            var current = folders.FirstOrDefault(f => f.Id == rows[0].FolderId);
            if (!permanent && trash != null && current?.Kind != FolderKind.Trash)
            {
                await MoveAsync(rows, trash.Id, cancel);
                return false;
            }
            await WithImap(async client =>
            {
                var folder = await OpenFolder(client, rows[0].FolderId, FolderAccess.ReadWrite, cancel);
                var uid = UidsOf(rows);
                await folder.AddFlagsAsync(uid, MessageFlags.Deleted, true, cancel);
                if (client.Capabilities.HasFlag(ImapCapabilities.UidPlus)) await folder.ExpungeAsync(uid, cancel);
                else await folder.ExpungeAsync(cancel);
                return 0;
            }, cancel);
            Store.RemoveUids(rows[0].FolderId, rows.Select(r => r.Uid).ToList());
            return true;
        }

        /// <summary>
        /// Elimina per sempre dal server, senza passare dal Cestino (dopo un'esportazione). Prima chiede al server che
        /// messaggio c'è davvero a ogni UID: si elimina solo se è lo stesso (Message-ID, o oggetto e data se non ce
        /// l'ha). Restituisce i messaggi eliminati.
        /// </summary>
        public async Task<List<MessageRow>> DeleteForeverAsync(IReadOnlyList<MessageRow> rows, IProgress<int>? progress, CancellationToken cancel)
        {
            var gone = new List<MessageRow>();
            var trash = Store.Folders(Account.Id).FirstOrDefault(f => f.Kind == FolderKind.Trash);
            foreach (var group in rows.GroupBy(r => r.FolderId))
                foreach (var chunk in group.Chunk(200))
                {
                    cancel.ThrowIfCancellationRequested();
                    var done = await WithImap(async client =>
                    {
                        var folder = await OpenFolder(client, group.Key, FolderAccess.ReadWrite, cancel);
                        var none = new List<MessageRow>();
                        // la cartella è stata rifatta sul server: i numeri dei messaggi non valgono più
                        if (Store.FolderById(group.Key) is not { } info || info.UidValidity != 0 && info.UidValidity != folder.UidValidity) return none;
                        var there = (await folder.FetchAsync(UidsOf(chunk), MessageSummaryItems.UniqueId | MessageSummaryItems.Envelope, cancel))
                            .GroupBy(s => s.UniqueId.Id).ToDictionary(g => g.Key, g => g.First());
                        var same = chunk.Where(r => there.TryGetValue(r.Uid, out var s) && IsSame(r, s)).ToList();
                        if (same.Count == 0) return none;
                        var uids = UidsOf(same);
                        // Gmail: togliere un messaggio da una cartella lo lascia in "Tutti i messaggi"; si elimina dal Cestino
                        if (client.Capabilities.HasFlag(ImapCapabilities.GMailExt1) && trash != null && trash.Id != group.Key)
                        {
                            var target = await client.GetFolderAsync(trash.Path, cancel);
                            var map = await folder.MoveToAsync(uids, target, cancel);
                            if (map is not { Destination.Count: > 0 }) return same;
                            uids = map.Destination.ToList();
                            folder = await OpenFolder(client, trash.Id, FolderAccess.ReadWrite, cancel);
                        }
                        await folder.AddFlagsAsync(uids, MessageFlags.Deleted, true, cancel);
                        await folder.ExpungeAsync(uids, cancel);
                        return same;
                    }, cancel);
                    Store.RemoveUids(group.Key, done.Select(r => r.Uid).ToList());
                    gone.AddRange(done);
                    progress?.Report(gone.Count);
                }
            return gone;
        }

        private static bool IsSame(MessageRow row, IMessageSummary there)
        {
            var header = ToHeader(there);
            if (!string.IsNullOrEmpty(row.MessageId) || !string.IsNullOrEmpty(header.MessageId)) return row.MessageId == header.MessageId;
            return row.Subject == header.Subject && there.Envelope?.Date is { } date && date.ToUnixTimeMilliseconds() == row.Date.ToUnixTimeMilliseconds();
        }

        /// <summary>
        /// Porta sul server un'azione fatta offline. Un messaggio che sul server non c'è più (eliminato altrove) non
        /// è un errore: l'azione si considera fatta.
        /// </summary>
        public async Task ReplayAsync(PendingOp op, CancellationToken cancel)
        {
            if (Store.FolderById(op.Folder) is null) return;
            await WithImap(async client =>
            {
                IMailFolder folder;
                try { folder = await OpenFolder(client, op.Folder, FolderAccess.ReadWrite, cancel); }
                catch (FolderNotFoundException) { return 0; }
                var uid = new UniqueId(op.Uid);
                switch (op.Kind)
                {
                    case PendingOp.Flags:
                        if (op.Seen == true) await folder.AddFlagsAsync(uid, MessageFlags.Seen, true, cancel);
                        if (op.Seen == false) await folder.RemoveFlagsAsync(uid, MessageFlags.Seen, true, cancel);
                        if (op.Flagged == true) await folder.AddFlagsAsync(uid, MessageFlags.Flagged, true, cancel);
                        if (op.Flagged == false) await folder.RemoveFlagsAsync(uid, MessageFlags.Flagged, true, cancel);
                        break;
                    case PendingOp.ReadAll:
                        var all = await folder.SearchAsync(MailKit.Search.SearchQuery.NotSeen, cancel);
                        if (all.Count > 0) await folder.AddFlagsAsync(all, MessageFlags.Seen, true, cancel);
                        break;
                    case PendingOp.Move when op.Target is { } targetId && Store.FolderById(targetId) is { } target:
                        await folder.MoveToAsync(uid, await client.GetFolderAsync(target.Path, cancel), cancel);
                        break;
                    case PendingOp.Expunge:
                        await folder.AddFlagsAsync(uid, MessageFlags.Deleted, true, cancel);
                        if (client.Capabilities.HasFlag(ImapCapabilities.UidPlus)) await folder.ExpungeAsync(new[] { uid }, cancel);
                        else await folder.ExpungeAsync(cancel);
                        break;
                }
                return 0;
            }, cancel);
        }

        // ---- Invio ---------------------------------------------------------------------------------------

        private async Task<SmtpClient> Smtp(CancellationToken cancel)
        {
            var smtp = new SmtpClient { Timeout = (int)Timeout.TotalMilliseconds };
            try
            {
                await smtp.ConnectAsync(Account.Smtp.Host, Account.Smtp.Port, Options(Account.Smtp.Security), cancel);
                if (await OAuth(cancel) is { } sasl) await smtp.AuthenticateAsync(sasl, cancel);
                else await smtp.AuthenticateAsync(Account.UserName, Password(), cancel);
                return smtp;
            }
            catch
            {
                smtp.Dispose();
                throw;
            }
        }

        /// <summary>Invia e, se il server non lo fa da sé, mette una copia nella cartella Inviati.</summary>
        public async Task SendAsync(MimeMessage message, CancellationToken cancel)
        {
            if (Account.Auth == AuthKind.Microsoft)
            {
                // Microsoft Graph invece di SMTP (spesso spento nei tenant Microsoft 365); la copia in Inviati la fa Graph
                try { await GraphMail.SendAsync(message, GraphToken, cancel); }
                catch (OperationCanceledException) { throw; }
                catch (Exception ex) { throw MailException.Wrap(ex, GraphMail.Host); }
                return;
            }
            try
            {
                using var smtp = await Smtp(cancel);
                await smtp.SendAsync(message, cancel);
                await smtp.DisconnectAsync(true, cancel);
            }
            catch (OperationCanceledException) { throw; }
            catch (Exception ex) { throw MailException.WrapOutgoing(ex, Account.Smtp.Host); }

            if (Account.ServerSavesSent) return;
            var sent = Store.Folders(Account.Id).FirstOrDefault(f => f.Kind == FolderKind.Sent);
            if (sent == null) return;
            try
            {
                await WithImap(async client =>
                {
                    var folder = await client.GetFolderAsync(sent.Path, cancel);
                    await folder.AppendAsync(new AppendRequest(message, MessageFlags.Seen), cancel);
                    return 0;
                }, cancel);
            }
            catch (MailException)
            {
                // il messaggio è partito: una copia mancante in Inviati non è un errore da mostrare come "non inviato"
            }
        }

        /// <summary>
        /// Salva la bozza nella cartella Bozze del server, al posto della copia precedente (<paramref name="previous"/>).
        /// Restituisce l'UID della nuova copia, se il server lo dice.
        /// </summary>
        public async Task<uint?> SaveDraftAsync(MimeMessage message, uint? previous, CancellationToken cancel)
        {
            var drafts = Store.Folders(Account.Id).FirstOrDefault(f => f.Kind == FolderKind.Drafts)
                         ?? throw new MailException(MailErrorKind.Server, Account.Imap.Host, new InvalidOperationException("Drafts folder not found"));
            return await WithImap(async client =>
            {
                var folder = await client.GetFolderAsync(drafts.Path, cancel);
                await folder.OpenAsync(FolderAccess.ReadWrite, cancel);
                var uid = await folder.AppendAsync(new AppendRequest(message, MessageFlags.Seen | MessageFlags.Draft), cancel);
                if (previous is { } old)
                {
                    var oldUid = new UniqueId(old);
                    await folder.AddFlagsAsync(oldUid, MessageFlags.Deleted, true, cancel);
                    if (client.Capabilities.HasFlag(ImapCapabilities.UidPlus)) await folder.ExpungeAsync(new[] { oldUid }, cancel);
                }
                return uid?.Id;
            }, cancel);
        }

        /// <summary>Toglie la bozza dal server (dopo l'invio o se si scarta).</summary>
        public async Task DeleteDraftAsync(uint uid, CancellationToken cancel)
        {
            var drafts = Store.Folders(Account.Id).FirstOrDefault(f => f.Kind == FolderKind.Drafts);
            if (drafts == null) return;
            await WithImap(async client =>
            {
                var folder = await client.GetFolderAsync(drafts.Path, cancel);
                await folder.OpenAsync(FolderAccess.ReadWrite, cancel);
                var id = new UniqueId(uid);
                await folder.AddFlagsAsync(id, MessageFlags.Deleted, true, cancel);
                if (client.Capabilities.HasFlag(ImapCapabilities.UidPlus)) await folder.ExpungeAsync(new[] { id }, cancel);
                return 0;
            }, cancel);
            Store.RemoveUids(drafts.Id, new[] { uid });
        }

        public async ValueTask DisposeAsync()
        {
            await _gate.WaitAsync();
            try
            {
                if (_imap != null)
                {
                    try { if (_imap.IsConnected) await _imap.DisconnectAsync(true); } catch { }
                    _imap.Dispose();
                    _imap = null;
                }
            }
            finally { _gate.Release(); }
        }
    }
}
