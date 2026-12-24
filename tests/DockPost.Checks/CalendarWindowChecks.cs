using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.VisualTree;
using DockPost.Calendars;
using DockPost.Engine.Calendars;
using DockPost.Views;

namespace DockPost.Checks
{
    /// <summary>Il modulo Calendario con mouse e tastiera: viste, creare, spostare, serie, importare.</summary>
    internal static class CalendarWindowChecks
    {
        /// <summary>Appuntamenti di prova nella settimana di oggi.</summary>
        internal static void Fill(CalendarStore store, DateTime monday)
        {
            var work = store.Calendars()[0];
            var home = store.AddCalendar("Personale", "#6B45C6");
            void Add(CalendarInfo c, string title, double from, double hours, string location = "", ShowAs show = ShowAs.Busy, RepeatKind repeat = RepeatKind.None, bool allDay = false) =>
                store.Save(new EventEdit
                {
                    CalendarId = c.Id, Title = title, Location = location, Start = monday.AddHours(from), End = monday.AddHours(from + hours), AllDay = allDay, ShowAs = show,
                    ReminderMinutes = allDay ? null : 15, Repeat = new RepeatRule(repeat, Array.Empty<DayOfWeek>()),
                });
            Add(work, "Riunione di reparto", 9, 1, "Sala piccola", repeat: RepeatKind.Weekly);
            Add(work, "Revisione preventivo", 24 + 10, 1.5, "Ufficio");
            Add(work, "Telefonata con Anna", 24 + 10.5, 0.5, show: ShowAs.Tentative);
            Add(home, "Dentista", 48 + 15, 1);
            Add(work, "Consegna progetto", 72 + 11, 2, show: ShowAs.Away);
            Add(home, "Palestra", 96 + 8, 1, show: ShowAs.Free);
            Add(work, "Fiera", 48, 48, "Verona", allDay: true);
        }

