using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;
using AngleSharp.Html.Parser;

namespace DockPost.Engine
{
    /// <summary>
    /// Il messaggio aperto come pagina HTML da stampare (dal browser): intestazione con mittente, destinatari, data
    /// e oggetto, poi il testo. Script, moduli e contenuti attivi sono tolti; le immagini interne diventano "data:",
    /// quelle remote restano fuori se l'utente non le ha permesse.
    /// </summary>
    public static class MessageExport
    {
        public static string PrintableHtml(MessageContent content, QuoteLabels labels, IFormatProvider culture, bool allowRemoteImages)
        {
            var m = content.Message;
            string H(string? v) => WebUtility.HtmlEncode(v ?? "");
            var sb = new StringBuilder();
            sb.Append("<!doctype html><html><head><meta charset=\"utf-8\"><title>").Append(H(m.Subject)).Append("</title>");
            sb.Append("<style>body{font-family:Segoe UI,Arial,sans-serif;font-size:11pt;margin:24px;color:#111}");
            sb.Append("table.h{border-collapse:collapse;margin-bottom:12px}table.h td{padding:2px 12px 2px 0;vertical-align:top}");
            sb.Append("h1{font-size:16pt;margin:0 0 10px}hr{border:none;border-top:1px solid #bbb;margin:12px 0}");
            sb.Append("@media print{body{margin:0}}</style></head><body>");
            sb.Append("<h1>").Append(H(m.Subject)).Append("</h1><table class=\"h\">");
            void Row(string label, string value)
            {
                if (value.Length == 0) return;
                sb.Append("<tr><td><b>").Append(H(label)).Append("</b></td><td>").Append(H(value)).Append("</td></tr>");
            }
            Row(labels.From, Composer.ToText(m.From));
            Row(labels.Sent, m.Date.ToLocalTime().ToString("f", culture));
            Row(labels.To, Composer.ToText(m.To));
            Row(labels.Cc, Composer.ToText(m.Cc));
            if (content.Attachments.Count > 0) Row("📎", string.Join(", ", content.Attachments.Select(a => a.FileName)));
            sb.Append("</table><hr>");
            sb.Append(BodyHtml(content, allowRemoteImages));
            sb.Append("<script>window.addEventListener('load',function(){setTimeout(function(){window.print()},300)})</script>");
            sb.Append("</body></html>");
            return sb.ToString();
        }

        private static string BodyHtml(MessageContent content, bool allowRemote)
        {
            var html = content.Message.HtmlBody;
            if (string.IsNullOrWhiteSpace(html)) return Composer.TextToHtmlFragment(content.PlainText);
            var images = content.EmbeddedImages().ToDictionary(i => i.ContentId, i => i, StringComparer.OrdinalIgnoreCase);
            var doc = new HtmlParser(new HtmlParserOptions { IsScripting = false }).ParseDocument(html);
            foreach (var bad in doc.QuerySelectorAll("script, iframe, object, embed, form, link, meta, base, frame, frameset").ToList()) bad.Remove();
            foreach (var el in doc.All.ToList())
            {
                foreach (var attr in el.Attributes.Where(a => a.Name.StartsWith("on", StringComparison.OrdinalIgnoreCase)).Select(a => a.Name).ToList())
                    el.RemoveAttribute(attr);
                if (el.LocalName == "a" && Blocks.SafeLink(el.GetAttribute("href")) == null) el.RemoveAttribute("href");
                if (el.LocalName != "img") continue;
                var src = (el.GetAttribute("src") ?? "").Trim();
                if (src.StartsWith("cid:", StringComparison.OrdinalIgnoreCase) && images.TryGetValue(src[4..].Trim('<', '>'), out var img))
                    el.SetAttribute("src", $"data:{img.ContentType};base64,{Convert.ToBase64String(img.Data)}");
                else if (src.StartsWith("http", StringComparison.OrdinalIgnoreCase) && !allowRemote)
                    el.Remove();
            }
            var styles = string.Concat(doc.QuerySelectorAll("style").Select(st => st.OuterHtml));
            return styles + (doc.Body?.InnerHtml ?? "");
        }

        /// <summary>Salva tutti gli allegati nella cartella, senza sovrascrivere (nome (2).ext...). Restituisce quanti.</summary>
        public static int SaveAttachments(MessageContent content, string folder)
        {
            Directory.CreateDirectory(folder);
            int saved = 0;
            foreach (var a in content.Attachments)
            {
                var path = Path.Combine(folder, a.FileName);
                var name = Path.GetFileNameWithoutExtension(a.FileName);
                var ext = Path.GetExtension(a.FileName);
                for (int n = 2; File.Exists(path); n++) path = Path.Combine(folder, $"{name} ({n}){ext}");
                using var fs = File.Create(path);
                content.WriteAttachment(a.Index, fs);
                saved++;
            }
            return saved;
        }
    }
}
