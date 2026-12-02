using System;
using System.Collections.Generic;
using Avalonia;
using Avalonia.Animation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using DockStudio.Core.Localization;

namespace DockStudio.Launcher.Views
{
    /// <summary>
    /// Avviso degli aggiornamenti in basso a destra, sopra l'orologio, come quello delle email in arrivo:
    /// non ruba il primo piano, resta qualche secondo (di più se ci passa sopra il mouse) e si chiude da solo.
    /// Clic sull'avviso = apri DockStudio; "Aggiorna" = installa subito le nuove versioni.
    /// </summary>
    public sealed class UpdateToast : Window
    {
        private static readonly TimeSpan Visible = TimeSpan.FromSeconds(12);

        private readonly DispatcherTimer _timer = new() { Interval = Visible };
        private bool _closing;

        public event Action? OpenChosen;
        public event Action? UpdateChosen;

        /// <param name="names">Le app con una nuova versione, per esempio "DockPDF 0.2.1".</param>
        public UpdateToast(IReadOnlyList<string> names)
        {
            Title = "DockStudio";
            Icon = AppInfo.Icon;
            WindowDecorations = WindowDecorations.None;
            Topmost = true;
            ShowInTaskbar = false;
            ShowActivated = false;
            CanResize = false;
            SizeToContent = SizeToContent.Height;
            Width = 360;
            Opacity = 0;
            Transitions = new Transitions { new DoubleTransition { Property = OpacityProperty, Duration = TimeSpan.FromMilliseconds(180) } };
            this[!BackgroundProperty] = this.GetResourceObservable("DockSurface").ToBinding();

            var logo = new LogoMark { Width = 32, Height = 32, VerticalAlignment = VerticalAlignment.Top };
            var title = new TextBlock
            {
                Text = names.Count == 1 ? Text.T("toast.one") : Text.F("toast.many", names.Count),
                FontWeight = FontWeight.SemiBold,
                FontSize = 15,
                TextWrapping = TextWrapping.Wrap,
            };
            var body = new TextBlock { Text = string.Join(" · ", names), TextWrapping = TextWrapping.Wrap, Classes = { "muted" } };
            var close = new Button
            {
                Content = "✕",
                Padding = new Thickness(8, 2),
                Background = Brushes.Transparent,
                BorderThickness = new Thickness(0),
                VerticalAlignment = VerticalAlignment.Top,
            };
            ToolTip.SetTip(close, Text.T("toast.close"));
            close.Click += (_, _) => Dismiss();

            var update = new Button { Content = Text.T("toast.update"), Classes = { "accent" } };
            update.Click += (_, _) => { Dismiss(); UpdateChosen?.Invoke(); };
            var later = new Button { Content = Text.T("toast.later") };
            later.Click += (_, _) => Dismiss();
            var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { update, later } };

            var text = new StackPanel { Spacing = 4, Children = { title, body } };
            var top = new DockPanel();
            DockPanel.SetDock(logo, Dock.Left);
            DockPanel.SetDock(close, Dock.Right);
            logo.Margin = new Thickness(0, 2, 12, 0);
            top.Children.Add(logo);
            top.Children.Add(close);
            top.Children.Add(text);

            var panel = new StackPanel { Spacing = 14, Children = { top, buttons } };
            buttons.Margin = new Thickness(44, 0, 0, 0);
            var frame = new Border
            {
                Child = panel,
                Padding = new Thickness(16, 14, 10, 16),
                BorderThickness = new Thickness(1),
                Cursor = new Cursor(StandardCursorType.Hand),
            };
            frame[!Border.BorderBrushProperty] = this.GetResourceObservable("DockLine").ToBinding();
            Content = frame;

            // Clic sull'avviso (non sui pulsanti) = apri DockStudio.
            frame.PointerReleased += (_, e) =>
            {
                if (e.InitialPressMouseButton != MouseButton.Left || InsideButton(e.Source as Visual)) return;
                Dismiss();
                OpenChosen?.Invoke();
            };
            // Con il mouse sopra resta aperto; quando esce riparte il conto alla rovescia.
            PointerEntered += (_, _) => _timer.Stop();
            PointerExited += (_, _) => { _timer.Stop(); _timer.Start(); };
            _timer.Tick += (_, _) => Dismiss();
            Opened += (_, _) => { PlaceInCorner(); Opacity = 1; _timer.Start(); };
            Closed += (_, _) => _timer.Stop();
        }

        private static bool InsideButton(Visual? v)
        {
            for (; v != null; v = v.GetVisualParent())
                if (v is Button) return true;
            return false;
        }

        /// <summary>In basso a destra nell'area di lavoro dello schermo principale (sopra la barra delle applicazioni).</summary>
        private void PlaceInCorner()
        {
            var screen = Screens.Primary ?? Screens.ScreenFromWindow(this);
            if (screen == null) return;
            var area = screen.WorkingArea;
            double scale = screen.Scaling;
            int margin = (int)(16 * scale);
            int w = (int)Math.Ceiling(Bounds.Width * scale);
            int h = (int)Math.Ceiling(Bounds.Height * scale);
            Position = new PixelPoint(area.Right - w - margin, area.Bottom - h - margin);
        }

        public void Dismiss()
        {
            if (_closing) return;
            _closing = true;
            _timer.Stop();
            Opacity = 0;
            DispatcherTimer.RunOnce(Close, TimeSpan.FromMilliseconds(200));
        }
    }
}
