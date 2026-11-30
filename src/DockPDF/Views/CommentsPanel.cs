using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using DockPDF.Engine;
using static DockPDF.Text;

namespace DockPDF.Views
{
    /// <summary>Come si ordinano i commenti nel pannello.</summary>
    public enum CommentSort
    {
        Page,
        Date,
        Author,
        Kind,
    }

    /// <summary>
    /// Il pannello dei commenti: la casella per scriverne uno sulla pagina, la ricerca, i filtri e l'elenco, con
    /// il testo da scrivere, le risposte e lo stato di ciascuno.
    /// </summary>
    public sealed class CommentsPanel : DockPanel
    {
        private readonly EditorWorkspace _editor;
        private readonly TextBox _add = new() { PlaceholderText = T("comments.addPlaceholder"), AcceptsReturn = false };
        private readonly TextBox _search = new() { PlaceholderText = T("comments.searchPlaceholder"), IsVisible = false };
        private readonly StackPanel _list = new() { Spacing = 8, Margin = new Thickness(10, 4, 10, 12) };
        private readonly ScrollViewer _scroll;
        private readonly Dictionary<string, Card> _cards = new();
        private readonly HashSet<CommentKind> _kinds = new();
        private CommentStatus? _status;
        private CommentSort _sort = CommentSort.Page;
        private string? _focusReply;

