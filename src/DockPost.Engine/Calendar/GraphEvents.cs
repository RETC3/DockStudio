using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Ical.Net;
using Ical.Net.CalendarComponents;
using Ical.Net.DataTypes;

namespace DockPost.Engine.Calendars
{
    /// <summary>Tra gli appuntamenti di Microsoft Graph (JSON) e il testo iCalendar che DockPost conserva.</summary>
    internal static class GraphEvents
    {
        private static readonly CultureInfo C = CultureInfo.InvariantCulture;
        private static readonly string[] Indexes = { "first", "second", "third", "fourth", "last" };

        // ---- Lettura del JSON ----------------------------------------------------------------------------

        public static string? Str(JsonElement e, params string[] path)
        {
            foreach (var p in path)
                if (e.ValueKind != JsonValueKind.Object || !e.TryGetProperty(p, out e)) return null;
            return e.ValueKind == JsonValueKind.String ? e.GetString() : null;
        }

        private static bool Flag(JsonElement e, string name) => e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.True;

        private static int Int(JsonElement e, string name, int otherwise) => e.TryGetProperty(name, out var v) && v.TryGetInt32(out int i) ? i : otherwise;

        private static DateTime Time(JsonElement e, string name) =>
            DateTime.Parse(Str(e, name, "dateTime") ?? throw new FormatException(name), C, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal);

        private static TimeZoneInfo ZoneOf(JsonElement e, TimeZoneInfo local)
        {
            var id = Str(e, "recurrence", "range", "recurrenceTimeZone") is { Length: > 0 } r && !r.StartsWith("tzone:", StringComparison.Ordinal) ? r : Str(e, "originalStartTimeZone");
            return id is { Length: > 0 } && TimeZoneInfo.TryFindSystemTimeZoneById(id, out var zone) ? zone : local;
        }

        /// <summary>La chiave di una volta: il suo inizio previsto, come <see cref="EventCodec.KeyOf"/>.</summary>
        public static string KeyOf(JsonElement e, bool allDay)
        {
            var start = Str(e, "type") != "occurrence" && Str(e, "originalStart") is { Length: > 0 } o ? DateTime.Parse(o, C, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal) : Time(e, "start");
            // una giornata intera può essere detta come mezzanotte del posto, cioè un'altra ora UTC
            if (allDay && start.TimeOfDay != TimeSpan.Zero) start = start.AddHours(12).Date;
            return start.ToString(allDay ? "yyyyMMdd" : "yyyyMMdd'T'HHmmss'Z'", C);
        }

        /// <summary>
        /// L'UID che l'appuntamento ha nelle mail. Exchange chiude quelli degli altri programmi dentro il suo
        /// ("vCal-Uid" più il testo originale, in esadecimale).
        /// </summary>
        public static string Uid(string? iCalUid)
        {
            var uid = (iCalUid ?? "").Trim();
            if (!uid.StartsWith("040000008200E00074C5B7101A82E008", StringComparison.OrdinalIgnoreCase) || uid.Length % 2 != 0) return uid;
            try
            {
                var text = Encoding.Latin1.GetString(Convert.FromHexString(uid));
                int at = text.IndexOf("vCal-Uid\u0001\0\0\0", StringComparison.Ordinal);
                if (at > 0) return text[(at + 12)..].TrimEnd('\0');
            }
            catch (FormatException) { }
            return uid.ToUpperInvariant();
        }

        /// <summary>Lo stesso UID come lo scrive Exchange quando non è suo.</summary>
        public static string Wrapped(string uid)
        {
            var text = Encoding.Latin1.GetBytes("vCal-Uid\u0001\0\0\0" + uid + "\0");
            return "040000008200E00074C5B7101A82E008" + new string('0', 40) + Convert.ToHexString(BitConverter.GetBytes(text.Length)) + Convert.ToHexString(text);
        }

        // ---- Dal JSON al testo ---------------------------------------------------------------------------

