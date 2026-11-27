using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using DockPDF.Engine;
using DockPDF.Platform;
using DockStudio.UI.Windows;
using static DockPDF.Text;

namespace DockPDF.Views
{
    /// <summary>
    /// La stampa: stampante (con le sue proprietà), pagine, copie, adattamento al foglio. ShowDialog&lt;PrintJob?&gt;
    /// restituisce null se si annulla.
    /// </summary>
    public sealed class PrintWindow : DockWindow
    {
        private readonly ComboBox _printer = new() { HorizontalAlignment = HorizontalAlignment.Stretch };
        private readonly NumericUpDown _copies = new() { Minimum = 1, Maximum = 999, Value = 1, Increment = 1, FormatString = "0", Width = 130 };
        private readonly RadioButton _all = new() { GroupName = "pages", IsChecked = true };
        private readonly RadioButton _current = new() { GroupName = "pages" };
        private readonly RadioButton _range = new() { GroupName = "pages" };
        private readonly TextBox _rangeText = new() { Width = 160, PlaceholderText = "1-3, 5, 8" };
        private readonly ComboBox _scale = new() { HorizontalAlignment = HorizontalAlignment.Stretch };
        private readonly CheckBox _rotate = new() { IsChecked = true };
        private readonly CheckBox _gray = new();
        private readonly TextBlock _error = new() { Classes = { "error" }, IsVisible = false, TextWrapping = TextWrapping.Wrap };
        private readonly int _pageCount;
        private readonly int _currentPage;
        private byte[]? _devMode;

