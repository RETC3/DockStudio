using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using MimeKit;
using MimeKit.Tnef;
using PSTFileFormat;

namespace DockPost.Engine
{
    /// <summary>Il file non è un PST leggibile: <see cref="TooOld"/> se è nel formato di Outlook 2002 e precedenti.</summary>
    public sealed class PstException : Exception
    {
        public PstException(string message, bool tooOld = false, Exception? inner = null) : base(message, inner) => TooOld = tooOld;
        public bool TooOld { get; }
    }

    public sealed class PstFolderInfo
    {
        internal PstFolderInfo(PSTFolder folder, string path, string name, int count) { Folder = folder; Path = path; Name = name; Count = count; }
        internal PSTFolder Folder { get; }
        /// <summary>Percorso con "/" tra una cartella e l'altra; una "/" nel nome diventa "-".</summary>
        public string Path { get; }
        public string Name { get; }
        /// <summary>Elementi della cartella, compresi quelli che non sono messaggi (appuntamenti, contatti).</summary>
        public int Count { get; }
    }

    /// <summary>Un messaggio letto dal PST: il contenuto e lo stato.</summary>
    public sealed record PstItem(PstMail Mail, MimeMessage Message, bool Seen, bool Flagged, bool Answered, DateTimeOffset Date);

    /// <summary>Legge un file PST senza modificarlo.</summary>
    public sealed class PstReader : IDisposable
    {
        private readonly PSTFile _file;

        static PstReader() => Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);

        public PstReader(string path)
        {
            var head = new byte[12];
            using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                if (stream.ReadAtLeast(head, 12, throwOnEndOfStream: false) < 12 || head[0] != '!' || head[1] != 'B' || head[2] != 'D' || head[3] != 'N')
                    throw new PstException("not a PST");
            if (BitConverter.ToUInt16(head, 10) is 14 or 15) throw new PstException("ANSI PST", tooOld: true);
            try { _file = new PSTFile(path, FileAccess.Read); }
            catch (Exception ex) when (ex is not IOException and not UnauthorizedAccessException) { throw new PstException(ex.Message, inner: ex); }
        }

        public void Dispose() => _file.Dispose();

        public static string FolderKey(string path) => path.Replace('\\', '/').Trim('/').ToLowerInvariant();

        public List<PstFolderInfo> Folders()
        {
            var result = new List<PstFolderInfo>();
            void Add(PSTFolder folder, string parent, int depth)
            {
                if (depth > 60) return;
                foreach (var child in folder.GetChildFolders())
                {
                    if (child == null) continue;
                    var name = (child.DisplayName ?? "").Replace('/', '-').Replace('\\', '-').Trim();
                    if (name.Length == 0) name = "?";
                    var path = parent.Length == 0 ? name : parent + "/" + name;
                    int count;
                    try { count = child.GetContentsTable()?.RowCount ?? 0; }
                    catch (Exception ex) when (ex is not OutOfMemoryException) { count = 0; }
                    result.Add(new PstFolderInfo(child, path, name, count));
                    Add(child, path, depth + 1);
                }
            }
            try { Add(_file.TopOfPersonalFolders, "", 0); }
            catch (Exception ex) when (ex is not OutOfMemoryException) { throw new PstException(ex.Message, inner: ex); }
            return result;
        }

        /// <summary>Il messaggio numero <paramref name="index"/> della cartella; null se è un altro elemento (appuntamento, contatto, attività).</summary>
        public PstItem? Read(PstFolderInfo folder, int index)
        {
            var message = folder.Folder.GetMessage(index) ?? throw new InvalidDataException("message " + index);
            return Read(message, 0);
        }

