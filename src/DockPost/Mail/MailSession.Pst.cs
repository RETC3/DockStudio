using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using DockPost.Engine;
using MimeKit;

namespace DockPost.Mail
{
    public enum PstPhase { Writing, Closing, Checking, Deleting, Reading }

    public sealed record PstProgress(PstPhase Phase, int Done, int Total);

    /// <summary>
    /// Esito di un'esportazione. <see cref="Verified"/> sono i messaggi ritrovati identici rileggendo il file: solo
    /// questi si possono eliminare. <see cref="Missing"/> quelli che non si sono potuti scaricare o leggere.
    /// </summary>
    public sealed record PstExportOutcome(IReadOnlyList<string> Files, int Written, IReadOnlyList<MessageRow> Verified, int Missing);

    public sealed record PstImportOutcome(Account Archive, int Added, int AlreadyThere, int Failed, int NotMail);

    /// <summary>File PST: esportazione (con eliminazione facoltativa) e importazione in un archivio solo su questo computer.</summary>
    public sealed partial class MailSession
    {
        /// <summary>L'account con cui rispondere a un messaggio: il suo, o il primo se il messaggio sta in un archivio locale.</summary>
        public Account? SenderFor(long folderId) =>
            AccountOfFolder(folderId) is { Local: false } account ? account : Accounts.Items.FirstOrDefault();

        // ---- Esportazione --------------------------------------------------------------------------------

        /// <summary>
        /// Percorso della cartella nel PST: "/" tra i livelli, i nomi mostrati da DockPost per le cartelle note
        /// (Posta in arrivo, Posta inviata…).
        /// </summary>
        public static string PstPath(FolderInfo folder, IReadOnlyList<FolderInfo> all, Func<FolderInfo, string> title)
        {
            var parts = folder.Separator == '\0' ? new[] { folder.Path } : folder.Path.Split(folder.Separator);
            var names = new List<string>();
            for (int i = 0; i < parts.Length; i++)
            {
                var path = string.Join(folder.Separator, parts.Take(i + 1));
                var known = all.FirstOrDefault(f => f.Path == path);
                var name = (known is { Kind: not FolderKind.Other } ? title(known) : i == parts.Length - 1 ? folder.Name : parts[i])
                    .Replace('/', '-').Replace('\\', '-').Trim();
                names.Add(name.Length == 0 ? "?" : name);
            }
            return string.Join("/", names);
        }

        /// <summary>
        /// Scrive i messaggi delle cartelle in un PST e lo ricontrolla da capo. Non elimina niente: per quello c'è
        /// <see cref="DeleteExportedAsync"/>, dopo la conferma. I messaggi mai aperti si scaricano adesso.
        /// </summary>
        public Task<PstExportOutcome> ExportPstAsync(Account account, IReadOnlyCollection<long> folders, DateTimeOffset? before, string path,
            Func<FolderInfo, string> title, IProgress<PstProgress>? progress, CancellationToken cancel) => Task.Run(async () =>
        {
            var all = Store.Folders(account.Id);
            var chosen = all.Where(f => folders.Contains(f.Id) && f.Kind != FolderKind.Outbox).ToList();
            var rows = new Dictionary<long, MessageRow>();
            var work = new List<(string Path, IReadOnlyList<MessageRow> Rows)>();
            foreach (var f in chosen)
            {
                // dal più vecchio: Outlook e gli altri programmi mostrano comunque per data
                var list = Store.Messages(new[] { f.Id }, null, MessageSort.Date, false, int.MaxValue).Where(r => before == null || r.Date < before).ToList();
                work.Add((PstPath(f, all, title), list));
            }
            int total = work.Sum(w => w.Rows.Count), done = 0, missing = 0, broken = 0;
            using var export = new PstExport(path, account.Label);
            foreach (var (folder, list) in work)
            {
                await export.AddFolderAsync(folder, cancel);
                foreach (var row in list)
                {
                    cancel.ThrowIfCancellationRequested();
                    progress?.Report(new PstProgress(PstPhase.Writing, done++, total));
                    MimeMessage message;
                    try
                    {
                        var file = Store.BodyPath(row.Id) ?? (ClientFor(row.FolderId) is { } client ? await client.BodyAsync(row, cancel) : null);
                        if (file == null) { missing++; continue; }
                        message = await MimeMessage.LoadAsync(file, cancel);
                        broken = 0;
                    }
                    // un messaggio illeggibile o sparito non ferma gli altri; senza rete invece si smette
                    catch (MailException ex) when (ex.Kind == MailErrorKind.Server && ++broken < 20) { missing++; continue; }
                    catch (FormatException) { missing++; continue; }
                    using (message) await export.AddAsync(folder, message, row.Seen, row.Flagged, row.Answered, row.Date, row.Id, cancel);
                    rows[row.Id] = row;
                }
            }
            progress?.Report(new PstProgress(PstPhase.Closing, total, total));
            var files = await export.FinishAsync(cancel);
            int count = export.Count;
            var verified = export.Verify(new Forward(n => progress?.Report(new PstProgress(PstPhase.Checking, n, count))), cancel);
            return new PstExportOutcome(files, count, verified.Select(id => rows[id]).ToList(), missing);
        }, cancel);

