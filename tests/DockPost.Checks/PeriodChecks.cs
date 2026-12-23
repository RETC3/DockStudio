using System;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Threading;
using Avalonia.Controls;
using DockPost.Engine;
using DockPost.Views;

namespace DockPost.Checks
{
    /// <summary>Il periodo di posta da sincronizzare: scelto aggiungendo l'account, chiesto al server e mostrato per intero.</summary>
    internal static class PeriodChecks
    {
        public static void Run(Action<bool, string> check, Func<string, string> tempFolder)
        {
            check(Account.Periods.SequenceEqual(new[] { 30, 90, 365, 730, 1095, 0 }) && Account.Periods.Contains(new Account().DaysToKeep), "periodi: 30 e 90 giorni, 1, 2 e 3 anni, tutta");
            foreach (var days in new[] { 730, 0 })
            {
                using var server = new InstantMailChecks.FakeImap(idle: false) { Mailbox = true, Count = 7200 };
                var account = InstantMailChecks.AccountFor(server, "periodo" + days);
                account.DaysToKeep = days;
                var secrets = new MemorySecretStore();
                secrets.Write(account.SecretKey, "prova");
                var store = new MailStore(tempFolder("periodo" + days));
                var client = new MailClient(account, store, secrets, null);
                client.SyncAsync(null, CancellationToken.None).Wait(30000);
                var inbox = store.Folders(account.Id).Single(f => f.Kind == FolderKind.Inbox).Id;
                var since = DateTime.Today.AddDays(-days).ToString("d-MMM-yyyy", CultureInfo.InvariantCulture);
                check(server.Saw(c => c.Contains("SEARCH") && c.Contains("SINCE " + since)) == (days > 0), days > 0 ? $"due anni: al server si chiede la posta dal {since}" : "tutta la posta: nessuna data");
                int first = store.Uids(inbox).Count;
                client.SyncAsync(null, CancellationToken.None).Wait(30000);
                client.SyncAsync(null, CancellationToken.None).Wait(30000);
                check(first == 5000 && store.Uids(inbox).Count == 7200, $"oltre 5000 messaggi: arrivano tutti ({first}, poi {store.Uids(inbox).Count})");
                client.DisposeAsync().AsTask().Wait(3000);
            }
        }

        public static void Windows(Action<bool, string> check, Action pump, Action<Window, string> save, string suffix)
        {
            var session = App.CreateSession(new StartOptions(true, Automatic: false));
            var window = new AccountWindow(session);
            window.Show();
            window.ShowFormForChecks("imap", "giulia@example.com");
            pump();
            check(window.Period == 90, "account nuovo: 90 giorni se non si sceglie altro");
            window.PeriodForChecks.SelectedIndex = 4;
            window.ShowFormForChecks("google", "giulia@gmail.com");
            pump();
            check(window.Period == 1095, "tre anni: la scelta resta cambiando tipo di account");
            save(window, "account-periodo-" + suffix);
            window.Close();

            // un elenco con anni di posta
            var inbox = session.Store.FolderIdsOfKind(FolderKind.Inbox)[0];
            const int many = 30000;
            session.Store.AddMessages(inbox, Enumerable.Range(1, many).Select(i => new MessageHeader((uint)(i + 1000), $"<molti{i}@example.com>", null, "Messaggio " + i, "Anna " + i % 200,
                "anna@example.com", "giulia@example.com", "", DateTimeOffset.Now.AddMinutes(-i * 50), true, false, false, 2000, false, "Anteprima del messaggio numero " + i)));
            var main = new MainWindow(session, new StartOptions(true, Automatic: false)) { Width = 1280, Height = 800 };
            main.Show();
            pump();
            main.OpenFolderForChecks(session.Store.FolderById(inbox)!);
            pump();
            var watch = Stopwatch.StartNew();
            main.RefreshAll();
            pump();
            check(main.MessageCount >= many && watch.ElapsedMilliseconds < 3000, $"30000 messaggi: tutti nell'elenco ({main.MessageCount}, {watch.ElapsedMilliseconds} ms)");
            main.Close();
            pump();
            session.DisposeAsync().AsTask().Wait(3000);
        }
    }
}
