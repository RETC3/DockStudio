using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using DockPost.Engine;

namespace DockPost.Views
{
    /// <summary>
    /// Una tabella di un messaggio, disposta come fa un browser: colonne larghe quanto serve, strette fino alla parola
    /// più lunga quando lo spazio manca, celle unite, sfondi e bordi.
    /// </summary>
    internal sealed class MailTable : Panel
    {
        private readonly TableBlock _table;
        private readonly IReadOnlyList<Control> _cells;
        private readonly Paint _paint;
        private readonly bool _dark;
        private readonly Color _page;
        private readonly double _gap;
        private double[] _columns = Array.Empty<double>();
        private double[] _rows = Array.Empty<double>();
        private double[]? _least;
        private double _viewWidth = double.PositiveInfinity;

        /// <summary>Una cella per figlio, nello stesso ordine di <see cref="TableBlock.Cells"/>.</summary>
        public MailTable(TableBlock table, IReadOnlyList<Control> cells, bool dark, Color page)
        {
            _table = table;
            _dark = dark;
            _page = page;
            _gap = table.Collapsed ? 0 : table.Spacing;
            _cells = cells;
            Children.Add(_paint = new Paint(this));
            Children.AddRange(cells);
            HorizontalAlignment = table.Align switch { BlockAlign.Center => HorizontalAlignment.Center, BlockAlign.Right => HorizontalAlignment.Right, _ => HorizontalAlignment.Left };
        }

        /// <summary>Lo spazio visibile, quando la tabella sta dentro uno scorrimento orizzontale.</summary>
        internal double ViewWidth
        {
            get => _viewWidth;
            set { if (Math.Abs(_viewWidth - value) > 0.5 || double.IsInfinity(_viewWidth) != double.IsInfinity(value)) { _viewWidth = value; InvalidateMeasure(); } }
        }

        internal IReadOnlyList<double> ColumnsForChecks => _columns;

        private double Edge(int side) => Math.Max(_table.Borders[side].Width, _table.Collapsed ? 1 : 0);

        private Thickness Inner(TableCell c)
        {
            double B(int i) => _table.Collapsed ? c.Borders[i].Width / 2 : c.Borders[i].Width;
            return new Thickness(c.Padding[0] + B(0), c.Padding[1] + B(1), c.Padding[2] + B(2), c.Padding[3] + B(3));
        }

        private double Frame => Edge(0) + Edge(2) + _gap * (_table.Columns + 1);

        /// <summary>Distribuisce tra le colonne di una cella unita quello che le manca.</summary>
        private void Spread(double[] widths, TableCell c, double need)
        {
            double have = _gap * (c.ColumnSpan - 1);
            for (int i = 0; i < c.ColumnSpan; i++) have += widths[c.Column + i];
            if (need <= have) return;
            double extra = need - have, sum = have - _gap * (c.ColumnSpan - 1);
            for (int i = 0; i < c.ColumnSpan; i++)
                widths[c.Column + i] += sum > 0 ? extra * widths[c.Column + i] / sum : extra / c.ColumnSpan;
        }

        private double[] Widths(Func<int, TableCell, double> need)
        {
            var widths = new double[_table.Columns];
            for (int i = 0; i < _table.Cells.Count; i++)
                if (_table.Cells[i] is { ColumnSpan: 1 } c) widths[c.Column] = Math.Max(widths[c.Column], need(i, c));
            for (int i = 0; i < _table.Cells.Count; i++)
                if (_table.Cells[i] is { ColumnSpan: > 1 } c) Spread(widths, c, need(i, c));
            return widths;
        }

        private double[] Least() => _least ??= Widths((i, c) =>
        {
            var inner = Inner(c);
            return MinWidthOf(_cells[i], c.NoWrap) + inner.Left + inner.Right;
        });

        protected override Size MeasureOverride(Size available)
        {
            double space = double.IsInfinity(available.Width) ? _viewWidth : available.Width;
            foreach (var child in _cells) child.Measure(Size.Infinity);
            var most = Widths((i, c) =>
            {
                var inner = Inner(c);
                double content = _cells[i].DesiredSize.Width + inner.Left + inner.Right;
                return c.Width is { } w && !c.NoWrap ? Math.Max(w, Math.Min(content, w)) : content;
            });
            double natural = most.Sum() + Frame;
            double target = _table.Width ?? (_table.WidthPercent is { } p && !double.IsInfinity(space) ? space * p : Math.Min(natural, space));
            if (!double.IsInfinity(space)) target = Math.Min(target, space);
            else target = Math.Max(target, 0);
            _columns = Fit(most, target - Frame);

            _rows = new double[_table.Rows];
            for (int pass = 0; pass < 2; pass++)
                for (int i = 0; i < _table.Cells.Count; i++)
                {
                    var c = _table.Cells[i];
                    if (c.RowSpan == 1 != (pass == 0)) continue;
                    var inner = Inner(c);
                    _cells[i].Measure(new Size(Math.Max(0, Across(c) - inner.Left - inner.Right), double.PositiveInfinity));
                    double height = Math.Max(c.Height, _cells[i].DesiredSize.Height + inner.Top + inner.Bottom);
                    double have = _gap * (c.RowSpan - 1);
                    for (int r = 0; r < c.RowSpan; r++) have += _rows[c.Row + r];
                    if (height > have) _rows[c.Row + c.RowSpan - 1] += height - have;
                }
            _paint.Measure(Size.Infinity);
            return new Size(_columns.Sum() + Frame, _rows.Sum() + Edge(1) + Edge(3) + _gap * (_table.Rows + 1));
        }

