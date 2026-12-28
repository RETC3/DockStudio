using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.VisualTree;
using DockPost.Engine.Calendars;
using DockPost.Views;
using DockStudio.Core.Localization;
using static DockPost.Text;

namespace DockPost.Calendars
{
    public enum CalendarView { Day, WorkWeek, Week, Month }

    /// <summary>Un periodo scelto nel calendario, dove creare un appuntamento.</summary>
    public sealed record Slot(DateTime Start, DateTime End, bool AllDay);

    /// <summary>
    /// La parte del calendario dove si vedono gli appuntamenti (ore o mese). Clic e trascinamento sono qui, uguali
    /// per tutte le viste; che cosa fare lo decide la pagina.
    /// </summary>
    public abstract class CalendarSurface : Decorator
    {
        /// <summary>Di quanto si deve muovere il mouse perché sia un trascinamento e non un clic.</summary>
        private const double Threshold = 5;

        protected IReadOnlyList<EventItem> Items { get; private set; } = Array.Empty<EventItem>();
        protected IReadOnlyDictionary<string, Color> Colors { get; private set; } = new Dictionary<string, Color>();
        public DateTime First { get; private set; }
        public int Days { get; private set; }
        public EventItem? Selected { get; private set; }
        public Slot? Slot { get; private set; }

        public event Action? SelectionChanged;
        public event Action<EventItem>? Opened;
        public event Action<Slot>? Created;
        /// <summary>Spostato o allungato: nuovo inizio e nuova fine.</summary>
        public event Action<EventItem, DateTime, DateTime>? Moved;
        public event Action<EventBlock>? MenuRequested;
        public event Action<DateTime>? DayRequested;

        private EventItem? _pressed;
        private Point _pressedAt;
        private bool _resize;
        private Slot? _slotStart;
        private EventItem? _ghost;

        protected CalendarSurface()
        {
            Focusable = true;
            AddHandler(PointerPressedEvent, OnPressed);
            AddHandler(PointerMovedEvent, OnMoved);
            AddHandler(PointerReleasedEvent, OnReleased);
            // cominciando a trascinare il mouse passa dal riquadro alla pagina: quella perdita non è un annullamento
            AddHandler(PointerCaptureLostEvent, (_, e) => { if (e.Source == this) CancelDrag(); });
        }

        public void Show(DateTime first, int days, IReadOnlyList<EventItem> items, IReadOnlyDictionary<string, Color> colors)
        {
            (First, Days, Items, Colors) = (first, days, items, colors);
            if (Selected is { } s) Selected = items.FirstOrDefault(i => Same(i, s));
            CancelDrag();
            Build();
        }

        protected static bool Same(EventItem a, EventItem b) => a.CalendarId == b.CalendarId && a.Uid == b.Uid && a.Key == b.Key;

        protected abstract void Build();
        /// <summary>Il momento sotto il mouse; null fuori dal calendario.</summary>
        protected abstract Slot? SlotAt(Point p);
        protected abstract void ShowSlot(Slot? slot);
        protected abstract void ShowGhost(EventItem? item);
        protected virtual bool CanResize => false;

        public void Select(EventItem? item)
        {
            Selected = item;
            if (item != null) { Slot = null; ShowSlot(null); }
            foreach (var b in this.GetVisualDescendants().OfType<EventBlock>()) b.IsSelected = item != null && Same(b.Item, item);
            SelectionChanged?.Invoke();
        }

        public void SelectSlot(Slot? slot)
        {
            Slot = slot;
            if (slot != null && Selected != null) Select(null);
            ShowSlot(slot);
        }

        protected EventBlock Block(EventItem item, bool compact, bool continued = false)
        {
            var block = new EventBlock(item, Colors.GetValueOrDefault(item.CalendarId, AppInfo.Accent), compact, continued) { IsSelected = Selected != null && Same(item, Selected) };
            block.GotFocus += (_, e) => { if (e.NavigationMethod is NavigationMethod.Tab or NavigationMethod.Directional) Select(item); };
            return block;
        }

        protected void GoToDay(DateTime day) => DayRequested?.Invoke(day);

        // ---- Mouse ---------------------------------------------------------------------------------------

