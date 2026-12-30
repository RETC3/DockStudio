using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using MimeKit;

namespace DockPost.Engine
{
    /// <summary>Un destinatario di un messaggio che si sta scrivendo: nome (anche vuoto) e indirizzo.</summary>
    public sealed record Recipient(string Name, string Address)
    {
        private bool HasName => !string.IsNullOrWhiteSpace(Name) && !Name.Trim().Equals(Address, StringComparison.OrdinalIgnoreCase);

        /// <summary>Come si legge: "Nome &lt;indirizzo&gt;", o solo l'indirizzo se il nome manca o è uguale.</summary>
        public string Display => HasName ? $"{Name.Trim()} <{Address}>" : Address;

        /// <summary>Come si scrive in un campo: il nome tra virgolette se contiene segni che dividono gli indirizzi.</summary>
        public string Text => HasName && Name.IndexOfAny(new[] { ',', ';', '<', '>', '"', '@', '(', ')', '[', ']', ':', '\\' }) >= 0
            ? $"\"{Name.Trim().Replace('"', '\'').Replace('\\', '/')}\" <{Address}>"
            : Display;

        /// <summary>Un solo indirizzo, con o senza nome; null se non è un indirizzo.</summary>
        public static Recipient? Parse(string piece)
        {
            piece = piece.Trim();
            if (MailboxAddress.TryParse(ParserOptions.Default, piece, out var m) && Providers.DomainOf(m.Address) != null)
                return new Recipient(m.Name ?? "", m.Address);
            // un nome con segni che lo standard vuole tra virgolette, per esempio "anna@example.com (casa) <anna@example.com>"
            int open = piece.LastIndexOf('<');
            if (open <= 0 || !piece.EndsWith('>')) return null;
            var address = piece[(open + 1)..^1].Trim();
            return MailboxAddress.TryParse(ParserOptions.Default, address, out m) && Providers.DomainOf(m.Address) != null
                ? new Recipient(piece[..open].Trim().Trim('"').Trim(), m.Address) : null;
        }

        /// <summary>
        /// I pezzi di un campo, ognuno con il destinatario riconosciuto (o null) e se dopo c'era un separatore.
        /// "Rossi, Mario &lt;mario@example.com&gt;" senza virgolette resta un destinatario solo.
        /// </summary>
        public static List<(string Piece, Recipient? Person, bool Ended)> Read(string? text)
        {
            var result = new List<(string Piece, Recipient? Person, bool Ended)>();
            char before = '\0';
            foreach (var (piece, separator) in Split(text ?? ""))
            {
                var person = Parse(piece);
                if (person is { Name.Length: > 0 } && before == ',' && piece.EndsWith('>') && result.Count > 0
                    && result[^1] is { Person: null } last && !last.Piece.Contains('@'))
                {
                    result.RemoveAt(result.Count - 1);
                    person = person with { Name = last.Piece + ", " + person.Name };
                    result.Add((person.Text, person, separator != '\0'));
                }
                else result.Add((piece, person, separator != '\0'));
                before = separator;
            }
            return result;
        }

        /// <summary>Divide a virgole, punti e virgola e a capo, tranne dentro virgolette e parentesi angolari.</summary>
        internal static IEnumerable<(string Piece, char Separator)> Split(string text)
        {
            var current = new StringBuilder();
            bool quoted = false, angle = false;
            foreach (var ch in text)
            {
                if (ch == '"') quoted = !quoted;
                if (ch == '<') angle = true;
                if (ch == '>') angle = false;
                if ((ch == ',' || ch == ';' || ch == '\n') && !quoted && !angle)
                {
                    if (current.ToString().Trim() is { Length: > 0 } piece) yield return (piece, ch);
                    current.Clear();
                    continue;
                }
                current.Append(ch);
            }
            if (current.ToString().Trim() is { Length: > 0 } rest) yield return (rest, '\0');
        }
    }
}
