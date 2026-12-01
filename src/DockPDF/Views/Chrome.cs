using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.Threading;

namespace DockPDF.Views
{
    /// <summary>I simboli dell'interfaccia: linee su una griglia di 24×24, disegnate a tratto.</summary>
    internal static class Icons
    {
        public const string Home = "M3,11 L12,4 L21,11 M5,9.5 V20 H10 V14 H14 V20 H19 V9.5";
        public const string Plus = "M12,5 V19 M5,12 H19";
        public const string Close = "M6,6 L18,18 M18,6 L6,18";
        public const string Search = "M10.5,4 A6.5,6.5 0 1 1 10.49,4 Z M15.5,15.5 L20,20";
        public const string Info = "M12,3 A9,9 0 1 1 11.99,3 Z M12,11 V16.5 M12,7.5 V8";
        public const string Save = "M5,4 H16 L20,8 V20 H4 V5 Z M8,4 V9 H15 V4 M7,20 V14 H17 V20";
        public const string Print = "M7,9 V4 H17 V9 M7,17 H4 V10 H20 V17 H17 M7,14 H17 V20 H7 Z";
        public const string Gear = "M12,9 A3,3 0 1 1 11.99,9 Z M12,2.5 V5 M12,19 V21.5 M2.5,12 H5 M19,12 H21.5 M5.3,5.3 L7.1,7.1 M16.9,16.9 L18.7,18.7 M5.3,18.7 L7.1,16.9 M16.9,7.1 L18.7,5.3";
        public const string Help = "M12,3 A9,9 0 1 1 11.99,3 Z M9.5,9.5 A2.5,2.5 0 1 1 13,11.8 C12.3,12.2 12,12.8 12,13.5 M12,17 V17.5";
        public const string ChevronLeft = "M15,5 L8,12 L15,19";
        public const string ChevronRight = "M9,5 L16,12 L9,19";
        public const string ChevronUp = "M5,15 L12,8 L19,15";
        public const string ChevronDown = "M5,9 L12,16 L19,9";
        public const string ZoomIn = "M10.5,4 A6.5,6.5 0 1 1 10.49,4 Z M15.5,15.5 L20,20 M8,10.5 H13 M10.5,8 V13";
        public const string ZoomOut = "M10.5,4 A6.5,6.5 0 1 1 10.49,4 Z M15.5,15.5 L20,20 M8,10.5 H13";
        public const string FitPage = "M4,9 V4 H9 M15,4 H20 V9 M20,15 V20 H15 M9,20 H4 V15";
        public const string FitWidth = "M3,12 H21 M6,9 L3,12 L6,15 M18,9 L21,12 L18,15 M7,4 H17 M7,20 H17";
        public const string Pages = "M8,3 H16 L20,7 V17 H8 Z M16,3 V7 H20 M4,7 V21 H16";
        public const string Bookmark = "M6,3 H18 V21 L12,16.5 L6,21 Z";
        public const string Attachment = "M20,11.5 L12.2,19.3 A5,5 0 0 1 5.1,12.2 L13,4.3 A3.4,3.4 0 0 1 17.8,9.1 L10,16.9 A1.7,1.7 0 0 1 7.6,14.5 L14.8,7.3";
        public const string Select = "M6,3 L6,19 L10.2,15 L13,21 L15.4,20 L12.6,14 L18,14 Z";
        public const string Hand = "M8,12 V5.5 A1.5,1.5 0 0 1 11,5.5 V11 M11,10 V4 A1.5,1.5 0 0 1 14,4 V11 M14,10.5 V5.5 A1.5,1.5 0 0 1 17,5.5 V12 M17,9 A1.5,1.5 0 0 1 20,9 V14 C20,18 17.5,21 13.5,21 C10.5,21 9,19.5 7,17 L4.5,13.5 A1.6,1.6 0 0 1 7,11.6 L8,13";
        public const string Highlighter = "M4,20 H20 M7,16 L14,5 L18,8 L11,19 Z";
        public const string Pen = "M4,20 L5,15 L16,4 L20,8 L9,19 Z M14,6 L18,10";
        public const string TextT = "M5,5 H19 M12,5 V19 M9,19 H15";
        public const string Signature = "M3,16 C6,7 8,7 8,12 C8,16 11,8 13,11 C14,13 16,12 18,10 M3,20 H21";
        public const string Folder = "M3,6 H10 L12,8 H21 V19 H3 Z";
        public const string FolderOpen = "M3,6 H10 L12,8 H20 V10 M3,6 V19 L6,11 H22 L19,19 H3";
        public const string File = "M6,3 H14 L19,8 V21 H6 Z M14,3 V8 H19";
        public const string Pin = "M9,3 H15 M10,3 V9 L7,13 H17 L14,9 V3 M12,13 V21";
        public const string Trash = "M4,7 H20 M9,7 V4 H15 V7 M6,7 L7,21 H17 L18,7";
        public const string Dots = "M5,12 V12.5 M12,12 V12.5 M19,12 V12.5";
        public const string Grip = "M8,9 V9.5 M12,9 V9.5 M16,9 V9.5 M8,15 V15.5 M12,15 V15.5 M16,15 V15.5";
        public const string Fullscreen = "M4,9 V4 H9 M15,4 H20 V9 M20,15 V20 H15 M9,20 H4 V15 M9,9 H15 V15 H9 Z";
        public const string Book = "M12,6 C10,4.5 7,4 3,4.5 V19 C7,18.5 10,19 12,20.5 C14,19 17,18.5 21,19 V4.5 C17,4 14,4.5 12,6 Z M12,6 V20.5";
        public const string SinglePage = "M7,3 H17 V21 H7 Z";
        public const string TwoPages = "M3,5 H11 V19 H3 Z M13,5 H21 V19 H13 Z";
        public const string Properties = "M6,3 H14 L19,8 V21 H6 Z M14,3 V8 H19 M9,12 H16 M9,15 H16 M9,18 H13";
        public const string Copy = "M8,8 H20 V20 H8 Z M4,16 V4 H16";
        public const string Undo = "M9,7 L4,12 L9,17 M4,12 H15 A5,5 0 0 1 15,22";
        public const string Redo = "M15,7 L20,12 L15,17 M20,12 H9 A5,5 0 0 0 9,22";
        public const string Whiteout = "M4,8 H20 V17 H4 Z M8,17 V20 M16,17 V20";
        public const string Rectangle = "M4,6 H20 V18 H4 Z";
        public const string Ellipse = "M12,5 A8,7 0 1 1 11.99,5 Z";
        public const string Line = "M5,19 L19,5";
        public const string Arrow = "M5,19 L19,5 M11,5 H19 V13";
        public const string Image = "M3,5 H21 V19 H3 Z M3,16 L8,11 L12,15 L15,12 L21,18";
        public const string EditText = "M4,5 H14 M9,5 V19 M15,13 L19,9 L21,11 L17,15 L15,15 Z";
        public const string Shield = "M12,3 L19,6 V11 C19,16 16,19 12,21 C8,19 5,16 5,11 V6 Z M9,12 L11,14 L15,10";
        public const string Form = "M4,4 H20 V20 H4 Z M7,8 H17 M7,12 H11 M13,12 H17 M7,16 H17";
        public const string Eraser = "M5,15 L14,6 L19,11 L10,20 H5 Z M9,11 L14,16 M14,20 H20";
        public const string Open = "M3,7 V19 H17 M3,7 H9 L11,9 H17 V11 M6,19 L9,11 H22 L19,19";
        public const string Eye = "M2,12 C5,6.5 8.5,5 12,5 C15.5,5 19,6.5 22,12 C19,17.5 15.5,19 12,19 C8.5,19 5,17.5 2,12 Z M12,9 A3,3 0 1 1 11.99,9 Z";
        public const string Comment = "M4,5 H20 V16 H11 L7,20 V16 H4 Z M8,9 H16 M8,12 H13";
        public const string Underline = "M7,4 V11 A5,5 0 0 0 17,11 V4 M5,20 H19";
        public const string StrikeOut = "M16,6.5 C15,4.5 9,4 8.5,7.5 C8,11 16,10.5 16,15 C16,19 9,19.5 7.5,17 M4,12 H20";
        public const string Squiggly = "M7,4 V10 A5,5 0 0 0 17,10 V4 M3,19 L6,17 L9,19 L12,17 L15,19 L18,17 L21,19";
        public const string Stamp = "M9.5,4 H14.5 L13.5,11 H10.5 Z M5,11 H19 V16 H5 Z M5,20 H19";
        public const string Filter = "M4,5 H20 L14,12.5 V19 L10,17 V12.5 Z";
        public const string Link = "M10,14 A4.2,4.2 0 0 0 16,14 L19,11 A4.2,4.2 0 0 0 13,5 L11.5,6.5 M14,10 A4.2,4.2 0 0 0 8,10 L5,13 A4.2,4.2 0 0 0 11,19 L12.5,17.5";
        public const string LinkWeb = "M12,3 A9,9 0 1 1 11.99,3 Z M3,12 H21 M12,3 C8.5,7 8.5,17 12,21 M12,3 C15.5,7 15.5,17 12,21";
        public const string Unlink = "M10,14 A4.2,4.2 0 0 0 16,14 L19,11 A4.2,4.2 0 0 0 13,5 M14,10 A4.2,4.2 0 0 0 8,10 L5,13 A4.2,4.2 0 0 0 11,19 M4,4 L20,20";
        public const string HeaderFooter = "M5,3 H19 V21 H5 Z M8,6.5 H16 M8,17.5 H16 M8,10 H16 M8,13.5 H13";
        public const string Watermark = "M5,3 H19 V21 H5 Z M8,17 L16,7 M9.5,9 H11.5 M12.5,15 H14.5";
        public const string Background = "M5,3 H19 V21 H5 Z M5,9 L11,3 M5,15 L17,3 M5,21 L19,7 M11,21 L19,13";
        public const string Crop = "M7,3 V17 H21 M3,7 H17 V21";
        public const string Replace = "M4,7 H15 M12,4 L15,7 L12,10 M20,17 H9 M12,14 L9,17 L12,20";
        public const string FieldText = "M3,7 H21 V17 H3 Z M6,10 V14";
        public const string Calendar = "M4,6 H20 V20 H4 Z M4,10 H20 M8,3 V7 M16,3 V7 M8,14 H10 M12,14 H14 M8,17 H10";
        public const string CheckBox = "M4,4 H20 V20 H4 Z M8,12 L11,15 L16,9";
        public const string Radio = "M12,3 A9,9 0 1 1 11.99,3 Z M12,9 A3,3 0 1 1 11.99,9 Z";
        public const string Dropdown = "M3,7 H21 V17 H3 Z M15,10.5 L17,13 L19,10.5 M14,7 V17";
        public const string ListBox = "M4,3 H20 V21 H4 Z M7,7 H17 M7,11 H17 M7,15 H13";
        public const string Button = "M3,7 H21 V17 H3 Z M8,12 H16";
        public const string Cursor = "M6,3 L6,19 L10.2,15 L13,21 L15.4,20 L12.6,14 L18,14 Z";
        public const string Wand = "M4,20 L15,9 M17,3 V6 M15.5,4.5 H18.5 M20,8 V10 M19,9 H21 M12,4 V5.5 M11.25,4.75 H12.75";
        public const string Export = "M12,15 V3 M8,7 L12,3 L16,7 M4,13 V20 H20 V13";
        public const string Import = "M12,3 V15 M8,11 L12,15 L16,11 M4,13 V20 H20 V13";
        public const string Table = "M3,5 H21 V19 H3 Z M3,10 H21 M3,14.5 H21 M9,5 V19 M15,5 V19";
        public const string Flatten = "M4,8 L12,4 L20,8 L12,12 Z M4,13 L12,17 L20,13 M4,18 H20";
        public const string Initials = "M4,17 L7,7 L10,17 M5,13.5 H9 M13,7 V17 M13,7 H16.5 A2.5,2.5 0 0 1 16.5,12 H13 M3,20 H21";
        public const string CheckMark = "M5,12.5 L10,17.5 L19,6.5";
        public const string CrossMark = "M6,6 L18,18 M18,6 L6,18";
        public const string DotMark = "M12,8 A4,4 0 1 1 11.99,8 Z M12,10 A2,2 0 1 1 11.99,10 Z";
        public const string Key = "M8,15 A4,4 0 1 1 7.99,15 Z M10.8,12.2 L19,4 M16,7 L18.5,9.5 M14,9 L16,11";
        public const string ShieldCheck = "M12,3 L19,6 V11 C19,16 16,19 12,21 C8,19 5,16 5,11 V6 Z M9,12 L11,14 L15,10";
        public const string Redact = "M3,6 H21 V11 H3 Z M3,14 H11 M14,14 H21 M3,18 H8 M11,18 H21";
        public const string Sanitize = "M12,3 L19,6 V11 C19,16 16,19 12,21 C8,19 5,16 5,11 V6 Z M9,10 L15,16 M15,10 L9,16";
        public const string Exit = "M15,4 H20 V20 H15 M10,8 L6,12 L10,16 M6,12 H16";
    }

