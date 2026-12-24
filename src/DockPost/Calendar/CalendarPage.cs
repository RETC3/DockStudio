using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using DockPost.Engine.Calendars;
using DockPost.Mail;
using DockPost.Views;
using DockStudio.Core.Localization;
using static DockPost.Text;

namespace DockPost.Calendars
{
    /// <summary>
    /// Il modulo Calendario: a sinistra il piccolo mese e i calendari, a destra il periodo scelto. Gli appuntamenti
    /// si leggono fuori dal filo dell'interfaccia, solo quelli del periodo mostrato.
    /// </summary>
    public sealed class CalendarPage : UserControl
    {
        private readonly MailSession _mail;
        private readonly Window _owner;
        private readonly Action<string> _status;
        private readonly MiniMonth _mini = new();
        private readonly StackPanel _list = new() { Spacing = 0 };
        private readonly TextBlock _title = new() { FontSize = 20, FontWeight = FontWeight.SemiBold, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
        private readonly TextBlock _error = new() { Classes = { "error" }, IsVisible = false, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(14, 0, 14, 8) };
        private readonly TimeGrid _time = new();
        private readonly MonthGrid _month = new();
        private int _reload;
        private bool _reloadQueued;
        private EventItem? _reveal;

        private CalendarStore Store => _mail.Calendar;

        /// <summary>Il giorno attorno a cui si costruisce la vista.</summary>
        public DateTime Date { get; private set; } = DateTime.Today;
        public CalendarView View { get; private set; }
        public event Action? StateChanged;

        public CalendarSurface Surface => View == CalendarView.Month ? _month : _time;
        public EventItem? Selected => Surface.Selected;

        public CalendarPage(MailSession mail, Window owner, Control modules, Action<string> status)
        {
            _mail = mail;
            _owner = owner;
            _status = status;
            View = Enum.TryParse<CalendarView>(App.Settings.CalendarView, out var v) ? v : CalendarView.WorkWeek;

            foreach (var s in new CalendarSurface[] { _time, _month })
            {
                s.SelectionChanged += () => StateChanged?.Invoke();
                s.Opened += async i => await Open(i);
                s.Created += async slot => await New(slot);
                s.Moved += async (i, from, to) => await Move(i, from, to);
                s.MenuRequested += ShowMenu;
                s.DayRequested += day => Go(day, CalendarView.Day);
            }
            _mini.Picked += day => Go(day);

            var back = MainWindow.FlatButton(Icons.ChevronLeft, null, () => Step(-1), tip: T("calendar.previous"));
            var next = MainWindow.FlatButton(Icons.ChevronRight, null, () => Step(1), tip: T("calendar.next"));
            var today = new Button { Content = T("calendar.today"), Padding = new Thickness(12, 4), VerticalAlignment = VerticalAlignment.Center };
            today.Click += (_, _) => Go(DateTime.Today);
            foreach (var b in new[] { back, next }) AutomationProperties.SetName(b, (string)ToolTip.GetTip(b)!);
            _title.Margin = new Thickness(10, 0, 0, 0);
            var head = new DockPanel { Margin = new Thickness(10, 8, 10, 6) };
            foreach (var c in new Control[] { today, back, next }) { DockPanel.SetDock(c, Dock.Left); head.Children.Add(c); }
            head.Children.Add(_title);

            var main = new DockPanel();
            DockPanel.SetDock(head, Dock.Top);
            DockPanel.SetDock(_error, Dock.Top);
            main.Children.Add(head);
            main.Children.Add(_error);
            main.Children.Add(new Panel { Children = { _time, _month } });

            var add = MainWindow.FlatButton(Icons.Add, T("calendar.newCalendar"), async () => await EditCalendar(null));
            add.HorizontalAlignment = HorizontalAlignment.Left;
            var side = new StackPanel { Spacing = 10, Margin = new Thickness(12, 10) };
            side.Children.Add(_mini);
            side.Children.Add(new TextBlock { Text = T("calendar.mine"), FontWeight = FontWeight.SemiBold, Margin = new Thickness(2, 6, 0, 0) });
            side.Children.Add(_list);
            side.Children.Add(add);
            var left = new DockPanel();
            DockPanel.SetDock(modules, Dock.Bottom);
            left.Children.Add(modules);
            left.Children.Add(new ScrollViewer { Content = side, HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled });

            Border Card(Control c) => new() { Classes = { "card" }, Padding = new Thickness(0), ClipToBounds = true, Child = c };
            var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("240,6,*"), Margin = new Thickness(8, 0, 8, 0) };
            var leftCard = Card(left);
            var mainCard = Card(main);
            Grid.SetColumn(mainCard, 2);
            grid.Children.Add(leftCard);
            grid.Children.Add(mainCard);
            Content = grid;

            AddHandler(TextInputEvent, OnTyped, RoutingStrategies.Bubble);
            AttachedToVisualTree += (_, _) => { Store.Changed += QueueReload; Reload(); };
            DetachedFromVisualTree += (_, _) => Store.Changed -= QueueReload;
        }

