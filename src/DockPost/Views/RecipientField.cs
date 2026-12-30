using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using DockPost.Engine;
using static DockPost.Text;
using UiTextBlock = Avalonia.Controls.TextBlock;

namespace DockPost.Views
{
    /// <summary>
    /// Un campo dei destinatari (A, Cc o Ccn): ogni indirizzo è un blocchetto da scegliere, trascinare in un altro campo,
    /// togliere o riaprire con un doppio clic; in fondo si scrive. Quello che non è un indirizzo resta testo.
    /// </summary>
    public sealed class RecipientField : Border
    {
        private readonly FlowPanel _panel = new();
        private readonly List<Chip> _chips = new();
        private Chip? _anchor;
        private bool _updating;

        public RecipientField(string label)
        {
            Label = label;
            BorderThickness = new Thickness(0, 0, 0, 1);
            Background = Brushes.Transparent; // un clic nello spazio vuoto porta a scrivere
            Cursor = new Cursor(StandardCursorType.Ibeam);
            Line(false);
            Box = new TextBox { BorderThickness = new Thickness(0), Background = Brushes.Transparent, MinHeight = 28, MinWidth = 0, Padding = new Thickness(6, 4), VerticalContentAlignment = VerticalAlignment.Center };
            // la riga sotto è del campo, non della casella dentro
            foreach (var key in new[] { "TextControlBackgroundPointerOver", "TextControlBackgroundFocused" }) Box.Resources[key] = Brushes.Transparent;
            Box.Resources["TextControlBorderThemeThicknessFocused"] = new Thickness(0);
            AutomationProperties.SetName(Box, label);
            _panel.Children.Add(Box);
            // decine di destinatari: scorrono qui, senza spingere via il testo del messaggio
            Child = new ScrollViewer { Content = _panel, MaxHeight = 128, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };

            Box.TextChanged += (_, _) => { if (!_updating) { TakeFinished(); Changed?.Invoke(); } };
            Box.AddHandler(KeyDownEvent, OnKey, RoutingStrategies.Tunnel);
            Box.PastingFromClipboard += async (_, e) => { e.Handled = true; await PasteAsync(); };
            Box.GotFocus += (_, _) => Line(true);
            Box.LostFocus += (_, _) =>
            {
                Line(false);
                // dopo un attimo, per lasciar arrivare un clic su un suggerimento
                Dispatcher.UIThread.Post(() => { if (!Box.IsFocused) { Commit(); Select(null); } }, DispatcherPriority.Background);
            };
            PointerPressed += (_, e) => { if (!e.Handled) { Select(null); Box.Focus(); e.Handled = true; } };
        }

        private IDisposable? _line;

        /// <summary>La riga sotto il campo: del colore di DockPost mentre si scrive qui.</summary>
        private void Line(bool active)
        {
            _line?.Dispose();
            _line = null;
            if (active) BorderBrush = new SolidColorBrush(AppInfo.Accent);
            else _line = this.Bind(BorderBrushProperty, this.GetResourceObservable("TextControlBorderBrush"));
        }

        public string Label { get; }

        /// <summary>Dove si scrive, dopo i blocchetti.</summary>
        internal TextBox Box { get; }

        internal RecipientGroup? Group { get; set; }

        public string? Placeholder { get; init; }

        /// <summary>Cambiati i destinatari o il testo che si sta scrivendo.</summary>
        public event Action? Changed;

        internal IReadOnlyList<Chip> Chips => _chips;
        public IEnumerable<Recipient> People => _chips.Select(c => c.Person);
        internal IReadOnlyList<Chip> Selected => _chips.Where(c => c.Selected).ToList();

        /// <summary>Tutto il campo come testo: i destinatari e, in fondo, quello che non è ancora un indirizzo.</summary>
        public string Text
        {
            get => string.Join(", ", _chips.Select(c => c.Person.Text).Append((Box.Text ?? "").Trim()).Where(t => t.Length > 0));
            set
            {
                foreach (var chip in _chips) _panel.Children.Remove(chip);
                _chips.Clear();
                SetBox("");
                AddText(value);
            }
        }

        public bool IsBlank => _chips.Count == 0 && string.IsNullOrWhiteSpace(Box.Text);

