using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace DockPost.Engine.Calendars
{
    /// <summary>
    /// Il testo di un file .ics, prima di interpretarlo: limiti, fusi orari riportati a nomi conosciuti, eventi
    /// separati per serie (stesso UID). Un file o un invito sono contenuto di sconosciuti: qui si scarta quello che
    /// potrebbe bloccare il programma.
    /// </summary>
    internal static partial class IcsText
    {
        public const int MaxBytes = 5 * 1024 * 1024;
        public const int MaxEvents = 20_000;

        /// <summary>Una serie: l'evento e le sue eccezioni, righe intere (non piegate).</summary>
        public sealed record Series(string Uid, string Text, bool UnknownZone);

        public sealed record File(IReadOnlyList<Series> Series, string? Method, string? Name, bool UnknownZone);

        [GeneratedRegex(@"\r?\n[ \t]")]
        private static partial Regex Folds();

        // TZID può contenere due punti senza virgolette ("(UTC+01:00) Amsterdam"): si riconosce dalla data alla fine
        [GeneratedRegex(@"^(DTSTART|DTEND|EXDATE|RDATE|RECURRENCE-ID)(.*?);TZID=(?:""([^""]*)""|(.*?))((?:;[A-Z-]+=[^:;]*)*):([0-9TZ,/PDHMSW+-]+)\s*$", RegexOptions.IgnoreCase)]
        private static partial Regex ZonedDate();

        [GeneratedRegex(@"FREQ=(SECONDLY|MINUTELY|HOURLY)", RegexOptions.IgnoreCase)]
        private static partial Regex TooOften();

        public static File Read(string text, TimeZoneInfo local)
        {
            if (text.Length > MaxBytes || Encoding.UTF8.GetByteCount(text) > MaxBytes) throw new CalendarFileException(CalendarFileProblem.TooBig);
            text = text.TrimStart('\uFEFF');
            if (!text.Contains("BEGIN:VCALENDAR", StringComparison.OrdinalIgnoreCase)) throw new CalendarFileException(CalendarFileProblem.NotACalendar);

            var zones = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
            var events = new List<List<string>>();
            string? method = null, name = null;
            List<string>? block = null;
            string? blockEnd = null;
            bool isEvent = false;
            foreach (var raw in Folds().Replace(text, "").Split('\n'))
            {
                var line = raw.TrimEnd('\r');
                if (line.Length == 0) continue;
                if (block == null)
                {
                    if (Is(line, "BEGIN:VEVENT") || Is(line, "BEGIN:VTIMEZONE"))
                    {
                        isEvent = Is(line, "BEGIN:VEVENT");
                        block = new List<string> { line.Trim() };
                        blockEnd = isEvent ? "END:VEVENT" : "END:VTIMEZONE";
                        if (isEvent && events.Count >= MaxEvents) throw new CalendarFileException(CalendarFileProblem.TooMany);
                    }
                    else if (Value(line, "METHOD") is { } m) method = m.Trim().ToUpperInvariant();
                    else if (Value(line, "X-WR-CALNAME") is { } n) name = Unescape(n).Trim();
                    continue;
                }
                block.Add(line);
                if (!Is(line, blockEnd!)) continue;
                if (isEvent) events.Add(block);
                else if (block.Select(l => Value(l, "TZID")).FirstOrDefault(v => v != null) is { } id) zones[id.Trim()] = block;
                block = null;
            }
            if (events.Count == 0) throw new CalendarFileException(CalendarFileProblem.Empty);

            var known = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
            var series = new List<Series>();
            foreach (var group in events.GroupBy(UidOf))
            {
                bool unknown = false;
                var sb = new StringBuilder("BEGIN:VCALENDAR\r\nVERSION:2.0\r\nPRODID:-//DockStudio//DockPost//IT\r\n");
                foreach (var e in group)
                {
                    bool uid = e.Any(l => Value(l, "UID") != null);
                    for (int i = 0; i < e.Count; i++)
                    {
                        // un appuntamento ogni secondo o ogni ora non è un appuntamento: si vede una volta sola
                        if (Value(e[i], "RRULE") != null && TooOften().IsMatch(e[i])) continue;
                        sb.Append(Zoned(e[i], zones, known, local, ref unknown)).Append("\r\n");
                        if (i == 0 && !uid) sb.Append("UID:").Append(group.Key).Append("\r\n");
                    }
                }
                sb.Append("END:VCALENDAR\r\n");
                series.Add(new Series(group.Key, sb.ToString(), unknown));
            }
            return new File(series, method, name, series.Any(s => s.UnknownZone));
        }

        private static bool Is(string line, string tag) => line.AsSpan().Trim().Equals(tag, StringComparison.OrdinalIgnoreCase);

        /// <summary>Valore di una proprietà (con o senza parametri), null se la riga è un'altra.</summary>
        public static string? Value(string line, string name)
        {
            if (!line.StartsWith(name, StringComparison.OrdinalIgnoreCase) || line.Length <= name.Length || line[name.Length] is not (':' or ';')) return null;
            bool quoted = false;
            for (int i = name.Length; i < line.Length; i++)
            {
                if (line[i] == '"') quoted = !quoted;
                else if (line[i] == ':' && !quoted) return line[(i + 1)..];
            }
            return null;
        }

        private static string Unescape(string s) => s.Replace("\\n", " ", StringComparison.OrdinalIgnoreCase).Replace("\\,", ",").Replace("\\;", ";").Replace("\\\\", "\\");

        /// <summary>L'UID, o per chi non lo scrive un'impronta dell'evento: importare due volte lo stesso file non lo raddoppia.</summary>
        private static string UidOf(List<string> e)
        {
            foreach (var line in e)
                if (Value(line, "UID") is { } uid && uid.Trim().Length > 0) return uid.Trim();
            var stable = string.Join("\n", e.Where(l => Value(l, "DTSTAMP") == null));
            return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(stable)))[..32].ToLowerInvariant() + "@dockpost";
        }

        // ---- Fusi orari ----------------------------------------------------------------------------------

        private static string Zoned(string line, Dictionary<string, List<string>> zones, Dictionary<string, string?> known, TimeZoneInfo local, ref bool unknown)
        {
            var m = ZonedDate().Match(line);
            if (!m.Success) return line;
            var id = (m.Groups[3].Success ? m.Groups[3].Value : m.Groups[4].Value).Trim();
            if (!known.TryGetValue(id, out var iana)) known[id] = iana = Resolve(id, zones.GetValueOrDefault(id), local);
            if (iana == null) { unknown = true; iana = IanaId(local); }
            return iana == "UTC" && !m.Groups[6].Value.EndsWith('Z') && !m.Groups[6].Value.Contains(',') && m.Groups[6].Value.Contains('T')
                ? $"{m.Groups[1].Value}{m.Groups[2].Value}{m.Groups[5].Value}:{m.Groups[6].Value}Z"
                : $"{m.Groups[1].Value}{m.Groups[2].Value};TZID={iana}{m.Groups[5].Value}:{m.Groups[6].Value}";
        }

        /// <summary>Nome IANA del fuso (Europe/Rome), anche quando Windows usa il suo.</summary>
        public static string IanaId(TimeZoneInfo zone)
        {
            if (zone.HasIanaId) return zone.Id;
            return TimeZoneInfo.TryConvertWindowsIdToIanaId(zone.Id, out var iana) ? iana : "UTC";
        }

        private static string? Resolve(string id, List<string>? rules, TimeZoneInfo local)
        {
            // "/mozilla.org/20070129_1/Europe/Rome", "Europe/Rome", "W. Europe Standard Time"
            var parts = id.Split('/', StringSplitOptions.RemoveEmptyEntries);
            for (int skip = 0; skip < Math.Max(1, parts.Length - 1); skip++)
            {
                var name = skip == 0 ? id.Trim('/') : string.Join('/', parts.Skip(skip));
                if (TimeZoneInfo.TryFindSystemTimeZoneById(name, out var zone)) return IanaId(zone);
            }
            return rules == null ? null : FromRules(rules, local);
        }

        /// <summary>
        /// Fuso con un nome inventato (Outlook: "Customized Time Zone") ma con le sue regole nel file: si cerca un fuso
        /// di sistema con la stessa ora d'inverno e d'estate e lo stesso periodo di ora legale, prima quello del computer.
        /// </summary>
        private static string? FromRules(List<string> rules, TimeZoneInfo local)
        {
            TimeSpan? standard = null, daylight = null;
            int daylightMonth = 0;
            string part = "";
            foreach (var line in rules)
            {
                if (Is(line, "BEGIN:STANDARD")) part = "s";
                else if (Is(line, "BEGIN:DAYLIGHT")) part = "d";
                else if (Value(line, "TZOFFSETTO") is { } to && Offset(to) is { } offset)
                {
                    if (part == "s") standard = offset; else daylight = offset;
                }
                else if (part == "d" && Value(line, "RRULE") is { } rule && Regex.Match(rule, @"BYMONTH=(\d+)") is { Success: true } month)
                    daylightMonth = int.Parse(month.Groups[1].Value, CultureInfo.InvariantCulture);
            }
            if (standard == null) return null;
            int year = DateTime.UtcNow.Year;
            bool Matches(TimeZoneInfo z)
            {
                var january = z.GetUtcOffset(new DateTime(year, 1, 15, 12, 0, 0, DateTimeKind.Utc));
                var july = z.GetUtcOffset(new DateTime(year, 7, 15, 12, 0, 0, DateTimeKind.Utc));
                if (daylight == null || daylight == standard) return january == standard && july == standard;
                bool south = daylightMonth is >= 8 and <= 12;
                if (january != (south ? daylight : standard) || july != (south ? standard : daylight)) return false;
                if (daylightMonth == 0) return true;
                // il mese in cui comincia l'ora legale
                var before = z.GetUtcOffset(new DateTime(year, daylightMonth, 1, 0, 0, 0, DateTimeKind.Utc).AddDays(-1));
                var after = z.GetUtcOffset(new DateTime(year, daylightMonth, 1, 0, 0, 0, DateTimeKind.Utc).AddMonths(1));
                return before == standard && after == daylight;
            }
            if (Matches(local)) return IanaId(local);
            var found = TimeZoneInfo.GetSystemTimeZones().FirstOrDefault(Matches);
            return found == null ? null : IanaId(found);
        }

        private static TimeSpan? Offset(string text)
        {
            var m = Regex.Match(text.Trim(), @"^([+-])(\d\d)(\d\d)");
            if (!m.Success) return null;
            var t = new TimeSpan(int.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture), int.Parse(m.Groups[3].Value, CultureInfo.InvariantCulture), 0);
            return m.Groups[1].Value == "-" ? -t : t;
        }

        // ---- Scrittura -----------------------------------------------------------------------------------

        /// <summary>Righe di al massimo 75 byte, come vuole il formato, senza spezzare un carattere.</summary>
        public static string Fold(string text)
        {
            var sb = new StringBuilder(text.Length + text.Length / 60);
            foreach (var raw in text.Split('\n'))
            {
                var line = raw.TrimEnd('\r');
                if (line.Length == 0) continue;
                int bytes = 0;
                foreach (var rune in line.EnumerateRunes())
                {
                    if (bytes + rune.Utf8SequenceLength > 74) { sb.Append("\r\n "); bytes = 1; }
                    sb.Append(rune.ToString());
                    bytes += rune.Utf8SequenceLength;
                }
                sb.Append("\r\n");
            }
            return sb.ToString();
        }
    }
}