        // ---- Periodo -------------------------------------------------------------------------------------

        public static DateTime WeekStart(DateTime day)
        {
            var first = Languages.Culture.DateTimeFormat.FirstDayOfWeek;
            return day.Date.AddDays(-(((int)day.DayOfWeek - (int)first + 7) % 7));
        }

        /// <summary>Primo giorno mostrato e quanti giorni.</summary>
        internal static (DateTime First, int Days) Period(CalendarView view, DateTime date)
        {
            switch (view)
            {
                case CalendarView.Day: return (date.Date, 1);
                case CalendarView.Week: return (WeekStart(date), 7);
                case CalendarView.WorkWeek:
                    var week = WeekStart(date);
                    while (week.DayOfWeek != DayOfWeek.Monday) week = week.AddDays(1);
                    return (week, 5);
                default:
                    var month = new DateTime(date.Year, date.Month, 1);
                    var first = WeekStart(month);
                    int days = (month.AddMonths(1) - first).Days;
                    return (first, (days + 6) / 7 * 7);
            }
        }

        public void Go(DateTime date, CalendarView? view = null)
        {
            Date = date.Date;
            if (view is { } v && v != View)
            {
                Surface.Select(null);
                View = v;
                App.Settings.CalendarView = v.ToString();
                App.SettingsStore.Save(App.Settings);
            }
            Reload();
            StateChanged?.Invoke();
        }

        public void Step(int by) => Go(View switch
        {
            CalendarView.Day => Date.AddDays(by),
            CalendarView.Month => new DateTime(Date.Year, Date.Month, 1).AddMonths(by),
            _ => Date.AddDays(7 * by),
        });

        private void QueueReload()
        {
            if (_reloadQueued) return;
            _reloadQueued = true;
            Dispatcher.UIThread.Post(() => { _reloadQueued = false; Reload(); }, DispatcherPriority.Background);
        }

        private async void Reload()
        {
            int turn = ++_reload;
            var (first, days) = Period(View, Date);
            _title.Text = PeriodTitle(first, days);
            _mini.Show(Date, first, first.AddDays(days));
            _time.IsVisible = View != CalendarView.Month;
            _month.IsVisible = View == CalendarView.Month;
            try
            {
                var (calendars, items) = await Task.Run(() =>
                {
                    var all = Store.Calendars();
                    return (all, Store.Occurrences(first, first.AddDays(days), all.Where(c => c.Visible).Select(c => c.Id).ToList()));
                });
                if (turn != _reload) return;
                _error.IsVisible = false;
                ShowCalendars(calendars);
                _month.Month = Date;
                Surface.Show(first, days, items, calendars.ToDictionary(c => c.Id, c => ColorOf(c)));
                if (_reveal is { } wanted && items.FirstOrDefault(i => i.CalendarId == wanted.CalendarId && i.Uid == wanted.Uid && i.Key == wanted.Key) is { } found)
                {
                    Surface.Select(found);
                    if (View != CalendarView.Month && !found.AllDay) _time.Reveal(found.Start);
                }
                _reveal = null;
                StateChanged?.Invoke();
            }
            catch (Exception ex)
            {
                if (turn != _reload) return;
                _error.Text = F("calendar.unreadable", ex.Message);
                _error.IsVisible = true;
            }
        }

