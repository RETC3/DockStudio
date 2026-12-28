using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Ical.Net;
using Ical.Net.CalendarComponents;
using Ical.Net.DataTypes;
using Ical.Net.Evaluation;
using Ical.Net.Serialization;

namespace DockPost.Engine.Calendars
{
    /// <summary>Tra il testo iCalendar di una serie e quello che mostra e modifica DockPost.</summary>
    internal static class EventCodec
    {
        public const string ResponseProperty = "X-DOCKPOST-RESPONSE";
        public const string InviteesProperty = "X-DOCKPOST-INVITEES";
        public const string MeetingProperty = "X-DOCKPOST-MEETING";
        public const string BusyProperty = "X-MICROSOFT-CDO-BUSYSTATUS";
        /// <summary>Quante volte al massimo si mostra una serie in un periodo.</summary>
        private const int MaxOccurrences = 2000;
        private static readonly EvaluationOptions Limits = new() { MaxUnmatchedIncrementsLimit = 2000 };

        public static Ical.Net.Calendar Parse(string text)
        {
            var calendar = Ical.Net.Calendar.Load(text);
            if (calendar == null || calendar.Events.Count == 0 || calendar.Events.All(e => e.Start == null))
                throw new CalendarFileException(CalendarFileProblem.Empty);
            return calendar;
        }

        public static string Write(Ical.Net.Calendar calendar) =>
            string.Join("\r\n", (new CalendarSerializer().SerializeToString(calendar) ?? "").Replace("\r\n ", "").Replace("\r\n\t", "").Split("\r\n"));

        /// <summary>L'evento principale della serie; con le sole eccezioni (invito a una volta sola), la prima.</summary>
        public static CalendarEvent Master(Ical.Net.Calendar calendar) =>
            calendar.Events.FirstOrDefault(e => e.RecurrenceIdentifier == null) ?? calendar.Events.First();

        public static bool IsRecurring(Ical.Net.Calendar calendar)
        {
            var m = Master(calendar);
            return m.RecurrenceRule != null || m.RecurrenceDates.GetAllDates().Any();
        }

        // ---- Ore -----------------------------------------------------------------------------------------

        /// <summary>L'ora nel fuso mostrato; una data (giornata intera) resta la stessa data ovunque.</summary>
        public static DateTime ToLocal(CalDateTime c, TimeZoneInfo zone)
        {
            if (!c.HasTime || c.IsFloating) return DateTime.SpecifyKind(c.Value, DateTimeKind.Unspecified);
            return DateTime.SpecifyKind(TimeZoneInfo.ConvertTimeFromUtc(c.AsUtc, zone), DateTimeKind.Unspecified);
        }

        public static DateTime ToUtc(DateTime local, TimeZoneInfo zone)
        {
            local = DateTime.SpecifyKind(local, DateTimeKind.Unspecified);
            // l'ora che non esiste, la notte in cui comincia l'ora legale
            if (zone.IsInvalidTime(local)) local = local.AddHours(1);
            return TimeZoneInfo.ConvertTimeToUtc(local, zone);
        }

        private static CalDateTime Date(DateTime d) => new(DateOnly.FromDateTime(d));

        /// <summary>L'ora locale scritta nel fuso dell'evento (o in quello del computer).</summary>
        private static CalDateTime Timed(DateTime local, TimeZoneInfo zone, CalDateTime? like)
        {
            if (like is { HasTime: true, IsFloating: true }) return new CalDateTime(local, true);
            var tz = like is { HasTime: true, TzId: { } id } ? id : IcsText.IanaId(zone);
            var utc = new CalDateTime(ToUtc(local, zone), "UTC", true);
            return tz == "UTC" ? utc : utc.ToTimeZone(tz);
        }

        /// <summary>Riconosce una volta di una serie, sempre uguale in qualsiasi fuso.</summary>
        public static string KeyOf(CalDateTime c) => !c.HasTime ? c.Value.ToString("yyyyMMdd", CultureInfo.InvariantCulture)
            : c.IsFloating ? c.Value.ToString("yyyyMMdd'T'HHmmss", CultureInfo.InvariantCulture)
            : c.AsUtc.ToString("yyyyMMdd'T'HHmmss'Z'", CultureInfo.InvariantCulture);

