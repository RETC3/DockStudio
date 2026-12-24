using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using DockPost.Engine.Calendars;
using DockPost.Views;
using DockStudio.Core.Localization;

namespace DockPost.Calendars
{
    /// <summary>Giorno e settimana: una colonna per giorno sulle 24 ore, con la fascia della giornata intera in alto.</summary>
    public sealed class TimeGrid : CalendarSurface
    {
        public const double Gutter = 58, HourHeight = 48, BandRow = 22;
        /// <summary>Trascinando si va a passi di un quarto d'ora.</summary>
        private const int Step = 15;
        private const double RightPad = 14;

        private readonly Grid _header = new();
        private readonly SlotPanel _band = new();
        private readonly SlotPanel _hours = new() { Height = 24 * HourHeight };
        private readonly ScrollViewer _scroll;
        private readonly DispatcherTimer _clock = new() { Interval = TimeSpan.FromSeconds(30) };
        private Border? _slotMark;
        private readonly List<Control> _ghosts = new();
        private Control? _now;
        private bool _scrolled;
        private DateTime _builtOn;

        public TimeGrid()
        {
            _scroll = new ScrollViewer { Content = _hours, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, VerticalScrollBarVisibility = ScrollBarVisibility.Visible, AllowAutoHide = false };
            var bandScroll = new ScrollViewer { Content = _band, MaxHeight = BandRow * 5 + 4, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
            var line = new Border { Height = 1 };
            line.Bind(Border.BackgroundProperty, line.GetResourceObservable("DockLine"));
            var dock = new DockPanel();
            foreach (var c in new Control[] { _header, bandScroll, line }) { DockPanel.SetDock(c, Dock.Top); dock.Children.Add(c); }
            dock.Children.Add(_scroll);
            Child = new Border { Child = dock, Background = Brushes.Transparent };
            // passata la mezzanotte cambia anche il giorno evidenziato
            _clock.Tick += (_, _) => { if (_builtOn != DateTime.Today && Days > 0) Build(); else PlaceNow(); };
            AttachedToVisualTree += (_, _) => _clock.Start();
            DetachedFromVisualTree += (_, _) => _clock.Stop();
            // all'apertura si vedono le ore di lavoro, dalle 8
            _scroll.LayoutUpdated += (_, _) =>
            {
                if (_scrolled || _scroll.Extent.Height < 24 * HourHeight || _scroll.Viewport.Height <= 0) return;
                _scrolled = true;
                _scroll.Offset = new Vector(0, 8 * HourHeight - 8);
            };
        }

        protected override bool CanResize => true;

        /// <summary>Le ore che si vedono nella pagina (per i controlli).</summary>
        internal ScrollViewer ScrollForChecks => _scroll;

        private static bool InBand(EventItem i) => i.AllDay || i.Length >= TimeSpan.FromDays(1);

        protected override void Build()
        {
            _builtOn = DateTime.Today;
            var c = Languages.Culture;
            _header.Children.Clear();
            _header.ColumnDefinitions = new ColumnDefinitions($"{Gutter}," + string.Join(",", Enumerable.Repeat("*", Days)) + $",{RightPad}");
            for (int d = 0; d < Days; d++)
            {
                var day = First.AddDays(d);
                bool today = day == DateTime.Today;
                var label = new TextBlock { Text = day.ToString(Days == 1 ? "dddd d MMMM" : "ddd d", c), FontSize = 14, Margin = new Thickness(8, 6, 4, 6), FontWeight = today ? FontWeight.SemiBold : FontWeight.Normal };
                if (today) label.Foreground = new SolidColorBrush(AppInfo.Accent); else label.Classes.Add("muted");
                Grid.SetColumn(label, d + 1);
                _header.Children.Add(label);
            }

            _slotMark = null;
            _ghosts.Clear();
            _band.Reset(Days);
            _hours.Reset(Days);
            _hours.Children.Add(new GridLines(Days, First, true) { IsHitTestVisible = false });
            for (int h = 1; h < 24; h++)
            {
                var label = new TextBlock { Text = MainWindow.FormatTime(DateTime.Today.AddHours(h)), FontSize = 11, Classes = { "muted" }, TextAlignment = TextAlignment.Right, IsHitTestVisible = false };
                _hours.Put(label, new Place(-1, -1, h * HourHeight - 8, 16));
            }

            // fascia in alto: ogni appuntamento sulla prima riga libera
            var lanes = new List<int>();
            foreach (var i in Items.Where(InBand).OrderBy(i => i.Start).ThenByDescending(i => i.End))
            {
                var (from, to) = BandDays(i);
                if (to < 0 || from >= Days) continue;
                int lane = lanes.FindIndex(l => l < Math.Max(0, from));
                if (lane < 0) { lane = lanes.Count; lanes.Add(0); }
                lanes[lane] = to;
                _band.Put(Block(i, compact: true), new Place(Math.Max(0, from), Math.Min(Days - 1, to), 2 + lane * BandRow, BandRow - 2));
            }
            _band.Height = Math.Max(1, lanes.Count) * BandRow + 4;

            for (int d = 0; d < Days; d++)
            {
                var day = First.AddDays(d);
                // chi passa la mezzanotte si vede nei due giorni
                var parts = Items.Where(i => !InBand(i) && i.Start < day.AddDays(1) && (i.End > day || i.Start == i.End && i.Start >= day))
                    .Select(i => (Item: i, From: i.Start < day ? day : i.Start, To: i.End > day.AddDays(1) ? day.AddDays(1) : i.End)).ToList();
                // almeno mezz'ora di altezza, anche per chi dura cinque minuti: si deve poter leggere e prendere
                var layout = EventLayout.Arrange(parts.Select(p => (p.From, p.To < p.From.AddMinutes(30) ? p.From.AddMinutes(30) : p.To)).ToList());
                for (int n = 0; n < parts.Count; n++)
                    _hours.Put(Block(parts[n].Item, compact: false, continued: parts[n].To < parts[n].Item.End), At(d, day, parts[n].From, parts[n].To, layout[n].Column, layout[n].Columns));
            }
            PlaceNow();
            ShowSlot(Slot);
        }

        private static Place At(int d, DateTime day, DateTime from, DateTime to, int column = 0, int columns = 1)
        {
            double top = (from - day).TotalHours * HourHeight, height = Math.Max((to - from).TotalHours, 0.5) * HourHeight;
            return new Place(d, d, top + 1, Math.Min(height, 24 * HourHeight - top) - 2, column, columns);
        }

        /// <summary>Primo e ultimo giorno (contati dal primo mostrato) che un appuntamento occupa.</summary>
        private (int From, int To) BandDays(EventItem i) =>
            ((i.Start.Date - First).Days, ((i.End > i.Start ? i.End.AddTicks(-1) : i.Start).Date - First).Days);

        private void PlaceNow()
        {
            if (_now != null) _hours.Children.Remove(_now);
            _now = null;
            int d = (DateTime.Today - First).Days;
            if (d < 0 || d >= Days) return;
            _now = new Border { Background = new SolidColorBrush(Color.Parse("#D93A3A")), IsHitTestVisible = false, Height = 2 };
            _hours.Put(_now, new Place(d, d, DateTime.Now.TimeOfDay.TotalHours * HourHeight - 1, 2));
        }

        // ---- Mouse ---------------------------------------------------------------------------------------

        private int DayAt(double x)
        {
            double width = (_hours.Bounds.Width - Gutter - RightPad) / Math.Max(1, Days);
            return width <= 0 ? 0 : (int)Math.Floor((x - Gutter) / width);
        }

        protected override Slot? SlotAt(Point p)
        {
            int d = DayAt(p.X);
            if (d < 0 || d >= Days || p.X < Gutter) return null;
            var day = First.AddDays(d);
            if (this.TranslatePoint(p, _scroll) is not { } at || at.Y < 0)
                return this.TranslatePoint(p, _header) is { } h && h.Y > _header.Bounds.Height ? new Slot(day, day.AddDays(1), true) : null;
            var y = this.TranslatePoint(p, _hours)!.Value.Y;
            var start = day.AddMinutes(Math.Clamp(Math.Floor(y / HourHeight * 2) * 30, 0, 23.5 * 60));
            return new Slot(start, start.AddMinutes(30), false);
        }

        protected override EventItem Dragged(EventItem item, Point from, Point to, bool resize)
        {
            double minutes = Math.Round((to.Y - from.Y) / HourHeight * 60 / Step) * Step;
            if (resize)
            {
                var end = item.End.AddMinutes(minutes);
                // la fine va sul quarto d'ora, e mai prima di un quarto d'ora dall'inizio
                var least = item.Start.AddMinutes(Step);
                return item with { End = end < least ? least : end };
            }
            int days = DayAt(to.X) - DayAt(from.X);
            if (InBand(item)) minutes = 0;
            var start = item.Start.AddDays(days).AddMinutes(minutes);
            return item with { Start = start, End = start + item.Length };
        }

        protected override void ShowSlot(Slot? slot)
        {
            if (_slotMark?.Parent is Panel old) old.Children.Remove(_slotMark);
            _slotMark = null;
            if (slot == null) return;
            int d = (slot.Start.Date - First).Days;
            if (d < 0 || d >= Days) return;
            _slotMark = new Border { Background = new SolidColorBrush(AppInfo.Accent, 0.22), CornerRadius = new CornerRadius(3), IsHitTestVisible = false };
            if (slot.AllDay) _band.Put(_slotMark, new Place(d, Math.Min(Days - 1, (slot.End.AddTicks(-1).Date - First).Days), 1, _band.Height - 2));
            else _hours.Put(_slotMark, At(d, First.AddDays(d), slot.Start, slot.End), 1);
        }

        protected override void ShowGhost(EventItem? item)
        {
            foreach (var g in _ghosts) (g.Parent as Panel)?.Children.Remove(g);
            _ghosts.Clear();
            if (item == null) return;
            void Add(SlotPanel panel, Place place, bool compact)
            {
                var g = Block(item, compact);
                g.Opacity = 0.75;
                g.IsHitTestVisible = false;
                g.Classes.Add("ghost");
                _ghosts.Add(g);
                panel.Put(g, place);
            }
            if (InBand(item))
            {
                var (from, to) = BandDays(item);
                if (to >= 0 && from < Days) Add(_band, new Place(Math.Max(0, from), Math.Min(Days - 1, to), 2, BandRow - 2), true);
                return;
            }
            for (int d = 0; d < Days; d++)
            {
                var day = First.AddDays(d);
                if (item.Start < day.AddDays(1) && item.End > day)
                    Add(_hours, At(d, day, item.Start < day ? day : item.Start, item.End > day.AddDays(1) ? day.AddDays(1) : item.End), false);
            }
        }

        /// <summary>Porta in vista l'ora scelta con la tastiera.</summary>
        public void Reveal(DateTime time)
        {
            double y = time.TimeOfDay.TotalHours * HourHeight;
            if (y < _scroll.Offset.Y) _scroll.Offset = new Vector(0, y);
            else if (y + HourHeight > _scroll.Offset.Y + _scroll.Viewport.Height) _scroll.Offset = new Vector(0, y + HourHeight - _scroll.Viewport.Height);
        }

        /// <summary>Dove sta un riquadro: giorni (−1: la colonna delle ore), altezza, colonna tra quelli affiancati.</summary>
        internal readonly record struct Place(int From, int To, double Top, double Height, int Column = 0, int Columns = 1);

        /// <summary>Mette i riquadri nelle colonne dei giorni, qualunque sia la larghezza.</summary>
        internal sealed class SlotPanel : Panel
        {
            private readonly Dictionary<Control, Place> _places = new();
            private int _days = 1;

            public void Reset(int days)
            {
                Children.Clear();
                _places.Clear();
                _days = days;
            }

            public void Put(Control c, Place place, int index = -1)
            {
                _places[c] = place;
                if (index >= 0) Children.Insert(Math.Min(index, Children.Count), c); else Children.Add(c);
            }

            private Rect RectOf(Control c, double width, double height)
            {
                if (!_places.TryGetValue(c, out var p)) return new Rect(0, 0, width, height);
                if (p.From < 0) return new Rect(0, p.Top, Gutter - 8, p.Height);
                double day = Math.Max(0, (width - Gutter - RightPad) / _days), inner = Math.Max(0, day * (p.To - p.From + 1) - 5);
                return new Rect(Gutter + day * p.From + 2 + inner / p.Columns * p.Column, p.Top, Math.Max(0, inner / p.Columns - (p.Columns > 1 ? 2 : 0)), Math.Max(2, p.Height));
            }

            protected override Size MeasureOverride(Size available)
            {
                double width = double.IsInfinity(available.Width) ? 600 : available.Width, height = double.IsNaN(Height) ? 0 : Height;
                foreach (var c in Children) c.Measure(RectOf(c, width, height).Size);
                return new Size(width, height);
            }

            protected override Size ArrangeOverride(Size final)
            {
                foreach (var c in Children) c.Arrange(RectOf(c, final.Width, final.Height));
                return final;
            }
        }

        /// <summary>Le righe delle ore e dei giorni, e il fondo del giorno di oggi.</summary>
        private sealed class GridLines : Control
        {
            private readonly int _days;
            private readonly DateTime _first;
            private readonly bool _hours;

            public GridLines(int days, DateTime first, bool hours) { _days = days; _first = first; _hours = hours; }

            public override void Render(DrawingContext g)
            {
                var brush = this.TryFindResource("DockLine", ActualThemeVariant, out var r) && r is IBrush b ? b : Brushes.LightGray;
                var line = new Pen(brush, 1);
                var half = new Pen(brush, 1, new DashStyle(new double[] { 1, 3 }, 0));
                double day = (Bounds.Width - Gutter - RightPad) / _days;
                int today = (DateTime.Today - _first).Days;
                if (today >= 0 && today < _days && _days > 1) g.FillRectangle(new SolidColorBrush(AppInfo.Accent, 0.07), new Rect(Gutter + day * today, 0, day, Bounds.Height));
                for (int h = 0; _hours && h < 24; h++)
                {
                    double y = Math.Round(h * HourHeight) + 0.5;
                    if (h > 0) g.DrawLine(line, new Point(Gutter, y), new Point(Bounds.Width - RightPad, y));
                    g.DrawLine(half, new Point(Gutter, y + HourHeight / 2), new Point(Bounds.Width - RightPad, y + HourHeight / 2));
                }
                for (int d = 0; d <= _days; d++)
                {
                    double x = Math.Round(Gutter + day * d) + 0.5;
                    g.DrawLine(line, new Point(x, 0), new Point(x, Bounds.Height));
                }
            }
        }
    }
}