        private static Color ColorOf(CalendarInfo c) => Color.TryParse(c.Color, out var color) ? color : AppInfo.Accent;

        private string PeriodTitle(DateTime first, int days)
        {
            var c = Languages.Culture;
            string Upper(string s) => s.Length == 0 ? s : char.ToUpper(s[0], c) + s[1..];
            if (View == CalendarView.Month) return Upper(Date.ToString("MMMM yyyy", c));
            if (days == 1) return Upper(first.ToString("D", c));
            var last = first.AddDays(days - 1);
            var from = first.Month == last.Month ? first.Day.ToString(c) : first.ToString(first.Year == last.Year ? "d MMMM" : "d MMMM yyyy", c);
            return from + " – " + last.ToString("d MMMM yyyy", c);
        }

        /// <summary>Va al giorno di un appuntamento e lo sceglie (dal promemoria o da un invito).</summary>
        public void Reveal(EventItem item)
        {
            _reveal = item;
            Go(item.Start.Date);
        }

        // ---- Calendari -----------------------------------------------------------------------------------

        private void ShowCalendars(IReadOnlyList<CalendarInfo> calendars)
        {
            _list.Children.Clear();
            foreach (var c in calendars)
            {
                var check = new CheckBox
                {
                    IsChecked = c.Visible, MinHeight = 0, Padding = new Thickness(6, 4),
                    Content = new StackPanel
                    {
                        Orientation = Orientation.Horizontal, Spacing = 8,
                        Children = { MainWindow.Swatch(c.Color), new TextBlock { Text = c.Name, TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = 122, VerticalAlignment = VerticalAlignment.Center } },
                    },
                };
                AutomationProperties.SetName(check, c.Name);
                check.IsCheckedChanged += (_, _) => Try(() => Store.UpdateCalendar(c with { Visible = check.IsChecked == true }));
                var more = MainWindow.FlatButton(Icons.More, null, null, tip: T("calendar.options"));
                AutomationProperties.SetName(more, T("calendar.options") + ": " + c.Name);
                more.Padding = new Thickness(6, 3);
                var menu = new MenuFlyout();
                void Item(string text, Func<Task> run, bool enabled = true)
                {
                    var i = new MenuItem { Header = text, IsEnabled = enabled };
                    i.Click += async (_, _) => await run();
                    menu.Items.Add(i);
                }
                Item(T("calendar.edit"), () => EditCalendar(c));
                Item(T("calendar.export"), () => Export(c));
                Item(T("calendar.delete"), () => DeleteCalendar(c), calendars.Count > 1);
                more.Flyout = menu;
                var row = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
                Grid.SetColumn(more, 1);
                row.Children.Add(check);
                row.Children.Add(more);
                _list.Children.Add(row);
            }
        }

        public async Task EditCalendar(CalendarInfo? calendar)
        {
            var all = Store.Calendars();
            var window = new CalendarEditorWindow(calendar, all);
            if (!await window.ShowDialog<bool>(_owner)) return;
            Try(() =>
            {
                if (calendar == null) Store.AddCalendar(window.CalendarName, window.Color);
                else Store.UpdateCalendar(Store.Calendars().First(c => c.Id == calendar.Id) with { Name = window.CalendarName, Color = window.Color });
            });
        }

        private async Task DeleteCalendar(CalendarInfo calendar)
        {
            int count = Store.CountEvents(calendar.Id);
            var message = count == 0 ? F("calendar.deleteEmpty", calendar.Name) : count == 1 ? F("calendar.deleteOne", calendar.Name) : F("calendar.deleteMany", calendar.Name, count);
            if (!await new ConfirmWindow(T("calendar.delete"), message, T("action.delete")).ShowDialog<bool>(_owner)) return;
            Try(() => Store.DeleteCalendar(calendar.Id));
        }