        public static CalDateTime FromKey(string key, CalDateTime master)
        {
            var c = CultureInfo.InvariantCulture;
            if (key.Length == 8) return Date(DateTime.ParseExact(key, "yyyyMMdd", c));
            var value = DateTime.ParseExact(key[..15], "yyyyMMdd'T'HHmmss", c);
            if (!key.EndsWith('Z')) return new CalDateTime(value, true);
            var utc = new CalDateTime(DateTime.SpecifyKind(value, DateTimeKind.Utc), "UTC", true);
            return master is { HasTime: true, IsFloating: false, IsUtc: false, TzId: { } tz } ? utc.ToTimeZone(tz) : utc;
        }

        internal static CalDateTime EndOf(CalendarEvent e)
        {
            var start = e.Start!;
            if (e.DtEnd is { } end) return end.LessThan(start) ? start : end;
            if (e.Duration is { } d) return start.Add(d);
            return start.HasTime ? start : start.AddDays(1);
        }

        // ---- Lettura -------------------------------------------------------------------------------------

        public static IEnumerable<EventItem> Items(string calendarId, string uid, Ical.Net.Calendar calendar, DateTime from, DateTime to, TimeZoneInfo zone)
        {
            bool Inside(EventItem i) => i.Start < to && (i.End > from || i.Start == i.End && i.Start >= from);
            if (!IsRecurring(calendar))
            {
                // di solito un evento solo; un invito può portare soltanto alcune volte di una serie
                foreach (var e in calendar.Events.Where(e => e.Start != null))
                    if (Item(calendarId, uid, e, e.Start!, EndOf(e), false, zone) is var single && Inside(single)) yield return single;
                yield break;
            }
            var found = new List<EventItem>();
            var last = ToUtc(to, zone).AddDays(1);
            try
            {
                int n = 0;
                foreach (var o in calendar.GetOccurrences(new CalDateTime(ToUtc(from, zone).AddDays(-1), "UTC", true), Limits))
                {
                    if (o.Period.StartTime.AsUtc >= last || ++n > MaxOccurrences) break;
                    if (o.Source is not CalendarEvent e) continue;
                    var end = o.Period.EffectiveEndTime ?? (o.Period.StartTime.HasTime ? o.Period.StartTime : o.Period.StartTime.AddDays(1));
                    var item = Item(calendarId, uid, e, o.Period.StartTime, end, true, zone);
                    if (Inside(item)) found.Add(item);
                }
            }
            catch (EvaluationLimitExceededException)
            {
                // una ripetizione che non arriva mai (il 30 febbraio): si vede la prima volta
                var m = Master(calendar);
                var first = Item(calendarId, uid, m, m.Start!, EndOf(m), true, zone);
                if (found.Count == 0 && Inside(first)) found.Add(first);
            }
            foreach (var item in found) yield return item;
        }

        private static EventItem Item(string calendarId, string uid, CalendarEvent e, CalDateTime start, CalDateTime end, bool recurring, TimeZoneInfo zone)
        {
            var from = ToLocal(start, zone);
            var to = ToLocal(end, zone);
            if (to < from) to = from;
            if (!start.HasTime && to <= from) to = from.AddDays(1);
            return new EventItem(calendarId, uid, KeyOf(e.RecurrenceIdentifier?.StartTime ?? start), OneLine(e.Summary), OneLine(e.Location), from, to,
                !start.HasTime, recurring || e.RecurrenceIdentifier != null, ShowAsOf(e), ResponseOf(e), ReminderOf(e), Address(e.Organizer?.Value))
            { Invitees = int.TryParse(Text(e, InviteesProperty), NumberStyles.None, CultureInfo.InvariantCulture, out int n) ? n : 0 };
        }

        internal static string OneLine(string? text) => (text ?? "").ReplaceLineEndings(" ").Trim();

        internal static string? Address(Uri? uri)
        {
            if (uri == null) return null;
            var text = uri.IsAbsoluteUri && uri.Scheme == "mailto" ? Uri.UnescapeDataString(uri.OriginalString["mailto:".Length..]) : uri.OriginalString;
            text = text.Trim();
            return text.Contains('@') ? text.ToLowerInvariant() : null;
        }

        private static string? Text(CalendarEvent e, string property) => e.Properties.FirstOrDefault(p => string.Equals(p.Name, property, StringComparison.OrdinalIgnoreCase))?.Value?.ToString();

        public static void SetProperty(CalendarEvent e, string property, string? value)
        {
            // si cambia la proprietà che c'è già: toglierla e rimetterla nello stesso oggetto la farebbe perdere a Ical.Net
            var known = e.Properties.Where(p => string.Equals(p.Name, property, StringComparison.OrdinalIgnoreCase)).ToList();
            if (value == null) foreach (var old in known) e.Properties.Remove(old);
            else if (known.Count > 0) known[0].Value = value;
            else e.Properties.Add(new CalendarProperty(property, value));
        }

