using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using DockPost.Engine;
using MimeKit;

namespace DockPost.Mail
{
    /// <summary>Stato di Invia/Ricevi di un account, per la finestra "Mostra stato".</summary>
    public sealed record AccountSyncState(string AccountId, bool Running, string Folder, int Done, int Total,
        DateTimeOffset? Finished, string? Error);

    /// <summary>
    /// Invia/Ricevi: Offline (Lavora offline), Posta in uscita, azioni fatte senza connessione portate sul server al
    /// ritorno, Aggiorna cartella, Annulla tutto, stato per account e messaggi segnati per il download.
    /// </summary>
    public sealed partial class MailSession
    {
        private volatile bool _workOffline;
        private CancellationTokenSource _work = new();
        private readonly ConcurrentDictionary<string, AccountSyncState> _states = new();

        /// <summary>
        /// Lavora offline: nessuna connessione. Si legge l'archivio locale; i messaggi scritti vanno in Posta in
        /// uscita; letto, spostamenti ed eliminazioni si fanno nell'archivio e arrivano al server al ritorno online.
        /// </summary>
        public bool WorkOffline
        {
            get => _workOffline;
            set { _workOffline = value; Changed?.Invoke(); }
        }

        /// <summary>Senza server: casella di prova o Lavora offline.</summary>
        public bool LocalOnly => Offline || _workOffline;

        /// <summary>Un messaggio non è partito ed è in Posta in uscita (senza connessione o per un errore di rete).</summary>
        public event Action<Draft>? Queued;

        /// <summary>Token del lavoro in corso: <see cref="CancelAll"/> lo annulla.</summary>
        private CancellationToken WorkToken => _work.Token;

        /// <summary>Annulla tutto: ferma sincronizzazione, download e invii in corso (riprendono al prossimo giro).</summary>
        public void CancelAll()
        {
            var old = Interlocked.Exchange(ref _work, new CancellationTokenSource());
            old.Cancel();
            foreach (var (id, s) in _states)
                if (s.Running) _states[id] = s with { Running = false, Folder = "", Error = null };
            Changed?.Invoke();
        }

        public IReadOnlyList<AccountSyncState> States =>
            Accounts.Items.Select(a => _states.TryGetValue(a.Id, out var s) ? s : new AccountSyncState(a.Id, false, "", 0, 0, null, null)).ToList();

        private void Track(SyncProgress p) =>
            _states[p.AccountId] = new AccountSyncState(p.AccountId, p.Done < p.Total, p.Folder, p.Done, p.Total,
                p.Done >= p.Total ? DateTimeOffset.Now : _states.TryGetValue(p.AccountId, out var s) ? s.Finished : null, null);

        private void TrackFailure(Account account, Exception ex) =>
            _states[account.Id] = new AccountSyncState(account.Id, false, "", 0, 0,
                _states.TryGetValue(account.Id, out var s) ? s.Finished : null, ex.Message);

        // ---- Posta in uscita -----------------------------------------------------------------------------

        /// <summary>Messaggi in Posta in uscita (tutti gli account).</summary>
        public int OutboxCount => Store.PendingOps().Count(o => o.Kind == PendingOp.Send);

        /// <summary>Azioni fatte offline che aspettano di arrivare al server (senza gli invii).</summary>
        public int PendingCount => Store.PendingOps().Count(o => o.Kind != PendingOp.Send);

        /// <summary>Mette il messaggio in Posta in uscita: parte con Invia tutti o con il prossimo Invia/Ricevi.</summary>
        private void Enqueue(Account account, Draft draft, MimeMessage message)
        {
            var outbox = Store.EnsureOutbox(account.Id);
            using var ms = new MemoryStream();
            message.WriteTo(ms);
            var from = message.From.Mailboxes.FirstOrDefault();
            var header = new MessageHeader(0, message.MessageId is { Length: > 0 } id ? "<" + id + ">" : null, message.InReplyTo,
                message.Subject ?? "", from?.Name ?? "", from?.Address ?? account.Email, Composer.ToText(message.To),
                Composer.ToText(message.Cc), DateTimeOffset.Now, true, false, false, ms.Length,
                message.Attachments.Any(), Blocks.Preview(message.TextBody ?? ""));
            uint uid = Store.AddLocal(outbox, header, ms.ToArray(), message.TextBody ?? "");
            Store.AddPendingOp(new PendingOp(0, account.Id, PendingOp.Send, outbox, uid,
                draft.Answers?.Folder, draft.Answers?.Uid, null, null, draft.DraftUid));
            Changed?.Invoke();
            Queued?.Invoke(draft);
        }

