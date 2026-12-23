using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using DockPost.Engine;

namespace DockPost.Mail
{
    /// <summary>Le azioni su uno o più messaggi: una richiesta al server per cartella, non una per messaggio.</summary>
    public sealed partial class MailSession
    {
        public async Task SetFlagsAsync(IReadOnlyList<MessageRow> rows, bool? seen, bool? flagged)
        {
            foreach (var group in rows.GroupBy(r => r.FolderId))
            {
                var client = ClientFor(group.Key);
                if (client == null)
                {
                    foreach (var row in group)
                    {
                        Store.SetFlags(row.FolderId, row.Uid, seen, flagged);
                        if (AccountOfFolder(row.FolderId) is { } owner) RememberFlags(owner, row, seen, flagged);
                    }
                }
                else
                {
                    try { await client.SetFlagsAsync(group.ToList(), seen, flagged, CancellationToken.None); }
                    catch (Exception ex) when (AccountOfFolder(group.Key) is { } a) { Failed?.Invoke(a, ex); }
                }
            }
            Changed?.Invoke();
        }

        /// <summary>Elimina (nel Cestino, o per sempre dal Cestino). Restituisce true se sono spariti tutti per sempre.</summary>
        public async Task<bool> DeleteAsync(IReadOnlyList<MessageRow> rows, bool permanent = false)
        {
            bool gone = true;
            try
            {
                foreach (var group in rows.GroupBy(r => r.FolderId))
                {
                    var client = ClientFor(group.Key);
                    if (client != null) gone &= await client.DeleteAsync(group.ToList(), CancellationToken.None, permanent);
                    else foreach (var row in group) gone &= DeleteHere(row, permanent);
                }
            }
            finally { Changed?.Invoke(); }
            return gone;
        }

        public async Task MoveAsync(IReadOnlyList<MessageRow> rows, long targetFolder)
        {
            try
            {
                foreach (var group in rows.Where(r => r.FolderId != targetFolder).GroupBy(r => r.FolderId))
                {
                    var client = ClientFor(group.Key);
                    if (client != null) await client.MoveAsync(group.ToList(), targetFolder, CancellationToken.None);
                    else foreach (var row in group) MoveHere(row, targetFolder);
                }
            }
            finally { Changed?.Invoke(); }
        }

        /// <summary>
        /// Dopo uno spostamento: prende dal server i messaggi appena arrivati nella cartella, senza aspettare la
        /// prossima sincronizzazione. Se non riesce non si dice niente: arriveranno con quella.
        /// </summary>
        public async Task FetchMovedAsync(long folder)
        {
            if (LocalOnly || AccountOfFolder(folder) is not { Local: false } account) return;
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(_life.Token, WorkToken);
            try { await Task.Run(() => Client(account).SyncFolderAsync(folder, null, linked.Token), linked.Token); }
            catch { return; }
            Changed?.Invoke();
        }

        /// <summary>
        /// Sposta ogni messaggio nella cartella di quel tipo del suo account. Restituisce quanti ne ha spostati e
        /// l'ultima cartella usata.
        /// </summary>
        public async Task<(int Count, FolderInfo? Target)> MoveToKindAsync(IReadOnlyList<MessageRow> rows, FolderKind kind)
        {
            int count = 0;
            FolderInfo? last = null;
            foreach (var group in rows.GroupBy(r => AccountOfFolder(r.FolderId)?.Id))
            {
                var target = group.Key == null ? null : Store.Folders(group.Key).FirstOrDefault(f => f.Kind == kind);
                var move = target == null ? new List<MessageRow>() : group.Where(r => r.FolderId != target.Id).ToList();
                if (move.Count == 0) continue;
                await MoveAsync(move, target!.Id);
                count += move.Count;
                last = target;
            }
            return (count, last);
        }

        public void SetCategory(IReadOnlyList<MessageRow> rows, string category, bool on)
        {
            foreach (var row in rows) Store.SetCategory(row.Key, category, on);
            Changed?.Invoke();
        }

        public void ClearCategories(IReadOnlyList<MessageRow> rows)
        {
            foreach (var row in rows) Store.ClearCategories(row.Key);
            Changed?.Invoke();
        }
    }
}
