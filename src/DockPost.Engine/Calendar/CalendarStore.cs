using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using Ical.Net.CalendarComponents;
using Microsoft.Data.Sqlite;

namespace DockPost.Engine.Calendars
{
    /// <summary>
    /// I calendari sul computer, in un database a parte da quello della posta. Ogni riga è una serie (o un
    /// appuntamento) con il suo testo iCalendar, così non si perde quello che DockPost non conosce.
    /// </summary>
    public sealed partial class CalendarStore
    {
        private readonly string _connection;
        private readonly object _gate = new();
        private readonly Dictionary<long, Ical.Net.Calendar> _series = new();
        private readonly LinkedList<List<Row>> _undo = new();
        private const int UndoSteps = 30;

        /// <summary>Com'era una serie prima di una modifica (Ics null: non c'era).</summary>
        private sealed record Row(string CalendarId, string Uid, string? Ics);

        public CalendarStore(string folder, TimeZoneInfo? zone = null)
        {
            Zone = zone ?? TimeZoneInfo.Local;
            Directory.CreateDirectory(folder);
            _connection = new SqliteConnectionStringBuilder { DataSource = Path.Combine(folder, "calendar.db"), Mode = SqliteOpenMode.ReadWriteCreate, Pooling = true }.ToString();
            using var c = Open();
            Run(c, """
                PRAGMA journal_mode = WAL;
                CREATE TABLE IF NOT EXISTS calendars (
                    id TEXT PRIMARY KEY, name TEXT NOT NULL, color TEXT NOT NULL, visible INTEGER NOT NULL DEFAULT 1,
                    position INTEGER NOT NULL, origin TEXT NOT NULL DEFAULT 'local', remote_id TEXT);
                CREATE TABLE IF NOT EXISTS events (
                    id INTEGER PRIMARY KEY, calendar_id TEXT NOT NULL REFERENCES calendars(id) ON DELETE CASCADE,
                    uid TEXT NOT NULL, start INTEGER NOT NULL, end INTEGER NOT NULL, recurring INTEGER NOT NULL,
                    ics TEXT NOT NULL, UNIQUE (calendar_id, uid));
                CREATE INDEX IF NOT EXISTS events_time ON events (recurring, start, end);
                CREATE INDEX IF NOT EXISTS events_uid ON events (uid);
                CREATE TABLE IF NOT EXISTS reminders (
                    calendar_id TEXT NOT NULL, uid TEXT NOT NULL, start INTEGER NOT NULL, snooze INTEGER,
                    PRIMARY KEY (calendar_id, uid, start));
                """);
            Upgrade(c);
        }

        /// <summary>Il fuso in cui si mostrano gli orari: quello del computer.</summary>
        public TimeZoneInfo Zone { get; }

        /// <summary>Un calendario o un appuntamento è cambiato. Arriva dal thread che l'ha cambiato.</summary>
        public event Action? Changed;

        private SqliteConnection Open()
        {
            var c = new SqliteConnection(_connection);
            c.Open();
            Run(c, "PRAGMA foreign_keys = ON; PRAGMA busy_timeout = 5000;");
            return c;
        }

        private static SqliteCommand Command(SqliteConnection c, string sql, params (string Name, object? Value)[] args)
        {
            var cmd = c.CreateCommand();
            cmd.CommandText = sql;
            foreach (var (name, value) in args) cmd.Parameters.AddWithValue(name, value ?? DBNull.Value);
            return cmd;
        }

        private static int Run(SqliteConnection c, string sql, params (string Name, object? Value)[] args)
        {
            using var cmd = Command(c, sql, args);
            return cmd.ExecuteNonQuery();
        }

        // ---- Calendari -----------------------------------------------------------------------------------

