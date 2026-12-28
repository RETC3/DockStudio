using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using DockPost.Engine.Calendars;
using DockPost.Views;
using DockStudio.Core.Localization;

namespace DockPost.Calendars
{
    public enum EventResult { Cancel, Save, Delete }

    /// <summary>La finestra di un appuntamento. Scrive in <see cref="EventEdit"/> solo premendo Salva.</summary>
    public sealed class EventWindow : OrganizeWindow
    {
        private sealed record Option<TValue>(TValue Value, string Name) { public override string ToString() => Name; }

        private readonly EventEdit _edit;
        private readonly bool _locked;
        private readonly bool _readOnly, _isNew;
        private readonly TextBlock _plain = Text("", "muted");
        private readonly TextBox _title = new() { FontSize = 16 };
        private readonly TextBox _location = new();
        private readonly TextBox _notes = new() { AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, Height = 96 };
        private readonly CalendarDatePicker _startDay = Day(), _endDay = Day(), _until = Day();
        private readonly ComboBox _startTime = Time(), _endTime = Time();
        private readonly CheckBox _allDay = new();
        private readonly ComboBox _calendar = new() { MinWidth = 190 };
        private readonly ComboBox _repeat = new() { MinWidth = 190 };
        private readonly ComboBox _ends = new() { MinWidth = 150 };
        private readonly NumericUpDown _count = new() { Minimum = 1, Maximum = 999, Increment = 1, Value = 10, FormatString = "0", Width = 120 };
        private readonly StackPanel _days = new() { Orientation = Orientation.Horizontal, Spacing = 4 };
        private readonly ComboBox _reminder = new() { MinWidth = 190 };
        private readonly ComboBox _showAs = new() { MinWidth = 190 };
        private readonly TextBlock _error = new() { Classes = { "error" }, IsVisible = false, TextWrapping = TextWrapping.Wrap };
        private readonly TextBlock _exceptions = new() { Classes = { "muted" }, IsVisible = false, TextWrapping = TextWrapping.Wrap };
        private readonly StackPanel _repeatDetail = new() { Spacing = 8 };
        private readonly string _before;
        private DateTime _lastStart;
        private bool _filling = true, _closing;

