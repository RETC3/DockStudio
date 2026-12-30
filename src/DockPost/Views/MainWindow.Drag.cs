using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using DockPost.Engine;
using DockPost.Mail;
using static DockPost.Text;
using UiTextBlock = Avalonia.Controls.TextBlock;

namespace DockPost.Views
{
    /// <summary>
    /// Trascinare i messaggi su una cartella per spostarli. Il clic semplice sceglie il messaggio quando si rilascia il
    /// pulsante: così trascinare non lo apre (e non lo segna letto) e non fa perdere la scelta di più messaggi.
    /// </summary>
    public sealed partial class MainWindow
    {
        private const double DragThreshold = 6;
        /// <summary>Quanto fermarsi su una cartella chiusa perché si apra.</summary>
        private static readonly TimeSpan DragOpenAfter = TimeSpan.FromMilliseconds(700);

        private sealed class DragState
        {
            public required IReadOnlyList<MessageRow> Rows;
            public required bool Selected;
            public required Border Ghost;
            public required UiTextBlock Where;
            public Point At;
            public ListBoxItem? Over;
            public string? HoverKey;
            public DateTime HoverSince;
        }

        private MessageEntry? _pressed;
        private Point _pressedAt;
        /// <summary>Premuto sul simbolo a sinistra: al rilascio il messaggio cambia tra letto e da leggere.</summary>
        private bool _pressedMark;
        private DragState? _drag;
        private readonly DispatcherTimer _dragTimer = new() { Interval = TimeSpan.FromMilliseconds(50) };

        private void EnableDragging()
        {
            _messages.AddHandler(PointerPressedEvent, OnMessagePressed, RoutingStrategies.Tunnel);
            _messages.AddHandler(PointerMovedEvent, OnMessageDragged, RoutingStrategies.Tunnel | RoutingStrategies.Bubble, handledEventsToo: true);
            _messages.AddHandler(PointerReleasedEvent, OnMessageReleased, RoutingStrategies.Tunnel | RoutingStrategies.Bubble, handledEventsToo: true);
            // Alt+Tab o una finestra che si apre mentre si trascina: non si sposta niente
            _messages.PointerCaptureLost += (_, e) => { if (_drag != null && e.Pointer.Captured != _messages) EndDrag(); };
            Deactivated += (_, _) => { _pressed = null; EndDrag(); };
            AddHandler(KeyDownEvent, (_, e) =>
            {
                if (_drag == null || e.Key != Key.Escape) return;
                EndDrag();
                e.Handled = true;
            }, RoutingStrategies.Tunnel);
            _dragTimer.Tick += (_, _) => DragTick();
        }

        private void OnMessagePressed(object? sender, PointerPressedEventArgs e)
        {
            _pressed = null;
            if (_drag != null) { EndDrag(); return; }
            if (e.Pointer.Type != PointerType.Mouse || e.KeyModifiers != KeyModifiers.None || !e.GetCurrentPoint(_messages).Properties.IsLeftButtonPressed) return;
            if (e.Source is not Visual v || v.FindAncestorOfType<Button>(includeSelf: true) != null) return;
            if (v.FindAncestorOfType<ListBoxItem>(includeSelf: true) is not { DataContext: MessageEntry entry } item) return;
            _pressed = entry;
            _pressedMark = IsReadMark(v);
            _pressedAt = e.GetPosition(this);
            item.Focus(NavigationMethod.Pointer);
            e.Handled = true;
        }

        private void OnMessageDragged(object? sender, PointerEventArgs e)
        {
            var at = e.GetPosition(this);
            if (_drag != null)
            {
                _drag.At = at;
                UpdateDrag();
                return;
            }
            if (_pressed == null) return;
            if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) { _pressed = null; return; }
            if (Math.Abs(at.X - _pressedAt.X) < DragThreshold && Math.Abs(at.Y - _pressedAt.Y) < DragThreshold) return;
            var row = _pressed.Row;
            _pressed = null;
            StartDrag(row, at, e.Pointer);
        }

        private async void OnMessageReleased(object? sender, PointerReleasedEventArgs e)
        {
            if (e.InitialPressMouseButton != MouseButton.Left) return;
            if (_drag is { } drag)
            {
                drag.At = e.GetPosition(this);
                var (moves, title, _) = DropAt(drag.At, drag.Rows);
                EndDrag();
                e.Pointer.Capture(null);
                e.Handled = true;
                if (moves.Count > 0) await DropMessages(drag, moves, title);
                return;
            }
            if (_pressed is not { } pressed) return;
            _pressed = null;
            if (_pressedMark) _ = ToggleReadEntry(pressed);
            else ChooseOnly(pressed);
        }

        private static bool IsReadMark(Visual v) => v.GetSelfAndVisualAncestors().TakeWhile(a => a is not ListBoxItem).OfType<Control>().Any(c => c.Classes.Contains("readmark"));