        /// <summary>Aggiunge un testo con uno o più indirizzi; quello che non si riconosce va nella casella.</summary>
        internal void AddText(string? text)
        {
            var rest = new List<string>();
            foreach (var (piece, person, _) in Recipient.Read(text))
                if (person != null) Append(person); else rest.Add(piece);
            if (rest.Count > 0) SetBox(string.Join(", ", rest.Prepend((Box.Text ?? "").Trim()).Where(t => t.Length > 0)));
            Refresh();
        }

        internal void Add(IEnumerable<Recipient> people)
        {
            foreach (var p in people) Append(p);
            Refresh();
        }

        internal void Remove(IReadOnlyCollection<Chip> chips)
        {
            if (chips.Count == 0) return;
            foreach (var chip in chips) { _chips.Remove(chip); _panel.Children.Remove(chip); }
            if (_anchor != null && chips.Contains(_anchor)) _anchor = null;
            Refresh();
        }

        /// <summary>Accetta un suggerimento al posto di quello che si stava scrivendo.</summary>
        internal void Accept(Contact contact)
        {
            var text = Box.Text ?? "";
            var token = AddressBook.LastToken(text);
            SetBox(text[..^token.Length].TrimStart());
            Add(new[] { new Recipient(contact.Name, contact.Address) });
            Box.Focus();
        }

        /// <summary>Quello che è scritto diventa un blocchetto, se è un indirizzo.</summary>
        internal void Commit()
        {
            if (Recipient.Read(Box.Text).All(p => p.Person == null)) return;
            var text = Box.Text;
            SetBox("");
            AddText(text);
        }

        /// <summary>Scrivendo una virgola o un punto e virgola, gli indirizzi completi diventano blocchetti.</summary>
        private void TakeFinished()
        {
            var pieces = Recipient.Read(Box.Text);
            if (!pieces.Any(p => p.Person != null && p.Ended)) return;
            var rest = new System.Text.StringBuilder();
            foreach (var (piece, person, ended) in pieces)
                if (person != null && ended) Append(person); else rest.Append(piece).Append(ended ? ", " : "");
            SetBox(rest.ToString());
            Refresh();
        }

        private void Append(Recipient person)
        {
            // lo stesso indirizzo due volte nello stesso campo non serve
            if (_chips.Any(c => c.Person.Address.Equals(person.Address, StringComparison.OrdinalIgnoreCase))) return;
            var chip = new Chip(this, person);
            _panel.Children.Insert(_chips.Count, chip);
            _chips.Add(chip);
        }

        private void SetBox(string text)
        {
            _updating = true;
            try { Box.Text = text; Box.CaretIndex = text.Length; }
            finally { _updating = false; }
        }

        private void Refresh()
        {
            Box.PlaceholderText = _chips.Count == 0 ? Placeholder : null;
            Changed?.Invoke();
        }

        // ---- Scelta ---------------------------------------------------------------------------------------

        /// <summary>Sceglie un blocchetto solo, o nessuno.</summary>
        internal void Select(Chip? only)
        {
            foreach (var c in _chips) c.Selected = c == only;
            _anchor = only;
        }

        private void SelectAll() { foreach (var c in _chips) c.Selected = true; }

        internal void Press(Chip chip, KeyModifiers keys)
        {
            Box.Focus();
            Group?.ClearOthers(this);
            if (keys.HasFlag(KeyModifiers.Shift) && _anchor != null)
            {
                int a = _chips.IndexOf(_anchor), b = _chips.IndexOf(chip);
                for (int i = 0; i < _chips.Count; i++) _chips[i].Selected = i >= Math.Min(a, b) && i <= Math.Max(a, b);
            }
            else if (keys.HasFlag(KeyModifiers.Control)) { chip.Selected = !chip.Selected; _anchor = chip; }
            else if (!chip.Selected) Select(chip);
        }

        internal void Edit(Chip chip)
        {
            Commit();
            Remove(new[] { chip });
            var pending = (Box.Text ?? "").Trim();
            SetBox(pending.Length > 0 ? pending + ", " + chip.Person.Text : chip.Person.Text);
            Refresh();
            Box.Focus();
        }

        // ---- Tastiera e appunti ---------------------------------------------------------------------------

