using System;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using DockPost.Views;
using DockStudio.Core.Localization;
using static DockPost.Text;

namespace DockPost.Calendars
{
    /// <summary>Il piccolo mese a sinistra: un clic porta a quel giorno.</summary>
    public sealed class MiniMonth : StackPanel
    {
        private DateTime _month = DateTime.Today;
        private DateTime _from = DateTime.Today, _to = DateTime.Today;
        private readonly TextBlock _title = new() { FontWeight = FontWeight.SemiBold, VerticalAlignment = VerticalAlignment.Center };
        private readonly Grid _days = new() { ColumnDefinitions = new ColumnDefinitions("*,*,*,*,*,*,*"), RowDefinitions = new RowDefinitions("22,26,26,26,26,26,26") };

        public event Action<DateTime>? Picked;

        public MiniMonth()
        {
            Spacing = 6;
            var back = MainWindow.FlatButton(Icons.ChevronLeft, null, () => Turn(-1), tip: T("calendar.previousMonth"));
            var next = MainWindow.FlatButton(Icons.ChevronRight, null, () => Turn(1), tip: T("calendar.nextMonth"));
            foreach (var b in new[] { back, next }) { b.Padding = new Thickness(6, 3); AutomationProperties.SetName(b, (string)ToolTip.GetTip(b)!); }
            var top = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto,Auto") };
            Grid.SetColumn(back, 1);
            Grid.SetColumn(next, 2);
            top.Children.Add(_title);
            top.Children.Add(back);
            top.Children.Add(next);
            Children.Add(top);
            Children.Add(_days);
        }

        private void Turn(int months) { _month = _month.AddMonths(months); Build(); }

        /// <summary>Evidenzia il periodo mostrato nella pagina.</summary>
        public void Show(DateTime date, DateTime from, DateTime to)
        {
            (_month, _from, _to) = (date, from, to);
            Build();
        }

        private void Build()
        {
            var c = Languages.Culture;
            _title.Text = c.TextInfo.ToTitleCase(_month.ToString("MMMM yyyy", c));
            _days.Children.Clear();
            var first = CalendarPage.WeekStart(new DateTime(_month.Year, _month.Month, 1));
            void Put(Control x, int row, int col) { Grid.SetRow(x, row); Grid.SetColumn(x, col); _days.Children.Add(x); }
            for (int d = 0; d < 7; d++)
                Put(new TextBlock { Text = first.AddDays(d).ToString("ddd", c)[..1].ToUpper(c), FontSize = 11, Classes = { "muted" }, HorizontalAlignment = HorizontalAlignment.Center }, 0, d);
            for (int n = 0; n < 42; n++)
            {
                var day = first.AddDays(n);
                bool today = day == DateTime.Today;
                var b = new Button
                {
                    Content = day.Day.ToString(c), Classes = { "flat" }, FontSize = 12, Padding = new Thickness(0), MinHeight = 0, MinWidth = 0,
                    HorizontalAlignment = HorizontalAlignment.Stretch, VerticalAlignment = VerticalAlignment.Stretch,
                    HorizontalContentAlignment = HorizontalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center,
                    Opacity = day.Month == _month.Month ? 1 : 0.45, CornerRadius = new CornerRadius(today ? 13 : 3),
                };
                if (today) { b.Background = new SolidColorBrush(AppInfo.Accent); b.Foreground = Brushes.White; }
                else if (day >= _from && day < _to) b.Background = new SolidColorBrush(AppInfo.Accent, 0.16);
                AutomationProperties.SetName(b, day.ToString("D", c));
                b.Click += (_, _) => Picked?.Invoke(day);
                Put(b, 1 + n / 7, n % 7);
            }
        }
    }
}
