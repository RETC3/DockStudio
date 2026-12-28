using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using DockPost.Engine;
using DockPost.Engine.Calendars;
using MimeKit;

namespace DockPost.Checks
{
    /// <summary>Il motore del calendario: orari, ripetizioni, modifiche, file .ics, inviti e promemoria.</summary>
    internal static class CalendarChecks
    {
        internal static readonly TimeZoneInfo Rome = TimeZoneInfo.FindSystemTimeZoneById("Europe/Rome");

        internal static string Ics(string events, string? method = null, string extra = "") =>
            ("BEGIN:VCALENDAR\nVERSION:2.0\nPRODID:-//Prova//IT\n" + (method == null ? "" : $"METHOD:{method}\n") + extra + events + "\nEND:VCALENDAR\n").Replace("\r", "").Replace("\n", "\r\n");

        private static DateTime D(int y, int m, int d, int h = 0, int min = 0) => new(y, m, d, h, min, 0);

        private static CalendarFileProblem? Problem(Action a)
        {
            try { a(); return null; } catch (CalendarFileException ex) { return ex.Problem; }
        }

        public static void Run(Action<bool, string> check, Func<string, string> temp)
        {
            var store = new CalendarStore(temp("cal"), Rome);
            var work = store.AddCalendar("Lavoro", "#0897A8");
            var home = store.AddCalendar("Personale", "#6B45C6");
            string Starts(DateTime from, DateTime to, string? title = null) =>
                string.Join(" ", store.Occurrences(from, to).Where(i => title == null || i.Title == title).Select(i => i.AllDay ? i.Start.ToString("dd/MM") : i.Start.ToString("dd/MM-HH:mm")));
            EventItem One(string title, DateTime from, DateTime? to = null) => store.Occurrences(from, to ?? from.AddDays(1)).First(i => i.Title == title);
            EventEdit New(string title, DateTime start, DateTime end, RepeatKind repeat = RepeatKind.None, bool allDay = false, DateTime? until = null, int? count = null, params DayOfWeek[] days) =>
                new() { CalendarId = work.Id, Title = title, Start = start, End = end, AllDay = allDay, Repeat = new RepeatRule(repeat, days, until, count) };

            // ---- orari e ripetizioni
            store.Save(New("Settimanale", D(2026, 10, 19, 9), D(2026, 10, 19, 10), RepeatKind.Weekly));
            check(Starts(D(2026, 10, 18), D(2026, 11, 10)) == "19/10-09:00 26/10-09:00 02/11-09:00 09/11-09:00", "settimanale delle 9: resta alle 9 quando finisce l'ora legale");
            check(Starts(D(2027, 3, 21), D(2027, 4, 6)) == "22/03-09:00 29/03-09:00 05/04-09:00", "e quando ricomincia");
            store.Save(New("Mensile", D(2026, 1, 31, 8), D(2026, 1, 31, 9), RepeatKind.Monthly, count: 4));
            check(Starts(D(2026, 1, 1), D(2026, 12, 1), "Mensile") == "31/01-08:00 28/02-08:00 31/03-08:00 30/04-08:00", "ogni mese il 31: nei mesi corti l'ultimo giorno, e finisce dopo 4 volte");
            store.Save(New("Compleanno", D(2024, 2, 29), D(2024, 3, 1), RepeatKind.Yearly, allDay: true));
            check(string.Join(" ", new[] { 2024, 2025, 2028 }.Select(y => Starts(D(y, 2, 1), D(y, 3, 10), "Compleanno"))) == "29/02 28/02 29/02", "29 febbraio ogni anno: il 28 negli anni non bisestili");
            check(One("Compleanno", D(2028, 2, 29)) is { AllDay: true, Length.TotalDays: 1 } && store.Occurrences(D(2028, 3, 1), D(2028, 3, 2)).All(i => i.Title != "Compleanno"), "giornata intera: un giorno solo, senza invadere il successivo");
            store.Save(New("Lavorativo", D(2026, 5, 2, 7), D(2026, 5, 2, 8), RepeatKind.Workdays, until: D(2026, 5, 6)));
            check(Starts(D(2026, 5, 1), D(2026, 5, 20), "Lavorativo") == "04/05-07:00 05/05-07:00 06/05-07:00", "giorni lavorativi creato di sabato: da lunedì, fino al giorno scelto compreso");
            store.Save(New("Notte", D(2026, 5, 9, 23), D(2026, 5, 10, 1)));
            check(Starts(D(2026, 5, 9), D(2026, 5, 10), "Notte") != "" && Starts(D(2026, 5, 10), D(2026, 5, 11), "Notte") != "", "a cavallo della mezzanotte: si vede nei due giorni");

            // ---- modifiche: solo questo, tutta la serie
            store.Save(New("Corso", D(2026, 6, 1, 10), D(2026, 6, 1, 11), RepeatKind.Weekly, count: 5, days: new[] { DayOfWeek.Monday, DayOfWeek.Wednesday }));
            const string before = "01/06-10:00 03/06-10:00 08/06-10:00 10/06-10:00 15/06-10:00";
            check(Starts(D(2026, 6, 1), D(2026, 7, 1), "Corso") == before, "due giorni a settimana per 5 volte");
            var second = One("Corso", D(2026, 6, 3));
            store.Move(second, D(2026, 6, 4, 15), D(2026, 6, 4, 16, 30), wholeSeries: false);
            check(Starts(D(2026, 6, 1), D(2026, 7, 1), "Corso") == "01/06-10:00 04/06-15:00 08/06-10:00 10/06-10:00 15/06-10:00", "solo questo: si sposta una volta sola");
            var moved = One("Corso", D(2026, 6, 4));
            check(moved.Key == second.Key && moved.Length == TimeSpan.FromMinutes(90) && store.Load(moved, true)!.Start == D(2026, 6, 3, 10), $"la volta spostata sa ancora qual era, e la serie parte dall'ora prevista ({second.Key} {moved.Key} {moved.Length} {store.Load(moved, true)!.Start})");
            store.Delete(One("Corso", D(2026, 6, 8)), wholeSeries: false);
            check(Starts(D(2026, 6, 1), D(2026, 7, 1), "Corso") == "01/06-10:00 04/06-15:00 10/06-10:00 15/06-10:00", "elimina solo questo");
            store.Move(One("Corso", D(2026, 6, 10)), D(2026, 6, 11, 11), D(2026, 6, 11, 12), wholeSeries: true);
            check(Starts(D(2026, 6, 1), D(2026, 7, 1), "Corso") == "02/06-11:00 04/06-15:00 11/06-11:00 16/06-11:00", "tutta la serie un giorno e un'ora dopo: si spostano anche i giorni, quella tolta e quella cambiata");
            check(store.Undo() && store.Undo() && store.Undo() && Starts(D(2026, 6, 1), D(2026, 7, 1), "Corso") == before, "Annulla tre volte: come all'inizio");
            var edit = store.Load(One("Corso", D(2026, 6, 10)), true)!;
            check(edit.Repeat.Kind == RepeatKind.Weekly && edit.Repeat.Count == 5 && edit.Repeat.Days.Count == 2 && !edit.HasExceptions, "la ripetizione si rilegge com'era");
            edit.Repeat = new RepeatRule(RepeatKind.None, Array.Empty<DayOfWeek>());
            edit.Title = "Corso unico"; edit.Location = "Aula 2"; edit.Notes = "Portare; il libro, grazie\nseconda riga"; edit.ShowAs = ShowAs.Away; edit.ReminderMinutes = 30;
            store.Save(edit, One("Corso", D(2026, 6, 10)), true);
            var single = One("Corso unico", D(2026, 6, 10));
            check(Starts(D(2026, 6, 1), D(2026, 7, 1), "Corso unico") == "10/06-10:00" && single is { Recurring: false, Location: "Aula 2", ShowAs: ShowAs.Away, ReminderMinutes: 30 }
                  && store.Load(single, true)!.Notes == "Portare; il libro, grazie\nseconda riga", "senza ripetizione resta quello scelto, con tutti i campi");
            edit = store.Load(single, true)!;
            edit.AllDay = true; edit.Start = D(2026, 6, 10); edit.End = D(2026, 6, 12); edit.CalendarId = home.Id;
            store.Save(edit, single);
            check(One("Corso unico", D(2026, 6, 11)) is { AllDay: true } two && two.CalendarId == home.Id && store.CountEvents(home.Id) == 1 && store.Occurrences(D(2026, 6, 12), D(2026, 6, 13)).Count == 0, "due giornate intere, in un altro calendario");
            store.Undo();
            check(One("Corso unico", D(2026, 6, 10)).CalendarId == work.Id && store.CountEvents(home.Id) == 0, "Annulla riporta anche il calendario");
            store.Move(One("Settimanale", D(2026, 10, 26)), D(2026, 10, 26, 9, 30), D(2026, 10, 26, 10, 30), true);
            check(Starts(D(2026, 10, 18), D(2026, 11, 3), "Settimanale") == "19/10-09:30 26/10-09:30 02/11-09:30", "serie spostata di mezz'ora: uguale prima e dopo l'ora legale");
            check(store.Occurrences(D(2026, 1, 1), D(2027, 1, 1)).Where(i => !i.AllDay && i.Title != "Notte").All(i => i.Length == TimeSpan.FromHours(1)), "dopo tutte le modifiche le durate sono quelle giuste");
            store.Save(New("Ora che non c'è", D(2026, 3, 29, 2, 30), D(2026, 3, 29, 3, 30)));
            check(Starts(D(2026, 3, 29), D(2026, 3, 30), "Ora che non c'è") == "29/03-03:30", "l'ora saltata dall'ora legale diventa quella dopo");

            // ---- calendari
            check(!new CalendarStore(temp("cal-uno"), Rome).DeleteCalendar("x"), "l'ultimo calendario non si elimina");
            store.UpdateCalendar(home with { Name = "Casa", Visible = false });
            check(store.Calendars() is [{ Name: "Lavoro", Visible: true }, { Name: "Casa", Visible: false }], "nome e visibilità");
            check(store.DeleteCalendar(home.Id) && store.Calendars().Count == 1 && !store.CanUndo, "elimina un calendario");

            Files(check, temp);
            Reminders(check, temp);
            Invitations(check, temp);
            CalendarSyncChecks.Run(check, temp);
            Layout(check);
        }

