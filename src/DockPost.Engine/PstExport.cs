using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using MimeKit;
using PstBuilder.Ltp;
using PstBuilder.Messaging;

namespace DockPost.Engine
{
    /// <summary>
    /// Scrive un file PST nuovo, che si apre anche con Outlook. Lavora su un file provvisorio accanto a quello scelto:
    /// il file vero compare solo alla fine (<see cref="FinishAsync"/>), quindi un'esportazione interrotta non lascia un
    /// PST a metà e non rovina quello che c'era. Oltre i 3 GB circa continua in "nome-002.pst".
    /// </summary>
    public sealed class PstExport : IDisposable
    {
        private readonly string _path, _temp;
        private readonly PstExportSession _session;
        private readonly Dictionary<string, Queue<long>> _expected = new();
        private List<string>? _files;
        private bool _moved;

        public PstExport(string path, string displayName)
        {
            _path = Path.GetFullPath(path);
            var folder = Path.GetDirectoryName(_path)!;
            Directory.CreateDirectory(folder);
            // il file da sostituire è aperto in Outlook: meglio saperlo subito che dopo aver scritto tutto
            if (File.Exists(_path)) new FileStream(_path, FileMode.Open, FileAccess.ReadWrite, FileShare.None).Dispose();
            _temp = Path.Combine(folder, "." + Guid.NewGuid().ToString("N")[..8] + ".dockpost.pst");
            // pochi messaggi in attesa di essere scritti: con gli allegati grandi ogni messaggio in coda è memoria
            _session = PstExportSession.Create(_temp, displayName, queueCapacity: 4);
        }

        public int Count { get; private set; }

        public Task AddFolderAsync(string folder, CancellationToken cancel) => _session.EnsureFolderAsync(folder, null, cancel);

        /// <summary><paramref name="tag"/> è il numero del messaggio per chi esporta: lo restituisce la verifica.</summary>
        public async Task AddAsync(string folder, MimeMessage message, bool seen, bool flagged, bool answered, DateTimeOffset received, long tag, CancellationToken cancel)
        {
            var mail = PstMail.From(message);
            await _session.AddMessageAsync(folder, ToItem(message, mail, seen, flagged, answered, received), null, cancel);
            var key = PstReader.FolderKey(folder) + "|" + mail.Fingerprint();
            if (!_expected.TryGetValue(key, out var tags)) _expected[key] = tags = new Queue<long>();
            tags.Enqueue(tag);
            Count++;
        }

        /// <summary>Chiude il file e lo mette al suo posto. Restituisce i file scritti.</summary>
        public async Task<IReadOnlyList<string>> FinishAsync(CancellationToken cancel)
        {
            var result = await _session.CompleteAsync(cancel);
            _files = new List<string>();
            var targets = result.Parts.Select((p, i) => (From: p.Name, To: i == 0 ? _path : PartPath(_path, i + 1))).ToList();
            // le parti dopo la prima non le ha scelte l'utente: non si copre un file che c'è già
            if (targets.Skip(1).FirstOrDefault(t => File.Exists(t.To)).To is { } taken) throw new IOException(taken + " esiste già");
            foreach (var (from, to) in targets)
            {
                File.Move(from, to, overwrite: true);
                _files.Add(to);
            }
            _moved = true;
            return _files;
        }

        /// <summary>
        /// Riapre i file scritti con un'altra libreria e cerca ogni messaggio con tutto il suo contenuto. Restituisce i
        /// numeri dei messaggi ritrovati identici: solo questi si possono eliminare.
        /// </summary>
        public HashSet<long> Verify(IProgress<int>? progress, CancellationToken cancel)
        {
            var left = _expected.ToDictionary(p => p.Key, p => new Queue<long>(p.Value));
            var found = new HashSet<long>();
            int read = 0;
            foreach (var file in _files ?? throw new InvalidOperationException())
            {
                using var reader = new PstReader(file);
                foreach (var folder in reader.Folders())
                    for (int i = 0; i < folder.Count; i++)
                    {
                        cancel.ThrowIfCancellationRequested();
                        PstMail? mail = null;
                        try { mail = reader.Read(folder, i)?.Mail; }
                        catch (Exception ex) when (ex is not OutOfMemoryException) { /* illeggibile: non risulta tra i ritrovati */ }
                        if (mail != null && left.TryGetValue(PstReader.FolderKey(folder.Path) + "|" + mail.Fingerprint(), out var tags) && tags.Count > 0)
                            found.Add(tags.Dequeue());
                        progress?.Report(++read);
                    }
            }
            return found;
        }

        public void Dispose()
        {
            _session.Dispose();
            if (_moved) return;
            // interrotta: si tolgono solo i file provvisori di questa esportazione
            for (int i = 1; ; i++)
            {
                var part = PartPath(_temp, i);
                if (!File.Exists(part)) break;
                try { File.Delete(part); } catch (IOException) { }
            }
        }

        private static string PartPath(string path, int index) => index <= 1 ? path
            : Path.Combine(Path.GetDirectoryName(path)!, $"{Path.GetFileNameWithoutExtension(path)}-{index:D3}{Path.GetExtension(path)}");

