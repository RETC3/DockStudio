using System;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Threading;
using DockStudio.UI;

namespace DockPassword.Views
{
    /// <summary>
    /// La mascotte sul desktop: finestra trasparente sopra le altre. Clic = tabella; trascinamento = la si sposta;
    /// tasto destro = menu. Sparisce da sola mentre un'app è a schermo intero sullo stesso monitor.
    /// </summary>
    public sealed class MascotWindow : Window
    {
        private const int DragThreshold = 5;
        private readonly Settings _settings;
        private readonly DispatcherTimer _watch = new() { Interval = TimeSpan.FromSeconds(1) };
        private PixelPoint _pressedAt, _windowAt;
        private bool _pressed, _dragging;

        public DockMascot Mascot { get; } = new() { Animated = Shell.AnimationsEnabled };

        public event Action? Clicked;
        public event Action? Moved;
        public event Action? HideRequested;
        public event Action? ExitRequested;

        public MascotWindow(Settings settings)
        {
            _settings = settings;
            Title = "DockPassword";
            Icon = AppInfo.Icon;
            WindowDecorations = WindowDecorations.None;
            TransparencyLevelHint = new[] { WindowTransparencyLevel.Transparent };
            Background = Brushes.Transparent;
            Topmost = true;
            ShowInTaskbar = false;
            ShowActivated = false;
            CanResize = false;
            SizeToContent = SizeToContent.WidthAndHeight;
            WindowStartupLocation = WindowStartupLocation.Manual;
            Cursor = new Cursor(StandardCursorType.Hand);
            Content = Mascot;
            ToolTip.SetTip(Mascot, Text.T("mascot.tip"));

            var autostart = new MenuItem { Header = Text.T("menu.autostart"), ToggleType = MenuItemToggleType.CheckBox };
            autostart.Click += (_, _) => Shell.StartsWithWindows = !Shell.StartsWithWindows;
            var menu = new ContextMenu
            {
                Items =
                {
                    Item("menu.open", () => Clicked?.Invoke()),
                    autostart,
                    new Separator(),
                    Item("menu.hide", () => HideRequested?.Invoke()),
                    Item("menu.exit", () => ExitRequested?.Invoke()),
                },
            };
            menu.Opening += (_, _) => autostart.IsChecked = Shell.StartsWithWindows;
            Mascot.ContextMenu = menu;

            Opened += (_, _) =>
            {
                Shell.HideFromSwitcher(Handle);
                Place();
                _watch.Start();
            };
            Closed += (_, _) => _watch.Stop();
            _watch.Tick += (_, _) => Opacity = Shell.IsFullScreenAppOver(Handle) ? 0 : 1;
            // Monitor scollegato o risoluzione cambiata: si torna in un punto visibile.
            Screens.Changed += (_, _) => Place();
        }

        private IntPtr Handle => TryGetPlatformHandle()?.Handle ?? IntPtr.Zero;

        private static MenuItem Item(string key, Action run)
        {
            var item = new MenuItem { Header = Text.T(key) };
            item.Click += (_, _) => run();
            return item;
        }

        private void Place()
        {
            var saved = _settings is { X: { } x, Y: { } y } ? new PixelPoint(x, y) : (PixelPoint?)null;
            var screen = (saved is { } s ? Screens.ScreenFromPoint(s) : null) ?? Screens.Primary;
            if (screen == null) return;
            int size = (int)Math.Ceiling(Mascot.Width * screen.Scaling);
            Position = Fit(saved, size, screen.WorkingArea, (int)(16 * screen.Scaling));
        }

        /// <summary>Il punto salvato, riportato dentro l'area di lavoro; senza punto salvato, in basso a destra.</summary>
        public static PixelPoint Fit(PixelPoint? saved, int size, PixelRect area, int margin)
        {
            var at = saved ?? new PixelPoint(area.Right - size - margin, area.Bottom - size - margin);
            return new PixelPoint(
                Math.Clamp(at.X, area.X, Math.Max(area.X, area.Right - size)),
                Math.Clamp(at.Y, area.Y, Math.Max(area.Y, area.Bottom - size)));
        }

        protected override void OnPointerPressed(PointerPressedEventArgs e)
        {
            base.OnPointerPressed(e);
            if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
            _pressed = true;
            _dragging = false;
            _pressedAt = this.PointToScreen(e.GetPosition(this));
            _windowAt = Position;
            e.Pointer.Capture(this);
        }

        protected override void OnPointerMoved(PointerEventArgs e)
        {
            base.OnPointerMoved(e);
            if (!_pressed) return;
            var delta = this.PointToScreen(e.GetPosition(this)) - _pressedAt;
            if (!_dragging && Math.Abs(delta.X) + Math.Abs(delta.Y) < DragThreshold * RenderScaling) return;
            _dragging = true;
            Position = _windowAt + delta;
        }

        protected override void OnPointerReleased(PointerReleasedEventArgs e)
        {
            base.OnPointerReleased(e);
            if (!_pressed) return;
            _pressed = false;
            e.Pointer.Capture(null);
            if (!_dragging)
            {
                Clicked?.Invoke();
                return;
            }
            // Lasciata a metà fuori dallo schermo, rientra; si salva il punto in cui è davvero.
            (_settings.X, _settings.Y) = (Position.X, Position.Y);
            Place();
            (_settings.X, _settings.Y) = (Position.X, Position.Y);
            Moved?.Invoke();
        }

        protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e)
        {
            base.OnPointerCaptureLost(e);
            _pressed = false;
        }
    }
}
