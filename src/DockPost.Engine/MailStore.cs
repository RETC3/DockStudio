using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using Microsoft.Data.Sqlite;

namespace DockPost.Engine
{
    /// <summary>Tipo di cartella, per l'icona, l'ordine e le azioni (Elimina sposta nel Cestino...).</summary>
    public enum FolderKind
    {
        Inbox = 0,
        Drafts = 1,
        Sent = 2,
        Archive = 3,
        Junk = 4,
        Trash = 5,
        /// <summary>Posta in uscita: solo nell'archivio locale, i messaggi in attesa di partire.</summary>
        Outbox = 6,
        Other = 9,
    }

    public sealed record FolderInfo(long Id, string AccountId, string Path, string Name, FolderKind Kind,
        int Unread, int Total, uint UidValidity, uint LastUid, char Separator)
    {
        /// <summary>Profondità nell'albero (0 = cartella principale).</summary>
        public int Depth => Separator == '\0' ? 0 : Path.Count(c => c == Separator);
    }

    /// <summary>Intestazione di un messaggio come arriva dal server, prima di salvarla.</summary>
    public sealed record MessageHeader(
        uint Uid,
        string? MessageId,
        string? InReplyTo,
        string Subject,
        string FromName,
        string FromAddress,
        string To,
        string Cc,
        DateTimeOffset Date,
        bool Seen,
        bool Flagged,
        bool Answered,
        long Size,
        bool HasAttachments,
        string Preview);

    /// <summary>Una riga dell'elenco dei messaggi.</summary>
    public sealed record MessageRow(
        long Id,
        long FolderId,
        uint Uid,
        string? MessageId,
        string Subject,
        string FromName,
        string FromAddress,
        string To,
        string Cc,
        DateTimeOffset Date,
        bool Seen,
        bool Flagged,
        bool Answered,
        bool HasAttachments,
        string Preview,
        bool HasBody,
        long Size = 0,
        string? InReplyTo = null,
        string[]? Categories = null,
        DateTimeOffset? Due = null,
        bool Completed = false,
        bool MarkedForDownload = false)
    {
        public string Sender => string.IsNullOrWhiteSpace(FromName) ? FromAddress : FromName;

        /// <summary>Categorie assegnate (mai null).</summary>
        public string[] Tags => Categories ?? Array.Empty<string>();

        /// <summary>Chiave che resta la stessa anche se il messaggio cambia cartella: il Message-ID, se c'è.</summary>
        public string Key => MailStore.KeyOf(MessageId, FolderId, Uid);
    }

    /// <summary>Ordine dell'elenco dei messaggi.</summary>
    public enum MessageSort { Date, Sender, Subject, Size, To, Categories, Flag, Attachments, FlagStart, FlagDue }

    /// <summary>
    /// Archivio locale della posta: un database SQLite (cartelle, intestazioni, indice di ricerca) e accanto i
    /// messaggi completi in formato .eml, ognuno in un file chiamato con la sua impronta SHA-256 (scritto una volta,
    /// mai modificato). Così l'elenco si apre subito anche con decine di migliaia di messaggi e la posta già
    /// scaricata si legge senza rete.
    /// </summary>
    public sealed partial class MailStore
    {
        private readonly string _connection;
        private readonly object _gate = new();

        public MailStore(string folder)
        {
            Folder = folder;
            Directory.CreateDirectory(folder);
            Directory.CreateDirectory(BodiesFolder);
            _connection = new SqliteConnectionStringBuilder
            {
                DataSource = Path.Combine(folder, "store.db"),
                Mode = SqliteOpenMode.ReadWriteCreate,
                Cache = SqliteCacheMode.Private,
                Pooling = true,
            }.ToString();
            Migrate();
        }

        public string Folder { get; }
        public string BodiesFolder => Path.Combine(Folder, "bodies");

        private SqliteConnection Open()
        {
            var c = new SqliteConnection(_connection);
            c.Open();
            using var cmd = c.CreateCommand();
            cmd.CommandText = "PRAGMA foreign_keys = ON; PRAGMA busy_timeout = 5000;";
            cmd.ExecuteNonQuery();
            return c;
        }

        private void Migrate()
        {
            using var c = Open();
            Exec(c, "PRAGMA journal_mode = WAL;");
            Exec(c, """
                CREATE TABLE IF NOT EXISTS folders (
                    id INTEGER PRIMARY KEY,
                    account TEXT NOT NULL,
                    path TEXT NOT NULL,
                    name TEXT NOT NULL,
                    kind INTEGER NOT NULL,
                    separator INTEGER NOT NULL DEFAULT 0,
                    uidvalidity INTEGER NOT NULL DEFAULT 0,
                    last_uid INTEGER NOT NULL DEFAULT 0,
                    UNIQUE(account, path));
                CREATE TABLE IF NOT EXISTS messages (
                    id INTEGER PRIMARY KEY,
                    folder INTEGER NOT NULL REFERENCES folders(id) ON DELETE CASCADE,
                    uid INTEGER NOT NULL,
                    message_id TEXT,
                    in_reply_to TEXT,
                    subject TEXT NOT NULL,
                    from_name TEXT NOT NULL,
                    from_addr TEXT NOT NULL,
                    to_text TEXT NOT NULL,
                    cc_text TEXT NOT NULL,
                    date INTEGER NOT NULL,
                    seen INTEGER NOT NULL,
                    flagged INTEGER NOT NULL,
                    answered INTEGER NOT NULL,
                    size INTEGER NOT NULL,
                    attachments INTEGER NOT NULL,
                    preview TEXT NOT NULL,
                    body TEXT,
                    UNIQUE(folder, uid));
                CREATE INDEX IF NOT EXISTS messages_by_date ON messages(folder, date DESC);
                CREATE VIRTUAL TABLE IF NOT EXISTS messages_fts USING fts5(
                    subject, sender, recipients, text, tokenize = 'unicode61 remove_diacritics 2');
                CREATE TABLE IF NOT EXISTS message_tags (
                    key TEXT NOT NULL,
                    category TEXT NOT NULL,
                    PRIMARY KEY(key, category));
                CREATE TABLE IF NOT EXISTS followups (
                    key TEXT PRIMARY KEY,
                    due INTEGER,
                    done INTEGER NOT NULL DEFAULT 0);
                CREATE TABLE IF NOT EXISTS ignored (
                    key TEXT PRIMARY KEY,
                    account TEXT NOT NULL,
                    topic TEXT NOT NULL);
                CREATE TABLE IF NOT EXISTS state (
                    name TEXT PRIMARY KEY,
                    value TEXT NOT NULL);
                CREATE INDEX IF NOT EXISTS messages_by_message_id ON messages(message_id);
                CREATE TABLE IF NOT EXISTS pending_ops (
                    id INTEGER PRIMARY KEY,
                    account TEXT NOT NULL,
                    kind TEXT NOT NULL,
                    folder INTEGER NOT NULL,
                    uid INTEGER NOT NULL,
                    target INTEGER,
                    local_uid INTEGER,
                    seen INTEGER,
                    flagged INTEGER,
                    extra INTEGER,
                    created INTEGER NOT NULL);
                CREATE TABLE IF NOT EXISTS download_marks (
                    key TEXT PRIMARY KEY,
                    account TEXT NOT NULL);
                """);
            // 1.4: quando è stato messo il contrassegno (per l'ordine Contrassegno: Data inizio)
            if (!HasColumn(c, "followups", "started")) Exec(c, "ALTER TABLE followups ADD COLUMN started INTEGER;");
            // 1.8.4: cartelle in cui la graffetta degli allegati è già stata ricontrollata
            if (!HasColumn(c, "folders", "attachments_checked")) Exec(c, "ALTER TABLE folders ADD COLUMN attachments_checked INTEGER NOT NULL DEFAULT 0;");
        }