    /// <summary>Un simbolo di <see cref="Icons"/>, disegnato a tratto nel colore indicato (o in quello del testo).</summary>
    public sealed class IconGlyph : Control
    {
        public static readonly StyledProperty<IBrush?> StrokeProperty = AvaloniaProperty.Register<IconGlyph, IBrush?>(nameof(Stroke));

        /// <summary>Il colore del testo del tema, usato quando non si sceglie un colore.</summary>
        public static readonly StyledProperty<IBrush?> ThemeStrokeProperty = AvaloniaProperty.Register<IconGlyph, IBrush?>(nameof(ThemeStroke));

        private readonly Geometry _geometry;

        static IconGlyph()
        {
            AffectsRender<IconGlyph>(StrokeProperty, ThemeStrokeProperty);
        }

        public IconGlyph(string geometry, double size = 18)
        {
            _geometry = Geometry.Parse(geometry);
            Width = Height = size;
            IsHitTestVisible = false;
            this.Bind(ThemeStrokeProperty, this.GetResourceObservable("DockText"));
        }

        public IBrush? Stroke
        {
            get => GetValue(StrokeProperty);
            set => SetValue(StrokeProperty, value);
        }

        public IBrush? ThemeStroke
        {
            get => GetValue(ThemeStrokeProperty);
            set => SetValue(ThemeStrokeProperty, value);
        }

