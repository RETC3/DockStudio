using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;
using MimeKit;

namespace DockPost.Engine
{
    public enum DraftKind { New, Reply, ReplyAll, Forward }

    /// <summary>Un messaggio in scrittura.</summary>
    public sealed class Draft
    {
        public string AccountId { get; set; } = "";
        public string To { get; set; } = "";
        public string Cc { get; set; } = "";
        public string Bcc { get; set; } = "";
        public string Subject { get; set; } = "";
        public string Body { get; set; } = "";

        /// <summary>HTML scritto con l'editor ricco; null = si ricava dal testo semplice.</summary>
        public string? HtmlBody { get; set; }

        /// <summary>Immagini dentro il testo (editor ricco), nominate nell'HTML con "cid:".</summary>
        public List<(string ContentId, string Name, byte[] Data, string ContentType)> InlineImages { get; } = new();

        /// <summary>Solo testo semplice, senza parte HTML.</summary>
        public bool PlainTextOnly { get; set; }

        public MessageImportance Importance { get; set; } = MessageImportance.Normal;

        /// <summary>Chiede al destinatario una conferma di lettura (Disposition-Notification-To).</summary>
        public bool RequestReadReceipt { get; set; }

        /// <summary>Copia salvata nella cartella Bozze del server (per sostituirla al salvataggio successivo).</summary>
        public uint? DraftUid { get; set; }
        public List<string> Attachments { get; } = new();

        /// <summary>Allegati del messaggio originale (inoltro): nome e contenuto.</summary>
        public List<(string Name, byte[] Data, string ContentType)> CarriedAttachments { get; } = new();

        /// <summary>Risposta o inoltro (anche come allegato): prende la firma scelta per le risposte.</summary>
        public bool IsResponse { get; set; }

        public string? InReplyTo { get; set; }
        public List<string> References { get; } = new();

        /// <summary>L'originale citato sotto il testo (risposta o inoltro), in testo semplice e in HTML.</summary>
        public string? QuotedText { get; set; }
        public string? QuotedHtml { get; set; }

        /// <summary>Messaggio a cui si risponde (per segnarlo come risposto dopo l'invio): cartella e UID.</summary>
        public (long Folder, uint Uid)? Answers { get; set; }

        /// <summary>
        /// Bozza già salvata e riaperta dalla cartella Bozze: il testo (con la firma) è già in <see cref="HtmlBody"/>,
        /// l'editor lo carica così com'è e non aggiunge di nuovo la firma.
        /// </summary>
        public bool Reopened { get; set; }

        /// <summary>Message-ID della bozza: resta lo stesso a ogni salvataggio, così l'elenco la ritrova.</summary>
        public string? MessageId { get; set; }
    }

    /// <summary>Parole dell'intestazione dell'originale citato, nella lingua dell'interfaccia.</summary>
    public sealed record QuoteLabels(string ReplyPrefix, string ForwardPrefix, string From, string Sent, string To, string Cc, string Subject)
    {
        public static readonly QuoteLabels Italian = new("Re:", "I:", "Da:", "Inviato:", "A:", "Cc:", "Oggetto:");
    }

    /// <summary>Indirizzi scritti dall'utente non validi.</summary>
    public sealed class AddressException : Exception
    {
        public AddressException(string address) : base(address) => Address = address;
        public string Address { get; }
    }

