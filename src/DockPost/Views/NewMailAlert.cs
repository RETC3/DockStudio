using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using DockPost.Engine;

namespace DockPost.Views
{
    /// <summary>
    /// Avviso sul desktop per la posta nuova, in basso a destra sopra la barra delle applicazioni: mittente, oggetto
    /// e inizio del testo; con più messaggi insieme, quanti sono e i primi mittenti. Non prende lo stato attivo,
    /// sparisce da solo dopo qualche secondo (non mentre il mouse ci sta sopra) e un clic apre il messaggio.
    /// Ne resta uno solo: uno nuovo prende il posto di quello aperto.
    /// </summary>
    public sealed class NewMailAlert : Window
    {
        public static readonly TimeSpan Duration = TimeSpan.FromSeconds(7);
        private static NewMailAlert? _current;

        private readonly DispatcherTimer _timer = new() { Interval = Duration };

        public IReadOnlyList<MessageRow> Rows { get; }

        /// <summary>Il titolo (mittente, o "N messaggi nuovi") e il testo sotto: per i controlli e l'accessibilità.</summary>
        public string Heading { get; }
        public string Detail { get; }

        private NewMailAlert(IReadOnlyList<MessageRow> rows, Action<MessageRow?> open)
        {
            Rows = rows;
            Title = "DockPost";
            Icon = AppInfo.Icon;
            WindowDecorations = WindowDecorations.None;
            CanResize = false;
            ShowInTaskbar = false;
            ShowActivated = false;
            Topmost = true;
            Width = 360;
            SizeToContent = SizeToContent.Height;
            WindowStartupLocation = WindowStartupLocation.Manual;

            var first = rows[0];
            if (rows.Count == 1)
            {
                Heading = first.Sender;
                Detail = string.IsNullOrWhiteSpace(first.Subject) ? Text.T("alert.noSubject") : first.Subject;
            }
            else
            {
                Heading = Text.F("alert.many", rows.Count);
                var senders = rows.Select(r => r.Sender).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
                Detail = senders.Count <= 3 ? string.Join(", ", senders) : Text.F("alert.manySenders", string.Join(", ", senders.Take(3)), senders.Count - 3);
            }

            var glyph = new TextBlock
            {
                Text = Icons.Mail, FontFamily = Icons.Font, FontSize = 22,
                Foreground = new SolidColorBrush(AppInfo.Accent), VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 2, 12, 0),
            };
            var app = new TextBlock { Text = "DockPost", FontSize = 11, Opacity = 0.7 };
            var heading = new TextBlock { Text = Heading, FontWeight = FontWeight.SemiBold, FontSize = 14, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 2, 0, 0) };
            var detail = new TextBlock { Text = Detail, TextTrimming = TextTrimming.CharacterEllipsis, MaxLines = 1 };
            var lines = new StackPanel { Spacing = 1, Children = { app, heading, detail } };
            if (rows.Count == 1 && !string.IsNullOrWhiteSpace(first.Preview))
            {
                var preview = new TextBlock { Text = first.Preview.ReplaceLineEndings(" "), TextWrapping = TextWrapping.Wrap, MaxLines = 2, TextTrimming = TextTrimming.CharacterEllipsis, Opacity = 0.75, Margin = new Thickness(0, 2, 0, 0) };
                lines.Children.Add(preview);
            }

            var close = new Button
            {
                Content = new TextBlock { Text = Icons.Close, FontFamily = Icons.Font, FontSize = 10 },
                Background = Brushes.Transparent, BorderThickness = new Thickness(0), Padding = new Thickness(6),
                VerticalAlignment = VerticalAlignment.Top, Cursor = new Cursor(StandardCursorType.Hand),
            };
            Avalonia.Automation.AutomationProperties.SetName(close, Text.T("alert.close"));
            close.Click += (_, e) => { e.Handled = true; Close(); };

            var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto") };
            grid.Children.Add(glyph);
            Grid.SetColumn(lines, 1);
            grid.Children.Add(lines);
            Grid.SetColumn(close, 2);
            grid.Children.Add(close);