        private static bool HasColumn(SqliteConnection c, string table, string column)
        {
            using var cmd = c.CreateCommand();
            cmd.CommandText = $"SELECT COUNT(*) FROM pragma_table_info('{table}') WHERE name = $n";
            cmd.Parameters.AddWithValue("$n", column);
            return Convert.ToInt64(cmd.ExecuteScalar()) > 0;
        }

        /// <summary>Chiave di un messaggio per categorie, scadenze e conversazioni ignorate (vedi <see cref="MessageRow.Key"/>).</summary>
        public static string KeyOf(string? messageId, long folder, uint uid) =>
            string.IsNullOrEmpty(messageId) ? folder.ToString(System.Globalization.CultureInfo.InvariantCulture) + ":" + uid : messageId;

        private const string KeySql = "COALESCE(NULLIF(m.message_id, ''), m.folder || ':' || m.uid)";

        private static void Exec(SqliteConnection c, string sql, SqliteTransaction? tx = null)
        {
            using var cmd = c.CreateCommand();
            cmd.Transaction = tx;
            cmd.CommandText = sql;
            cmd.ExecuteNonQuery();
        }

        // ---- Cartelle ------------------------------------------------------------------------------------

        public long UpsertFolder(string account, string path, string name, FolderKind kind, char separator)
        {
            lock (_gate)
            {
                using var c = Open();
                using var cmd = c.CreateCommand();
                cmd.CommandText = """
                    INSERT INTO folders(account, path, name, kind, separator) VALUES($a, $p, $n, $k, $s)
                    ON CONFLICT(account, path) DO UPDATE SET name = excluded.name, kind = excluded.kind, separator = excluded.separator;
                    SELECT id FROM folders WHERE account = $a AND path = $p;
                    """;
                cmd.Parameters.AddWithValue("$a", account);
                cmd.Parameters.AddWithValue("$p", path);
                cmd.Parameters.AddWithValue("$n", name);
                cmd.Parameters.AddWithValue("$k", (int)kind);
                cmd.Parameters.AddWithValue("$s", (int)separator);
                return (long)cmd.ExecuteScalar()!;
            }
        }

        /// <summary>Toglie le cartelle che sul server non ci sono più (con i loro messaggi).</summary>
        public void RemoveFoldersExcept(string account, IReadOnlyCollection<string> paths)
        {
            lock (_gate)
            {
                using var c = Open();
                using var tx = c.BeginTransaction();
                var existing = new List<(long Id, string Path)>();
                using (var cmd = c.CreateCommand())
                {
                    cmd.Transaction = tx;
                    // la Posta in uscita è solo locale: il server non la elenca ma non va tolta
                    cmd.CommandText = "SELECT id, path FROM folders WHERE account = $a AND kind <> $outbox";
                    cmd.Parameters.AddWithValue("$a", account);
                    cmd.Parameters.AddWithValue("$outbox", (int)FolderKind.Outbox);
                    using var r = cmd.ExecuteReader();
                    while (r.Read()) existing.Add((r.GetInt64(0), r.GetString(1)));
                }
                var keep = new HashSet<string>(paths);
                foreach (var (id, path) in existing)
                    if (!keep.Contains(path)) DeleteFolder(c, tx, id);
                tx.Commit();
            }
        }

        private static void DeleteFolder(SqliteConnection c, SqliteTransaction tx, long id)
        {
            using var cmd = c.CreateCommand();
            cmd.Transaction = tx;
            cmd.CommandText = """
                DELETE FROM messages_fts WHERE rowid IN (SELECT id FROM messages WHERE folder = $f);
                DELETE FROM messages WHERE folder = $f;
                DELETE FROM folders WHERE id = $f;
                """;
            cmd.Parameters.AddWithValue("$f", id);
            cmd.ExecuteNonQuery();
        }

        public void RemoveAccount(string account)
        {
            lock (_gate)
            {
                using var c = Open();
                using var tx = c.BeginTransaction();
                var ids = new List<long>();
                using (var cmd = c.CreateCommand())
                {
                    cmd.Transaction = tx;
                    cmd.CommandText = "SELECT id FROM folders WHERE account = $a";
                    cmd.Parameters.AddWithValue("$a", account);
                    using var r = cmd.ExecuteReader();
                    while (r.Read()) ids.Add(r.GetInt64(0));
                }
                foreach (var id in ids) DeleteFolder(c, tx, id);
                tx.Commit();
            }
            SweepBodies();
        }

