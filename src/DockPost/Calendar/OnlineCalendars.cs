using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using DockPost.Engine;
using DockPost.Engine.Calendars;
using DockPost.Mail;

namespace DockPost.Calendars
{
    public enum OnlineProblem { None, SignIn, Network, Busy, Other }

    /// <summary>Come sta il calendario online di un account.</summary>
    public sealed record OnlineState(bool Working, DateTime? Updated, OnlineProblem Problem, string Detail, int Waiting);

    /// <summary>
    /// I calendari Microsoft degli account: collegarli, tenerli aggiornati mentre DockPost è attivo, scollegarli.
    /// Tutto fuori dal filo dell'interfaccia; un problema qui non tocca la posta.
    /// </summary>
    public sealed class OnlineCalendars : IDisposable
    {
        private static readonly TimeSpan Every = TimeSpan.FromMinutes(1);
        private readonly MailSession _mail;
        private readonly ConcurrentDictionary<string, CalendarAccountSync> _syncs = new();
        private readonly ConcurrentDictionary<string, OnlineState> _states = new();
        private readonly ConcurrentDictionary<string, DateTime> _notBefore = new();
        private readonly ConcurrentDictionary<string, byte> _running = new();
        private readonly List<SyncNotice> _notices = new();
        private readonly CancellationTokenSource _life = new();
        private Timer? _timer;

        public OnlineCalendars(MailSession mail)
        {
            _mail = mail;
            Consent = (account, cancel) => mail.Microsoft is { IsConfigured: true } ms ? ms.ConsentCalendarAsync(account.UserName, cancel) : throw new InvalidOperationException(Text.T("account.microsoftUnavailable"));
            Token = (account, cancel) => mail.Microsoft is { } ms ? ms.CalendarTokenAsync(account.UserName, cancel) : throw new SignInRequiredException("Microsoft");
        }

        /// <summary>L'accesso nel browser e il gettone: nei controlli non c'è Microsoft.</summary>
        internal Func<Account, CancellationToken, Task> Consent { get; set; }
        internal Func<Account, CancellationToken, Task<string>> Token { get; set; }
        internal HttpMessageHandler? Handler { get; set; }

        /// <summary>Stato o avvisi cambiati. Arriva da qualsiasi thread.</summary>
        public event Action? Changed;

        public IReadOnlyList<Account> Available => _mail.Accounts.Items.Where(a => a is { Local: false, Auth: AuthKind.Microsoft }).ToList();

        public bool IsConnected(Account account) => _mail.Calendar.Calendars().Any(c => c.AccountId == account.Id);

        public OnlineState StateOf(string accountId) => _states.GetValueOrDefault(accountId) ?? new OnlineState(false, null, OnlineProblem.None, "", 0);

        /// <summary>Gli avvisi non ancora letti (cambiato qui e online, rifiutato…).</summary>
        public IReadOnlyList<SyncNotice> Notices { get { lock (_notices) return _notices.ToList(); } }

        public void ClearNotices() { lock (_notices) _notices.Clear(); Changed?.Invoke(); }

        private CalendarAccountSync Sync(Account account) =>
            _syncs.GetOrAdd(account.Id, _ => new CalendarAccountSync(_mail.Calendar, account.Id, cancel => Token(account, cancel), Handler));

        /// <summary>Ogni minuto, e poco dopo ogni modifica fatta qui.</summary>
        public void Start()
        {
            _timer ??= new Timer(_ => _ = Tick(), null, TimeSpan.FromSeconds(4), Every);
            _ = Task.Run(() => { try { _mail.Calendar.Changed += Edited; } catch (Exception) { /* un calendario illeggibile lo dice la sua pagina */ } });
        }

        private void Edited()
        {
            try { if (_timer != null && Available.Any(a => _mail.Calendar.HasPending(a.Id))) _timer.Change(TimeSpan.FromSeconds(2), Every); }
            catch (Exception) { /* DockPost si sta chiudendo */ }
        }

        private async Task Tick()
        {
            // rete a consumo: partono solo le modifiche fatte qui
            try { if (!_mail.AutomaticHeld || Available.Any(a => _mail.Calendar.HasPending(a.Id))) await SyncAsync(false); } catch (Exception) { /* lo stato è già aggiornato */ }
        }