        public IReadOnlyList<CalendarInfo> Calendars()
        {
            lock (_gate)
            {
                using var c = Open();
                using var cmd = Command(c, "SELECT id, name, color, visible, origin, remote_id, read_only, is_default FROM calendars ORDER BY position, name");
                using var r = cmd.ExecuteReader();
                var list = new List<CalendarInfo>();
                while (r.Read()) list.Add(new CalendarInfo(r.GetString(0), r.GetString(1), r.GetString(2), r.GetInt64(3) != 0)
                {
                    AccountId = AccountOf(r.GetString(4)), RemoteId = r.IsDBNull(5) ? null : r.GetString(5), ReadOnly = r.GetInt64(6) != 0, IsDefault = r.GetInt64(7) != 0,
                });
                return list;
            }
        }

        public CalendarInfo AddCalendar(string name, string color)
        {
            var info = new CalendarInfo(Guid.NewGuid().ToString("N"), name.Trim(), color, true);
            lock (_gate)
            {
                using var c = Open();
                Run(c, "INSERT INTO calendars (id, name, color, visible, position) VALUES ($i, $n, $c, 1, (SELECT COALESCE(MAX(position), 0) + 1 FROM calendars))",
                    ("$i", info.Id), ("$n", info.Name), ("$c", color));
            }
            Changed?.Invoke();
            return info;
        }

        public void UpdateCalendar(CalendarInfo info)
        {
            lock (_gate)
            {
                using var c = Open();
                Run(c, "UPDATE calendars SET name = $n, color = $c, visible = $v WHERE id = $i", ("$i", info.Id), ("$n", info.Name.Trim()), ("$c", info.Color), ("$v", info.Visible ? 1 : 0));
            }
            Changed?.Invoke();
        }

        public int CountEvents(string calendarId)
        {
            lock (_gate)
            {
                using var c = Open();
                using var cmd = Command(c, "SELECT COUNT(*) FROM events WHERE calendar_id = $c", ("$c", calendarId));
                return Convert.ToInt32(cmd.ExecuteScalar(), CultureInfo.InvariantCulture);
            }
        }

        /// <summary>Elimina un calendario del computer con i suoi appuntamenti (non si annulla); l'ultimo resta: false.</summary>
        public bool DeleteCalendar(string calendarId)
        {
            lock (_gate)
            {
                if (Calendars() is var all && (all.Count(x => !x.Online) <= 1 || all.Any(x => x.Id == calendarId && x.Online))) return false;
                using var c = Open();
                Run(c, "DELETE FROM reminders WHERE calendar_id = $c", ("$c", calendarId));
                Run(c, "DELETE FROM calendars WHERE id = $c", ("$c", calendarId));
                _series.Clear();
                _undo.Clear();
            }
            Changed?.Invoke();
            return true;
        }

        // ---- Lettura -------------------------------------------------------------------------------------

        private static long Unix(DateTime utc) => new DateTimeOffset(DateTime.SpecifyKind(utc, DateTimeKind.Utc)).ToUnixTimeSeconds();

        /// <summary>Gli appuntamenti di un periodo (ora del computer), in ordine di inizio. Senza elenco, di tutti i calendari.</summary>
        public IReadOnlyList<EventItem> Occurrences(DateTime from, DateTime to, IReadOnlyCollection<string>? calendars = null)
        {
            var items = new List<EventItem>();
            lock (_gate)
            {
                using var c = Open();
                using var cmd = Command(c, """
                    SELECT id, calendar_id, uid, recurring, CASE WHEN recurring = 0 THEN ics END FROM events
                    WHERE start < $to AND (recurring = 1 OR end >= $from)
                    """, ("$from", Unix(from.AddDays(-2))), ("$to", Unix(to.AddDays(2))));
                using var r = cmd.ExecuteReader();
                while (r.Read())
                {
                    var calendar = r.GetString(1);
                    if (calendars != null && !calendars.Contains(calendar)) continue;
                    try
                    {
                        var ics = r.GetInt64(3) != 0 ? Series(c, r.GetInt64(0)) : EventCodec.Parse(r.GetString(4));
                        items.AddRange(EventCodec.Items(calendar, r.GetString(2), ics, from, to, Zone));
                    }
                    catch (Exception ex) when (ex is not SqliteException) { /* un evento illeggibile non nasconde gli altri */ }
                }
            }
            return WithoutDoubles(items).OrderBy(i => i.Start).ThenByDescending(i => i.End).ThenBy(i => i.Title, StringComparer.CurrentCulture).ToList();
        }