        /// <summary>Le larghezze delle colonne per occupare <paramref name="target"/>, mai sotto la parola più lunga.</summary>
        private double[] Fit(double[] most, double target)
        {
            double sum = most.Sum();
            var percent = new double?[most.Length];
            var fixedWidth = new bool[most.Length];
            foreach (var c in _table.Cells.Where(c => c.ColumnSpan == 1))
            {
                if (c.WidthPercent is { } p) percent[c.Column] = Math.Max(percent[c.Column] ?? 0, p);
                if (c.Width != null) fixedWidth[c.Column] = true;
            }
            if (sum <= target + 0.5 && percent.All(p => p == null))
            {
                // spazio in più: alle colonne senza una larghezza scritta, in proporzione
                var grow = Enumerable.Range(0, most.Length).Where(i => !fixedWidth[i]).ToList();
                if (grow.Count == 0) grow = Enumerable.Range(0, most.Length).ToList();
                double basis = grow.Sum(i => most[i]);
                var wide = (double[])most.Clone();
                foreach (var i in grow) wide[i] += (target - sum) * (basis > 0 ? most[i] / basis : 1.0 / grow.Count);
                return wide;
            }

            var least = Least().Select((v, i) => Math.Min(v, most[i])).ToArray();
            double floor = least.Sum();
            if (floor >= target) return least;
            var want = most.Select((v, i) => percent[i] is { } p ? Math.Max(least[i], p * target) : v).ToArray();
            double wanted = want.Sum();
            if (wanted <= target)
            {
                var free = Enumerable.Range(0, want.Length).Where(i => percent[i] == null && !fixedWidth[i]).ToList();
                if (free.Count == 0) free = Enumerable.Range(0, want.Length).ToList();
                double basis = free.Sum(i => want[i]);
                foreach (var i in free) want[i] += (target - wanted) * (basis > 0 ? want[i] / basis : 1.0 / free.Count);
                return want;
            }
            double room = wanted - floor;
            return want.Select((v, i) => least[i] + (room > 0 ? (target - floor) * (v - least[i]) / room : 0)).ToArray();
        }

        private double Across(TableCell c)
        {
            double w = _gap * (c.ColumnSpan - 1);
            for (int i = 0; i < c.ColumnSpan; i++) w += _columns[c.Column + i];
            return w;
        }

        private Rect Place(TableCell c)
        {
            double x = Edge(0) + _gap, y = Edge(1) + _gap, h = _gap * (c.RowSpan - 1);
            for (int i = 0; i < c.Column; i++) x += _columns[i] + _gap;
            for (int r = 0; r < c.Row; r++) y += _rows[r] + _gap;
            for (int r = 0; r < c.RowSpan; r++) h += _rows[c.Row + r];
            return new Rect(x, y, Across(c), h);
        }

        protected override Size ArrangeOverride(Size final)
        {
            _paint.Arrange(new Rect(final));
            _paint.InvalidateVisual();
            for (int i = 0; i < _table.Cells.Count; i++)
            {
                var c = _table.Cells[i];
                var area = Place(c).Deflate(Inner(c));
                double height = Math.Min(area.Height, _cells[i].DesiredSize.Height);
                _cells[i].Arrange(new Rect(area.X, area.Y + (area.Height - height) * c.Vertical, area.Width, height));
            }
            return final;
        }

        /// <summary>Sfondi e bordi, sotto il contenuto delle celle.</summary>
        private sealed class Paint : Control
        {
            private readonly MailTable _owner;
            public Paint(MailTable owner) { _owner = owner; IsHitTestVisible = false; }
            public override void Render(DrawingContext context) => _owner.Draw(context);
        }

        private void Draw(DrawingContext context)
        {
            var all = new Rect(Bounds.Size);
            if (_table.Background is { } back) context.FillRectangle(new SolidColorBrush(MailColors.Background(back, _dark)), all);
            foreach (var c in _table.Cells)
                if (c.Background is { } fill) context.FillRectangle(new SolidColorBrush(MailColors.Background(fill, _dark)), Snap(Place(c)));
            foreach (var c in _table.Cells) Lines(context, Place(c), c.Borders, centered: _table.Collapsed);
            Lines(context, all, _table.Borders, centered: false);
        }

