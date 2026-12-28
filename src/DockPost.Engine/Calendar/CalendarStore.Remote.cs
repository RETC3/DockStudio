using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Data.Sqlite;

namespace DockPost.Engine.Calendars
{
    /// <summary>Un calendario come lo dice il server.</summary>
    public sealed record RemoteCalendar(string RemoteId, string Name, string Color, bool ReadOnly, bool IsDefault);

    /// <summary>
    /// Una modifica fatta qui e non ancora arrivata online. <paramref name="Base"/> è com'era prima (null: non c'era),
    /// <paramref name="Current"/> com'è adesso (null: eliminato). <paramref name="Token"/> resta lo stesso a ogni tentativo.
    /// </summary>
    internal sealed record PendingChange(CalendarInfo Calendar, string Uid, string? Base, string? Current, string Token, string? RemoteId);

    /// <summary>Una serie letta dal server: il testo si costruisce sapendo l'UID con cui è conosciuta qui.</summary>
    internal sealed record RemoteSeries(string RemoteId, string ICalUid, string Signature, IReadOnlyList<string> Instances, Func<string, string> Build);

    internal sealed record RemoteState(string? DeltaLink, DateTime WindowStart, DateTime WindowEnd, DateTime Synced);

    public sealed partial class CalendarStore
    {
        private const string OnlineOrigin = "microsoft:";

        private static string? AccountOf(string origin) => origin.StartsWith(OnlineOrigin, StringComparison.Ordinal) ? origin[OnlineOrigin.Length..] : null;

        private static void Upgrade(SqliteConnection c)
        {
            using (var cmd = Command(c, "SELECT COUNT(*) FROM pragma_table_info('calendars') WHERE name = 'read_only'"))
                if (Convert.ToInt64(cmd.ExecuteScalar()) == 0)
                    Run(c, """
                        BEGIN;
                        ALTER TABLE calendars ADD COLUMN read_only INTEGER NOT NULL DEFAULT 0;
                        ALTER TABLE calendars ADD COLUMN is_default INTEGER NOT NULL DEFAULT 0;
                        ALTER TABLE calendars ADD COLUMN delta_link TEXT;
                        ALTER TABLE calendars ADD COLUMN window_start INTEGER NOT NULL DEFAULT 0;
                        ALTER TABLE calendars ADD COLUMN window_end INTEGER NOT NULL DEFAULT 0;
                        ALTER TABLE calendars ADD COLUMN synced INTEGER NOT NULL DEFAULT 0;
                        COMMIT;
                        """);
            Run(c, """
                CREATE TABLE IF NOT EXISTS remote_items (
                    calendar_id TEXT NOT NULL REFERENCES calendars(id) ON DELETE CASCADE, remote_id TEXT NOT NULL,
                    uid TEXT NOT NULL, master_id TEXT, signature TEXT, PRIMARY KEY (calendar_id, remote_id));
                CREATE INDEX IF NOT EXISTS remote_uid ON remote_items (calendar_id, uid);
                CREATE TABLE IF NOT EXISTS pending (
                    calendar_id TEXT NOT NULL REFERENCES calendars(id) ON DELETE CASCADE, uid TEXT NOT NULL,
                    base TEXT, token TEXT NOT NULL, PRIMARY KEY (calendar_id, uid));
                PRAGMA user_version = 2;
                """);
        }

        private static bool IsOnline(SqliteConnection c, string calendarId)
        {
            using var cmd = Command(c, "SELECT origin FROM calendars WHERE id = $c", ("$c", calendarId));
            return cmd.ExecuteScalar() is string origin && AccountOf(origin) != null;
        }

        /// <summary>Un invito accettato sul computer e presente anche online si mostra una volta sola.</summary>
        private IEnumerable<EventItem> WithoutDoubles(List<EventItem> items)
        {
            if (items.All(i => i.Response == InviteResponse.None)) return items;
            var online = Calendars().Where(c => c.Online).Select(c => c.Id).ToHashSet();
            if (online.Count == 0) return items;
            var known = items.Where(i => online.Contains(i.CalendarId)).Select(i => (i.Uid, i.Key)).ToHashSet();
            return items.Where(i => online.Contains(i.CalendarId) || i.Response == InviteResponse.None || !known.Contains((i.Uid, i.Key)));
        }