        private static string Escape(string s) => s.ReplaceLineEndings("\n").Replace("\\", "\\\\").Replace("\n", "\\n").Replace(";", "\\;").Replace(",", "\\,");

        private static string When(string name, DateTime utc, bool allDay, TimeZoneInfo zone)
        {
            if (allDay) return $"{name};VALUE=DATE:{utc.ToString("yyyyMMdd", C)}";
            var iana = IcsText.IanaId(zone);
            return iana == "UTC" ? $"{name}:{utc.ToString("yyyyMMdd'T'HHmmss'Z'", C)}" : $"{name};TZID={iana}:{TimeZoneInfo.ConvertTimeFromUtc(utc, zone).ToString("yyyyMMdd'T'HHmmss", C)}";
        }

        private static string WhenKey(string name, string key, bool allDay, TimeZoneInfo zone) =>
            When(name, DateTime.ParseExact(key.TrimEnd('Z'), key.Length == 8 ? "yyyyMMdd" : "yyyyMMdd'T'HHmmss", C, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal), allDay, zone);

        /// <summary>
        /// Una serie (o un appuntamento) con le volte che il server mostra tra <paramref name="from"/> e <paramref name="to"/> (UTC).
        /// Quello che la regola darebbe e il server non mostra è stato tolto.
        /// </summary>
        public static string Build(string uid, JsonElement master, IReadOnlyList<JsonElement> instances, DateTime from, DateTime to, TimeZoneInfo local)
        {
            const string head = "BEGIN:VCALENDAR\r\nVERSION:2.0\r\nPRODID:-//DockStudio//DockPost//IT\r\n";
            var zone = ZoneOf(master, local);
            bool allDay = Flag(master, "isAllDay");
            var rule = master.TryGetProperty("recurrence", out var rec) && rec.ValueKind == JsonValueKind.Object ? RuleText(rec, allDay, zone) : null;
            if (rule == null) return head + Event(uid, master, zone, "") + "END:VCALENDAR\r\n";

            var keys = instances.Select(i => KeyOf(i, allDay)).ToHashSet(StringComparer.Ordinal);
            var overrides = new StringBuilder();
            foreach (var i in instances.Where(i => Str(i, "type") == "exception"))
                overrides.Append(Event(uid, i, zone, WhenKey("RECURRENCE-ID", KeyOf(i, allDay), allDay, zone) + "\r\n"));

            // le volte che dà la regola, nel periodo che il server ha mostrato per intero
            var plain = EventCodec.Parse(head + Event(uid, master, zone, "RRULE:" + rule + "\r\n") + "END:VCALENDAR\r\n");
            var (a, b) = (from.AddDays(2), to.AddDays(-2));
            var expected = EventCodec.Items("", uid, plain, a, b, TimeZoneInfo.Utc).Where(i => i.Start >= a && i.Start < b).Select(i => i.Key).ToHashSet(StringComparer.Ordinal);
            string Key(DateTime d) => d.ToString(allDay ? "yyyyMMdd" : "yyyyMMdd'T'HHmmss'Z'", C);
            bool Inside(string key) => string.CompareOrdinal(key, Key(a)) >= 0 && string.CompareOrdinal(key, Key(b)) < 0;
            string dates;
            if (keys.Where(Inside).All(expected.Contains))
                dates = "RRULE:" + rule + "\r\n" + string.Concat(expected.Where(k => !keys.Contains(k)).Order(StringComparer.Ordinal).Select(k => WhenKey("EXDATE", k, allDay, zone) + "\r\n"));
            else
            {
                // la regola non torna con il server: valgono le volte che mostra lui
                var first = KeyOf(master, allDay);
                dates = string.Concat(keys.Where(k => k != first).Order(StringComparer.Ordinal).Select(k => WhenKey("RDATE", k, allDay, zone) + "\r\n"));
                if (!keys.Contains(first)) dates += WhenKey("EXDATE", first, allDay, zone) + "\r\n";
            }
            return head + Event(uid, master, zone, dates) + overrides + "END:VCALENDAR\r\n";
        }