        public IReadOnlyList<FolderInfo> Folders(string account)
        {
            lock (_gate)
            {
                using var c = Open();
                using var cmd = c.CreateCommand();
                cmd.CommandText = """
                    SELECT f.id, f.account, f.path, f.name, f.kind, f.separator, f.uidvalidity, f.last_uid,
                           (SELECT COUNT(*) FROM messages m WHERE m.folder = f.id AND m.seen = 0),
                           (SELECT COUNT(*) FROM messages m WHERE m.folder = f.id)
                    FROM folders f WHERE f.account = $a
                    ORDER BY CASE WHEN f.kind = 9 THEN 1 ELSE 0 END, f.kind, f.path COLLATE NOCASE
                    """;
                cmd.Parameters.AddWithValue("$a", account);
                using var r = cmd.ExecuteReader();
                var list = new List<FolderInfo>();
                while (r.Read())
                    list.Add(new FolderInfo(r.GetInt64(0), r.GetString(1), r.GetString(2), r.GetString(3), (FolderKind)r.GetInt32(4),
                        r.GetInt32(8), r.GetInt32(9), (uint)r.GetInt64(6), (uint)r.GetInt64(7), (char)r.GetInt32(5)));
                return list;
            }
        }

        /// <summary>Le cartelle di un tipo in tutti gli account (Posta in arrivo, Inviata e Bozze dei Preferiti).</summary>
        public IReadOnlyList<long> FolderIdsOfKind(FolderKind kind)
        {
            lock (_gate)
            {
                using var c = Open();
                using var cmd = c.CreateCommand();
                cmd.CommandText = "SELECT id FROM folders WHERE kind = $k";
                cmd.Parameters.AddWithValue("$k", (int)kind);
                using var r = cmd.ExecuteReader();
                var list = new List<long>();
                while (r.Read()) list.Add(r.GetInt64(0));
                return list;
            }
        }

        /// <summary>Messaggi e non letti di un insieme di cartelle.</summary>
        public (int Total, int Unread) Counts(IReadOnlyCollection<long> folders)
        {
            if (folders.Count == 0) return (0, 0);
            lock (_gate)
            {
                using var c = Open();
                using var cmd = c.CreateCommand();
                var names = folders.Select((f, i) => { cmd.Parameters.AddWithValue("$f" + i, f); return "$f" + i; }).ToList();
                cmd.CommandText = $"SELECT COUNT(*), COALESCE(SUM(seen = 0), 0) FROM messages WHERE folder IN ({string.Join(",", names)})";
                using var r = cmd.ExecuteReader();
                r.Read();
                return (r.GetInt32(0), r.GetInt32(1));
            }
        }

        public FolderInfo? FolderById(long id)
        {
            string? account;
            lock (_gate)
            {
                using var c = Open();
                using var cmd = c.CreateCommand();
                cmd.CommandText = "SELECT account FROM folders WHERE id = $f";
                cmd.Parameters.AddWithValue("$f", id);
                account = cmd.ExecuteScalar() as string;
            }
            return account == null ? null : Folders(account).FirstOrDefault(f => f.Id == id);
        }

        /// <summary>Il server ha cambiato UIDVALIDITY: i numeri dei messaggi non valgono più, si riparte da zero.</summary>
        public void ResetFolder(long folder, uint uidValidity)
        {
            lock (_gate)
            {
                using var c = Open();
                using var tx = c.BeginTransaction();
                using var cmd = c.CreateCommand();
                cmd.Transaction = tx;
                cmd.CommandText = """
                    DELETE FROM messages_fts WHERE rowid IN (SELECT id FROM messages WHERE folder = $f);
                    DELETE FROM messages WHERE folder = $f;
                    UPDATE folders SET uidvalidity = $v, last_uid = 0 WHERE id = $f;
                    """;
                cmd.Parameters.AddWithValue("$f", folder);
                cmd.Parameters.AddWithValue("$v", (long)uidValidity);
                cmd.ExecuteNonQuery();
                tx.Commit();
            }
        }

        public void SetLastUid(long folder, uint lastUid)
        {
            lock (_gate)
            {
                using var c = Open();
                using var cmd = c.CreateCommand();
                cmd.CommandText = "UPDATE folders SET last_uid = MAX(last_uid, $u) WHERE id = $f";
                cmd.Parameters.AddWithValue("$f", folder);
                cmd.Parameters.AddWithValue("$u", (long)lastUid);
                cmd.ExecuteNonQuery();
            }
        }

        public bool AttachmentsChecked(long folder)
        {
            lock (_gate)
            {
                using var c = Open();
                using var cmd = c.CreateCommand();
                cmd.CommandText = "SELECT attachments_checked FROM folders WHERE id = $f";
                cmd.Parameters.AddWithValue("$f", folder);
                return Convert.ToInt64(cmd.ExecuteScalar() ?? 1L) != 0;
            }
        }

        public void SetAttachmentsChecked(long folder)
        {
            lock (_gate)
            {
                using var c = Open();
                using var cmd = c.CreateCommand();
                cmd.CommandText = "UPDATE folders SET attachments_checked = 1 WHERE id = $f";
                cmd.Parameters.AddWithValue("$f", folder);
                cmd.ExecuteNonQuery();
            }
        }

        public IReadOnlyList<uint> UidsWithoutAttachments(long folder)
        {
            lock (_gate)
            {
                using var c = Open();
                using var cmd = c.CreateCommand();
                cmd.CommandText = "SELECT uid FROM messages WHERE folder = $f AND attachments = 0 ORDER BY uid DESC";
                cmd.Parameters.AddWithValue("$f", folder);
                using var r = cmd.ExecuteReader();
                var list = new List<uint>();
                while (r.Read()) list.Add((uint)r.GetInt64(0));
                return list;
            }
        }

        public void SetHasAttachments(long folder, IEnumerable<uint> uids)
        {
            lock (_gate)
            {
                using var c = Open();
                using var tx = c.BeginTransaction();
                using var cmd = c.CreateCommand();
                cmd.Transaction = tx;
                cmd.CommandText = "UPDATE messages SET attachments = 1 WHERE folder = $f AND uid = $u";
                cmd.Parameters.AddWithValue("$f", folder);
                var u = cmd.Parameters.Add("$u", SqliteType.Integer);
                foreach (var uid in uids) { u.Value = (long)uid; cmd.ExecuteNonQuery(); }
                tx.Commit();
            }
        }

        // ---- Messaggi ------------------------------------------------------------------------------------

