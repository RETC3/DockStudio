using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using DockPost.Engine.Calendars;
using DockStudio.Core.Localization;
using static DockPost.Text;

namespace DockPost.Calendars
{
    /// <summary>Il mese: una casella per giorno, con gli appuntamenti che ci stanno e "altri N" per il resto.</summary>
    public sealed class MonthGrid : CalendarSurface
    {
        private const double RowHeight = 21, NumberHeight = 25;
        private readonly Grid _names = new() { ColumnDefinitions = new ColumnDefinitions("*,*,*,*,*,*,*") };
        private readonly Grid _cells = new() { ColumnDefinitions = new ColumnDefinitions("*,*,*,*,*,*,*") };
        private readonly List<Border> _days = new();
        private int _fits = -1;

        /// <summary>Il mese mostrato: i giorni degli altri mesi sono più chiari.</summary>
        public DateTime Month { get; set; }

        public MonthGrid()
        {
            var dock = new DockPanel();
            DockPanel.SetDock(_names, Dock.Top);
            dock.Children.Add(_names);
            dock.Children.Add(_cells);
            Child = new Border { Child = dock, Background = Brushes.Transparent };
            _cells.SizeChanged += (_, _) => { if (Fits() != _fits) Build(); };
        }

        private int Fits() => Days == 0 || _cells.Bounds.Height <= 0 ? 3 : Math.Max(1, (int)((_cells.Bounds.Height / (Days / 7) - NumberHeight - 2) / RowHeight));

        private static bool On(EventItem i, DateTime day) => i.Start < day.AddDays(1) && (i.End > day || i.Start == i.End && i.Start >= day);

        protected override void Build()
        {
            if (Days == 0) return;
            var c = Languages.Culture;
            _fits = Fits();
            _names.Children.Clear();
            _cells.Children.Clear();
            _days.Clear();
            _cells.RowDefinitions = new RowDefinitions(string.Join(",", Enumerable.Repeat("*", Days / 7)));
            for (int d = 0; d < 7; d++)
            {
                var name = new TextBlock { Text = First.AddDays(d).ToString("dddd", c), Classes = { "muted" }, FontSize = 12, Margin = new Thickness(8, 4), TextTrimming = TextTrimming.CharacterEllipsis };
                Grid.SetColumn(name, d);
                _names.Children.Add(name);
            }
            for (int d = 0; d < Days; d++)
            {
                var day = First.AddDays(d);
                bool today = day == DateTime.Today, other = day.Month != Month.Month;
                var stack = new StackPanel { Margin = new Thickness(3, 0, 3, 0) };
                var number = new TextBlock { Text = day.Day == 1 ? day.ToString("d MMM", c) : day.Day.ToString(c), FontSize = 12, Margin = new Thickness(5, 4, 0, 4), Height = NumberHeight - 8, Opacity = other ? 0.5 : 1 };
                if (today) { number.Foreground = new SolidColorBrush(AppInfo.Accent); number.FontWeight = FontWeight.Bold; }
                stack.Children.Add(number);
                var items = Items.Where(i => On(i, day)).OrderByDescending(i => i.AllDay || i.Length >= TimeSpan.FromDays(1)).ThenBy(i => i.Start).ToList();
                int shown = items.Count <= _fits ? items.Count : _fits - 1;
                foreach (var i in items.Take(shown))
                {
                    var block = Block(i, compact: true);
                    block.Height = RowHeight - 2;
                    block.Margin = new Thickness(0, 0, 0, 2);
                    if (other) block.Opacity = 0.6;
                    stack.Children.Add(block);
                }
                if (items.Count > shown)
                {
                    var more = new Button { Content = F("calendar.more", items.Count - shown), Classes = { "flat" }, FontSize = 11, Padding = new Thickness(6, 0), Height = RowHeight - 2, MinHeight = 0 };
                    more.Click += (_, _) => GoToDay(day);
                    stack.Children.Add(more);
                }
                var cell = new Border { Child = stack, BorderThickness = new Thickness(d % 7 == 0 ? 0 : 1, 1, 0, 0), Tag = day, ClipToBounds = true, Background = today ? new SolidColorBrush(AppInfo.Accent, 0.08) : Brushes.Transparent };
                cell.Bind(Border.BorderBrushProperty, cell.GetResourceObservable("DockLine"));
                Grid.SetColumn(cell, d % 7);
                Grid.SetRow(cell, d / 7);
                _days.Add(cell);
                _cells.Children.Add(cell);
            }
            ShowSlot(Slot);
        }

        private DateTime? DayAt(Point p) =>
            _days.FirstOrDefault(c => this.TranslatePoint(p, c) is { } at && new Rect(c.Bounds.Size).Contains(at))?.Tag as DateTime?;

        protected override Slot? SlotAt(Point p) => DayAt(p) is { } day ? new Slot(day, day.AddDays(1), true) : null;

        protected override EventItem Dragged(EventItem item, Point from, Point to, bool resize)
        {
            if (DayAt(from) is not { } a || DayAt(to) is not { } b) return item;
            var days = b - a;
            return item with { Start = item.Start + days, End = item.End + days };
        }

        private void Mark(Func<DateTime, bool> on)
        {
            foreach (var cell in _days)
            {
                var day = (DateTime)cell.Tag!;
                cell.Background = on(day) ? new SolidColorBrush(AppInfo.Accent, 0.22) : day == DateTime.Today ? new SolidColorBrush(AppInfo.Accent, 0.08) : Brushes.Transparent;
            }
        }

        protected override void ShowSlot(Slot? slot) => Mark(d => slot != null && d >= slot.Start.Date && d < slot.End);

        protected override void ShowGhost(EventItem? item) => Mark(d => item != null && On(item, d));
    }
}