        private static string Event(string uid, JsonElement e, TimeZoneInfo zone, string dates)
        {
            var b = new StringBuilder("BEGIN:VEVENT\r\nUID:").Append(uid).Append("\r\n");
            bool allDay = Flag(e, "isAllDay");
            var stamp = DateTime.TryParse(Str(e, "lastModifiedDateTime"), C, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var m) ? m : DateTime.UnixEpoch;
            b.Append("DTSTAMP:").Append(stamp.ToString("yyyyMMdd'T'HHmmss'Z'", C)).Append("\r\n");
            b.Append(When("DTSTART", Time(e, "start"), allDay, zone)).Append("\r\n").Append(When("DTEND", Time(e, "end"), allDay, zone)).Append("\r\n").Append(dates);
            void Line(string name, string? value) { if (!string.IsNullOrWhiteSpace(value)) b.Append(name).Append(':').Append(Escape(value.Trim())).Append("\r\n"); }
            Line("SUMMARY", Str(e, "subject"));
            Line("LOCATION", Str(e, "location", "displayName"));
            Line("DESCRIPTION", Str(e, "body", "content"));
            var show = Str(e, "showAs");
            b.Append("TRANSP:").Append(show == "free" ? "TRANSPARENT" : "OPAQUE").Append("\r\n").Append(EventCodec.BusyProperty).Append(':')
                .Append(show switch { "free" => "FREE", "tentative" => "TENTATIVE", "oof" => "OOF", _ => "BUSY" }).Append("\r\n");
            int invitees = e.TryGetProperty("attendees", out var people) && people.ValueKind == JsonValueKind.Array ? people.GetArrayLength() : 0;
            bool mine = !e.TryGetProperty("isOrganizer", out var organizer) || organizer.ValueKind != JsonValueKind.False;
            if ((!mine || invitees > 0) && Str(e, "organizer", "emailAddress", "address") is { Length: > 0 } address && !address.Any(char.IsControl))
            {
                var name = new string((Str(e, "organizer", "emailAddress", "name") ?? "").Where(ch => ch != '"' && !char.IsControl(ch)).ToArray());
                b.Append("ORGANIZER").Append(name.Length > 0 ? $";CN=\"{name}\"" : "").Append(":mailto:").Append(address).Append("\r\n");
            }
            if (!mine)
                b.Append(EventCodec.ResponseProperty).Append(':').Append(Str(e, "responseStatus", "response") switch
                {
                    "accepted" => InviteResponse.Accepted, "tentativelyAccepted" => InviteResponse.Tentative, "declined" => InviteResponse.Declined, _ => InviteResponse.Pending,
                }).Append("\r\n");
            else if (invitees > 0) b.Append(EventCodec.InviteesProperty).Append(':').Append(invitees.ToString(C)).Append("\r\n");
            if (Flag(e, "isOnlineMeeting")) b.Append(EventCodec.MeetingProperty).Append(":1\r\n");
            b.Append("X-DOCKPOST-STAMP:").Append(stamp.ToString("O", C)).Append("\r\n");
            if (Flag(e, "isReminderOn") && Int(e, "reminderMinutesBeforeStart", -1) is >= 0 and <= EventCodec.MaxReminderMinutes and var minutes)
                b.Append("BEGIN:VALARM\r\nACTION:DISPLAY\r\nDESCRIPTION:DockPost\r\nTRIGGER:").Append(minutes == 0 ? "PT0M" : $"-PT{minutes}M").Append("\r\nEND:VALARM\r\n");
            return b.Append("END:VEVENT\r\n").ToString();
        }

