using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;
using DockPost.Engine;
using DockPost.Mail;
using DockPost.Views;

namespace DockPost.Checks
{
    /// <summary>
    /// Stato invio/ricezione: fasi, errori e Annulla attività per un solo account, con due server finti sul computer
    /// stesso (uno rifiuta la connessione, l'altro la accetta e non risponde mai). Nessuna connessione esce.
    /// </summary>
    internal static class SyncStatusChecks
    {
        private sealed class Lab : IDisposable
        {
            public required MailSession Session;
            public required Account Refused;
            public required Account Silent;
            public required TcpListener Listener;
            public readonly List<TcpClient> Clients = new();

            public void Dispose()
            {
                foreach (var c in Clients) c.Dispose();
                Listener.Stop();
                Session.DisposeAsync().AsTask().Wait(3000);
            }
        }

        private static Lab Build(string folder)
        {
            // una porta libera e chiusa: la connessione viene rifiutata subito
            var probe = new TcpListener(IPAddress.Loopback, 0);
            probe.Start();
            int closed = ((IPEndPoint)probe.LocalEndpoint).Port;
            probe.Stop();
            var listener = new TcpListener(IPAddress.Loopback, 0);
            listener.Start();
            int silent = ((IPEndPoint)listener.LocalEndpoint).Port;

            var session = new MailSession(folder, new MemorySecretStore(), null);
            var refused = new Account { Id = "rifiuta", DisplayName = "Prova", Email = "rifiuta@example.com", UserName = "rifiuta", Imap = new ServerSettings("127.0.0.1", closed, Security.None) };
            var quiet = new Account { Id = "muto", DisplayName = "Prova", Email = "muto@example.com", UserName = "muto", Imap = new ServerSettings("127.0.0.1", silent, Security.None) };
            session.Accounts.Add(refused);
            session.Accounts.Add(quiet);
            var lab = new Lab { Session = session, Refused = refused, Silent = quiet, Listener = listener };
            _ = Task.Run(async () =>
            {
                try { while (true) { var c = await listener.AcceptTcpClientAsync(); lock (lab.Clients) lab.Clients.Add(c); } }
                catch { /* chiuso a fine prova */ }
            });
            return lab;
        }

        private static bool WaitFor(Func<bool> condition, Action? pump = null, int seconds = 15)
        {
            var watch = Stopwatch.StartNew();
            while (watch.Elapsed < TimeSpan.FromSeconds(seconds))
            {
                if (condition()) return true;
                pump?.Invoke();
                Thread.Sleep(50);
            }
            return condition();
        }

        /// <summary>Senza finestre: il motore.</summary>
        public static void Run(Action<bool, string> check, Func<string, string> tempFolder)
        {
            using var lab = Build(tempFolder("stato"));
            var session = lab.Session;
            check(session.CurrentRun == null && session.Errors.Count == 0, "prima di Invia/Ricevi: nessun giro, nessun errore");
            var sync = session.SyncAllAsync(CancellationToken.None);
            var run = session.CurrentRun;
            check(run != null && run.AccountIds.SequenceEqual(new[] { "rifiuta", "muto" }), "giro con i due account");

            check(WaitFor(() => session.Errors.Any(e => e.AccountId == "rifiuta")), "connessione rifiutata: nella scheda Errori");
            var refused = session.States.First(s => s.AccountId == "rifiuta");
            check(!refused.Running && refused.Error != null && refused.Ended >= run!.Started && refused.Finished == null, "account con l'errore: finito, non completato");
            check(WaitFor(() => session.States.First(s => s.AccountId == "muto") is { Running: true, Phase: SyncPhase.Folders }),
                "server muto: in corso, alla sincronizzazione delle cartelle");
            check(session.IsSyncing && !sync.IsCompleted, "il giro aspetta ancora il server muto");

            session.CancelAccount("muto");
            check(sync.Wait(TimeSpan.FromSeconds(15)), "Annulla attività: il giro finisce");
            var quiet = session.States.First(s => s.AccountId == "muto");
            check(!quiet.Running && quiet.Cancelled && quiet.Error == null && quiet.Ended >= run!.Started, "Annulla attività: annullato, senza errore");
            check(session.Errors.Count == 1 && !session.IsSyncing, $"un errore solo ({session.Errors.Count})");

            // un giro nuovo riparte da capo: lo stato di annullato non resta
            var again = session.SyncAllAsync(CancellationToken.None, lab.Silent);
            check(session.CurrentRun != run && session.CurrentRun!.AccountIds.SequenceEqual(new[] { "muto" }), "Invia/Ricevi solo un account: giro nuovo");
            check(WaitFor(() => session.States.First(s => s.AccountId == "muto") is { Running: true, Cancelled: false }), "giro nuovo: di nuovo in corso");
            session.CancelAll();
            check(again.Wait(TimeSpan.FromSeconds(15)) && session.States.First(s => s.AccountId == "muto").Cancelled, "Annulla tutto: annullato");
        }

