using System;
using System.Collections.Generic;
using System.Collections.Concurrent;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using DockPost.Engine;
using MimeKit;

namespace DockPost.Mail
{
    /// <summary>
    /// Tutto quello che l'interfaccia usa della posta: gli account, l'archivio locale, una connessione per account,
    /// la sincronizzazione e le azioni sui messaggi. In modalità prova (<see cref="Offline"/>) lavora solo
    /// sull'archivio locale, senza server.
    /// </summary>
    public sealed partial class MailSession : IAsyncDisposable
    {
        private readonly ConcurrentDictionary<string, MailClient> _clients = new();
        private int _syncing;
        private int _prefetching;
        private readonly CancellationTokenSource _life = new();

        /// <summary>Quanti messaggi scaricare in sottofondo per account a ogni giro (dopo ogni sincronizzazione).</summary>
        public const int PrefetchBatch = 400;

        public MailSession(string dataFolder, ISecretStore secrets, MicrosoftSignIn? microsoft, bool offline = false)
        {
            DataFolder = dataFolder;
            Secrets = secrets;
            Microsoft = microsoft;
            Offline = offline;
            Accounts = new AccountList(Path.Combine(dataFolder, "accounts.json"));
            Signatures = new SignatureList(Path.Combine(dataFolder, "signatures.json"));
            Signatures.Migrate(Accounts);
            Store = new MailStore(Path.Combine(dataFolder, "mail"));
        }

        public string DataFolder { get; }
        public ISecretStore Secrets { get; }
        public MicrosoftSignIn? Microsoft { get; }
        public bool Offline { get; }
        public AccountList Accounts { get; }
        public SignatureList Signatures { get; }
        public MailStore Store { get; }

        private readonly object _calendarGate = new();
        private DockPost.Engine.Calendars.CalendarStore? _calendar;

        /// <summary>
        /// I calendari sul computer. Si aprono la prima volta che servono: un problema lì non deve impedire di leggere
        /// la posta. Il primo calendario si crea da solo.
        /// </summary>
        public DockPost.Engine.Calendars.CalendarStore Calendar
        {
            get
            {
                lock (_calendarGate)
                {
                    if (_calendar != null) return _calendar;
                    var store = new DockPost.Engine.Calendars.CalendarStore(Path.Combine(DataFolder, "calendar"));
                    if (store.Calendars().Count == 0) store.AddCalendar(DockPost.Text.T("calendar.default"), "#0897A8");
                    return _calendar = store;
                }
            }
        }

        private DockPost.Calendars.OnlineCalendars? _online;

        /// <summary>I calendari Microsoft collegati.</summary>
        public DockPost.Calendars.OnlineCalendars Online { get { lock (_calendarGate) return _online ??= new DockPost.Calendars.OnlineCalendars(this); } }

        /// <summary>L'archivio è cambiato (posta nuova, letti, spostati): l'interfaccia ricarica. Arriva da qualsiasi thread.</summary>
        public event Action? Changed;

        /// <summary>Un'operazione in background non è riuscita (account, errore).</summary>
        public event Action<Account, Exception>? Failed;

        public event Action<SyncProgress>? Progress;

        public bool IsSyncing => Volatile.Read(ref _syncing) > 0;

        public MailClient Client(Account account) =>
            _clients.GetOrAdd(account.Id, _ => new MailClient(account, Store, Secrets, Microsoft));

        private MailClient? ClientFor(long folderId)
        {
            if (LocalOnly) return null;
            var folder = Store.FolderById(folderId);
            // la Posta in uscita esiste solo nell'archivio
            if (folder?.Kind == FolderKind.Outbox) return null;
            var account = folder == null ? null : Accounts.Find(folder.AccountId);
            // un archivio solo su questo computer non ha un server
            return account is null or { Local: true } ? null : Client(account);
        }

        public Account? AccountOfFolder(long folderId) =>
            Store.FolderById(folderId) is { } f ? Accounts.Find(f.AccountId) : null;

        // ---- Account -------------------------------------------------------------------------------------

        public void AddAccount(Account account, string? password)
        {
            if (password != null) Secrets.Write(account.SecretKey, password);
            Accounts.Add(account);
            _clients.TryRemove(account.Id, out _);
            // impostazioni cambiate: l'ascolto ricomincia con quelle nuove
            StopWatcher(account.Id);
            UpdateWatchers();
            Changed?.Invoke();
        }