        /// <summary>Aggiunge le intestazioni nuove (quelle già presenti con lo stesso UID restano come sono).</summary>
        public int AddMessages(long folder, IEnumerable<MessageHeader> headers)
        {
            int added = 0;
            lock (_gate)
            {
                using var c = Open();
                using var tx = c.BeginTransaction();
                using var insert = c.CreateCommand();
                insert.Transaction = tx;
                insert.CommandText = """
                    INSERT OR IGNORE INTO messages(folder, uid, message_id, in_reply_to, subject, from_name, from_addr, to_text,
                        cc_text, date, seen, flagged, answered, size, attachments, preview)
                    VALUES($f, $u, $mid, $irt, $s, $fn, $fa, $to, $cc, $d, $seen, $fl, $an, $sz, $at, $pv);
                    SELECT changes(), last_insert_rowid();
                    """;
                var p = new Dictionary<string, SqliteParameter>();
                foreach (var name in new[] { "$f", "$u", "$mid", "$irt", "$s", "$fn", "$fa", "$to", "$cc", "$d", "$seen", "$fl", "$an", "$sz", "$at", "$pv" })
                    p[name] = insert.Parameters.Add(name, SqliteType.Text);
                using var fts = c.CreateCommand();
                fts.Transaction = tx;
                fts.CommandText = "INSERT INTO messages_fts(rowid, subject, sender, recipients, text) VALUES($id, $s, $snd, $rcp, $t)";
                var fid = fts.Parameters.Add("$id", SqliteType.Integer);
                var fs = fts.Parameters.Add("$s", SqliteType.Text);
                var fsnd = fts.Parameters.Add("$snd", SqliteType.Text);
                var frcp = fts.Parameters.Add("$rcp", SqliteType.Text);
                var ft = fts.Parameters.Add("$t", SqliteType.Text);

                foreach (var h in headers)
                {
                    p["$f"].Value = folder;
                    p["$u"].Value = (long)h.Uid;
                    p["$mid"].Value = (object?)h.MessageId ?? DBNull.Value;
                    p["$irt"].Value = (object?)h.InReplyTo ?? DBNull.Value;
                    p["$s"].Value = h.Subject;
                    p["$fn"].Value = h.FromName;
                    p["$fa"].Value = h.FromAddress;
                    p["$to"].Value = h.To;
                    p["$cc"].Value = h.Cc;
                    p["$d"].Value = h.Date.ToUnixTimeMilliseconds();
                    p["$seen"].Value = h.Seen ? 1 : 0;
                    p["$fl"].Value = h.Flagged ? 1 : 0;
                    p["$an"].Value = h.Answered ? 1 : 0;
                    p["$sz"].Value = h.Size;
                    p["$at"].Value = h.HasAttachments ? 1 : 0;
                    p["$pv"].Value = h.Preview;
                    using var r = insert.ExecuteReader();
                    r.Read();
                    if (r.GetInt64(0) == 0) continue;
                    long id = r.GetInt64(1);
                    r.Close();
                    fid.Value = id;
                    fs.Value = h.Subject;
                    fsnd.Value = h.FromName + " " + h.FromAddress;
                    frcp.Value = h.To + " " + h.Cc;
                    ft.Value = h.Preview;
                    fts.ExecuteNonQuery();
                    added++;
                }
                tx.Commit();
            }
            return added;
        }

        /// <summary>UID già presenti nella cartella.</summary>
        public HashSet<uint> Uids(long folder)
        {
            lock (_gate)
            {
                using var c = Open();
                using var cmd = c.CreateCommand();
                cmd.CommandText = "SELECT uid FROM messages WHERE folder = $f";
                cmd.Parameters.AddWithValue("$f", folder);
                using var r = cmd.ExecuteReader();
                var set = new HashSet<uint>();
                while (r.Read()) set.Add((uint)r.GetInt64(0));
                return set;
            }
        }

        /// <summary>
        /// Sposta un messaggio in un'altra cartella solo nell'archivio (casella di prova, senza server): prende il
        /// primo UID libero della cartella di arrivo; contenuto, categorie e ricerca restano collegati.
        /// </summary>
        public uint? MoveLocal(long folder, uint uid, long target)
        {
            lock (_gate)
            {
                using var c = Open();
                using var cmd = c.CreateCommand();
                cmd.CommandText = """
                    UPDATE messages SET folder = $t, uid = $n WHERE folder = $f AND uid = $u
                    """;
                uint next = NextLocalUid(c, target);
                cmd.Parameters.AddWithValue("$t", target);
                cmd.Parameters.AddWithValue("$n", (long)next);
                cmd.Parameters.AddWithValue("$f", folder);
                cmd.Parameters.AddWithValue("$u", (long)uid);
                return cmd.ExecuteNonQuery() > 0 ? next : null;
            }
        }

        /// <summary>
        /// UID per un messaggio messo nella cartella solo nell'archivio (spostato offline, Posta in uscita): oltre
        /// all'ultimo visto sul server e a quelli presenti, così non si confonde con un messaggio vero.
        /// </summary>
        private static uint NextLocalUid(SqliteConnection c, long folder)
        {
            using var cmd = c.CreateCommand();
            cmd.CommandText = """
                SELECT MAX(COALESCE((SELECT MAX(uid) FROM messages WHERE folder = $t), 0),
                           COALESCE((SELECT last_uid FROM folders WHERE id = $t), 0)) + 1
                """;
            cmd.Parameters.AddWithValue("$t", folder);
            return (uint)(long)cmd.ExecuteScalar()!;
        }

        /// <summary>Toglie i messaggi che sul server non ci sono più. Restituisce quanti.</summary>
        public int RemoveUids(long folder, IEnumerable<uint> uids)
        {
            int removed = 0;
            lock (_gate)
            {
                using var c = Open();
                using var tx = c.BeginTransaction();
                using var cmd = c.CreateCommand();
                cmd.Transaction = tx;
                cmd.CommandText = """
                    DELETE FROM messages_fts WHERE rowid IN (SELECT id FROM messages WHERE folder = $f AND uid = $u);
                    DELETE FROM messages WHERE folder = $f AND uid = $u;
                    """;
                var f = cmd.Parameters.AddWithValue("$f", folder);
                var u = cmd.Parameters.Add("$u", SqliteType.Integer);
                foreach (var uid in uids)
                {
                    u.Value = (long)uid;
                    removed += cmd.ExecuteNonQuery() > 0 ? 1 : 0;
                }
                tx.Commit();
            }
            return removed;
        }

