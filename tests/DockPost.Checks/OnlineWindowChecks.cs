using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Avalonia.Threading;
using Avalonia.VisualTree;
using DockPost.Calendars;
using DockPost.Engine;
using DockPost.Engine.Calendars;
using DockPost.Views;

namespace DockPost.Checks
{
    /// <summary>Il calendario Microsoft nelle finestre: collegare, vedere, avvisi, inviti, scollegare. Il server è finto.</summary>
    internal static class OnlineWindowChecks
    {
        public static void Windows(Action<bool, string> check, Action<Window, string> save, string suffix)
        {
            var settings = App.Settings;
            var before = (settings.CalendarView, settings.LastCalendar, settings.DefaultReminder, settings.Conversations);
            (settings.CalendarView, settings.LastCalendar, settings.DefaultReminder, settings.Conversations) = ("WorkWeek", null, 15, false);
            var session = App.CreateSession(new StartOptions(true, Automatic: false));
            var account = session.Accounts.Items[0];
            var auth = account.Auth;
            account.Auth = AuthKind.Microsoft;
            var graph = new FakeGraph { PageSize = 50 };
            var online = session.Online;
            Exception? denied = new CalendarConsentException(ConsentProblem.Administrator, "AADSTS90094");
            online.Consent = (_, _) => denied == null ? Task.CompletedTask : Task.FromException(denied);
            online.Token = (_, _) => Task.FromResult("gettone");
            online.Handler = graph;
            var window = new MainWindow(session, new StartOptions(true, Automatic: false)) { Width = 1440, Height = 900 };
            window.Show();
            void Wait() { for (int i = 0; i < 14; i++) { Dispatcher.UIThread.RunJobs(); Thread.Sleep(5); } }
            bool Until(Func<bool> done) { for (int i = 0; i < 400 && !done(); i++) { Dispatcher.UIThread.RunJobs(); Thread.Sleep(5); } return done(); }
            T? Dialog<T>() where T : Window { Until(() => window.OwnedWindows.OfType<T>().Any()); Wait(); return window.OwnedWindows.OfType<T>().FirstOrDefault(); }
            void Click(Button b) { b.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Wait(); }
            void Press(Window w, string text) => Click(w.GetLogicalDescendants().OfType<Button>().First(b => Equals(b.Content, text)));
            void Sync() { var t = online.SyncAsync(true); Until(() => t.IsCompleted); Wait(); }
            try
            {
                var monday = CalendarPage.Period(CalendarView.WorkWeek, DateTime.Today.AddDays(28)).First;
                DateTime D(int day, double hour = 0) => monday.AddDays(day).AddHours(hour);
                JsonObject When(DateTime d) => new() { ["dateTime"] = d.ToUniversalTime().ToString("s"), ["timeZone"] = "UTC" };
                FakeGraph.Ev Add(string title, DateTime from, DateTime to, string calendar = "main", Action<JsonObject>? more = null) =>
                    graph.Add(title, from, to, calendar, more: j => { j["start"] = When(DateTime.SpecifyKind(from, DateTimeKind.Local)); j["end"] = When(DateTime.SpecifyKind(to, DateTimeKind.Local)); more?.Invoke(j); });
                JsonObject Person(string name, string address) => new() { ["emailAddress"] = new JsonObject { ["name"] = name, ["address"] = address } };
                var review = Add("Revisione budget", D(0, 9), D(0, 10.5), more: j => j["location"] = new JsonObject { ["displayName"] = "Sala piccola" });
                Add("Riunione progetto", D(1, 14), D(1, 15), more: j => { j["attendees"] = new JsonArray(new JsonObject(), new JsonObject(), new JsonObject()); j["organizer"] = Person("Io", account.Email); j["isOnlineMeeting"] = true; j["body"] = new JsonObject { ["contentType"] = "text", ["content"] = "Partecipa: https://riunioni.example.com/123" }; });
                Add("Presentazione", D(2, 11), D(2, 12), more: j => { j["isOrganizer"] = false; j["iCalUId"] = "presentazione@example.com"; j["organizer"] = Person("Anna Verdi", "anna@example.com"); j["responseStatus"] = new JsonObject { ["response"] = "notResponded" }; j["showAs"] = "tentative"; });
                Add("Turno mattina", D(3, 6), D(3, 13), "side");
                Add("Festa patronale", D(4), D(5), "hol", j => { j["isAllDay"] = true; j["start"] = new JsonObject { ["dateTime"] = D(4).ToString("s"), ["timeZone"] = "UTC" }; j["end"] = new JsonObject { ["dateTime"] = D(5).ToString("s"), ["timeZone"] = "UTC" }; });

                window.ShowModule(true);
                Wait();
                var page = window.CalendarForChecks!;
                var store = session.Calendar;
                store.Save(new EventEdit { CalendarId = store.Calendars()[0].Id, Title = "Solo sul computer", Start = D(4, 15), End = D(4, 16) });
                page.Go(monday);
                check(Until(() => page.ConnectForChecks.IsVisible), "un account Microsoft non collegato: si può collegare");

                // ---- collegare
                Click(page.ConnectForChecks);
                var connect = Dialog<ConnectWindow>();
                check(connect?.ConnectForChecks != null, "la finestra per collegare");
                if (connect == null) return;
                save(connect, "online-collega-" + suffix);
                Click(connect.ConnectForChecks!);
                check(Until(() => connect.ErrorForChecks == Text.T("online.needsAdmin")) && connect.IsVisible && !online.IsConnected(account), "serve l'amministratore: lo spiega, e resta scollegato");
                save(connect, "online-amministratore-" + suffix);
                denied = null;
                graph.Before = _ => FakeGraph.Error(HttpStatusCode.Forbidden, "ErrorAccessDenied");
                Click(connect.ConnectForChecks!);
                check(Until(() => connect.ErrorForChecks.StartsWith(Text.T("online.denied"))) && store.Calendars().Count == 1, "Microsoft dice di no: nessun calendario a metà");
                graph.Before = null;
                Click(connect.ConnectForChecks!);
                check(Until(() => !connect.IsVisible && store.Calendars().Count == 4), "collegato: tre calendari accanto a quello del computer");
                EventBlock? Block(string title) => page.Surface.BlocksForChecks.FirstOrDefault(b => b.Item.Title == title);
                EventItem Found(string title) => store.Occurrences(monday, D(7)).First(i => i.Title == title);
                check(Until(() => Block("Revisione budget") != null && Block("Festa patronale") != null) && !page.ConnectForChecks.IsVisible, "gli appuntamenti online si vedono");
                string Side() => string.Join("\n", page.CalendarsForChecks.GetLogicalDescendants().OfType<TextBlock>().Select(t => t.Text));
                check(Side().Contains(account.Email) && Side().Contains(Text.F("online.updated", "").Trim()), "l'account e quando è stato aggiornato");
                save(window, "online-calendario-" + suffix);
                window.Width = 1000; Wait();
                save(window, "online-stretto-" + suffix);
                window.Width = 1440; Wait();

                // ---- appuntamento nuovo: nasce online
                _ = page.New(new Slot(D(0, 15), D(0, 16), false), "Dal computer");
                var editor = Dialog<EventWindow>()!;
                check((editor.CalendarForChecks.SelectedItem as CalendarInfo)?.IsDefault == true && editor.CalendarForChecks.ItemCount == 3, "nasce nel calendario Microsoft; le festività non si possono scegliere");
                save(editor, "online-appuntamento-" + suffix);
                editor.SaveForChecks();
                Wait();
                Sync();
                check(graph.Events.Values.Any(e => (string?)e.Json["subject"] == "Dal computer"), "salvato: arriva online");

                // ---- riunione con altre persone
                Until(() => Block("Riunione progetto") != null);
                _ = page.Move(Found("Riunione progetto"), D(1, 16), D(1, 17));
                var ask = Dialog<ConfirmWindow>();
                check(ask != null && ask.GetLogicalDescendants().OfType<TextBlock>().Any(t => (t.Text ?? "").Contains('3')), "spostare una riunione: dice che tre persone saranno avvisate");
                if (ask != null) { save(ask, "online-invitati-" + suffix); Press(ask, Text.T("common.cancel")); }
                check(Found("Riunione progetto").Start == D(1, 14), "annullato: resta dov'era");
                _ = page.Open(Found("Riunione progetto"));
                editor = Dialog<EventWindow>()!;
                check(editor.NotesForChecks.IsReadOnly && !editor.CalendarForChecks.IsEnabled && editor.TitleForChecks.IsEnabled, "riunione online: note e calendario fermi");
                save(editor, "online-riunione-" + suffix);
                editor.SaveForChecks();
                Wait();
                check(!window.OwnedWindows.OfType<ConfirmWindow>().Any() && !session.Calendar.HasPending(account.Id), "salvare senza cambiare niente non avvisa nessuno");
                _ = page.Open(Found("Festa patronale"));
                editor = Dialog<EventWindow>()!;
                check(!editor.TitleForChecks.IsEnabled && !editor.GetLogicalDescendants().OfType<Button>().Any(b => Equals(b.Content, Text.T("common.save"))), "festività: si guarda e basta");
                editor.Close(); Wait();

                // ---- cambiato qui e online
                store.Move(Found("Revisione budget"), D(0, 11), D(0, 12), true);
                graph.Touch(review, j => { j["start"] = When(DateTime.SpecifyKind(D(0, 13), DateTimeKind.Local)); j["end"] = When(DateTime.SpecifyKind(D(0, 14), DateTimeKind.Local)); });
                Sync();
                check(Until(() => page.NoticesForChecks.Contains("Revisione budget")) && Found("Revisione budget").Start == D(0, 13), "conflitto: vale online, e un avviso lo dice");
                Until(() => Block("Revisione budget")?.Item.Start == D(0, 13)); Wait();
                save(window, "online-conflitto-" + suffix);
                online.ClearNotices();
                check(Until(() => page.NoticesForChecks == ""), "Chiudi toglie l'avviso");

                // ---- accesso scaduto, offline
                online.Token = (_, _) => throw new SignInRequiredException("scaduto");
                store.Move(Found("Dal computer"), D(0, 16), D(0, 17), true);
                Sync();
                check(Until(() => Side().Contains(Text.T("online.signInNeeded"))) && Side().Contains(Text.T("online.waitingOne")), "accesso scaduto: lo dice, con la modifica che aspetta");
                save(window, "online-accesso-" + suffix);
                online.Token = (_, _) => Task.FromResult("gettone");
                Sync();
                check(Until(() => !Side().Contains(Text.T("online.signInNeeded"))) && !store.HasPending(account.Id), "rientrati: la modifica parte");

                // ---- invito
                window.ShowModule(false);
                var inbox = session.Store.Folders(account.Id).First(f => f.Kind == FolderKind.Inbox);
                var ics = CalendarChecks.Ics($"BEGIN:VEVENT\nUID:presentazione@example.com\nSEQUENCE:0\nDTSTAMP:20260701T070000Z\nORGANIZER;CN=Anna Verdi:mailto:anna@example.com\nATTENDEE;CN=Io;RSVP=TRUE:mailto:{account.Email}\nSUMMARY:Presentazione\nDTSTART:{D(2, 11):yyyyMMdd'T'HHmmss}\nDTEND:{D(2, 12):yyyyMMdd'T'HHmmss}\nEND:VEVENT", "REQUEST");
                var mail = CalendarChecks.Mail(ics, "REQUEST", "anna@example.com", false);
                using var ms = new MemoryStream();
                mail.WriteTo(ms);
                var uid = session.Store.AddLocal(inbox.Id, new MessageHeader(0, "<online-1@example.com>", null, mail.Subject!, "Anna Verdi", "anna@example.com", account.Email, "", DateTimeOffset.Now.AddDays(1), false, false, false, ms.Length, false, "Ciao"), ms.ToArray(), "Ciao");
                window.OpenFolderForChecks(inbox); window.RefreshAll(); Wait();
                window.SelectForChecks(session.Store.Messages(inbox.Id).First(r => r.Uid == uid));
                InviteCard? Card() => window.ReadingForChecks.GetVisualDescendants().OfType<InviteCard>().FirstOrDefault(c => c.IsVisible);
                check(Until(() => Card()?.TextForChecks.Contains(Text.T("invite.pending")) == true), "l'invito è già nel calendario online, senza risposta");
                save(window, "online-invito-" + suffix);
                graph.Before = _ => throw new HttpRequestException("senza rete");
                Click(Card()!.ButtonsForChecks.First(b => Equals(b.Content, Text.T("invite.accept"))));
                check(Until(() => Card()!.TextForChecks.Contains(Text.T("invite.needsNetwork"))) && session.SentForChecks == null, "senza rete lo dice, e non cambia niente");
                graph.Before = null;
                Click(Card()!.ButtonsForChecks.First(b => Equals(b.Content, Text.T("invite.accept"))));
                check(Until(() => Card()!.TextForChecks.Contains(Text.T("invite.accepted"))) && graph.Log.Any(l => l.Contains("/accept")) && session.SentForChecks == null && Found("Presentazione").Response == InviteResponse.Accepted, "accettato online, senza una seconda mail");

                // ---- scollegare
                online.Disconnect(account);
                window.ShowModule(true);
                check(store.Calendars().Count == 1 && Until(() => Block("Solo sul computer") != null && Block("Revisione budget") == null && page.ConnectForChecks.IsVisible), "scollegato: resta quello del computer");
                check(!window.GetVisualDescendants().OfType<TextBlock>().Any(t => t.IsEffectivelyVisible && new[] { "online.", "notice.", "calendar.", "event.", "meeting." }.Any(k => (t.Text ?? "").StartsWith(k))), "nessun testo mancante");
            }
            finally
            {
                foreach (var w in window.OwnedWindows.ToList()) w.Close();
                account.Auth = auth;
                window.CloseForReopen();
                Dispatcher.UIThread.RunJobs();
                session.DisposeAsync().AsTask().Wait(3000);
                (settings.CalendarView, settings.LastCalendar, settings.DefaultReminder, settings.Conversations) = before;
            }
        }
    }
}