        private PstItem? Read(MessageObject message, int depth)
        {
            var pc = message.PC;
            var kind = Text(pc, PstTags.MessageClass) ?? "IPM.Note";
            if (!IsMail(kind)) return null;

            int codepage = Int(pc, PstTags.InternetCodepage) ?? Int(pc, PstTags.MessageCodepage) ?? 0;
            var mail = new PstMail
            {
                Subject = Subject(Text(pc, PstTags.Subject)),
                Text = Text(pc, PstTags.Body) ?? "",
                Headers = Text(pc, PstTags.TransportHeaders) ?? "",
                MessageId = Text(pc, PstTags.InternetMessageId)?.Trim().Trim('<', '>'),
            };
            mail.Html = Html(pc, codepage);
            if (mail.Html == null && Bytes(pc, PstTags.RtfCompressed) is { Length: > 16 } rtf)
            {
                var plain = Rtf.Convert(Decompress(rtf), out bool isHtml);
                if (isHtml) mail.Html = plain;
                else if (string.IsNullOrWhiteSpace(mail.Text)) mail.Text = plain;
            }

            for (int i = 0; i < message.AttachmentCount; i++)
                if (Attachment(message.GetAttachmentObject(i), i, depth) is { } a) mail.Attachments.Add(a);
            for (int i = 0; i < mail.Attachments.Count; i++)
                if (mail.Attachments[i] is { ContentId: { Length: > 0 } id } a)
                    mail.Attachments[i] = a with { Inline = mail.Html?.Contains("cid:" + id, StringComparison.OrdinalIgnoreCase) == true };

            var mime = ToMime(message, pc, mail);
            int flags = Int(pc, PstTags.MessageFlags) ?? 1;
            var date = Date(pc, PstTags.DeliveryTime) ?? Date(pc, PstTags.SubmitTime) ?? (mime.Date == default ? DateTimeOffset.UnixEpoch : mime.Date);
            return new PstItem(mail, mime, (flags & 1) != 0, Int(pc, PstTags.FlagStatus) == 2, Int(pc, PstTags.LastVerbExecuted) is 102 or 103, date);
        }

        private static bool IsMail(string kind) =>
            kind.StartsWith("IPM.Note", StringComparison.OrdinalIgnoreCase) || kind.StartsWith("REPORT.", StringComparison.OrdinalIgnoreCase)
            || kind.StartsWith("IPM.Schedule.", StringComparison.OrdinalIgnoreCase) || kind.StartsWith("IPM.Recall", StringComparison.OrdinalIgnoreCase)
            || kind.Equals("IPM", StringComparison.OrdinalIgnoreCase) || kind.StartsWith("IPM.Post", StringComparison.OrdinalIgnoreCase);

        /// <summary>L'oggetto può iniziare con due caratteri di servizio che dicono quanto è lungo il prefisso "RE: ".</summary>
        private static string Subject(string? s) => s is { Length: >= 2 } && s[0] == '\u0001' ? s[2..] : s ?? "";

        private PstAttachment? Attachment(AttachmentObject? attachment, int index, int depth)
        {
            if (attachment?.PC is not { } pc) throw new InvalidDataException("attachment " + index);
            var name = Text(pc, PstTags.AttachLongFileName) ?? Text(pc, PstTags.AttachFileName) ?? Text(pc, PstTags.DisplayName);
            var mime = Text(pc, PstTags.AttachMime);
            var cid = Text(pc, PstTags.AttachContentId)?.Trim().Trim('<', '>');
            if (Int(pc, PstTags.AttachMethod) == 5 && depth < 20)
            {
                // un messaggio dentro il messaggio
                if (attachment.AttachedNode is not { } node) throw new InvalidDataException("attachment " + index);
                var inner = Read(new MessageObject(new PSTNode(_file, node.SubnodeID, node.DataTree, node.SubnodeBTree)), depth + 1);
                if (inner == null) return null;
                using var ms = new MemoryStream();
                inner.Message.WriteTo(ms);
                name = string.IsNullOrWhiteSpace(name) ? (inner.Mail.Subject.Length > 0 ? inner.Mail.Subject : "messaggio") : name;
                return new PstAttachment(name.EndsWith(".eml", StringComparison.OrdinalIgnoreCase) ? name : name + ".eml", "message/rfc822", null, false, ms.ToArray());
            }
            if (string.IsNullOrWhiteSpace(name)) name = $"allegato-{index + 1}";
            // senza dati: un collegamento a un file di rete o un oggetto OLE
            if (Record(pc, PstTags.AttachData) is not { wPropType: PropertyTypeName.PtypBinary } record) return new PstAttachment(name, mime ?? "application/octet-stream", cid, false, Array.Empty<byte>());
            return new PstAttachment(name, string.IsNullOrWhiteSpace(mime) ? MimeTypes.GetMimeType(name) : mime, string.IsNullOrEmpty(cid) ? null : cid, false,
                pc.GetExternalRecordData(record) ?? Array.Empty<byte>());
        }