        public void SetFlags(long folder, uint uid, bool? seen = null, bool? flagged = null, bool? answered = null)
        {
            lock (_gate)
            {
                using var c = Open();
                using var cmd = c.CreateCommand();
                cmd.CommandText = """
                    UPDATE messages SET seen = COALESCE($s, seen), flagged = COALESCE($fl, flagged), answered = COALESCE($a, answered)
                    WHERE folder = $f AND uid = $u
                    """;
                cmd.Parameters.AddWithValue("$f", folder);
                cmd.Parameters.AddWithValue("$u", (long)uid);
                cmd.Parameters.AddWithValue("$s", seen.HasValue ? (seen.Value ? 1 : 0) : DBNull.Value);
                cmd.Parameters.AddWithValue("$fl", flagged.HasValue ? (flagged.Value ? 1 : 0) : DBNull.Value);
                cmd.Parameters.AddWithValue("$a", answered.HasValue ? (answered.Value ? 1 : 0) : DBNull.Value);
                cmd.ExecuteNonQuery();
            }
        }

        /// <summary>Stati letto/contrassegnato/risposto come li ha il server; restituisce quanti sono cambiati.</summary>
        public int ApplyFlags(long folder, IEnumerable<(uint Uid, bool Seen, bool Flagged, bool Answered)> flags)
        {
            int changed = 0;
            lock (_gate)
            {
                using var c = Open();
                using var tx = c.BeginTransaction();
                using var cmd = c.CreateCommand();
                cmd.Transaction = tx;
                cmd.CommandText = """
                    UPDATE messages SET seen = $s, flagged = $fl, answered = $a
                    WHERE folder = $f AND uid = $u AND (seen <> $s OR flagged <> $fl OR answered <> $a)
                    """;
                cmd.Parameters.AddWithValue("$f", folder);
                var u = cmd.Parameters.Add("$u", SqliteType.Integer);
                var s = cmd.Parameters.Add("$s", SqliteType.Integer);
                var fl = cmd.Parameters.Add("$fl", SqliteType.Integer);
                var a = cmd.Parameters.Add("$a", SqliteType.Integer);
                foreach (var f in flags)
                {
                    u.Value = (long)f.Uid;
                    s.Value = f.Seen ? 1 : 0;
                    fl.Value = f.Flagged ? 1 : 0;
                    a.Value = f.Answered ? 1 : 0;
                    changed += cmd.ExecuteNonQuery();
                }
                tx.Commit();
            }
            return changed;
        }

        private const string RowColumns = """
            m.id, m.folder, m.uid, m.message_id, m.subject, m.from_name, m.from_addr, m.to_text, m.cc_text, m.date,
            m.seen, m.flagged, m.answered, m.attachments, m.preview, m.body, m.size, m.in_reply_to,
            (SELECT group_concat(t.category, char(31)) FROM message_tags t WHERE t.key = COALESCE(NULLIF(m.message_id, ''), m.folder || ':' || m.uid)),
            (SELECT u.due FROM followups u WHERE u.key = COALESCE(NULLIF(m.message_id, ''), m.folder || ':' || m.uid)),
            (SELECT u.done FROM followups u WHERE u.key = COALESCE(NULLIF(m.message_id, ''), m.folder || ':' || m.uid)),
            EXISTS(SELECT 1 FROM download_marks d WHERE d.key = COALESCE(NULLIF(m.message_id, ''), m.folder || ':' || m.uid))
            """;

        /// <summary>Il messaggio ha un contrassegno aperto: segnato e non completato, o con una scadenza non completata.</summary>
        private const string OpenFlag =
            "((m.flagged = 1 OR EXISTS(SELECT 1 FROM followups u WHERE u.key = " + KeySql + " AND u.done = 0)) AND NOT EXISTS(SELECT 1 FROM followups u WHERE u.key = " + KeySql + " AND u.done = 1))";

        private const string FirstCategory =
            "(SELECT min(lower(t.category)) FROM message_tags t WHERE t.key = COALESCE(NULLIF(m.message_id, ''), m.folder || ':' || m.uid))";

        private static MessageRow ReadRow(SqliteDataReader r) => new(
            r.GetInt64(0), r.GetInt64(1), (uint)r.GetInt64(2), r.IsDBNull(3) ? null : r.GetString(3), r.GetString(4),
            r.GetString(5), r.GetString(6), r.GetString(7), r.GetString(8),
            DateTimeOffset.FromUnixTimeMilliseconds(r.GetInt64(9)), r.GetInt64(10) != 0, r.GetInt64(11) != 0,
            r.GetInt64(12) != 0, r.GetInt64(13) != 0, r.GetString(14), !r.IsDBNull(15), r.GetInt64(16),
            r.IsDBNull(17) ? null : r.GetString(17),
            r.IsDBNull(18) ? null : r.GetString(18).Split((char)31, StringSplitOptions.RemoveEmptyEntries).OrderBy(c => c, StringComparer.CurrentCultureIgnoreCase).ToArray(),
            r.IsDBNull(19) ? null : DateTimeOffset.FromUnixTimeMilliseconds(r.GetInt64(19)).ToLocalTime(),
            !r.IsDBNull(20) && r.GetInt64(20) != 0,
            r.GetInt64(21) != 0);

        /// <summary>Messaggi di una cartella (o di tutte, con <paramref name="folder"/> null), dal più recente.</summary>
        public IReadOnlyList<MessageRow> Messages(long? folder, SearchQuery? query = null, int limit = 5000, string? account = null) =>
            Messages(folder.HasValue ? new[] { folder.Value } : null, query, MessageSort.Date, true, limit, account);

