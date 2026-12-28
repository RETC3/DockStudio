using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Ical.Net.CalendarComponents;
using MimeKit;

namespace DockPost.Engine.Calendars
{
    public sealed record Invitee(string Address, string Name);

    /// <summary>
    /// L'invito (o il file .ics) dentro una mail. È contenuto di sconosciuti: si legge e si mostra, non cambia niente
    /// da solo; gli allarmi che porta si ignorano.
    /// </summary>
    public sealed class Invitation
    {
        internal IcsText.Series Series { get; }
        internal Ical.Net.Calendar Calendar { get; }
        private readonly TimeZoneInfo _zone;

        private Invitation(string text, IcsText.File file, TimeZoneInfo zone)
        {
            Text = text;
            Series = file.Series[0];
            Several = file.Series.Count > 1;
            _zone = zone;
            Calendar = EventCodec.Parse(Series.Text);
            Method = file.Method ?? "PUBLISH";
            var e = EventCodec.Master(Calendar);
            var start = EventCodec.ToLocal(e.Start!, zone);
            Item = EventCodec.Items("", Series.Uid, Single(e), start.AddDays(-1), start.AddDays(2), zone).First();
            Repeat = EventCodec.RuleOf(e, zone);
            Organizer = EventCodec.Address(e.Organizer?.Value) is { } o ? new Invitee(o, EventCodec.OneLine(e.Organizer!.CommonName)) : null;
            Invitees = e.Attendees.Where(a => !string.Equals(a.Type, "RESOURCE", StringComparison.OrdinalIgnoreCase) && !string.Equals(a.Type, "ROOM", StringComparison.OrdinalIgnoreCase))
                .Select(a => (Address: EventCodec.Address(a.Value), a.CommonName)).Where(a => a.Address != null)
                .Select(a => new Invitee(a.Address!, EventCodec.OneLine(a.CommonName))).DistinctBy(a => a.Address).ToList();
            Sequence = e.Sequence;
            Stamp = e.DtStamp is { } s ? s.AsUtc : DateTime.MinValue;
            Keys = Calendar.Events.All(x => x.RecurrenceIdentifier != null) ? Calendar.Events.Select(x => EventCodec.KeyOf(x.RecurrenceIdentifier!.StartTime)).ToList() : null;
        }

        /// <summary>Il testo del file, per importarlo.</summary>
        public string Text { get; }
        /// <summary>REQUEST, CANCEL, PUBLISH, REPLY, COUNTER...</summary>
        public string Method { get; }
        /// <summary>Il file ha più appuntamenti diversi: non è un invito, si importa.</summary>
        public bool Several { get; }
        public string Uid => Series.Uid;
        /// <summary>L'appuntamento (la prima volta, se si ripete).</summary>
        public EventItem Item { get; }
        public RepeatRule Repeat { get; }
        public Invitee? Organizer { get; }
        public IReadOnlyList<Invitee> Invitees { get; }
        public int Sequence { get; }
        public DateTime Stamp { get; }
        public bool UnknownZone => Series.UnknownZone;
        /// <summary>Le sole volte di una serie di cui parla l'invito; null se parla di tutto l'appuntamento.</summary>
        public IReadOnlyList<string>? Keys { get; }

        public bool IsRequest => Method == "REQUEST" && Organizer != null && !Several;
        public bool IsCancel => Method == "CANCEL" && !Several;

        /// <summary>L'invitato che corrisponde a uno di questi indirizzi, o null (invito inoltrato, lista).</summary>
        public Invitee? Match(params string?[] addresses) =>
            Invitees.FirstOrDefault(i => addresses.Any(a => a != null && string.Equals(a.Trim(), i.Address, StringComparison.OrdinalIgnoreCase)));

        private static Ical.Net.Calendar Single(CalendarEvent e)
        {
            var copy = new Ical.Net.Calendar();
            var one = e.Copy<CalendarEvent>()!;
            one.RecurrenceRule = null;
            one.RecurrenceDates.Clear();
            copy.Events.Add(one);
            return copy;
        }