        /// <summary>Invia tutti: spedisce i messaggi in Posta in uscita. Restituisce quanti sono partiti.</summary>
        public async Task<int> SendAllAsync(CancellationToken cancel = default)
        {
            int sent = 0;
            foreach (var account in Accounts.Items.ToList())
                sent += await SendQueuedAsync(account, cancel);
            return sent;
        }

        private async Task<int> SendQueuedAsync(Account account, CancellationToken cancel)
        {
            if (_workOffline) return 0;
            int sent = 0;
            foreach (var op in Store.PendingOps(account.Id).Where(o => o.Kind == PendingOp.Send))
            {
                cancel.ThrowIfCancellationRequested();
                var row = Store.Messages(op.Folder).FirstOrDefault(r => r.Uid == op.Uid);
                if (row == null || Store.BodyPath(row.Id) is not { } path)
                {
                    // il messaggio è stato tolto dalla Posta in uscita (eliminato): non parte
                    Store.RemovePendingOp(op.Id);
                    continue;
                }
                if (Offline)
                {
                    // casella di prova: "parte" e finisce in Posta inviata
                    var sentFolder = Store.Folders(account.Id).FirstOrDefault(f => f.Kind == FolderKind.Sent);
                    if (sentFolder != null) Store.MoveLocal(op.Folder, op.Uid, sentFolder.Id);
                    else Store.RemoveUids(op.Folder, new[] { op.Uid });
                }
                else
                {
                    var client = Client(account);
                    var message = await MimeMessage.LoadAsync(path, cancel);
                    await client.SendAsync(message, cancel);
                    Store.RemoveUids(op.Folder, new[] { op.Uid });
                    if (op.Extra is { } draft)
                    {
                        try { await client.DeleteDraftAsync((uint)draft, cancel); } catch (Exception) { }
                    }
                    if (op.Target is { } folder && op.LocalUid is { } answered)
                    {
                        try { await client.MarkAnsweredAsync(folder, answered, cancel); } catch (Exception) { }
                    }
                }
                Store.RemovePendingOp(op.Id);
                sent++;
                Changed?.Invoke();
            }
            return sent;
        }

        // ---- Azioni fatte offline ------------------------------------------------------------------------

        /// <summary>Le azioni fatte offline si ricordano solo con un account vero (la casella di prova non ha server).</summary>
        private bool Remember => !Offline;

        private bool InOutbox(long folder) => Store.FolderById(folder)?.Kind == FolderKind.Outbox;

        /// <summary>
        /// Lo spostamento in attesa che ha portato qui il messaggio (cartella e UID locali), se è stato spostato
        /// offline: le azioni dopo valgono per il messaggio nella sua posizione sul server.
        /// </summary>
        private PendingOp? MovedHere(long folder, uint uid) =>
            Store.PendingOps().LastOrDefault(o => o.Kind == PendingOp.Move && o.Target == folder && o.LocalUid == uid);

        private void RememberFlags(Account account, MessageRow row, bool? seen, bool? flagged)
        {
            if (!Remember || InOutbox(row.FolderId)) return;
            var origin = MovedHere(row.FolderId, row.Uid);
            Store.AddPendingOp(new PendingOp(0, account.Id, PendingOp.Flags, origin?.Folder ?? row.FolderId, origin?.Uid ?? row.Uid,
                null, null, seen, flagged, null));
        }

        private void RememberMove(Account account, MessageRow row, long target, uint? localUid)
        {
            if (!Remember || InOutbox(row.FolderId)) return;
            if (MovedHere(row.FolderId, row.Uid) is { } earlier)
            {
                // spostato di nuovo prima di tornare online: sul server basta un solo spostamento
                Store.UpdatePendingOp(earlier with { Target = target, LocalUid = localUid });
                return;
            }
            Store.AddPendingOp(new PendingOp(0, account.Id, PendingOp.Move, row.FolderId, row.Uid, target, localUid, null, null, null));
        }

        private void RememberExpunge(Account account, MessageRow row)
        {
            if (!Remember || InOutbox(row.FolderId)) return;
            if (MovedHere(row.FolderId, row.Uid) is { } earlier)
            {
                Store.UpdatePendingOp(earlier with { Kind = PendingOp.Expunge, Target = null, LocalUid = null });
                return;
            }
            Store.AddPendingOp(new PendingOp(0, account.Id, PendingOp.Expunge, row.FolderId, row.Uid, null, null, null, null, null));
        }

        private void RememberReadAll(long folder)
        {
            if (!Remember || InOutbox(folder) || AccountOfFolder(folder) is not { } account) return;
            Store.AddPendingOp(new PendingOp(0, account.Id, PendingOp.ReadAll, folder, 0, null, null, null, null, null));
        }

