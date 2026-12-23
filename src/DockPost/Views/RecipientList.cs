using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using DockPost.Engine;
using MimeKit;
using static DockPost.Text;
using UiTextBlock = Avalonia.Controls.TextBlock;

namespace DockPost.Views
{
    /// <summary>
    /// I destinatari di un messaggio su una riga sola, con i nomi che ci stanno e "più altri N", come in Outlook.
    /// Aprendola si vedono tutti, con gli indirizzi.
    /// </summary>
    internal sealed class RecipientList : StackPanel
    {
        private readonly List<(string Label, string Name)> _people = new();
        private readonly ShortLine _line;
        private readonly StackPanel _all = new() { Spacing = 4 };
        private readonly ScrollViewer _allScroll;
        private readonly Button _more;
        private readonly UiTextBlock _moreText = new() { FontSize = 13, FontWeight = FontWeight.SemiBold, VerticalAlignment = VerticalAlignment.Center };
        private readonly ContentControl _arrow = new() { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(4, 0, 0, 0) };

        /// <summary>Quanti destinatari non stanno sulla riga corta.</summary>
        internal int HiddenForChecks { get; private set; }
        internal string LineForChecks => _line.Names.Text ?? "";
        internal bool Expanded { get; private set; }
        internal Button MoreForChecks => _more;

        /// <summary>Aperto o chiuso da chi legge.</summary>
        public event Action<bool>? Toggled;

        public RecipientList(InternetAddressList to, InternetAddressList cc, bool expanded)
        {
            Spacing = 2;
            foreach (var (label, list) in new[] { (T("message.to"), to), (T("message.cc"), cc) })
            {
                foreach (var m in list.Mailboxes) _people.Add((label, ShortName(m)));
                if (Composer.ToText(list) is { Length: > 0 } text)
                {
                    // il colore segue il tema del riquadro, che può essere diverso da quello dell'app
                    var line = new SelectableTextBlock { Text = label + " " + text, TextWrapping = TextWrapping.Wrap, FontSize = 13 };
                    line.Bind(SelectableTextBlock.ForegroundProperty, line.GetResourceObservable("DockMuted"));
                    _all.Children.Add(line);
                }
            }
            _more = new Button
            {
                Classes = { "flat" }, Padding = new Thickness(6, 1), VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Left,
                Content = new StackPanel { Orientation = Orientation.Horizontal, Children = { _moreText, _arrow } },
            };
            _more.Click += (_, _) => { Set(!Expanded); Toggled?.Invoke(Expanded); };
            _line = new ShortLine(this);
            // centinaia di destinatari: scorrono qui, senza spingere il messaggio fuori dallo schermo
            _allScroll = new ScrollViewer { Content = _all, MaxHeight = 190 };
            Children.Add(_allScroll);
            Children.Add(_line);
            IsVisible = _all.Children.Count > 0;
            Set(expanded);
        }

        private static string ShortName(MailboxAddress m)
        {
            var name = (m.Name ?? "").Trim().Trim('\'', '"').Trim();
            return name.Length > 0 ? name : m.Address;
        }

        private void Set(bool expanded)
        {
            Expanded = expanded;
            _allScroll.IsVisible = expanded;
            _line.Names.IsVisible = !expanded;
            _arrow.Content = Icons.Glyph(expanded ? Icons.ChevronUp : Icons.ChevronDown, 9);
            var tip = T(expanded ? "message.recipients.less" : "message.recipients.all");
            ToolTip.SetTip(_more, tip);
            AutomationProperties.SetName(_more, tip);
            _line.InvalidateMeasure();
        }

        /// <summary>I primi <paramref name="count"/> nomi, con "A:" e "Cc:" dove iniziano.</summary>
        private string Names(int count)
        {
            var parts = new List<string>();
            string? label = null;
            foreach (var p in _people.Take(count))
            {
                parts.Add(p.Label != label ? p.Label + " " + p.Name : p.Name);
                label = p.Label;
            }
            return string.Join("; ", parts);
        }

        /// <summary>La riga corta: sceglie quanti nomi mostrare in base alla larghezza.</summary>
        private sealed class ShortLine : Panel
        {
            private readonly RecipientList _owner;
            public UiTextBlock Names { get; } = new() { Classes = { "muted" }, FontSize = 13, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center };

            public ShortLine(RecipientList owner)
            {
                _owner = owner;
                Children.Add(Names);
                Children.Add(owner._more);
            }

            private double Try(int count)
            {
                int hidden = _owner._people.Count - count;
                Names.Text = _owner.Names(count);
                _owner._moreText.Text = hidden > 0 ? string.Format(T("message.recipients.more"), hidden) : "";
                _owner.HiddenForChecks = hidden;
                Names.Measure(Size.Infinity);
                _owner._more.Measure(Size.Infinity);
                return Names.DesiredSize.Width + _owner._more.DesiredSize.Width;
            }

            protected override Size MeasureOverride(Size available)
            {
                if (_owner.Expanded)
                {
                    _owner._moreText.Text = T("message.recipients.less");
                    _owner._more.Measure(available);
                    Names.Measure(default);
                    return _owner._more.DesiredSize;
                }
                int total = _owner._people.Count;
                if (total == 0) return default;
                if (Try(total) > available.Width)
                {
                    int low = 1, high = Math.Max(1, total - 1);
                    while (low < high)
                    {
                        int middle = (low + high + 1) / 2;
                        if (Try(middle) <= available.Width) low = middle; else high = middle - 1;
                    }
                    // un nome solo più lungo dello spazio: si taglia con i puntini
                    if (Try(Math.Min(low, total)) > available.Width)
                        Names.Measure(new Size(Math.Max(0, available.Width - _owner._more.DesiredSize.Width), double.PositiveInfinity));
                }
                return new Size(Names.DesiredSize.Width + _owner._more.DesiredSize.Width, Math.Max(Names.DesiredSize.Height, _owner._more.DesiredSize.Height));
            }

            protected override Size ArrangeOverride(Size final)
            {
                double names = _owner.Expanded ? 0 : Names.DesiredSize.Width;
                Names.Arrange(new Rect(0, 0, names, final.Height));
                _owner._more.Arrange(new Rect(_owner.Expanded ? -6 : names, 0, _owner._more.DesiredSize.Width, final.Height));
                return final;
            }
        }
    }
}