        /// <summary>Le serie si interpretano una volta sola: la settimana si apre subito anche con molti appuntamenti.</summary>
        private Ical.Net.Calendar Series(SqliteConnection c, long id)
        {
            if (_series.TryGetValue(id, out var known)) return known;
            using var cmd = Command(c, "SELECT ics FROM events WHERE id = $i", ("$i", id));
            return _series[id] = EventCodec.Parse((string)cmd.ExecuteScalar()!);
        }

        private string? Ics(SqliteConnection c, string calendarId, string uid)
        {
            using var cmd = Command(c, "SELECT ics FROM events WHERE calendar_id = $c AND uid = $u", ("$c", calendarId), ("$u", uid));
            return cmd.ExecuteScalar() as string;
        }

        /// <summary>I campi da modificare; null se intanto l'appuntamento non c'è più.</summary>
        public EventEdit? Load(EventItem item, bool wholeSeries)
        {
            lock (_gate)
            {
                using var c = Open();
                return Ics(c, item.CalendarId, item.Uid) is { } ics ? EventCodec.Edit(item.CalendarId, EventCodec.Parse(ics), item, wholeSeries, Zone) : null;
            }
        }

        // ---- Modifiche -----------------------------------------------------------------------------------

        /// <summary>Scrive (o toglie, con null) una serie e la ricorda per Annulla.</summary>
        private void Put(SqliteConnection c, List<Row> step, string calendarId, string uid, string? ics)
        {
            step.Add(new Row(calendarId, uid, Ics(c, calendarId, uid)));
            Write(c, calendarId, uid, ics);
        }

        /// <summary>Scrive una modifica fatta qui: in un calendario online resta da mandare.</summary>
        private void Write(SqliteConnection c, string calendarId, string uid, string? ics)
        {
            Track(c, calendarId, uid, ics);
            WriteRow(c, calendarId, uid, ics);
        }

        private void WriteRow(SqliteConnection c, string calendarId, string uid, string? ics)
        {
            using (var cmd = Command(c, "SELECT id FROM events WHERE calendar_id = $c AND uid = $u", ("$c", calendarId), ("$u", uid)))
                if (cmd.ExecuteScalar() is long id) _series.Remove(id);
            if (ics == null)
            {
                Run(c, "DELETE FROM events WHERE calendar_id = $c AND uid = $u", ("$c", calendarId), ("$u", uid));
                return;
            }
            var calendar = EventCodec.Parse(ics);
            var starts = calendar.Events.Where(e => e.Start != null).ToList();
            long from = starts.Min(e => Unix(e.Start!.AsUtc)), to = starts.Max(e => Unix((e.DtEnd ?? (e.Duration is { } d ? e.Start!.Add(d) : e.Start!.AddDays(1))).AsUtc));
            Run(c, """
                INSERT INTO events (calendar_id, uid, start, end, recurring, ics) VALUES ($c, $u, $s, $e, $r, $i)
                ON CONFLICT (calendar_id, uid) DO UPDATE SET start = $s, end = $e, recurring = $r, ics = $i
                """, ("$c", calendarId), ("$u", uid), ("$s", from), ("$e", Math.Max(from, to)), ("$r", EventCodec.IsRecurring(calendar) ? 1 : 0), ("$i", ics));
        }

        private void Change(Action<SqliteConnection, List<Row>> body)
        {
            lock (_gate)
            {
                using var c = Open();
                using var t = c.BeginTransaction();
                var step = new List<Row>();
                body(c, step);
                t.Commit();
                if (step.Count > 0)
                {
                    _undo.AddLast(step);
                    if (_undo.Count > UndoSteps) _undo.RemoveFirst();
                }
            }
            Changed?.Invoke();
        }