        internal static ShowAs ShowAsOf(CalendarEvent e) => Text(e, BusyProperty)?.ToUpperInvariant() switch
        {
            "FREE" => ShowAs.Free,
            "TENTATIVE" => ShowAs.Tentative,
            "OOF" => ShowAs.Away,
            "BUSY" => ShowAs.Busy,
            _ => string.Equals(e.Transparency, "TRANSPARENT", StringComparison.OrdinalIgnoreCase) ? ShowAs.Free : ShowAs.Busy,
        };

        private static InviteResponse ResponseOf(CalendarEvent e) => Enum.TryParse<InviteResponse>(Text(e, ResponseProperty), true, out var r) ? r : InviteResponse.None;

        internal static int? ReminderOf(CalendarEvent e)
        {
            foreach (var alarm in e.Alarms)
            {
                if (alarm.Trigger is not { IsRelative: true, Duration: { } d } || string.Equals(alarm.Trigger.Related, "END", StringComparison.OrdinalIgnoreCase)) continue;
                var minutes = -d.ToTimeSpanUnspecified().TotalMinutes;
                if (minutes is >= 0 and <= MaxReminderMinutes) return (int)minutes;
            }
            return null;
        }

        public const int MaxReminderMinutes = 14 * 24 * 60;

        public static RepeatRule RuleOf(CalendarEvent e, TimeZoneInfo zone)
        {
            if (e.RecurrenceRule is not { } r)
                return e.RecurrenceDates.GetAllDates().Any() ? new RepeatRule(RepeatKind.Other, Array.Empty<DayOfWeek>()) : RepeatRule.None;
            var start = e.Start!;
            DateTime? until = r.Until is { } u ? (u.HasTime && !u.IsFloating && !start.IsFloating && start.HasTime && start.TzId is { } tz ? u.ToTimeZone(tz).Value.Date : u.Value.Date) : null;
            RepeatRule Rule(RepeatKind kind, params DayOfWeek[] days) => new(kind, days, until, r.Count);
            bool simple = r.Interval <= 1 && r.ByYearDay.Count == 0 && r.ByWeekNo.Count == 0 && r.ByHour.Count == 0 && r.ByMinute.Count == 0 && r.BySecond.Count == 0;
            var days = r.ByDay.Where(d => d.Offset is null or 0 or int.MinValue).Select(d => d.DayOfWeek).ToArray();
            bool plainDays = days.Length == r.ByDay.Count && r.BySetPosition.Count == 0;
            bool workweek = plainDays && days.Length == 5 && RepeatRule.Workweek.All(days.Contains);
            // il 31 (o il 29 febbraio) si scrive "l'ultimo tra 28, 29, 30, 31"
            bool ownMonthDay = r.ByMonthDay.Count == 0 || r.ByMonthDay.Count == 1 && r.ByMonthDay[0] == start.Day && r.BySetPosition.Count == 0
                               || r.BySetPosition is [-1] && r.ByMonthDay.Max() == start.Day && r.ByMonthDay.Min() == 28;
            if (simple)
                switch (r.Frequency)
                {
                    case FrequencyType.Daily when r.ByMonth.Count == 0 && r.ByMonthDay.Count == 0 && r.ByDay.Count == 0: return Rule(RepeatKind.Daily);
                    case FrequencyType.Daily or FrequencyType.Weekly when r.ByMonth.Count == 0 && r.ByMonthDay.Count == 0 && workweek: return Rule(RepeatKind.Workdays);
                    case FrequencyType.Weekly when r.ByMonth.Count == 0 && r.ByMonthDay.Count == 0 && plainDays:
                        return Rule(RepeatKind.Weekly, days.Length == 0 ? new[] { start.DayOfWeek } : days);
                    case FrequencyType.Monthly when r.ByMonth.Count == 0 && r.ByDay.Count == 0 && ownMonthDay: return Rule(RepeatKind.Monthly);
                    case FrequencyType.Yearly when r.ByDay.Count == 0 && (r.ByMonth.Count == 0 || r.ByMonth.Count == 1 && r.ByMonth[0] == start.Month) && ownMonthDay: return Rule(RepeatKind.Yearly);
                }
            return Rule(RepeatKind.Other);
        }

