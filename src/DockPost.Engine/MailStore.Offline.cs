using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Data.Sqlite;

namespace DockPost.Engine
{
    /// <summary>
    /// Un'azione fatta senza connessione (Offline o casella di prova), da portare sul server quando si torna online.
    /// <see cref="Folder"/>/<see cref="Uid"/> sono la posizione del messaggio sul server; <see cref="Target"/> e
    /// <see cref="LocalUid"/> dove sta ora nell'archivio (spostamenti), o il messaggio a cui si risponde (invii).
    /// </summary>
    public sealed record PendingOp(long Id, string Account, string Kind, long Folder, uint Uid, long? Target, uint? LocalUid,
        bool? Seen, bool? Flagged, long? Extra)
    {
        /// <summary>Letto/contrassegnato.</summary>
        public const string Flags = "flags";
        /// <summary>Spostato (anche nel Cestino).</summary>
        public const string Move = "move";
        /// <summary>Eliminato per sempre.</summary>
        public const string Expunge = "expunge";
        /// <summary>Tutti letti nella cartella.</summary>
        public const string ReadAll = "readall";
        /// <summary>Messaggio in Posta in uscita: <see cref="Folder"/>/<see cref="Uid"/> nella Posta in uscita,
        /// <see cref="Target"/>/<see cref="LocalUid"/> il messaggio a cui risponde, <see cref="Extra"/> la bozza da togliere.</summary>
        public const string Send = "send";
    }

    public sealed partial class MailStore
    {
        /// <summary>Percorso (finto, non esiste sul server) della Posta in uscita di ogni account.</summary>
        public const string OutboxPath = "\u0001outbox";

        /// <summary>La Posta in uscita dell'account (la crea se non c'è).</summary>
        public long EnsureOutbox(string account) => UpsertFolder(account, OutboxPath, "Outbox", FolderKind.Outbox, '\0');

        /// <summary>Mette nella cartella un messaggio che esiste solo nell'archivio, con il suo contenuto. Restituisce il suo UID locale.</summary>
        public uint AddLocal(long folder, MessageHeader header, byte[] eml, string searchableText) =>
            AddLocal(folder, new[] { (header, eml, searchableText) });

        /// <summary>
        /// Come sopra per molti messaggi insieme (importazione): due scritture nell'archivio in tutto, non due per
        /// messaggio. Restituisce l'UID locale del primo; gli altri seguono.
        /// </summary>
        public uint AddLocal(long folder, IReadOnlyList<(MessageHeader Header, byte[] Eml, string Text)> messages)
        {
            if (messages.Count == 0) return 0;
            var hashes = messages.Select(m => WriteBody(m.Eml)).ToList();
            uint first;
            lock (_gate)
            {
                using var c = Open();
                first = NextLocalUid(c, folder);
            }
            AddMessages(folder, messages.Select((m, i) => m.Header with { Uid = first + (uint)i }));
            lock (_gate)
            {
                using var c = Open();
                using var tx = c.BeginTransaction();
                using var cmd = c.CreateCommand();
                cmd.Transaction = tx;
                cmd.CommandText = """
                    UPDATE messages SET body = $h WHERE folder = $f AND uid = $u;
                    UPDATE messages_fts SET text = $t WHERE rowid = (SELECT id FROM messages WHERE folder = $f AND uid = $u);
                    """;
                cmd.Parameters.AddWithValue("$f", folder);
                var h = cmd.Parameters.Add("$h", SqliteType.Text);
                var u = cmd.Parameters.Add("$u", SqliteType.Integer);
                var t = cmd.Parameters.Add("$t", SqliteType.Text);
                for (int i = 0; i < messages.Count; i++)
                {
                    h.Value = hashes[i];
                    u.Value = (long)first + i;
                    t.Value = Searchable(messages[i].Text);
                    cmd.ExecuteNonQuery();
                }
                tx.Commit();
            }
            return first;
        }

        /// <summary>Quanti messaggi (e quanti byte) ha ogni cartella dell'account; con <paramref name="before"/> solo quelli più vecchi.</summary>
        public Dictionary<long, (int Count, long Size)> FolderSizes(string account, DateTimeOffset? before = null)
        {
            lock (_gate)
            {
                using var c = Open();
                using var cmd = c.CreateCommand();
                cmd.CommandText = """
                    SELECT folder, COUNT(*), COALESCE(SUM(size), 0) FROM messages
                    WHERE folder IN (SELECT id FROM folders WHERE account = $a) AND date < $d GROUP BY folder
                    """;
                cmd.Parameters.AddWithValue("$a", account);
                cmd.Parameters.AddWithValue("$d", before?.ToUnixTimeMilliseconds() ?? long.MaxValue);
                using var r = cmd.ExecuteReader();
                var result = new Dictionary<long, (int, long)>();
                while (r.Read()) result[r.GetInt64(0)] = ((int)r.GetInt64(1), r.GetInt64(2));
                return result;
            }
        }

        // ---- Azioni in attesa ---------------------------------------------------------------------------