        public async Task RemoveAccountAsync(Account account)
        {
            StopWatcher(account.Id);
            if (_clients.TryRemove(account.Id, out var client)) await client.DisposeAsync();
            Secrets.Delete(account.SecretKey);
            if (account.Auth == AuthKind.Microsoft)
            {
                try { await Task.Run(() => Online.Disconnect(account)); } catch (Exception) { /* un calendario illeggibile non impedisce di togliere l'account */ }
            }
            if (account.Auth == AuthKind.Microsoft && Microsoft != null)
            {
                try { await Microsoft.SignOutAsync(account.UserName); } catch { /* la cache verrà ripulita al prossimo accesso */ }
            }
            Accounts.Remove(account.Id);
            await Task.Run(() => Store.RemoveAccount(account.Id));
            Changed?.Invoke();
        }

        // ---- Sincronizzazione ----------------------------------------------------------------------------

        /// <summary>Invia/Ricevi per tutti gli account, insieme. Gli errori arrivano con <see cref="Failed"/>.</summary>
        public async Task SyncAllAsync(CancellationToken cancel, Account? only = null)
        {
            if (LocalOnly || Interlocked.Increment(ref _syncing) > 1)
            {
                if (!LocalOnly) Interlocked.Decrement(ref _syncing);
                return;
            }
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancel, WorkToken);
            var token = linked.Token;
            var accounts = Accounts.Items.Where(a => only == null || a.Id == only.Id).ToList();
            _run = new SyncRun(DateTimeOffset.Now, accounts.Select(a => a.Id).ToList());
            try
            {
                await Task.WhenAll(accounts.Select(async account =>
                {
                    // ogni account si può fermare da solo (Annulla attività)
                    using var mine = CancellationTokenSource.CreateLinkedTokenSource(token);
                    _accountWork[account.Id] = mine;
                    var own = mine.Token;
                    try
                    {
                        Begin(account, SyncPhase.Connecting);
                        // Invia/Ricevi: prima le azioni fatte offline e la Posta in uscita, poi la posta nuova
                        Begin(account, SyncPhase.Pending);
                        await ReplayAsync(account, own);
                        Begin(account, SyncPhase.Outbox);
                        await SendQueuedAsync(account, own);
                        Begin(account, SyncPhase.Folders);
                        int added = await Task.Run(() => Client(account).SyncAsync(new DirectProgress(Report), own), own);
                        Changed?.Invoke();
                        // conversazioni ignorate, mittenti bloccati e regole sulla posta appena arrivata
                        Begin(account, SyncPhase.NewMail);
                        if (await ProcessNewMailAsync(account) > 0) Changed?.Invoke();
                    }
                    catch (OperationCanceledException)
                    {
                        _states[account.Id] = StateOf(account.Id) with { Cancelled = true };
                    }
                    catch (Exception ex)
                    {
                        Fail(account, ex);
                    }
                    finally
                    {
                        _accountWork.TryRemove(new KeyValuePair<string, CancellationTokenSource>(account.Id, mine));
                        End(account);
                        Changed?.Invoke();
                    }
                }));
            }
            finally
            {
                Interlocked.Decrement(ref _syncing);
                Changed?.Invoke();
            }
            _ = PrefetchAllAsync();
        }

        /// <summary>
        /// Dopo la sincronizzazione: scarica il contenuto dei messaggi non ancora aperti, per cercare anche nel testo.
        /// Un giro alla volta; a fine giro l'elenco si aggiorna (una ricerca in corso trova i nuovi risultati).
        /// </summary>
        private async Task PrefetchAllAsync()
        {
            if (AutomaticHeld) return;
            if (LocalOnly || Interlocked.Increment(ref _prefetching) > 1)
            {
                if (!LocalOnly) Interlocked.Decrement(ref _prefetching);
                return;
            }
            try
            {
                using var linked = CancellationTokenSource.CreateLinkedTokenSource(_life.Token, WorkToken, _background.Token);
                var cancel = linked.Token;
                int total = 0;
                // con "solo intestazioni" il contenuto si scarica aprendo il messaggio o con Elabora intestazioni contrassegnate
                foreach (var account in Accounts.Items.Where(a => !a.HeadersOnly).ToList())
                {
                    try { total += await Task.Run(() => Client(account).PrefetchBodiesAsync(PrefetchBatch, cancel), cancel); }
                    catch (OperationCanceledException) { return; }
                    catch { /* riprova al prossimo giro; gli errori di connessione li segnala già la sincronizzazione */ }
                }
                if (total > 0) Changed?.Invoke();
            }
            finally { Interlocked.Decrement(ref _prefetching); }
        }

