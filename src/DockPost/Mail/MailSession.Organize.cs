using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using DockPost.Engine;

namespace DockPost.Mail
{
    /// <summary>Organizzare la posta: categorie, Completa, Ignora, Pulisci, mittenti bloccati, regole e azioni rapide.</summary>
    public sealed partial class MailSession
    {
        /// <summary>Le regole attive (dalle impostazioni); lette a ogni sincronizzazione.</summary>
        public Func<IReadOnlyList<MailRule>> Rules { get; set; } = () => Array.Empty<MailRule>();

        /// <summary>Mittenti bloccati (indirizzi o domini "@esempio.it", in minuscolo).</summary>
        public Func<IReadOnlyCollection<string>> BlockedSenders { get; set; } = () => Array.Empty<string>();

        /// <summary>Quanti giorni prima dell'ultimo giro guardare: la posta più vecchia ricaricata non passa dalle regole.</summary>
        private static readonly TimeSpan RulesGrace = TimeSpan.FromDays(3);

        // ---- Categorie e Completa --------------------------------------------------------------------------

        public void SetCategory(MessageRow row, string category, bool on)
        {
            Store.SetCategory(row.Key, category, on);
            Changed?.Invoke();
        }

        public void ClearCategories(MessageRow row)
        {
            Store.ClearCategories(row.Key);
            Changed?.Invoke();
        }

        /// <summary>Scadenza di "Completa" (oggi, domani…), completato o tolto. Il contrassegno va anche sul server.</summary>
        public Task SetFollowUpAsync(MessageRow row, FollowUp followUp, DateTimeOffset? now = null) => SetFollowUpAsync(new[] { row }, followUp, now);

        public async Task SetFollowUpAsync(IReadOnlyList<MessageRow> rows, FollowUp followUp, DateTimeOffset? now = null)
        {
            var flagged = rows.Where(r => r.Flagged).ToList();
            var plain = rows.Where(r => !r.Flagged).ToList();
            var today = (now ?? DateTimeOffset.Now).Date;
            switch (followUp)
            {
                case FollowUp.Complete:
                    foreach (var row in rows) Store.SetFollowUp(row.Key, row.Due, done: true);
                    if (flagged.Count > 0) await SetFlagsAsync(flagged, null, false);
                    break;
                case FollowUp.Clear:
                    foreach (var row in rows) Store.SetFollowUp(row.Key, null, false, remove: true);
                    if (flagged.Count > 0) await SetFlagsAsync(flagged, null, false);
                    break;
                default:
                    foreach (var row in rows) Store.SetFollowUp(row.Key, DueDate(followUp, today), done: false);
                    if (plain.Count > 0) await SetFlagsAsync(plain, null, true);
                    break;
            }
            Changed?.Invoke();
        }

        /// <summary>Il giorno di scadenza (a mezzanotte, ora locale) per Oggi, Domani, Questa settimana, Settimana prossima.</summary>
        public static DateTimeOffset? DueDate(FollowUp followUp, DateTime today)
        {
            // "questa settimana" = venerdì (di sabato e domenica quello dopo), "settimana prossima" = lunedì
            int toFriday = ((int)DayOfWeek.Friday - (int)today.DayOfWeek + 7) % 7;
            int toMonday = ((int)DayOfWeek.Monday - (int)today.DayOfWeek + 7) % 7;
            DateTime? day = followUp switch
            {
                FollowUp.Today => today,
                FollowUp.Tomorrow => today.AddDays(1),
                FollowUp.ThisWeek => today.AddDays(toFriday),
                FollowUp.NextWeek => today.AddDays(toMonday == 0 ? 7 : toMonday),
                _ => null,
            };
            return day is { } d ? new DateTimeOffset(DateTime.SpecifyKind(d.Date, DateTimeKind.Local)) : null;
        }

        // ---- Ignora e Pulisci ------------------------------------------------------------------------------

        /// <summary>
        /// Ignora la conversazione del messaggio: tutti i suoi messaggi (anche quelli inviati) vanno nel Cestino e le
        /// risposte che arriveranno ci finiscono da sole. Se era già ignorata smette di ignorarla. Restituisce true se
        /// adesso è ignorata.
        /// </summary>
        public async Task<bool> IgnoreConversationAsync(MessageRow row)
        {
            var account = AccountOfFolder(row.FolderId);
            if (account == null) return false;
            var members = ConversationOf(row, account.Id);
            var keys = members.Select(m => m.Key).ToList();
            if (Store.IgnoredKeys(account.Id).Contains(row.Key))
            {
                Store.Unignore(account.Id, keys);
                Changed?.Invoke();
                return false;
            }
            Store.Ignore(account.Id, Conversations.Topic(row.Subject), keys);
            var trash = TrashOf(account.Id);
            foreach (var m in members.Where(m => trash == null || m.FolderId != trash.Id))
            {
                try { await DeleteAsync(m); }
                catch (Exception ex) { Failed?.Invoke(account, ex); }
            }
            Changed?.Invoke();
            return true;
        }