        private static string RuleText(JsonElement recurrence, bool allDay, TimeZoneInfo zone)
        {
            var p = recurrence.GetProperty("pattern");
            var r = recurrence.GetProperty("range");
            static string Day(string? name) => (name ?? "").Length >= 2 ? name![..2].ToUpperInvariant() : throw new FormatException("day");
            var days = p.TryGetProperty("daysOfWeek", out var d) && d.ValueKind == JsonValueKind.Array ? string.Join(",", d.EnumerateArray().Select(x => Day(x.GetString()))) : "";
            int day = Int(p, "dayOfMonth", 1), month = Int(p, "month", 1);
            int index = Array.IndexOf(Indexes, Str(p, "index") ?? "first");
            var position = ";BYDAY=" + days + ";BYSETPOS=" + (index is 4 or < 0 ? -1 : index + 1).ToString(C);
            // Exchange il 31 dei mesi più corti usa l'ultimo giorno
            string Date(int last) => day > last ? $";BYMONTHDAY={string.Join(",", Enumerable.Range(last, day - last + 1))};BYSETPOS=-1" : $";BYMONTHDAY={day}";
            var text = Str(p, "type") switch
            {
                "daily" => "FREQ=DAILY",
                "weekly" => "FREQ=WEEKLY;BYDAY=" + days + (Str(p, "firstDayOfWeek") is { Length: > 0 } first ? ";WKST=" + Day(first) : ""),
                "absoluteMonthly" => "FREQ=MONTHLY" + Date(28),
                "relativeMonthly" => "FREQ=MONTHLY" + position,
                "absoluteYearly" => $"FREQ=YEARLY;BYMONTH={month}" + (month == 2 ? Date(28) : $";BYMONTHDAY={day}"),
                "relativeYearly" => $"FREQ=YEARLY;BYMONTH={month}" + position,
                _ => throw new FormatException("pattern"),
            };
            if (Int(p, "interval", 1) is > 1 and var every) text += ";INTERVAL=" + every.ToString(C);
            switch (Str(r, "type"))
            {
                case "numbered": text += ";COUNT=" + Math.Max(1, Int(r, "numberOfOccurrences", 1)).ToString(C); break;
                case "endDate" when DateTime.TryParseExact(Str(r, "endDate"), "yyyy-MM-dd", C, DateTimeStyles.None, out var until):
                    text += ";UNTIL=" + (allDay ? until.ToString("yyyyMMdd", C) : EventCodec.ToUtc(until.AddDays(1).AddSeconds(-1), zone).ToString("yyyyMMdd'T'HHmmss'Z'", C));
                    break;
            }
            return text;
        }

        // ---- Confronto -----------------------------------------------------------------------------------

        /// <summary>I campi che DockPost può cambiare online, pronti da confrontare.</summary>
        public sealed record Fields(string Title, string Location, string Notes, string Start, string End, bool AllDay, ShowAs ShowAs, int? Reminder);

        private static string Plain(string? text) => string.Join("\n", (text ?? "").ReplaceLineEndings("\n").Split('\n').Select(l => l.TrimEnd())).Trim();

        public static Fields FieldsOf(CalendarEvent e) => new(EventCodec.OneLine(e.Summary), EventCodec.OneLine(e.Location), Plain(e.Description), EventCodec.KeyOf(e.Start!), EventCodec.KeyOf(EventCodec.EndOf(e)),
            !e.Start!.HasTime, EventCodec.ShowAsOf(e), EventCodec.ReminderOf(e));

        /// <summary>Quello che mostra una volta non cambiata della serie: i campi della serie, all'ora prevista.</summary>
        public static Fields Planned(CalendarEvent master, string key)
        {
            var f = FieldsOf(master);
            var start = EventCodec.FromKey(key, master.Start!);
            var length = EventCodec.EndOf(master).Value - master.Start!.Value;
            var end = start.HasTime ? EventCodec.KeyOf(new CalDateTime(start.Value + length, start.TzId, true)) : EventCodec.KeyOf(start.AddDays((int)length.TotalDays));
            return f with { Start = key, End = end };
        }