        private static void Files(Action<bool, string> check, Func<string, string> temp)
        {
            var store = new CalendarStore(temp("cal-ics"), Rome);
            var cal = store.AddCalendar("Importati", "#0897A8");
            const string outlookZone = "BEGIN:VTIMEZONE\nTZID:Customized Time Zone\nBEGIN:STANDARD\nDTSTART:16011028T030000\nRRULE:FREQ=YEARLY;BYDAY=-1SU;BYMONTH=10\nTZOFFSETFROM:+0200\nTZOFFSETTO:+0100\nEND:STANDARD\nBEGIN:DAYLIGHT\nDTSTART:16010325T020000\nRRULE:FREQ=YEARLY;BYDAY=-1SU;BYMONTH=3\nTZOFFSETFROM:+0100\nTZOFFSETTO:+0200\nEND:DAYLIGHT\nEND:VTIMEZONE\n";
            var file = Ics("BEGIN:VEVENT\nUID:w\nSUMMARY:Windows\nDTSTART;TZID=W. Europe Standard Time:20260706T090000\nDTEND;TZID=W. Europe Standard Time:20260706T100000\nX-COLORE;P=1:blu\nEND:VEVENT\n"
                + "BEGIN:VEVENT\nUID:c\nSUMMARY:Outlook\nDTSTART;TZID=\"Customized Time Zone\":20260707T090000\nDTEND;TZID=\"Customized Time Zone\":20260707T100000\nEND:VEVENT\n"
                + "BEGIN:VEVENT\nUID:t\nSUMMARY:Tokyo con un titolo molto lungo che nel file va su più righe perché supera i settantacinque caratteri à è ì ò ù\nDTSTART;TZID=/mozilla.org/2007/Asia/Tokyo:20260708T160000\nDURATION:PT1H\nEND:VEVENT\n"
                + "BEGIN:VEVENT\nUID:u\nSUMMARY:Universale\nDTSTART:20260709T070000Z\nDTEND:20260709T080000Z\nBEGIN:VALARM\nACTION:DISPLAY\nTRIGGER:-PT10M\nEND:VALARM\nEND:VEVENT\n"
                + "BEGIN:VEVENT\nSUMMARY:Senza UID\nDTSTART;VALUE=DATE:20260710\nEND:VEVENT\n"
                + "BEGIN:VEVENT\nUID:rotto\nSUMMARY:Rotto\nDTSTART:quando capita\nEND:VEVENT", extra: "X-WR-CALNAME:Il mio\\, calendario\n" + outlookZone);
            var preview = store.Read(file);
            check(preview is { Events: 5, Skipped: 1, UnknownZone: false, Name: "Il mio, calendario" } && preview.First == D(2026, 7, 6, 9) && preview.Last == D(2026, 7, 10), $"riepilogo del file: 5 appuntamenti, 1 illeggibile ({preview})");
            check(store.Import(file, cal.Id) is { Added: 5, Updated: 0, Skipped: 1 }, "importa");
            var july = store.Occurrences(D(2026, 7, 1), D(2026, 8, 1));
            check(string.Join(" ", july.Select(i => i.Start.ToString("dd-HH:mm"))) == "06-09:00 07-09:00 08-09:00 09-09:00 10-00:00", "fusi di Windows, di Outlook, di Mozilla e UTC: tutti alle 9:00 italiane");
            check(july[3].ReminderMinutes == 10 && july[4].AllDay, "promemoria e giornata intera");
            check(store.Import(file, cal.Id) is { Added: 0, Updated: 5 } && store.CountEvents(cal.Id) == 5, "ripetere l'importazione non crea doppioni");

            var exported = store.Export(cal.Id);
            check(exported.Contains("X-COLORE;P=1:blu") && exported.Contains("BEGIN:VTIMEZONE") && exported.Contains("TZID:Asia/Tokyo") && !exported.Contains("X-DOCKPOST")
                  && exported.Split("\r\n").All(l => Encoding.UTF8.GetByteCount(l) <= 75), "esporta: proprietà sconosciute conservate, fusi compresi, righe corte");
            var copy = new CalendarStore(temp("cal-copia"), Rome);
            var other = copy.AddCalendar("Copia", "#0897A8");
            copy.Import(exported, other.Id);
            check(copy.Occurrences(D(2026, 7, 1), D(2026, 8, 1)).Select(i => (i.Title, i.Start, i.End, i.AllDay, i.ReminderMinutes)).SequenceEqual(july.Select(i => (i.Title, i.Start, i.End, i.AllDay, i.ReminderMinutes))), "esportato e reimportato: identico");

            var unknown = Ics("BEGIN:VEVENT\nUID:z\nSUMMARY:Ignoto\nDTSTART;TZID=Paese Inventato:20260801T090000\nDURATION:PT1H\nEND:VEVENT");
            check(store.Read(unknown).UnknownZone && store.Read(unknown).First == D(2026, 8, 1, 9), "fuso sconosciuto: vale l'ora del computer, e si dice");
            check(Problem(() => store.Read("ciao")) == CalendarFileProblem.NotACalendar && Problem(() => store.Read(Ics(""))) == CalendarFileProblem.Empty, "file che non è un calendario, o vuoto");
            check(Problem(() => store.Read(Ics("BEGIN:VEVENT\nUID:g\nDTSTART:20260101T000000Z\nDESCRIPTION:" + new string('x', 5 * 1024 * 1024) + "\nEND:VEVENT"))) == CalendarFileProblem.TooBig, "file oltre 5 MB rifiutato");
            check(Problem(() => store.Read(Ics(string.Concat(Enumerable.Repeat("BEGIN:VEVENT\nUID:g\nDTSTART:20260101T000000Z\nEND:VEVENT\n", 20_001))))) == CalendarFileProblem.TooMany, "oltre 20.000 eventi rifiutato");

            // ripetizioni che bloccherebbero il programma
            var clock = Stopwatch.StartNew();
            store.Import(Ics("BEGIN:VEVENT\nUID:s\nSUMMARY:Ogni secondo\nDTSTART:19700101T000000Z\nRRULE:FREQ=SECONDLY\nEND:VEVENT\nBEGIN:VEVENT\nUID:i\nSUMMARY:Impossibile\nDTSTART:20260901T080000Z\nRRULE:FREQ=YEARLY;BYMONTH=2;BYMONTHDAY=30\nEND:VEVENT\n"
                + "BEGIN:VEVENT\nUID:v\nSUMMARY:Antico\nDTSTART;VALUE=DATE:16040101\nRRULE:FREQ=DAILY\nEND:VEVENT\nBEGIN:VEVENT\nUID:q\nSUMMARY:Quindicinale\nDTSTART;TZID=Europe/Rome:20260901T090000\nDURATION:PT1H\nRRULE:FREQ=WEEKLY;INTERVAL=2\nEND:VEVENT"), cal.Id);
            var september = store.Occurrences(D(2026, 9, 1), D(2026, 10, 1));
            check(clock.ElapsedMilliseconds < 5000 && september.Count(i => i.Title == "Antico") == 30 && september.All(i => i.Title != "Ogni secondo") && september.Count(i => i.Title == "Impossibile") <= 1,
                $"ripetizioni assurde: niente blocco ({clock.ElapsedMilliseconds} ms)");
            var biweekly = september.First(i => i.Title == "Quindicinale");
            check(store.Load(biweekly, true)!.Repeat.Kind == RepeatKind.Other, "ogni due settimane: regola di un altro programma");
            store.Move(biweekly, D(2026, 9, 1, 11), D(2026, 9, 1, 12), true);
            check(string.Join(" ", store.Occurrences(D(2026, 9, 1), D(2026, 10, 1)).Where(i => i.Title == "Quindicinale").Select(i => i.Start.ToString("dd-HH"))) == "01-11 15-11 29-11", "e cambiando l'ora resta ogni due settimane");

            // 5.000 appuntamenti e 200 serie
            var many = new StringBuilder();
            for (int i = 0; i < 5000; i++)
                many.Append($"BEGIN:VEVENT\nUID:m{i}\nSUMMARY:Appuntamento {i}\nDTSTART;TZID=Europe/Rome:{D(2025, 1, 1).AddHours(i * 4):yyyyMMdd'T'HHmmss}\nDURATION:PT1H\n{(i % 25 == 0 ? "RRULE:FREQ=WEEKLY\n" : "")}END:VEVENT\n");
            var big = new CalendarStore(temp("cal-tanti"), Rome);
            var full = big.AddCalendar("Pieno", "#0897A8");
            big.Import(Ics(many.ToString()), full.Id);
            int found = big.Occurrences(D(2026, 5, 4), D(2026, 5, 11)).Count;
            clock.Restart();
            big.Occurrences(D(2026, 5, 11), D(2026, 5, 18));
            check(found > 150 && clock.ElapsedMilliseconds < 200, $"una settimana tra 5.000 appuntamenti in {clock.ElapsedMilliseconds} ms ({found} trovati)");
        }