        /// <summary>Un clic semplice: resta scelto solo quel messaggio, e da lì parte Maiusc+clic.</summary>
        private void ChooseOnly(MessageEntry pressed)
        {
            if (_messages.ItemsSource is not IList<ListEntry> items) return;
            // l'elenco può essersi ricaricato tra il clic e il rilascio
            int index = -1;
            for (int i = 0; i < items.Count && index < 0; i++)
                if (items[i] is MessageEntry m && m.Row.Id == pressed.Row.Id && m.Depth == pressed.Depth) index = i;
            if (index < 0) return;
            var selection = _messages.Selection;
            if (selection.SelectedIndexes.Count != 1 || selection.SelectedIndex != index)
            {
                selection.BeginBatchUpdate();
                try { selection.Clear(); selection.Select(index); }
                finally { selection.EndBatchUpdate(); }
            }
            selection.AnchorIndex = index;
        }

        private void StartDrag(MessageRow row, Point at, IPointer pointer)
        {
            var chosen = SelectedRows;
            bool selected = chosen.Any(r => r.Id == row.Id);
            var rows = selected ? chosen : new[] { row };
            // la Posta in uscita aspetta di partire: da lì si apre o si elimina
            if (rows.Any(r => _mail.Store.FolderById(r.FolderId)?.Kind == FolderKind.Outbox)) return;

            var (ghost, where) = DragCard(Icons.Mail, rows.Count > 1 ? F("drag.many", rows.Count) : string.IsNullOrWhiteSpace(row.Subject) ? T("drag.one") : row.Subject);
            OverlayLayer.GetOverlayLayer(this)?.Children.Add(ghost);

            pointer.Capture(_messages);
            _drag = new DragState { Rows = rows, Selected = selected, Ghost = ghost, Where = where, At = at };
            _dragTimer.Start();
            UpdateDrag();
        }

        private void EndDrag()
        {
            if (_drag is not { } drag) return;
            _drag = null;
            _dragTimer.Stop();
            drag.Over?.ClearValue(BackgroundProperty);
            (drag.Ghost.Parent as Panel)?.Children.Remove(drag.Ghost);
            _messages.ClearValue(CursorProperty);
        }

        private ListBoxItem? FolderItemAt(Point at) =>
            (this.InputHitTest(at) as Visual)?.FindAncestorOfType<ListBoxItem>(includeSelf: true) is { } item
            && ItemsControl.ItemsControlFromItemContainer(item) == _folders ? item : null;

        /// <summary>
        /// Cosa succede lasciando qui i messaggi: gli spostamenti (per cartella di arrivo) e il nome della cartella, o il
        /// motivo per cui non si può. Le viste dei Preferiti valgono per la cartella dell'account di ogni messaggio.
        /// </summary>
        private (IReadOnlyList<(long Folder, IReadOnlyList<MessageRow> Rows)> Moves, string Title, string? Reason) DropAt(Point at, IReadOnlyList<MessageRow> rows)
        {
            var none = Array.Empty<(long, IReadOnlyList<MessageRow>)>();
            if (FolderItemAt(at)?.Tag is not ListSource { Folders: { Count: > 0 } ids } source) return (none, "", null);
            var targets = ids.Select(_mail.Store.FolderById).OfType<FolderInfo>().Where(f => f.Kind != FolderKind.Outbox).ToList();
            var moves = new Dictionary<long, List<MessageRow>>();
            foreach (var row in rows)
            {
                var account = _mail.AccountOfFolder(row.FolderId)?.Id;
                var target = targets.FirstOrDefault(f => f.AccountId == account);
                if (target == null) return (none, source.Title, targets.Count > 0 ? T("drag.otherAccount") : null);
                if (target.Id == row.FolderId) continue;
                if (!moves.TryGetValue(target.Id, out var list)) moves[target.Id] = list = new();
                list.Add(row);
            }
            if (moves.Count == 0) return (none, source.Title, T("drag.sameFolder"));
            return (moves.Select(m => (m.Key, (IReadOnlyList<MessageRow>)m.Value)).ToList(), source.Title, null);
        }

        private void UpdateDrag()
        {
            if (_drag is not { } drag) return;
            var (moves, title, reason) = DropAt(drag.At, drag.Rows);
            bool can = moves.Count > 0;
            var over = can ? FolderItemAt(drag.At) : null;
            if (over != drag.Over)
            {
                drag.Over?.ClearValue(BackgroundProperty);
                if (over != null) over.Background = new SolidColorBrush(AppInfo.Accent, 0.28);
                drag.Over = over;
            }
            drag.Where.Text = can ? F("drag.moveTo", title) : reason ?? T("drag.hint");
            _messages.Cursor = new Cursor(can ? StandardCursorType.DragMove : StandardCursorType.No);
            // accanto al puntatore, senza uscire dalla finestra
            PlaceDragCard(drag.Ghost, drag.At, Bounds.Size);
        }