        /// <summary>La finestra: si apre su un giro, mostra fasi ed errori, si chiude da sola solo senza errori.</summary>
        public static void Windows(Action<bool, string> check, Action pump, Action<Avalonia.Controls.Window, string> save, string suffix, Func<string, string> tempFolder)
        {
            using var lab = Build(tempFolder("stato-finestra-" + suffix));
            var session = lab.Session;
            var sync = session.SyncAllAsync(CancellationToken.None);
            var window = new SyncStatusWindow(session, session.CancelAll);
            window.Follow(closeWhenDone: true);
            window.Show();
            pump();
            check(WaitFor(() => { window.RefreshForChecks(); return session.States.First(s => s.AccountId == "muto").Phase == SyncPhase.Folders && session.Errors.Count == 1; }, pump),
                "finestra: un account in corso e uno con l'errore");
            window.RefreshForChecks();
            pump();
            check(window.SummaryForChecks == Text.F("sr.tasksDone", 1, 2), $"finestra: {window.SummaryForChecks}");
            check(window.RemainingForChecks.SequenceEqual(new[] { Text.T("sr.remainError"), "" }) || window.RemainingForChecks.Contains(Text.T("sr.remainError")),
                $"finestra: colonna Restante ({string.Join(" | ", window.RemainingForChecks)})");
            check(window.CurrentPhaseForChecks.StartsWith(Text.T("sr.stateError").Split('{')[0]), $"in basso: l'account scelto con il suo errore ({window.CurrentPhaseForChecks})");
            save(window, "stato-invio-" + suffix);

            session.CancelAccount("muto");
            sync.Wait(TimeSpan.FromSeconds(15));
            window.RefreshForChecks();
            pump();
            check(window.IsVisible && window.ErrorTabForChecks == 1 && window.DetailsVisibleForChecks, "con un errore la finestra resta aperta, sulla scheda Errori");
            save(window, "stato-invio-errori-" + suffix);
            window.ToggleDetailsForChecks();
            pump();
            check(!window.DetailsVisibleForChecks, "Dettagli: si chiudono");
            save(window, "stato-invio-breve-" + suffix);
            window.Close();
            pump();

            // senza errori: a fine giro si chiude da sola
            var ok = new SyncStatusWindow(session, session.CancelAll);
            var only = session.SyncAllAsync(CancellationToken.None, lab.Silent);
            ok.Follow(closeWhenDone: true);
            ok.Show();
            pump();
            check(WaitFor(() => { ok.RefreshForChecks(); return session.States.First(s => s.AccountId == "muto").Phase == SyncPhase.Folders; }, pump), "giro di un account in corso");
            check(ok.IsVisible && ok.CurrentPhaseForChecks.Length > 0, $"in corso: {ok.CurrentPhaseForChecks}");
            // un annullo non è un errore: il giro finisce e la finestra si chiude
            session.CancelAccount("muto");
            only.Wait(TimeSpan.FromSeconds(15));
            check(WaitFor(() => { if (ok.IsVisible) ok.RefreshForChecks(); return !ok.IsVisible; }, pump, 5), "senza errori la finestra si chiude da sola");
        }
    }
}
