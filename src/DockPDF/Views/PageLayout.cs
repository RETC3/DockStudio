using System;
using System.Linq;
using Avalonia;
using Avalonia.Controls;

namespace DockPDF.Views
{
    /// <summary>Come stanno le pagine: una per riga o due affiancate.</summary>
    public enum PageMode
    {
        Single,
        Two,
    }

    /// <summary>
    /// Le pagine del documento, centrate: una per riga oppure a coppie (con la prima da sola, come una copertina,
    /// se si sceglie). Le pagine nascoste (vista a pagina singola non continua) non occupano spazio.
    /// </summary>
    public sealed class PageLayoutPanel : Panel
    {
        public static readonly StyledProperty<PageMode> ModeProperty = AvaloniaProperty.Register<PageLayoutPanel, PageMode>(nameof(Mode));
        public static readonly StyledProperty<bool> CoverProperty = AvaloniaProperty.Register<PageLayoutPanel, bool>(nameof(Cover));
        public static readonly StyledProperty<double> GapProperty = AvaloniaProperty.Register<PageLayoutPanel, double>(nameof(Gap), 14);

        static PageLayoutPanel()
        {
            AffectsMeasure<PageLayoutPanel>(ModeProperty, CoverProperty, GapProperty);
        }

        public PageMode Mode
        {
            get => GetValue(ModeProperty);
            set => SetValue(ModeProperty, value);
        }

        /// <summary>Nella vista a due pagine, la prima pagina da sola (come la copertina di un libro).</summary>
        public bool Cover
        {
            get => GetValue(CoverProperty);
            set => SetValue(CoverProperty, value);
        }

        public double Gap
        {
            get => GetValue(GapProperty);
            set => SetValue(GapProperty, value);
        }

        /// <summary>La riga in cui sta la pagina <paramref name="index"/>.</summary>
        public int RowOf(int index) => Mode == PageMode.Single ? index : Cover ? (index + 1) / 2 : index / 2;

        /// <summary>Le pagine della riga <paramref name="row"/> (prima e ultima, comprese).</summary>
        public (int First, int Last) PagesOfRow(int row)
        {
            int count = Children.Count;
            if (Mode == PageMode.Single) return (row, row);
            int first = Cover ? (row == 0 ? 0 : row * 2 - 1) : row * 2;
            int last = Cover && row == 0 ? 0 : Math.Min(count - 1, first + 1);
            return (first, last);
        }

        public int RowCount => Children.Count == 0 ? 0 : RowOf(Children.Count - 1) + 1;

        protected override Size MeasureOverride(Size availableSize)
        {
            double width = 0, height = 0;
            int rows = 0;
            foreach (var (first, last) in Rows())
            {
                double w = 0, h = 0;
                int visible = 0;
                for (int i = first; i <= last; i++)
                {
                    var c = Children[i];
                    c.Measure(Size.Infinity);
                    if (!c.IsVisible) continue;
                    w += c.DesiredSize.Width;
                    h = Math.Max(h, c.DesiredSize.Height);
                    visible++;
                }
                if (visible == 0) continue;
                w += (visible - 1) * Gap;
                width = Math.Max(width, w);
                height += h;
                rows++;
            }
            if (rows > 1) height += (rows - 1) * Gap;
            return new Size(width, height);
        }

        protected override Size ArrangeOverride(Size finalSize)
        {
            double y = 0;
            bool any = false;
            foreach (var (first, last) in Rows())
            {
                var visible = Enumerable.Range(first, last - first + 1).Select(i => Children[i]).Where(c => c.IsVisible).ToList();
                if (visible.Count == 0) continue;
                if (any) y += Gap;
                any = true;
                double rowW = visible.Sum(c => c.DesiredSize.Width) + (visible.Count - 1) * Gap;
                double rowH = visible.Max(c => c.DesiredSize.Height);
                double x = Math.Max(0, (finalSize.Width - rowW) / 2);
                // con la copertina da sola, la prima pagina sta a destra (come un libro aperto)
                if (Mode == PageMode.Two && Cover && first == 0 && visible.Count == 1 && Children.Count > 1)
                    x = Math.Max(0, finalSize.Width / 2 + Gap / 2);
                foreach (var c in visible)
                {
                    c.Arrange(new Rect(x, y + (rowH - c.DesiredSize.Height) / 2, c.DesiredSize.Width, c.DesiredSize.Height));
                    x += c.DesiredSize.Width + Gap;
                }
                y += rowH;
            }
            foreach (var c in Children.Where(c => !c.IsVisible)) c.Arrange(default);
            return finalSize;
        }

        private System.Collections.Generic.IEnumerable<(int First, int Last)> Rows()
        {
            for (int r = 0; r < RowCount; r++) yield return PagesOfRow(r);
        }
    }
}
