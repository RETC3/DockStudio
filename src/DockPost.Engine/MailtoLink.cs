using System;
using System.Collections.Generic;
using System.Linq;

namespace DockPost.Engine
{
    /// <summary>
    /// Un link mailto: (RFC 6068) come quelli dei siti o di "Invia per email": destinatari, oggetto e testo.
    /// Si leggono solo to, cc, bcc, subject e body; tutto il resto (compresi gli allegati che alcuni programmi
    /// accettano con "attach=") si ignora, perché un link non deve poter allegare file del computer.
    /// </summary>
    public sealed record MailtoLink(string To, string Cc, string Bcc, string Subject, string Body)
    {
        public static bool IsMailto(string? text) =>
            text != null && text.TrimStart().StartsWith("mailto:", StringComparison.OrdinalIgnoreCase);

        public static MailtoLink? Parse(string? link)
        {
            if (!IsMailto(link)) return null;
            var rest = link!.Trim()["mailto:".Length..];
            string addresses = rest, query = "";
            int q = rest.IndexOf('?');
            if (q >= 0) { addresses = rest[..q]; query = rest[(q + 1)..]; }

            var to = new List<string>(Split(Decode(addresses)));
            var cc = new List<string>();
            var bcc = new List<string>();
            string subject = "", body = "";
            foreach (var pair in query.Split('&', StringSplitOptions.RemoveEmptyEntries))
            {
                int eq = pair.IndexOf('=');
                var name = Decode(eq < 0 ? pair : pair[..eq]).Trim().ToLowerInvariant();
                var value = eq < 0 ? "" : Decode(pair[(eq + 1)..]);
                switch (name)
                {
                    case "to": to.AddRange(Split(value)); break;
                    case "cc": cc.AddRange(Split(value)); break;
                    case "bcc": bcc.AddRange(Split(value)); break;
                    case "subject": subject = OneLine(value); break;
                    case "body": body = value.Replace("\r\n", "\n").Replace('\r', '\n'); break;
                }
            }
            return new MailtoLink(Join(to), Join(cc), Join(bcc), subject, body);
        }

        private static string Decode(string text)
        {
            // in un mailto il "+" resta un "+" (es. nome+filtro@dominio): solo i %XX vanno decodificati
            try { return Uri.UnescapeDataString(text); }
            catch (UriFormatException) { return text; }
        }

        private static IEnumerable<string> Split(string text) =>
            text.Split(new[] { ',', ';' }, StringSplitOptions.RemoveEmptyEntries).Select(OneLine).Where(a => a.Length > 0);

        private static string Join(IEnumerable<string> addresses) =>
            string.Join(", ", addresses.Distinct(StringComparer.OrdinalIgnoreCase));

        /// <summary>Niente a capo nell'oggetto e negli indirizzi (non devono diventare intestazioni in più).</summary>
        private static string OneLine(string text) =>
            new string(text.Where(ch => ch != '\r' && ch != '\n').ToArray()).Trim();
    }
}