        public double Thickness { get; init; } = 1.7;

        public override void Render(DrawingContext context)
        {
            double s = Math.Min(Bounds.Width, Bounds.Height) / 24.0;
            var pen = new Pen(Stroke ?? ThemeStroke ?? Brushes.Gray, Thickness, lineCap: PenLineCap.Round, lineJoin: PenLineJoin.Round);
            using (context.PushTransform(Matrix.CreateScale(s, s)))
                context.DrawGeometry(null, pen, _geometry);
        }
    }

    /// <summary>Pulsanti piatti con simbolo (per le barre) e altri piccoli pezzi dell'interfaccia.</summary>
    internal static class Chrome
    {
        public static IBrush AccentBrush => new SolidColorBrush(AppInfo.Accent);

        public static IBrush AccentTint(byte alpha = 30) => new SolidColorBrush(Color.FromArgb(alpha, AppInfo.Accent.R, AppInfo.Accent.G, AppInfo.Accent.B));

        /// <summary>Pulsante con solo il simbolo; il suggerimento spiega cosa fa.</summary>
        public static Button IconButton(string icon, string tip, Action click, double size = 18, double padding = 7)
        {
            var button = new Button
            {
                Content = new IconGlyph(icon, size),
                Padding = new Thickness(padding),
                Background = Brushes.Transparent,
                BorderThickness = new Thickness(0),
                CornerRadius = new CornerRadius(6),
                VerticalAlignment = VerticalAlignment.Center,
            };
            ToolTip.SetTip(button, tip);
            button.Click += (_, _) => click();
            return button;
        }