        public EventWindow(EventEdit edit, IReadOnlyList<CalendarInfo> calendars, bool isNew, bool wholeSeries, int invitees = 0)
            : base(DockPost.Text.T(isNew ? "event.new" : "event.edit"))
        {
            _edit = edit;
            _isNew = isNew;
            var own = calendars.FirstOrDefault(x => x.Id == edit.CalendarId);
            _readOnly = own?.ReadOnly == true;
            _locked = edit.Response != InviteResponse.None || _readOnly;
            calendars = calendars.Where(x => !x.ReadOnly || x == own).ToList();
            Width = 620;
            var c = Languages.Culture;

            _title.Text = edit.Title;
            _title.PlaceholderText = P("event.title");
            _location.Text = edit.Location;
            _notes.Text = edit.Notes;
            _allDay.Content = P("event.allDay");
            _allDay.IsChecked = edit.AllDay;
            // la fine della giornata intera è il giorno dopo: a chi legge si mostra l'ultimo giorno compreso
            _startDay.SelectedDate = edit.Start.Date;
            _endDay.SelectedDate = edit.AllDay ? edit.End.Date.AddDays(-1) : edit.End.Date;
            _startTime.Text = MainWindow.FormatTime(edit.AllDay ? edit.Start.Date.AddHours(9) : edit.Start);
            _endTime.Text = MainWindow.FormatTime(edit.AllDay ? edit.Start.Date.AddHours(9.5) : edit.End);
            _lastStart = StartNow() ?? edit.Start;

            // due calendari possono chiamarsi uguale: si dice quale è online
            bool mixed = calendars.Any(x => x.Online);
            _calendar.ItemTemplate = new Avalonia.Controls.Templates.FuncDataTemplate<CalendarInfo>((x, _) => new TextBlock
                { Text = x == null ? "" : !mixed ? x.Name : x.Name + " · " + (x.Online ? "Microsoft" : P("event.onComputer")), TextTrimming = TextTrimming.CharacterEllipsis });
            _calendar.ItemsSource = calendars;
            _calendar.SelectedItem = calendars.FirstOrDefault(x => x.Id == edit.CalendarId) ?? calendars[0];
            // una riunione con altre persone resta nel suo calendario: spostarla la annullerebbe per tutti
            _calendar.IsEnabled = wholeSeries && !_readOnly && !(own?.Online == true && (_locked || invitees > 0));

            var repeats = new List<Option<RepeatKind>>
            {
                new(RepeatKind.None, P("repeat.none")), new(RepeatKind.Daily, P("repeat.daily")), new(RepeatKind.Workdays, P("repeat.workdays")),
                new(RepeatKind.Weekly, P("repeat.weekly")), new(RepeatKind.Monthly, P("repeat.monthly")), new(RepeatKind.Yearly, P("repeat.yearly")),
            };
            if (edit.Repeat.Kind == RepeatKind.Other) repeats.Add(new(RepeatKind.Other, P("repeat.other")));
            _repeat.ItemsSource = repeats;
            _repeat.SelectedItem = repeats.First(r => r.Value == edit.Repeat.Kind);
            _ends.ItemsSource = new[] { P("repeat.never"), P("repeat.until"), P("repeat.count") };
            _ends.SelectedIndex = edit.Repeat.Until != null ? 1 : edit.Repeat.Count != null ? 2 : 0;
            _until.SelectedDate = edit.Repeat.Until ?? edit.Start.Date.AddMonths(3);
            if (edit.Repeat.Count is { } n) { _count.Maximum = Math.Max(999, n); _count.Value = n; }
            var first = c.DateTimeFormat.FirstDayOfWeek;
            for (int i = 0; i < 7; i++)
            {
                var day = (DayOfWeek)(((int)first + i) % 7);
                var b = new Avalonia.Controls.Primitives.ToggleButton
                {
                    Content = c.DateTimeFormat.GetAbbreviatedDayName(day), Tag = day, Padding = new Thickness(8, 4), MinWidth = 46, HorizontalContentAlignment = HorizontalAlignment.Center,
                    IsChecked = edit.Repeat.Days.Count > 0 ? edit.Repeat.Days.Contains(day) : day == edit.Start.DayOfWeek,
                };
                AutomationProperties.SetName(b, c.DateTimeFormat.GetDayName(day));
                _days.Children.Add(b);
            }

            var reminders = Reminders(edit.ReminderMinutes);
            _reminder.ItemsSource = reminders;
            _reminder.SelectedItem = reminders.First(r => r.Value == (edit.ReminderMinutes ?? -1));
            var shows = new[] { ShowAs.Busy, ShowAs.Free, ShowAs.Tentative, ShowAs.Away }.Select(s => new Option<ShowAs>(s, P("showAs." + s))).ToList();
            _showAs.ItemsSource = shows;
            _showAs.SelectedItem = shows.First(s => s.Value == edit.ShowAs);

            Grid Pair(string a, Control x, string b, Control y)
            {
                var g = new Grid { ColumnDefinitions = new ColumnDefinitions("*,*"), ColumnSpacing = 14 };
                x.HorizontalAlignment = y.HorizontalAlignment = HorizontalAlignment.Stretch;
                var right = Labeled(b, y);
                Grid.SetColumn(right, 1);
                g.Children.Add(Labeled(a, x));
                g.Children.Add(right);
                return g;
            }
            StackPanel Line(params Control[] items) { var s = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 }; s.Children.AddRange(items); return s; }

            var body = new List<Control> { Text(Title!, "heading") };
            if (!wholeSeries) body.Add(Text(P("event.onlyThis"), "muted"));
            if (_readOnly) body.Add(Text(P("event.readOnly"), "muted"));
            else if (_locked) body.Add(Text(PF(own?.Online == true ? "event.lockedOnline" : "event.locked", edit.Organizer ?? ""), "muted"));
            else if (invitees > 0) body.Add(Text(PF(invitees == 1 ? "event.oneInvitee" : "event.invitees", invitees), "muted"));
            body.Add(Labeled(P("event.title"), _title));
            body.Add(Labeled(P("event.location"), _location));
            body.Add(Pair(P("event.start"), Line(_startDay, _startTime), P("event.end"), Line(_endDay, _endTime)));
            body.Add(_allDay);
            if (wholeSeries)
            {
                _repeatDetail.Children.Add(_days);
                _repeatDetail.Children.Add(Line(new TextBlock { Text = P("repeat.ends"), VerticalAlignment = VerticalAlignment.Center }, _ends, _until, _count));
                _exceptions.Text = P("event.exceptions");
                body.Add(Labeled(P("event.repeat"), new StackPanel { Spacing = 8, Children = { _repeat, _repeatDetail, _exceptions } }));
            }
            body.Add(Pair(P("event.reminder"), _reminder, P("event.showAs"), _showAs));
            body.Add(Labeled(P("event.calendar"), _calendar));
            body.Add(Labeled(P("event.notes"), new StackPanel { Spacing = 4, Children = { _notes, _plain } }));