        /// <summary>L'invito di un messaggio, o null se non c'è (o non si legge).</summary>
        public static Invitation? Find(MimeMessage message, TimeZoneInfo? zone = null)
        {
            Invitation? found = null;
            foreach (var part in message.BodyParts.OfType<MimePart>())
            {
                bool calendar = part.ContentType.IsMimeType("text", "calendar");
                if (!calendar && !part.ContentType.IsMimeType("application", "ics") && part.FileName?.EndsWith(".ics", StringComparison.OrdinalIgnoreCase) != true) continue;
                if (part.Content?.Stream is not { } stream || stream.CanSeek && stream.Length > IcsText.MaxBytes * 3L / 2) continue;
                try
                {
                    if (Read(TextOf(part), zone) is not { } invitation) continue;
                    if (invitation.Method != "PUBLISH") return invitation;
                    found ??= invitation;
                }
                catch (Exception) { /* illeggibile: resta un allegato come gli altri */ }
            }
            return found;
        }

        internal static Invitation? Read(string text, TimeZoneInfo? zone)
        {
            var file = IcsText.Read(text, zone ?? TimeZoneInfo.Local);
            return new Invitation(text, file, zone ?? TimeZoneInfo.Local);
        }

        private static string TextOf(MimePart part)
        {
            if (part is TextPart { ContentType.Charset: { Length: > 0 } } text) return text.Text;
            using var ms = new MemoryStream();
            part.Content!.DecodeTo(ms);
            return Encoding.UTF8.GetString(ms.ToArray());
        }

        /// <summary>
        /// La risposta per l'organizzatore: il testo da leggere e la parte per il suo calendario, con lo stesso
        /// appuntamento e la stessa versione dell'invito, e solo l'invitato che risponde.
        /// </summary>
        public MimeMessage Reply(Account account, InviteResponse response, string subject, string body, string? inReplyTo = null)
        {
            if (Organizer == null || Match(account.Email, account.UserName) is not { } me || response == InviteResponse.None) throw new InvalidOperationException("reply");
            var message = new MimeMessage();
            message.From.Add(new MailboxAddress(account.DisplayName, account.Email));
            message.To.Add(new MailboxAddress(Organizer.Name, Organizer.Address));
            message.Subject = subject;
            message.Date = DateTimeOffset.Now;
            message.MessageId = MimeKit.Utils.MimeUtils.GenerateMessageId(account.Email.Split('@').Last());
            if (!string.IsNullOrEmpty(inReplyTo)) message.InReplyTo = inReplyTo;
            var calendar = new TextPart("calendar") { ContentTransferEncoding = ContentEncoding.Base64 };
            calendar.SetText(Encoding.UTF8, ReplyText(me, account.DisplayName, response));
            calendar.ContentType.Parameters.Add("method", "REPLY");
            var plain = new TextPart("plain");
            plain.SetText(Encoding.UTF8, body);
            message.Body = new MultipartAlternative { plain, calendar };
            return message;
        }

        internal string ReplyText(Invitee me, string name, InviteResponse response)
        {
            var status = response switch { InviteResponse.Accepted => "ACCEPTED", InviteResponse.Tentative => "TENTATIVE", _ => "DECLINED" };
            var cn = (me.Name.Length > 0 ? me.Name : name).Replace("\"", "").ReplaceLineEndings(" ").Trim();
            var body = new StringBuilder();
            var zones = new HashSet<string>();
            var inside = false;
            bool only = Keys != null;
            foreach (var block in Series.Text.Split("BEGIN:VEVENT").Skip(1))
            {
                var lines = block.Split("\r\n");
                bool instance = lines.Any(l => IcsText.Value(l, "RECURRENCE-ID") != null);
                if (instance != only) continue;
                body.Append("BEGIN:VEVENT\r\n");
                inside = true;
                int depth = 0;
                foreach (var line in lines)
                {
                    if (line.StartsWith("BEGIN:", StringComparison.OrdinalIgnoreCase)) depth++;
                    if (depth == 0 && new[] { "UID", "SEQUENCE", "RECURRENCE-ID", "DTSTART", "DTEND", "DURATION", "SUMMARY", "ORGANIZER" }.Any(p => IcsText.Value(line, p) != null))
                    {
                        body.Append(line).Append("\r\n");
                        int at = line.IndexOf(";TZID=", StringComparison.Ordinal);
                        if (at > 0) zones.Add(line[(at + 6)..].Split(':', ';')[0]);
                    }
                    if (line.StartsWith("END:", StringComparison.OrdinalIgnoreCase)) depth--;
                }
                body.Append("DTSTAMP:").Append(DateTime.UtcNow.ToString("yyyyMMdd'T'HHmmss'Z'", System.Globalization.CultureInfo.InvariantCulture)).Append("\r\n");
                body.Append("ATTENDEE;PARTSTAT=").Append(status).Append(cn.Length > 0 ? $";CN=\"{cn}\"" : "").Append(":mailto:").Append(me.Address).Append("\r\nEND:VEVENT\r\n");
            }
            if (!inside) throw new InvalidOperationException("reply");
            var head = new StringBuilder("BEGIN:VCALENDAR\r\nPRODID:-//DockStudio//DockPost//IT\r\nVERSION:2.0\r\nMETHOD:REPLY\r\n");
            foreach (var id in zones)
                if (TimeZoneInfo.TryFindSystemTimeZoneById(id, out var zone)) head.Append(CalendarStore.ZoneBlock(id, zone));
            return IcsText.Fold(head.Append(body).Append("END:VCALENDAR\r\n").ToString());
        }
    }