        /// <summary>Come <see cref="IconButton"/>, ma resta "acceso" quando è scelto.</summary>
        public static ToggleButton IconToggle(string icon, string tip, Action click, double size = 18, double padding = 7)
        {
            var button = new ToggleButton
            {
                Classes = { "flat" },
                Content = new IconGlyph(icon, size),
                Padding = new Thickness(padding),
                Background = Brushes.Transparent,
                BorderThickness = new Thickness(0),
                CornerRadius = new CornerRadius(6),
                VerticalAlignment = VerticalAlignment.Center,
            };
            ToolTip.SetTip(button, tip);
            button.Click += (_, _) => click();
            return button;
        }

        /// <summary>Pulsante largo con simbolo colorato e testo, per gli elenchi degli strumenti.</summary>
        public static Button ListButton(string icon, string text, Action click, IBrush? iconBrush = null, string? tip = null)
        {
            var glyph = new IconGlyph(icon, 18);
            if (iconBrush != null) glyph.Stroke = iconBrush;
            var label = new TextBlock { Text = text, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
            var button = new Button
            {
                Content = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12, Children = { glyph, label } },
                HorizontalAlignment = HorizontalAlignment.Stretch,
                HorizontalContentAlignment = HorizontalAlignment.Left,
                Background = Brushes.Transparent,
                BorderThickness = new Thickness(0),
                Padding = new Thickness(10, 8),
                CornerRadius = new CornerRadius(6),
            };
            if (tip != null) ToolTip.SetTip(button, tip);
            button.Click += (_, _) => click();
            return button;
        }