            var buttons = new DockPanel { LastChildFill = false };
            if (!isNew && !_readOnly)
            {
                var delete = ButtonFor(P("action.delete"), () => Finish(EventResult.Delete));
                DockPanel.SetDock(delete, Dock.Left);
                buttons.Children.Add(delete);
            }
            var right = _readOnly ? Buttons(ButtonFor(P("common.close"), Close, accent: true)) : Buttons(ButtonFor(P("common.cancel"), Close), ButtonFor(P("common.save"), Save, accent: true));
            DockPanel.SetDock(right, Dock.Right);
            buttons.Children.Add(right);
            SetBody(body.ToArray());
            // Salva resta in vista anche su uno schermo basso: scorre solo quello che sta sopra
            var scroll = (Control)Content!;
            var foot = new StackPanel { Spacing = 8, Margin = new Thickness(22, 8, 22, 16), Children = { _error, buttons } };
            DockPanel.SetDock(foot, Dock.Bottom);
            Content = null;
            Content = new DockPanel { Children = { foot, scroll } };

            // di un invito l'orario e il titolo li decide chi organizza
            foreach (var x in new Control[] { _title, _location, _startDay, _endDay, _startTime, _endTime, _allDay, _repeat, _repeatDetail }) x.IsEnabled = !_locked;
            foreach (var x in new Control[] { _reminder, _showAs }) x.IsEnabled = !_readOnly;
            // le note di una riunione online contengono il collegamento: riscriverle come testo lo perderebbe
            bool fixedNotes = own?.Online == true && (_locked || edit.OnlineMeeting);
            _notes.IsReadOnly = fixedNotes;
            void PlainNotes()
            {
                _plain.Text = P(fixedNotes ? "event.meetingNotes" : "event.plainNotes");
                _plain.IsVisible = !_readOnly && (_calendar.SelectedItem as CalendarInfo)?.Online == true;
            }
            _calendar.SelectionChanged += (_, _) => PlainNotes();
            PlainNotes();
            foreach (var (control, name) in new (Control, string)[] { (_startDay, "event.startDay"), (_startTime, "event.startTime"), (_endDay, "event.endDay"), (_endTime, "event.endTime"), (_title, "event.title"), (_location, "event.location"),
                         (_calendar, "event.calendar"), (_repeat, "event.repeat"), (_reminder, "event.reminder"), (_showAs, "event.showAs"), (_notes, "event.notes"), (_ends, "repeat.ends"), (_until, "repeat.until"), (_count, "repeat.count") })
                AutomationProperties.SetName(control, P(name));

            _startDay.SelectedDateChanged += (_, _) => FollowStart();
            _startTime.PropertyChanged += (_, e) => { if (e.Property == ComboBox.TextProperty) FollowStart(); };
            _allDay.IsCheckedChanged += (_, _) =>
            {
                Refresh();
                // una giornata intera nasce senza promemoria, un'ora precisa con quello delle Opzioni
                if (isNew) _reminder.SelectedItem = reminders.FirstOrDefault(r => r.Value == (_allDay.IsChecked == true ? -1 : App.Settings.DefaultReminder)) ?? _reminder.SelectedItem;
            };
            _repeat.SelectionChanged += (_, _) => Refresh();
            _ends.SelectionChanged += (_, _) => Refresh();
            foreach (var d in _days.Children.OfType<Avalonia.Controls.Primitives.ToggleButton>()) d.IsCheckedChanged += (_, _) => Refresh();
            _filling = false;
            Refresh();
            _before = Snapshot();

            Opened += (_, _) =>
            {
                if (_locked) _notes.Focus(); else _title.Focus();
                _title.CaretIndex = _title.Text?.Length ?? 0;
            };
            AddHandler(KeyDownEvent, (_, e) =>
            {
                if (e.Key == Key.Escape && !e.Handled) { e.Handled = true; Close(); }
                else if ((e.Key is Key.S or Key.Enter) && e.KeyModifiers == KeyModifiers.Control || e.Key == Key.Enter && e.Source == _title) { e.Handled = true; Save(); }
            }, RoutingStrategies.Bubble);
            Closing += async (_, e) =>
            {
                if (_closing || Snapshot() == _before) return;
                e.Cancel = true;
                if (await new ConfirmWindow(P("event.discardTitle"), P("event.discard"), P("event.discardConfirm")).ShowDialog<bool>(this)) Finish(EventResult.Cancel);
            };
        }