        private static void Reminders(Action<bool, string> check, Func<string, string> temp)
        {
            var store = new CalendarStore(temp("cal-prom"), Rome);
            var cal = store.AddCalendar("Lavoro", "#0897A8");
            DateTimeOffset At(int d, int h, int m = 0) => new(D(2026, 7, d, h, m), TimeSpan.FromHours(2));
            string Due(DateTimeOffset now) => string.Join(",", store.DueReminders(now).Select(i => i.Title));
            store.Save(new EventEdit { CalendarId = cal.Id, Title = "Riunione", Start = D(2026, 7, 6, 10), End = D(2026, 7, 6, 11), ReminderMinutes = 15 });
            store.Save(new EventEdit { CalendarId = cal.Id, Title = "Senza", Start = D(2026, 7, 6, 10), End = D(2026, 7, 6, 11) });
            check(Due(At(6, 9, 44)) == "" && Due(At(6, 9, 45)) == "Riunione", "avvisa 15 minuti prima, non un minuto in più");
            check(Due(At(7, 10, 59)) == "Riunione" && Due(At(7, 11, 1)) == "", "perso a computer spento: si mostra solo entro 24 ore dalla fine");
            var item = store.DueReminders(At(6, 9, 50))[0];
            store.Snooze(item, At(6, 9, 55));
            check(Due(At(6, 9, 54)) == "" && Due(At(6, 9, 55)) == "Riunione", "posticipa di 5 minuti");
            store.Dismiss(item);
            check(Due(At(6, 10)) == "", "ignora: non torna");
            store.Move(item, D(2026, 7, 6, 12), D(2026, 7, 6, 13), true);
            check(Due(At(6, 11, 44)) == "" && Due(At(6, 11, 45)) == "Riunione", "spostato l'appuntamento, il promemoria vale di nuovo");
            store.Save(new EventEdit { CalendarId = cal.Id, Title = "Ogni giorno", Start = D(2026, 7, 10, 8), End = D(2026, 7, 10, 9), ReminderMinutes = 0, Repeat = new RepeatRule(RepeatKind.Daily, Array.Empty<DayOfWeek>()) });
            store.Dismiss(store.DueReminders(At(10, 8))[0]);
            check(Due(At(10, 8, 30)) == "" && Due(At(11, 8)) == "Ogni giorno", "in una serie si ignora una volta sola");
        }

