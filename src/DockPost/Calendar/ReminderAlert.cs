using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using DockPost.Engine.Calendars;
using DockPost.Mail;
using DockPost.Views;
using DockStudio.Core.Localization;
using static DockPost.Text;

namespace DockPost.Calendars
{
    /// <summary>
    /// Promemoria sul desktop, in basso a destra come l'avviso della posta nuova. Resta finché non si risponde: Apri,
    /// Posticipa o Ignora. Più promemoria insieme stanno nello stesso avviso. Non prende lo stato attivo.
    /// </summary>
    public sealed class ReminderAlert : Window
    {
        private readonly StackPanel _rows = new() { Spacing = 10 };
        private readonly CalendarStore _store;
        private readonly Action<EventItem> _open;
        private readonly Func<DateTimeOffset> _now;

        internal static ReminderAlert? Current { get; private set; }
        public IReadOnlyList<EventItem> Items { get; private set; } = Array.Empty<EventItem>();

        private ReminderAlert(CalendarStore store, Action<EventItem> open, Func<DateTimeOffset> now)
        {
            _store = store;
            _open = open;
            _now = now;
            Title = "DockPost";
            Icon = AppInfo.Icon;
            WindowDecorations = WindowDecorations.None;
            CanResize = false;
            ShowInTaskbar = false;
            ShowActivated = false;
            Topmost = true;
            Width = 380;
            SizeToContent = SizeToContent.Height;
            WindowStartupLocation = WindowStartupLocation.Manual;
            Classes.Add("dock");
            MainWindow.AddFlatStyles(Styles);
            var frame = new Border
            {
                Padding = new Thickness(14, 12), BorderThickness = new Thickness(1),
                Child = new ScrollViewer { MaxHeight = 420, Content = _rows, HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled },
            };
            frame.Bind(Border.BackgroundProperty, frame.GetResourceObservable("DockSurface"));
            frame.Bind(Border.BorderBrushProperty, frame.GetResourceObservable("DockLine"));
            Content = frame;
            Opened += (_, _) => Place();
            PropertyChanged += (_, e) => { if (e.Property == ClientSizeProperty && IsVisible) Place(); };
            Closed += (_, _) => { if (Current == this) Current = null; };
        }

        private void Place()
        {
            var screen = Screens.Primary ?? Screens.All.FirstOrDefault();
            if (screen == null) return;
            var size = FrameSize ?? ClientSize;
            if (size.Width >= 1 && size.Height >= 1) Position = NewMailAlert.Corner(screen.WorkingArea, size, screen.Scaling);
        }

        /// <summary>Quanto spazio occupa in basso a destra (0: non c'è): l'avviso della posta nuova si mette sopra.</summary>
        internal static double Occupied => Current is { IsVisible: true } a ? (a.FrameSize ?? a.ClientSize).Height + 8 : 0;

        /// <summary>Mostra (o aggiorna, o chiude) l'avviso con i promemoria da vedere adesso.</summary>
        public static ReminderAlert? Update(CalendarStore store, IReadOnlyList<EventItem> due, Action<EventItem> open, Func<DateTimeOffset>? now = null)
        {
            if (due.Count == 0) { Current?.Close(); return null; }
            var alert = Current ?? (Current = new ReminderAlert(store, open, now ?? (() => DateTimeOffset.Now)));
            alert.Fill(due);
            if (!alert.IsVisible) alert.Show();
            return alert;
        }

        private void Fill(IReadOnlyList<EventItem> due)
        {
            Items = due;
            _rows.Children.Clear();
            var heading = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { Icons.Glyph(Icons.Reminder, 14, new SolidColorBrush(AppInfo.Accent)), new TextBlock { Text = "DockPost · " + T("reminder.title"), FontSize = 11, Opacity = 0.7 } } };
            _rows.Children.Add(heading);
            foreach (var item in due) _rows.Children.Add(Row(item));
            if (due.Count > 1)
            {
                var all = new Button { Content = T("reminder.dismissAll"), Classes = { "flat" }, HorizontalAlignment = HorizontalAlignment.Right };
                all.Click += (_, _) => Answer(due.ToArray(), i => _store.Dismiss(i));
                _rows.Children.Add(all);
            }
            AutomationProperties.SetName(this, T("reminder.title") + ": " + string.Join(", ", due.Select(i => i.Title)));
        }