        private bool IsInviteCopy(SqliteConnection c, string calendarId, string uid) =>
            Ics(c, calendarId, uid) is { } ics && EventCodec.Parse(ics).Events.Any(e => e.Properties.Any(p => p.Name == EventCodec.ResponseProperty));

        /// <summary>Risposto online: la copia sul computer dello stesso invito non serve più.</summary>
        internal void DropCopies(string uid)
        {
            bool changed = false;
            lock (_gate)
            {
                using var c = Open();
                foreach (var k in Calendars().Where(k => !k.Online && IsInviteCopy(c, k.Id, uid))) { WriteRow(c, k.Id, uid, null); changed = true; }
            }
            if (changed) { Forget(uid); Changed?.Invoke(); }
        }

        // ---- Modifiche da mandare ------------------------------------------------------------------------

        /// <summary>Prima di scrivere: ricorda com'era, la prima volta; se si torna com'era non c'è più niente da mandare.</summary>
        private void Track(SqliteConnection c, string calendarId, string uid, string? ics)
        {
            using (var cmd = Command(c, "SELECT origin, read_only FROM calendars WHERE id = $c", ("$c", calendarId)))
            using (var r = cmd.ExecuteReader())
            {
                if (!r.Read() || AccountOf(r.GetString(0)) == null) return;
                if (r.GetInt64(1) != 0) throw new InvalidOperationException("read-only calendar");
            }
            Run(c, "INSERT OR IGNORE INTO pending (calendar_id, uid, base, token) VALUES ($c, $u, $b, $t)",
                ("$c", calendarId), ("$u", uid), ("$b", Ics(c, calendarId, uid)), ("$t", Guid.NewGuid().ToString()));
            Run(c, "DELETE FROM pending WHERE calendar_id = $c AND uid = $u AND base IS $i", ("$c", calendarId), ("$u", uid), ("$i", ics));
        }

        public bool HasPending(string accountId)
        {
            lock (_gate)
            {
                using var c = Open();
                using var cmd = Command(c, "SELECT EXISTS (SELECT 1 FROM pending p JOIN calendars k ON k.id = p.calendar_id WHERE k.origin = $o)", ("$o", OnlineOrigin + accountId));
                return Convert.ToInt64(cmd.ExecuteScalar()) != 0;
            }
        }

        public int CountPending(string accountId) => Pending(accountId).Count;

        /// <summary>Le modifiche da mandare: prima le creazioni, così uno spostamento tra calendari non perde niente a metà.</summary>
        internal IReadOnlyList<PendingChange> Pending(string accountId)
        {
            lock (_gate)
            {
                var calendars = Calendars().Where(k => k.AccountId == accountId).ToDictionary(k => k.Id);
                using var c = Open();
                using var cmd = Command(c, """
                    SELECT p.calendar_id, p.uid, p.base, e.ics, p.token,
                           (SELECT remote_id FROM remote_items r WHERE r.calendar_id = p.calendar_id AND r.uid = p.uid AND r.master_id IS NULL)
                    FROM pending p LEFT JOIN events e ON e.calendar_id = p.calendar_id AND e.uid = p.uid ORDER BY p.rowid
                    """);
                using var r = cmd.ExecuteReader();
                var list = new List<PendingChange>();
                while (r.Read())
                    if (calendars.TryGetValue(r.GetString(0), out var k))
                        list.Add(new PendingChange(k, r.GetString(1), r.IsDBNull(2) ? null : r.GetString(2), r.IsDBNull(3) ? null : r.GetString(3), r.GetString(4), r.IsDBNull(5) ? null : r.GetString(5)));
                return list.OrderBy(p => p.Base == null ? 0 : p.Current != null ? 1 : 2).ToList();
            }
        }