        public CommentsPanel(EditorWorkspace editor)
        {
            _editor = editor;
            var searchButton = Chrome.IconButton(Icons.Search, T("comments.search"), ToggleSearch, 15, 5);
            var filter = Chrome.IconButton(Icons.Filter, T("comments.filter"), () => { }, 15, 5);
            filter.Flyout = FilterMenu();
            var more = Chrome.IconButton(Icons.Dots, T("comments.more"), () => { }, 15, 5);
            more.Flyout = MoreMenu();
            var tools = Ui.Row(0, searchButton, filter, more);
            tools.HorizontalAlignment = HorizontalAlignment.Right;
            tools.Margin = new Thickness(0, 0, 6, 4);

            _add.KeyDown += (_, e) =>
            {
                if (e.Key != Key.Enter) return;
                _editor.AddPageComment(_add.Text ?? "");
                _add.Text = "";
                e.Handled = true;
            };
            _search.TextChanged += (_, _) => Rebuild();
            _search.KeyDown += (_, e) => { if (e.Key == Key.Escape) ToggleSearch(); };
            var top = new StackPanel { Spacing = 6, Margin = new Thickness(10, 0, 10, 6), Children = { tools, _search, _add } };
            SetDock(top, Dock.Top);
            Children.Add(top);
            _scroll = new ScrollViewer { Content = _list, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
            Children.Add(_scroll);

            _editor.CommentsChanged += Rebuild;
            _editor.CommentSelectionChanged += SyncSelection;
            _editor.CommentOpened += Open;
            DetachedFromVisualTree += (_, _) => { };
            Rebuild();
        }

        /// <summary>Quanti commenti ha il documento (per il titolo del pannello).</summary>
        public int Count => _editor.Comments.Count;

        public event Action? CountChanged;

        private void ToggleSearch()
        {
            _search.IsVisible = !_search.IsVisible;
            if (_search.IsVisible) Dispatcher.UIThread.Post(() => _search.Focus(), DispatcherPriority.Background);
            else _search.Text = "";
        }

        // ---- Menu ---------------------------------------------------------------------------------------

        private MenuFlyout FilterMenu()
        {
            var menu = new MenuFlyout();
            menu.Opening += (_, _) =>
            {
                menu.Items.Clear();
                var all = new MenuItem { Header = T("comments.allKinds"), Icon = Check(_kinds.Count == 0 && _status == null) };
                all.Click += (_, _) => { _kinds.Clear(); _status = null; Rebuild(); };
                menu.Items.Add(all);
                menu.Items.Add(new Separator());
                var present = _editor.Comments.Select(c => c.Kind).Distinct().OrderBy(k => k).ToList();
                foreach (var kind in present)
                {
                    var item = new MenuItem { Header = KindName(kind), Icon = Check(_kinds.Contains(kind)) };
                    item.Click += (_, _) =>
                    {
                        if (!_kinds.Remove(kind)) _kinds.Add(kind);
                        Rebuild();
                    };
                    menu.Items.Add(item);
                }
                if (present.Count > 0) menu.Items.Add(new Separator());
                foreach (var status in Enum.GetValues<CommentStatus>())
                {
                    var item = new MenuItem { Header = StatusName(status), Icon = Check(_status == status) };
                    item.Click += (_, _) => { _status = _status == status ? null : status; Rebuild(); };
                    menu.Items.Add(item);
                }
            };
            menu.Items.Add(new MenuItem { Header = "…" });
            return menu;
        }

        private MenuFlyout MoreMenu()
        {
            var menu = new MenuFlyout();
            menu.Opening += (_, _) =>
            {
                menu.Items.Clear();
                var hide = new MenuItem { Header = T(_editor.CommentsHidden ? "comments.show" : "comments.hide") };
                hide.Click += (_, _) => _editor.SetCommentsHidden(!_editor.CommentsHidden);
                menu.Items.Add(hide);
                menu.Items.Add(new Separator());
                var sort = new MenuItem { Header = T("comments.sort") };
                foreach (var s in Enum.GetValues<CommentSort>())
                {
                    var item = new MenuItem { Header = T("comments.sort." + s.ToString().ToLowerInvariant()), Icon = Check(_sort == s) };
                    item.Click += (_, _) => { _sort = s; Rebuild(); };
                    sort.Items.Add(item);
                }
                menu.Items.Add(sort);
            };
            menu.Items.Add(new MenuItem { Header = "…" });
            return menu;
        }

        private static Control? Check(bool on) => on ? new IconGlyph("M5,12 L10,17 L19,7", 14) : null;

        // ---- Elenco -------------------------------------------------------------------------------------

        public void Rebuild()
        {
            _list.Children.Clear();
            _cards.Clear();
            var query = (_search.Text ?? "").Trim();
            var shown = _editor.Comments.Where(c =>
                    (_kinds.Count == 0 || _kinds.Contains(c.Kind))
                    && (_status == null || c.Status == _status)
                    && (query.Length == 0 || Matches(c, query)))
                .ToList();
            shown = (_sort switch
            {
                CommentSort.Date => shown.OrderByDescending(c => c.Date ?? DateTime.MinValue),
                CommentSort.Author => shown.OrderBy(c => c.Author, StringComparer.CurrentCultureIgnoreCase).ThenBy(c => c.Page),
                CommentSort.Kind => shown.OrderBy(c => c.Kind).ThenBy(c => c.Page),
                _ => shown.OrderBy(c => c.Page).ThenBy(c => CommentDrawing.Bounds(c).Y).ThenBy(c => CommentDrawing.Bounds(c).X),
            }).ToList();

            if (_editor.CommentsHidden)
                _list.Children.Add(new TextBlock { Text = T("comments.hiddenNote"), Classes = { "muted" }, FontSize = 12, TextWrapping = TextWrapping.Wrap });
            if (shown.Count == 0)
            {
                _list.Children.Add(Empty(_editor.Comments.Count == 0));
            }
            foreach (var c in shown)
            {
                var card = new Card(this, c);
                _cards[c.Id] = card;
                _list.Children.Add(card);
            }
            SyncSelection();
            CountChanged?.Invoke();
            if (_focusReply != null && _cards.TryGetValue(_focusReply, out var target))
            {
                var id = _focusReply;
                _focusReply = null;
                Dispatcher.UIThread.Post(() => target.FocusReply(), DispatcherPriority.Background);
            }
        }

        private static bool Matches(PdfComment c, string query) =>
            c.Text.Contains(query, StringComparison.CurrentCultureIgnoreCase)
            || c.Author.Contains(query, StringComparison.CurrentCultureIgnoreCase)
            || c.StampLabel.Contains(query, StringComparison.CurrentCultureIgnoreCase)
            || c.Replies.Any(r => r.Text.Contains(query, StringComparison.CurrentCultureIgnoreCase) || r.Author.Contains(query, StringComparison.CurrentCultureIgnoreCase));

        private static Control Empty(bool none)
        {
            var icon = new IconGlyph(Icons.Comment, 40) { HorizontalAlignment = HorizontalAlignment.Center, Opacity = 0.7 };
            var title = new TextBlock { Text = T(none ? "comments.empty" : "comments.noMatch"), HorizontalAlignment = HorizontalAlignment.Center, Classes = { "muted" } };
            var hint = new TextBlock
            {
                Text = none ? T("comments.emptyHint") : "",
                FontSize = 12,
                Classes = { "muted" },
                TextWrapping = TextWrapping.Wrap,
                TextAlignment = TextAlignment.Center,
                IsVisible = none,
            };
            return new StackPanel { Spacing = 6, Margin = new Thickness(6, 30, 6, 0), Children = { icon, title, hint } };
        }

        private void SyncSelection()
        {
            var id = _editor.SelectedCommentId;
            foreach (var (cid, card) in _cards) card.Selected = cid == id;
            if (id != null && _cards.TryGetValue(id, out var selected)) selected.BringIntoView();
        }

        /// <summary>Apre il commento: selezionato, in vista, con il cursore nel testo.</summary>
        public void Open(string id)
        {
            if (!_cards.ContainsKey(id) && (_search.Text?.Length > 0 || _kinds.Count > 0 || _status != null))
            {
                _search.Text = "";
                _kinds.Clear();
                _status = null;
                Rebuild();
            }
            if (!_cards.TryGetValue(id, out var card)) return;
            card.Selected = true;
            Dispatcher.UIThread.Post(() =>
            {
                card.BringIntoView();
                card.FocusText();
            }, DispatcherPriority.Background);
        }

        public static string KindName(CommentKind kind) => T("comments.kind." + kind.ToString().ToLowerInvariant());

        public static string StatusName(CommentStatus status) => T("comments.status." + status.ToString().ToLowerInvariant());

        public static string KindIcon(CommentKind kind) => kind switch
        {
            CommentKind.Note => Icons.Comment,
            CommentKind.FreeText => Icons.TextT,
            CommentKind.Highlight => Icons.Highlighter,
            CommentKind.Underline => Icons.Underline,
            CommentKind.StrikeOut => Icons.StrikeOut,
            CommentKind.Squiggly => Icons.Squiggly,
            CommentKind.Ink => Icons.Pen,
            CommentKind.Line => Icons.Line,
            CommentKind.Arrow => Icons.Arrow,
            CommentKind.Square => Icons.Rectangle,
            CommentKind.Circle => Icons.Ellipse,
            _ => Icons.Stamp,
        };

        private static string When(DateTime? date)
        {
            if (date is not { } d) return "";
            var today = DateTime.Today;
            if (d.Date == today) return d.ToString("t", CultureInfo.CurrentUICulture);
            if (d.Year == today.Year) return d.ToString("d MMM, HH:mm", CultureInfo.CurrentUICulture);
            return d.ToString("d", CultureInfo.CurrentUICulture);
        }

        // ---- Una scheda dell'elenco -----------------------------------------------------------------------

        private sealed class Card : Border
        {
            private readonly CommentsPanel _panel;
            private readonly PdfComment _c;
            private readonly TextBlock _textView;
            private readonly TextBox _textEdit;
            private readonly TextBox _reply;
            private readonly StackPanel _replyRow;
            private bool _selected;

            private EditorWorkspace Editor => _panel._editor;

            public Card(CommentsPanel panel, PdfComment c)
            {
                _panel = panel;
                _c = c;
                Padding = new Thickness(10, 8);
                CornerRadius = new CornerRadius(8);
                BorderThickness = new Thickness(1);
                Cursor = new Cursor(StandardCursorType.Hand);
                this.Bind(BackgroundProperty, this.GetResourceObservable("DockBackground"));
                this.Bind(BorderBrushProperty, this.GetResourceObservable("DockLine"));

                // simbolo del tipo nel colore del commento
                var swatch = new Border
                {
                    Width = 26,
                    Height = 26,
                    CornerRadius = new CornerRadius(13),
                    Background = new SolidColorBrush(Color.FromArgb(48, c.Color.R, c.Color.G, c.Color.B)),
                    Child = new IconGlyph(KindIcon(c.Kind), 15) { Stroke = Luma(c.Color) < 0.2 ? null : new SolidColorBrush(Luma(c.Color) > 0.7 ? Darker(c.Color) : Color.FromRgb(c.Color.R, c.Color.G, c.Color.B)), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center },
                    VerticalAlignment = VerticalAlignment.Top,
                };
                var author = new TextBlock { Text = c.Author.Length > 0 ? c.Author : T("comments.noAuthor"), FontWeight = FontWeight.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis };
                var meta = new TextBlock
                {
                    Text = F("comments.meta", c.Page + 1, c.Kind == CommentKind.Stamp && c.StampLabel.Length > 0 ? c.StampLabel : KindName(c.Kind))
                           + (c.Date != null ? " · " + When(c.Date) : ""),
                    Classes = { "muted" },
                    FontSize = 11.5,
                    TextTrimming = TextTrimming.CharacterEllipsis,
                };
                var menu = Chrome.IconButton(Icons.Dots, T("comments.more"), () => { }, 14, 4);
                menu.Flyout = CardMenu();
                menu.VerticalAlignment = VerticalAlignment.Top;
                var head = new DockPanel();
                SetDock(menu, Dock.Right);
                SetDock(swatch, Dock.Left);
                head.Children.Add(menu);
                head.Children.Add(swatch);
                head.Children.Add(new StackPanel { Margin = new Thickness(8, 0, 4, 0), Children = { author, meta } });

                _textView = new TextBlock { Text = c.Text, TextWrapping = TextWrapping.Wrap, IsVisible = c.Text.Length > 0, Margin = new Thickness(0, 6, 0, 0) };
                _textEdit = new TextBox
                {
                    Text = c.Text,
                    AcceptsReturn = true,
                    TextWrapping = TextWrapping.Wrap,
                    PlaceholderText = T("comments.textPlaceholder"),
                    IsVisible = false,
                    Margin = new Thickness(0, 6, 0, 0),
                    MinHeight = 0,
                    FontSize = 13,
                };
                _textEdit.LostFocus += (_, _) => CommitText();
                _textEdit.KeyDown += (_, e) =>
                {
                    if (e.Key == Key.Enter && e.KeyModifiers.HasFlag(KeyModifiers.Control)) { CommitText(); e.Handled = true; }
                    else if (e.Key == Key.Escape) { _textEdit.Text = _c.Text; Editor.Focus(); e.Handled = true; }
                };

                var body = new StackPanel { Children = { head, _textView, _textEdit } };
                if (c.Status != CommentStatus.None)
                {
                    body.Children.Add(new Border
                    {
                        Child = new TextBlock { Text = StatusName(c.Status), FontSize = 11.5, FontWeight = FontWeight.SemiBold },
                        Background = new SolidColorBrush(StatusColor(c.Status)),
                        CornerRadius = new CornerRadius(9),
                        Padding = new Thickness(8, 1),
                        HorizontalAlignment = HorizontalAlignment.Left,
                        Margin = new Thickness(0, 6, 0, 0),
                    });
                }

                // risposte
                foreach (var r in c.Replies)
                {
                    var del = Chrome.IconButton(Icons.Close, T("comments.deleteReply"), () => Editor.DeleteReply(_c.Id, r.Id), 11, 3);
                    del.VerticalAlignment = VerticalAlignment.Top;
                    var line = new DockPanel { Margin = new Thickness(0, 8, 0, 0) };
                    SetDock(del, Dock.Right);
                    line.Children.Add(del);
                    line.Children.Add(new StackPanel
                    {
                        Children =
                        {
                            new TextBlock
                            {
                                Text = (r.Author.Length > 0 ? r.Author : T("comments.noAuthor")) + (r.Date != null ? " · " + When(r.Date) : ""),
                                FontSize = 11.5, FontWeight = FontWeight.SemiBold,
                            },
                            new TextBlock { Text = r.Text, TextWrapping = TextWrapping.Wrap, FontSize = 13 },
                        },
                    });
                    var reply = new Border { BorderThickness = new Thickness(2, 0, 0, 0), Padding = new Thickness(8, 0, 0, 0), Child = line, Margin = new Thickness(4, 0, 0, 0) };
                    reply.Bind(BorderBrushProperty, reply.GetResourceObservable("DockLine"));
                    body.Children.Add(reply);
                }

                _reply = new TextBox { PlaceholderText = T("comments.replyPlaceholder"), FontSize = 13, MinHeight = 0 };
                _reply.KeyDown += (_, e) =>
                {
                    if (e.Key != Key.Enter || string.IsNullOrWhiteSpace(_reply.Text)) return;
                    var text = _reply.Text!;
                    _reply.Text = "";
                    _panel._focusReply = _c.Id;
                    Editor.AddReply(_c.Id, text);
                    e.Handled = true;
                };
                _replyRow = new StackPanel { Margin = new Thickness(0, 8, 0, 0), IsVisible = false, Children = { _reply } };
                body.Children.Add(_replyRow);
                Child = body;

                PointerPressed += (_, e) =>
                {
                    if (e.Source is TextBox) return;
                    if (Editor.SelectedCommentId != _c.Id) Editor.SelectComment(_c.Id, reveal: true);
                    else Editor.GoToPage(_c.Page, Math.Max(0, _c.Box.Y - 60));
                };
                DoubleTapped += (_, e) =>
                {
                    if (e.Source is TextBox) return;
                    FocusText();
                };
            }

            /// <summary>Luminosità da 0 a 1: i colori scuri usano il colore del testo del tema (si vedono anche sul tema scuro).</summary>
            private static double Luma(Argb c) => (0.299 * c.R + 0.587 * c.G + 0.114 * c.B) / 255;

            private static Color Darker(Argb c) => Color.FromRgb((byte)(c.R * 0.6), (byte)(c.G * 0.6), (byte)(c.B * 0.6));

            private static Color StatusColor(CommentStatus s) => s switch
            {
                CommentStatus.Accepted or CommentStatus.Completed => Color.FromArgb(60, 46, 125, 50),
                CommentStatus.Rejected => Color.FromArgb(60, 198, 40, 40),
                _ => Color.FromArgb(50, 120, 120, 120),
            };

            public bool Selected
            {
                get => _selected;
                set
                {
                    _selected = value;
                    BorderBrush = value ? Chrome.AccentBrush : null;
                    if (!value) this.Bind(BorderBrushProperty, this.GetResourceObservable("DockLine"));
                    _textView.IsVisible = !value && _c.Text.Length > 0;
                    _textEdit.IsVisible = value;
                    _replyRow.IsVisible = value;
                }
            }

            public void FocusText()
            {
                Selected = true;
                _textEdit.Focus();
                _textEdit.CaretIndex = _textEdit.Text?.Length ?? 0;
            }

            public void FocusReply() => _reply.Focus();

            private void CommitText()
            {
                var text = (_textEdit.Text ?? "").TrimEnd();
                if (text != _c.Text) Editor.SetCommentText(_c.Id, text);
            }

            private MenuFlyout CardMenu()
            {
                var menu = new MenuFlyout();
                var edit = new MenuItem { Header = T("comments.editText") };
                edit.Click += (_, _) => Dispatcher.UIThread.Post(FocusText, DispatcherPriority.Background);
                menu.Items.Add(edit);
                var reply = new MenuItem { Header = T("comments.reply") };
                reply.Click += (_, _) =>
                {
                    Selected = true;
                    Dispatcher.UIThread.Post(FocusReply, DispatcherPriority.Background);
                };
                menu.Items.Add(reply);
                var status = new MenuItem { Header = T("comments.setStatus") };
                foreach (var s in Enum.GetValues<CommentStatus>())
                {
                    var item = new MenuItem { Header = StatusName(s), Icon = Check(_c.Status == s) };
                    item.Click += (_, _) => Editor.SetCommentStatus(_c.Id, s);
                    status.Items.Add(item);
                }
                menu.Items.Add(status);
                var copy = new MenuItem { Header = T("comments.copyText"), IsEnabled = _c.Text.Length > 0 };
                copy.Click += async (_, _) =>
                {
                    if (TopLevel.GetTopLevel(this)?.Clipboard is { } clipboard) await clipboard.SetTextAsync(_c.Text);
                };
                menu.Items.Add(copy);
                menu.Items.Add(new Separator());
                var delete = new MenuItem { Header = T("comments.delete") };
                delete.Click += (_, _) => Editor.DeleteComment(_c.Id);
                menu.Items.Add(delete);
                return menu;
            }
        }
    }
}
