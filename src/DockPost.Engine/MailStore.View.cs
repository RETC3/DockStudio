using System;
using System.Collections.Generic;
using System.Linq;

namespace DockPost.Engine
{
    public sealed partial class MailStore
    {
        private const string RowKey = "COALESCE(NULLIF(m.message_id, ''), m.folder || ':' || m.uid)";

        /// <summary>
        /// Messaggi da completare (Barra Da fare, promemoria): contrassegnati o con una scadenza di Completa, non
        /// ancora completati, fuori da Cestino e Posta indesiderata. Un messaggio presente in più cartelle (stesso
        /// Message-ID) conta una volta sola.
        /// </summary>
        public IReadOnlyList<MessageRow> ToDo(string? account = null)
        {
            lock (_gate)
            {
                using var c = Open();
                using var cmd = c.CreateCommand();
                cmd.CommandText = $"""
                    SELECT {RowColumns} FROM messages m
                    WHERE m.folder IN (SELECT id FROM folders WHERE kind NOT IN ({(int)FolderKind.Trash}, {(int)FolderKind.Junk}, {(int)FolderKind.Outbox})
                                       AND ($a IS NULL OR account = $a))
                      AND (m.flagged = 1 OR EXISTS(SELECT 1 FROM followups u WHERE u.key = {RowKey} AND u.done = 0))
                      AND NOT EXISTS(SELECT 1 FROM followups u WHERE u.key = {RowKey} AND u.done = 1)
                    ORDER BY m.date DESC LIMIT 1000
                    """;
                cmd.Parameters.AddWithValue("$a", (object?)account ?? DBNull.Value);
                using var r = cmd.ExecuteReader();
                var list = new List<MessageRow>();
                var seen = new HashSet<string>();
                while (r.Read())
                {
                    var row = ReadRow(r);
                    if (seen.Add(row.Key)) list.Add(row);
                }
                return list;
            }
        }

        /// <summary>Indirizzi a cui hai scritto (destinatari della Posta inviata di tutti gli account), in minuscolo.</summary>
        public HashSet<string> Correspondents()
        {
            var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            lock (_gate)
            {
                using var c = Open();
                using var cmd = c.CreateCommand();
                cmd.CommandText = "SELECT m.to_text, m.cc_text FROM messages m JOIN folders f ON f.id = m.folder WHERE f.kind = $sent";
                cmd.Parameters.AddWithValue("$sent", (int)FolderKind.Sent);
                using var r = cmd.ExecuteReader();
                while (r.Read())
                    for (int i = 0; i < 2; i++)
                        if (!r.IsDBNull(i))
                            foreach (var a in DockPost.Engine.AddressBook.AddressesIn(r.GetString(i))) set.Add(a);
            }
            return set;
        }

        /// <summary>Messaggi delle cartelle di un tipo (per esempio Posta inviata) di un account, dal più recente.</summary>
        public IReadOnlyList<MessageRow> MessagesOfKind(string account, FolderKind kind, int limit = 2000)
        {
            var folders = Folders(account).Where(f => f.Kind == kind).Select(f => f.Id).ToList();
            return folders.Count == 0 ? Array.Empty<MessageRow>() : Messages(folders, null, MessageSort.Date, true, limit);
        }
    }
}
