using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using DockPDF.Engine;
using DockStudio.UI.Windows;

namespace DockPDF.Views
{
    /// <summary>La destinazione di un link: un indirizzo, oppure una pagina del documento (da 0).</summary>
    public sealed record LinkTarget(string? Url, int Page);

    /// <summary>Piccoli aiuti comuni alle finestre della modifica avanzata.</summary>
    internal static class Dialogs
    {
        public static string L(string key) => DockPDF.Text.T(key);
        public static string LF(string key, params object?[] args) => DockPDF.Text.F(key, args);

        public const double PointsPerMm = 72 / 25.4;

        public static TextBlock Label(string text, params string[] classes)
        {
            var t = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center };
            foreach (var c in classes) t.Classes.Add(c);
            return t;
        }

        public static StackPanel Row(double spacing, params Control[] children)
        {
            var panel = new StackPanel { Orientation = Orientation.Horizontal, Spacing = spacing };
            foreach (var c in children)
            {
                c.VerticalAlignment = VerticalAlignment.Center;
                panel.Children.Add(c);
            }
            return panel;
        }

        public static NumericUpDown Number(double value, double min, double max, double step = 1, string format = "0", double width = 132) =>
            new() { Value = (decimal)value, Minimum = (decimal)min, Maximum = (decimal)max, Increment = (decimal)step, FormatString = format, Width = width };

        public static double Value(NumericUpDown n) => (double)(n.Value ?? 0);