        private static CalendarDatePicker Day() => new()
        {
            SelectedDateFormat = CalendarDatePickerFormat.Custom, CustomDateFormatString = App.Settings.DateFormat == "system" ? Languages.Culture.DateTimeFormat.ShortDatePattern : App.Settings.DateFormat,
            FirstDayOfWeek = Languages.Culture.DateTimeFormat.FirstDayOfWeek, Width = 150, IsTodayHighlighted = true,
        };

        private static ComboBox Time() => new()
        {
            IsEditable = true, Width = 104, MaxDropDownHeight = 260,
            ItemsSource = Enumerable.Range(0, 48).Select(i => MainWindow.FormatTime(DateTime.Today.AddMinutes(30 * i))).ToList(),
        };

        private static List<Option<int>> Reminders(int? current)
        {
            var values = new List<int> { -1, 0, 5, 10, 15, 30, 60, 120, 1440, 2880, 10080 };
            if (current is { } m && !values.Contains(m)) { values.Add(m); values.Sort(); }
            return values.Select(v => new Option<int>(v, ReminderName(v))).ToList();
        }

        /// <summary>"15 minuti prima", "1 ora prima", "nessuno" (-1).</summary>
        public static string ReminderName(int minutes) => minutes switch
        {
            < 0 => P("reminder.none"),
            0 => P("reminder.atStart"),
            1440 => P("reminder.day"),
            60 => P("reminder.hour"),
            _ when minutes % 1440 == 0 => PF("reminder.days", minutes / 1440),
            _ when minutes % 60 == 0 => PF("reminder.hours", minutes / 60),
            _ => PF("reminder.minutes", minutes),
        };