        /// <summary>
        /// Elimina per sempre i messaggi esportati e verificati. Dal server li toglie solo se sono ancora gli stessi;
        /// restituisce quanti ne ha eliminati.
        /// </summary>
        public async Task<int> DeleteExportedAsync(PstExportOutcome export, IProgress<PstProgress>? progress, CancellationToken cancel)
        {
            int total = export.Verified.Count, done = 0;
            // il file dev'essere ancora lì al momento di eliminare
            if (export.Files.FirstOrDefault(f => !File.Exists(f)) is { } lost) throw new FileNotFoundException(lost, lost);
            try
            {
                foreach (var group in export.Verified.GroupBy(r => AccountOfFolder(r.FolderId)))
                {
                    if (group.Key is not { } account) continue;
                    if (account.Local || Offline)
                    {
                        foreach (var f in group.GroupBy(r => r.FolderId)) done += Store.RemoveUids(f.Key, f.Select(r => r.Uid).ToList());
                        progress?.Report(new PstProgress(PstPhase.Deleting, done, total));
                        continue;
                    }
                    if (LocalOnly) throw new InvalidOperationException("offline");
                    int before = done;
                    var gone = await Task.Run(() => Client(account).DeleteForeverAsync(group.ToList(),
                        new Forward(n => progress?.Report(new PstProgress(PstPhase.Deleting, before + n, total))), cancel), cancel);
                    done += gone.Count;
                }
            }
            finally
            {
                await Task.Run(Store.SweepBodies, CancellationToken.None);
                Changed?.Invoke();
            }
            return done;
        }

        // ---- Importazione --------------------------------------------------------------------------------