        /// <summary>I campi di una volta (o della serie, con la data di quella volta).</summary>
        public static EventEdit Edit(string calendarId, Ical.Net.Calendar calendar, EventItem item, bool wholeSeries, TimeZoneInfo zone)
        {
            var master = Master(calendar);
            var e = wholeSeries ? master : Find(calendar, item.Key) ?? master;
            bool allDay = !e.Start!.HasTime;
            DateTime start = item.Start, end = item.End;
            if (wholeSeries && item.Recurring)
            {
                // una volta spostata a mano non deve spostare tutta la serie: si parte dall'ora prevista
                var planned = FromKey(item.Key, master.Start!);
                start = ToLocal(planned, zone);
                end = start + (EndOf(master).Value - master.Start!.Value);
            }
            var rule = RuleOf(master, zone);
            return new EventEdit
            {
                CalendarId = calendarId, Title = OneLine(e.Summary), Location = OneLine(e.Location), Notes = e.Description ?? "",
                Start = start, End = end, AllDay = allDay, ShowAs = ShowAsOf(e), ReminderMinutes = ReminderOf(e),
                Repeat = rule, OriginalRepeat = rule, OriginalStart = start, OriginalAllDay = allDay,
                Organizer = Address(e.Organizer?.Value), Response = ResponseOf(e),
                OnlineMeeting = Text(master, MeetingProperty) != null,
                HasExceptions = calendar.Events.Count > 1 || master.ExceptionDates.GetAllDates().Any(),
            };
        }

        public static CalendarEvent? Find(Ical.Net.Calendar calendar, string key) =>
            calendar.Events.FirstOrDefault(e => e.RecurrenceIdentifier is { } r && KeyOf(r.StartTime) == key);

        // ---- Scrittura -----------------------------------------------------------------------------------

        public static Ical.Net.Calendar Create(string uid, EventEdit edit, TimeZoneInfo zone)
        {
            var calendar = new Ical.Net.Calendar { ProductId = "-//DockStudio//DockPost//IT" };
            var e = new CalendarEvent { Uid = uid, Created = Now() };
            calendar.Events.Add(e);
            var (start, end) = FirstMatch(edit.Repeat, edit.Start, edit.End);
            Times(e, start, end, edit.AllDay, zone, null);
            Fields(e, edit);
            e.RecurrenceRule = Rule(edit.Repeat, e.Start!);
            return calendar;
        }

        /// <summary>Una serie "ogni lunedì" creata di mercoledì comincia dal primo lunedì.</summary>
        private static (DateTime Start, DateTime End) FirstMatch(RepeatRule rule, DateTime start, DateTime end)
        {
            var days = rule.Kind == RepeatKind.Workdays ? RepeatRule.Workweek : rule.Kind == RepeatKind.Weekly && rule.Days.Count > 0 ? rule.Days : null;
            for (int i = 0; days != null && i < 7 && !days.Contains(start.DayOfWeek); i++) { start = start.AddDays(1); end = end.AddDays(1); }
            return (start, end);
        }

        /// <summary>Cambia un appuntamento singolo o tutta la serie.</summary>
        public static void ApplyAll(Ical.Net.Calendar calendar, EventEdit edit, TimeZoneInfo zone)
        {
            var master = Master(calendar);
            bool newRule = !edit.Repeat.Same(edit.OriginalRepeat);
            if (!IsRecurring(calendar) || edit.Repeat.Kind == RepeatKind.None || edit.AllDay != edit.OriginalAllDay)
            {
                bool wasSeries = IsRecurring(calendar);
                var (start, end) = (edit.Start, edit.End);
                if (wasSeries && edit.Repeat.Kind != RepeatKind.None)
                {
                    // da orario a giornata intera (o viceversa): la serie comincia lo stesso giorno di prima
                    var days = ToLocal(master.Start!, zone).Date - edit.OriginalStart.Date;
                    (start, end) = (start + days, end + days);
                }
                (start, end) = FirstMatch(edit.Repeat, start, end);
                Times(master, start, end, edit.AllDay, zone, edit.AllDay == edit.OriginalAllDay ? master.Start : null);
                if (wasSeries) DropExceptions(calendar);
                if (newRule || wasSeries && edit.Repeat.Kind != RepeatKind.Other) master.RecurrenceRule = Rule(edit.Repeat, master.Start!);
                if (edit.Repeat.Kind == RepeatKind.None) master.RecurrenceDates.Clear();
            }
            else
            {
                Shift(calendar, edit, edit.Start - edit.OriginalStart, edit.End - edit.Start);
                if (newRule)
                {
                    DropExceptions(calendar);
                    var length = EndOf(master).Value - master.Start!.Value;
                    var (first, _) = FirstMatch(edit.Repeat, master.Start!.Value, master.Start!.Value);
                    SetWall(master, first, length);
                    master.RecurrenceRule = Rule(edit.Repeat, master.Start!);
                }
            }
            Fields(master, edit);
        }