    public enum InviteStatus
    {
        /// <summary>Non è nel calendario.</summary>
        New,
        /// <summary>È già nel calendario così com'è, con la risposta data.</summary>
        Answered,
        /// <summary>È nel calendario, ma questo invito lo cambia: serve una nuova risposta.</summary>
        Updated,
        /// <summary>Nel calendario c'è già una versione più recente.</summary>
        Outdated,
        /// <summary>Stesso appuntamento, ma mandato da un altro organizzatore: non si tocca.</summary>
        Stranger,
    }

    /// <summary><paramref name="Known"/>: com'è adesso nel calendario.</summary>
    public sealed record InviteState(InviteStatus Status, EventItem? Known)
    {
        public InviteResponse Response => Known?.Response ?? InviteResponse.None;
    }

    public sealed partial class CalendarStore
    {
        private const string StampProperty = "X-DOCKPOST-STAMP";

        private (string CalendarId, string Ics)? FindSeries(Microsoft.Data.Sqlite.SqliteConnection c, string uid, string? organizer, bool onlyLocal = false)
        {
            var found = new List<(string, string)>();
            using var cmd = Command(c, "SELECT calendar_id, ics FROM events WHERE uid = $u", ("$u", uid));
            using var r = cmd.ExecuteReader();
            while (r.Read()) found.Add((r.GetString(0), r.GetString(1)));
            if (found.Count == 0) return null;
            // se è anche nel calendario online vale quello
            var online = Calendars().Where(x => x.Online).Select(x => x.Id).ToHashSet();
            if (onlyLocal) found.RemoveAll(f => online.Contains(f.Item1));
            if (found.Count == 0) return null;
            found = found.OrderByDescending(f => online.Contains(f.Item1)).ToList();
            foreach (var f in found)
                if (OrganizerOf(f.Item2) == organizer) return f;
            return found[0];
        }

        private static string? OrganizerOf(string ics) => EventCodec.Address(EventCodec.Master(EventCodec.Parse(ics)).Organizer?.Value);

        /// <summary>Che cosa c'è già nel calendario di questo invito.</summary>
        public InviteState StateOf(Invitation invitation)
        {
            lock (_gate)
            {
                using var c = Open();
                if (FindSeries(c, invitation.Uid, invitation.Organizer?.Address) is not { } stored) return new InviteState(InviteStatus.New, null);
                var calendar = EventCodec.Parse(stored.Ics);
                var master = EventCodec.Master(calendar);
                var key = invitation.Item.Key;
                var e = invitation.Keys != null ? EventCodec.Find(calendar, key) ?? master : master;
                EventItem? known;
                if (invitation.Keys != null)
                    known = EventCodec.Items(stored.CalendarId, invitation.Uid, calendar, invitation.Item.Start.AddDays(-366), invitation.Item.Start.AddDays(366), Zone).FirstOrDefault(i => i.Key == key);
                else
                {
                    var start = EventCodec.ToLocal(e.Start!, Zone);
                    known = EventCodec.Items(stored.CalendarId, invitation.Uid, calendar, start.AddDays(-1), start.AddDays(400), Zone).FirstOrDefault();
                }
                if (EventCodec.Address(master.Organizer?.Value) != invitation.Organizer?.Address) return new InviteState(InviteStatus.Stranger, known);
                // una volta della serie già tolta dal calendario
                if (known == null) return new InviteState(InviteStatus.New, null);
                var stamp = DateTime.TryParse(e.Properties.FirstOrDefault(p => p.Name == StampProperty)?.Value?.ToString(), System.Globalization.CultureInfo.InvariantCulture,
                    System.Globalization.DateTimeStyles.RoundtripKind, out var s) ? s.ToUniversalTime() : DateTime.MinValue;
                if (IsOnline(c, stored.CalendarId))
                {
                    // il calendario online si aggiorna da solo: una mail diversa e più vecchia è superata
                    if (known.Start == invitation.Item.Start && known.End == invitation.Item.End && known.AllDay == invitation.Item.AllDay) return new InviteState(InviteStatus.Answered, known);
                    return new InviteState(invitation.Stamp < stamp ? InviteStatus.Outdated : InviteStatus.Updated, known);
                }
                if (invitation.Sequence < e.Sequence || invitation.Sequence == e.Sequence && invitation.Stamp < stamp) return new InviteState(InviteStatus.Outdated, known);
                bool same = known.Start == invitation.Item.Start && known.End == invitation.Item.End && known.AllDay == invitation.Item.AllDay && known.Location == invitation.Item.Location
                            && known.Title == invitation.Item.Title && (invitation.Keys != null || EventCodec.RuleOf(master, Zone).Same(invitation.Repeat));
                return new InviteState(same ? InviteStatus.Answered : InviteStatus.Updated, known);
            }
        }

