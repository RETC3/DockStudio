using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using MimeKit;

namespace DockPost.Engine
{
    /// <summary>Un allegato (o un'immagine del testo) come sta in un file PST.</summary>
    public sealed record PstAttachment(string Name, string MimeType, string? ContentId, bool Inline, byte[] Data);

    /// <summary>
    /// Un messaggio nella forma dei file PST: un testo, un HTML e un elenco di file. Da un messaggio MIME non si perde
    /// nessuna parte: quello che non è il testo da leggere diventa un allegato. La stessa forma si ricava rileggendo
    /// il PST, e l'<see cref="Fingerprint"/> dice se i due messaggi sono uguali.
    /// </summary>
    public sealed class PstMail
    {
        public string? MessageId { get; set; }
        /// <summary>Tutte le intestazioni (mittente, destinatari, data, percorso) come testo.</summary>
        public string Headers { get; set; } = "";
        public string Subject { get; set; } = "";
        public string Text { get; set; } = "";
        public string? Html { get; set; }
        public List<PstAttachment> Attachments { get; } = new();

        private sealed class Segment { public string? Text; public string? Html; }

        public static PstMail From(MimeMessage message)
        {
            var mail = new PstMail { MessageId = message.MessageId, Subject = message.Subject ?? "", Headers = HeadersOf(message) };
            var segments = new List<Segment>();
            if (message.Body != null) mail.Walk(message.Body, segments, null);

            if (segments.Any(s => s.Html != null))
                mail.Html = segments.Count == 1 ? segments[0].Html
                    : string.Join("\r\n<hr>\r\n", segments.Select(s => s.Html ?? "<pre>" + WebUtility.HtmlEncode(s.Text) + "</pre>"));
            mail.Text = string.Join("\r\n\r\n", segments.Select(s => s.Text ?? PlainOf(s.Html!)));
            // un'immagine "del testo" che il testo non nomina è un allegato come gli altri
            for (int i = 0; i < mail.Attachments.Count; i++)
            {
                var a = mail.Attachments[i];
                bool inline = a.ContentId is { Length: > 0 } id && mail.Html?.Contains("cid:" + id, StringComparison.OrdinalIgnoreCase) == true;
                mail.Attachments[i] = a with { Inline = inline };
            }
            return mail;
        }

        private static string HeadersOf(MimeMessage message)
        {
            using var ms = new MemoryStream();
            message.Headers.WriteTo(ms);
            return Encoding.UTF8.GetString(ms.ToArray()).ReplaceLineEndings("\r\n");
        }

        private static string PlainOf(string html)
        {
            try { return Blocks.ToPlainText(Blocks.FromHtml(html, _ => null)); }
            catch (Exception) { return ""; }
        }

        private void Walk(MimeEntity entity, List<Segment> segments, Segment? alternative)
        {
            switch (entity)
            {
                case MultipartAlternative choice:
                    var one = alternative ?? new Segment();
                    foreach (var child in choice) Walk(child, segments, one);
                    if (alternative == null && (one.Text != null || one.Html != null)) segments.Add(one);
                    break;
                case MultipartRelated related:
                    foreach (var child in related) Walk(child, segments, child == related.Root ? alternative : null);
                    break;
                case Multipart many:
                    foreach (var child in many) Walk(child, segments, null);
                    break;
                case TextPart text when !text.IsAttachment && string.IsNullOrEmpty(text.FileName) && (text.IsHtml || text.IsPlain):
                    if (alternative != null && text.IsHtml && alternative.Html == null) alternative.Html = text.Text;
                    else if (alternative != null && text.IsPlain && alternative.Text == null) alternative.Text = text.Text;
                    else segments.Add(text.IsHtml ? new Segment { Html = text.Text } : new Segment { Text = text.Text });
                    break;
                case MessagePart inner:
                    using (var ms = new MemoryStream())
                    {
                        inner.Message?.WriteTo(ms);
                        var name = inner.ContentDisposition?.FileName ?? inner.ContentType.Name;
                        if (string.IsNullOrWhiteSpace(name)) name = (string.IsNullOrWhiteSpace(inner.Message?.Subject) ? "messaggio" : inner.Message!.Subject) + ".eml";
                        Attachments.Add(new PstAttachment(CleanName(name), "message/rfc822", null, false, ms.ToArray()));
                    }
                    break;
                case MimePart part:
                    using (var ms = new MemoryStream())
                    {
                        part.Content?.DecodeTo(ms);
                        var name = part.FileName;
                        if (string.IsNullOrWhiteSpace(name))
                            name = $"allegato-{Attachments.Count + 1}" + (MimeTypes.TryGetExtension(part.ContentType.MimeType, out var ext) ? ext : "");
                        Attachments.Add(new PstAttachment(CleanName(name), part.ContentType.MimeType, part.ContentId?.Trim('<', '>'), false, ms.ToArray()));
                    }
                    break;
            }
        }

        private static string CleanName(string name) =>
            new string(name.Where(c => c >= ' ').ToArray()).Trim() is { Length: > 0 } clean ? clean : "allegato";

        /// <summary>
        /// Impronta di ciò che non si può perdere: intestazioni, Message-ID, oggetto, testo, nome e contenuto di ogni allegato. Gli a capo
        /// (CRLF o LF) non contano.
        /// </summary>
        public string Fingerprint()
        {
            using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            void Add(string? s)
            {
                var bytes = Encoding.UTF8.GetBytes(Normal(s));
                hash.AppendData(BitConverter.GetBytes(bytes.Length));
                hash.AppendData(bytes);
            }
            Add(Headers);
            Add(MessageId);
            Add(Subject);
            Add(Html ?? "");
            Add(Text);
            foreach (var (name, digest) in Attachments.Select(a => (a.Name, Convert.ToHexString(SHA256.HashData(a.Data))))
                         .OrderBy(a => a.Item1, StringComparer.Ordinal).ThenBy(a => a.Item2, StringComparer.Ordinal))
            {
                Add(name);
                Add(digest);
            }
            return Convert.ToHexString(hash.GetHashAndReset());
        }

        // il carattere nullo non si può scrivere nei testi di un PST
        internal static string Normal(string? s) => (s ?? "").Replace("\0", "").Replace("\r\n", "\n").Replace('\r', '\n').TrimEnd('\n');
    }
}
