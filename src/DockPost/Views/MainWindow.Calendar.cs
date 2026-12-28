using System;
using System.Collections.Generic;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using DockPost.Calendars;
using DockPost.Engine.Calendars;
using static DockPost.Text;

namespace DockPost.Views
{
    /// <summary>I moduli Posta e Calendario, e il nastro Home del calendario.</summary>
    public sealed partial class MainWindow
    {
        private CalendarPage? _calendarPage;
        private Control? _searchBox;
        private bool InCalendar { get; set; }
        private readonly List<(Button Button, Func<bool> Enabled)> _calendarButtons = new();

        /// <summary>Le icone dei moduli in basso a sinistra.</summary>
        private Control ModuleBar(bool calendar)
        {
            var modules = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(8, 4), Spacing = 4 };
            void Add(string glyph, string key, bool current, Action click)
            {
                var b = new Button { Content = Icons.Glyph(glyph, 18, current ? new SolidColorBrush(AppInfo.Accent) : null), Classes = { "flat" }, Padding = new Thickness(12, 6) };
                if (current) b.Background = new SolidColorBrush(AppInfo.Accent, 0.14);
                ToolTip.SetTip(b, T(key + "Tip"));
                AutomationProperties.SetName(b, T(key));
                b.Click += (_, _) => click();
                modules.Children.Add(b);
            }
            Add(Icons.Mail, "module.mail", !calendar, () => ShowModule(false));
            Add(Icons.Calendar, "module.calendar", calendar, () => ShowModule(true));
            var bottom = new Border { Child = modules, BorderThickness = new Thickness(0, 1, 0, 0) };
            bottom.Bind(Border.BorderBrushProperty, bottom.GetResourceObservable("DockLine"));
            return bottom;
        }

        internal void ShowModule(bool calendar)
        {
            if (_backstageHost.IsVisible) HideBackstage();
            if (InCalendar == calendar) return;
            InCalendar = calendar;
            if (calendar && _calendarPage == null)
            {
                _calendarPage = new CalendarPage(_mail, this, ModuleBar(calendar: true), text => _status.Text = text);
                _calendarPage.StateChanged += UpdateCalendarButtons;
                _mainArea.Children.Add(_calendarPage);
            }
            if (_calendarPage != null) _calendarPage.IsVisible = calendar;
            foreach (var key in new[] { "sendReceive", "view" }) _tabs[key].IsVisible = !calendar;
            if (_searchBox != null) _searchBox.IsVisible = !calendar;
            _counts.IsVisible = !calendar;
            _status.Text = "";
            ShowTab("home");
            RefreshAll();
            if (calendar) _calendarPage!.Surface.Focus();
        }

        /// <summary>Mostra un appuntamento nel calendario (dal promemoria).</summary>
        internal void OpenEvent(EventItem item)
        {
            ShowModule(true);
            _calendarPage!.Reveal(item);
        }

        /// <summary>Il riquadro dell'invito; un errore nel calendario non deve impedire di leggere il messaggio.</summary>
        internal Control? InviteFor(DockPost.Engine.MessageRow row, DockPost.Engine.MessageContent content)
        {
            try { return InviteCard.For(_mail, row, content, Explain, item => { Activate(); OpenEvent(item); }); }
            catch (Exception) { return null; }
        }

        private Control BuildCalendarRibbon()
        {
            _calendarButtons.Clear();
            var page = _calendarPage!;
            Button When(Button b, Func<bool> enabled) { _calendarButtons.Add((b, enabled)); return b; }
            Button View(string glyph, string key, CalendarView view)
            {
                var b = Big(glyph, T(key), () => page.Go(page.Date, view));
                b.Tag = view;
                return b;
            }
            var link = Small(Icons.Link, T("online.connectRibbon"), async () => await page.Connect());
            ToolTip.SetTip(link, T("online.connectTitle"));
            var row = Row(
                Group(T("home.groupNew"), Big(Icons.NewEvent, T("event.new"), async () => await page.New(allDay: page.Surface.Slot == null ? false : null), iconBrush: new SolidColorBrush(AppInfo.Accent), labelWidth: 90),
                    Big(Icons.CalendarDay, T("event.newAllDay"), async () => await page.New(allDay: true))),
                Divider(),
                Group(T("calendar.groupEdit"), Stack(
                    When(Small(Icons.OpenWindow, T("event.open"), async () => { if (page.Selected is { } i) await page.Open(i); }), () => page.Selected != null),
                    When(Small(Icons.Delete, T("action.delete"), async () => { if (page.Selected is { } i) await page.Delete(i); }), () => page.Selected != null),
                    When(Small(Icons.Undo, T("calendar.undo"), page.Undo), () => _mail.Calendar.CanUndo))),
                Divider(),
                Group(T("calendar.groupGo"), Big(Icons.Today, T("calendar.today"), () => page.Go(DateTime.Today)),
                    Stack(Small(Icons.ChevronLeft, T("calendar.previous"), () => page.Step(-1)), Small(Icons.ChevronRight, T("calendar.next"), () => page.Step(1)))),
                Divider(),
                Group(T("calendar.groupView"), View(Icons.CalendarDay, "calendar.day", CalendarView.Day), View(Icons.CalendarWeek, "calendar.workWeek", CalendarView.WorkWeek),
                    View(Icons.CalendarWeek, "calendar.week", CalendarView.Week), View(Icons.Calendar, "calendar.month", CalendarView.Month)),
                Divider(),
                Group(T("calendar.groupManage"), Stack(
                    Small(Icons.Add, T("calendar.newCalendar"), async () => await page.EditCalendar(null)),
                    Small(Icons.Import, T("ics.importCommand"), async () => await page.Import()),
                    Small(Icons.Save, T("ics.exportCommand"), async () => await page.Export())), Stack(
                    Small(Icons.Sync, T("online.sync"), async () => await page.SyncOnline()),
                    link)));
            UpdateCalendarButtons(row);
            return row;
        }

        private void UpdateCalendarButtons() => UpdateCalendarButtons(_ribbon.Content as Control);

        private void UpdateCalendarButtons(Control? ribbon)
        {
            if (!InCalendar || _calendarPage == null || ribbon == null) return;
            foreach (var (b, enabled) in _calendarButtons)
            {
                try { b.IsEnabled = enabled(); } catch (Exception) { b.IsEnabled = false; }
            }
            foreach (var b in Avalonia.LogicalTree.LogicalExtensions.GetLogicalDescendants(ribbon))
                if (b is Button { Tag: CalendarView view } button) button.Background = view == _calendarPage.View ? new SolidColorBrush(AppInfo.Accent, 0.16) : Brushes.Transparent;
        }

        /// <summary>Ctrl+1 Posta, Ctrl+2 Calendario; nel calendario gli altri tasti vanno alla pagina.</summary>
        private bool ModuleKey(KeyEventArgs e)
        {
            if (e.KeyModifiers == KeyModifiers.Control && e.Key is Key.D1 or Key.NumPad1 or Key.D2 or Key.NumPad2 && e.KeyModifiers == KeyModifiers.Control)
            {
                ShowModule(e.Key is Key.D2 or Key.NumPad2);
                return true;
            }
            return false;
        }

        internal CalendarPage? CalendarForChecks => InCalendar ? _calendarPage : null;
    }
}