        private void OnPressed(object? sender, PointerPressedEventArgs e)
        {
            if (e.Source is not Visual v || v.FindAncestorOfType<Button>(includeSelf: true) != null || v.FindAncestorOfType<Avalonia.Controls.Primitives.ScrollBar>(includeSelf: true) != null) return;
            var point = e.GetCurrentPoint(this);
            var block = v.FindAncestorOfType<EventBlock>(includeSelf: true);
            if (block == null) Focus(NavigationMethod.Pointer); else block.Focus(NavigationMethod.Pointer);
            e.Handled = true;
            if (block != null)
            {
                Select(block.Item);
                if (point.Properties.IsRightButtonPressed) { MenuRequested?.Invoke(block); return; }
                if (e.ClickCount == 2) { _pressed = null; Opened?.Invoke(block.Item); return; }
                _pressed = block.Item;
                _pressedAt = point.Position;
                _resize = CanResize && block.Resizable && e.GetPosition(block).Y >= block.Bounds.Height - EventBlock.Grip;
                return;
            }
            if (SlotAt(point.Position) is not { } slot) return;
            SelectSlot(slot);
            if (!point.Properties.IsLeftButtonPressed) return;
            if (e.ClickCount == 2) { _slotStart = null; Created?.Invoke(slot); return; }
            _slotStart = slot;
        }

        private void OnMoved(object? sender, PointerEventArgs e)
        {
            var p = e.GetCurrentPoint(this);
            if (_pressed == null && _slotStart == null) return;
            if (!p.Properties.IsLeftButtonPressed) { CancelDrag(); return; }
            if (_slotStart is { } first)
            {
                // tirando sullo sfondo si sceglie un periodo
                if (SlotAt(p.Position) is { } to && to.AllDay == first.AllDay && (to.AllDay || to.Start.Date == first.Start.Date))
                    SelectSlot(first with { Start = to.Start < first.Start ? to.Start : first.Start, End = to.End > first.End ? to.End : first.End });
                return;
            }
            if (_ghost == null && Math.Abs(p.Position.X - _pressedAt.X) < Threshold && Math.Abs(p.Position.Y - _pressedAt.Y) < Threshold) return;
            if (_ghost == null) e.Pointer.Capture(this);
            _ghost = Dragged(_pressed!, _pressedAt, p.Position, _resize);
            ShowGhost(_ghost);
        }

        /// <summary>L'appuntamento come sarebbe lasciandolo qui.</summary>
        protected abstract EventItem Dragged(EventItem item, Point from, Point to, bool resize);

        private void OnReleased(object? sender, PointerReleasedEventArgs e)
        {
            _slotStart = null;
            var (item, ghost) = (_pressed, _ghost);
            CancelDrag();
            if (item == null || ghost == null) return;
            e.Pointer.Capture(null);
            if (ghost.Start != item.Start || ghost.End != item.End) Moved?.Invoke(item, ghost.Start, ghost.End);
        }

        /// <summary>Esc, o il mouse perso: tutto resta com'era. True se si stava trascinando.</summary>
        public bool CancelDrag()
        {
            bool dragging = _ghost != null;
            _pressed = null;
            _slotStart = null;
            _ghost = null;
            if (dragging) ShowGhost(null);
            return dragging;
        }

        internal bool Dragging => _ghost != null;
        internal bool DraggingForChecks => Dragging;
        internal IEnumerable<EventBlock> BlocksForChecks => this.GetVisualDescendants().OfType<EventBlock>();
    }

    /// <summary>Il riquadro colorato di un appuntamento.</summary>
    public sealed class EventBlock : Border
    {
        /// <summary>Altezza del bordo in basso che allunga l'appuntamento.</summary>
        public const double Grip = 7;
        private readonly Color _color;
        private readonly Border _edge;
        private bool _selected;

        public EventItem Item { get; }
        public bool Resizable { get; }