        /// <summary>
        /// Salva un appuntamento nuovo (senza <paramref name="item"/>) o modificato. Con una serie,
        /// <paramref name="wholeSeries"/> dice se vale per tutte le volte o solo per quella.
        /// </summary>
        public void Save(EventEdit edit, EventItem? item = null, bool wholeSeries = true) => Change((c, step) =>
        {
            if (item == null)
            {
                var uid = Guid.NewGuid().ToString("N") + "@dockpost";
                Put(c, step, edit.CalendarId, uid, EventCodec.Write(EventCodec.Create(uid, edit, Zone)));
                return;
            }
            if (Ics(c, item.CalendarId, item.Uid) is not { } ics) return;
            var calendar = EventCodec.Parse(ics);
            if (item.Recurring && !wholeSeries) EventCodec.ApplyOne(calendar, item.Key, edit, Zone);
            else EventCodec.ApplyAll(calendar, edit, Zone);
            bool moved = edit.CalendarId.Length > 0 && edit.CalendarId != item.CalendarId && (wholeSeries || !item.Recurring);
            if (moved) Put(c, step, item.CalendarId, item.Uid, null);
            Put(c, step, moved ? edit.CalendarId : item.CalendarId, item.Uid, EventCodec.Write(calendar));
        });

        /// <summary>Sposta o allunga (trascinando).</summary>
        public void Move(EventItem item, DateTime start, DateTime end, bool wholeSeries)
        {
            if (Load(item, wholeSeries) is not { } edit) return;
            edit.Start += start - item.Start;
            edit.End = edit.Start + (end - start);
            Save(edit, item, wholeSeries);
        }

        public void Delete(EventItem item, bool wholeSeries) => Change((c, step) =>
        {
            if (Ics(c, item.CalendarId, item.Uid) is not { } ics) return;
            if (!item.Recurring || wholeSeries) 
            {
                Put(c, step, item.CalendarId, item.Uid, null);
                // la copia di un invito accettato prima del collegamento era nascosta: non deve ricomparire
                if (IsOnline(c, item.CalendarId))
                    foreach (var copy in Calendars().Where(k => !k.Online))
                        if (IsInviteCopy(c, copy.Id, item.Uid)) Put(c, step, copy.Id, item.Uid, null);
                return;
            }
            var calendar = EventCodec.Parse(ics);
            EventCodec.RemoveOne(calendar, item.Key);
            Put(c, step, item.CalendarId, item.Uid, EventCodec.Write(calendar));
        });

        public bool CanUndo { get { lock (_gate) return _undo.Count > 0; } }

        /// <summary>Annulla l'ultima modifica (o eliminazione, o importazione); false se non c'è niente da annullare.</summary>
        public bool Undo()
        {
            lock (_gate)
            {
                if (_undo.Last is not { } last) return false;
                using var c = Open();
                using var t = c.BeginTransaction();
                foreach (var row in Enumerable.Reverse(last.Value)) Write(c, row.CalendarId, row.Uid, row.Ics);
                t.Commit();
                _undo.RemoveLast();
            }
            Changed?.Invoke();
            return true;
        }

        // ---- File .ics -----------------------------------------------------------------------------------

        /// <summary>Le serie leggibili di un file, e quante no.</summary>
        private (List<IcsText.Series> Good, int Skipped, IcsText.File File) ReadFile(string text)
        {
            var file = IcsText.Read(text, Zone);
            var good = new List<IcsText.Series>();
            int skipped = 0;
            foreach (var s in file.Series)
            {
                try
                {
                    var calendar = EventCodec.Parse(s.Text);
                    if (calendar.Events.Any(e => e.Start == null)) throw new FormatException();
                    foreach (var e in calendar.Events) { _ = e.Start!.AsUtc; _ = e.DtEnd?.AsUtc; }
                    good.Add(s);
                }
                catch (Exception) { skipped++; }
            }
            if (good.Count == 0) throw new CalendarFileException(CalendarFileProblem.Empty);
            return (good, skipped, file);
        }