        private sealed class DirectProgress : IProgress<SyncProgress>
        {
            private readonly Action<SyncProgress> _report;
            public DirectProgress(Action<SyncProgress> report) => _report = report;
            public void Report(SyncProgress value) => _report(value);
        }

        // ---- Azioni --------------------------------------------------------------------------------------

        /// <summary>Messaggio completo: dall'archivio se c'è, altrimenti dal server.</summary>
        public async Task<MessageContent?> OpenAsync(MessageRow row, CancellationToken cancel)
        {
            var path = Store.BodyPath(row.Id);
            if (path == null)
            {
                var client = ClientFor(row.FolderId);
                if (client == null) return null;
                path = await client.BodyAsync(row, cancel);
            }
            return await Task.Run(() => MessageContent.Load(path), cancel);
        }

        public Task SetFlagsAsync(MessageRow row, bool? seen, bool? flagged) => SetFlagsAsync(new[] { row }, seen, flagged);

        /// <summary>Elimina (nel Cestino, o per sempre dal Cestino). Restituisce true se è sparito per sempre.</summary>
        public Task<bool> DeleteAsync(MessageRow row, bool permanent = false) => DeleteAsync(new[] { row }, permanent);

        private bool DeleteHere(MessageRow row, bool permanent)
        {
            var account = AccountOfFolder(row.FolderId);
            var trash = account == null ? null : Store.Folders(account.Id).FirstOrDefault(f => f.Kind == FolderKind.Trash);
            bool gone = permanent || trash == null || trash.Id == row.FolderId;
            // senza server (offline o casella di prova): nel Cestino dell'archivio, come farebbe il server
            if (gone)
            {
                if (account != null && Store.FolderById(row.FolderId)?.Kind == FolderKind.Outbox) DropFromOutbox(row);
                else if (account != null) RememberExpunge(account, row);
                Store.RemoveUids(row.FolderId, new[] { row.Uid });
            }
            else if (Store.FolderById(row.FolderId)?.Kind == FolderKind.Outbox)
            {
                // dalla Posta in uscita non parte più: va nel Cestino come un messaggio qualsiasi
                DropFromOutbox(row);
                Store.MoveLocal(row.FolderId, row.Uid, trash!.Id);
            }
            else
            {
                var local = Store.MoveLocal(row.FolderId, row.Uid, trash!.Id);
                RememberMove(account!, row, trash.Id, local);
            }
            return gone;
        }

        /// <summary>Sposta nella cartella di un certo tipo dello stesso account (Archivio, Indesiderata, Posta in arrivo).</summary>
        public async Task<FolderInfo?> MoveToKindAsync(MessageRow row, FolderKind kind)
        {
            var account = AccountOfFolder(row.FolderId);
            var target = account == null ? null : Store.Folders(account.Id).FirstOrDefault(f => f.Kind == kind);
            if (target == null || target.Id == row.FolderId) return null;
            await MoveAsync(row, target.Id);
            return target;
        }

        public async Task MarkAllReadAsync(IReadOnlyCollection<long> folders)
        {
            foreach (var folder in folders)
            {
                var client = ClientFor(folder);
                if (client == null)
                {
                    Store.ApplyFlags(folder, Store.Messages(folder).Select(r => (r.Uid, true, r.Flagged, r.Answered)));
                    RememberReadAll(folder);
                }
                else
                {
                    try { await client.MarkAllReadAsync(folder, CancellationToken.None); }
                    catch (Exception ex) when (AccountOfFolder(folder) is { } a) { Failed?.Invoke(a, ex); }
                }
            }
            Changed?.Invoke();
        }