        public EventBlock(EventItem item, Color color, bool compact, bool continued)
        {
            Item = item;
            _color = color;
            Focusable = true;
            FocusAdorner = null;
            CornerRadius = new CornerRadius(4);
            ClipToBounds = true;
            Cursor = new Cursor(StandardCursorType.Hand);
            Resizable = !compact && !item.AllDay && !continued;

            var title = item.Title.Length > 0 ? item.Title : T("event.untitled");
            var time = item.AllDay ? "" : MainWindow.FormatTime(item.Start);
            var text = new StackPanel { Margin = compact ? new Thickness(5, 1, 4, 1) : new Thickness(6, 2, 4, 2) };
            string marks = (item.Recurring ? " ↻" : "");
            var heading = new TextBlock { FontSize = 12, TextTrimming = TextTrimming.CharacterEllipsis, TextWrapping = compact ? TextWrapping.NoWrap : TextWrapping.Wrap };
            if (compact && time.Length > 0) heading.Inlines!.Add(new Avalonia.Controls.Documents.Run(time + " "));
            heading.Inlines!.Add(new Avalonia.Controls.Documents.Run(title + marks) { FontWeight = FontWeight.SemiBold });
            text.Children.Add(heading);
            if (!compact)
            {
                var detail = string.Join(" · ", new[] { item.Response == InviteResponse.Tentative ? T("invite.maybe") : item.Response == InviteResponse.Pending ? T("invite.noAnswer") : "", item.Location }.Where(s => s.Length > 0));
                if (detail.Length > 0) text.Children.Add(new TextBlock { Text = detail, FontSize = 11, Opacity = 0.8, TextTrimming = TextTrimming.CharacterEllipsis });
            }
            _edge = new Border { Width = 4, Background = new SolidColorBrush(color, item.ShowAs == ShowAs.Free ? 0.45 : 1) };
            DockPanel.SetDock(_edge, Dock.Left);
            var row = new DockPanel { Children = { _edge, text } };
            var stack = new Panel { Children = { row } };
            // provvisorio: contorno tratteggiato, come negli altri calendari
            if (item.ShowAs == ShowAs.Tentative)
                stack.Children.Add(new Rectangle { Stroke = new SolidColorBrush(color), StrokeThickness = 1.5, StrokeDashArray = new Avalonia.Collections.AvaloniaList<double> { 3, 2 }, RadiusX = 4, RadiusY = 4, IsHitTestVisible = false });
            if (Resizable)
                stack.Children.Add(new Border { Height = Grip, VerticalAlignment = VerticalAlignment.Bottom, Background = Brushes.Transparent, Cursor = new Cursor(StandardCursorType.SizeNorthSouth) });
            Child = stack;
            Paint();
            var when = Describe(item);
            ToolTip.SetTip(this, title + "\n" + when + (item.Location.Length > 0 ? "\n" + item.Location : ""));
            AutomationProperties.SetName(this, $"{title}, {when}");
        }

        public bool IsSelected
        {
            get => _selected;
            set { _selected = value; Paint(); }
        }

        protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
        {
            base.OnAttachedToVisualTree(e);
            Paint();
        }

        private void Paint()
        {
            bool dark = ActualThemeVariant == Avalonia.Styling.ThemeVariant.Dark;
            // sopra il fondo dei riquadri, non sopra le righe delle ore: un colore pieno
            var back = dark ? Color.Parse("#25272B") : Avalonia.Media.Colors.White;
            double amount = (Item.ShowAs == ShowAs.Free ? 0.10 : dark ? 0.34 : 0.18) + (_selected ? 0.18 : 0);
            byte Mix(byte a, byte b) => (byte)(a + (b - a) * amount);
            Background = new SolidColorBrush(Color.FromRgb(Mix(back.R, _color.R), Mix(back.G, _color.G), Mix(back.B, _color.B)));
            BorderBrush = new SolidColorBrush(_color);
            BorderThickness = new Thickness(_selected ? 1.5 : 0);
        }

        /// <summary>"lunedì 6 luglio 2026, 15:00 – 16:00", o le date per la giornata intera.</summary>
        public static string Describe(EventItem i)
        {
            var c = Languages.Culture;
            string Day(DateTime d) => d.ToString("dddd d MMMM yyyy", c);
            if (i.AllDay)
            {
                var last = i.End.AddDays(-1);
                return last <= i.Start ? Day(i.Start) + ", " + T("event.allDay").ToLower(c) : Day(i.Start) + " – " + Day(last);
            }
            var from = Day(i.Start) + ", " + MainWindow.FormatTime(i.Start);
            if (i.End == i.Start) return from;
            return from + " – " + (i.End.Date == i.Start.Date ? "" : Day(i.End) + ", ") + MainWindow.FormatTime(i.End);
        }
    }
}
