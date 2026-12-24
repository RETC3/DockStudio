using System;
using System.Collections.Generic;
using System.Linq;

namespace DockPost.Engine.Calendars
{
    /// <summary>Promemoria: quali appuntamenti avvisano adesso, quelli posticipati e quelli già visti.</summary>
    public sealed partial class CalendarStore
    {
        /// <summary>I promemoria persi si mostrano per gli appuntamenti finiti da meno di così.</summary>
        public static readonly TimeSpan MissedFor = TimeSpan.FromHours(24);

        private long StartKey(EventItem item) => Unix(EventCodec.ToUtc(item.Start, Zone));

        /// <summary>Gli appuntamenti di cui avvisare ora, dal più vicino; ignorati e posticipati a più tardi non ci sono.</summary>
        public IReadOnlyList<EventItem> DueReminders(DateTimeOffset now)
        {
            var local = DateTime.SpecifyKind(TimeZoneInfo.ConvertTime(now, Zone).DateTime, DateTimeKind.Unspecified);
            var candidates = Occurrences(local - MissedFor, local.AddMinutes(EventCodec.MaxReminderMinutes + 1))
                .Where(i => i.ReminderMinutes is { } m && i.Start.AddMinutes(-m) <= local && i.End > local - MissedFor && i.Response != InviteResponse.Declined).ToList();
            if (candidates.Count == 0) return candidates;
            var seen = new Dictionary<(string, string, long), long?>();
            lock (_gate)
            {
                using var c = Open();
                using var cmd = Command(c, "SELECT calendar_id, uid, start, snooze FROM reminders");
                using var r = cmd.ExecuteReader();
                while (r.Read()) seen[(r.GetString(0), r.GetString(1), r.GetInt64(2))] = r.IsDBNull(3) ? null : r.GetInt64(3);
            }
            return candidates.Where(i => !seen.TryGetValue((i.CalendarId, i.Uid, StartKey(i)), out var snooze) || snooze is { } until && until <= now.ToUnixTimeSeconds()).ToList();
        }

        public void Dismiss(EventItem item) => Remember(item, null);

        public void Snooze(EventItem item, DateTimeOffset until) => Remember(item, until.ToUnixTimeSeconds());

        private void Remember(EventItem item, long? snooze)
        {
            lock (_gate)
            {
                using var c = Open();
                Run(c, "INSERT INTO reminders (calendar_id, uid, start, snooze) VALUES ($c, $u, $s, $z) ON CONFLICT (calendar_id, uid, start) DO UPDATE SET snooze = $z",
                    ("$c", item.CalendarId), ("$u", item.Uid), ("$s", StartKey(item)), ("$z", snooze));
                Run(c, "DELETE FROM reminders WHERE start < $old", ("$old", Math.Min(StartKey(item), DateTimeOffset.UtcNow.ToUnixTimeSeconds()) - 90 * 86400L));
            }
        }
    }
}