        /// <summary>
        /// Mette nel calendario la risposta a un invito: Accetta e Forse lo aggiungono (o lo aggiornano), Rifiuta lo
        /// toglie. Il promemoria è quello dell'utente, mai quello dell'invito.
        /// </summary>
        public void Answer(Invitation invitation, InviteResponse response, string calendarId, int? reminderMinutes)
        {
            if (response == InviteResponse.Declined) { RemoveInvited(invitation); return; }
            Change((c, step) =>
            {
                // quello online si cambia solo rispondendo online
                var stored = FindSeries(c, invitation.Uid, invitation.Organizer?.Address, onlyLocal: true);
                if (stored is { } other && OrganizerOf(other.Ics) != invitation.Organizer?.Address) throw new InvalidOperationException("organizer");
                var incoming = EventCodec.Parse(invitation.Series.Text);
                var known = stored is { } s ? EventCodec.Parse(s.Ics) : null;
                int? reminder = known != null ? EventCodec.Edit("", known, invitation.Item, false, Zone).ReminderMinutes : reminderMinutes;
                foreach (var e in incoming.Events)
                {
                    EventCodec.SetReminder(e, null);
                    e.Alarms.Clear();
                    EventCodec.SetReminder(e, invitation.Item.AllDay && known == null ? null : reminder);
                    EventCodec.SetProperty(e, EventCodec.ResponseProperty, response.ToString());
                    EventCodec.SetProperty(e, StampProperty, invitation.Stamp.ToString("O", System.Globalization.CultureInfo.InvariantCulture));
                    if (response == InviteResponse.Tentative) EventCodec.SetProperty(e, "X-MICROSOFT-CDO-BUSYSTATUS", "TENTATIVE");
                    else EventCodec.SetProperty(e, "X-MICROSOFT-CDO-BUSYSTATUS", string.Equals(e.Transparency, "TRANSPARENT", StringComparison.OrdinalIgnoreCase) ? "FREE" : "BUSY");
                }
                if (known != null && invitation.Keys is { } keys)
                {
                    // cambia solo alcune volte: il resto della serie resta com'è
                    foreach (var key in keys)
                        if (EventCodec.Find(known, key) is { } old) known.Events.Remove(old);
                    foreach (var e in incoming.Events.ToList()) known.Events.Add(e.Copy<CalendarEvent>()!);
                    incoming = known;
                }
                if (stored is { } at && at.CalendarId != calendarId) Put(c, step, at.CalendarId, invitation.Uid, null);
                Put(c, step, calendarId, invitation.Uid, EventCodec.Write(incoming));
            });
        }

        /// <summary>Toglie dal calendario un appuntamento annullato o rifiutato (o solo le volte di cui parla l'invito).</summary>
        public void RemoveInvited(Invitation invitation) => Change((c, step) =>
        {
            // può essere sia online sia sul computer: si toglie da tutti e due
            foreach (var local in new[] { false, true })
            {
                if (FindSeries(c, invitation.Uid, invitation.Organizer?.Address, local) is not { } stored || OrganizerOf(stored.Ics) != invitation.Organizer?.Address) continue;
                if (local && step.Any(r => r.CalendarId == stored.CalendarId)) continue;
                var calendar = EventCodec.Parse(stored.Ics);
                if (invitation.Keys == null || !EventCodec.IsRecurring(calendar)) { Put(c, step, stored.CalendarId, invitation.Uid, null); continue; }
                foreach (var key in invitation.Keys) EventCodec.RemoveOne(calendar, key);
                Put(c, step, stored.CalendarId, invitation.Uid, EventCodec.Write(calendar));
            }
        });
    }
}