        public bool IsIgnored(MessageRow row) =>
            AccountOfFolder(row.FolderId) is { } a && Store.IgnoredKeys(a.Id).Contains(row.Key);

        /// <summary>I messaggi della stessa conversazione nell'account.</summary>
        public List<MessageRow> ConversationOf(MessageRow row, string accountId) =>
            Conversations.Members(row, Store.ConversationCandidates(row, accountId));

        /// <summary>
        /// Pulisci: nelle conversazioni di questi messaggi, toglie (nel Cestino) quelli il cui testo è già tutto citato
        /// in una risposta successiva. Non tocca messaggi contrassegnati, con allegati, inviati o bozze.
        /// Restituisce quanti ne ha tolti.
        /// </summary>
        public async Task<int> CleanUpAsync(IEnumerable<MessageRow> rows, CancellationToken cancel = default)
        {
            int removed = 0;
            var done = new HashSet<long>();
            foreach (var seed in rows)
            {
                if (done.Contains(seed.Id) || AccountOfFolder(seed.FolderId) is not { } account) continue;
                var folders = Store.Folders(account.Id);
                var skip = folders.Where(f => f.Kind is FolderKind.Sent or FolderKind.Drafts or FolderKind.Trash or FolderKind.Junk)
                    .Select(f => f.Id).ToHashSet();
                var members = ConversationOf(seed, account.Id).Where(m => !skip.Contains(m.FolderId)).ToList();
                foreach (var m in members) done.Add(m.Id);
                if (members.Count < 2) continue;

                var texts = new Dictionary<long, string>();
                foreach (var m in members)
                {
                    try { texts[m.Id] = (await OpenAsync(m, cancel))?.PlainText ?? ""; }
                    catch (OperationCanceledException) { throw; }
                    catch { texts[m.Id] = ""; }
                }
                foreach (var m in members)
                {
                    if (m.Flagged || m.HasAttachments || m.Tags.Length > 0) continue;
                    bool covered = members.Any(l => l.Id != m.Id && l.Date > m.Date && Conversations.IsContained(texts[m.Id], texts[l.Id]));
                    if (!covered) continue;
                    try { await DeleteAsync(m); removed++; }
                    catch (Exception ex) { Failed?.Invoke(account, ex); }
                }
            }
            if (removed > 0) Changed?.Invoke();
            return removed;
        }

        // ---- Mittenti bloccati -----------------------------------------------------------------------------

        /// <summary>In Posta indesiderata; se l'account non ce l'ha, nel Cestino. Restituisce false se è rimasto dov'era.</summary>
        public async Task<bool> MoveToJunkAsync(MessageRow row)
        {
            if (await MoveToKindAsync(row, FolderKind.Junk) != null) return true;
            var account = AccountOfFolder(row.FolderId);
            bool hasJunk = account != null && Store.Folders(account.Id).Any(f => f.Kind == FolderKind.Junk);
            if (hasJunk) return false; // è già in Posta indesiderata
            await DeleteAsync(row);
            return true;
        }

        public static bool IsBlocked(string fromAddress, IReadOnlyCollection<string> blocked)
        {
            var from = (fromAddress ?? "").Trim().ToLowerInvariant();
            if (from.Length == 0) return false;
            int at = from.LastIndexOf('@');
            var domain = at >= 0 ? from[at..] : "";
            return blocked.Any(b => b == from || (b.StartsWith('@') && b == domain));
        }

        // ---- Azioni (regole e azioni rapide) ---------------------------------------------------------------

        /// <summary>
        /// Esegue le azioni su un messaggio: prima quelle che lo lasciano dov'è (letto, categoria, contrassegno), poi
        /// una sola che lo toglie dalla cartella (sposta, archivia, elimina). Le azioni di scrittura le fa l'interfaccia.
        /// </summary>
        public async Task ApplyActionsAsync(MessageRow row, IEnumerable<MailAction> actions)
        {
            var list = actions.Where(a => !a.Composes).ToList();
            foreach (var a in list.Where(a => !a.Removes)) await ApplyAsync(row, a);
            if (list.FirstOrDefault(a => a.Removes) is { } last) await ApplyAsync(row, last);
        }