        internal static MimeMessage Mail(string ics, string? method, string from = "anna@example.com", bool attached = false)
        {
            var m = new MimeMessage();
            m.From.Add(new MailboxAddress("Anna Verdi", from));
            m.To.Add(new MailboxAddress("Giulia Bianchi", "giulia@example.com"));
            m.Subject = "Riunione con Anna";
            m.MessageId = "invito-1@example.com";
            m.Date = new DateTimeOffset(2026, 7, 1, 9, 0, 0, TimeSpan.FromHours(2));
            var text = new TextPart("plain") { Text = "Ciao Giulia, ci vediamo per rivedere il preventivo." };
            if (attached)
            {
                var part = new MimePart("application", "ics") { FileName = "invite.ics", ContentDisposition = new ContentDisposition("attachment"), Content = new MimeContent(new MemoryStream(Encoding.UTF8.GetBytes(ics))), ContentTransferEncoding = ContentEncoding.Base64 };
                m.Body = new Multipart("mixed") { text, part };
                return m;
            }
            var calendar = new TextPart("calendar");
            calendar.SetText(Encoding.UTF8, ics);
            if (method != null) calendar.ContentType.Parameters.Add("method", method);
            m.Body = new MultipartAlternative { text, calendar };
            return m;
        }

        internal static string Invite(string method, int sequence, string start, string end, string more = "", string location = "Sala piccola", string organizer = "anna@example.com", string stamp = "20260701T070000Z", string uid = "040000008200E00074C5B7101A82E008") =>
            Ics($"BEGIN:VEVENT\nUID:{uid}\nSEQUENCE:{sequence}\nDTSTAMP:{stamp}\nORGANIZER;CN=\"Anna Verdi\":MAILTO:{organizer}\nATTENDEE;ROLE=REQ-PARTICIPANT;PARTSTAT=NEEDS-ACTION;RSVP=TRUE;CN=Giulia Bianchi:MAILTO:Giulia@Example.com\nATTENDEE;CN=Luca Neri:mailto:luca@example.com\nATTENDEE;CUTYPE=RESOURCE;CN=Sala:mailto:sala@example.com\n"
                + $"SUMMARY:Riunione con Anna\nLOCATION:{location}\nDTSTART;TZID=W. Europe Standard Time:{start}\nDTEND;TZID=W. Europe Standard Time:{end}\n{more}BEGIN:VALARM\nACTION:DISPLAY\nTRIGGER:-PT3H\nEND:VALARM\nEND:VEVENT", method);