        /// <summary>
        /// Messaggi di più cartelle insieme (le viste unificate dei Preferiti), di un account o di tutto l'archivio
        /// (<paramref name="folders"/> e <paramref name="account"/> null), nell'ordine scelto.
        /// </summary>
        public IReadOnlyList<MessageRow> Messages(IReadOnlyCollection<long>? folders, SearchQuery? query, MessageSort sort,
            bool descending, int limit = 5000, string? account = null)
        {
            lock (_gate)
            {
                using var c = Open();
                using var cmd = c.CreateCommand();
                var where = new List<string>();
                if (folders != null)
                {
                    if (folders.Count == 0) return Array.Empty<MessageRow>();
                    var names = new List<string>();
                    int i = 0;
                    foreach (var f in folders)
                    {
                        var name = "$f" + i++;
                        names.Add(name);
                        cmd.Parameters.AddWithValue(name, f);
                    }
                    where.Add($"m.folder IN ({string.Join(",", names)})");
                }
                else if (account != null)
                {
                    where.Add("m.folder IN (SELECT id FROM folders WHERE account = $account)");
                    cmd.Parameters.AddWithValue("$account", account);
                }
                query?.AppendSql(where, cmd.Parameters);
                var dir = descending ? "DESC" : "ASC";
                var order = sort switch
                {
                    MessageSort.Sender => $"lower(CASE WHEN m.from_name <> '' THEN m.from_name ELSE m.from_addr END) {dir}, m.date DESC",
                    MessageSort.Subject => $"lower(m.subject) {dir}, m.date DESC",
                    MessageSort.Size => $"m.size {dir}, m.date DESC",
                    MessageSort.To => $"lower(m.to_text) {dir}, m.date DESC",
                    // senza categoria in fondo, qualunque sia il verso
                    MessageSort.Categories => $"{FirstCategory} IS NULL, {FirstCategory} {dir}, m.date DESC",
                    MessageSort.Flag => $"m.flagged {dir}, m.date DESC",
                    MessageSort.Attachments => $"m.attachments {dir}, m.date DESC",
                    // contrassegnati (o con una scadenza da completare) prima, gli altri in fondo
                    MessageSort.FlagStart => $"NOT {OpenFlag}, COALESCE((SELECT u.started FROM followups u WHERE u.key = {KeySql}), m.date) {dir}, m.date DESC",
                    MessageSort.FlagDue => $"NOT {OpenFlag}, (SELECT u.due FROM followups u WHERE u.key = {KeySql} AND u.done = 0) IS NULL, (SELECT u.due FROM followups u WHERE u.key = {KeySql}) {dir}, m.date DESC",
                    _ => $"m.date {dir}",
                };
                cmd.CommandText = $"SELECT {RowColumns} FROM messages m"
                                  + (where.Count > 0 ? " WHERE " + string.Join(" AND ", where) : "")
                                  + $" ORDER BY {order} LIMIT $limit";
                cmd.Parameters.AddWithValue("$limit", limit);
                using var r = cmd.ExecuteReader();
                var list = new List<MessageRow>();
                while (r.Read()) list.Add(ReadRow(r));
                return list;
            }
        }

        public MessageRow? Message(long id)
        {
            lock (_gate)
            {
                using var c = Open();
                using var cmd = c.CreateCommand();
                cmd.CommandText = $"SELECT {RowColumns} FROM messages m WHERE m.id = $id";
                cmd.Parameters.AddWithValue("$id", id);
                using var r = cmd.ExecuteReader();
                return r.Read() ? ReadRow(r) : null;
            }
        }

        // ---- Contenuti -----------------------------------------------------------------------------------

        /// <summary>Percorso del messaggio completo (.eml) se è già stato scaricato.</summary>
        public string? BodyPath(long message)
        {
            string? hash;
            lock (_gate)
            {
                using var c = Open();
                using var cmd = c.CreateCommand();
                cmd.CommandText = "SELECT body FROM messages WHERE id = $id";
                cmd.Parameters.AddWithValue("$id", message);
                hash = cmd.ExecuteScalar() as string;
            }
            if (hash == null) return null;
            var path = Path.Combine(BodiesFolder, hash + ".eml");
            return File.Exists(path) ? path : null;
        }

        /// <summary>Scrive il contenuto con il nome della sua impronta (se non c'è già) e restituisce l'impronta.</summary>
        private string WriteBody(byte[] eml)
        {
            var hash = Convert.ToHexStringLower(SHA256.HashData(eml));
            var path = Path.Combine(BodiesFolder, hash + ".eml");
            if (!File.Exists(path))
            {
                var temp = path + "." + Guid.NewGuid().ToString("N")[..8] + ".tmp";
                File.WriteAllBytes(temp, eml);
                try { File.Move(temp, path, overwrite: false); }
                catch (IOException) { File.Delete(temp); /* scritto nel frattempo da un altro: stesso contenuto */ }
            }
            return hash;
        }

        private static string Searchable(string text) => text.Length > 200_000 ? text[..200_000] : text;

        /// <summary>
        /// Salva il messaggio completo con il nome della sua impronta e aggiunge il testo all'indice di ricerca.
        /// Restituisce il percorso del file.
        /// </summary>
        public string SaveBody(long message, byte[] eml, string searchableText)
        {
            var hash = WriteBody(eml);
            lock (_gate)
            {
                using var c = Open();
                using var tx = c.BeginTransaction();
                using var cmd = c.CreateCommand();
                cmd.Transaction = tx;
                cmd.CommandText = """
                    UPDATE messages SET body = $h WHERE id = $id;
                    UPDATE messages_fts SET text = $t WHERE rowid = $id;
                    """;
                cmd.Parameters.AddWithValue("$h", hash);
                cmd.Parameters.AddWithValue("$id", message);
                cmd.Parameters.AddWithValue("$t", Searchable(searchableText));
                cmd.ExecuteNonQuery();
                tx.Commit();
            }
            return Path.Combine(BodiesFolder, hash + ".eml");
        }

        /// <summary>
        /// Messaggi dell'account ancora senza contenuto scaricato, da prendere in sottofondo per la ricerca nel testo:
        /// prima la posta in arrivo, poi inviata, archivio e altre cartelle, il cestino per ultimo; niente indesiderata
        /// né messaggi più grandi di <paramref name="maxSize"/>. Dentro ogni cartella dal più recente.
        /// </summary>
        public IReadOnlyList<MessageRow> MissingBodies(string account, int limit, long maxSize)
        {
            lock (_gate)
            {
                using var c = Open();
                using var cmd = c.CreateCommand();
                cmd.CommandText = $"""
                    SELECT {RowColumns} FROM messages m JOIN folders f ON f.id = m.folder
                    WHERE f.account = $a AND m.body IS NULL AND m.size <= $max AND f.kind <> $junk
                    ORDER BY CASE f.kind WHEN $inbox THEN 0 WHEN $sent THEN 1 WHEN $archive THEN 2 WHEN $trash THEN 4 ELSE 3 END,
                             m.folder, m.date DESC
                    LIMIT $l
                    """;
                cmd.Parameters.AddWithValue("$a", account);
                cmd.Parameters.AddWithValue("$max", maxSize);
                cmd.Parameters.AddWithValue("$junk", (int)FolderKind.Junk);
                cmd.Parameters.AddWithValue("$inbox", (int)FolderKind.Inbox);
                cmd.Parameters.AddWithValue("$sent", (int)FolderKind.Sent);
                cmd.Parameters.AddWithValue("$archive", (int)FolderKind.Archive);
                cmd.Parameters.AddWithValue("$trash", (int)FolderKind.Trash);
                cmd.Parameters.AddWithValue("$l", limit);
                using var r = cmd.ExecuteReader();
                var list = new List<MessageRow>();
                while (r.Read()) list.Add(ReadRow(r));
                return list;
            }
        }