        private Control Row(EventItem item)
        {
            var title = item.Title.Length > 0 ? item.Title : T("event.untitled");
            var text = new StackPanel { Spacing = 1 };
            text.Children.Add(new TextBlock { Text = title, FontWeight = FontWeight.SemiBold, FontSize = 14, TextTrimming = TextTrimming.CharacterEllipsis });
            var local = DateTime.SpecifyKind(TimeZoneInfo.ConvertTime(_now(), _store.Zone).DateTime, DateTimeKind.Unspecified);
            text.Children.Add(new TextBlock { Text = When(item, local), TextWrapping = TextWrapping.Wrap });
            if (item.Location.Length > 0) text.Children.Add(new TextBlock { Text = item.Location, Opacity = 0.75, TextTrimming = TextTrimming.CharacterEllipsis });

            var open = new Button { Content = T("event.open"), Padding = new Thickness(12, 4) };
            open.Click += (_, _) => { Answer(new[] { item }, i => _store.Dismiss(i)); _open(item); };
            var snooze = new Button { Content = Icons.Label(Icons.Clock, T("reminder.snooze"), true), Padding = new Thickness(10, 4) };
            var menu = new MenuFlyout();
            foreach (var minutes in new[] { 5, 15, 60 })
            {
                var i = new MenuItem { Header = minutes == 60 ? T("reminder.snoozeHour") : F("reminder.snoozeMinutes", minutes) };
                i.Click += (_, _) => Snooze(item, minutes);
                menu.Items.Add(i);
            }
            snooze.Flyout = menu;
            var dismiss = new Button { Content = T("reminder.dismiss"), Padding = new Thickness(12, 4) };
            dismiss.Click += (_, _) => Answer(new[] { item }, i => _store.Dismiss(i));
            foreach (var (b, key) in new[] { (open, "event.open"), (snooze, "reminder.snooze"), (dismiss, "reminder.dismiss") }) AutomationProperties.SetName(b, T(key) + ": " + title);
            return new StackPanel { Spacing = 8, Children = { text, new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Children = { open, snooze, dismiss } } } };
        }

        internal void Snooze(EventItem item, int minutes) => Answer(new[] { item }, i => _store.Snooze(i, _now().AddMinutes(minutes)));

        private void Answer(IReadOnlyList<EventItem> items, Action<EventItem> action)
        {
            try { foreach (var i in items) action(i); }
            catch (Exception) { /* non salvato: il promemoria tornerà */ }
            var rest = Items.Except(items).ToList();
            if (rest.Count == 0) Close(); else Fill(rest);
        }

        /// <summary>"tra 15 minuti · 15:00 – 16:00", "adesso", "cominciato alle 9:00", "era ieri".</summary>
        internal static string When(EventItem i, DateTime now)
        {
            var c = Languages.Culture;
            var hours = MainWindow.FormatTime(i.Start) + (i.End > i.Start && i.End.Date == i.Start.Date ? " – " + MainWindow.FormatTime(i.End) : "");
            if (i.AllDay) return EventBlock.Describe(i);
            double minutes = Math.Ceiling((i.Start - now).TotalMinutes);
            if (minutes is > 0 and < 60) return (minutes == 1 ? T("reminder.inOne") : F("reminder.in", minutes)) + " · " + hours;
            var day = i.Start.Date == now.Date ? T("calendar.today").ToLower(c) : i.Start.ToString("dddd d MMMM", c);
            if (minutes > 0) return day + ", " + hours;
            if (minutes > -1) return T("reminder.now") + " · " + hours;
            return (i.End > now ? T("reminder.started") : T("reminder.over")) + " · " + day + ", " + hours;
        }

        internal void OpenForChecks(EventItem item) { Answer(new[] { item }, i => _store.Dismiss(i)); _open(item); }
        internal void DismissForChecks(EventItem item) => Answer(new[] { item }, i => _store.Dismiss(i));
    }

    /// <summary>
    /// Controlla i promemoria mentre DockPost è attivo, anche a finestra chiusa: ogni venti secondi e quando il
    /// calendario cambia. La lettura è fuori dal filo dell'interfaccia.
    /// </summary>
    internal sealed class ReminderWatch
    {
        private readonly MailSession _mail;
        private readonly Action<EventItem> _open;
        private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(20) };
        private bool _checking, _listening;

        public ReminderWatch(MailSession mail, Action<EventItem> open)
        {
            _mail = mail;
            _open = open;
            _timer.Tick += (_, _) => Check();
        }

        public void Start()
        {
            _timer.Start();
            // dopo l'apertura della finestra, per non rallentare l'avvio
            DispatcherTimer.RunOnce(Check, TimeSpan.FromSeconds(3));
        }

        private async void Check()
        {
            if (_checking) return;
            _checking = true;
            try
            {
                var due = await Task.Run(() => _mail.Calendar.DueReminders(DateTimeOffset.Now));
                if (!_listening) { _mail.Calendar.Changed += () => Dispatcher.UIThread.Post(Check, DispatcherPriority.Background); _listening = true; }
                if (due.Count == 0 && ReminderAlert.Current == null) return;
                // lo stesso elenco: l'avviso aperto non si ridisegna sotto il mouse, tranne quando i minuti cambiano
                if (ReminderAlert.Current is { IsPointerOver: true } shown && shown.Items.SequenceEqual(due)) return;
                ReminderAlert.Update(_mail.Calendar, due, _open);
            }
            catch (Exception) { /* un calendario illeggibile lo dice la sua pagina: si riprova al prossimo giro */ }
            finally { _checking = false; }
        }
    }
}