        /// <summary>Un'azione sul calendario che non riesce si dice nella barra di stato, senza chiudere il programma.</summary>
        private bool Try(Action action)
        {
            try { action(); return true; }
            catch (Exception ex) { _status(F("calendar.failed", ex.Message)); return false; }
        }

        // ---- Appuntamenti --------------------------------------------------------------------------------

        /// <summary>Dove si crea se non si è scelto niente: la prossima ora intera di oggi, o le 9 del primo giorno mostrato.</summary>
        private Slot DefaultSlot(bool allDay)
        {
            var (first, days) = Period(View, Date);
            bool today = DateTime.Today >= first && DateTime.Today < first.AddDays(days);
            var day = today ? DateTime.Today : View == CalendarView.Month ? new DateTime(Date.Year, Date.Month, 1) : first;
            if (allDay) return new Slot(day, day.AddDays(1), true);
            var start = today ? day.AddHours(Math.Min(23, DateTime.Now.Hour + 1)) : day.AddHours(9);
            return new Slot(start, start.AddMinutes(30), false);
        }

        public async Task New(Slot? slot = null, string title = "", bool? allDay = null)
        {
            slot ??= Surface.Slot;
            if (slot == null) slot = DefaultSlot(allDay == true);
            else if (allDay == true && !slot.AllDay) slot = new Slot(slot.Start.Date, slot.Start.Date.AddDays(1), true);
            else if (allDay == false && slot.AllDay) slot = new Slot(slot.Start.Date.AddHours(9), slot.Start.Date.AddHours(9.5), false);
            IReadOnlyList<CalendarInfo> calendars;
            try { calendars = Store.Calendars(); } catch (Exception ex) { _status(F("calendar.failed", ex.Message)); return; }
            var target = calendars.FirstOrDefault(c => c.Id == App.Settings.LastCalendar) ?? calendars.FirstOrDefault(c => c.Visible) ?? calendars[0];
            var edit = new EventEdit
            {
                CalendarId = target.Id, Title = title, Start = slot.Start, End = slot.End, AllDay = slot.AllDay,
                ReminderMinutes = slot.AllDay || App.Settings.DefaultReminder < 0 ? null : App.Settings.DefaultReminder,
            };
            var window = new EventWindow(edit, calendars, isNew: true, wholeSeries: true);
            if (await window.ShowDialog<EventResult>(_owner) != EventResult.Save) return;
            if (!Try(() => Store.Save(edit))) return;
            App.Settings.LastCalendar = edit.CalendarId;
            App.SettingsStore.Save(App.Settings);
            Surface.SelectSlot(null);
            ShowIfHidden(edit.CalendarId);
            _status(T("calendar.saved"));
        }

        /// <summary>Un appuntamento salvato in un calendario nascosto sembrerebbe perso: il calendario si mostra.</summary>
        private void ShowIfHidden(string calendarId)
        {
            if (Store.Calendars().FirstOrDefault(c => c.Id == calendarId) is { Visible: false } hidden) Store.UpdateCalendar(hidden with { Visible = true });
        }

        /// <summary>Tutta la serie (true), solo questo (false) o niente (null).</summary>
        private async Task<bool?> Scope(EventItem item, string title)
        {
            if (!item.Recurring) return true;
            var window = new ScopeWindow(title, item);
            await window.ShowDialog(_owner);
            return window.WholeSeries;
        }

        public async Task Open(EventItem item, bool? wholeSeries = null)
        {
            if ((wholeSeries ?? await Scope(item, T("event.openSeries"))) is not { } whole) return;
            EventEdit? edit = null;
            if (!Try(() => edit = Store.Load(item, whole))) return;
            if (edit == null) { _status(T("calendar.gone")); Reload(); return; }
            var window = new EventWindow(edit, Store.Calendars(), isNew: false, wholeSeries: whole || !item.Recurring);
            switch (await window.ShowDialog<EventResult>(_owner))
            {
                case EventResult.Save when Try(() => Store.Save(edit, item, whole)):
                    ShowIfHidden(edit.CalendarId);
                    _status(T("calendar.saved"));
                    break;
                case EventResult.Delete: await Delete(item, whole); break;
            }
        }