        /// <summary>Un orario scritto a mano: 9, 930, 9:30, 9.30, 3:30 PM.</summary>
        internal static TimeSpan? ParseTime(string? text)
        {
            text = (text ?? "").Trim().Replace('.', ':').Replace(',', ':').ToUpperInvariant();
            bool pm = text.EndsWith("PM"), am = text.EndsWith("AM");
            if (pm || am) text = text[..^2].Trim();
            if (text.Length is 3 or 4 && text.All(char.IsAsciiDigit)) text = text[..^2] + ":" + text[^2..];
            var parts = text.Split(':');
            if (parts.Length is < 1 or > 2 || !int.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out int h)) return null;
            int m = 0;
            if (parts.Length == 2 && !int.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out m)) return null;
            if ((pm || am) && h is < 1 or > 12 && (pm || am) || h > 23 || m > 59) return null;
            if (pm && h < 12) h += 12;
            if (am && h == 12) h = 0;
            return new TimeSpan(h, m, 0);
        }

        private DateTime? StartNow() => _startDay.SelectedDate is { } d && ParseTime(_startTime.Text) is { } t ? d.Date + t : null;
        private DateTime? EndNow() => _endDay.SelectedDate is { } d && ParseTime(_endTime.Text) is { } t ? d.Date + t : null;

        /// <summary>Cambiando l'inizio si sposta anche la fine: la durata resta.</summary>
        private void FollowStart()
        {
            if (_filling || StartNow() is not { } start) return;
            var by = start - _lastStart;
            _lastStart = start;
            _filling = true;
            if (EndNow() is { } end && by != TimeSpan.Zero)
            {
                _endDay.SelectedDate = (end + by).Date;
                _endTime.Text = MainWindow.FormatTime(end + by);
            }
            // il giorno scelto per "ogni settimana" segue l'inizio, se era solo quello
            var on = _days.Children.OfType<Avalonia.Controls.Primitives.ToggleButton>().Where(b => b.IsChecked == true).ToList();
            if (on.Count == 1 && by.Days != 0)
                foreach (var b in _days.Children.OfType<Avalonia.Controls.Primitives.ToggleButton>()) b.IsChecked = (DayOfWeek)b.Tag! == start.DayOfWeek;
            _filling = false;
            Refresh();
        }

        private RepeatRule RuleNow()
        {
            var kind = ((Option<RepeatKind>)_repeat.SelectedItem!).Value;
            if (kind == RepeatKind.Other) return _edit.Repeat;
            if (kind == RepeatKind.None) return RepeatRule.None;
            var days = kind == RepeatKind.Weekly ? _days.Children.OfType<Avalonia.Controls.Primitives.ToggleButton>().Where(b => b.IsChecked == true).Select(b => (DayOfWeek)b.Tag!).ToArray() : Array.Empty<DayOfWeek>();
            return new RepeatRule(kind, days, _ends.SelectedIndex == 1 ? _until.SelectedDate?.Date : null, _ends.SelectedIndex == 2 ? (int)(_count.Value ?? 1) : null);
        }

        private void Refresh()
        {
            if (_filling) return;
            bool allDay = _allDay.IsChecked == true;
            _startTime.IsVisible = _endTime.IsVisible = !allDay;
            var kind = ((Option<RepeatKind>)_repeat.SelectedItem!).Value;
            _repeatDetail.IsVisible = kind is not (RepeatKind.None or RepeatKind.Other);
            _days.IsVisible = kind == RepeatKind.Weekly;
            _until.IsVisible = _ends.SelectedIndex == 1;
            _count.IsVisible = _ends.SelectedIndex == 2;
            _exceptions.IsVisible = _edit.HasExceptions && (allDay != _edit.AllDay || !RuleNow().Same(_edit.Repeat));
        }

        private string Snapshot() => string.Join("\u0001", _title.Text, _location.Text, _notes.Text, _startDay.SelectedDate, _endDay.SelectedDate, _startTime.Text, _endTime.Text, _allDay.IsChecked,
            _calendar.SelectedIndex, _repeat.SelectedIndex, _ends.SelectedIndex, _until.SelectedDate, _count.Value, _reminder.SelectedIndex, _showAs.SelectedIndex,
            string.Join(",", _days.Children.OfType<Avalonia.Controls.Primitives.ToggleButton>().Select(b => b.IsChecked)));

        private void Finish(EventResult result) { _closing = true; Close(result); }

        private void Fail(string key, Control where)
        {
            _error.Text = P(key);
            _error.IsVisible = true;
            where.Focus();
        }

        private void Save()
        {
            if (_readOnly) return;
            // niente di cambiato: niente da scrivere, da annullare o da mandare
            if (!_isNew && Snapshot() == _before) { Finish(EventResult.Cancel); return; }
            _error.IsVisible = false;
            DateTime from = _edit.Start, to = _edit.End;
            bool allDay = _allDay.IsChecked == true;
            var rule = RuleNow();
            if (!_locked)
            {
                if (_startDay.SelectedDate is not { } d1) { Fail("event.badDate", _startDay); return; }
                if (_endDay.SelectedDate is not { } d2) { Fail("event.badDate", _endDay); return; }
                if (allDay) (from, to) = (d1.Date, d2.Date.AddDays(1));
                else
                {
                    if (StartNow() is not { } s) { Fail("event.badTime", _startTime); return; }
                    if (EndNow() is not { } e) { Fail("event.badTime", _endTime); return; }
                    // i secondi di chi arriva da un altro programma restano, se l'ora non è cambiata
                    from = !_edit.AllDay && _edit.Start.AddSeconds(-_edit.Start.Second) == s ? _edit.Start : s;
                    to = !_edit.AllDay && _edit.End.AddSeconds(-_edit.End.Second) == e ? _edit.End : e;
                }
                if (to < from || allDay && to <= from) { Fail("event.endBeforeStart", _endDay); return; }
                if (rule.Kind == RepeatKind.Weekly && rule.Days.Count == 0) { Fail("event.noDays", _repeat); return; }
                if (_repeatDetail.IsVisible && _ends.SelectedIndex == 1 && (rule.Until == null || rule.Until < from.Date)) { Fail("event.untilBeforeStart", _until); return; }
            }
            _edit.Title = (_title.Text ?? "").Trim();
            _edit.Location = (_location.Text ?? "").Trim();
            _edit.Notes = _notes.Text ?? "";
            (_edit.Start, _edit.End, _edit.AllDay, _edit.Repeat) = (from, to, allDay, rule);
            _edit.CalendarId = ((CalendarInfo)_calendar.SelectedItem!).Id;
            _edit.ReminderMinutes = ((Option<int>)_reminder.SelectedItem!).Value is >= 0 and var m ? m : null;
            _edit.ShowAs = ((Option<ShowAs>)_showAs.SelectedItem!).Value;
            Finish(EventResult.Save);
        }

        internal TextBox NotesForChecks => _notes;
        internal ComboBox CalendarForChecks => _calendar;
        internal TextBox TitleForChecks => _title;
        internal ComboBox StartTimeForChecks => _startTime;
        internal ComboBox EndTimeForChecks => _endTime;
        internal ComboBox RepeatForChecks => _repeat;
        internal string ErrorForChecks => _error.IsVisible ? _error.Text ?? "" : "";
        internal void SaveForChecks() => Save();
    }
}