        /// <summary>
        /// Stili della finestra: i pulsanti "flat" scelti hanno uno sfondo leggero del colore di DockPDF (non pieno),
        /// come le schede e gli strumenti dei lettori di PDF.
        /// </summary>
        public static void InstallStyles(Window window)
        {
            var checkedStyle = new Avalonia.Styling.Style(s => s.OfType<ToggleButton>().Class("flat").Class(":checked").Template().OfType<Avalonia.Controls.Presenters.ContentPresenter>().Name("PART_ContentPresenter"))
            {
                Setters =
                {
                    new Avalonia.Styling.Setter(Avalonia.Controls.Presenters.ContentPresenter.BackgroundProperty, AccentTint(34)),
                    new Avalonia.Styling.Setter(Avalonia.Controls.Presenters.ContentPresenter.ForegroundProperty, AccentBrush),
                },
            };
            var hover = new Avalonia.Styling.Style(s => s.OfType<ToggleButton>().Class("flat").Class(":checked").Class(":pointerover").Template().OfType<Avalonia.Controls.Presenters.ContentPresenter>().Name("PART_ContentPresenter"))
            {
                Setters =
                {
                    new Avalonia.Styling.Setter(Avalonia.Controls.Presenters.ContentPresenter.BackgroundProperty, AccentTint(54)),
                    new Avalonia.Styling.Setter(Avalonia.Controls.Presenters.ContentPresenter.ForegroundProperty, AccentBrush),
                },
            };
            window.Styles.Add(checkedStyle);
            window.Styles.Add(hover);
        }

        /// <summary>Titoletto in maiuscolo per le sezioni dei pannelli.</summary>
        public static TextBlock Section(string text) => new()
        {
            Text = text.ToUpperInvariant(),
            FontSize = 11,
            FontWeight = FontWeight.SemiBold,
            Classes = { "muted" },
            Margin = new Thickness(10, 14, 10, 4),
        };

        /// <summary>Riga sottile di separazione, del colore del tema.</summary>
        public static Border Rule(bool vertical = false)
        {
            var b = new Border { Height = vertical ? double.NaN : 1, Width = vertical ? 1 : double.NaN };
            b.Bind(Border.BackgroundProperty, b.GetResourceObservable("DockLine"));
            return b;
        }

        /// <summary>Applica sfondo e bordo del tema a un riquadro.</summary>
        public static T Surface<T>(T border, string background = "DockSurface") where T : Border
        {
            border.Bind(Border.BackgroundProperty, border.GetResourceObservable(background));
            border.Bind(Border.BorderBrushProperty, border.GetResourceObservable("DockLine"));
            return border;
        }

        /// <summary>Dimensione di un file per gli elenchi ("1,3 MB").</summary>
        public static string Size(long bytes) => bytes < 0 ? ""
            : bytes < 1024 ? $"{bytes} B"
            : bytes < 1024 * 1024 ? $"{bytes / 1024.0:0.#} KB"
            : $"{bytes / 1024.0 / 1024.0:0.#} MB";
    }

    /// <summary>I PDF aperti di recente (nelle impostazioni).</summary>
    internal static class RecentFiles
    {
        public static event Action? Changed;

        public static IReadOnlyList<string> All => App.Settings.RecentFiles;