        public ImportPreview Read(string text)
        {
            var (good, skipped, file) = ReadFile(text);
            var dates = good.SelectMany(s => EventCodec.Parse(s.Text).Events).Select(e => EventCodec.ToLocal(e.Start!, Zone)).ToList();
            return new ImportPreview(good.Count, skipped, dates.Min(), dates.Max(), good.Any(s => s.UnknownZone), string.IsNullOrWhiteSpace(file.Name) ? null : file.Name);
        }

        /// <summary>Importa in un calendario: gli appuntamenti già presenti (stesso UID) si aggiornano.</summary>
        public ImportResult Import(string text, string calendarId)
        {
            var (good, skipped, _) = ReadFile(text);
            int added = 0, updated = 0;
            Change((c, step) =>
            {
                foreach (var s in good)
                {
                    if (Ics(c, calendarId, s.Uid) != null) updated++; else added++;
                    Put(c, step, calendarId, s.Uid, s.Text);
                }
            });
            return new ImportResult(added, updated, skipped);
        }

        /// <summary>Un calendario intero in un file .ics, con i fusi orari che servono agli altri programmi.</summary>
        public string Export(string calendarId)
        {
            var name = Calendars().FirstOrDefault(i => i.Id == calendarId)?.Name ?? "";
            var body = new StringBuilder();
            var zones = new HashSet<string>(StringComparer.Ordinal);
            lock (_gate)
            {
                using var c = Open();
                using var cmd = Command(c, "SELECT ics FROM events WHERE calendar_id = $c ORDER BY start, uid", ("$c", calendarId));
                using var r = cmd.ExecuteReader();
                while (r.Read())
                {
                    bool inside = false;
                    foreach (var raw in r.GetString(0).Split('\n'))
                    {
                        var line = raw.TrimEnd('\r');
                        if (line == "BEGIN:VEVENT") inside = true;
                        if (inside && !line.StartsWith("X-DOCKPOST-", StringComparison.Ordinal))
                        {
                            body.Append(line).Append("\r\n");
                            int at = line.IndexOf(";TZID=", StringComparison.Ordinal);
                            if (at > 0) zones.Add(line[(at + 6)..].Split(':', ';')[0].Trim('"'));
                        }
                        if (line == "END:VEVENT") inside = false;
                    }
                }
            }
            var head = new StringBuilder("BEGIN:VCALENDAR\r\nVERSION:2.0\r\nPRODID:-//DockStudio//DockPost//IT\r\nCALSCALE:GREGORIAN\r\n");
            if (name.Length > 0) head.Append("X-WR-CALNAME:").Append(name.Replace("\\", "\\\\").Replace(",", "\\,").Replace(";", "\\;")).Append("\r\n");
            foreach (var id in zones.OrderBy(z => z, StringComparer.Ordinal))
                if (TimeZoneInfo.TryFindSystemTimeZoneById(id, out var zone)) head.Append(ZoneBlock(id, zone));
            return IcsText.Fold(head.Append(body).Append("END:VCALENDAR\r\n").ToString());
        }

        internal static string ZoneBlock(string id, TimeZoneInfo zone)
        {
            var calendar = new Ical.Net.Calendar();
            var block = VTimeZone.FromSystemTimeZone(zone, new DateTime(2000, 1, 1), false);
            block.TzId = id;
            calendar.AddTimeZone(block);
            var text = EventCodec.Write(calendar);
            int from = text.IndexOf("BEGIN:VTIMEZONE", StringComparison.Ordinal), to = text.IndexOf("END:VTIMEZONE", StringComparison.Ordinal);
            return from < 0 || to < from ? "" : text[from..(to + "END:VTIMEZONE".Length)] + "\r\n";
        }
    }
}