        /// <summary>Aggiorna gli account collegati. Con <paramref name="full"/> (Sincronizza) anche i calendari secondari e chi stava aspettando.</summary>
        public Task SyncAsync(bool full) => Task.Run(async () =>
        {
            if (_mail.WorkOffline || _mail.Offline && Handler == null || _life.IsCancellationRequested) return;
            await Task.WhenAll(Available.Where(IsConnected).Where(a => full || _notBefore.GetValueOrDefault(a.Id) <= DateTime.UtcNow).Select(a => SyncOne(a, full)));
        });

        private async Task SyncOne(Account account, bool full)
        {
            // un giro lento non se ne accumula un altro dietro
            if (!_running.TryAdd(account.Id, 0)) return;
            var before = StateOf(account.Id);
            try
            {
                if (full || before.Updated == null) Set(account.Id, before with { Working = true });
                var notices = await Sync(account).SyncAsync(full, _life.Token);
                _notBefore.TryRemove(account.Id, out _);
                lock (_notices) _notices.AddRange(notices);
                Set(account.Id, new OnlineState(false, DateTime.Now, OnlineProblem.None, "", _mail.Calendar.CountPending(account.Id)), notices.Count > 0);
            }
            // DockPost si chiude, o l'account è stato scollegato intanto
            catch (OperationCanceledException) when (_life.IsCancellationRequested || !_syncs.ContainsKey(account.Id)) { }
            catch (Exception ex)
            {
                var (problem, detail) = Explain(ex);
                // senza accesso non si insiste ogni minuto; Sincronizza riprova subito
                if (ex is GraphBusyException busy) _notBefore[account.Id] = DateTime.UtcNow + busy.Wait;
                else if (problem is OnlineProblem.SignIn or OnlineProblem.Other) _notBefore[account.Id] = DateTime.UtcNow + TimeSpan.FromMinutes(5);
                Set(account.Id, new OnlineState(false, before.Updated, problem, detail, _mail.Calendar.CountPending(account.Id)));
            }
            finally { _running.TryRemove(account.Id, out _); }
        }

        private void Set(string accountId, OnlineState state, bool always = false)
        {
            var old = StateOf(accountId);
            _states[accountId] = state;
            // ogni minuto cambia solo l'ora: si dice lo stesso, ma senza rileggere niente
            if (always || old != state) Changed?.Invoke();
        }

        internal static (OnlineProblem Problem, string Detail) Explain(Exception ex) => ex switch
        {
            SignInRequiredException or GraphException { NeedsSignIn: true } => (OnlineProblem.SignIn, ex.Message),
            GraphBusyException => (OnlineProblem.Busy, ""),
            HttpRequestException or TaskCanceledException or TimeoutException => (OnlineProblem.Network, ex.Message),
            _ => (OnlineProblem.Other, ex.Message),
        };

        /// <summary>Chiede il permesso nel browser e scarica i calendari. Se qualcosa non va l'account resta scollegato.</summary>
        public Task ConnectAsync(Account account, CancellationToken cancel) => Task.Run(async () =>
        {
            await Consent(account, cancel);
            _notBefore.TryRemove(account.Id, out _);
            bool known = IsConnected(account);
            try
            {
                var notices = await Sync(account).SyncAsync(true, cancel);
                lock (_notices) _notices.AddRange(notices);
                Set(account.Id, new OnlineState(false, DateTime.Now, OnlineProblem.None, "", 0), always: true);
            }
            catch (Exception) when (!known)
            {
                _mail.Calendar.Disconnect(account.Id);
                throw;
            }
        });

        public int Waiting(Account account) => _mail.Calendar.CountPending(account.Id);

        /// <summary>Toglie i calendari dal computer; online non cambia niente.</summary>
        public void Disconnect(Account account)
        {
            if (_syncs.TryRemove(account.Id, out var sync)) sync.Stop();
            _states.TryRemove(account.Id, out _);
            _notBefore.TryRemove(account.Id, out _);
            _mail.Calendar.Disconnect(account.Id);
            Changed?.Invoke();
        }

        /// <summary>Risponde a un invito nel calendario online; false se lì non c'è.</summary>
        public Task<bool> RespondAsync(Account account, Invitation invitation, InviteResponse response, bool sendReply) =>
            Task.Run(() => Sync(account).RespondAsync(invitation, response, sendReply, _life.Token));

        public void Dispose()
        {
            _life.Cancel();
            _timer?.Dispose();
        }
    }
}