        public long AddPendingOp(PendingOp op)
        {
            lock (_gate)
            {
                using var c = Open();
                using var cmd = c.CreateCommand();
                cmd.CommandText = """
                    INSERT INTO pending_ops(account, kind, folder, uid, target, local_uid, seen, flagged, extra, created)
                    VALUES($a, $k, $f, $u, $t, $l, $s, $fl, $x, $c);
                    SELECT last_insert_rowid();
                    """;
                Bind(cmd, op);
                cmd.Parameters.AddWithValue("$c", DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
                return (long)cmd.ExecuteScalar()!;
            }
        }

        public void UpdatePendingOp(PendingOp op)
        {
            lock (_gate)
            {
                using var c = Open();
                using var cmd = c.CreateCommand();
                cmd.CommandText = """
                    UPDATE pending_ops SET kind = $k, folder = $f, uid = $u, target = $t, local_uid = $l, seen = $s,
                        flagged = $fl, extra = $x WHERE id = $id
                    """;
                Bind(cmd, op);
                cmd.Parameters.AddWithValue("$id", op.Id);
                cmd.ExecuteNonQuery();
            }
        }

        private static void Bind(SqliteCommand cmd, PendingOp op)
        {
            static object N<T>(T? v) where T : struct => v.HasValue ? v.Value : DBNull.Value;
            cmd.Parameters.AddWithValue("$a", op.Account);
            cmd.Parameters.AddWithValue("$k", op.Kind);
            cmd.Parameters.AddWithValue("$f", op.Folder);
            cmd.Parameters.AddWithValue("$u", (long)op.Uid);
            cmd.Parameters.AddWithValue("$t", N(op.Target));
            cmd.Parameters.AddWithValue("$l", op.LocalUid.HasValue ? (long)op.LocalUid.Value : DBNull.Value);
            cmd.Parameters.AddWithValue("$s", op.Seen.HasValue ? (op.Seen.Value ? 1 : 0) : DBNull.Value);
            cmd.Parameters.AddWithValue("$fl", op.Flagged.HasValue ? (op.Flagged.Value ? 1 : 0) : DBNull.Value);
            cmd.Parameters.AddWithValue("$x", N(op.Extra));
        }

        /// <summary>Azioni in attesa, nell'ordine in cui sono state fatte (di un account o di tutti).</summary>
        public IReadOnlyList<PendingOp> PendingOps(string? account = null)
        {
            lock (_gate)
            {
                using var c = Open();
                using var cmd = c.CreateCommand();
                cmd.CommandText = "SELECT id, account, kind, folder, uid, target, local_uid, seen, flagged, extra FROM pending_ops"
                                  + (account != null ? " WHERE account = $a" : "") + " ORDER BY id";
                if (account != null) cmd.Parameters.AddWithValue("$a", account);
                using var r = cmd.ExecuteReader();
                var list = new List<PendingOp>();
                while (r.Read())
                    list.Add(new PendingOp(r.GetInt64(0), r.GetString(1), r.GetString(2), r.GetInt64(3), (uint)r.GetInt64(4),
                        r.IsDBNull(5) ? null : r.GetInt64(5), r.IsDBNull(6) ? null : (uint)r.GetInt64(6),
                        r.IsDBNull(7) ? null : r.GetInt64(7) != 0, r.IsDBNull(8) ? null : r.GetInt64(8) != 0,
                        r.IsDBNull(9) ? null : r.GetInt64(9)));
                return list;
            }
        }

        public void RemovePendingOp(long id)
        {
            lock (_gate)
            {
                using var c = Open();
                using var cmd = c.CreateCommand();
                cmd.CommandText = "DELETE FROM pending_ops WHERE id = $id";
                cmd.Parameters.AddWithValue("$id", id);
                cmd.ExecuteNonQuery();
            }
        }

        // ---- Segnati per il download --------------------------------------------------------------------

        /// <summary>Segna (o toglie il segno) per scaricare il messaggio completo con "Elabora intestazioni contrassegnate".</summary>
        public void SetDownloadMarks(string account, IEnumerable<string> keys, bool on)
        {
            lock (_gate)
            {
                using var c = Open();
                using var tx = c.BeginTransaction();
                using var cmd = c.CreateCommand();
                cmd.Transaction = tx;
                cmd.CommandText = on
                    ? "INSERT OR REPLACE INTO download_marks(key, account) VALUES($k, $a)"
                    : "DELETE FROM download_marks WHERE key = $k";
                cmd.Parameters.AddWithValue("$a", account);
                var k = cmd.Parameters.Add("$k", SqliteType.Text);
                foreach (var key in keys)
                {
                    k.Value = key;
                    cmd.ExecuteNonQuery();
                }
                tx.Commit();
            }
        }

        /// <summary>Messaggi segnati ancora senza contenuto: dell'account, o solo delle cartelle indicate.</summary>
        public IReadOnlyList<MessageRow> MarkedForDownload(string account, IReadOnlyCollection<long>? folders = null)
        {
            lock (_gate)
            {
                using var c = Open();
                using var cmd = c.CreateCommand();
                var where = folders is { Count: > 0 }
                    ? "m.folder IN (" + string.Join(",", folders.Select((f, i) => { cmd.Parameters.AddWithValue("$f" + i, f); return "$f" + i; })) + ")"
                    : "m.folder IN (SELECT id FROM folders WHERE account = $a)";
                cmd.CommandText = $"""
                    SELECT {RowColumns} FROM messages m
                    WHERE {where} AND m.body IS NULL AND {KeySql} IN (SELECT key FROM download_marks)
                    ORDER BY m.date DESC
                    """;
                cmd.Parameters.AddWithValue("$a", account);
                using var r = cmd.ExecuteReader();
                var list = new List<MessageRow>();
                while (r.Read()) list.Add(ReadRow(r));
                return list;
            }
        }

        /// <summary>Toglie i segni dei messaggi già scaricati o non più nell'archivio.</summary>
        public void CleanDownloadMarks()
        {
            lock (_gate)
            {
                using var c = Open();
                Exec(c, $"""
                    DELETE FROM download_marks WHERE key NOT IN (
                        SELECT {KeySql} FROM messages m WHERE m.body IS NULL)
                    """);
            }
        }
    }
}