    /// <summary>Crea risposte e inoltri e trasforma una bozza in un messaggio MIME pronto da inviare.</summary>
    public static class Composer
    {
        /// <summary>
        /// Una bozza salvata (cartella Bozze) → bozza da continuare: destinatari, oggetto, testo HTML con le sue
        /// immagini, allegati e risposta a cui appartiene. <paramref name="uid"/> è la copia sul server, che il
        /// salvataggio successivo sostituisce e l'invio toglie.
        /// </summary>
        public static Draft FromSaved(MimeMessage message, Account account, uint? uid)
        {
            var draft = new Draft
            {
                AccountId = account.Id,
                To = ToText(message.To), Cc = ToText(message.Cc), Bcc = ToText(message.Bcc),
                Subject = message.Subject ?? "",
                Body = message.TextBody ?? "",
                Importance = message.Importance,
                RequestReadReceipt = message.Headers.Contains(HeaderId.DispositionNotificationTo),
                DraftUid = uid,
                MessageId = string.IsNullOrWhiteSpace(message.MessageId) ? null : message.MessageId,
                InReplyTo = message.InReplyTo,
                IsResponse = message.InReplyTo != null,
                Reopened = true,
            };
            draft.References.AddRange(message.References);
            var html = message.HtmlBody;
            if (html != null)
            {
                // solo il contenuto del body: l'editor non vuole <html>/<head>
                var start = System.Text.RegularExpressions.Regex.Match(html, @"<body[^>]*>", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
                var end = html.LastIndexOf("</body>", StringComparison.OrdinalIgnoreCase);
                draft.HtmlBody = start.Success ? html[(start.Index + start.Length)..(end > start.Index ? end : html.Length)] : html;
            }
            foreach (var part in message.BodyParts.OfType<MimePart>())
            {
                if (part.Content == null || part is TextPart { IsAttachment: false }) continue;
                using var data = new MemoryStream();
                part.Content.DecodeTo(data);
                var name = part.FileName ?? part.ContentId ?? "allegato";
                var type = part.ContentType.MimeType;
                bool inline = part.ContentId != null && html != null && html.Contains("cid:" + part.ContentId, StringComparison.OrdinalIgnoreCase);
                if (inline) draft.InlineImages.Add((part.ContentId!, name, data.ToArray(), type));
                else draft.CarriedAttachments.Add((name, data.ToArray(), type));
            }
            foreach (var rfc in message.BodyParts.OfType<MessagePart>())
            {
                using var data = new MemoryStream();
                rfc.Message?.WriteTo(data);
                draft.CarriedAttachments.Add(((rfc.Message?.Subject is { Length: > 0 } s ? s : "messaggio") + ".eml", data.ToArray(), "message/rfc822"));
            }
            return draft;
        }

        /// <summary>"a@b.it, Anna <anna@c.it>; d@e.it" → indirizzi; lancia <see cref="AddressException"/> se uno non va.</summary>
        public static List<MailboxAddress> ParseAddresses(string text)
        {
            var list = new List<MailboxAddress>();
            foreach (var piece in SplitAddresses(text))
            {
                if (!MailboxAddress.TryParse(ParserOptions.Default, piece, out var address) || !IsPlausible(address.Address))
                    throw new AddressException(piece);
                list.Add(address);
            }
            return list;
        }

        private static IEnumerable<string> SplitAddresses(string text)
        {
            var current = new StringBuilder();
            bool quoted = false, angle = false;
            foreach (var ch in text ?? "")
            {
                if (ch == '"') quoted = !quoted;
                if (ch == '<') angle = true;
                if (ch == '>') angle = false;
                if ((ch == ',' || ch == ';' || ch == '\n') && !quoted && !angle)
                {
                    if (current.ToString().Trim().Length > 0) yield return current.ToString().Trim();
                    current.Clear();
                    continue;
                }
                current.Append(ch);
            }
            if (current.ToString().Trim().Length > 0) yield return current.ToString().Trim();
        }

        /// <summary>Per una bozza gli indirizzi ancora incompleti si tralasciano invece di fermare il salvataggio.</summary>
        private static List<MailboxAddress> Addresses(string text, bool lenient)
        {
            if (!lenient) return ParseAddresses(text);
            var list = new List<MailboxAddress>();
            foreach (var piece in SplitAddresses(text))
                if (MailboxAddress.TryParse(ParserOptions.Default, piece, out var a) && IsPlausible(a.Address)) list.Add(a);
            return list;
        }

        private static bool IsPlausible(string address) => Providers.DomainOf(address) != null;

        public static string ToText(IEnumerable<InternetAddress> addresses) =>
            string.Join(", ", addresses.OfType<MailboxAddress>().Select(a =>
                string.IsNullOrWhiteSpace(a.Name) ? a.Address : $"{a.Name} <{a.Address}>"));

        /// <summary>Oggetto con un solo "Re:" o "I:" davanti (anche se l'originale aveva "RE:", "R:", "Fwd:"...).</summary>
        public static string PrefixSubject(string subject, string prefix)
        {
            var s = (subject ?? "").Trim();
            while (true)
            {
                var lower = s.ToLowerInvariant();
                var found = new[] { "re:", "r:", "aw:", "fw:", "fwd:", "i:", "inoltra:" }.FirstOrDefault(p => lower.StartsWith(p));
                if (found == null) break;
                s = s[found.Length..].TrimStart();
            }
            return prefix + " " + s;
        }

        /// <summary>
        /// Risposta, risposta a tutti o inoltro di un messaggio ricevuto. Il testo da scrivere resta vuoto;
        /// l'originale va in <see cref="Draft.QuotedText"/> e <see cref="Draft.QuotedHtml"/>, sotto un'intestazione
        /// Da/Inviato/A/Oggetto, e si aggiunge sotto il testo all'invio.
        /// </summary>
        public static Draft Respond(DraftKind kind, MessageContent original, Account account, QuoteLabels? labels = null,
            IFormatProvider? culture = null)
        {
            labels ??= QuoteLabels.Italian;
            culture ??= System.Globalization.CultureInfo.CurrentCulture;
            var m = original.Message;
            var draft = new Draft { AccountId = account.Id, IsResponse = true };
            var mine = account.Email;
            bool IsMine(MailboxAddress a) => string.Equals(a.Address, mine, StringComparison.OrdinalIgnoreCase);

            // intestazione dell'originale, come nei programmi di posta più diffusi
            var date = m.Date.ToLocalTime().ToString("f", culture);
            var text = new StringBuilder();
            text.AppendLine(labels.From + " " + ToText(m.From));
            text.AppendLine(labels.Sent + " " + date);
            text.AppendLine(labels.To + " " + ToText(m.To));
            if (m.Cc.Count > 0) text.AppendLine(labels.Cc + " " + ToText(m.Cc));
            text.AppendLine(labels.Subject + " " + m.Subject);
            string H(string v) => WebUtility.HtmlEncode(v);
            var html = new StringBuilder("<hr style=\"border:none;border-top:1px solid #ccc\"><div style=\"font-family:Segoe UI,Arial,sans-serif;font-size:11pt\">");
            html.Append($"<b>{H(labels.From)}</b> {H(ToText(m.From))}<br>");
            html.Append($"<b>{H(labels.Sent)}</b> {H(date)}<br>");
            html.Append($"<b>{H(labels.To)}</b> {H(ToText(m.To))}<br>");
            if (m.Cc.Count > 0) html.Append($"<b>{H(labels.Cc)}</b> {H(ToText(m.Cc))}<br>");
            html.Append($"<b>{H(labels.Subject)}</b> {H(m.Subject ?? "")}</div><br>");
            html.Append(OriginalHtml(original));
            draft.QuotedHtml = html.ToString();
            foreach (var image in original.EmbeddedImages()) draft.InlineImages.Add(image);

            if (kind == DraftKind.Forward)
            {
                draft.Subject = PrefixSubject(m.Subject ?? "", labels.ForwardPrefix);
                draft.QuotedText = text + "\n" + original.PlainText;
                for (int i = 0; i < original.Attachments.Count; i++)
                {
                    using var ms = new MemoryStream();
                    original.WriteAttachment(i, ms);
                    draft.CarriedAttachments.Add((original.Attachments[i].FileName, ms.ToArray(), original.Attachments[i].ContentType));
                }
                return draft;
            }

            draft.Subject = PrefixSubject(m.Subject ?? "", labels.ReplyPrefix);
            var replyTo = m.ReplyTo.Mailboxes.Any() ? m.ReplyTo.Mailboxes.ToList() : m.From.Mailboxes.ToList();
            // risposta a un messaggio inviato da sé: si scrive di nuovo ai destinatari
            if (replyTo.All(IsMine) && m.To.Mailboxes.Any()) replyTo = m.To.Mailboxes.ToList();
            draft.To = ToText(replyTo);
            if (kind == DraftKind.ReplyAll)
            {
                var seen = new HashSet<string>(replyTo.Select(a => a.Address), StringComparer.OrdinalIgnoreCase) { mine };
                var cc = m.To.Mailboxes.Concat(m.Cc.Mailboxes).Where(a => seen.Add(a.Address)).ToList();
                draft.Cc = ToText(cc);
            }

            if (!string.IsNullOrEmpty(m.MessageId))
            {
                draft.InReplyTo = m.MessageId;
                draft.References.AddRange(m.References);
                draft.References.Add(m.MessageId);
            }
            var quoted = string.Join("\n", original.PlainText.Replace("\r\n", "\n").Split('\n').Select(l => l.StartsWith('>') ? ">" + l : "> " + l));
            draft.QuotedText = text + "\n" + quoted;
            return draft;
        }

        /// <summary>Il corpo HTML dell'originale (senza head, script e stili esterni) o il suo testo semplice in HTML.</summary>
        private static string OriginalHtml(MessageContent original)
        {
            var html = original.Message.HtmlBody;
            if (string.IsNullOrWhiteSpace(html)) return TextToHtmlFragment(original.PlainText);
            var parser = new AngleSharp.Html.Parser.HtmlParser(new AngleSharp.Html.Parser.HtmlParserOptions { IsScripting = false });
            var doc = parser.ParseDocument(html);
            foreach (var bad in doc.QuerySelectorAll("script, iframe, object, embed, form, link, meta, base").ToList()) bad.Remove();
            foreach (var el in doc.All)
                foreach (var attr in el.Attributes.Where(a => a.Name.StartsWith("on", StringComparison.OrdinalIgnoreCase)).Select(a => a.Name).ToList())
                    el.RemoveAttribute(attr);
            var styles = string.Concat(doc.QuerySelectorAll("style").Select(st => st.OuterHtml));
            return "<div>" + styles + (doc.Body?.InnerHtml ?? "") + "</div>";
        }

        /// <summary>
        /// Bozza → messaggio MIME: testo semplice e HTML con gli stessi contenuti (link cliccabili, citazioni
        /// rientrate), allegati. Lancia <see cref="AddressException"/> per un indirizzo non valido.
        /// </summary>
        public static MimeMessage Build(Draft draft, Account account, DateTimeOffset? now = null, bool forDraft = false)
        {
            var message = new MimeMessage();
            message.From.Add(new MailboxAddress(account.DisplayName, account.Email));
            message.To.AddRange(Addresses(draft.To, forDraft));
            message.Cc.AddRange(Addresses(draft.Cc, forDraft));
            message.Bcc.AddRange(Addresses(draft.Bcc, forDraft));
            message.Subject = draft.Subject ?? "";
            message.Date = now ?? DateTimeOffset.Now;
            message.MessageId = draft.MessageId ??= MimeKit.Utils.MimeUtils.GenerateMessageId(Providers.DomainOf(account.Email) ?? "dockpost.local");
            if (draft.InReplyTo != null) message.InReplyTo = draft.InReplyTo;
            foreach (var r in draft.References) message.References.Add(r);
            message.Headers.Add("User-Agent", "DockPost");
            if (draft.Importance != MessageImportance.Normal)
            {
                message.Importance = draft.Importance;
                message.XPriority = draft.Importance == MessageImportance.High ? XMessagePriority.High : XMessagePriority.Low;
            }
            if (draft.RequestReadReceipt)
                message.Headers.Add(HeaderId.DispositionNotificationTo, new MailboxAddress(account.DisplayName, account.Email).ToString());

            var plain = draft.QuotedText == null ? draft.Body : draft.Body.TrimEnd() + "\n\n" + draft.QuotedText;
            var body = new BodyBuilder { TextBody = plain };
            if (!draft.PlainTextOnly)
            {
                var fragment = (draft.HtmlBody ?? TextToHtmlFragment(draft.Body)) + (draft.QuotedHtml ?? "");
                body.HtmlBody = "<html><head><meta charset=\"utf-8\"></head><body>" + fragment + "</body></html>";
                foreach (var (cid, name, data, type) in draft.InlineImages)
                {
                    var res = body.LinkedResources.Add(name, data, ContentType.TryParse(type, out var it) ? it : new ContentType("image", "png"));
                    res.ContentId = cid;
                }
            }
            foreach (var path in draft.Attachments)
                body.Attachments.Add(path);
            foreach (var (name, data, type) in draft.CarriedAttachments)
                body.Attachments.Add(name, data, ContentType.TryParse(type, out var ct) ? ct : new ContentType("application", "octet-stream"));
            message.Body = body.ToMessageBody();
            return message;
        }

        /// <summary>Testo semplice → HTML: paragrafi, a capo, link e citazioni come blockquote.</summary>
        public static string TextToHtmlFragment(string text)
        {
            var sb = new StringBuilder("<div style=\"font-family:Segoe UI,Arial,sans-serif;font-size:11pt\">");
            int level = 0;
            foreach (var raw in (text ?? "").Replace("\r\n", "\n").Split('\n'))
            {
                int quote = 0;
                var line = raw;
                while (line.StartsWith('>')) { quote++; line = line[1..]; if (line.StartsWith(' ')) line = line[1..]; }
                while (level < quote) { sb.Append("<blockquote style=\"margin:0 0 0 .8ex;border-left:2px solid #ccc;padding-left:1ex\">"); level++; }
                while (level > quote) { sb.Append("</blockquote>"); level--; }
                foreach (var run in Blocks.LinkRuns(line))
                {
                    var encoded = WebUtility.HtmlEncode(run.Text);
                    sb.Append(run.Link != null ? $"<a href=\"{WebUtility.HtmlEncode(run.Link)}\">{encoded}</a>" : encoded);
                }
                sb.Append("<br>");
            }
            while (level-- > 0) sb.Append("</blockquote>");
            sb.Append("</div>");
            return sb.ToString();
        }

        /// <summary>Testo semplice → documento HTML completo.</summary>
        public static string TextToHtml(string text) => "<html><body>" + TextToHtmlFragment(text) + "</body></html>";
    }
}