        /// <summary>Cancella i file dei contenuti che nessun messaggio nomina più.</summary>
        public int SweepBodies()
        {
            HashSet<string> used;
            lock (_gate)
            {
                using var c = Open();
                using var cmd = c.CreateCommand();
                cmd.CommandText = "SELECT DISTINCT body FROM messages WHERE body IS NOT NULL";
                using var r = cmd.ExecuteReader();
                used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                while (r.Read()) used.Add(r.GetString(0));
            }
            int removed = 0;
            foreach (var file in Directory.EnumerateFiles(BodiesFolder, "*.eml"))
            {
                if (used.Contains(Path.GetFileNameWithoutExtension(file))) continue;
                try { File.Delete(file); removed++; } catch (IOException) { } catch (UnauthorizedAccessException) { }
            }
            return removed;
        }

        /// <summary>Indirizzi con cui si è scambiata posta, per suggerire i destinatari mentre si scrive.</summary>
        /// <summary>Rubrica per i suggerimenti dei destinatari: mittenti (tranne la posta indesiderata) e destinatari della posta inviata.</summary>
        public AddressBook AddressBook(IEnumerable<string> ownAddresses)
        {
            var senders = new List<(string, string, int)>();
            var sent = new List<string>();
            lock (_gate)
            {
                using var c = Open();
                using (var cmd = c.CreateCommand())
                {
                    cmd.CommandText = """
                        SELECT m.from_name, m.from_addr, COUNT(*) FROM messages m JOIN folders f ON f.id = m.folder
                        WHERE f.kind NOT IN ($junk, $sent, $drafts) AND m.from_addr <> ''
                        GROUP BY lower(m.from_addr)
                        """;
                    cmd.Parameters.AddWithValue("$junk", (int)FolderKind.Junk);
                    cmd.Parameters.AddWithValue("$sent", (int)FolderKind.Sent);
                    cmd.Parameters.AddWithValue("$drafts", (int)FolderKind.Drafts);
                    using var r = cmd.ExecuteReader();
                    while (r.Read()) senders.Add((r.GetString(0), r.GetString(1), r.GetInt32(2)));
                }
                using (var cmd = c.CreateCommand())
                {
                    cmd.CommandText = """
                        SELECT m.to_text, m.cc_text FROM messages m JOIN folders f ON f.id = m.folder
                        WHERE f.kind = $sent
                        """;
                    cmd.Parameters.AddWithValue("$sent", (int)FolderKind.Sent);
                    using var r = cmd.ExecuteReader();
                    while (r.Read())
                    {
                        sent.Add(r.GetString(0));
                        if (!r.IsDBNull(1) && r.GetString(1).Length > 0) sent.Add(r.GetString(1));
                    }
                }
            }
            return Engine.AddressBook.Build(senders, sent, ownAddresses);
        }

        public IReadOnlyList<(string Name, string Address)> KnownAddresses(string prefix, int limit = 8)
        {
            lock (_gate)
            {
                using var c = Open();
                using var cmd = c.CreateCommand();
                cmd.CommandText = """
                    SELECT from_name, from_addr, COUNT(*) AS n FROM messages
                    WHERE from_addr LIKE $p ESCAPE '\' OR from_name LIKE $p ESCAPE '\' OR from_name LIKE $w ESCAPE '\'
                    GROUP BY lower(from_addr) ORDER BY n DESC LIMIT $l
                    """;
                var escaped = prefix.Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_");
                cmd.Parameters.AddWithValue("$p", escaped + "%");
                cmd.Parameters.AddWithValue("$w", "% " + escaped + "%");
                cmd.Parameters.AddWithValue("$l", limit);
                using var r = cmd.ExecuteReader();
                var list = new List<(string, string)>();
                while (r.Read()) list.Add((r.GetString(0), r.GetString(1)));
                return list;
            }
        }

        // ---- Categorie, scadenze, conversazioni ignorate ---------------------------------------------------

        /// <summary>Aggiunge o toglie una categoria a un messaggio (sul computer, non sul server).</summary>
        public void SetCategory(string key, string category, bool on)
        {
            lock (_gate)
            {
                using var c = Open();
                using var cmd = c.CreateCommand();
                cmd.CommandText = on
                    ? "INSERT OR IGNORE INTO message_tags(key, category) VALUES($k, $c)"
                    : "DELETE FROM message_tags WHERE key = $k AND category = $c";
                cmd.Parameters.AddWithValue("$k", key);
                cmd.Parameters.AddWithValue("$c", category);
                cmd.ExecuteNonQuery();
            }
        }

        public void ClearCategories(string key)
        {
            lock (_gate)
            {
                using var c = Open();
                using var cmd = c.CreateCommand();
                cmd.CommandText = "DELETE FROM message_tags WHERE key = $k";
                cmd.Parameters.AddWithValue("$k", key);
                cmd.ExecuteNonQuery();
            }
        }

        /// <summary>Una categoria rinominata (o eliminata, con <paramref name="newName"/> null) su tutti i messaggi.</summary>
        public void RenameCategory(string oldName, string? newName)
        {
            lock (_gate)
            {
                using var c = Open();
                using var cmd = c.CreateCommand();
                cmd.CommandText = newName == null
                    ? "DELETE FROM message_tags WHERE category = $o"
                    : "INSERT OR IGNORE INTO message_tags(key, category) SELECT key, $n FROM message_tags WHERE category = $o; DELETE FROM message_tags WHERE category = $o";
                cmd.Parameters.AddWithValue("$o", oldName);
                if (newName != null) cmd.Parameters.AddWithValue("$n", newName);
                cmd.ExecuteNonQuery();
            }
        }