        /// <summary>
        /// Porta sul server le azioni fatte offline: prima letto/contrassegnato (sul messaggio dov'era), poi
        /// spostamenti ed eliminazioni. Le copie locali dei messaggi spostati si tolgono: la sincronizzazione che
        /// segue le riprende dal server con l'UID vero.
        /// </summary>
        private async Task ReplayAsync(Account account, CancellationToken cancel)
        {
            if (LocalOnly) return;
            var ops = Store.PendingOps(account.Id).Where(o => o.Kind != PendingOp.Send).ToList();
            if (ops.Count == 0) return;
            var client = Client(account);
            foreach (var op in ops.OrderBy(o => o.Kind is PendingOp.Flags or PendingOp.ReadAll ? 0 : 1).ThenBy(o => o.Id))
            {
                cancel.ThrowIfCancellationRequested();
                try { await client.ReplayAsync(op, cancel); }
                catch (MailException ex) when (ex.Kind == MailErrorKind.Server) { /* messaggio non più sul server */ }
                if (op.Kind == PendingOp.Move && op.Target is { } target && op.LocalUid is { } local)
                    Store.RemoveUids(target, new[] { local });
                Store.RemovePendingOp(op.Id);
            }
            Changed?.Invoke();
        }

        // ---- Aggiorna cartella ---------------------------------------------------------------------------

        /// <summary>Aggiorna cartella: invia la posta in attesa dell'account e aggiorna solo quella cartella.</summary>
        public async Task RefreshFolderAsync(long folderId, CancellationToken cancel = default, bool headersOnly = false)
        {
            if (LocalOnly || AccountOfFolder(folderId) is not { } account || Store.FolderById(folderId) is not { Kind: not FolderKind.Outbox } folder) return;
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancel, WorkToken);
            try
            {
                await ReplayAsync(account, linked.Token);
                await SendQueuedAsync(account, linked.Token);
                await Task.Run(() => Client(account).SyncFolderAsync(folderId, new DirectProgress(Report), linked.Token), linked.Token);
                if (folder.Kind == FolderKind.Inbox) await ProcessNewMailAsync(account);
            }
            catch (OperationCanceledException) { }
            catch (Exception ex) { Fail(account, ex); }
            Changed?.Invoke();
            // "Scarica intestazioni": senza scaricare i messaggi completi in sottofondo
            if (!headersOnly) _ = PrefetchAllAsync();
        }

        private void Report(SyncProgress p)
        {
            Track(p);
            Progress?.Invoke(p);
        }

        private void Fail(Account account, Exception ex)
        {
            TrackFailure(account, ex);
            Failed?.Invoke(account, ex);
        }

        // ---- Solo intestazioni e messaggi segnati -------------------------------------------------------

        /// <summary>Preferenze download dell'account: solo intestazioni o messaggi completi.</summary>
        public void SetHeadersOnly(Account account, bool headersOnly)
        {
            account.HeadersOnly = headersOnly;
            Accounts.Save();
            Changed?.Invoke();
            if (!headersOnly) _ = PrefetchAllAsync();
        }

        /// <summary>Segna (o toglie il segno) per scaricare il messaggio completo.</summary>
        public void MarkForDownload(IEnumerable<MessageRow> rows, bool on)
        {
            foreach (var group in rows.GroupBy(r => AccountOfFolder(r.FolderId)?.Id))
                if (group.Key != null) Store.SetDownloadMarks(group.Key, group.Select(r => r.Key), on);
            Changed?.Invoke();
        }

        /// <summary>
        /// Elabora intestazioni contrassegnate: scarica il contenuto dei messaggi segnati (delle cartelle indicate o di
        /// tutte) e toglie il segno. Restituisce quanti ne ha scaricati.
        /// </summary>
        public async Task<int> ProcessMarkedAsync(IReadOnlyCollection<long>? folders = null, CancellationToken cancel = default)
        {
            if (LocalOnly) return 0;
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancel, WorkToken);
            int done = 0;
            foreach (var account in Accounts.Items.ToList())
            {
                var rows = Store.MarkedForDownload(account.Id, folders);
                for (int i = 0; i < rows.Count; i++)
                {
                    Report(new SyncProgress(account.Id, rows[i].Subject, i, rows.Count));
                    try
                    {
                        await Client(account).BodyAsync(rows[i], linked.Token);
                        done++;
                    }
                    catch (OperationCanceledException) { break; }
                    catch (MailException ex) when (ex.Kind == MailErrorKind.Server) { }
                    catch (Exception ex) { Fail(account, ex); break; }
                }
                if (rows.Count > 0) Report(new SyncProgress(account.Id, "", rows.Count, rows.Count));
            }
            Store.CleanDownloadMarks();
            Changed?.Invoke();
            return done;
        }
    }
}