            var frame = new Border
            {
                Padding = new Thickness(14, 12, 8, 14),
                BorderThickness = new Thickness(1),
                Child = grid,
                Cursor = new Cursor(StandardCursorType.Hand),
            };
            frame.Bind(Border.BackgroundProperty, frame.GetResourceObservable("DockSurface"));
            frame.Bind(Border.BorderBrushProperty, frame.GetResourceObservable("DockLine"));
            frame.PointerPressed += (_, e) =>
            {
                if (!e.GetCurrentPoint(frame).Properties.IsLeftButtonPressed) return;
                Close();
                open(rows.Count == 1 ? first : null);
            };
            Content = frame;
            Avalonia.Automation.AutomationProperties.SetName(this, Heading + " — " + Detail);

            _timer.Tick += (_, _) => { if (!IsPointerOver) Close(); };
            PointerExited += (_, _) => { _timer.Stop(); _timer.Start(); };
            Opened += (_, _) => { Place(); _timer.Start(); };
            // la finestra prende la sua altezza dopo l'apertura (SizeToContent): ogni volta si rimette nell'angolo,
            // se no resta dov'era con l'altezza di prima, a metà schermo
            PropertyChanged += (_, e) => { if (e.Property == ClientSizeProperty && IsVisible) Place(); };
            Closed += (_, _) => { _timer.Stop(); if (_current == this) _current = null; };
        }

        /// <summary>In basso a destra dell'area di lavoro dello schermo principale, sopra la barra delle applicazioni.</summary>
        private void Place()
        {
            Placements++;
            var screen = Screens.Primary ?? Screens.All.FirstOrDefault();
            if (screen == null) return;
            // la dimensione vera della finestra, con il bordo se c'è; senza, quella del contenuto
            var size = FrameSize ?? ClientSize;
            if (size.Width < 1 || size.Height < 1) size = DesiredSize;
            // un promemoria aperto resta finché non si risponde: la posta nuova si mette sopra, se c'è posto
            var area = screen.WorkingArea;
            int taken = (int)Math.Ceiling(DockPost.Calendars.ReminderAlert.Occupied * screen.Scaling);
            if (taken > 0 && area.Height - taken > size.Height * screen.Scaling * 1.2) area = area.WithHeight(area.Height - taken);
            Position = Corner(area, size, screen.Scaling);
        }

        private int Placements;
        internal int PlacementsForChecks => Placements;
        internal static PixelPoint CornerForChecks(PixelRect area, Size size, double scale) => Corner(area, size, scale);

        /// <summary>Angolo in basso a destra dell'area di lavoro (pixel) per una finestra grande <paramref name="size"/> (DIP).</summary>
        internal static PixelPoint Corner(PixelRect area, Size size, double scale)
        {
            int width = (int)Math.Ceiling(size.Width * scale), height = (int)Math.Ceiling(size.Height * scale);
            int margin = (int)Math.Round(16 * scale);
            return new PixelPoint(Math.Max(area.X, area.Right - width - margin), Math.Max(area.Y, area.Bottom - height - margin));
        }

        /// <summary>
        /// Mostra l'avviso per i messaggi arrivati. Se ce n'è già uno aperto (un altro account appena sincronizzato)
        /// i messaggi si sommano in un avviso solo. <paramref name="open"/> riceve il messaggio da aprire, o null con
        /// più messaggi (si riapre la finestra).
        /// </summary>
        public static NewMailAlert? Show(IReadOnlyList<MessageRow> rows, Action<MessageRow?> open)
        {
            if (rows.Count == 0) return null;
            if (_current is { } old)
            {
                rows = old.Rows.Concat(rows).GroupBy(r => r.Id).Select(g => g.Last()).OrderByDescending(r => r.Date).ToList();
                old.Close();
            }
            var alert = _current = new NewMailAlert(rows, open);
            alert.Show();
            return alert;
        }

        internal static NewMailAlert? Current => _current;
    }
}