        /// <summary>Scadenza del contrassegno (null = senza data) o completato; <paramref name="remove"/> la toglie.</summary>
        public void SetFollowUp(string key, DateTimeOffset? due, bool done, bool remove = false)
        {
            lock (_gate)
            {
                using var c = Open();
                using var cmd = c.CreateCommand();
                cmd.CommandText = remove
                    ? "DELETE FROM followups WHERE key = $k"
                    : "INSERT INTO followups(key, due, done, started) VALUES($k, $d, $x, $s) ON CONFLICT(key) DO UPDATE SET due = excluded.due, done = excluded.done";
                cmd.Parameters.AddWithValue("$k", key);
                if (!remove)
                {
                    cmd.Parameters.AddWithValue("$d", due.HasValue ? due.Value.ToUnixTimeMilliseconds() : DBNull.Value);
                    cmd.Parameters.AddWithValue("$x", done ? 1 : 0);
                    cmd.Parameters.AddWithValue("$s", DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
                }
                cmd.ExecuteNonQuery();
            }
        }

        /// <summary>Segna una conversazione come ignorata: i messaggi con queste chiavi e le risposte a loro vanno nel Cestino.</summary>
        public void Ignore(string account, string topic, IEnumerable<string> keys)
        {
            lock (_gate)
            {
                using var c = Open();
                using var tx = c.BeginTransaction();
                using var cmd = c.CreateCommand();
                cmd.Transaction = tx;
                cmd.CommandText = "INSERT OR IGNORE INTO ignored(key, account, topic) VALUES($k, $a, $t)";
                var k = cmd.Parameters.Add("$k", SqliteType.Text);
                cmd.Parameters.AddWithValue("$a", account);
                cmd.Parameters.AddWithValue("$t", topic);
                foreach (var key in keys)
                {
                    k.Value = key;
                    cmd.ExecuteNonQuery();
                }
                tx.Commit();
            }
        }

        /// <summary>Smette di ignorare le conversazioni di cui fa parte una di queste chiavi.</summary>
        public void Unignore(string account, IEnumerable<string> keys)
        {
            lock (_gate)
            {
                using var c = Open();
                using var tx = c.BeginTransaction();
                using var cmd = c.CreateCommand();
                cmd.Transaction = tx;
                cmd.CommandText = "DELETE FROM ignored WHERE account = $a AND topic IN (SELECT topic FROM ignored WHERE key = $k AND account = $a)";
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

        /// <summary>Chiavi (Message-ID) delle conversazioni ignorate di un account.</summary>
        public HashSet<string> IgnoredKeys(string account)
        {
            lock (_gate)
            {
                using var c = Open();
                using var cmd = c.CreateCommand();
                cmd.CommandText = "SELECT key FROM ignored WHERE account = $a";
                cmd.Parameters.AddWithValue("$a", account);
                using var r = cmd.ExecuteReader();
                var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                while (r.Read()) set.Add(r.GetString(0));
                return set;
            }
        }

        public string? GetState(string name)
        {
            lock (_gate)
            {
                using var c = Open();
                using var cmd = c.CreateCommand();
                cmd.CommandText = "SELECT value FROM state WHERE name = $n";
                cmd.Parameters.AddWithValue("$n", name);
                return cmd.ExecuteScalar() as string;
            }
        }

        public void SetState(string name, string value)
        {
            lock (_gate)
            {
                using var c = Open();
                using var cmd = c.CreateCommand();
                cmd.CommandText = "INSERT INTO state(name, value) VALUES($n, $v) ON CONFLICT(name) DO UPDATE SET value = excluded.value";
                cmd.Parameters.AddWithValue("$n", name);
                cmd.Parameters.AddWithValue("$v", value);
                cmd.ExecuteNonQuery();
            }
        }

        /// <summary>Il numero più alto dato finora a un messaggio (per riconoscere quelli arrivati dopo).</summary>
        public long MaxMessageId()
        {
            lock (_gate)
            {
                using var c = Open();
                using var cmd = c.CreateCommand();
                cmd.CommandText = "SELECT COALESCE(MAX(id), 0) FROM messages";
                return (long)cmd.ExecuteScalar()!;
            }
        }

        /// <summary>Messaggi aggiunti dopo <paramref name="afterId"/> nelle cartelle indicate, dal più vecchio.</summary>
        public IReadOnlyList<MessageRow> MessagesAfter(long afterId, IReadOnlyCollection<long> folders)
        {
            if (folders.Count == 0) return Array.Empty<MessageRow>();
            lock (_gate)
            {
                using var c = Open();
                using var cmd = c.CreateCommand();
                var names = folders.Select((f, i) => { cmd.Parameters.AddWithValue("$f" + i, f); return "$f" + i; }).ToList();
                cmd.CommandText = $"SELECT {RowColumns} FROM messages m WHERE m.id > $after AND m.folder IN ({string.Join(",", names)}) ORDER BY m.id";
                cmd.Parameters.AddWithValue("$after", afterId);
                using var r = cmd.ExecuteReader();
                var list = new List<MessageRow>();
                while (r.Read()) list.Add(ReadRow(r));
                return list;
            }
        }

        /// <summary>
        /// Possibili messaggi della stessa conversazione in un account (o nelle cartelle indicate): stessa parola più
        /// lunga dell'argomento nell'oggetto o collegati per Message-ID. Il confronto preciso lo fa
        /// <see cref="Conversations.Members"/>.
        /// </summary>
        public IReadOnlyList<MessageRow> ConversationCandidates(MessageRow seed, string account, IReadOnlyCollection<long>? folders = null)
        {
            var topic = Conversations.Topic(seed.Subject);
            var word = topic.Split(' ', StringSplitOptions.RemoveEmptyEntries).OrderByDescending(w => w.Length).FirstOrDefault() ?? "";
            lock (_gate)
            {
                using var c = Open();
                using var cmd = c.CreateCommand();
                var where = folders is { Count: > 0 }
                    ? "m.folder IN (" + string.Join(",", folders.Select((f, i) => { cmd.Parameters.AddWithValue("$f" + i, f); return "$f" + i; })) + ")"
                    : "m.folder IN (SELECT id FROM folders WHERE account = $a)";
                cmd.CommandText = $"SELECT {RowColumns} FROM messages m WHERE {where} AND (lower(m.subject) LIKE $w ESCAPE '~' "
                                  + "OR m.message_id = $mid OR m.in_reply_to = $mid OR m.message_id = $irt OR m.in_reply_to = $irt) LIMIT 2000";
                cmd.Parameters.AddWithValue("$a", account);
                cmd.Parameters.AddWithValue("$w", "%" + word.Replace("~", "~~").Replace("%", "~%").Replace("_", "~_") + "%");
                cmd.Parameters.AddWithValue("$mid", seed.MessageId ?? "-");
                cmd.Parameters.AddWithValue("$irt", seed.InReplyTo ?? "-");
                using var r = cmd.ExecuteReader();
                var list = new List<MessageRow>();
                while (r.Read()) list.Add(ReadRow(r));
                return list;
            }
        }
    }
}