        private void OnKey(object? sender, KeyEventArgs e)
        {
            bool control = e.KeyModifiers == KeyModifiers.Control;
            var selected = Selected;
            if (selected.Count > 0)
            {
                switch (e.Key)
                {
                    case Key.LeftCtrl or Key.RightCtrl or Key.LeftShift or Key.RightShift or Key.LeftAlt or Key.RightAlt: return;
                    case Key.Delete or Key.Back: Remove(selected); break;
                    case Key.Escape: Select(null); break;
                    case Key.Left: Select(_chips[Math.Max(0, _chips.IndexOf(selected[0]) - 1)]); break;
                    case Key.Right:
                        int next = _chips.IndexOf(selected[^1]) + 1;
                        Select(next < _chips.Count ? _chips[next] : null);
                        break;
                    case Key.A when control: SelectAll(); break;
                    case Key.C when control: Copy(selected); break;
                    case Key.X when control: Copy(selected); Remove(selected); break;
                    default: Select(null); return; // si riprende a scrivere
                }
                e.Handled = true;
                return;
            }
            bool atStart = Box.CaretIndex == 0 && Box.SelectionStart == Box.SelectionEnd;
            switch (e.Key)
            {
                case Key.Back or Key.Left when atStart && _chips.Count > 0 && e.KeyModifiers == KeyModifiers.None: Select(_chips[^1]); break;
                case Key.A when control && string.IsNullOrEmpty(Box.Text) && _chips.Count > 0: SelectAll(); break;
                case Key.Enter when e.KeyModifiers == KeyModifiers.None: Commit(); break;
                case Key.Tab: Commit(); return;
                default: return;
            }
            e.Handled = true;
        }

        internal async void Copy(IReadOnlyList<Chip> chips)
        {
            if (TopLevel.GetTopLevel(this)?.Clipboard is not { } clipboard) return;
            try { await clipboard.SetTextAsync(string.Join("; ", chips.Select(c => c.Person.Text))); }
            catch (Exception) { /* appunti occupati da un altro programma */ }
        }

        private async System.Threading.Tasks.Task PasteAsync()
        {
            string? text = null;
            try { if (TopLevel.GetTopLevel(this)?.Clipboard is { } clipboard) text = await clipboard.TryGetTextAsync(); }
            catch (Exception) { /* appunti occupati da un altro programma */ }
            Paste(text);
        }