        public static void Windows(Action<bool, string> check, Action pump, Action<Window, string> save, string suffix, Func<string, string> temp)
        {
            var settings = App.Settings;
            var before = (settings.CalendarView, settings.LastCalendar, settings.DefaultReminder);
            settings.CalendarView = "WorkWeek";
            settings.LastCalendar = null;
            settings.DefaultReminder = 15;
            var session = App.CreateSession(new StartOptions(true, Automatic: false));
            var window = new MainWindow(session, new StartOptions(true, Automatic: false)) { Width = 1440, Height = 900 };
            window.Show();
            // la pagina legge gli appuntamenti fuori dal filo dell'interfaccia: si aspetta che arrivino
            void Step() { Avalonia.Threading.Dispatcher.UIThread.RunJobs(); Thread.Sleep(5); }
            void Wait() { for (int i = 0; i < 12; i++) Step(); }
            bool Until(Func<bool> done) { for (int i = 0; i < 300 && !done(); i++) Step(); return done(); }
            void Key_(Key key, PhysicalKey physical, RawInputModifiers mods = RawInputModifiers.None, string? text = null) { window.KeyPress(key, mods, physical, text); Wait(); }
            T? Dialog<T>() where T : Window { Until(() => window.OwnedWindows.OfType<T>().Any()); return window.OwnedWindows.OfType<T>().FirstOrDefault(); }
            try
            {
                Wait();
                check(window.CalendarForChecks == null, "all'avvio si vede la posta");
                Key_(Key.D2, PhysicalKey.Digit2, RawInputModifiers.Control);
                var page = window.CalendarForChecks!;
                check(page != null && page.IsVisible && page.View == CalendarView.WorkWeek, "Ctrl+2: calendario, settimana lavorativa");
                var store = session.Calendar;
                check(store.Calendars().Count == 1, "il primo calendario c'è già");
                // una settimana qualsiasi lontana da oggi: i controlli danno lo stesso risultato in ogni giorno
                var monday = CalendarPage.Period(CalendarView.WorkWeek, DateTime.Today).First;
                Fill(store, monday);
                page!.Go(monday.AddDays(1));
                EventBlock? Block(string title) => page.Surface.BlocksForChecks.FirstOrDefault(b => b.Item.Title == title && !b.Classes.Contains("ghost"));
                IReadOnlyList<EventItem> Found(string title, int days = 5) => store.Occurrences(monday, monday.AddDays(days)).Where(i => i.Title == title).ToList();
                check(Until(() => Block("Dentista") != null && page.CalendarsForChecks.Children.Count == 2), "gli appuntamenti si vedono");
                Wait();
                check(!window.GetVisualDescendants().OfType<TextBlock>().Any(t => t.IsEffectivelyVisible && (t.Text ?? "").StartsWith("calendar.")), "nessun testo mancante");
                save(window, "calendario-settimana-" + suffix);

                var (a, b) = (Block("Revisione preventivo")!, Block("Telefonata con Anna")!);
                double X(Control c) => c.TranslatePoint(default, window)!.Value.X;
                check(X(b) >= X(a) + a.Bounds.Width - 1 && Math.Abs(a.Bounds.Width - b.Bounds.Width) < 2, "due appuntamenti sovrapposti: affiancati");
                check(Block("Fiera")!.Bounds.Width > page.TimeForChecks.Bounds.Width / 3 && Block("Fiera")!.Bounds.Height < 30, "due giornate intere: una striscia in alto");
                check(page.TimeForChecks.ScrollForChecks.Offset.Y is > 7 * TimeGrid.HourHeight and < 9 * TimeGrid.HourHeight, "si apre sulle ore di lavoro");

                Point At(Control c, double x, double y) => c.TranslatePoint(new Point(x, y), window)!.Value;
                void Drag(Point from, Point to, bool release = true)
                {
                    window.MouseMove(from); window.MouseDown(from, MouseButton.Left); Wait();
                    window.MouseMove(new Point((from.X + to.X) / 2, (from.Y + to.Y) / 2), RawInputModifiers.LeftMouseButton); window.MouseMove(to, RawInputModifiers.LeftMouseButton); Wait();
                    if (release) { window.MouseUp(to, MouseButton.Left); Wait(); }
                }

                // trascinare: un'ora dopo
                var d = Block("Dentista")!;
                Drag(At(d, 20, 10), At(d, 20, 10 + TimeGrid.HourHeight));
                check(Until(() => Found("Dentista").Single().Start == monday.AddHours(48 + 16)), "trascinato: un'ora dopo");
                Until(() => Block("Dentista")!.Item.Start == monday.AddHours(48 + 16)); Wait();
                d = Block("Dentista")!;
                Drag(At(d, 20, 10), At(d, 20 + d.Bounds.Width, 10), release: false);
                check(page.Surface.DraggingForChecks, "mentre si trascina si vede dove va");
                Key_(Key.Escape, PhysicalKey.Escape);
                window.MouseUp(At(d, 20 + d.Bounds.Width, 10), MouseButton.Left); Wait();
                check(!page.Surface.DraggingForChecks && Found("Dentista").Single().Start == monday.AddHours(48 + 16), "Esc: resta dov'era");
                d = Block("Dentista")!;
                Drag(At(d, 20, d.Bounds.Height - 3), At(d, 20, d.Bounds.Height - 3 + TimeGrid.HourHeight / 2));
                check(Until(() => Found("Dentista").Single().Length == TimeSpan.FromMinutes(90)), "bordo in basso: mezz'ora in più");
                page.Surface.Focus();
                Key_(Key.Z, PhysicalKey.Z, RawInputModifiers.Control);
                Key_(Key.Z, PhysicalKey.Z, RawInputModifiers.Control);
                check(Found("Dentista").Single() is { } undone && undone.Start == monday.AddHours(48 + 15) && undone.Length == TimeSpan.FromHours(1), "Ctrl+Z due volte: come prima");

                // serie: solo questo
                Until(() => Block("Riunione di reparto") != null); Wait();
                var m = Block("Riunione di reparto")!;
                Drag(At(m, 20, 10), At(m, 20, 10 + TimeGrid.HourHeight * 2));
                var scope = Dialog<ScopeWindow>();
                check(scope != null, "una serie: chiede se vale solo per questo");
                if (scope != null) { save(scope, "calendario-serie-" + suffix); scope.PickForChecks(false); }
                check(Until(() => Found("Riunione di reparto", 14) is [{ } one, { } two] && one.Start == monday.AddHours(11) && two.Start == monday.AddDays(7).AddHours(9)), "solo questo: la settimana dopo resta alle 9");

                // creare scrivendo il titolo su un'ora libera
                Wait();
                var grid = page.TimeForChecks;
                var free = Block("Consegna progetto")!;
                var click = At(free, 20, -TimeGrid.HourHeight * 0.7);
                window.MouseMove(click); window.MouseDown(click, MouseButton.Left); window.MouseUp(click, MouseButton.Left); Wait();
                check(grid.Slot is { AllDay: false } slot && slot.Start == monday.AddHours(72 + 10), "clic su un'ora libera: scelta (" + grid.Slot + ")");
                window.KeyTextInput("P"); Wait();
                var editor = Dialog<EventWindow>();
                check(editor?.TitleForChecks.Text == "P", "scrivendo si apre l'appuntamento con quel titolo");
                if (editor != null)
                {
                    editor.TitleForChecks.Text = "Prova nuova";
                    editor.StartTimeForChecks.Text = "9.15";
                    Wait();
                    check(EventWindow.ParseTime(editor.EndTimeForChecks.Text) == new TimeSpan(9, 45, 0), "cambiando l'inizio la durata resta");
                    editor.EndTimeForChecks.Text = "25:00";
                    editor.SaveForChecks();
                    check(editor.IsVisible && editor.ErrorForChecks.Length > 0, "ora impossibile: lo dice e non salva");
                    editor.EndTimeForChecks.Text = "8";
                    editor.SaveForChecks();
                    check(editor.IsVisible && editor.ErrorForChecks.Length > 0, "fine prima dell'inizio: lo dice");
                    editor.EndTimeForChecks.Text = "1030";
                    editor.RepeatForChecks.SelectedIndex = 3;
                    Wait();
                    save(editor, "calendario-appuntamento-" + suffix);
                    editor.RepeatForChecks.SelectedIndex = 0;
                    editor.SaveForChecks();
                    Wait();
                }
                check(Until(() => Found("Prova nuova").Count == 1) && Found("Prova nuova")[0] is { ReminderMinutes: 15 } made && made.Start == monday.AddHours(72 + 9.25) && made.End == monday.AddHours(72 + 10.5), "salvato, con il promemoria predefinito");

                // Canc e Ctrl+Z
                Until(() => Block("Prova nuova") != null); Wait();
                var n = Block("Prova nuova")!;
                click = At(n, 20, 10);
                window.MouseMove(click); window.MouseDown(click, MouseButton.Left); window.MouseUp(click, MouseButton.Left); Wait();
                check(page.Selected?.Title == "Prova nuova", "clic: scelto");
                Key_(Key.Delete, PhysicalKey.Delete);
                check(Until(() => Found("Prova nuova").Count == 0), "Canc: eliminato");
                Key_(Key.Z, PhysicalKey.Z, RawInputModifiers.Control);
                check(Until(() => Found("Prova nuova").Count == 1), "Ctrl+Z: tornato");

                // le frecce scelgono l'ora
                page.Surface.Select(null);
                page.Surface.SelectSlot(new Slot(monday.AddHours(9), monday.AddHours(9.5), false));
                page.Surface.Focus();
                Key_(Key.Down, PhysicalKey.ArrowDown);
                Key_(Key.Right, PhysicalKey.ArrowRight);
                Key_(Key.Down, PhysicalKey.ArrowDown, RawInputModifiers.Shift);
                check(page.Surface.Slot is { } moved && moved.Start == monday.AddHours(24 + 9.5) && moved.End == monday.AddHours(24 + 10.5), "frecce e Maiusc: giorno, ora e durata");

                // viste
                foreach (var (view, days, name) in new[] { (CalendarView.Day, 1, "giorno"), (CalendarView.Week, 7, "sette-giorni"), (CalendarView.Month, 28, "mese") })
                {
                    page.Go(monday.AddDays(1), view);
                    check(Until(() => page.Surface.Days >= days && page.Surface.BlocksForChecks.Any(x => x.Item.Title == "Revisione preventivo")) && page.Surface.Days % days % 7 == 0, "vista " + name);
                    Wait();
                    if (view != CalendarView.Week) save(window, "calendario-" + name + "-" + suffix);
                }
                var cell = Block("Dentista");
                if (cell != null)
                {
                    Drag(At(cell, 20, 8), At(cell, 20, 8) - new Point(cell.Bounds.Width, 0));
                    check(Until(() => Found("Dentista").Single().Start == monday.AddHours(24 + 15)), "nel mese: trascinato al giorno prima, stessa ora");
                }
                else check(false, "Dentista nel mese");

                // schede della posta e ritorno
                check(!window.GetVisualDescendants().OfType<Button>().Any(x => x.Classes.Contains("tab") && x.IsVisible && Equals(x.Content, Text.T("menu.sendReceive"))), "nel calendario non c'è Invia/Ricevi");
                window.Width = 1000; Wait();
                save(window, "calendario-stretto-" + suffix);
                window.Width = 1440;
                Key_(Key.D1, PhysicalKey.Digit1, RawInputModifiers.Control);
                check(window.CalendarForChecks == null && window.MessageCount > 0, "Ctrl+1: di nuovo la posta");

                // importare un file
                var ics = CalendarChecks.Ics("BEGIN:VEVENT\nUID:i1\nSUMMARY:Dal file\nDTSTART:20260706T070000Z\nDTEND:20260706T080000Z\nEND:VEVENT", extra: "X-WR-CALNAME:Vecchio Outlook\n");
                var import = new IcsWindow(store, ics, store.Read(ics), "file");
                import.Show(); Wait();
                import.TargetForChecks.SelectedIndex = import.TargetForChecks.ItemCount - 1;
                save(import, "calendario-importa-" + suffix);
                import.ImportForChecks!.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
                check(Until(() => import.Done) && store.Calendars().Any(c => c.Name == "Vecchio Outlook" && store.CountEvents(c.Id) == 1), "importato in un calendario nuovo");
                import.Close();
            }
            finally
            {
                foreach (var w in window.OwnedWindows.ToList()) w.Close();
                window.CloseForReopen();
                pump();
                session.DisposeAsync().AsTask().Wait(3000);
                (settings.CalendarView, settings.LastCalendar, settings.DefaultReminder) = before;
            }
        }
    }
}
