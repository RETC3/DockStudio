using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using DockPost.Calendars;
using DockPost.Engine;
using DockPost.Engine.Calendars;
using DockPost.Views;
using MimeKit;

namespace DockPost.Checks
{
    /// <summary>Il riquadro dell'invito nel messaggio e i promemoria sul desktop.</summary>
    internal static class InviteWindowChecks
    {
        public static void Windows(Action<bool, string> check, Action<Window, string> save, string suffix)
        {
            var settings = App.Settings;
            var before = (settings.CalendarView, settings.LastCalendar, settings.DefaultReminder, settings.Conversations);
            (settings.CalendarView, settings.LastCalendar, settings.DefaultReminder, settings.Conversations) = ("WorkWeek", null, 15, false);
            var session = App.CreateSession(new StartOptions(true, Automatic: false));
            var account = session.Accounts.Items[0];
            var inbox = session.Store.Folders(account.Id).First(f => f.Kind == FolderKind.Inbox);
            var window = new MainWindow(session, new StartOptions(true, Automatic: false)) { Width = 1440, Height = 900 };
            window.Show();
            void Wait() { for (int i = 0; i < 14; i++) { Dispatcher.UIThread.RunJobs(); Thread.Sleep(5); } }
            bool Until(Func<bool> done) { for (int i = 0; i < 300 && !done(); i++) { Dispatcher.UIThread.RunJobs(); Thread.Sleep(5); } return done(); }
            try
            {
                // l'invito è per il fuso di questo computer, in una settimana futura
                var monday = CalendarPage.WeekStart(DateTime.Today.AddDays(28)).AddDays(1);
                string Local(double hours) => monday.AddHours(hours).ToString("yyyyMMdd'T'HHmmss");
                string Invite(string method, int sequence, double from, double to, string place, string organizer = "anna@example.com", string uid = "invito-prova", string attendee = "") =>
                    CalendarChecks.Ics($"BEGIN:VEVENT\nUID:{uid}\nSEQUENCE:{sequence}\nDTSTAMP:2026070{sequence + 1}T070000Z\nORGANIZER;CN=Anna Verdi:mailto:{organizer}\nATTENDEE;CN=Io;RSVP=TRUE:mailto:{(attendee.Length > 0 ? attendee : account.Email)}\nATTENDEE;CN=Luca Neri:mailto:luca@example.com\nSUMMARY:Riunione con Anna\nLOCATION:{place}\nDTSTART:{Local(from)}\nDTEND:{Local(to)}\nEND:VEVENT", method);
                uint uid = 0; int serial = 0;
                InviteCard? Open(string ics, string? method, string from = "anna@example.com", bool attached = false)
                {
                    var mail = CalendarChecks.Mail(ics, method, from, attached);
                    using var ms = new MemoryStream();
                    mail.WriteTo(ms);
                    uid = session.Store.AddLocal(inbox.Id, new MessageHeader(0, $"<invito-{++serial}@example.com>", null, mail.Subject!, "Anna Verdi", from, account.Email, "", DateTimeOffset.Now.AddMinutes(++minutes), false, false, false, ms.Length, false, "Ciao"), ms.ToArray(), "Ciao");
                    var row = session.Store.Messages(inbox.Id).First(r => r.Uid == uid);
                    window.OpenFolderForChecks(inbox); window.RefreshAll(); Wait();
                    window.SelectForChecks(row);
                    Until(() => window.ReadingForChecks.Content?.Message.Subject == mail.Subject && Card() != last);
                    Wait();
                    return last = Card();
                }
                InviteCard? Card() => window.ReadingForChecks.GetVisualDescendants().OfType<InviteCard>().FirstOrDefault(c => c.IsVisible);
                Button? Find(InviteCard card, string key) => card.ButtonsForChecks.FirstOrDefault(b => Equals(b.Content, Text.T(key)));
                void Press(InviteCard card, string key) { Find(card, key)!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Wait(); }
                var store = session.Calendar;

                // un impegno alla stessa ora
                store.Save(new EventEdit { CalendarId = store.Calendars()[0].Id, Title = "Telefonata", Start = monday.AddHours(15.5), End = monday.AddHours(16) });
                var card = Open(Invite("REQUEST", 0, 15, 16, "Sala piccola"), "REQUEST");
                check(card != null && Find(card, "invite.accept") != null && Find(card, "invite.decline") != null && Find(card, "invite.maybe") != null, "invito: Accetta, Forse, Rifiuta");
                if (card == null) return;
                check(card.TextForChecks.Contains("Telefonata") && card.TextForChecks.Contains("Sala piccola") && card.TextForChecks.Contains("anna@example.com"), "luogo, organizzatore e sovrapposizione");
                check(store.Occurrences(monday, monday.AddDays(1)).Count == 1 && session.SentForChecks == null, "aprire la mail non aggiunge e non manda niente");
                save(window, "invito-" + suffix);
                Press(card, "invite.accept");
                check(Until(() => store.Occurrences(monday, monday.AddDays(1)).Any(i => i.Title == "Riunione con Anna" && i.Response == InviteResponse.Accepted && i.ReminderMinutes == 15)), "accettato: nel calendario");
                check(session.SentForChecks is { } sent && sent.To.Mailboxes.Single().Address == "anna@example.com" && sent.BodyParts.OfType<TextPart>().Any(p => p.Text.Contains("PARTSTAT=ACCEPTED")), "la risposta va all'organizzatore");
                check(Find(card, "invite.accept") is { IsEnabled: false } && Find(card, "invite.show") != null, "il riquadro dice che si è accettato");

                // aggiornamento, senza mandare la risposta
                card = Open(Invite("REQUEST", 1, 17, 18, "Sala grande"), "REQUEST")!;
                check(card.TextForChecks.Contains(Text.T("invite.updated")) && card.TextForChecks.Contains("Sala piccola") && store.Occurrences(monday, monday.AddDays(1)).Any(i => i.Response == InviteResponse.Accepted && i.Start.Hour == 15), "aggiornato: dice com'era, e il calendario aspetta");
                save(window, "invito-aggiornato-" + suffix);
                var last1 = session.SentForChecks;
                card.GetVisualDescendants().OfType<CheckBox>().Single().IsChecked = false;
                Press(card, "invite.maybe");
                check(store.Occurrences(monday, monday.AddDays(1)).Any(i => i is { ShowAs: ShowAs.Tentative, Location: "Sala grande" } && i.Start.Hour == 17) && session.SentForChecks == last1 && card.TextForChecks.Contains(Text.T("invite.notSent")), "Forse senza risposta: provvisorio, e lo dice");

                // un estraneo prova ad annullarlo; poi l'annullamento vero
                card = Open(Invite("CANCEL", 5, 17, 18, "Sala grande", organizer: "intruso@example.com"), "CANCEL", "intruso@example.com")!;
                check(card.TextForChecks.Contains(Text.T("invite.stranger")) && Find(card, "invite.remove") == null, "annullamento di un altro organizzatore: niente pulsante");
                card = Open(Invite("CANCEL", 2, 17, 18, "Sala grande"), "CANCEL")!;
                check(store.Occurrences(monday, monday.AddDays(1)).Count == 2, "annullamento: resta finché non lo si toglie");
                save(window, "invito-annullato-" + suffix);
                Press(card, "invite.remove");
                check(store.Occurrences(monday, monday.AddDays(1)).Count == 1 && card.TextForChecks.Contains(Text.T("invite.removed")), "Togli dal calendario");

                // inoltrato: non si è tra gli invitati; mittente diverso dall'organizzatore
                card = Open(Invite("REQUEST", 0, 9, 10, "Bar", uid: "inoltrato", attendee: "altra@example.com"), "REQUEST", "collega@example.com")!;
                check(Find(card, "invite.accept") == null && Find(card, "invite.add") != null && card.TextForChecks.Contains("collega@example.com"), "invito inoltrato: solo Aggiungi, e dice chi scrive");
                Press(card, "invite.add");
                check(store.Occurrences(monday, monday.AddHours(12)).Single() is { Title: "Riunione con Anna", Response: InviteResponse.None } && session.SentForChecks == last1, "aggiunto senza rispondere");

                // messaggio in una finestra sua, e senza connessione
                session.WorkOffline = true;
                card = Open(Invite("REQUEST", 0, 11, 12, "", uid: "offline"), "REQUEST")!;
                Press(card, "invite.decline");
                check(session.OutboxCount == 1 && card.TextForChecks.Contains(Text.T("invite.queued")) && store.Occurrences(monday.AddHours(11), monday.AddHours(12)).Count == 0, "Rifiuta offline: la risposta aspetta in Posta in uscita");
                session.WorkOffline = false;
                Wait();
                check(window.ReadingForChecks.GetVisualDescendants().OfType<SelectableTextBlock>().All(t => !(t.Text ?? "").StartsWith("invite.")), "nessun testo mancante");

                // ---- promemoria
                var now = new DateTimeOffset(monday.AddHours(8.75));
                EventItem Event(string title, double from, string place) { store.Save(new EventEdit { CalendarId = store.Calendars()[0].Id, Title = title, Location = place, Start = monday.AddHours(from), End = monday.AddHours(from + 1), ReminderMinutes = 15 }); return store.Occurrences(monday, monday.AddDays(1)).First(i => i.Title == title); }
                foreach (var i in store.DueReminders(now)) store.Dismiss(i);
                Event("Riunione di reparto", 9, "Sala piccola");
                Event("Chiamata fornitore", 8.5, "");
                EventItem? opened = null;
                var alert = ReminderAlert.Update(store, store.DueReminders(now), i => opened = i, () => now);
                Wait();
                check(alert is { IsVisible: true, Topmost: true, ShowActivated: false } && alert.Items.Count == 2, "due promemoria in un avviso solo");
                if (alert == null) return;
                save(alert, "promemoria-" + suffix);
                string AlertText() => string.Join("\n", alert.GetVisualDescendants().OfType<TextBlock>().Select(t => t.Text));
                check(AlertText().Contains(Text.F("reminder.in", 15)) && AlertText().Contains(Text.T("reminder.started")), "tra quanto comincia, o se è già cominciato");
                check(ReminderAlert.Occupied > 100, "l'avviso della posta nuova gli lascia posto");
                alert.Snooze(alert.Items.First(i => i.Title == "Riunione di reparto"), 5);
                Wait();
                check(alert.IsVisible && alert.Items.Count == 1 && store.DueReminders(now).Count == 1 && store.DueReminders(now.AddMinutes(5)).Count == 2, "posticipato di 5 minuti: torna dopo");
                alert.OpenForChecks(alert.Items[0]);
                Wait();
                check(opened?.Title == "Chiamata fornitore" && !alert.IsVisible && ReminderAlert.Current == null && store.DueReminders(now).Count == 0, "Apri: chiude l'avviso e porta all'appuntamento");
                window.OpenEvent(opened!);
                check(Until(() => window.CalendarForChecks?.Selected?.Title == "Chiamata fornitore") && window.CalendarForChecks!.Date == monday, "il calendario si apre su quel giorno");
            }
            finally
            {
                ReminderAlert.Current?.Close();
                window.CloseForReopen();
                Dispatcher.UIThread.RunJobs();
                session.DisposeAsync().AsTask().Wait(3000);
                (settings.CalendarView, settings.LastCalendar, settings.DefaultReminder, settings.Conversations) = before;
            }
        }

        private static int minutes;
        private static InviteCard? last;
    }
}