        /// <summary>Bordi sui pixel interi: tra due celle dello stesso colore non resta una riga chiara.</summary>
        private static Rect Snap(Rect r) => new(new Point(Math.Round(r.X), Math.Round(r.Y)), new Point(Math.Round(r.Right), Math.Round(r.Bottom)));

        private void Lines(DrawingContext context, Rect r, IReadOnlyList<CellBorder> borders, bool centered)
        {
            for (int side = 0; side < 4; side++)
            {
                var b = borders[side];
                if (b.Width <= 0) continue;
                double w = b.Width, o = centered ? w / 2 : 0;
                var line = side switch
                {
                    0 => new Rect(r.X - o, r.Y - o, w, r.Height + 2 * o),
                    1 => new Rect(r.X - o, r.Y - o, r.Width + 2 * o, w),
                    2 => new Rect(r.Right - w + o, r.Y - o, w, r.Height + 2 * o),
                    _ => new Rect(r.X - o, r.Bottom - w + o, r.Width + 2 * o, w),
                };
                // sui pixel interi: linee nette
                line = new Rect(Math.Round(line.X), Math.Round(line.Y), Math.Max(1, Math.Round(line.Width)), Math.Max(1, Math.Round(line.Height)));
                var color = _dark ? MailColors.Text(b.Color, _page) : Color.FromRgb((byte)(b.Color >> 16), (byte)(b.Color >> 8), (byte)b.Color);
                context.FillRectangle(new SolidColorBrush(color, _dark ? 0.6 : 1), line.Intersect(new Rect(Bounds.Size)));
            }
        }

        // ---- Larghezza minima ------------------------------------------------------------------------------

        [ThreadStatic] private static Dictionary<(string, double, bool, FontFamily), double>? _words;

        /// <summary>La parola più lunga (o l'immagine, o la tabella interna): sotto questa larghezza non si va.</summary>
        private static double MinWidthOf(Control control, bool noWrap)
        {
            switch (control)
            {
                case MailTable table: return table.Least().Sum() + table.Frame;
                case TextBlock text: return noWrap ? text.DesiredSize.Width : Math.Min(260, LongestWord(text));
                case Image: return Math.Min(control.DesiredSize.Width, 60);
                case Border { Child: { } child } border: return MinWidthOf(child, noWrap) + border.Padding.Left + border.Padding.Right + border.Margin.Left;
                case Panel panel:
                    double least = 0;
                    foreach (var c in panel.Children) if (c is not Paint) least = Math.Max(least, MinWidthOf(c, noWrap));
                    return least + panel.Margin.Left + panel.Margin.Right;
                default: return 0;
            }
        }

        private static double LongestWord(TextBlock text)
        {
            var words = _words ??= new();
            if (words.Count > 5000) words.Clear();
            double longest = 0;
            foreach (var run in text.Inlines?.OfType<Avalonia.Controls.Documents.Run>() ?? Enumerable.Empty<Avalonia.Controls.Documents.Run>())
            {
                bool bold = run.IsSet(Avalonia.Controls.Documents.TextElement.FontWeightProperty) ? run.FontWeight >= FontWeight.SemiBold : text.FontWeight >= FontWeight.SemiBold;
                double size = run.IsSet(Avalonia.Controls.Documents.TextElement.FontSizeProperty) ? run.FontSize : text.FontSize;
                foreach (var word in (run.Text ?? "").Split(new[] { ' ', '\n', '\t' }, StringSplitOptions.RemoveEmptyEntries))
                {
                    var key = (word, size, bold, text.FontFamily);
                    if (!words.TryGetValue(key, out var width))
                        words[key] = width = new FormattedText(word, CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
                            new Typeface(text.FontFamily, FontStyle.Normal, bold ? FontWeight.Bold : FontWeight.Normal), size, null).WidthIncludingTrailingWhitespace;
                    longest = Math.Max(longest, width);
                }
            }
            return Math.Ceiling(longest) + 1;
        }
    }

    /// <summary>Scorrimento orizzontale solo per la tabella più larga del riquadro: il resto del messaggio resta fermo.</summary>
    internal sealed class TableScroll : ScrollViewer
    {
        private readonly MailTable _table;
        protected override Type StyleKeyOverride => typeof(ScrollViewer);

        public TableScroll(MailTable table)
        {
            _table = table;
            Content = table;
            HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto;
            VerticalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled;
        }

        protected override Size MeasureOverride(Size available)
        {
            _table.ViewWidth = available.Width;
            return base.MeasureOverride(available);
        }
    }
}