        private static string Clean(string? s) => (s ?? "").Replace("\0", "");

        private static MessageItem ToItem(MimeMessage message, PstMail mail, bool seen, bool flagged, bool answered, DateTimeOffset received)
        {
            var from = message.From.Mailboxes.FirstOrDefault() ?? message.Sender;
            var sent = message.Date == default ? received : message.Date;
            var address = Clean(from?.Address);
            var item = new MessageItem
            {
                Subject = Clean(mail.Subject),
                Body = Clean(mail.Text),
                BodyHtml = mail.Html == null ? null : Clean(mail.Html),
                SenderName = string.IsNullOrWhiteSpace(from?.Name) ? address : Clean(from!.Name),
                SenderEmail = address,
                DisplayTo = Names(message.To),
                Flags = seen ? PropertyTags.MsgFlagRead : 0,
                DeliveryTimeUtc = Valid(received),
                SubmitTimeUtc = Valid(sent),
                CreationTimeUtc = Valid(received),
                LastModificationTimeUtc = Valid(received),
            };
            void Text(ushort id, string? value) { if (!string.IsNullOrEmpty(value)) item.Properties.Add(Property.Unicode(id, Clean(value))); }
            Text(PstTags.SenderAddressType, "SMTP");
            Text(PstTags.SentRepresentingAddressType, "SMTP");
            Text(PstTags.SenderSmtpAddress, address);
            Text(PstTags.SentRepresentingSmtpAddress, address);
            Text(PstTags.DisplayCc, Names(message.Cc));
            Text(PstTags.DisplayBcc, Names(message.Bcc));
            Text(PstTags.InternetMessageId, message.MessageId is { Length: > 0 } id ? $"<{id}>" : null);
            Text(PstTags.InReplyTo, message.InReplyTo is { Length: > 0 } reply ? $"<{reply}>" : null);
            Text(PstTags.References, string.Join(" ", message.References.Select(r => $"<{r}>")));
            Text(PstTags.TransportHeaders, mail.Headers);
            // l'HTML è scritto in UTF-8, qualunque cosa dichiari al suo interno
            item.Properties.Add(Property.Int32(PstTags.InternetCodepage, 65001));
            if (flagged) item.Properties.Add(Property.Int32(PstTags.FlagStatus, 2));
            if (answered) item.Properties.Add(Property.Int32(PstTags.LastVerbExecuted, 102));
            foreach (var (list, type) in new[] { (message.To, 1), (message.Cc, 2), (message.Bcc, 3) })
                foreach (var box in list.Mailboxes)
                    item.Recipients.Add(new RecipientItem
                    {
                        DisplayName = string.IsNullOrWhiteSpace(box.Name) ? Clean(box.Address) : Clean(box.Name),
                        EmailAddress = Clean(box.Address),
                        RecipientType = type,
                    });
            foreach (var a in mail.Attachments)
                item.Attachments.Add(new AttachmentItem { FileName = a.Name, Content = a.Data, MimeType = a.MimeType, ContentId = a.ContentId, IsInline = a.Inline });
            return item;
        }

        /// <summary>Le date dei PST partono dal 1601 e una data assurda nel messaggio non deve fermare tutto.</summary>
        private static DateTime Valid(DateTimeOffset date) =>
            date.UtcDateTime.Year is > 1601 and < 9999 ? date.UtcDateTime : new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc);

        private static string Names(InternetAddressList list) =>
            Clean(string.Join("; ", list.Mailboxes.Select(m => string.IsNullOrWhiteSpace(m.Name) ? m.Address : m.Name)));
    }

    /// <summary>Numeri delle proprietà MAPI usate oltre a quelle delle librerie ([MS-OXPROPS]).</summary>
    internal static class PstTags
    {
        public const ushort MessageClass = 0x001A, Subject = 0x0037, SubmitTime = 0x0039, SentRepresentingName = 0x0042, SentRepresentingAddressType = 0x0064,
            SentRepresentingAddress = 0x0065, TransportHeaders = 0x007D, RecipientType = 0x0C15, SenderName = 0x0C1A, SenderAddressType = 0x0C1E,
            SenderAddress = 0x0C1F, DisplayBcc = 0x0E02, DisplayCc = 0x0E03, DeliveryTime = 0x0E06, MessageFlags = 0x0E07, Body = 0x1000,
            RtfCompressed = 0x1009, Html = 0x1013, InternetMessageId = 0x1035, References = 0x1039, InReplyTo = 0x1042, LastVerbExecuted = 0x1081,
            FlagStatus = 0x1090, DisplayName = 0x3001, AddressType = 0x3002, EmailAddress = 0x3003, SmtpAddress = 0x39FE, AttachData = 0x3701,
            AttachFileName = 0x3704, AttachMethod = 0x3705, AttachLongFileName = 0x3707, AttachMime = 0x370E, AttachContentId = 0x3712,
            MessageCodepage = 0x3FFD, InternetCodepage = 0x3FDE, SenderSmtpAddress = 0x5D01, SentRepresentingSmtpAddress = 0x5D02;
    }
}