        /// <summary>La ripetizione come la direbbe Microsoft: due testi diversi della stessa regola sono uguali.</summary>
        public static string RuleKey(CalendarEvent master, TimeZoneInfo local)
        {
            if (master.RecurrenceRule is not { } rule) return "";
            try { return Recurrence(rule, master.Start!, local).ToJsonString(); }
            catch (NotSupportedException) { return rule.ToString() ?? "?"; }
        }

        /// <summary>L'appuntamento da solo, senza le sue volte.</summary>
        public static CalendarEvent Single(JsonElement e, TimeZoneInfo local)
        {
            var zone = ZoneOf(e, local);
            var rule = e.TryGetProperty("recurrence", out var rec) && rec.ValueKind == JsonValueKind.Object ? "RRULE:" + RuleText(rec, Flag(e, "isAllDay"), zone) + "\r\n" : "";
            return EventCodec.Master(EventCodec.Parse("BEGIN:VCALENDAR\r\nVERSION:2.0\r\n" + Event("x", e, zone, rule) + "END:VCALENDAR\r\n"));
        }

        public static bool IsAllDay(JsonElement e) => Flag(e, "isAllDay");

        // ---- Dal testo al JSON ---------------------------------------------------------------------------

        private static JsonObject Zoned(CalDateTime d, TimeZoneInfo local)
        {
            var value = d.Value.ToString("yyyy-MM-dd'T'HH:mm:ss", C);
            if (!d.HasTime || d.IsUtc) return new JsonObject { ["dateTime"] = value, ["timeZone"] = "UTC" };
            return new JsonObject { ["dateTime"] = value, ["timeZone"] = WindowsId(d, local) };
        }

        private static string WindowsId(CalDateTime d, TimeZoneInfo local)
        {
            var id = d.IsFloating || d.TzId == null ? IcsText.IanaId(local) : d.TzId;
            return id == "UTC" ? "UTC" : TimeZoneInfo.TryConvertIanaIdToWindowsId(id, out var windows) ? windows : id;
        }

        /// <summary>
        /// Le sole proprietà cambiate rispetto a <paramref name="before"/> (null: appuntamento nuovo, tutte). Vuoto: niente da mandare.
        /// <see cref="NotSupportedException"/> se la ripetizione non esiste in Microsoft.
        /// </summary>
        public static JsonObject Changes(CalendarEvent e, Fields? before, bool newRule, TimeZoneInfo local)
        {
            if (e.RecurrenceDates.GetAllDates().Any() && (before == null || newRule)) throw new NotSupportedException("dates");
            var now = FieldsOf(e);
            var json = new JsonObject();
            if (before == null || now.Title != before.Title) json["subject"] = now.Title;
            if (now.Location != (before?.Location ?? "")) json["location"] = new JsonObject { ["displayName"] = now.Location };
            if (now.Notes != (before?.Notes ?? "")) json["body"] = new JsonObject { ["contentType"] = "text", ["content"] = e.Description ?? "" };
            bool moved = before == null || now.Start != before.Start || now.End != before.End || now.AllDay != before.AllDay;
            if (moved || newRule)
            {
                json["start"] = Zoned(e.Start!, local);
                json["end"] = Zoned(EventCodec.EndOf(e), local);
                json["isAllDay"] = now.AllDay;
            }
            if (newRule && e.RecurrenceRule == null) json["recurrence"] = null;
            else if (e.RecurrenceRule is { } rule && (newRule || moved)) json["recurrence"] = Recurrence(rule, e.Start!, local);
            if (before == null || now.ShowAs != before.ShowAs) json["showAs"] = now.ShowAs switch { ShowAs.Free => "free", ShowAs.Tentative => "tentative", ShowAs.Away => "oof", _ => "busy" };
            if (before == null || now.Reminder != before.Reminder)
            {
                json["isReminderOn"] = now.Reminder != null;
                if (now.Reminder is { } minutes) json["reminderMinutesBeforeStart"] = minutes;
            }
            return json;
        }