        /// <summary>Sposta tutta la serie: anche i giorni della settimana, la fine, le volte tolte e quelle cambiate.</summary>
        private static void Shift(Ical.Net.Calendar calendar, EventEdit edit, TimeSpan delta, TimeSpan length)
        {
            var master = Master(calendar);
            int days = (edit.Start.Date - edit.OriginalStart.Date).Days;
            // "ogni giorno lavorativo" e le regole di altri programmi cambiano ora, non giorno
            if (edit.OriginalRepeat.Kind is RepeatKind.Workdays or RepeatKind.Other)
            {
                delta -= TimeSpan.FromDays(days);
                days = 0;
            }
            SetWall(master, master.Start!.Value + delta, length);
            if (delta == TimeSpan.Zero) return;
            var removed = master.ExceptionDates.GetAllDates().ToList();
            master.ExceptionDates.Clear();
            foreach (var d in removed) master.ExceptionDates.Add(Wall(d, d.Value + delta));
            foreach (var e in calendar.Events.Where(e => e.RecurrenceIdentifier != null))
                e.RecurrenceIdentifier = new RecurrenceIdentifier(Wall(e.RecurrenceIdentifier!.StartTime, e.RecurrenceIdentifier.StartTime.Value + delta), e.RecurrenceIdentifier.Range);
            if (master.RecurrenceRule is not { } rule || edit.OriginalRepeat.Kind == RepeatKind.Other) return;
            if (days != 0)
            {
                var current = edit.OriginalRepeat with { Days = edit.OriginalRepeat.Days.Select(d => (DayOfWeek)((((int)d + days) % 7 + 7) % 7)).ToArray(), Until = edit.OriginalRepeat.Until?.AddDays(days) };
                master.RecurrenceRule = Rule(current, master.Start!);
            }
            else if (rule.Until is { HasTime: true }) master.RecurrenceRule = Rule(edit.OriginalRepeat, master.Start!);
        }

        /// <summary>La stessa ora scritta, nello stesso fuso: 9:00 resta 9:00 anche con l'ora legale.</summary>
        private static CalDateTime Wall(CalDateTime like, DateTime value) => !like.HasTime ? Date(value)
            : like.IsFloating ? new CalDateTime(DateTime.SpecifyKind(value, DateTimeKind.Unspecified), true)
            : new CalDateTime(DateTime.SpecifyKind(value, like.IsUtc ? DateTimeKind.Utc : DateTimeKind.Unspecified), like.TzId, true);

        private static void SetWall(CalendarEvent e, DateTime start, TimeSpan length)
        {
            var from = Wall(e.Start!, start);
            ClearDuration(e);
            e.Start = from;
            e.DtEnd = Wall(from, start + length);
        }

        /// <summary>Via la durata: la fine si scrive sempre come ora. DTEND non va azzerata prima di cambiarla, Ical.Net la perderebbe.</summary>
        private static void ClearDuration(CalendarEvent e)
        {
            if (e.Duration != null) e.Duration = null;
        }

        private static void DropExceptions(Ical.Net.Calendar calendar)
        {
            Master(calendar).ExceptionDates.Clear();
            foreach (var e in calendar.Events.Where(e => e.RecurrenceIdentifier != null).ToList()) calendar.Events.Remove(e);
        }

        /// <summary>Cambia solo una volta della serie.</summary>
        public static void ApplyOne(Ical.Net.Calendar calendar, string key, EventEdit edit, TimeZoneInfo zone)
        {
            var master = Master(calendar);
            var e = Find(calendar, key);
            if (e == null)
            {
                // rileggendo il testo: Copy di Ical.Net condivide pezzi con l'originale e perde la fine quando la si cambia
                var copy = Parse(Write(calendar));
                e = Master(copy);
                copy.Events.Remove(e);
                e.RecurrenceRule = null;
                e.ExceptionDates.Clear();
                e.RecurrenceDates.Clear();
                e.RecurrenceIdentifier = new RecurrenceIdentifier(FromKey(key, master.Start!), null);
                calendar.Events.Add(e);
            }
            Times(e, edit.Start, edit.End, edit.AllDay, zone, edit.AllDay == edit.OriginalAllDay ? master.Start : null);
            Fields(e, edit);
        }