        /// <summary>
        /// La modifica è arrivata. Se intanto l'appuntamento è cambiato di nuovo resta da mandare la differenza;
        /// altrimenti si segna da rileggere, così qui resta la versione del server.
        /// </summary>
        internal void FinishPush(PendingChange change, string? remoteId)
        {
            lock (_gate)
            {
                using var c = Open();
                using var t = c.BeginTransaction();
                var (id, uid) = (change.Calendar.Id, change.Uid);
                if (remoteId == null) Run(c, "DELETE FROM remote_items WHERE calendar_id = $c AND uid = $u", ("$c", id), ("$u", uid));
                else
                {
                    // creato con una risposta persa e già arrivato con le differenze: resta uno solo
                    using (var cmd = Command(c, "SELECT uid FROM remote_items WHERE calendar_id = $c AND remote_id = $r", ("$c", id), ("$r", remoteId)))
                        if (cmd.ExecuteScalar() is string other && other != uid)
                        {
                            WriteRow(c, id, other, null);
                            Run(c, "DELETE FROM remote_items WHERE calendar_id = $c AND uid = $u", ("$c", id), ("$u", other));
                        }
                    Run(c, "INSERT INTO remote_items (calendar_id, remote_id, uid) VALUES ($c, $r, $u) ON CONFLICT (calendar_id, remote_id) DO UPDATE SET uid = $u, master_id = NULL, signature = NULL",
                        ("$c", id), ("$r", remoteId), ("$u", uid));
                }
                if (Ics(c, id, uid) == change.Current) Run(c, "DELETE FROM pending WHERE calendar_id = $c AND uid = $u", ("$c", id), ("$u", uid));
                else
                    Run(c, "INSERT INTO pending (calendar_id, uid, base, token) VALUES ($c, $u, $b, $t) ON CONFLICT (calendar_id, uid) DO UPDATE SET base = $b, token = $t",
                        ("$c", id), ("$u", uid), ("$b", change.Current), ("$t", Guid.NewGuid().ToString()));
                t.Commit();
            }
        }

        /// <summary>La modifica non vale più (cambiato anche online): si dimentica e l'appuntamento si rilegge.</summary>
        internal void DropPending(PendingChange change)
        {
            lock (_gate)
            {
                using var c = Open();
                using var t = c.BeginTransaction();
                var (id, uid) = (change.Calendar.Id, change.Uid);
                Run(c, "DELETE FROM pending WHERE calendar_id = $c AND uid = $u", ("$c", id), ("$u", uid));
                Run(c, "UPDATE remote_items SET signature = NULL WHERE calendar_id = $c AND uid = $u AND master_id IS NULL", ("$c", id), ("$u", uid));
                WriteRow(c, id, uid, change.Base);
                Forget(uid);
                t.Commit();
            }
        }

        /// <summary>Un appuntamento nuovo che Microsoft rifiuta non si perde: passa al primo calendario del computer. Restituisce il suo nome.</summary>
        internal string KeepLocally(PendingChange change)
        {
            lock (_gate)
            {
                var target = Calendars().First(k => !k.Online);
                using var c = Open();
                using var t = c.BeginTransaction();
                Run(c, "DELETE FROM pending WHERE calendar_id = $c AND uid = $u", ("$c", change.Calendar.Id), ("$u", change.Uid));
                WriteRow(c, change.Calendar.Id, change.Uid, null);
                if (change.Current != null) WriteRow(c, target.Id, change.Uid, change.Current);
                Forget(change.Uid);
                t.Commit();
                return target.Name;
            }
        }

        /// <summary>Un passo che non si può più disfare online sparisce da Annulla.</summary>
        internal void Forget(string uid)
        {
            lock (_gate)
                for (var n = _undo.First; n != null;)
                {
                    var next = n.Next;
                    if (n.Value.Any(r => r.Uid == uid)) _undo.Remove(n);
                    n = next;
                }
        }

        // ---- Dal server ----------------------------------------------------------------------------------

        internal void SetRemoteCalendars(string accountId, IReadOnlyList<RemoteCalendar> calendars)
        {
            bool changed = false;
            lock (_gate)
            {
                var known = Calendars().Where(k => k.AccountId == accountId).ToList();
                using var c = Open();
                using var t = c.BeginTransaction();
                foreach (var r in calendars)
                {
                    if (known.FirstOrDefault(k => k.RemoteId == r.RemoteId) is { } k)
                    {
                        if (k.Name == r.Name && k.ReadOnly == r.ReadOnly && k.IsDefault == r.IsDefault) continue;
                        Run(c, "UPDATE calendars SET name = $n, read_only = $o, is_default = $d WHERE id = $i", ("$n", r.Name), ("$o", r.ReadOnly ? 1 : 0), ("$d", r.IsDefault ? 1 : 0), ("$i", k.Id));
                    }
                    else
                        Run(c, """
                            INSERT INTO calendars (id, name, color, visible, position, origin, remote_id, read_only, is_default)
                            VALUES ($i, $n, $c, 1, (SELECT COALESCE(MAX(position), 0) + 1 FROM calendars), $a, $r, $o, $d)
                            """, ("$i", Guid.NewGuid().ToString("N")), ("$n", r.Name), ("$c", r.Color), ("$a", OnlineOrigin + accountId), ("$r", r.RemoteId), ("$o", r.ReadOnly ? 1 : 0), ("$d", r.IsDefault ? 1 : 0));
                    changed = true;
                }
                foreach (var gone in known.Where(k => calendars.All(r => r.RemoteId != k.RemoteId))) { Remove(c, gone.Id); changed = true; }
                t.Commit();
            }
            if (changed) Changed?.Invoke();
        }