        // ---- Verso un messaggio MIME ---------------------------------------------------------------------

        private static MimeMessage ToMime(MessageObject source, PropertyContext pc, PstMail mail)
        {
            var headers = TransportHeaders(Text(pc, PstTags.TransportHeaders));
            var message = new MimeMessage(headers);
            if (message.From.Count == 0)
            {
                var name = Text(pc, PstTags.SentRepresentingName) ?? Text(pc, PstTags.SenderName) ?? "";
                var address = First(Text(pc, PstTags.SentRepresentingSmtpAddress), Text(pc, PstTags.SentRepresentingAddress),
                    Text(pc, PstTags.SenderSmtpAddress), Text(pc, PstTags.SenderAddress));
                if (name.Length > 0 || address.Length > 0) message.From.Add(new MailboxAddress(name == address ? "" : name, address));
            }
            if (message.To.Count + message.Cc.Count + message.Bcc.Count == 0 && source.RecipientsTable is { } table)
                for (int i = 0; i < table.RowCount; i++)
                {
                    var name = Cell(table, i, PstTags.DisplayName) ?? "";
                    var address = First(Cell(table, i, PstTags.SmtpAddress), Cell(table, i, PstTags.EmailAddress));
                    if (name.Length + address.Length == 0) continue;
                    int type = 1;
                    try { type = table.GetInt32Property(i, (PropertyID)PstTags.RecipientType) ?? 1; } catch (Exception ex) when (ex is not OutOfMemoryException) { }
                    (type == 2 ? message.Cc : type == 3 ? message.Bcc : message.To).Add(new MailboxAddress(name == address ? "" : name, address));
                }
            if (!message.Headers.Contains(HeaderId.Date) && (Date(pc, PstTags.SubmitTime) ?? Date(pc, PstTags.DeliveryTime)) is { } date) message.Date = date.ToLocalTime();
            if (message.Subject == null) message.Subject = OneLine(mail.Subject);
            if (string.IsNullOrEmpty(message.MessageId) && mail.MessageId is { Length: > 0 } id) TryHeader(message, HeaderId.MessageId, $"<{id}>");
            if (string.IsNullOrEmpty(message.InReplyTo) && Text(pc, PstTags.InReplyTo) is { Length: > 0 } reply) TryHeader(message, HeaderId.InReplyTo, reply);
            if (message.References.Count == 0 && Text(pc, PstTags.References) is { Length: > 0 } references) TryHeader(message, HeaderId.References, references);

            var body = new BodyBuilder { HtmlBody = mail.Html };
            if (mail.Text.Length > 0 || mail.Html == null) body.TextBody = mail.Text;
            foreach (var a in mail.Attachments)
            {
                if (!ContentType.TryParse(a.MimeType, out var type)) type = new ContentType("application", "octet-stream");
                // un messaggio allegato resta tale; se non si legge come messaggio resta un file
                if (type.IsMimeType("message", "rfc822"))
                {
                    try
                    {
                        using var ms = new MemoryStream(a.Data);
                        body.Attachments.Add(new MessagePart("rfc822", MimeMessage.Load(ms)) { ContentDisposition = new ContentDisposition(ContentDisposition.Attachment) { FileName = a.Name } });
                        continue;
                    }
                    catch (FormatException) { type = new ContentType("application", "octet-stream"); }
                }
                if (type.IsMimeType("multipart", "*") || type.IsMimeType("message", "*")) type = new ContentType("application", "octet-stream");
                var part = new MimePart(type)
                {
                    Content = new MimeContent(new MemoryStream(a.Data)), ContentTransferEncoding = ContentEncoding.Base64, FileName = a.Name,
                    ContentDisposition = new ContentDisposition(a.Inline ? ContentDisposition.Inline : ContentDisposition.Attachment) { FileName = a.Name },
                };
                if (a.ContentId is { Length: > 0 } cid) part.Headers[HeaderId.ContentId] = $"<{OneLine(cid)}>";
                if (a.Inline) body.LinkedResources.Add(part); else body.Attachments.Add(part);
            }
            message.Body = body.ToMessageBody();
            return message;
        }

        private static void TryHeader(MimeMessage message, HeaderId id, string value)
        {
            try { message.Headers.Replace(id, OneLine(value)); } catch (Exception ex) when (ex is FormatException or ArgumentException) { }
        }