        /// <summary>Una fila di colori da scegliere; quello scelto ha il bordo marcato.</summary>
        public static StackPanel Swatches(IReadOnlyList<uint> colors, uint selected, Action<uint> changed)
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
            var buttons = new List<(Button Button, uint Color)>();
            void Mark(uint chosen)
            {
                foreach (var (b, c) in buttons)
                {
                    b.BorderThickness = new Thickness(c == chosen ? 3 : 1);
                    b.BorderBrush = c == chosen ? new SolidColorBrush(AppInfo.Accent) : Brushes.Gray;
                }
            }
            foreach (var color in colors)
            {
                var a = new Argb(color);
                var button = new Button
                {
                    Width = 26,
                    Height = 26,
                    Padding = new Thickness(0),
                    CornerRadius = new CornerRadius(13),
                    Background = new SolidColorBrush(a.A == 0 ? Colors.White : Color.FromArgb(255, a.R, a.G, a.B)),
                };
                if (a.A == 0)
                {
                    // nessun colore: bianco con una riga rossa di traverso
                    button.Content = new Avalonia.Controls.Shapes.Line
                    {
                        StartPoint = new Point(5, 19),
                        EndPoint = new Point(19, 5),
                        Stroke = new SolidColorBrush(Color.FromRgb(0xD3, 0x2F, 0x2F)),
                        StrokeThickness = 2,
                    };
                    ToolTip.SetTip(button, L("common.none"));
                }
                button.Click += (_, _) => { Mark(color); changed(color); };
                buttons.Add((button, color));
                row.Children.Add(button);
            }
            Mark(selected);
            return row;
        }

        /// <summary>"Tutte le pagine" oppure "dalla pagina … alla pagina …".</summary>
        public sealed class PageChoice : StackPanel
        {
            private readonly RadioButton _all = new() { GroupName = "markPages", IsChecked = true };
            private readonly RadioButton _range = new() { GroupName = "markPages" };
            private readonly NumericUpDown _from;
            private readonly NumericUpDown _to;

            public PageChoice(int count, int first, int last)
            {
                Spacing = 6;
                _all.Content = LF("marks.allPages", count);
                _range.Content = L("marks.fromPage");
                _from = Number(first + 1, 1, count, width: 124);
                _to = Number((last < 0 ? count - 1 : last) + 1, 1, count, width: 124);
                _range.IsChecked = first > 0 || (last >= 0 && last < count - 1);
                _all.IsChecked = !_range.IsChecked;
                _from.ValueChanged += (_, _) => _range.IsChecked = true;
                _to.ValueChanged += (_, _) => _range.IsChecked = true;
                Children.Add(Label(L("marks.pages")));
                Children.Add(_all);
                Children.Add(Row(8, _range, _from, Label(L("marks.toPage")), _to));
            }

            public (int First, int Last) Value => _range.IsChecked == true
                ? ((int)Dialogs.Value(_from) - 1, (int)Dialogs.Value(_to) - 1)
                : (0, -1);
        }
    }

    /// <summary>Destinazione di un link: indirizzo web (o e-mail) oppure pagina del documento.</summary>
    public sealed class LinkWindow : DockWindow
    {
        private readonly RadioButton _web = new() { GroupName = "linkTarget", IsChecked = true };
        private readonly RadioButton _page = new() { GroupName = "linkTarget" };
        private readonly TextBox _url = new() { PlaceholderText = "https://", HorizontalAlignment = HorizontalAlignment.Stretch };
        private readonly NumericUpDown _number;
        private readonly TextBlock _error = new() { Classes = { "error" }, IsVisible = false, TextWrapping = TextWrapping.Wrap };

        public LinkWindow(EditableLink? link, int pageCount) : base(AppInfo.Branding)
        {
            Title = Dialogs.L(link == null ? "links.newTitle" : "links.editTitle");
            Icon = AppInfo.Icon;
            Width = 440;
            _web.Content = Dialogs.L("links.web");
            _page.Content = Dialogs.L("links.page");
            _number = Dialogs.Number(Math.Max(0, link?.TargetPage ?? 0) + 1, 1, Math.Max(1, pageCount));
            if (link != null)
            {
                _url.Text = link.Url ?? "";
                _page.IsChecked = link.Url == null && link.TargetPage >= 0;
                _web.IsChecked = !_page.IsChecked;
            }
            _url.GotFocus += (_, _) => _web.IsChecked = true;
            _number.GotFocus += (_, _) => _page.IsChecked = true;
            _url.KeyDown += (_, e) => { if (e.Key == Key.Enter) { Confirm(); e.Handled = true; } };
            SetBody(
                Text(Title, "heading"),
                Text(Dialogs.L("links.hint"), "muted"),
                _web,
                _url,
                Dialogs.Row(10, _page, _number, Dialogs.Label(Dialogs.LF("links.ofPages", pageCount), "muted")),
                _error,
                Buttons(ButtonFor(Dialogs.L("common.cancel"), () => Close(null)), ButtonFor(Dialogs.L("common.ok"), Confirm, accent: true)));
            Opened += (_, _) => _url.Focus();
        }

        /// <summary>L'indirizzo come va nel PDF: senza schema si intende https://, con la chiocciola mailto:.</summary>
        public static string? NormalizeUrl(string? text)
        {
            var url = (text ?? "").Trim();
            if (url.Length == 0 || url.Contains(' ')) return null;
            if (url.StartsWith("http://", StringComparison.OrdinalIgnoreCase) || url.StartsWith("https://", StringComparison.OrdinalIgnoreCase)
                || url.StartsWith("mailto:", StringComparison.OrdinalIgnoreCase))
                return url;
            if (url.Contains('@') && !url.Contains('/')) return "mailto:" + url;
            return url.Contains('.') ? "https://" + url : null;
        }

        private void Confirm()
        {
            if (_page.IsChecked == true)
            {
                Close(new LinkTarget(null, (int)Dialogs.Value(_number) - 1));
                return;
            }
            var url = NormalizeUrl(_url.Text);
            if (url == null)
            {
                _error.Text = Dialogs.L("links.badUrl");
                _error.IsVisible = true;
                return;
            }
            Close(new LinkTarget(url, -1));
        }
    }

    /// <summary>
    /// Intestazione e piè di pagina, filigrana o sfondo: le impostazioni con un'anteprima. ShowDialog&lt;MarkSpec?&gt;.
    /// </summary>
    public sealed class MarkWindow : DockWindow
    {
        private static readonly uint[] TextColors = { 0xFF1D1F24, 0xFF5F6368, 0xFF9AA0A6, 0xFF1B2A6B, 0xFF1E6FE0, 0xFFD32F2F, 0xFF2E7D32 };
        private static readonly uint[] PaperColors = { 0xFFFFF6DA, 0xFFFDEBEC, 0xFFE8F1FD, 0xFFE8F5E9, 0xFFF3E8FD, 0xFFF1F3F4 };

        private readonly MarkKind _kind;
        private readonly int _pageCount;
        private readonly MarkPreview _preview;
        private readonly Dialogs.PageChoice _pages;
        private readonly TextBlock _error = new() { Classes = { "error" }, IsVisible = false, TextWrapping = TextWrapping.Wrap };
        private Func<MarkSpec?> _build = () => null;

        public MarkWindow(MarkKind kind, MarkSpec? existing, int pageCount, int currentPage) : base(AppInfo.Branding)
        {
            _kind = kind;
            _pageCount = pageCount;
            string key = EditorWorkspace.MarkKey(kind);
            Title = Dialogs.L((existing != null ? "marks.update." : "marks.add.") + key);
            Icon = AppInfo.Icon;
            Width = 760;
            _preview = new MarkPreview { Width = 210, Height = 297, VerticalAlignment = VerticalAlignment.Top, Page = currentPage, PageCount = pageCount };
            _pages = new Dialogs.PageChoice(pageCount, existing?.First ?? 0, existing?.Last ?? -1);

            Control settings = kind switch
            {
                MarkKind.HeaderFooter => HeaderFooter(existing as HeaderFooterSpec ?? new HeaderFooterSpec()),
                MarkKind.Watermark => Watermark(existing as WatermarkSpec ?? new WatermarkSpec { Text = Dialogs.L("marks.defaultWatermark") }),
                _ => BackgroundSettings(existing as BackgroundSpec ?? new BackgroundSpec()),
            };
            var column = new StackPanel { Spacing = 12, Children = { settings, _pages } };
            var layout = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 22 };
            layout.Children.Add(column);
            var previewBox = new StackPanel { Spacing = 6, Children = { Dialogs.Label(Dialogs.L("marks.preview"), "muted"), _preview } };
            Grid.SetColumn(previewBox, 1);
            layout.Children.Add(previewBox);
            SetBody(
                Text(Title, "heading"),
                layout,
                _error,
                Buttons(ButtonFor(Dialogs.L("common.cancel"), () => Close(null)), ButtonFor(Dialogs.L("marks.apply"), Confirm, accent: true)));
            Refresh();
        }

        /// <summary>Le impostazioni come sono ora nella finestra (per l'anteprima e per i controlli automatici).</summary>
        public MarkSpec? Current
        {
            get
            {
                var spec = _build();
                if (spec == null) return null;
                var (first, last) = _pages.Value;
                return spec with { First = first, Last = last };
            }
        }

        private void Refresh()
        {
            _preview.Spec = Current;
            _preview.InvalidateVisual();
        }

        private void Confirm()
        {
            var spec = Current;
            string? problem = spec switch
            {
                HeaderFooterSpec h when h.IsEmpty => "marks.emptyHeader",
                WatermarkSpec w when string.IsNullOrWhiteSpace(w.Text) && w.Image == null => "marks.emptyWatermark",
                null => "marks.emptyWatermark",
                _ => null,
            };
            if (spec != null && spec.First > (spec.Last < 0 ? _pageCount - 1 : spec.Last)) problem = "marks.badPages";
            if (problem != null)
            {
                _error.Text = Dialogs.L(problem);
                _error.IsVisible = true;
                return;
            }
            Close(spec);
        }

        // ---- Intestazione e piè di pagina ---------------------------------------------------------------

        private Control HeaderFooter(HeaderFooterSpec start)
        {
            var boxes = new TextBox[6];
            string[] values = { start.HeaderLeft, start.HeaderCenter, start.HeaderRight, start.FooterLeft, start.FooterCenter, start.FooterRight };
            TextBox? last = null;
            var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,*,*"), RowDefinitions = new RowDefinitions("Auto,Auto,Auto"), ColumnSpacing = 8, RowSpacing = 8 };
            string[] columns = { "marks.left", "marks.center", "marks.right" };
            for (int c = 0; c < 3; c++)
            {
                var head = Dialogs.Label(Dialogs.L(columns[c]), "muted");
                Grid.SetColumn(head, c + 1);
                grid.Children.Add(head);
            }
            for (int r = 0; r < 2; r++)
            {
                var label = Dialogs.Label(Dialogs.L(r == 0 ? "marks.header" : "marks.footer"));
                Grid.SetRow(label, r + 1);
                grid.Children.Add(label);
                for (int c = 0; c < 3; c++)
                {
                    var box = new TextBox { Text = values[r * 3 + c], MinWidth = 120 };
                    box.GotFocus += (_, _) => last = box;
                    box.TextChanged += (_, _) => Refresh();
                    Grid.SetRow(box, r + 1);
                    Grid.SetColumn(box, c + 1);
                    grid.Children.Add(box);
                    boxes[r * 3 + c] = box;
                }
            }
            last = boxes[4];

            var tokens = new WrapPanel { Orientation = Orientation.Horizontal };
            foreach (var (token, label) in new[] { ("{n}", "marks.token.page"), ("{N}", "marks.token.pages"), ("{date}", "marks.token.date"), ("{file}", "marks.token.file") })
            {
                var b = new Button { Content = "+ " + Dialogs.L(label), Margin = new Thickness(0, 0, 6, 6) };
                b.Click += (_, _) =>
                {
                    var target = last ?? boxes[4];
                    int at = Math.Clamp(target.CaretIndex, 0, target.Text?.Length ?? 0);
                    target.Text = (target.Text ?? "").Insert(at, token);
                    target.CaretIndex = at + token.Length;
                    target.Focus();
                };
                tokens.Children.Add(b);
            }

            var family = new ComboBox { ItemsSource = new[] { Dialogs.L("font.sans"), Dialogs.L("font.serif"), Dialogs.L("font.mono") }, SelectedIndex = Math.Min(2, (int)start.Family), Width = 170 };
            var size = Dialogs.Number(start.Size, 6, 72, 1, "0", 132);
            uint color = start.Color;
            var colors = Dialogs.Swatches(TextColors, color, c => { color = c; Refresh(); });
            var top = Dialogs.Number(Math.Round(start.Top / Dialogs.PointsPerMm), 0, 100, 1, "0", 112);
            var bottom = Dialogs.Number(Math.Round(start.Bottom / Dialogs.PointsPerMm), 0, 100, 1, "0", 112);
            var side = Dialogs.Number(Math.Round(start.Side / Dialogs.PointsPerMm), 0, 100, 1, "0", 112);
            var number = Dialogs.Number(start.StartNumber, 0, 100000, 1, "0", 132);
            family.SelectionChanged += (_, _) => Refresh();
            foreach (var n in new[] { size, top, bottom, side, number }) n.ValueChanged += (_, _) => Refresh();

            _build = () => new HeaderFooterSpec
            {
                HeaderLeft = boxes[0].Text ?? "",
                HeaderCenter = boxes[1].Text ?? "",
                HeaderRight = boxes[2].Text ?? "",
                FooterLeft = boxes[3].Text ?? "",
                FooterCenter = boxes[4].Text ?? "",
                FooterRight = boxes[5].Text ?? "",
                Family = (FontFamilyKind)Math.Max(0, family.SelectedIndex),
                Size = Dialogs.Value(size),
                Color = color,
                Top = Dialogs.Value(top) * Dialogs.PointsPerMm,
                Bottom = Dialogs.Value(bottom) * Dialogs.PointsPerMm,
                Side = Dialogs.Value(side) * Dialogs.PointsPerMm,
                StartNumber = (int)Dialogs.Value(number),
            };
            return new StackPanel
            {
                Spacing = 10,
                Children =
                {
                    grid,
                    Dialogs.Label(Dialogs.L("marks.tokens"), "muted"),
                    tokens,
                    Dialogs.Row(10, Dialogs.Label(Dialogs.L("marks.font")), family, size, Dialogs.Label("pt", "muted")),
                    Dialogs.Row(10, Dialogs.Label(Dialogs.L("marks.color")), colors),
                    Dialogs.Label(Dialogs.L("marks.margins"), "muted"),
                    new WrapPanel { Orientation = Orientation.Horizontal, ItemSpacing = 14, LineSpacing = 6, Children = { Dialogs.Row(8, Dialogs.Label(Dialogs.L("marks.marginTop")), top), Dialogs.Row(8, Dialogs.Label(Dialogs.L("marks.marginBottom")), bottom), Dialogs.Row(8, Dialogs.Label(Dialogs.L("marks.marginSide")), side) } },
                    Dialogs.Row(10, Dialogs.Label(Dialogs.L("marks.startNumber")), number),
                },
            };
        }

        // ---- Filigrana ------------------------------------------------------------------------------------

        private Control Watermark(WatermarkSpec start)
        {
            var useText = new RadioButton { GroupName = "wmKind", Content = Dialogs.L("marks.text"), IsChecked = true };
            var useImage = new RadioButton { GroupName = "wmKind", Content = Dialogs.L("marks.image") };
            var text = new TextBox { Text = start.Text, HorizontalAlignment = HorizontalAlignment.Stretch };
            var family = new ComboBox { ItemsSource = new[] { Dialogs.L("font.sans"), Dialogs.L("font.serif"), Dialogs.L("font.mono") }, SelectedIndex = Math.Min(2, (int)start.Family), Width = 170 };
            var bold = new CheckBox { Content = Dialogs.L("editor.bold"), IsChecked = start.Bold };
            var fit = new CheckBox { Content = Dialogs.L("marks.fitSize"), IsChecked = start.Size <= 0 };
            var size = Dialogs.Number(start.Size > 0 ? start.Size : 72, 6, 400, 2, "0", 132);
            uint color = start.Color;
            var colors = Dialogs.Swatches(TextColors, color, c => { color = c; Refresh(); });
            var opacity = new Slider { Minimum = 5, Maximum = 100, Value = Math.Round(start.Opacity * 100), Width = 200 };
            var opacityText = Dialogs.Label("", "muted");
            var rotation = Dialogs.Number(start.Rotation, -180, 180, 15, "0", 132);
            var above = new RadioButton { GroupName = "wmPlace", Content = Dialogs.L("marks.above"), IsChecked = !start.Behind };
            var behind = new RadioButton { GroupName = "wmPlace", Content = Dialogs.L("marks.behind"), IsChecked = start.Behind };
            byte[]? image = start.Image;
            var imageName = Dialogs.Label(image != null ? Dialogs.L("marks.imageChosen") : "", "muted");
            var scale = new Slider { Minimum = 10, Maximum = 100, Value = Math.Round(start.Scale * 100), Width = 200 };
            var pick = new Button { Content = Dialogs.L("marks.pickImage") };
            pick.Click += async (_, _) =>
            {
                var files = await Pick.Files(this, Dialogs.L("marks.pickImage"), false, Pick.ImageFiles);
                if (files.Count == 0) return;
                try
                {
                    image = EditorWorkspace.ImageBytes(files[0]);
                    imageName.Text = Path.GetFileName(files[0]);
                    useImage.IsChecked = true;
                    _preview.Image = null;
                    Refresh();
                }
                catch (Exception)
                {
                    imageName.Text = Dialogs.LF("open.failed", Path.GetFileName(files[0]));
                }
            };
            text.TextChanged += (_, _) => { useText.IsChecked = true; Refresh(); };
            foreach (var r in new[] { useText, useImage, above, behind }) r.IsCheckedChanged += (_, _) => Refresh();
            foreach (var c in new[] { bold, fit }) c.IsCheckedChanged += (_, _) => Refresh();
            family.SelectionChanged += (_, _) => Refresh();
            size.ValueChanged += (_, _) => { fit.IsChecked = false; Refresh(); };
            rotation.ValueChanged += (_, _) => Refresh();
            opacity.PropertyChanged += (_, e) => { if (e.Property == RangeBase.ValueProperty) { opacityText.Text = $"{opacity.Value:0}%"; Refresh(); } };
            scale.PropertyChanged += (_, e) => { if (e.Property == RangeBase.ValueProperty) Refresh(); };
            opacityText.Text = $"{opacity.Value:0}%";
            var scaleRow = Dialogs.Row(10, Dialogs.Label(Dialogs.L("marks.imageSize")), scale);
            scaleRow.IsVisible = useImage.IsChecked == true;
            useImage.IsCheckedChanged += (_, _) => scaleRow.IsVisible = useImage.IsChecked == true;

            _build = () => new WatermarkSpec
            {
                Text = useText.IsChecked == true ? text.Text ?? "" : "",
                Image = useImage.IsChecked == true ? image : null,
                Family = (FontFamilyKind)Math.Max(0, family.SelectedIndex),
                Bold = bold.IsChecked == true,
                Size = fit.IsChecked == true ? 0 : Dialogs.Value(size),
                Color = color,
                Opacity = opacity.Value / 100,
                Rotation = Dialogs.Value(rotation),
                Behind = behind.IsChecked == true,
                Scale = scale.Value / 100,
            };
            return new StackPanel
            {
                Spacing = 10,
                Children =
                {
                    useText,
                    text,
                    Dialogs.Row(10, Dialogs.Label(Dialogs.L("marks.font")), family, bold),
                    Dialogs.Row(10, fit, size, Dialogs.Label("pt", "muted")),
                    Dialogs.Row(10, Dialogs.Label(Dialogs.L("marks.color")), colors),
                    useImage,
                    Dialogs.Row(10, pick, imageName),
                    scaleRow,
                    Dialogs.Row(10, Dialogs.Label(Dialogs.L("marks.opacity")), opacity, opacityText),
                    Dialogs.Row(10, Dialogs.Label(Dialogs.L("marks.rotation")), rotation, Dialogs.Label("°", "muted")),
                    Dialogs.Row(16, above, behind),
                },
            };
        }

        // ---- Sfondo ---------------------------------------------------------------------------------------

        private Control BackgroundSettings(BackgroundSpec start)
        {
            var useColor = new RadioButton { GroupName = "bgKind", Content = Dialogs.L("marks.color"), IsChecked = true };
            var useImage = new RadioButton { GroupName = "bgKind", Content = Dialogs.L("marks.image") };
            uint color = start.Color;
            var colors = Dialogs.Swatches(PaperColors, color, c => { color = c; useColor.IsChecked = true; Refresh(); });
            byte[]? image = start.Image;
            var imageName = Dialogs.Label("", "muted");
            var pick = new Button { Content = Dialogs.L("marks.pickImage") };
            pick.Click += async (_, _) =>
            {
                var files = await Pick.Files(this, Dialogs.L("marks.pickImage"), false, Pick.ImageFiles);
                if (files.Count == 0) return;
                try
                {
                    image = EditorWorkspace.ImageBytes(files[0]);
                    imageName.Text = Path.GetFileName(files[0]);
                    useImage.IsChecked = true;
                    _preview.Image = null;
                    Refresh();
                }
                catch (Exception)
                {
                    imageName.Text = Dialogs.LF("open.failed", Path.GetFileName(files[0]));
                }
            };
            var opacity = new Slider { Minimum = 5, Maximum = 100, Value = Math.Round(start.Opacity * 100), Width = 200 };
            var opacityText = Dialogs.Label($"{opacity.Value:0}%", "muted");
            opacity.PropertyChanged += (_, e) => { if (e.Property == RangeBase.ValueProperty) { opacityText.Text = $"{opacity.Value:0}%"; Refresh(); } };
            foreach (var r in new[] { useColor, useImage }) r.IsCheckedChanged += (_, _) => Refresh();
            _build = () => new BackgroundSpec
            {
                Color = color,
                Image = useImage.IsChecked == true ? image : null,
                Opacity = opacity.Value / 100,
            };
            return new StackPanel
            {
                Spacing = 10,
                Children =
                {
                    Dialogs.Label(Dialogs.L("marks.backgroundHint"), "muted"),
                    useColor,
                    colors,
                    useImage,
                    Dialogs.Row(10, pick, imageName),
                    Dialogs.Row(10, Dialogs.Label(Dialogs.L("marks.opacity")), opacity, opacityText),
                },
            };
        }
    }

    /// <summary>Anteprima su una pagina A4 vuota (come sarà sulla pagina corrente).</summary>
    internal sealed class MarkPreview : Control
    {
        public MarkSpec? Spec { get; set; }
        public int Page { get; set; }
        public int PageCount { get; set; } = 1;
        public Bitmap? Image { get; set; }
        private byte[]? _imageData;

        public override void Render(DrawingContext dc)
        {
            const double pageW = 595, pageH = 842;
            double s = Math.Min(Bounds.Width / pageW, Bounds.Height / pageH);
            var page = new Rect(0, 0, pageW * s, pageH * s);
            dc.DrawRectangle(Brushes.White, new Pen(Brushes.Gray, 1), page);
            // finte righe di testo
            var line = new SolidColorBrush(Color.FromRgb(0xDA, 0xDC, 0xE0));
            var spec = Spec;
            bool behind = spec is BackgroundSpec || spec is WatermarkSpec { Behind: true };
            if (behind) DrawSpec(dc, spec!, s, pageW, pageH);
            for (int i = 0; i < 18; i++)
                dc.DrawRectangle(line, null, new Rect(60 * s, (120 + i * 34) * s, (i % 4 == 3 ? 300 : 470) * s, 10 * s));
            if (!behind && spec != null) DrawSpec(dc, spec, s, pageW, pageH);
        }

        private Bitmap? BitmapOf(byte[]? data)
        {
            if (data == null) return null;
            if (!ReferenceEquals(data, _imageData) || Image == null)
            {
                _imageData = data;
                Image = EditDrawing.Image(data);
            }
            return Image;
        }

        private void DrawSpec(DrawingContext dc, MarkSpec spec, double s, double w, double h)
        {
            switch (spec)
            {
                case HeaderFooterSpec hf:
                {
                    var c = new Argb(hf.Color);
                    void Put(string text, double x, double y, TextAlignment align, bool bottom)
                    {
                        if (string.IsNullOrWhiteSpace(text)) return;
                        var ft = EditDrawing.Text(hf.Expand(text, Page, PageCount), hf.Family, hf.Size, c, false, false, s, null);
                        double left = align switch { TextAlignment.Center => x * s - ft.Width / 2, TextAlignment.Right => x * s - ft.Width, _ => x * s };
                        dc.DrawText(ft, new Point(left, bottom ? y * s - ft.Height : y * s));
                    }
                    Put(hf.HeaderLeft, hf.Side, hf.Top, TextAlignment.Left, false);
                    Put(hf.HeaderCenter, w / 2, hf.Top, TextAlignment.Center, false);
                    Put(hf.HeaderRight, w - hf.Side, hf.Top, TextAlignment.Right, false);
                    Put(hf.FooterLeft, hf.Side, h - hf.Bottom, TextAlignment.Left, true);
                    Put(hf.FooterCenter, w / 2, h - hf.Bottom, TextAlignment.Center, true);
                    Put(hf.FooterRight, w - hf.Side, h - hf.Bottom, TextAlignment.Right, true);
                    break;
                }
                case WatermarkSpec wm:
                {
                    using var _ = dc.PushTransform(Matrix.CreateTranslation(-w * s / 2, -h * s / 2) * Matrix.CreateRotation(-wm.Rotation * Math.PI / 180) * Matrix.CreateTranslation(w * s / 2, h * s / 2));
                    using var __ = dc.PushOpacity(Math.Clamp(wm.Opacity, 0, 1));
                    if (BitmapOf(wm.Image) is { } bitmap)
                    {
                        double ratio = bitmap.Size.Width / Math.Max(1, bitmap.Size.Height);
                        double iw = w * Math.Clamp(wm.Scale, 0.05, 1.5) * s, ih = iw / ratio;
                        dc.DrawImage(bitmap, new Rect((w * s - iw) / 2, (h * s - ih) / 2, iw, ih));
                    }
                    else if (!string.IsNullOrWhiteSpace(wm.Text))
                    {
                        var c = new Argb(wm.Color);
                        double size = wm.Size;
                        if (size <= 0)
                        {
                            var probe = EditDrawing.Text(wm.Text, wm.Family, 100, c, wm.Bold, false, 1, null);
                            size = PdfMarks.FitSize(probe.Width / 100, probe.Height / 100 * 0.75, wm.Rotation, w, h);
                        }
                        var ft = EditDrawing.Text(wm.Text, wm.Family, size, c, wm.Bold, false, s, null);
                        dc.DrawText(ft, new Point((w * s - ft.Width) / 2, (h * s - ft.Height) / 2));
                    }
                    break;
                }
                case BackgroundSpec bg:
                {
                    using var _ = dc.PushOpacity(Math.Clamp(bg.Opacity, 0, 1));
                    if (BitmapOf(bg.Image) is { } bitmap)
                    {
                        double ratio = bitmap.Size.Width / Math.Max(1, bitmap.Size.Height);
                        double iw = w * s, ih = iw / ratio;
                        if (ih > h * s) { ih = h * s; iw = ih * ratio; }
                        dc.DrawImage(bitmap, new Rect((w * s - iw) / 2, (h * s - ih) / 2, iw, ih));
                    }
                    else
                    {
                        var c = new Argb(bg.Color);
                        dc.DrawRectangle(new SolidColorBrush(Color.FromArgb(255, c.R, c.G, c.B)), null, new Rect(0, 0, w * s, h * s));
                    }
                    break;
                }
            }
        }
    }

    /// <summary>Ritaglio: i margini disegnati e a quali pagine applicarli. ShowDialog&lt;IReadOnlyList&lt;int&gt;?&gt;.</summary>
    public sealed class CropWindow : DockWindow
    {
        private readonly RadioButton _this = new() { GroupName = "cropPages", IsChecked = true };
        private readonly RadioButton _all = new() { GroupName = "cropPages" };
        private readonly RadioButton _range = new() { GroupName = "cropPages" };
        private readonly TextBox _rangeText = new() { Width = 160, PlaceholderText = "1-3, 5, 8" };
        private readonly TextBlock _error = new() { Classes = { "error" }, IsVisible = false, TextWrapping = TextWrapping.Wrap };
        private readonly int _count;
        private readonly int _page;

        public CropWindow(int count, int page, PageRect box, PageGeometry g) : base(AppInfo.Branding)
        {
            _count = count;
            _page = page;
            Title = Dialogs.L("crop.title");
            Icon = AppInfo.Icon;
            Width = 460;
            string Mm(double points) => (points / Dialogs.PointsPerMm).ToString("0", CultureInfo.CurrentCulture);
            _this.Content = Dialogs.LF("crop.thisPage", page + 1);
            _all.Content = Dialogs.LF("marks.allPages", count);
            _range.Content = Dialogs.L("print.range");
            _rangeText.GotFocus += (_, _) => _range.IsChecked = true;
            SetBody(
                Text(Title, "heading"),
                Text(Dialogs.LF("crop.margins", Mm(box.X), Mm(box.Y), Mm(g.ViewWidth - box.Right), Mm(g.ViewHeight - box.Bottom)), "muted"),
                Text(Dialogs.LF("crop.size", Mm(box.Width), Mm(box.Height))),
                Text(Dialogs.L("marks.pages")),
                _this,
                _all,
                Dialogs.Row(8, _range, _rangeText),
                Text(Dialogs.L("crop.hint"), "muted"),
                _error,
                Buttons(ButtonFor(Dialogs.L("common.cancel"), () => Close(null)), ButtonFor(Dialogs.L("crop.apply"), Confirm, accent: true)));
        }

        private void Confirm()
        {
            if (_this.IsChecked == true) Close((IReadOnlyList<int>)new[] { _page });
            else if (_all.IsChecked == true) Close((IReadOnlyList<int>)Enumerable.Range(0, _count).ToList());
            else if (PrintWindow.ParseRange(_rangeText.Text ?? "", _count) is { } pages) Close((IReadOnlyList<int>)pages);
            else
            {
                _error.Text = Dialogs.LF("print.badRange", _count);
                _error.IsVisible = true;
            }
        }
    }

    /// <summary>Trova e sostituisci in tutto il documento (riga per riga).</summary>
    public sealed class ReplaceWindow : DockWindow
    {
        private readonly EditorWorkspace _editor;
        private readonly TextBox _find = new() { HorizontalAlignment = HorizontalAlignment.Stretch };
        private readonly TextBox _replace = new() { HorizontalAlignment = HorizontalAlignment.Stretch };
        private readonly CheckBox _case = new();
        private readonly CheckBox _words = new();
        private readonly TextBlock _result = new() { TextWrapping = TextWrapping.Wrap };
        private readonly Button _go;

        public ReplaceWindow(EditorWorkspace editor) : base(AppInfo.Branding)
        {
            _editor = editor;
            Title = Dialogs.L("replace.title");
            Icon = AppInfo.Icon;
            Width = 460;
            _case.Content = Dialogs.L("reader.matchCase");
            _words.Content = Dialogs.L("reader.wholeWords");
            _go = ButtonFor(Dialogs.L("replace.all"), () => _ = RunAsync(), accent: true);
            _find.KeyDown += (_, e) => { if (e.Key == Key.Enter) { _ = RunAsync(); e.Handled = true; } };
            _replace.KeyDown += (_, e) => { if (e.Key == Key.Enter) { _ = RunAsync(); e.Handled = true; } };
            SetBody(
                Text(Title, "heading"),
                Text(Dialogs.L("replace.find")),
                _find,
                Text(Dialogs.L("replace.with")),
                _replace,
                Dialogs.Row(16, _case, _words),
                Text(Dialogs.L("replace.hint"), "muted"),
                _result,
                Buttons(ButtonFor(Dialogs.L("common.close"), () => Close()), _go));
            Opened += (_, _) => _find.Focus();
        }

        public string FindText { get => _find.Text ?? ""; set => _find.Text = value; }
        public string ReplaceText { get => _replace.Text ?? ""; set => _replace.Text = value; }
        public string Result => _result.Text ?? "";

        public async Task RunAsync()
        {
            if (string.IsNullOrEmpty(_find.Text)) return;
            _go.IsEnabled = false;
            try
            {
                int n = await _editor.ReplaceAllAsync(_find.Text, _replace.Text ?? "", _case.IsChecked == true, _words.IsChecked == true);
                _result.Text = n > 0 ? Dialogs.LF("replace.done", n) : Dialogs.L("replace.none");
            }
            finally
            {
                _go.IsEnabled = true;
            }
        }
    }
}