        public PrintWindow(string fileName, int pageCount, int currentPage) : base(AppInfo.Branding)
        {
            _pageCount = pageCount;
            _currentPage = currentPage;
            Title = T("print.title");
            Icon = AppInfo.Icon;
            Width = 460;

            IReadOnlyList<string> printers = Array.Empty<string>();
            string? def = null;
            if (OperatingSystem.IsWindows())
                try { (printers, def) = Printing.Printers(); } catch (Exception) { /* nessuna stampante */ }
            _printer.ItemsSource = printers;
            _printer.SelectedItem = def != null && printers.Contains(def) ? def : printers.FirstOrDefault();
            _printer.SelectionChanged += (_, _) => _devMode = null;
            var properties = ButtonFor(T("print.properties"), EditProperties);

            _all.Content = F("print.all", pageCount);
            _current.Content = F("print.current", currentPage + 1);
            _range.Content = T("print.range");
            _rangeText.GotFocus += (_, _) => _range.IsChecked = true;
            _scale.ItemsSource = new[] { T("print.scaleShrink"), T("print.scaleFit"), T("print.scaleActual") };
            _scale.SelectedIndex = 0;
            _rotate.Content = T("print.autoRotate");
            _gray.Content = T("print.gray");

            var printerRow = new DockPanel();
            DockPanel.SetDock(properties, Dock.Right);
            properties.Margin = new Thickness(8, 0, 0, 0);
            printerRow.Children.Add(properties);
            printerRow.Children.Add(_printer);

            var ok = ButtonFor(T("print.print"), Confirm, accent: true);
            ok.IsEnabled = printers.Count > 0;
            SetBody(
                Text(T("print.title"), "heading"),
                Text(fileName, "muted"),
                Text(T("print.printer")),
                printers.Count > 0 ? printerRow : Text(T("print.noPrinters"), "error"),
                Text(T("print.pages")),
                _all,
                _current,
                new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { _range, _rangeText } },
                new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10, Children = { new TextBlock { Text = T("print.copies"), VerticalAlignment = VerticalAlignment.Center }, _copies } },
                Text(T("print.scale")),
                _scale,
                _rotate,
                _gray,
                _error,
                Buttons(ButtonFor(T("common.cancel"), () => Close(null)), ok));
        }

        private void EditProperties()
        {
            if (!OperatingSystem.IsWindows() || _printer.SelectedItem is not string printer) return;
            var handle = TryGetPlatformHandle()?.Handle ?? IntPtr.Zero;
            if (Printing.EditProperties(handle, printer, _devMode) is { } mode) _devMode = mode;
        }

        private void Confirm()
        {
            if (_printer.SelectedItem is not string printer) return;
            IReadOnlyList<int> pages;
            if (_current.IsChecked == true) pages = new[] { _currentPage };
            else if (_range.IsChecked == true)
            {
                var parsed = ParseRange(_rangeText.Text ?? "", _pageCount);
                if (parsed == null)
                {
                    _error.Text = F("print.badRange", _pageCount);
                    _error.IsVisible = true;
                    return;
                }
                pages = parsed;
            }
            else pages = Enumerable.Range(0, _pageCount).ToList();
            var scale = _scale.SelectedIndex switch { 1 => PrintScale.Fit, 2 => PrintScale.Actual, _ => PrintScale.ShrinkLarge };
            Close(new PrintJob(printer, pages, (int)(_copies.Value ?? 1), scale, _rotate.IsChecked == true, _gray.IsChecked == true, _devMode));
        }

        /// <summary>"1-3, 5, 8-" → indici da 0, nell'ordine scritto. Null se non si capisce o esce dal documento.</summary>
        public static List<int>? ParseRange(string text, int count)
        {
            var result = new List<int>();
            foreach (var raw in text.Split(new[] { ',', ';' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                var parts = raw.Split('-', StringSplitOptions.TrimEntries);
                if (parts.Length == 1 && int.TryParse(parts[0], out int single) && single >= 1 && single <= count) result.Add(single - 1);
                else if (parts.Length == 2)
                {
                    int from = parts[0].Length == 0 ? 1 : int.TryParse(parts[0], out int a) ? a : -1;
                    int to = parts[1].Length == 0 ? count : int.TryParse(parts[1], out int b) ? b : -1;
                    if (from < 1 || to < 1 || from > count || to > count) return null;
                    int step = from <= to ? 1 : -1;
                    for (int i = from; i != to + step; i += step) result.Add(i - 1);
                }
                else return null;
            }
            return result.Count > 0 ? result : null;
        }
    }

    /// <summary>Le proprietà del documento: file, pagine, formato, autore, date, protezione.</summary>
    public sealed class PropertiesWindow : DockWindow
    {
        public PropertiesWindow(EditorWorkspace editor) : base(AppInfo.Branding)
        {
            Title = T("props.title");
            Icon = AppInfo.Icon;
            Width = 520;
            var doc = editor.Document;
            var p = doc.Properties();
            var info = new FileInfo(editor.FilePath!);
            var (w, h) = doc.PageSize(Math.Clamp(editor.CurrentPage, 0, doc.PageCount - 1));
            int signatures = 0;
            try { signatures = doc.Signatures().Count; } catch (Exception) { /* niente */ }
            string Date(DateTime? d) => d?.ToString("g", CultureInfo.CurrentCulture) ?? "—";
            string Or(string s) => string.IsNullOrWhiteSpace(s) ? "—" : s;

            var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*"), Margin = new Thickness(0, 6, 0, 0) };
            int row = 0;
            void Row(string key, string value)
            {
                grid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
                var k = new TextBlock { Text = T(key), Classes = { "muted" }, Margin = new Thickness(0, 3, 18, 3) };
                var v = new SelectableTextBlock { Text = value, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 3) };
                Grid.SetRow(k, row);
                Grid.SetRow(v, row);
                Grid.SetColumn(v, 1);
                grid.Children.Add(k);
                grid.Children.Add(v);
                row++;
            }
            Row("props.file", info.Name);
            Row("props.folder", info.DirectoryName ?? "");
            Row("props.size", info.Exists ? $"{Chrome.Size(info.Length)} ({info.Length:N0} byte)" : "—");
            Row("props.pages", doc.PageCount.ToString(CultureInfo.CurrentCulture));
            Row("props.pageSize", $"{w / 72 * 25.4:0} × {h / 72 * 25.4:0} mm ({PaperName(w, h)})");
            Row("props.version", Or(p.Version));
            Row("props.titleField", Or(p.Title));
            Row("props.author", Or(p.Author));
            Row("props.subject", Or(p.Subject));
            Row("props.keywords", Or(p.Keywords));
            Row("props.creator", Or(p.Creator));
            Row("props.producer", Or(p.Producer));
            Row("props.created", Date(p.Created));
            Row("props.modified", Date(p.Modified));
            Row("props.security", T(doc.IsEncrypted ? "props.protected" : "props.notProtected"));
            Row("props.signatures", signatures == 0 ? "—" : signatures.ToString(CultureInfo.CurrentCulture));
            Row("props.fields", editor.Fields.Count == 0 ? "—" : editor.Fields.Count.ToString(CultureInfo.CurrentCulture));

            SetBody(
                Text(T("props.title"), "heading"),
                grid,
                Buttons(ButtonFor(T("common.close"), Close, accent: true)));
        }

        /// <summary>Il nome del formato carta più vicino (A4, Letter…), o "personalizzato".</summary>
        private static string PaperName(double w, double h)
        {
            double a = Math.Min(w, h), b = Math.Max(w, h);
            (string Name, double A, double B)[] papers =
            {
                ("A3", 842, 1191), ("A4", 595, 842), ("A5", 420, 595), ("Letter", 612, 792), ("Legal", 612, 1008),
            };
            foreach (var p in papers)
                if (Math.Abs(a - p.A) < 6 && Math.Abs(b - p.B) < 6)
                    return p.Name + (w > h ? " " + T("props.landscape") : "");
            return T("props.custom");
        }
    }

    /// <summary>Elenco delle scorciatoie da tastiera.</summary>
    public sealed class ShortcutsWindow : DockWindow
    {
        public ShortcutsWindow(IEnumerable<AppCommand> commands) : base(AppInfo.Branding)
        {
            Title = T("cmd.shortcuts");
            Icon = AppInfo.Icon;
            Width = 520;
            var list = new StackPanel { Spacing = 2 };
            foreach (var c in commands.Where(c => c.Gesture != null))
            {
                var row = new DockPanel();
                var key = new TextBlock { Text = AppCommand.Display(c.Gesture!), Classes = { "muted" } };
                DockPanel.SetDock(key, Dock.Right);
                row.Children.Add(key);
                row.Children.Add(new TextBlock { Text = c.Label });
                list.Children.Add(row);
            }
            SetBody(
                Text(T("cmd.shortcuts"), "heading"),
                new ScrollViewer { Content = list, MaxHeight = 520 },
                Buttons(ButtonFor(T("common.close"), Close, accent: true)));
        }
    }

    /// <summary>Un comando dell'app: nei menu, nella ricerca dei comandi (Ctrl+K) e nelle scorciatoie.</summary>
    public sealed record AppCommand(string Id, string Label, string? Gesture, Action Run, Func<bool>? Enabled = null, Func<bool>? Checked = null)
    {
        public bool IsEnabled => Enabled?.Invoke() ?? true;

        public KeyGesture? KeyGesture => Gesture == null ? null : KeyGesture.Parse(Gesture);

        /// <summary>La scorciatoia scritta per le persone ("Ctrl+Maiusc+S", "Ctrl++").</summary>
        public static string Display(string gesture) => gesture
            .Replace("OemPlus", "+").Replace("OemMinus", "−").Replace("Shift", T("key.shift"))
            .Replace("PageUp", T("key.pageUp")).Replace("PageDown", T("key.pageDown"))
            .Replace("OemComma", ",").Replace("Oem5", "\\").Replace("D0", "0").Replace("D1", "1").Replace("D2", "2");
    }

    /// <summary>
    /// Ricerca di strumenti e comandi (Ctrl+K): si scrive, si sceglie con le frecce, Invio esegue. Trova anche i
    /// file recenti.
    /// </summary>
    public sealed class CommandPalette : Border
    {
        private readonly TextBox _box = new() { PlaceholderText = T("palette.placeholder"), BorderThickness = new Thickness(0), FontSize = 15 };
        private readonly ListBox _list = new() { MaxHeight = 380, Background = Brushes.Transparent };
        private readonly Func<IEnumerable<AppCommand>> _commands;

        public CommandPalette(Func<IEnumerable<AppCommand>> commands)
        {
            _commands = commands;
            IsVisible = false;
            Width = 560;
            HorizontalAlignment = HorizontalAlignment.Center;
            VerticalAlignment = VerticalAlignment.Top;
            Margin = new Thickness(0, 60, 0, 0);
            CornerRadius = new CornerRadius(12);
            BorderThickness = new Thickness(1);
            BoxShadow = BoxShadows.Parse("0 10 40 0 #45000000");
            Padding = new Thickness(6);
            Chrome.Surface(this);
            var searchRow = new DockPanel { Margin = new Thickness(10, 4) };
            var glyph = new IconGlyph(Icons.Search, 18) { Margin = new Thickness(0, 0, 8, 0) };
            DockPanel.SetDock(glyph, Dock.Left);
            searchRow.Children.Add(glyph);
            searchRow.Children.Add(_box);
            Child = new StackPanel { Spacing = 4, Children = { searchRow, Chrome.Rule(), _list } };
            _box.TextChanged += (_, _) => Filter();
            _box.KeyDown += (_, e) =>
            {
                switch (e.Key)
                {
                    case Key.Down:
                        _list.SelectedIndex = Math.Min(_list.ItemCount - 1, _list.SelectedIndex + 1);
                        _list.ScrollIntoView(_list.SelectedIndex);
                        e.Handled = true;
                        break;
                    case Key.Up:
                        _list.SelectedIndex = Math.Max(0, _list.SelectedIndex - 1);
                        _list.ScrollIntoView(_list.SelectedIndex);
                        e.Handled = true;
                        break;
                    case Key.Enter:
                        RunSelected();
                        e.Handled = true;
                        break;
                    case Key.Escape:
                        Hide();
                        e.Handled = true;
                        break;
                }
            };
            _list.DoubleTapped += (_, _) => RunSelected();
            _list.Tapped += (_, _) => RunSelected();
            LostFocus += (_, _) =>
            {
                if (!IsKeyboardFocusWithin) Avalonia.Threading.Dispatcher.UIThread.Post(() => { if (!IsKeyboardFocusWithin) Hide(); });
            };
        }

        public void Show()
        {
            IsVisible = true;
            _box.Text = "";
            Filter();
            Avalonia.Threading.Dispatcher.UIThread.Post(() => _box.Focus());
        }

        public void Hide() => IsVisible = false;

        private void Filter()
        {
            var words = (_box.Text ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries);
            var matches = _commands()
                .Where(c => c.IsEnabled && words.All(w => Normalize(c.Label).Contains(Normalize(w), StringComparison.OrdinalIgnoreCase)))
                .Take(60)
                .ToList();
            _list.ItemsSource = matches.Select(c =>
            {
                var row = new DockPanel { Tag = c, Margin = new Thickness(4, 2) };
                if (c.Gesture != null)
                {
                    var key = new TextBlock { Text = AppCommand.Display(c.Gesture), Classes = { "muted" }, FontSize = 12, VerticalAlignment = VerticalAlignment.Center };
                    DockPanel.SetDock(key, Dock.Right);
                    row.Children.Add(key);
                }
                row.Children.Add(new TextBlock { Text = c.Label, VerticalAlignment = VerticalAlignment.Center });
                return row;
            }).ToList();
            _list.SelectedIndex = matches.Count > 0 ? 0 : -1;
        }

        private static string Normalize(string s) => new string(s.Normalize(System.Text.NormalizationForm.FormD)
            .Where(ch => CharUnicodeInfo.GetUnicodeCategory(ch) != UnicodeCategory.NonSpacingMark).ToArray());

        private void RunSelected()
        {
            if (_list.SelectedItem is not DockPanel { Tag: AppCommand command }) return;
            Hide();
            command.Run();
        }
    }
}