        /// <summary>Il riquadro che segue il puntatore mentre si trascina: cosa si sposta e, sotto, dove va.</summary>
        internal static (Border Card, UiTextBlock Where) DragCard(string glyph, string title)
        {
            var what = new UiTextBlock { Text = title, FontWeight = FontWeight.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = 240 };
            var where = new UiTextBlock { FontSize = 12, Classes = { "muted" }, TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = 240 };
            var icon = Icons.Glyph(glyph, 16, new SolidColorBrush(AppInfo.Accent));
            icon.Margin = new Thickness(0, 0, 10, 0);
            var body = new DockPanel { Children = { icon, new StackPanel { Children = { what, where } } } };
            DockPanel.SetDock(icon, Dock.Left);
            var ghost = new Border
            {
                Child = body, Padding = new Thickness(10, 6), CornerRadius = new CornerRadius(6), BorderThickness = new Thickness(1),
                IsHitTestVisible = false, Opacity = 0.96, BoxShadow = BoxShadows.Parse("0 3 10 0 #40000000"),
            };
            ghost.Bind(Border.BackgroundProperty, ghost.GetResourceObservable("DockSurface"));
            ghost.Bind(Border.BorderBrushProperty, ghost.GetResourceObservable("DockLine"));
            return (ghost, where);
        }

        internal static void PlaceDragCard(Border card, Point at, Size window)
        {
            card.Measure(Size.Infinity);
            var size = card.DesiredSize;
            Canvas.SetLeft(card, Math.Max(0, Math.Min(at.X + 14, window.Width - size.Width - 4)));
            Canvas.SetTop(card, Math.Max(0, Math.Min(at.Y + 16, window.Height - size.Height - 4)));
        }

        /// <summary>Mentre si trascina: vicino ai bordi le cartelle scorrono, e fermandosi su una chiusa questa si apre.</summary>
        private void DragTick()
        {
            if (_drag is not { } drag) return;
            if (_folders.Scroll is { } scroll && this.TranslatePoint(drag.At, _folders) is { } p
                && p.X >= 0 && p.X <= _folders.Bounds.Width && p.Y >= 0 && p.Y <= _folders.Bounds.Height)
            {
                double step = p.Y < 28 ? -12 : p.Y > _folders.Bounds.Height - 28 ? 12 : 0;
                double y = Math.Clamp(scroll.Offset.Y + step, 0, Math.Max(0, scroll.Extent.Height - scroll.Viewport.Height));
                if (step != 0 && y != scroll.Offset.Y) scroll.Offset = new Vector(scroll.Offset.X, y);
            }

            var (key, open) = ClosedAt(FolderItemAt(drag.At));
            if (key != drag.HoverKey) (drag.HoverKey, drag.HoverSince) = (key, DateTime.UtcNow);
            else if (open != null && DateTime.UtcNow - drag.HoverSince >= DragOpenAfter)
            {
                drag.HoverKey = null;
                open();
            }
            // l'elenco delle cartelle può essere scorso o rifatto sotto il puntatore
            UpdateDrag();
        }

        /// <summary>La cartella o l'account chiuso sotto il puntatore, e come aprirlo.</summary>
        private (string? Key, Action? Open) ClosedAt(ListBoxItem? item)
        {
            switch (item?.Tag)
            {
                case SectionTag { Key: var key } when key == "favorites" ? App.Settings.FavoritesCollapsed : App.Settings.CollapsedAccounts.Contains(key):
                    return ("section:" + key, () => ToggleSection(key));
                case ListSource { AccountId: { } id, Folders: { Count: 1 } ids } source:
                    var row = FolderTree.Rows(_mail.Store.Folders(id), App.Settings.ExpandedFolders).FirstOrDefault(r => r.Folder.Id == ids.First());
                    return row is { HasChildren: true, Expanded: false } ? (source.Key, () => ToggleFolder(row.Folder)) : (null, null);
                default:
                    return (null, null);
            }
        }

        private async Task DropMessages(DragState drag, IReadOnlyList<(long Folder, IReadOnlyList<MessageRow> Rows)> moves, string title)
        {
            int index = FirstSelectedIndex;
            int count = moves.Sum(m => m.Rows.Count);
            bool done = false;
            await Run(async () =>
            {
                _status.Text = F("status.moving", title);
                foreach (var (folder, rows) in moves)
                {
                    await _mail.MoveAsync(rows, folder);
                    RememberMove(folder);
                }
                _status.Text = count > 1 ? F("status.movedMany", count, title) : F("status.moved", title);
                done = true;
            });
            if (!done) return;
            // si passa al messaggio che segue, se intanto non se n'è scelto un altro
            if (drag.Selected && (_selected == null || drag.Rows.Any(r => r.Id == _selected.Id))) AfterRemoval(index);
            foreach (var (folder, _) in moves) await _mail.FetchMovedAsync(folder);
        }

        internal bool DraggingForChecks => _drag != null;
        internal string? DragTextForChecks => _drag?.Where.Text;
    }
}