        private static string OneLine(string s) => s.ReplaceLineEndings(" ").Replace("\0", "").Trim();

        private static string First(params string?[] values) =>
            values.FirstOrDefault(v => v?.Contains('@') == true) ?? "";

        private static List<Header> TransportHeaders(string? text)
        {
            var result = new List<Header>();
            if (string.IsNullOrWhiteSpace(text)) return result;
            text = text.TrimStart();
            if (text.StartsWith("Microsoft Mail Internet Headers", StringComparison.OrdinalIgnoreCase)) text = text[(text.IndexOf('\n') + 1)..];
            // le intestazioni finiscono alla prima riga vuota: dopo possono esserci quelle delle parti
            var lines = text.ReplaceLineEndings("\r\n").Split("\r\n").TakeWhile(l => l.Length > 0);
            try
            {
                using var ms = new MemoryStream(Encoding.UTF8.GetBytes(string.Join("\r\n", lines) + "\r\n\r\n"));
                foreach (var h in HeaderList.Load(ms))
                    if (!h.Field.StartsWith("Content-", StringComparison.OrdinalIgnoreCase) && h.Id != HeaderId.MimeVersion) result.Add(h);
            }
            catch (FormatException) { }
            return result;
        }

        // ---- Proprietà -----------------------------------------------------------------------------------

        private static PropertyContextRecord? Record(PropertyContext pc, ushort id) => pc.GetRecordByPropertyID((PropertyID)id);

        private static string? Text(PropertyContext pc, ushort id)
        {
            if (Record(pc, id) is not { } record) return null;
            return record.wPropType switch
            {
                PropertyTypeName.PtypString => Encoding.Unicode.GetString(pc.GetExternalRecordData(record) ?? Array.Empty<byte>()).TrimEnd('\0'),
                PropertyTypeName.PtypString8 => Decode(pc.GetExternalRecordData(record) ?? Array.Empty<byte>(), Int(pc, PstTags.MessageCodepage) ?? 1252).TrimEnd('\0'),
                _ => null,
            };
        }

        private static byte[]? Bytes(PropertyContext pc, ushort id) =>
            Record(pc, id) is { wPropType: PropertyTypeName.PtypBinary } record ? pc.GetExternalRecordData(record) : null;

        private static int? Int(PropertyContext pc, ushort id) =>
            Record(pc, id) is { wPropType: PropertyTypeName.PtypInteger32 } ? pc.GetInt32Property((PropertyID)id) : null;

        private static DateTimeOffset? Date(PropertyContext pc, ushort id)
        {
            try
            {
                return pc.GetDateTimeProperty((PropertyID)id) is { Year: > 1601 } d ? new DateTimeOffset(DateTime.SpecifyKind(d, DateTimeKind.Utc)) : null;
            }
            catch (Exception ex) when (ex is not OutOfMemoryException) { return null; }
        }

        private static string? Cell(TableContext table, int row, ushort id)
        {
            try { return table.GetStringProperty(row, (PropertyID)id); }
            catch (Exception ex) when (ex is not OutOfMemoryException) { return null; }
        }

        private static string? Html(PropertyContext pc, int codepage)
        {
            if (Record(pc, PstTags.Html) is not { } record) return null;
            if (record.wPropType != PropertyTypeName.PtypBinary) return Text(pc, PstTags.Html);
            return pc.GetExternalRecordData(record) is { Length: > 0 } bytes ? Decode(bytes, codepage == 0 ? 65001 : codepage).TrimEnd('\0') : null;
        }

        internal static string Decode(byte[] bytes, int codepage)
        {
            if (bytes is [0xEF, 0xBB, 0xBF, ..]) return Encoding.UTF8.GetString(bytes, 3, bytes.Length - 3);
            try { return Encoding.GetEncoding(codepage).GetString(bytes); }
            catch (Exception ex) when (ex is ArgumentException or NotSupportedException) { return Encoding.UTF8.GetString(bytes); }
        }

        private static byte[] Decompress(byte[] data)
        {
            var filter = new RtfCompressedToRtf();
            var output = filter.Flush(data, 0, data.Length, out int start, out int length);
            return output.AsSpan(start, length).ToArray();
        }
    }
}