        private static void Invitations(Action<bool, string> check, Func<string, string> temp)
        {
            var store = new CalendarStore(temp("cal-inviti"), Rome);
            var cal = store.AddCalendar("Lavoro", "#0897A8");
            var account = new Account { DisplayName = "Giulia Bianchi", Email = "giulia@example.com", UserName = "giulia@example.com" };
            Invitation Get(string ics, string method) => Invitation.Find(Mail(ics, method), Rome)!;
            var request = Get(Invite("REQUEST", 0, "20260706T150000", "20260706T160000"), "REQUEST");
            check(request is { IsRequest: true, UnknownZone: false } && request.Item.Start == D(2026, 7, 6, 15) && request.Item.Location == "Sala piccola" && request.Organizer is { Address: "anna@example.com", Name: "Anna Verdi" } && request.Invitees.Count == 2,
                "invito di Outlook: ora, luogo, organizzatore e invitati (non le sale)");
            check(request.Match("GIULIA@example.com") != null && request.Match("altra@example.com", null) == null, "riconosce l'invitato, e chi non lo è");
            check(store.StateOf(request).Status == InviteStatus.New && store.CountEvents(cal.Id) == 0, "leggere un invito non cambia il calendario");
            store.Answer(request, InviteResponse.Accepted, cal.Id, 15);
            var item = store.Occurrences(D(2026, 7, 6), D(2026, 7, 7)).Single();
            check(item is { Response: InviteResponse.Accepted, ReminderMinutes: 15, Organizer: "anna@example.com" } && store.StateOf(request).Status == InviteStatus.Answered, "accettato: nel calendario, con il promemoria dell'utente e non quello dell'invito");

            // risposta
            var reply = request.Reply(account, InviteResponse.Accepted, "Accettato: Riunione con Anna", "Giulia ha accettato.", "invito-1@example.com");
            var part = reply.BodyParts.OfType<TextPart>().First(p => p.ContentType.IsMimeType("text", "calendar"));
            var text = part.Text.Replace("\r\n ", "");
            check(reply.To.Mailboxes.Single().Address == "anna@example.com" && part.ContentType.Parameters["method"] == "REPLY" && text.Contains("METHOD:REPLY") && text.Contains("UID:040000008200E00074C5B7101A82E008") && text.Contains("SEQUENCE:0")
                  && text.Contains("ATTENDEE;PARTSTAT=ACCEPTED;CN=\"Giulia Bianchi\":mailto:giulia@example.com") && text.Split("ATTENDEE").Length == 2 && !text.Contains("VALARM"), "risposta: stesso appuntamento e versione, solo chi risponde");
            check(Invitation.Find(reply, Rome) is { Method: "REPLY", Item.Start.Hour: 15 }, "la risposta si rilegge, con lo stesso orario");

            // aggiornamento, invito vecchio, organizzatore diverso
            var update = Get(Invite("REQUEST", 1, "20260707T160000", "20260707T170000", location: "Sala grande", stamp: "20260702T070000Z"), "REQUEST");
            var state = store.StateOf(update);
            check(state is { Status: InviteStatus.Updated, Response: InviteResponse.Accepted } && state.Known!.Start == D(2026, 7, 6, 15) && store.Occurrences(D(2026, 7, 6), D(2026, 7, 7)).Count == 1, "aggiornamento: si vede che cosa cambia, il calendario aspetta");
            store.Move(item, item.Start, item.End, true);
            store.Answer(update, InviteResponse.Tentative, cal.Id, 60);
            var changed = store.Occurrences(D(2026, 7, 1), D(2026, 8, 1)).Single();
            check(changed.Start == D(2026, 7, 7, 16) && changed is { Location: "Sala grande", ShowAs: ShowAs.Tentative, ReminderMinutes: 15, Response: InviteResponse.Tentative }, "risposto Forse: spostato, provvisorio, con il suo promemoria");
            check(store.StateOf(request).Status == InviteStatus.Outdated, "l'invito vecchio lo dice");
            var stranger = Get(Invite("CANCEL", 9, "20260707T160000", "20260707T170000", organizer: "intruso@example.com"), "CANCEL");
            check(store.StateOf(stranger).Status == InviteStatus.Stranger, "annullamento da un altro organizzatore: riconosciuto");
            store.RemoveInvited(stranger);
            check(store.CountEvents(cal.Id) == 1, "e non toglie niente");
            var cancel = Get(Invite("CANCEL", 2, "20260707T160000", "20260707T170000"), "CANCEL");
            check(cancel.IsCancel && store.CountEvents(cal.Id) == 1, "annullato: resta finché non lo si toglie");
            store.RemoveInvited(cancel);
            check(store.CountEvents(cal.Id) == 0 && store.Undo() && store.CountEvents(cal.Id) == 1, "Togli dal calendario, e si può annullare");
            store.Answer(update, InviteResponse.Declined, cal.Id, null);
            check(store.CountEvents(cal.Id) == 0, "rifiutato: si toglie");

            // serie: cambia o si annulla una volta sola
            var weekly = Get(Invite("REQUEST", 0, "20260901T100000", "20260901T110000", "RRULE:FREQ=WEEKLY;COUNT=4\n", uid: "serie@google.com"), "REQUEST");
            check(weekly.Repeat is { Kind: RepeatKind.Weekly, Count: 4 }, "invito a una serie");
            store.Answer(weekly, InviteResponse.Accepted, cal.Id, 15);
            var one = Get(Invite("REQUEST", 1, "20260908T170000", "20260908T180000", "RECURRENCE-ID;TZID=W. Europe Standard Time:20260908T100000\n", uid: "serie@google.com"), "REQUEST");
            check(one.Keys?.Count == 1 && store.StateOf(one) is { Status: InviteStatus.Updated } s1 && s1.Known!.Start == D(2026, 9, 8, 10), "cambia una volta sola");
            store.Answer(one, InviteResponse.Accepted, cal.Id, 15);
            string Days() => string.Join(" ", store.Occurrences(D(2026, 9, 1), D(2026, 10, 1)).Select(i => i.Start.ToString("dd-HH")));
            check(Days() == "01-10 08-17 15-10 22-10", "le altre restano");
            check(one.ReplyText(one.Match("giulia@example.com")!, "", InviteResponse.Accepted).Contains("RECURRENCE-ID"), "e la risposta dice di quale si parla");
            store.RemoveInvited(Get(Invite("CANCEL", 2, "20260915T100000", "20260915T110000", "RECURRENCE-ID;TZID=W. Europe Standard Time:20260915T100000\n", uid: "serie@google.com"), "CANCEL"));
            check(Days() == "01-10 08-17 22-10", "annullata una volta sola");

            // Google (allegato .ics) e Apple (UTC), file normale, testo rovinato
            var google = Invitation.Find(Mail(Ics("BEGIN:VEVENT\nDTSTART:20260710T080000Z\nDTEND:20260710T090000Z\nDTSTAMP:20260701T070000Z\nORGANIZER;CN=Anna:mailto:anna@example.com\nUID:abc@google.com\nATTENDEE;CN=giulia@example.com;X-NUM-GUESTS=0:mailto:giulia@example.com\nSEQUENCE:0\nSUMMARY:Da Google\nEND:VEVENT", "REQUEST"), null, attached: true), Rome);
            check(google is { IsRequest: true } && google.Item.Start == D(2026, 7, 10, 10), "invito di Google, come allegato");
            var plain = Invitation.Find(Mail(Ics("BEGIN:VEVENT\nUID:p\nDTSTART;VALUE=DATE:20260711\nSUMMARY:Festa\nEND:VEVENT"), null, attached: true), Rome);
            check(plain is { IsRequest: false, IsCancel: false, Item.AllDay: true }, "allegato .ics senza invito: si può solo aggiungere");
            check(Invitation.Find(Mail("BEGIN:VCALENDAR\r\nBEGIN:VEVENT\r\nDTSTART:boh", "REQUEST"), Rome) == null, "invito rovinato: il messaggio si legge lo stesso");
        }

        private static void Layout(Action<bool, string> check)
        {
            var d = D(2026, 7, 6);
            (DateTime, DateTime) S(double a, double b) => (d.AddHours(a), d.AddHours(b));
            var r = EventLayout.Arrange(new[] { S(9, 10), S(9.5, 11), S(10, 12), S(12, 13), S(14, 15), S(14, 15), S(14, 15) });
            check(r.SequenceEqual(new[] { (0, 2), (1, 2), (0, 2), (0, 1), (0, 3), (1, 3), (2, 3) }), "appuntamenti sovrapposti affiancati, gli altri a tutta larghezza");
        }
    }
}
