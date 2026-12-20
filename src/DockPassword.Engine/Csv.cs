using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace DockPassword.Engine
{
    /// <summary>
    /// Importazione dai CSV di Chrome, Edge, Firefox, Bitwarden e di DockPassword stesso, ed esportazione.
    /// Le colonne si riconoscono dal nome nella prima riga.
    /// </summary>
    public static class Csv
    {
        private static readonly string[] TitleNames = { "titolo", "title", "name", "nome" };
        private static readonly string[] UserNames = { "utente", "username", "user", "login_username", "email" };
        private static readonly string[] PasswordNames = { "password", "login_password" };
        private static readonly string[] NotesNames = { "note", "notes", "comment" };
        private static readonly string[] UrlNames = { "url", "login_uri", "website" };

        /// <summary>Lancia <see cref="FormatException"/> se non c'è una colonna con le password.</summary>
        public static List<VaultEntry> Import(string text)
        {
            var rows = Parse(text);
            if (rows.Count == 0) throw new FormatException();
            var header = rows[0].Select(h => h.Trim().ToLowerInvariant()).ToList();
            int Column(string[] names) => header.FindIndex(h => names.Contains(h));
            int title = Column(TitleNames), user = Column(UserNames), password = Column(PasswordNames),
                notes = Column(NotesNames), url = Column(UrlNames);
            if (password < 0) throw new FormatException();

            var list = new List<VaultEntry>();
            foreach (var row in rows.Skip(1))
            {
                string Cell(int i) => i >= 0 && i < row.Count ? row[i] : "";
                var address = Cell(url);
                var host = Uri.TryCreate(address, UriKind.Absolute, out var uri) && uri.Host.Length > 0
                    ? (uri.Host.StartsWith("www.", StringComparison.OrdinalIgnoreCase) ? uri.Host[4..] : uri.Host)
                    : address;
                var entry = new VaultEntry
                {
                    Title = Cell(title).Length > 0 ? Cell(title) : host,
                    User = Cell(user),
                    Password = Cell(password),
                    Notes = Cell(notes),
                };
                // L'indirizzo non ha una colonna sua: si tiene nelle note quando il titolo non lo dice già.
                if (host.Length > 0 && !entry.Title.Contains(host, StringComparison.OrdinalIgnoreCase))
                    entry.Notes = entry.Notes.Length > 0 ? entry.Notes + "\n" + address : address;
                if (!entry.IsEmpty) list.Add(entry);
            }
            return list;
        }

        public static string Export(IEnumerable<VaultEntry> entries)
        {
            var sb = new StringBuilder("Titolo,Utente,Password,Note\r\n");
            foreach (var e in entries)
                sb.AppendJoin(',', new[] { e.Title, e.User, e.Password, e.Notes }.Select(Quote)).Append("\r\n");
            return sb.ToString();
        }

        private static string Quote(string s) => "\"" + s.Replace("\"", "\"\"") + "\"";

        private static List<List<string>> Parse(string text)
        {
            text = text.TrimStart('\uFEFF');
            var firstLine = text.Split('\n', 2)[0];
            char separator = firstLine.Count(c => c == ';') > firstLine.Count(c => c == ',') ? ';' : ',';
            var rows = new List<List<string>>();
            var row = new List<string>();
            var cell = new StringBuilder();
            bool quoted = false;

            void EndRow()
            {
                row.Add(cell.ToString());
                cell.Clear();
                if (row.Count > 1 || row[0].Length > 0) rows.Add(row);
                row = new List<string>();
            }

            for (int i = 0; i < text.Length; i++)
            {
                char c = text[i];
                if (quoted)
                {
                    if (c != '"') cell.Append(c);
                    else if (i + 1 < text.Length && text[i + 1] == '"') { cell.Append('"'); i++; }
                    else quoted = false;
                }
                else if (c == '"' && cell.Length == 0) quoted = true;
                else if (c == separator) { row.Add(cell.ToString()); cell.Clear(); }
                else if (c == '\n') EndRow();
                else if (c == '\r' && i + 1 < text.Length && text[i + 1] == '\n') { /* parte dell'a capo */ }
                else cell.Append(c);
            }
            if (cell.Length > 0 || row.Count > 0) EndRow();
            return rows;
        }
    }
}