        /// <summary>
        /// Porta le cartelle scelte del PST nell'archivio locale con quel nome (lo crea se non c'è). I messaggi già
        /// presenti nella stessa cartella si saltano, quindi si può ripetere. Il PST si legge soltanto.
        /// </summary>
        public Task<PstImportOutcome> ImportPstAsync(string path, string archiveName, IReadOnlyCollection<string> folders,
            IProgress<PstProgress>? progress, CancellationToken cancel) => Task.Run(() =>
        {
            using var reader = new PstReader(path);
            var chosen = reader.Folders().Where(f => folders.Contains(f.Path)).ToList();
            int total = chosen.Sum(f => f.Count), done = 0, added = 0, already = 0, failed = 0, other = 0;
            var archive = Accounts.Archives.FirstOrDefault(a => a.DisplayName.Equals(archiveName, StringComparison.CurrentCultureIgnoreCase));
            if (archive == null)
            {
                archive = new Account { DisplayName = archiveName, Local = true };
                Accounts.Add(archive);
                // un Cestino c'è sempre: eliminare da un archivio non è subito per sempre
                Store.UpsertFolder(archive.Id, TrashPath, "Trash", FolderKind.Trash, '/');
            }
            try
            {
                foreach (var folder in chosen)
                {
                    long id = ArchiveFolder(archive.Id, folder.Path);
                    var have = Store.Messages(new[] { id }, null, MessageSort.Date, true, int.MaxValue)
                        .Select(r => Same(r.MessageId, r.Subject, r.FromAddress, r.Date)).ToHashSet();
                    var batch = new List<(MessageHeader, byte[], string)>();
                    long bytes = 0;
                    void Flush()
                    {
                        Store.AddLocal(id, batch);
                        added += batch.Count;
                        batch.Clear();
                        bytes = 0;
                    }
                    for (int i = 0; i < folder.Count; i++)
                    {
                        if (cancel.IsCancellationRequested) { Flush(); cancel.ThrowIfCancellationRequested(); }
                        progress?.Report(new PstProgress(PstPhase.Reading, done++, total));
                        try
                        {
                            if (reader.Read(folder, i) is not { } item) { other++; continue; }
                            using var message = item.Message;
                            using var ms = new MemoryStream();
                            message.WriteTo(ms);
                            var header = HeaderOf(item, ms.Length);
                            if (!have.Add(Same(header.MessageId, header.Subject, header.FromAddress, header.Date))) { already++; continue; }
                            batch.Add((header, ms.ToArray(), item.Mail.Text));
                            bytes += ms.Length;
                        }
                        catch (Exception ex) when (ex is not OutOfMemoryException and not OperationCanceledException) { failed++; }
                        if (batch.Count >= 200 || bytes > 40_000_000) Flush();
                    }
                    Flush();
                }
            }
            finally { Changed?.Invoke(); }
            return new PstImportOutcome(archive, added, already, failed, other);
        }, cancel);

        private const string TrashPath = "\u0001trash";

        /// <summary>
        /// La cartella dell'archivio (con quelle sopra). Sono tutte cartelle semplici, anche "Posta in arrivo": non
        /// devono finire nei Preferiti né contare tra i messaggi da leggere. Fa eccezione il Cestino.
        /// </summary>
        private long ArchiveFolder(string archive, string path)
        {
            var parts = path.Split('/');
            if (parts.Length == 1 && MailClient.KindFromName(parts[0]) == FolderKind.Trash)
                return Store.UpsertFolder(archive, TrashPath, "Trash", FolderKind.Trash, '/');
            long id = 0;
            for (int i = 1; i <= parts.Length; i++)
                id = Store.UpsertFolder(archive, string.Join('/', parts.Take(i)), parts[i - 1], FolderKind.Other, '/');
            return id;
        }

        private static string Same(string? messageId, string subject, string from, DateTimeOffset date) =>
            !string.IsNullOrEmpty(messageId) ? messageId : $"{subject}\n{from}\n{date.ToUnixTimeSeconds()}".ToLowerInvariant();

        private static MessageHeader HeaderOf(PstItem item, long size)
        {
            var m = item.Message;
            var from = m.From.Mailboxes.FirstOrDefault();
            return new MessageHeader(0, string.IsNullOrEmpty(m.MessageId) ? null : m.MessageId, m.InReplyTo, m.Subject ?? "", from?.Name ?? "", from?.Address ?? "",
                Composer.ToText(m.To), Composer.ToText(m.Cc), m.Date == default ? item.Date : m.Date, item.Seen, item.Flagged, item.Answered, size,
                item.Mail.Attachments.Any(a => !a.Inline), Blocks.Preview(item.Mail.Text));
        }

        public void RenameArchive(Account archive, string name)
        {
            archive.DisplayName = name;
            Accounts.Save();
            Changed?.Invoke();
        }

        /// <summary>Avanzamento senza passare dal thread di chi ha creato l'oggetto (ci pensa chi riceve).</summary>
        private sealed class Forward(Action<int> report) : IProgress<int>
        {
            public void Report(int value) => report(value);
        }
    }
}