        public async Task Delete(EventItem item, bool? wholeSeries = null)
        {
            if ((wholeSeries ?? await Scope(item, T("event.deleteSeries"))) is not { } whole) return;
            if (item.Response != InviteResponse.None && !await new ConfirmWindow(T("event.delete"), T("event.deleteInvited"), T("action.delete")).ShowDialog<bool>(_owner)) return;
            if (Try(() => Store.Delete(item, whole))) _status(T("calendar.deleted"));
        }

        public async Task Move(EventItem item, DateTime start, DateTime end)
        {
            if (item.Response != InviteResponse.None) { _status(T("event.organizerDecides")); return; }
            if (await Scope(item, T("event.moveSeries")) is not { } whole) return;
            if (Try(() => Store.Move(item, start, end, whole))) _status(T("calendar.moved"));
        }

        public void Undo()
        {
            bool done = false;
            if (Try(() => done = Store.Undo())) _status(T(done ? "calendar.undone" : "calendar.nothingToUndo"));
        }

        private void ShowMenu(EventBlock block)
        {
            var menu = new MenuFlyout();
            var open = new MenuItem { Header = T("event.open") };
            open.Click += async (_, _) => await Open(block.Item);
            var delete = new MenuItem { Header = T("action.delete") };
            delete.Click += async (_, _) => await Delete(block.Item);
            menu.Items.Add(open);
            menu.Items.Add(delete);
            menu.ShowAt(block, true);
        }

        // ---- File ----------------------------------------------------------------------------------------

        public static FilePickerFileType IcsType => new(T("ics.fileType")) { Patterns = new[] { "*.ics", "*.ical" } };

        public async Task Import()
        {
            var files = await _owner.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions { Title = T("ics.importTitle"), FileTypeFilter = new[] { IcsType } });
            if (files.Count == 0) return;
            try
            {
                var properties = await files[0].GetBasicPropertiesAsync();
                // non si carica in memoria un file enorme per poi rifiutarlo
                if (properties.Size > 6 * 1024 * 1024) { await IcsWindow.Problem(CalendarFileProblem.TooBig).ShowDialog(_owner); return; }
                await using var stream = await files[0].OpenReadAsync();
                using var reader = new StreamReader(stream, Encoding.UTF8);
                await ImportText(_mail, _owner, await reader.ReadToEndAsync(), Path.GetFileNameWithoutExtension(files[0].Name));
            }
            catch (Exception ex) { _status(F("calendar.failed", ex.Message)); }
        }

        /// <summary>Riepilogo del contenuto e scelta del calendario; anche per gli allegati .ics.</summary>
        internal static async Task<bool> ImportText(MailSession mail, Window owner, string text, string name)
        {
            IcsWindow window;
            try
            {
                var preview = await Task.Run(() => mail.Calendar.Read(text));
                window = new IcsWindow(mail.Calendar, text, preview, name);
            }
            catch (CalendarFileException ex) { window = IcsWindow.Problem(ex.Problem); }
            await window.ShowDialog(owner);
            return window.Done;
        }

