using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using DockPost.Engine;
using UiTextBlock = Avalonia.Controls.TextBlock;

namespace DockPost.Views
{
    /// <summary>
    /// Suggerimenti sotto un campo dei destinatari (A, Cc, Ccn): mentre si scrive compaiono gli indirizzi già usati.
    /// Frecce per scegliere, Invio o Tab per inserire, Esc per chiudere; anche con un clic.
    /// </summary>
    public sealed class RecipientSuggest : Panel
    {
        private readonly TextBox _box;
        private readonly Func<AddressBook?> _book;
        private readonly Popup _popup;
        private readonly StackPanel _items = new();
        private IReadOnlyList<Contact> _shown = Array.Empty<Contact>();
        private int _index;
        private bool _completing;

        public RecipientSuggest(TextBox box, Func<AddressBook?> book)
        {
            _box = box;
            _book = book;
            var card = new Border
            {
                Child = _items, CornerRadius = new CornerRadius(6), BorderThickness = new Thickness(1),
                Padding = new Thickness(4), MinWidth = 280, MaxWidth = 520,
            };
            card.Bind(Border.BackgroundProperty, card.GetResourceObservable("DockSurface"));
            card.Bind(Border.BorderBrushProperty, card.GetResourceObservable("DockLine"));
            _popup = new Popup
            {
                Child = card, PlacementTarget = box, Placement = PlacementMode.BottomEdgeAlignedLeft,
                IsLightDismissEnabled = true, Focusable = false,
            };
            Children.Add(box);
            Children.Add(_popup);

            box.TextChanged += (_, _) => Update();
            box.AddHandler(KeyDownEvent, OnKey, RoutingStrategies.Tunnel);
            // chiusa quando il campo perde il fuoco (dopo un attimo, per lasciar arrivare un clic su un suggerimento)
            box.LostFocus += (_, _) => Dispatcher.UIThread.Post(() => { if (!_box.IsFocused) Close(); }, DispatcherPriority.Background);
        }

        public bool IsOpen => _popup.IsOpen;

        /// <summary>Suggerimenti mostrati in questo momento (per i controlli automatici).</summary>
        internal IReadOnlyList<Contact> Shown => _popup.IsOpen ? _shown : Array.Empty<Contact>();

        private void Update()
        {
            if (_completing) return;
            var text = _box.Text ?? "";
            // solo scrivendo in fondo al campo: correggendo un indirizzo a metà non si apre nulla
            if (!_box.IsFocused || _box.CaretIndex < text.Length) { Close(); return; }
            var token = AddressBook.LastToken(text);
            var book = token.Length == 0 ? null : _book();
            _shown = book?.Suggest(token, AddressBook.AddressesIn(text)) ?? Array.Empty<Contact>();
            if (_shown.Count == 0) { Close(); return; }
            _index = 0;
            Render();
            _popup.IsOpen = true;
        }

        private void Render()
        {
            _items.Children.Clear();
            for (int i = 0; i < _shown.Count; i++)
            {
                var contact = _shown[i];
                var row = new Border { Padding = new Thickness(8, 4), CornerRadius = new CornerRadius(4), Cursor = new Cursor(StandardCursorType.Hand) };
                if (i == _index) row.Background = new SolidColorBrush(AppInfo.Accent, 0.22);
                var lines = new StackPanel { Spacing = 0 };
                bool hasName = !string.IsNullOrWhiteSpace(contact.Name);
                lines.Children.Add(new UiTextBlock
                {
                    Text = hasName ? contact.Name : contact.Address, FontWeight = FontWeight.SemiBold,
                    TextTrimming = TextTrimming.CharacterEllipsis,
                });
                if (hasName)
                    lines.Children.Add(new UiTextBlock { Text = contact.Address, Classes = { "muted" }, FontSize = 12, TextTrimming = TextTrimming.CharacterEllipsis });
                row.Child = lines;
                int at = i;
                row.PointerPressed += (_, e) => { e.Handled = true; _index = at; Accept(); };
                row.PointerEntered += (_, _) => { if (_index != at) { _index = at; Render(); } };
                _items.Children.Add(row);
            }
        }

        private void OnKey(object? sender, KeyEventArgs e)
        {
            if (!_popup.IsOpen || _shown.Count == 0) return;
            switch (e.Key)
            {
                case Key.Down: _index = (_index + 1) % _shown.Count; Render(); e.Handled = true; break;
                case Key.Up: _index = (_index - 1 + _shown.Count) % _shown.Count; Render(); e.Handled = true; break;
                case Key.Enter when e.KeyModifiers == KeyModifiers.None:
                case Key.Tab when e.KeyModifiers == KeyModifiers.None:
                    Accept(); e.Handled = true; break;
                case Key.Escape: Close(); e.Handled = true; break;
            }
        }

        /// <summary>Inserisce il suggerimento scelto al posto di quello che si stava scrivendo.</summary>
        internal void Accept()
        {
            if (_index < 0 || _index >= _shown.Count) return;
            var text = AddressBook.Complete(_box.Text, _shown[_index]);
            _completing = true;
            try
            {
                _box.Text = text;
                _box.CaretIndex = text.Length;
            }
            finally { _completing = false; }
            Close();
            _box.Focus();
        }

        private void Close()
        {
            _popup.IsOpen = false;
            _shown = Array.Empty<Contact>();
        }
    }
}
