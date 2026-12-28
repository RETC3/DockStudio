using System;
using System.Collections.Generic;
using System.Linq;

namespace DockPost.Engine.Calendars
{
    /// <summary>Un calendario: nome, colore e se si vede. Con un account è la copia di un calendario Microsoft.</summary>
    public sealed record CalendarInfo(string Id, string Name, string Color, bool Visible)
    {
        /// <summary>L'account a cui appartiene; null per i calendari sul computer.</summary>
        public string? AccountId { get; init; }
        public string? RemoteId { get; init; }
        /// <summary>Si può solo guardare (festività, compleanni).</summary>
        public bool ReadOnly { get; init; }
        /// <summary>Il calendario principale dell'account.</summary>
        public bool IsDefault { get; init; }
        public bool Online => AccountId != null;

        public override string ToString() => Name;
    }

    /// <summary>Come si mostra il tempo di un appuntamento.</summary>
    public enum ShowAs { Busy, Free, Tentative, Away }

    /// <summary>La risposta data a un invito (None: appuntamento proprio; Pending: nel calendario online ma senza risposta).</summary>
    public enum InviteResponse { None, Accepted, Tentative, Declined, Pending }

    /// <summary>Other: una ripetizione scritta da un altro programma (ogni 2 settimane, il secondo martedì...): si conserva com'è.</summary>
    public enum RepeatKind { None, Daily, Workdays, Weekly, Monthly, Yearly, Other }

    /// <summary>Ripetizione: quando finisce la dice <see cref="Until"/> (ultimo giorno compreso) o <see cref="Count"/>; senza, mai.</summary>
    public sealed record RepeatRule(RepeatKind Kind, IReadOnlyList<DayOfWeek> Days, DateTime? Until = null, int? Count = null)
    {
        public static readonly RepeatRule None = new(RepeatKind.None, Array.Empty<DayOfWeek>());

        public static readonly DayOfWeek[] Workweek = { DayOfWeek.Monday, DayOfWeek.Tuesday, DayOfWeek.Wednesday, DayOfWeek.Thursday, DayOfWeek.Friday };

        public bool Same(RepeatRule other) =>
            Kind == other.Kind && Until?.Date == other.Until?.Date && Count == other.Count
            && (Kind != RepeatKind.Weekly || Days.OrderBy(d => d).SequenceEqual(other.Days.OrderBy(d => d)));
    }

    /// <summary>
    /// Un appuntamento in un giorno preciso (una serie ne dà uno per ogni volta). Inizio e fine sono nell'ora del
    /// computer; per la giornata intera sono date, con la fine esclusa. <see cref="Key"/> è l'inizio previsto dalla
    /// serie: resta lo stesso anche quando quella volta è stata spostata.
    /// </summary>
    public sealed record EventItem(string CalendarId, string Uid, string Key, string Title, string Location, DateTime Start, DateTime End,
        bool AllDay, bool Recurring, ShowAs ShowAs, InviteResponse Response, int? ReminderMinutes, string? Organizer)
    {
        public TimeSpan Length => End - Start;

        /// <summary>Quante persone sono invitate a una riunione organizzata da chi usa DockPost (0: nessuna).</summary>
        public int Invitees { get; init; }

        /// <summary>Il nome letto dagli strumenti di accessibilità.</summary>
        public override string ToString() => Title;
    }

    /// <summary>I campi che si possono cambiare in un appuntamento.</summary>
    public sealed class EventEdit
    {
        public string CalendarId { get; set; } = "";
        public string Title { get; set; } = "";
        public string Location { get; set; } = "";
        public string Notes { get; set; } = "";
        public DateTime Start { get; set; }
        /// <summary>Per la giornata intera è il giorno dopo l'ultimo.</summary>
        public DateTime End { get; set; }
        public bool AllDay { get; set; }
        public ShowAs ShowAs { get; set; }
        public int? ReminderMinutes { get; set; }
        public RepeatRule Repeat { get; set; } = RepeatRule.None;

        /// <summary>Chi ha mandato l'invito (null: appuntamento proprio). Orario e titolo li decide lui.</summary>
        public string? Organizer { get; init; }
        public InviteResponse Response { get; init; }

        /// <summary>Riunione online: le note contengono il collegamento e non si cambiano.</summary>
        public bool OnlineMeeting { get; init; }

        /// <summary>Volte cambiate o tolte da questa serie: cambiando la ripetizione tornano come le altre.</summary>
        public bool HasExceptions { get; init; }

        internal DateTime OriginalStart { get; init; }
        internal bool OriginalAllDay { get; init; }
        internal RepeatRule OriginalRepeat { get; init; } = RepeatRule.None;
    }

    /// <summary>Che cosa contiene un file .ics, prima di importarlo.</summary>
    public sealed record ImportPreview(int Events, int Skipped, DateTime? First, DateTime? Last, bool UnknownZone, string? Name);

    public sealed record ImportResult(int Added, int Updated, int Skipped);

    public enum CalendarFileProblem { NotACalendar, TooBig, TooMany, Empty }

    /// <summary>Il file .ics non si può leggere: il motivo lo spiega l'interfaccia.</summary>
    public sealed class CalendarFileException : Exception
    {
        public CalendarFileException(CalendarFileProblem problem, Exception? inner = null) : base(problem.ToString(), inner) => Problem = problem;
        public CalendarFileProblem Problem { get; }
    }
}