        public static void Add(string path)
        {
            // solo nell'app vera: i controlli automatici non toccano l'elenco di chi usa DockPDF
            if (App.Current == null) return;
            try { path = Path.GetFullPath(path); } catch (Exception) { return; }
            var list = App.Settings.RecentFiles;
            list.RemoveAll(p => string.Equals(p, path, StringComparison.OrdinalIgnoreCase));
            list.Insert(0, path);
            if (list.Count > 30) list.RemoveRange(30, list.Count - 30);
            App.Settings.LastFolder = Path.GetDirectoryName(path);
            App.SettingsStore.Save(App.Settings);
            Changed?.Invoke();
        }

        public static void Remove(string path)
        {
            App.Settings.RecentFiles.RemoveAll(p => string.Equals(p, path, StringComparison.OrdinalIgnoreCase));
            App.SettingsStore.Save(App.Settings);
            Changed?.Invoke();
        }

        public static void Clear()
        {
            App.Settings.RecentFiles.Clear();
            App.SettingsStore.Save(App.Settings);
            Changed?.Invoke();
        }
    }

    /// <summary>
    /// Avviso in basso al centro: un suggerimento o l'esito di un'operazione, con il pulsante per aprire il
    /// file. Sparisce da solo dopo qualche secondo.
    /// </summary>
    public sealed class Toast : Border
    {
        private readonly TextBlock _text = new() { Foreground = Brushes.White, TextWrapping = TextWrapping.Wrap, MaxWidth = 560, VerticalAlignment = VerticalAlignment.Center };
        private readonly Button _action = new() { IsVisible = false, Padding = new Thickness(10, 3), Foreground = Brushes.White, Background = new SolidColorBrush(Color.FromArgb(60, 255, 255, 255)), BorderThickness = new Thickness(0) };
        private readonly Button _reveal = new() { IsVisible = false, Padding = new Thickness(10, 3), Foreground = Brushes.White, Background = new SolidColorBrush(Color.FromArgb(60, 255, 255, 255)), BorderThickness = new Thickness(0) };
        private readonly DispatcherTimer _timer = new();
        private Action? _onAction;
        private string? _path;

        public Toast()
        {
            IsVisible = false;
            HorizontalAlignment = HorizontalAlignment.Center;
            VerticalAlignment = VerticalAlignment.Bottom;
            Margin = new Thickness(0, 0, 0, 28);
            Padding = new Thickness(16, 10);
            CornerRadius = new CornerRadius(8);
            Background = new SolidColorBrush(Color.FromArgb(235, 32, 34, 40));
            BoxShadow = BoxShadows.Parse("0 4 16 0 #40000000");
            Child = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12, Children = { _text, _action, _reveal } };
            _action.Click += (_, _) => { _onAction?.Invoke(); Hide(); };
            _reveal.Content = Text.T("result.reveal");
            _reveal.Click += (_, _) => { if (_path != null) try { Shell.Reveal(_path); } catch (Exception) { /* niente */ } Hide(); };
            _timer.Tick += (_, _) => Hide();
            PointerEntered += (_, _) => _timer.Stop();
            PointerExited += (_, _) => _timer.Start();
        }

        /// <summary>L'ultimo messaggio mostrato (anche per i controlli automatici).</summary>
        public string Message => _text.Text ?? "";

        public void Show(string message, bool error = false, string? actionText = null, Action? action = null, string? revealPath = null, double seconds = 4.5)
        {
            _text.Text = message;
            _text.Foreground = error ? new SolidColorBrush(Color.FromRgb(255, 170, 170)) : Brushes.White;
            _onAction = action;
            _action.Content = actionText;
            _action.IsVisible = actionText != null && action != null;
            _path = revealPath;
            _reveal.IsVisible = revealPath != null;
            IsVisible = true;
            _timer.Stop();
            _timer.Interval = TimeSpan.FromSeconds(action != null || revealPath != null ? seconds + 3 : seconds);
            _timer.Start();
        }

        public void Hide()
        {
            _timer.Stop();
            IsVisible = false;
        }
    }

    /// <summary>Le scorciatoie da tastiera scritte come le mostrano i menu ("Ctrl+Maiusc+S").</summary>
    internal static class Keys
    {
        public static KeyGesture? Parse(string? gesture) => string.IsNullOrEmpty(gesture) ? null : KeyGesture.Parse(gesture);
    }
}