        /// <summary>Incolla: un elenco di indirizzi, anche una colonna di Excel, diventa subito blocchetti.</summary>
        internal void Paste(string? text)
        {
            if (string.IsNullOrWhiteSpace(text)) return;
            Select(null);
            Box.SelectedText = string.Join("; ", text.Split(new[] { '\r', '\n', '\t' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
            Commit();
            Changed?.Invoke();
        }

        /// <summary>Un destinatario nel campo.</summary>
        internal sealed class Chip : Border
        {
            private readonly RecipientField _field;
            private readonly UiTextBlock _text;
            private bool _selected, _wasSelected;
            private Point? _pressedAt;

            public Chip(RecipientField field, Recipient person)
            {
                _field = field;
                Person = person;
                _text = new UiTextBlock { Text = person.Display, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center };
                Child = _text;
                CornerRadius = new CornerRadius(6);
                Padding = new Thickness(8, 2);
                MinHeight = 24;
                MaxWidth = 420;
                Cursor = new Cursor(StandardCursorType.Hand);
                Paint();
                ToolTip.SetTip(this, person.Display + "\n" + T("recipient.tip"));
                AutomationProperties.SetName(this, person.Display);
                ContextFlyout = new MainWindow.FilledMenuFlyout(FillMenu);
            }

            public Recipient Person { get; }

            public bool Selected
            {
                get => _selected;
                set { if (_selected != value) { _selected = value; Paint(); } }
            }

            private void Paint()
            {
                Background = new SolidColorBrush(AppInfo.Accent, _selected ? 1 : 0.16);
                if (_selected) _text.Foreground = Brushes.White; else _text.ClearValue(UiTextBlock.ForegroundProperty);
            }

            private void FillMenu(MenuFlyout menu)
            {
                var chips = _field.Selected.Contains(this) ? _field.Selected : new[] { this };
                void Item(string text, string? icon, Action action)
                {
                    var item = new MenuItem { Header = text, Icon = icon == null ? null : Icons.Glyph(icon, 13) };
                    item.Click += (_, _) => action();
                    menu.Items.Add(item);
                }
                if (_field.Group is { } group)
                {
                    foreach (var other in group.Fields.Where(f => f != _field))
                        Item(F("recipient.moveTo", other.Label), Icons.Move, () => group.Move(chips, _field, other));
                    menu.Items.Add(new Separator());
                }
                if (chips.Count == 1) Item(T("recipient.edit"), null, () => _field.Edit(this));
                Item(T("edit.copy"), Icons.Copy, () => _field.Copy(chips));
                Item(T("recipient.remove"), Icons.Delete, () => { _field.Remove(chips); _field.Box.Focus(); });
            }

            protected override void OnPointerPressed(PointerPressedEventArgs e)
            {
                base.OnPointerPressed(e);
                e.Handled = true;
                var buttons = e.GetCurrentPoint(this).Properties;
                if (buttons.IsRightButtonPressed) { if (!Selected) _field.Press(this, KeyModifiers.None); return; }
                if (!buttons.IsLeftButtonPressed) return;
                if (e.ClickCount == 2) { _pressedAt = null; _field.Edit(this); return; }
                _wasSelected = Selected;
                _field.Press(this, e.KeyModifiers);
                if (!Selected) return; // tolto dalla scelta con Ctrl
                _pressedAt = e.GetPosition(TopLevel.GetTopLevel(this));
                e.Pointer.Capture(this);
            }

            protected override void OnPointerMoved(PointerEventArgs e)
            {
                base.OnPointerMoved(e);
                if (_field.Group is not { } group || TopLevel.GetTopLevel(this) is not { } top) return;
                var at = e.GetPosition(top);
                if (group.Dragging) { group.DragTo(at); return; }
                if (_pressedAt is not { } from || !e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
                if (Math.Abs(at.X - from.X) < 6 && Math.Abs(at.Y - from.Y) < 6) return;
                _pressedAt = null;
                ToolTip.SetIsOpen(this, false);
                group.StartDrag(this, _field, at);
            }

            protected override void OnPointerReleased(PointerReleasedEventArgs e)
            {
                base.OnPointerReleased(e);
                if (_field.Group is { Dragging: true } group && TopLevel.GetTopLevel(this) is { } top)
                {
                    group.Drop(e.GetPosition(top));
                    e.Handled = true;
                }
                // un clic su uno dei blocchetti già scelti: resta scelto solo quello
                else if (_pressedAt != null && _wasSelected && e.KeyModifiers == KeyModifiers.None) _field.Select(this);
                _pressedAt = null;
            }

            protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e)
            {
                base.OnPointerCaptureLost(e);
                _pressedAt = null;
                _field.Group?.CancelDrag();
            }
        }

        /// <summary>I blocchetti in fila, a capo quando serve; la casella prende lo spazio che resta sull'ultima riga.</summary>
        private sealed class FlowPanel : Panel
        {
            private const double Gap = 4, BoxWidth = 40;

            private Size Flow(double width, bool arrange)
            {
                double x = 0, y = 0, line = 0;
                foreach (var child in Children)
                {
                    bool box = child is TextBox;
                    if (!arrange) child.Measure(new Size(width, double.PositiveInfinity));
                    double w = box ? Math.Min(width, Math.Max(BoxWidth, child.DesiredSize.Width)) : Math.Min(width, child.DesiredSize.Width);
                    if (x > 0 && x + w > width) { x = 0; y += line + Gap; line = 0; }
                    if (box && !double.IsInfinity(width)) w = width - x;
                    line = Math.Max(line, Math.Max(28, child.DesiredSize.Height));
                    if (arrange) child.Arrange(new Rect(x, y + (box ? 0 : (28 - child.DesiredSize.Height) / 2), w, child.DesiredSize.Height));
                    x += w + Gap;
                }
                return new Size(double.IsInfinity(width) ? x : width, y + line);
            }

            protected override Size MeasureOverride(Size available) => Flow(available.Width, false);
            protected override Size ArrangeOverride(Size final) { Flow(final.Width, true); return final; }
        }
    }

    /// <summary>I campi A, Cc e Ccn di un messaggio: sposta i destinatari dall'uno all'altro, con il mouse o dal menu.</summary>
    internal sealed class RecipientGroup
    {
        private readonly RecipientField _bcc;
        private readonly Func<bool> _bccShown;
        private readonly Action<bool> _showBcc;
        private RecipientField? _from, _over;
        private IReadOnlyList<RecipientField.Chip> _chips = Array.Empty<RecipientField.Chip>();
        private Border? _ghost;
        private UiTextBlock? _where;
        private TopLevel? _top;
        private bool _bccOpened;

        public RecipientGroup(RecipientField to, RecipientField cc, RecipientField bcc, Func<bool> bccShown, Action<bool> showBcc)
        {
            (_bcc, _bccShown, _showBcc) = (bcc, bccShown, showBcc);
            Fields = new[] { to, cc, bcc };
            foreach (var f in Fields) f.Group = this;
        }

        public IReadOnlyList<RecipientField> Fields { get; }
        public bool Dragging => _from != null;

        public void ClearOthers(RecipientField field)
        {
            foreach (var f in Fields.Where(f => f != field)) f.Select(null);
        }

        public void Move(IReadOnlyList<RecipientField.Chip> chips, RecipientField from, RecipientField to)
        {
            if (from == to || chips.Count == 0) return;
            if (to == _bcc && !_bccShown()) _showBcc(true);
            var addresses = chips.Select(c => c.Person.Address).ToHashSet(StringComparer.OrdinalIgnoreCase);
            from.Remove(chips);
            to.Add(chips.Select(c => c.Person));
            // restano scelti, così si possono spostare di nuovo
            to.Box.Focus();
            to.Select(null);
            foreach (var chip in to.Chips.Where(c => addresses.Contains(c.Person.Address))) chip.Selected = true;
        }

        // ---- Trascinamento --------------------------------------------------------------------------------

        public void StartDrag(RecipientField.Chip chip, RecipientField from, Point at)
        {
            _top = TopLevel.GetTopLevel(from);
            if (_top == null) return;
            _from = from;
            _chips = from.Selected;
            // il Ccn di solito è nascosto: mentre si trascina si vede, per poterci lasciare qualcuno
            _bccOpened = !_bccShown();
            if (_bccOpened) _showBcc(true);
            (_ghost, _where) = MainWindow.DragCard(Icons.Contact, _chips.Count > 1 ? F("recipient.many", _chips.Count) : chip.Person.Display);
            OverlayLayer.GetOverlayLayer(from)?.Children.Add(_ghost);
            _top.AddHandler(InputElement.KeyDownEvent, OnKey, RoutingStrategies.Tunnel);
            DragTo(at);
        }

        private void OnKey(object? sender, KeyEventArgs e)
        {
            if (e.Key != Key.Escape) return;
            CancelDrag();
            e.Handled = true;
        }

        /// <summary>Il campo sotto il puntatore, compreso il suo pulsante a sinistra.</summary>
        private RecipientField? FieldAt(Point at) => Fields.FirstOrDefault(f =>
            f.IsEffectivelyVisible && f.TranslatePoint(default, _top!) is { } p
            && at.X >= p.X - 76 && at.X <= p.X + f.Bounds.Width && at.Y >= p.Y - 3 && at.Y <= p.Y + f.Bounds.Height + 3);

        public void DragTo(Point at)
        {
            if (_from == null || _ghost == null) return;
            var over = FieldAt(at);
            if (over == _from) over = null;
            if (over != _over)
            {
                if (_over != null) _over.Background = Brushes.Transparent;
                if (over != null) over.Background = new SolidColorBrush(AppInfo.Accent, 0.2);
                _over = over;
            }
            _where!.Text = over != null ? F("recipient.moveTo", over.Label) : T("recipient.dragHint");
            MainWindow.PlaceDragCard(_ghost, at, _top!.Bounds.Size);
        }

        public void Drop(Point at)
        {
            if (_from is not { } from) return;
            DragTo(at);
            var (to, chips) = (_over, _chips);
            End(to == _bcc);
            if (to != null) Move(chips, from, to);
        }

        public void CancelDrag() { if (_from != null) End(false); }

        private void End(bool keepBcc)
        {
            _top!.RemoveHandler(InputElement.KeyDownEvent, OnKey);
            (_ghost?.Parent as Panel)?.Children.Remove(_ghost!);
            if (_over != null) _over.Background = Brushes.Transparent;
            (_from, _over, _ghost, _where) = (null, null, null, null);
            if (_bccOpened && !keepBcc) _showBcc(false);
        }
    }
}