        private static JsonObject Recurrence(RecurrenceRule r, CalDateTime start, TimeZoneInfo local)
        {
            static string Name(DayOfWeek d) => d.ToString().ToLowerInvariant();
            if (r.ByYearDay.Count > 0 || r.ByWeekNo.Count > 0 || r.ByHour.Count > 0 || r.ByMinute.Count > 0 || r.BySecond.Count > 0 || r.ByMonth.Count > 1) throw new NotSupportedException("rule");
            var pattern = new JsonObject { ["interval"] = Math.Max(1, r.Interval) };
            JsonArray Days() => new(r.ByDay.Select(d => (JsonNode)Name(d.DayOfWeek)).ToArray());
            void Monthly(string kind)
            {
                if (r.ByDay.Count > 0)
                {
                    if (r.ByMonthDay.Count > 0) throw new NotSupportedException("rule");
                    int offset = r.BySetPosition.Count == 1 ? r.BySetPosition[0] : r.ByDay.Count == 1 ? r.ByDay[0].Offset ?? 0 : 0;
                    if (offset is not (-1 or 1 or 2 or 3 or 4)) throw new NotSupportedException("rule");
                    pattern["type"] = "relative" + kind;
                    pattern["daysOfWeek"] = Days();
                    pattern["index"] = offset == -1 ? "last" : Indexes[offset - 1];
                    return;
                }
                bool ends = r.BySetPosition is [-1] && r.ByMonthDay.Count > 1 && r.ByMonthDay.Min() == 28;
                if (r.ByMonthDay.Count > 1 && !ends || r.ByMonthDay.Any(d => d < 1) || r.BySetPosition.Count > 0 && !ends) throw new NotSupportedException("rule");
                pattern["type"] = "absolute" + kind;
                pattern["dayOfMonth"] = r.ByMonthDay.Count > 0 ? r.ByMonthDay.Max() : start.Day;
            }
            switch (r.Frequency)
            {
                case FrequencyType.Daily when r.ByDay.Count == 0 && r.ByMonthDay.Count == 0 && r.ByMonth.Count == 0: pattern["type"] = "daily"; break;
                case FrequencyType.Weekly or FrequencyType.Daily when r.ByMonthDay.Count == 0 && r.ByMonth.Count == 0 && r.BySetPosition.Count == 0 && (r.Frequency == FrequencyType.Weekly || r.Interval <= 1):
                    pattern["type"] = "weekly";
                    pattern["daysOfWeek"] = r.ByDay.Count > 0 ? Days() : new JsonArray(Name(start.DayOfWeek));
                    pattern["firstDayOfWeek"] = Name(r.FirstDayOfWeek);
                    break;
                case FrequencyType.Monthly when r.ByMonth.Count == 0: Monthly("Monthly"); break;
                case FrequencyType.Yearly: Monthly("Yearly"); pattern["month"] = r.ByMonth.Count > 0 ? r.ByMonth[0] : start.Month; break;
                default: throw new NotSupportedException("rule");
            }
            var range = new JsonObject { ["startDate"] = start.Value.ToString("yyyy-MM-dd", C), ["recurrenceTimeZone"] = !start.HasTime ? WindowsId(new CalDateTime(start.Value, true), local) : WindowsId(start, local) };
            if (r.Until is { } until)
            {
                var last = until is { HasTime: true, IsFloating: false } && start is { HasTime: true, IsFloating: false, TzId: { } tz } ? until.ToTimeZone(tz).Value : until.Value;
                range["type"] = "endDate";
                range["endDate"] = last.ToString("yyyy-MM-dd", C);
            }
            else if (r.Count is { } n) { range["type"] = "numbered"; range["numberOfOccurrences"] = n; }
            else range["type"] = "noEnd";
            return new JsonObject { ["pattern"] = pattern, ["range"] = range };
        }
    }
}
