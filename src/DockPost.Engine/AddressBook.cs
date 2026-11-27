using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using MimeKit;

namespace DockPost.Engine
{
    /// <summary>Un indirizzo da proporre mentre si scrivono i destinatari.</summary>
    public sealed record Contact(string Name, string Address, int Score)
    {
        /// <summary>Come va scritto nel campo: "Nome &lt;indirizzo&gt;" o solo l'indirizzo.</summary>
        public string Display => string.IsNullOrWhiteSpace(Name) || Name.Equals(Address, StringComparison.OrdinalIgnoreCase)
            ? Address
            : $"{Name} <{Address}>";
    }

    /// <summary>
    /// Rubrica ricavata dalla posta già scaricata: chi ti ha scritto e, con più peso, chi hai scritto tu
    /// (destinatari della posta inviata). Esclusi i tuoi indirizzi e quelli a cui non si risponde (noreply).
    /// </summary>
    public sealed class AddressBook
    {
        /// <summary>Peso di un messaggio inviato rispetto a uno ricevuto.</summary>
        public const int SentWeight = 5;

        private readonly List<Contact> _contacts;

        private AddressBook(List<Contact> contacts) => _contacts = contacts;

        public int Count => _contacts.Count;

        public static AddressBook Build(
            IEnumerable<(string Name, string Address, int Count)> senders,
            IEnumerable<string> sentRecipients,
            IEnumerable<string> ownAddresses)
        {
            var own = new HashSet<string>(ownAddresses.Where(a => !string.IsNullOrWhiteSpace(a)), StringComparer.OrdinalIgnoreCase);
            var byAddress = new Dictionary<string, (string Name, int Score)>(StringComparer.OrdinalIgnoreCase);

            void Add(string? name, string? address, int score)
            {
                address = address?.Trim();
                if (string.IsNullOrEmpty(address) || own.Contains(address) || !IsReplyable(address) || Providers.DomainOf(address) == null) return;
                name = (name ?? "").Trim().Trim('"', '\'').Trim();
                if (byAddress.TryGetValue(address, out var known))
                    byAddress[address] = (known.Name.Length > 0 ? known.Name : name, known.Score + score);
                else
                    byAddress[address] = (name, score);
            }

            foreach (var (name, address, count) in senders) Add(name, address, Math.Max(1, count));
            foreach (var text in sentRecipients)
            {
                if (string.IsNullOrWhiteSpace(text) || !InternetAddressList.TryParse(text, out var list)) continue;
                foreach (var m in list.Mailboxes) Add(m.Name, m.Address, SentWeight);
            }

            var contacts = byAddress.Select(kv => new Contact(kv.Value.Name, kv.Key, kv.Value.Score))
                .OrderByDescending(c => c.Score).ThenBy(c => c.Address, StringComparer.OrdinalIgnoreCase).ToList();
            return new AddressBook(contacts);
        }

        /// <summary>
        /// Indirizzi che iniziano come <paramref name="query"/> (l'indirizzo, il nome o una sua parola), i più usati
        /// per primi; quelli in <paramref name="exclude"/> (già nel campo) restano fuori.
        /// </summary>
        public IReadOnlyList<Contact> Suggest(string query, IEnumerable<string>? exclude = null, int limit = 8)
        {
            var q = Fold(query.Trim());
            if (q.Length == 0) return Array.Empty<Contact>();
            var skip = new HashSet<string>(exclude ?? Enumerable.Empty<string>(), StringComparer.OrdinalIgnoreCase);
            var result = new List<Contact>();
            foreach (var c in _contacts)
            {
                if (skip.Contains(c.Address)) continue;
                if (!Matches(c, q)) continue;
                result.Add(c);
                if (result.Count >= limit) break;
            }
            return result;
        }

        private static bool Matches(Contact c, string q)
        {
            if (Fold(c.Address).StartsWith(q, StringComparison.Ordinal)) return true;
            var name = Fold(c.Name);
            if (name.Length == 0) return false;
            if (name.StartsWith(q, StringComparison.Ordinal)) return true;
            foreach (var word in name.Split(new[] { ' ', '.', '-', ',' }, StringSplitOptions.RemoveEmptyEntries))
                if (word.StartsWith(q, StringComparison.Ordinal)) return true;
            return false;
        }

        /// <summary>Il pezzo dopo l'ultima virgola o punto e virgola: quello che si sta scrivendo.</summary>
        public static string LastToken(string? field)
        {
            field ??= "";
            int cut = Math.Max(field.LastIndexOf(','), field.LastIndexOf(';'));
            return field[(cut + 1)..].TrimStart();
        }

        /// <summary>Sostituisce il pezzo che si sta scrivendo con l'indirizzo scelto, seguito da ", ".</summary>
        public static string Complete(string? field, Contact contact)
        {
            field ??= "";
            int cut = Math.Max(field.LastIndexOf(','), field.LastIndexOf(';'));
            var head = cut < 0 ? "" : field[..(cut + 1)].TrimEnd() + " ";
            return head + contact.Display + ", ";
        }

        /// <summary>Indirizzi già scritti nel campo (per non riproporli).</summary>
        public static IEnumerable<string> AddressesIn(string? field)
        {
            if (string.IsNullOrWhiteSpace(field)) yield break;
            foreach (var piece in field.Split(',', ';'))
                if (MailboxAddress.TryParse(ParserOptions.Default, piece.Trim(), out var m) && Providers.DomainOf(m.Address) != null)
                    yield return m.Address;
        }

        private static bool IsReplyable(string address)
        {
            var local = address.Split('@')[0].ToLowerInvariant();
            return !(local.Contains("noreply") || local.Contains("no-reply") || local.Contains("no_reply")
                     || local.Contains("donotreply") || local.Contains("do-not-reply") || local == "mailer-daemon" || local == "postmaster");
        }

        /// <summary>Minuscole e senza accenti: "Nicolò" si trova scrivendo "nicolo".</summary>
        private static string Fold(string text)
        {
            var d = text.ToLowerInvariant().Normalize(NormalizationForm.FormD);
            var sb = new StringBuilder(d.Length);
            foreach (var ch in d)
                if (CharUnicodeInfo.GetUnicodeCategory(ch) != UnicodeCategory.NonSpacingMark) sb.Append(ch);
            return sb.ToString();
        }
    }
}
