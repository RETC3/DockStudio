using System;
using System.Collections.Concurrent;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using DockPost.Engine;

namespace DockPost.Mail
{
    /// <summary>
    /// Ricevi la posta appena arriva: per ogni account una <see cref="InboxWatcher"/> tiene d'occhio la Posta in
    /// arrivo e, quando il server avvisa, si scarica subito solo quella cartella (con regole, avviso e icona). Le
    /// altre cartelle restano al giro di Invia/Ricevi automatico.
    /// </summary>
    public sealed partial class MailSession
    {
        private readonly ConcurrentDictionary<string, (InboxWatcher Watcher, CancellationTokenSource Stop)> _watchers = new();
        private readonly ConcurrentDictionary<string, byte> _inboxPending = new();
        private volatile bool _instant;

        /// <summary>Per le prove: attese più brevi del normale.</summary>
        internal Func<Func<CancellationToken, Task<MailKit.Net.Imap.ImapClient>>, InboxWatcher> WatcherFactory { get; set; } =
            connect => new InboxWatcher(connect);

        /// <summary>Quanto aspettare dopo l'avviso prima di scaricare: più messaggi insieme diventano un giro solo.</summary>
        internal TimeSpan ArrivalDelay { get; set; } = TimeSpan.FromSeconds(1);

        /// <summary>Accesa: la posta arriva appena il server la riceve. Si spegne da sola con Lavora offline.</summary>
        public bool InstantMail
        {
            get => _instant;
            set { _instant = value; UpdateWatchers(); }
        }

        /// <summary>Gli account in ascolto ora (per le prove e per lo stato).</summary>
        public int WatchedAccounts => _watchers.Count;

        public InboxWatcher? WatcherOf(string accountId) => _watchers.TryGetValue(accountId, out var w) ? w.Watcher : null;

        /// <summary>Accende o spegne la sorveglianza per account: dopo aggiunte, rimozioni, Offline e cambio dell'opzione.</summary>
        public void UpdateWatchers()
        {
            var wanted = _instant && !LocalOnly && !AutomaticHeld && !_life.IsCancellationRequested
                ? Accounts.Items.Select(a => a.Id).ToHashSet() : new System.Collections.Generic.HashSet<string>();
            foreach (var id in _watchers.Keys.Where(id => !wanted.Contains(id)).ToList()) StopWatcher(id);
            foreach (var account in Accounts.Items.Where(a => wanted.Contains(a.Id) && !_watchers.ContainsKey(a.Id)))
            {
                var acc = account;
                var watcher = WatcherFactory(cancel => Client(acc).ConnectAsync(cancel));
                var stop = CancellationTokenSource.CreateLinkedTokenSource(_life.Token);
                watcher.Arrived += () => OnArrived(acc.Id);
                if (!_watchers.TryAdd(acc.Id, (watcher, stop))) { stop.Dispose(); continue; }
                _ = Task.Run(() => watcher.RunAsync(stop.Token));
            }
        }

        private void StopWatcher(string accountId)
        {
            if (_watchers.TryRemove(accountId, out var w))
            {
                try { w.Stop.Cancel(); } catch (ObjectDisposedException) { }
            }
        }

        /// <summary>Il server ha avvisato: dopo un attimo si scarica la Posta in arrivo di quell'account.</summary>
        private void OnArrived(string accountId)
        {
            if (!_inboxPending.TryAdd(accountId, 0)) return; // c'è già un giro in arrivo
            _ = Task.Run(async () =>
            {
                try
                {
                    await Task.Delay(ArrivalDelay, _life.Token);
                    _inboxPending.TryRemove(accountId, out _);
                    await FetchInboxAsync(accountId);
                }
                catch (OperationCanceledException) { }
                finally { _inboxPending.TryRemove(accountId, out _); }
            });
        }

        /// <summary>Solo la Posta in arrivo: niente Posta in uscita né altre cartelle, perché deve essere un attimo.</summary>
        public async Task FetchInboxAsync(string accountId)
        {
            if (LocalOnly || Accounts.Find(accountId) is not { } account) return;
            var inbox = Store.Folders(account.Id).FirstOrDefault(f => f.Kind == FolderKind.Inbox);
            if (inbox == null) return;
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(_life.Token, WorkToken);
            try
            {
                await Task.Run(() => Client(account).SyncFolderAsync(inbox.Id, null, linked.Token), linked.Token);
                await ProcessNewMailAsync(account);
                Changed?.Invoke();
                _ = PrefetchAllAsync();
            }
            catch (OperationCanceledException) { }
            catch (Exception) { /* al prossimo avviso o al giro di Invia/Ricevi; gli errori li mostra quello */ }
        }
    }
}