        public Task MoveAsync(MessageRow row, long targetFolder) => MoveAsync(new[] { row }, targetFolder);

        private void MoveHere(MessageRow row, long targetFolder)
        {
            bool fromOutbox = Store.FolderById(row.FolderId)?.Kind == FolderKind.Outbox;
            if (fromOutbox) DropFromOutbox(row);
            var local = Store.MoveLocal(row.FolderId, row.Uid, targetFolder);
            if (!fromOutbox && AccountOfFolder(row.FolderId) is { } owner) RememberMove(owner, row, targetFolder, local);
        }

        /// <summary>
        /// Invia. Restituisce false se il messaggio è rimasto in Posta in uscita: offline, o senza connessione al
        /// server (partirà con Invia tutti o con il prossimo Invia/Ricevi).
        /// </summary>
        public async Task<bool> SendAsync(Draft draft, CancellationToken cancel)
        {
            var account = Accounts.Find(draft.AccountId) ?? throw new InvalidOperationException("account");
            var message = Composer.Build(draft, account);
            if (_workOffline)
            {
                Enqueue(account, draft, message);
                return false;
            }
            if (Offline) return true;
            var client = Client(account);
            try { await client.SendAsync(message, cancel); }
            catch (MailException ex) when (ex.Kind == MailErrorKind.Network)
            {
                Enqueue(account, draft, message);
                return false;
            }
            if (draft.DraftUid is { } saved)
            {
                try { await client.DeleteDraftAsync(saved, cancel); }
                catch (Exception) { /* la bozza resta in Bozze: non è un errore di invio */ }
            }
            if (draft.Answers is { } answered)
            {
                try { await client.MarkAnsweredAsync(answered.Folder, answered.Uid, cancel); }
                catch (Exception) { /* il messaggio è partito; il segno "risposto" non è essenziale */ }
            }
            Changed?.Invoke();
            return true;
        }

        /// <summary>
        /// Invia un messaggio già pronto (la risposta a un invito). Senza connessione va in Posta in uscita: false.
        /// </summary>
        public async Task<bool> SendPreparedAsync(Account account, MimeKit.MimeMessage message, CancellationToken cancel)
        {
            var draft = new Draft { AccountId = account.Id };
            if (_workOffline) { Enqueue(account, draft, message); return false; }
            if (Offline) { SentForChecks = message; return true; }
            try { await Client(account).SendAsync(message, cancel); }
            catch (MailException ex) when (ex.Kind == MailErrorKind.Network) { Enqueue(account, draft, message); return false; }
            Changed?.Invoke();
            return true;
        }

        /// <summary>Casella di prova: l'ultima risposta "partita".</summary>
        internal MimeKit.MimeMessage? SentForChecks { get; private set; }

        /// <summary>Il messaggio esce dalla Posta in uscita (eliminato o spostato): non partirà più.</summary>
        private void DropFromOutbox(MessageRow row)
        {
            foreach (var op in Store.PendingOps().Where(o => o.Kind == PendingOp.Send && o.Folder == row.FolderId && o.Uid == row.Uid))
                Store.RemovePendingOp(op.Id);
        }

        /// <summary>Salva la bozza nella cartella Bozze dell'account (anche senza destinatari).</summary>
        public async Task SaveDraftAsync(Draft draft, CancellationToken cancel)
        {
            var account = Accounts.Find(draft.AccountId) ?? throw new InvalidOperationException("account");
            var message = Composer.Build(draft, account, forDraft: true);
            if (LocalOnly) return;
            draft.DraftUid = await Client(account).SaveDraftAsync(message, draft.DraftUid, cancel);
            Changed?.Invoke();
        }

        public async Task DiscardDraftAsync(Draft draft)
        {
            if (LocalOnly || draft.DraftUid is not { } uid || Accounts.Find(draft.AccountId) is not { } account) return;
            try { await Client(account).DeleteDraftAsync(uid, CancellationToken.None); } catch (Exception) { }
            draft.DraftUid = null;
            Changed?.Invoke();
        }

        public async ValueTask DisposeAsync()
        {
            _life.Cancel();
            Metered?.Dispose();
            _online?.Dispose();
            foreach (var c in _clients.Values) await c.DisposeAsync();
            _clients.Clear();
        }
    }
}