        public static void RemoveOne(Ical.Net.Calendar calendar, string key)
        {
            var master = Master(calendar);
            if (Find(calendar, key) is { } e) calendar.Events.Remove(e);
            master.ExceptionDates.Add(FromKey(key, master.Start!));
            Touch(master);
        }

        private static void Times(CalendarEvent e, DateTime start, DateTime end, bool allDay, TimeZoneInfo zone, CalDateTime? like)
        {
            ClearDuration(e);
            if (allDay)
            {
                e.Start = Date(start);
                e.DtEnd = Date(end.Date > start.Date ? end : start.AddDays(1));
            }
            else
            {
                e.Start = Timed(start, zone, like);
                e.DtEnd = Timed(end < start ? start : end, zone, like);
            }
        }

        private static CalDateTime Now() => new(DateTime.UtcNow.AddTicks(-(DateTime.UtcNow.Ticks % TimeSpan.TicksPerSecond)), "UTC", true);

        private static void Touch(CalendarEvent e)
        {
            e.DtStamp = Now();
            e.LastModified = Now();
        }

        private static void Fields(CalendarEvent e, EventEdit edit)
        {
            e.Summary = edit.Title.Trim();
            e.Location = edit.Location.Trim().Length > 0 ? edit.Location.Trim() : null;
            e.Description = edit.Notes.Trim().Length > 0 ? edit.Notes : null;
            e.Transparency = edit.ShowAs == ShowAs.Free ? "TRANSPARENT" : "OPAQUE";
            SetProperty(e, BusyProperty, edit.ShowAs switch { ShowAs.Free => "FREE", ShowAs.Tentative => "TENTATIVE", ShowAs.Away => "OOF", _ => "BUSY" });
            SetReminder(e, edit.ReminderMinutes);
            // il numero di versione di un invito lo decide chi organizza: qui cresce solo negli appuntamenti propri
            if (edit.Organizer == null) e.Sequence++;
            Touch(e);
        }

        public static void SetReminder(CalendarEvent e, int? minutes)
        {
            if (minutes == ReminderOf(e)) return;
            e.Alarms.Clear();
            if (minutes is { } m) e.Alarms.Add(new Alarm { Action = "DISPLAY", Description = OneLine(e.Summary), Trigger = new Trigger(m == 0 ? Duration.FromMinutes(0) : Duration.FromMinutes(-m)) });
        }

        private static RecurrenceRule? Rule(RepeatRule rule, CalDateTime start)
        {
            if (rule.Kind is RepeatKind.None or RepeatKind.Other) return null;
            var r = new RecurrenceRule(rule.Kind switch
            {
                RepeatKind.Daily => FrequencyType.Daily,
                RepeatKind.Monthly => FrequencyType.Monthly,
                RepeatKind.Yearly => FrequencyType.Yearly,
                _ => FrequencyType.Weekly,
            }, 1);
            if (rule.Kind == RepeatKind.Workdays) r.ByDay = RepeatRule.Workweek.Select(d => new WeekDay(d)).ToList();
            if (rule.Kind == RepeatKind.Weekly) r.ByDay = (rule.Days.Count == 0 ? new[] { start.DayOfWeek } : rule.Days).Distinct().Select(d => new WeekDay(d)).ToList();
            bool leap = rule.Kind == RepeatKind.Yearly && start.Month == 2 && start.Day == 29;
            if (rule.Kind == RepeatKind.Monthly && start.Day > 28 || leap)
            {
                // il 31 nei mesi più corti è l'ultimo giorno, non un mese saltato
                r.ByMonthDay = Enumerable.Range(28, start.Day - 27).ToList();
                r.BySetPosition = new List<int> { -1 };
                if (leap) r.ByMonth = new List<int> { 2 };
            }
            if (rule.Until is { } until)
                r.Until = !start.HasTime ? Date(until)
                    : start.IsFloating ? new CalDateTime(until.Date.AddDays(1).AddSeconds(-1), true)
                    : new CalDateTime(new CalDateTime(until.Date.AddDays(1).AddSeconds(-1), start.TzId, true).AsUtc, "UTC", true);
            else if (rule.Count is > 0) r.Count = rule.Count;
            return r;
        }
    }
}