        public async Task Export(CalendarInfo? calendar = null)
        {
            var all = Store.Calendars();
            calendar ??= all.FirstOrDefault(c => c.Id == Selected?.CalendarId) ?? all[0];
            var name = new string(calendar.Name.Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '_' : c).ToArray());
            var file = await _owner.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
            {
                Title = T("calendar.export"), DefaultExtension = "ics", SuggestedFileName = name + ".ics", FileTypeChoices = new[] { IcsType }, ShowOverwritePrompt = true,
            });
            if (file == null) return;
            try
            {
                var text = await Task.Run(() => Store.Export(calendar.Id));
                await using var stream = await file.OpenWriteAsync();
                if (stream.CanSeek) stream.SetLength(0);
                await stream.WriteAsync(new UTF8Encoding(false).GetBytes(text));
                _status(F("calendar.exported", calendar.Name));
            }
            catch (Exception ex) { _status(F("calendar.failed", ex.Message)); }
        }

        // ---- Tastiera ------------------------------------------------------------------------------------

        /// <summary>Scrivendo con un'ora scelta si comincia un appuntamento con quel titolo.</summary>
        private async void OnTyped(object? sender, TextInputEventArgs e)
        {
            if (e.Handled || Surface.Slot is not { } slot || string.IsNullOrWhiteSpace(e.Text) || e.Text.Any(char.IsControl) || e.Source is not CalendarSurface) return;
            e.Handled = true;
            await New(slot, e.Text);
        }

        public bool HandleKey(KeyEventArgs e)
        {
            var mods = e.KeyModifiers;
            bool ctrl = mods == KeyModifiers.Control;
            switch (e.Key)
            {
                case Key.N when ctrl: _ = New(); return true;
                case Key.Z when ctrl: Undo(); return true;
                case Key.Left when ctrl: Step(-1); return true;
                case Key.Right when ctrl: Step(1); return true;
                case Key.Home when ctrl: Go(DateTime.Today); return true;
                case Key.Delete when mods == KeyModifiers.None && Selected is { } item: _ = Delete(item); return true;
                case Key.Escape when mods == KeyModifiers.None:
                    if (!Surface.CancelDrag()) { Surface.Select(null); Surface.SelectSlot(null); }
                    return true;
                case Key.Enter when mods == KeyModifiers.None && e.Source is EventBlock or CalendarSurface:
                    if (Selected is { } chosen) _ = Open(chosen);
                    else if (Surface.Slot is { } slot) _ = New(slot);
                    else return false;
                    return true;
                case Key.Left or Key.Right or Key.Up or Key.Down when mods is KeyModifiers.None or KeyModifiers.Shift && e.Source is EventBlock or CalendarSurface:
                    MoveSlot(e.Key, mods == KeyModifiers.Shift);
                    return true;
                default: return false;
            }
        }

        /// <summary>Le frecce scelgono l'ora (o il giorno); con Maiusc su e giù allungano il periodo.</summary>
        private void MoveSlot(Key key, bool extend)
        {
            var now = Surface.Slot;
            if (now == null)
            {
                Surface.SelectSlot(Selected is { } s ? new Slot(s.Start, s.End > s.Start ? s.End : s.Start.AddMinutes(30), s.AllDay) : DefaultSlot(View == CalendarView.Month));
                Surface.Focus();
                return;
            }
            bool month = View == CalendarView.Month;
            var by = key switch
            {
                Key.Left => TimeSpan.FromDays(-1),
                Key.Right => TimeSpan.FromDays(1),
                Key.Up => month ? TimeSpan.FromDays(-7) : now.AllDay ? TimeSpan.Zero : TimeSpan.FromMinutes(-30),
                _ => month ? TimeSpan.FromDays(7) : now.AllDay ? TimeSpan.Zero : TimeSpan.FromMinutes(30),
            };
            Slot next;
            if (extend && key is Key.Up or Key.Down && extend && !now.AllDay)
            {
                next = now with { End = now.End + by };
                if (next.End <= next.Start || next.End > next.Start.Date.AddDays(1)) return;
            }
            else
            {
                next = now with { Start = now.Start + by, End = now.End + by };
                if (!now.AllDay && key is Key.Up or Key.Down && !now.AllDay && next.Start.Date != now.Start.Date) return;
            }
            var (first, days) = Period(View, Date);
            Surface.SelectSlot(next);
            if (next.Start < first || next.Start >= first.AddDays(days))
            {
                // nella settimana lavorativa dopo il venerdì viene il lunedì
                if (View == CalendarView.WorkWeek) Surface.SelectSlot(next = next with { Start = next.Start.AddDays(by.Days > 0 ? 2 : -2), End = next.End.AddDays(by.Days > 0 ? 2 : -2) });
                Go(next.Start.Date);
            }
            if (!month && !next.AllDay) _time.Reveal(key == Key.Down && extend ? next.End.AddMinutes(-30) : next.Start);
            Surface.Focus();
        }

        internal TimeGrid TimeForChecks => _time;
        internal MonthGrid MonthForChecks => _month;
        internal string TitleForChecks => _title.Text ?? "";
        internal StackPanel CalendarsForChecks => _list;
    }
}