        private async Task ApplyAsync(MessageRow row, MailAction action)
        {
            switch (action.Kind)
            {
                case MailActionKind.MarkRead: await SetFlagsAsync(row, true, null); break;
                case MailActionKind.MarkUnread: await SetFlagsAsync(row, false, null); break;
                case MailActionKind.Flag: await SetFollowUpAsync(row, FollowUp.NoDate); break;
                case MailActionKind.Complete: await SetFollowUpAsync(row, FollowUp.Complete); break;
                case MailActionKind.Unflag: await SetFollowUpAsync(row, FollowUp.Clear); break;
                case MailActionKind.Category when !string.IsNullOrEmpty(action.Category): SetCategory(row, action.Category!, true); break;
                case MailActionKind.ClearCategories: ClearCategories(row); break;
                case MailActionKind.Archive: await MoveToKindAsync(row, FolderKind.Archive); break;
                case MailActionKind.Junk: await MoveToKindAsync(row, FolderKind.Junk); break;
                case MailActionKind.Delete: await DeleteAsync(row); break;
                case MailActionKind.MoveTo:
                    if (TargetFolder(row, action) is { } target && target.Id != row.FolderId) await MoveAsync(row, target.Id);
                    break;
            }
        }

        /// <summary>La cartella di "Sposta in": nell'account del messaggio (IMAP sposta solo dentro lo stesso account).</summary>
        public FolderInfo? TargetFolder(MessageRow row, MailAction action)
        {
            if (string.IsNullOrEmpty(action.FolderPath) || AccountOfFolder(row.FolderId) is not { } account) return null;
            return Store.Folders(account.Id).FirstOrDefault(f => f.Path == action.FolderPath);
        }

        private FolderInfo? TrashOf(string accountId) => Store.Folders(accountId).FirstOrDefault(f => f.Kind == FolderKind.Trash);

        // ---- Posta nuova -----------------------------------------------------------------------------------

        /// <summary>
        /// Dopo la sincronizzazione di un account: sui messaggi arrivati in Posta in arrivo dall'ultimo giro applica
        /// conversazioni ignorate (Cestino), mittenti bloccati (Posta indesiderata) e regole. Il primo giro segna solo
        /// il punto di partenza: le regole non toccano la posta che c'era già. Restituisce quanti messaggi ha trattato.
        /// </summary>
        /// <summary>
        /// Posta nuova rimasta in Posta in arrivo e da leggere (dopo regole, conversazioni ignorate e mittenti
        /// bloccati), dalla più recente. Non arriva al primo giro di un account. Arriva da qualsiasi thread.
        /// </summary>
        public event Action<Account, IReadOnlyList<MessageRow>>? NewMail;

        public async Task<int> ProcessNewMailAsync(Account account, DateTimeOffset? now = null)
        {
            var at = now ?? DateTimeOffset.Now;
            string markName = "newmail." + account.Id, timeName = "newmail-time." + account.Id;
            long top = Store.MaxMessageId();
            var mark = Store.GetState(markName);
            var lastRun = DateTimeOffset.TryParse(Store.GetState(timeName), CultureInfo.InvariantCulture, DateTimeStyles.None, out var t) ? t : at;
            Store.SetState(markName, top.ToString(CultureInfo.InvariantCulture));
            Store.SetState(timeName, at.ToString("o", CultureInfo.InvariantCulture));
            if (mark == null || !long.TryParse(mark, out var after)) return 0;

            var inbox = Store.Folders(account.Id).Where(f => f.Kind == FolderKind.Inbox).Select(f => f.Id).ToList();
            var fresh = Store.MessagesAfter(after, inbox).Where(r => r.Id <= top && r.Date >= lastRun - RulesGrace).ToList();
            if (fresh.Count == 0) return 0;

            var ignored = Store.IgnoredKeys(account.Id);
            var blocked = BlockedSenders();
            var rules = Rules();
            int handled = 0;
            foreach (var row in fresh)
            {
                try
                {
                    if ((row.InReplyTo is { Length: > 0 } p && ignored.Contains(p)) || ignored.Contains(row.Key))
                    {
                        Store.Ignore(account.Id, Conversations.Topic(row.Subject), new[] { row.Key });
                        ignored.Add(row.Key);
                        await DeleteAsync(row);
                        handled++;
                        continue;
                    }
                    if (IsBlocked(row.FromAddress, blocked))
                    {
                        await MoveToJunkAsync(row);
                        handled++;
                        continue;
                    }
                    bool any = false;
                    foreach (var rule in rules)
                    {
                        if (!rule.Matches(row, account.Id)) continue;
                        await ApplyActionsAsync(row, rule.Actions);
                        any = true;
                        if (rule.StopProcessing || rule.Actions.Any(a => a.Removes && !a.Composes)) break;
                    }
                    if (any) handled++;
                }
                catch (Exception ex) { Failed?.Invoke(account, ex); }
            }
            // l'avviso sul desktop: i messaggi rimasti in Posta in arrivo e ancora da leggere dopo regole e blocchi
            var arrived = fresh.Select(r => Store.Message(r.Id)).OfType<MessageRow>()
                .Where(r => inbox.Contains(r.FolderId) && !r.Seen).OrderByDescending(r => r.Date).ToList();
            if (arrived.Count > 0) NewMail?.Invoke(account, arrived);
            return handled;
        }
    }
}
