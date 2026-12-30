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
        private readonly Mark _mark;
        private readonly List<Chip> _chips = new();
        private Chip? _anchor;
        private readonly ScrollViewer _scroll;
        /// <summary>Il testo della casella già visto: Avalonia avvisa dopo, anche per quello messo dal codice.</summary>
        private string _seen = "";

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
            _mark = new Mark(_chips);
            // decine di destinatari: scorrono qui, senza spingere via il testo del messaggio
            Child = _scroll = new ScrollViewer { Content = new Panel { Children = { _panel, _mark } }, MaxHeight = 128, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };

            Box.TextChanged += (_, _) =>
            {
                if ((Box.Text ?? "") == _seen) return;
                _seen = Box.Text ?? "";
                Group?.ForgetRedo();
                TakeFinished();
                Changed?.Invoke();
            };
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
                Clear();
                AddText(value);
            }
        }

        private void Clear()
        {
            foreach (var chip in _chips) _panel.Children.Remove(chip);
            _chips.Clear();
            _anchor = null;
            SetBox("");
        }

        /// <summary>Rimette il campo com'era (Annulla e Ripeti).</summary>
        internal void Restore(IEnumerable<Recipient> people, string text)
        {
            Clear();
            foreach (var p in people) Append(p);
            SetBox(text);
            Refresh();
        }

        /// <summary>Una modifica ai destinatari, da annullare in un colpo solo.</summary>
        private void Change(Action action)
        {
            if (Group is { } group) group.Change(action); else action();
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

        /// <summary>Mette i destinatari in un punto del campo; quelli che ci sono già restano dove sono.</summary>
        internal void Insert(IEnumerable<Recipient> people, int index)
        {
            foreach (var p in people) if (Append(p, index)) index++;
            Refresh();
        }

        internal void Remove(IReadOnlyCollection<Chip> chips)
        {
            if (chips.Count == 0) return;
            Change(() =>
            {
                foreach (var chip in chips) { _chips.Remove(chip); _panel.Children.Remove(chip); }
                if (_anchor != null && chips.Contains(_anchor)) _anchor = null;
                Refresh();
            });
        }

        /// <summary>Accetta un suggerimento al posto di quello che si stava scrivendo.</summary>
        internal void Accept(Contact contact)
        {
            var text = Box.Text ?? "";
            var token = AddressBook.LastToken(text);
            Change(() =>
            {
                SetBox(text[..^token.Length].TrimStart());
                Insert(new[] { new Recipient(contact.Name, contact.Address) }, _chips.Count);
            });
            Box.Focus();
        }

        /// <summary>Quello che è scritto diventa un blocchetto, se è un indirizzo.</summary>
        internal void Commit()
        {
            if (Recipient.Read(Box.Text).All(p => p.Person == null)) return;
            var text = Box.Text;
            Change(() => { SetBox(""); AddText(text); });
        }

        /// <summary>Scrivendo una virgola o un punto e virgola, gli indirizzi completi diventano blocchetti.</summary>
        private void TakeFinished()
        {
            var pieces = Recipient.Read(Box.Text);
            if (!pieces.Any(p => p.Person != null && p.Ended)) return;
            Change(() =>
            {
                var rest = new System.Text.StringBuilder();
                foreach (var (piece, person, ended) in pieces)
                    if (person != null && ended) Append(person); else rest.Append(piece).Append(ended ? ", " : "");
                SetBox(rest.ToString());
                Refresh();
            });
        }

        private bool Append(Recipient person, int? index = null)
        {
            // lo stesso indirizzo due volte nello stesso campo non serve
            if (_chips.Any(c => c.Person.Address.Equals(person.Address, StringComparison.OrdinalIgnoreCase))) return false;
            var chip = new Chip(this, person);
            int at = Math.Clamp(index ?? _chips.Count, 0, _chips.Count);
            _panel.Children.Insert(at, chip);
            _chips.Insert(at, chip);
            return true;
        }

        private void SetBox(string text)
        {
            _seen = text;
            Box.Text = text;
            Box.CaretIndex = text.Length;
            ForgetTyping();
        }

        /// <summary>Svuota l'annulla della casella: vale solo per quello che si scrive da qui in poi.</summary>
        internal void ForgetTyping()
        {
            Box.IsUndoEnabled = false;
            Box.IsUndoEnabled = true;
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
            Change(() =>
            {
                Commit();
                Remove(new[] { chip });
                var pending = (Box.Text ?? "").Trim();
                SetBox(pending.Length > 0 ? pending + ", " + chip.Person.Text : chip.Person.Text);
                Refresh();
            });
            Box.Focus();
        }

        // ---- Tastiera e appunti ---------------------------------------------------------------------------

        private void OnKey(object? sender, KeyEventArgs e)
        {
            bool control = e.KeyModifiers == KeyModifiers.Control;
            // prima quello che si è scritto dopo l'ultima modifica, poi i destinatari
            if (e.Key == Key.Z && control && !Box.CanUndo) { if (Group?.Undo() == true) e.Handled = true; return; }
            if ((e.Key == Key.Y && control || e.Key == Key.Z && e.KeyModifiers == (KeyModifiers.Control | KeyModifiers.Shift)) && !Box.CanRedo)
            {
                if (Group?.Redo() == true) e.Handled = true;
                return;
            }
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
            Change(() =>
            {
                Box.SelectedText = string.Join("; ", text.Split(new[] { '\r', '\n', '\t' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
                Commit();
            });
            _seen = Box.Text ?? "";
            Changed?.Invoke();
        }

        // ---- Trascinamento --------------------------------------------------------------------------------

        /// <summary>In che posto finirebbe un destinatario lasciato in questo punto della finestra.</summary>
        internal int IndexAt(Point at, Visual window)
        {
            if (window.TranslatePoint(at, _panel) is not { } p) return _chips.Count;
            for (int i = 0; i < _chips.Count; i++)
            {
                var b = _chips[i].Bounds;
                if (p.Y < b.Top - 2 || p.Y <= b.Bottom + 2 && p.X < b.Center.X) return i;
            }
            return _chips.Count;
        }

        /// <summary>Mentre si trascina qui sopra: sfondo acceso e una riga dove finirà.</summary>
        internal void Highlight(bool background, int? index)
        {
            Background = background ? new SolidColorBrush(AppInfo.Accent, 0.2) : Brushes.Transparent;
            _mark.At = index;
        }

        internal int? MarkForChecks => _mark.At;

        internal bool ScrollNearEdge(Point at, Visual window)
        {
            if (window.TranslatePoint(at, _scroll) is not { } p) return false;
            double step = p.Y < 14 ? -8 : p.Y > _scroll.Bounds.Height - 14 ? 8 : 0;
            double y = Math.Clamp(_scroll.Offset.Y + step, 0, Math.Max(0, _scroll.Extent.Height - _scroll.Viewport.Height));
            if (step == 0 || y == _scroll.Offset.Y) return false;
            _scroll.Offset = new Vector(_scroll.Offset.X, y);
            return true;
        }

        /// <summary>Un destinatario nel campo.</summary>
        internal sealed class Chip : Border
        {
            private readonly RecipientField _field;
            private readonly UiTextBlock _text;
            private bool _selected, _wasSelected, _twice;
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
                // si modifica al rilascio: un clic e subito un trascinamento non è un doppio clic
                _twice = e.ClickCount == 2;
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
                else if (_pressedAt != null && _twice) _field.Edit(this);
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

        /// <summary>La riga che mostra dove finirà quello che si sta trascinando.</summary>
        private sealed class Mark : Control
        {
            private readonly IReadOnlyList<Chip> _chips;
            private int? _at;

            public Mark(IReadOnlyList<Chip> chips)
            {
                _chips = chips;
                IsHitTestVisible = false;
            }

            /// <summary>Prima di quale blocchetto; dopo l'ultimo se è uguale al loro numero.</summary>
            public int? At
            {
                get => _at;
                set { if (_at != value) { _at = value; InvalidateVisual(); } }
            }

            public override void Render(DrawingContext context)
            {
                if (_at is not { } at || _chips.Count == 0) return;
                bool last = at >= _chips.Count;
                var b = _chips[last ? _chips.Count - 1 : at].Bounds;
                context.FillRectangle(new SolidColorBrush(AppInfo.Accent), new Rect(last ? b.Right + 1 : b.Left - 3, b.Top - 1, 2, b.Height + 2));
            }
        }

        /// <summary>I blocchetti in fila, a capo quando serve; la casella prende lo spazio che resta sull'ultima riga.</summary>
        private sealed class FlowPanel : Panel
        {
            private const double Gap = 4, BoxWidth = 40, Start = 3;

            private Size Flow(double width, bool arrange)
            {
                double x = Start, y = 0, line = 0;
                foreach (var child in Children)
                {
                    bool box = child is TextBox;
                    if (!arrange) child.Measure(new Size(Math.Max(0, width - Start), double.PositiveInfinity));
                    double w = box ? Math.Max(BoxWidth, child.DesiredSize.Width) : child.DesiredSize.Width;
                    if (x > Start && x + w > width) { x = Start; y += line + Gap; line = 0; }
                    if (box && !double.IsInfinity(width)) w = Math.Max(0, width - x);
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
}