        private void Remove(SqliteConnection c, string calendarId)
        {
            Run(c, "DELETE FROM reminders WHERE calendar_id = $c", ("$c", calendarId));
            Run(c, "DELETE FROM calendars WHERE id = $c", ("$c", calendarId));
            _series.Clear();
            _undo.Clear();
        }

        /// <summary>Toglie dal computer i calendari di un account; online non cambia niente.</summary>
        public void Disconnect(string accountId)
        {
            lock (_gate)
            {
                var mine = Calendars().Where(k => k.AccountId == accountId).ToList();
                if (mine.Count == 0) return;
                using var c = Open();
                using var t = c.BeginTransaction();
                foreach (var k in mine) Remove(c, k.Id);
                t.Commit();
            }
            Changed?.Invoke();
        }

        private static DateTime FromUnix(long s) => DateTimeOffset.FromUnixTimeSeconds(s).UtcDateTime;

        internal RemoteState State(string calendarId)
        {
            lock (_gate)
            {
                using var c = Open();
                using var cmd = Command(c, "SELECT delta_link, window_start, window_end, synced FROM calendars WHERE id = $c", ("$c", calendarId));
                using var r = cmd.ExecuteReader();
                return r.Read() ? new RemoteState(r.IsDBNull(0) ? null : r.GetString(0), FromUnix(r.GetInt64(1)), FromUnix(r.GetInt64(2)), FromUnix(r.GetInt64(3))) : new RemoteState(null, default, default, default);
            }
        }

        internal void SetState(string calendarId, RemoteState state)
        {
            lock (_gate)
            {
                using var c = Open();
                Run(c, "UPDATE calendars SET delta_link = $d, window_start = $s, window_end = $e, synced = $n WHERE id = $c",
                    ("$d", state.DeltaLink), ("$s", Unix(state.WindowStart)), ("$e", Unix(state.WindowEnd)), ("$n", Unix(state.Synced)), ("$c", calendarId));
            }
        }

        /// <summary>Le serie conosciute di un calendario online, con la loro versione (null: da rileggere).</summary>
        internal IReadOnlyDictionary<string, string?> Signatures(string calendarId)
        {
            lock (_gate)
            {
                using var c = Open();
                using var cmd = Command(c, "SELECT remote_id, signature FROM remote_items WHERE calendar_id = $c AND master_id IS NULL", ("$c", calendarId));
                using var r = cmd.ExecuteReader();
                var found = new Dictionary<string, string?>();
                while (r.Read()) found[r.GetString(0)] = r.IsDBNull(1) ? null : r.GetString(1);
                return found;
            }
        }

        /// <summary>La serie a cui appartiene un identificativo del server, o null.</summary>
        internal string? MasterOf(string calendarId, string remoteId)
        {
            lock (_gate)
            {
                using var c = Open();
                using var cmd = Command(c, "SELECT COALESCE(master_id, remote_id) FROM remote_items WHERE calendar_id = $c AND remote_id = $r", ("$c", calendarId), ("$r", remoteId));
                return cmd.ExecuteScalar() as string;
            }
        }

        /// <summary>L'identificativo del server di un appuntamento conosciuto con questo UID, in uno dei calendari dell'account.</summary>
        internal string? RemoteIdOf(string accountId, string uid)
        {
            lock (_gate)
            {
                using var c = Open();
                using var cmd = Command(c, "SELECT r.remote_id FROM remote_items r JOIN calendars k ON k.id = r.calendar_id WHERE k.origin = $o AND r.uid = $u AND r.master_id IS NULL", ("$o", OnlineOrigin + accountId), ("$u", uid));
                return cmd.ExecuteScalar() as string;
            }
        }

        /// <summary>
        /// Scrive quello che dice il server. Un appuntamento con una modifica da mandare non si tocca: si segna da
        /// rileggere. Con <paramref name="everything"/> l'elenco è completo per quel periodo: quello che manca (e non è in
        /// <paramref name="same"/>, le serie uguali a prima) non c'è più.
        /// </summary>
        internal void ApplyRemote(string calendarId, IReadOnlyList<RemoteSeries> series, IReadOnlyCollection<string> removed, RemoteState? everything = null, IReadOnlyCollection<string>? same = null, DateTimeOffset? quietBefore = null)
        {
            bool changed = false;
            lock (_gate)
            {
                using var c = Open();
                using var t = c.BeginTransaction();
                var known = new Dictionary<string, string>();
                using (var cmd = Command(c, "SELECT remote_id, uid FROM remote_items WHERE calendar_id = $c AND master_id IS NULL", ("$c", calendarId)))
                using (var r = cmd.ExecuteReader())
                    while (r.Read()) known[r.GetString(0)] = r.GetString(1);
                bool Waiting(string uid)
                {
                    using var cmd = Command(c, "SELECT 1 FROM pending WHERE calendar_id = $c AND uid = $u", ("$c", calendarId), ("$u", uid));
                    return cmd.ExecuteScalar() != null;
                }
                bool Outside(string uid)
                {
                    using var cmd = Command(c, "SELECT recurring = 0 AND (end <= $s OR start >= $e) FROM events WHERE calendar_id = $c AND uid = $u",
                        ("$c", calendarId), ("$u", uid), ("$s", Unix(everything!.WindowStart)), ("$e", Unix(everything.WindowEnd)));
                    return cmd.ExecuteScalar() is long and 1;
                }
                var gone = everything == null ? removed : known.Keys.Except(series.Select(s => s.RemoteId)).Except(same ?? Array.Empty<string>()).Where(id => !Outside(known[id])).Concat(removed).Distinct();
                foreach (var id in gone.ToList())
                {
                    if (!known.TryGetValue(id, out var uid) || Waiting(uid)) continue;
                    WriteRow(c, calendarId, uid, null);
                    Run(c, "DELETE FROM remote_items WHERE calendar_id = $c AND uid = $u", ("$c", calendarId), ("$u", uid));
                    known.Remove(id);
                    Forget(uid);
                    changed = true;
                }
                foreach (var s in series)
                {
                    if (!known.TryGetValue(s.RemoteId, out var uid))
                    {
                        uid = s.ICalUid;
                        // lo stesso UID su due appuntamenti dello stesso calendario: il secondo prende un nome suo
                        if (uid.Length == 0 || known.ContainsValue(uid) || Ics(c, calendarId, uid) != null) uid = (uid.Length == 0 ? "" : uid + "#") + s.RemoteId;
                        known[s.RemoteId] = uid;
                    }
                    bool waiting = Waiting(uid);
                    if (!waiting)
                    {
                        var ics = s.Build(uid);
                        if (Ics(c, calendarId, uid) != ics) { WriteRow(c, calendarId, uid, ics); changed = true; }
                    }
                    Run(c, "DELETE FROM remote_items WHERE calendar_id = $c AND uid = $u", ("$c", calendarId), ("$u", uid));
                    foreach (var id in s.Instances.Where(i => i != s.RemoteId).Distinct())
                        Run(c, "INSERT OR REPLACE INTO remote_items (calendar_id, remote_id, uid, master_id) VALUES ($c, $r, $u, $m)", ("$c", calendarId), ("$r", id), ("$u", uid), ("$m", s.RemoteId));
                    Run(c, "INSERT OR REPLACE INTO remote_items (calendar_id, remote_id, uid, signature) VALUES ($c, $r, $u, $s)", ("$c", calendarId), ("$r", s.RemoteId), ("$u", uid), ("$s", waiting ? null : s.Signature));
                }
                t.Commit();
            }
            if (quietBefore is { } now)
                // al primo collegamento Outlook ha già avvisato: non si ripete quello che è già cominciato
                foreach (var item in DueReminders(now).Where(i => i.CalendarId == calendarId && EventCodec.ToUtc(i.Start, Zone) <= now.UtcDateTime)) Dismiss(item);
            if (changed) Changed?.Invoke();
        }
    }
}
