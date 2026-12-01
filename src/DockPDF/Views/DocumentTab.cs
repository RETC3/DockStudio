using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using static DockPDF.Text;

namespace DockPDF.Views
{
    /// <summary>I pannelli che si aprono a destra del documento.</summary>
    public enum SidePanel
    {
        None,
        Comments,
        Pages,
        Bookmarks,
        Attachments,
        Signatures,
    }

    /// <summary>
    /// Una scheda con un PDF: al centro le pagine (con la barretta degli strumenti rapidi e la barra di ricerca
    /// sopra), a destra il pannello scelto (miniature, segnalibri, allegati) e la colonna con i pannelli, il
    /// numero di pagina e lo zoom.
    /// </summary>
    public sealed class DocumentTab : Grid
    {
        private readonly MainWindow _main;
        private readonly Border _quickBar;
        private readonly Dictionary<EditTool, ToggleButton> _quickTools = new();
        private readonly Border _findBar;
        private readonly TextBox _findBox = new() { Width = 220, PlaceholderText = T("reader.findPlaceholder") };
        private readonly TextBlock _findCount = new() { Classes = { "muted" }, VerticalAlignment = VerticalAlignment.Center, MinWidth = 60, FontSize = 12 };
        private readonly ToggleButton _matchCase = new() { Classes = { "flat" }, Content = "Aa", Padding = new Thickness(6, 3), FontSize = 12 };
        private readonly ToggleButton _wholeWords = new() { Classes = { "flat" }, Content = "ab|", Padding = new Thickness(6, 3), FontSize = 12 };
        private readonly DispatcherTimer _findTimer = new() { Interval = TimeSpan.FromMilliseconds(350) };
        private readonly Border _side;
        private readonly TextBlock _sideTitle = new() { Classes = { "heading" }, VerticalAlignment = VerticalAlignment.Center };
        private readonly ContentControl _sideHost = new();
        private readonly Border _rail;
        private readonly Dictionary<SidePanel, ToggleButton> _railButtons = new();
        private readonly TextBox _pageBox = new() { Width = 40, HorizontalContentAlignment = HorizontalAlignment.Center, Padding = new Thickness(2, 3), MinHeight = 0, FontSize = 12 };
        private readonly TextBlock _pageTotal = new() { HorizontalAlignment = HorizontalAlignment.Center, Classes = { "muted" }, FontSize = 12 };
        private readonly Button _zoomButton = new() { Padding = new Thickness(2, 3), FontSize = 12, HorizontalAlignment = HorizontalAlignment.Center, MinWidth = 44, HorizontalContentAlignment = HorizontalAlignment.Center };
        private ThumbnailsPanel? _thumbs;
        private BookmarksPanel? _bookmarks;
        private AttachmentsPanel? _attachments;
        private SignaturesPanel? _signatures;
        private CommentsPanel? _comments;
        private SidePanel _panel = SidePanel.None;
        private bool _readMode;
        private bool _syncing;

        public DocumentTab(MainWindow main, PdfTool tool)
        {
            _main = main;
            Editor = new EditorWorkspace(main, tool);
            ColumnDefinitions = new ColumnDefinitions("*,Auto,Auto");

            // centro: le pagine, con la barretta rapida e la ricerca sopra
            _quickBar = BuildQuickBar();
            _findBar = BuildFindBar();
            Editor.AddOverlay(_quickBar);
            Editor.AddOverlay(_findBar);
            Children.Add(Editor);

            _side = BuildSide();
            SetColumn(_side, 1);
            Children.Add(_side);

            _rail = BuildRail();
            SetColumn(_rail, 2);
            Children.Add(_rail);

            Editor.StateChanged += OnStateChanged;
            Editor.PageChanged += SyncPage;
            Editor.ViewChanged += SyncView;
            Editor.CommentOpened += _ => { if (_panel != SidePanel.Comments) ShowPanel(SidePanel.Comments, toggle: false); };
            Editor.CommentsChanged += () => { if (_panel == SidePanel.Comments) _sideTitle.Text = F("comments.title", Editor.Comments.Count); };
            SyncPage();
            SyncView();
        }

        public EditorWorkspace Editor { get; }

        public SidePanel Panel => _panel;

        /// <summary>Titolo della scheda: nome del file, con il pallino se ci sono modifiche da salvare.</summary>
        public string Title => Editor.FileName is { } name ? (Editor.HasChanges ? "● " : "") + name : T("reader.newTab");

        public event Action? TitleChanged;

        private string? _loadedPath;
        private int _loadedVersion = -1;

        private void OnStateChanged()
        {
            // documento nuovo (o la sua copia di lavoro cambiata tutta insieme): i pannelli si rifanno
            if (Editor.DocumentVersion != _loadedVersion)
            {
                bool samePath = Editor.FilePath == _loadedPath;
                _loadedPath = Editor.FilePath;
                _loadedVersion = Editor.DocumentVersion;
                _thumbs = null;
                _bookmarks = null;
                _attachments = null;
                _signatures = null;
                if (_panel != SidePanel.None) ShowPanel(_panel, toggle: false);
                else if (!samePath && Editor.HasDocument && SuggestedPanel() is { } p) ShowPanel(p, toggle: false);
                _pageTotal.Text = Editor.PageCount.ToString();
                SyncPage();
                if (_findBar.IsVisible && !string.IsNullOrWhiteSpace(_findBox.Text)) RunFind();
            }
            _quickBar.IsVisible = Editor.HasDocument && !_readMode;
            _rail.IsVisible = !_readMode;
            TitleChanged?.Invoke();
        }

        /// <summary>Un documento con segnalibri li mostra subito (come fanno i lettori di PDF).</summary>
        private SidePanel? SuggestedPanel()
        {
            if (Editor.Comments.Count > 0) return SidePanel.Comments;
            try { return Editor.Document.Bookmarks().Count > 0 ? SidePanel.Bookmarks : null; }
            catch (Exception) { return null; }
        }

        // ---- Barretta degli strumenti rapidi ----------------------------------------------------------------

        private Border BuildQuickBar()
        {
            var column = new StackPanel { Spacing = 2 };
            void Tool(EditTool tool, string icon, string tip)
            {
                var b = Chrome.IconToggle(icon, tip, () => { Editor.SetTool(tool); SyncView(); }, 18, 6);
                _quickTools[tool] = b;
                column.Children.Add(b);
            }
            Tool(EditTool.Select, Icons.Select, T("quick.select"));
            Tool(EditTool.Hand, Icons.Hand, T("quick.hand"));
            column.Children.Add(Spacer());
            Tool(EditTool.Note, Icons.Comment, T("editor.tool.noteTip"));
            Tool(EditTool.Highlight, Icons.Highlighter, T("editor.tool.highlightTip"));
            Tool(EditTool.Pen, Icons.Pen, T("editor.tool.penTip"));
            Tool(EditTool.Text, Icons.TextT, T("editor.tool.textTip"));
            Tool(EditTool.EditText, Icons.EditText, T("editor.tool.editTextTip"));
            Button? sign = null;
            sign = Chrome.IconButton(Icons.Signature, T("editor.tool.signatureTip"), () => Editor.ShowSignatureMenu(sign), 18, 6);
            column.Children.Add(sign);
            var bar = new Border
            {
                Child = column,
                Padding = new Thickness(4),
                CornerRadius = new CornerRadius(10),
                BorderThickness = new Thickness(1),
                HorizontalAlignment = HorizontalAlignment.Left,
                VerticalAlignment = VerticalAlignment.Top,
                Margin = new Thickness(12, 14, 0, 0),
                BoxShadow = BoxShadows.Parse("0 2 8 0 #22000000"),
                IsVisible = false,
            };
            return Chrome.Surface(bar);
        }

        private static Control Spacer()
        {
            var r = Chrome.Rule();
            r.Margin = new Thickness(6, 4);
            return r;
        }

        /// <summary>Strumento scelto, zoom e vista: si aggiornano i pulsanti.</summary>
        private void SyncView()
        {
            if (_syncing) return;
            _syncing = true;
            foreach (var (t, b) in _quickTools) b.IsChecked = t == Editor.ActiveTool;
            _zoomButton.Content = $"{Editor.ZoomPercent:0}%";
            // la barra dello stile si vede mentre si usa uno strumento di modifica (o nella modalità Modifica)
            bool editingTool = Editor.ActiveTool is not (EditTool.Select or EditTool.Hand);
            Editor.Editing = editingTool || _main.Mode is ToolMode.Edit or ToolMode.Sign or ToolMode.Comment or ToolMode.Form;
            _syncing = false;
            _main.ToolsPanelChanged(this);
        }

        // ---- Ricerca ------------------------------------------------------------------------------------

        private Border BuildFindBar()
        {
            var prev = Chrome.IconButton(Icons.ChevronUp, T("reader.findPrevious"), () => Editor.NextMatch(-1), 16, 5);
            var next = Chrome.IconButton(Icons.ChevronDown, T("reader.findNext"), () => Editor.NextMatch(1), 16, 5);
            var close = Chrome.IconButton(Icons.Close, T("reader.findClose"), HideFind, 14, 6);
            ToolTip.SetTip(_matchCase, T("reader.matchCase"));
            ToolTip.SetTip(_wholeWords, T("reader.wholeWords"));
            _matchCase.Click += (_, _) => RunFind();
            _wholeWords.Click += (_, _) => RunFind();
            _findBox.TextChanged += (_, _) => { _findTimer.Stop(); _findTimer.Start(); };
            _findTimer.Tick += (_, _) => { _findTimer.Stop(); RunFind(); };
            _findBox.KeyDown += (_, e) =>
            {
                if (e.Key == Key.Enter)
                {
                    if (_findTimer.IsEnabled) { _findTimer.Stop(); RunFind(); }
                    else Editor.NextMatch(e.KeyModifiers.HasFlag(KeyModifiers.Shift) ? -1 : 1);
                    e.Handled = true;
                }
                else if (e.Key == Key.Escape) { HideFind(); e.Handled = true; }
            };
            var row = Ui.Row(4, new IconGlyph(Icons.Search, 16), _findBox, _findCount, _matchCase, _wholeWords, prev, next, close);
            var bar = new Border
            {
                Child = row,
                Padding = new Thickness(10, 6),
                CornerRadius = new CornerRadius(10),
                BorderThickness = new Thickness(1),
                HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Top,
                Margin = new Thickness(0, 12, 22, 0),
                BoxShadow = BoxShadows.Parse("0 2 10 0 #26000000"),
                IsVisible = false,
            };
            return Chrome.Surface(bar);
        }

        public void ShowFind()
        {
            if (!Editor.HasDocument) return;
            _findBar.IsVisible = true;
            // il testo selezionato diventa la ricerca
            var selected = Editor.SelectedText().Trim();
            if (selected.Length is > 0 and < 80 && !selected.Contains('\n')) _findBox.Text = selected;
            Dispatcher.UIThread.Post(() => { _findBox.Focus(); _findBox.SelectAll(); }, DispatcherPriority.Background);
        }

        public void HideFind()
        {
            _findBar.IsVisible = false;
            Editor.ClearMatches();
            Editor.Focus();
        }

        public bool FindVisible => _findBar.IsVisible;

        private async void RunFind()
        {
            var text = _findBox.Text ?? "";
            int count = await Editor.FindAsync(text, _matchCase.IsChecked == true, _wholeWords.IsChecked == true);
            _findCount.Text = string.IsNullOrWhiteSpace(text) ? "" : count == 0 ? T("reader.noMatches") : F("reader.matches", Editor.CurrentMatch + 1, count);
            Editor.ViewChanged -= UpdateFindCount;
            Editor.ViewChanged += UpdateFindCount;
        }

        private void UpdateFindCount()
        {
            if (Editor.Matches.Count > 0) _findCount.Text = F("reader.matches", Editor.CurrentMatch + 1, Editor.Matches.Count);
        }

        // ---- Pannello laterale --------------------------------------------------------------------------

        private Border BuildSide()
        {
            var close = Chrome.IconButton(Icons.Close, T("reader.closePanel"), () => ShowPanel(SidePanel.None), 14, 6);
            var header = new DockPanel { Margin = new Thickness(14, 10, 8, 4) };
            DockPanel.SetDock(close, Dock.Right);
            header.Children.Add(close);
            header.Children.Add(_sideTitle);
            DockPanel.SetDock(header, Dock.Top);
            var side = new Border
            {
                Width = 290,
                BorderThickness = new Thickness(1, 0, 1, 0),
                IsVisible = false,
                Child = new DockPanel { Children = { header, _sideHost } },
            };
            return Chrome.Surface(side);
        }

        /// <summary>Apre il pannello indicato (o lo chiude se è già aperto e <paramref name="toggle"/> è true).</summary>
        public void ShowPanel(SidePanel panel, bool toggle = true)
        {
            if (toggle && panel == _panel) panel = SidePanel.None;
            _panel = panel;
            _side.IsVisible = panel != SidePanel.None && !_readMode;
            foreach (var (p, b) in _railButtons) b.IsChecked = p == panel;
            switch (panel)
            {
                case SidePanel.Comments:
                    _comments ??= new CommentsPanel(Editor);
                    _sideTitle.Text = F("comments.title", Editor.Comments.Count);
                    _sideHost.Content = _comments;
                    break;
                case SidePanel.Pages:
                    _thumbs ??= new ThumbnailsPanel(Editor);
                    _sideTitle.Text = F("reader.pagesTitle", Editor.PageCount);
                    _sideHost.Content = _thumbs;
                    _thumbs.Highlight();
                    break;
                case SidePanel.Bookmarks:
                    _bookmarks ??= new BookmarksPanel(Editor);
                    _sideTitle.Text = T("reader.bookmarks");
                    _sideHost.Content = new ScrollViewer { Content = _bookmarks };
                    break;
                case SidePanel.Attachments:
                    _attachments ??= new AttachmentsPanel(_main, Editor);
                    _sideTitle.Text = T("reader.attachments");
                    _sideHost.Content = new ScrollViewer { Content = _attachments };
                    break;
                case SidePanel.Signatures:
                    _signatures ??= new SignaturesPanel(_main, Editor);
                    _signatures.Rebuild();
                    _sideTitle.Text = T("signatures.panel");
                    _sideHost.Content = new ScrollViewer { Content = _signatures };
                    break;
                default:
                    _sideHost.Content = null;
                    break;
            }
        }

        // ---- Colonna di destra ----------------------------------------------------------------------------

        private Border BuildRail()
        {
            var top = new StackPanel { Spacing = 4, Margin = new Thickness(0, 8, 0, 0) };
            void Panel(SidePanel panel, string icon, string tip)
            {
                var b = Chrome.IconToggle(icon, tip, () => ShowPanel(panel), 18, 7);
                b.HorizontalAlignment = HorizontalAlignment.Center;
                _railButtons[panel] = b;
                top.Children.Add(b);
            }
            Panel(SidePanel.Comments, Icons.Comment, T("comments.panel") + "  (Ctrl+M)");
            Panel(SidePanel.Pages, Icons.Pages, T("reader.pages"));
            Panel(SidePanel.Bookmarks, Icons.Bookmark, T("reader.bookmarks"));
            Panel(SidePanel.Attachments, Icons.Attachment, T("reader.attachments"));
            Panel(SidePanel.Signatures, Icons.ShieldCheck, T("signatures.panel"));
            var props = Chrome.IconButton(Icons.Properties, T("cmd.properties"), () => _main.ShowProperties(), 18, 7);
            props.HorizontalAlignment = HorizontalAlignment.Center;
            top.Children.Add(props);

            _pageBox.KeyDown += (_, e) =>
            {
                if (e.Key != Key.Enter) return;
                if (int.TryParse(_pageBox.Text, out int n)) Editor.GoToPage(n - 1);
                SyncPage();
                Editor.Focus();
                e.Handled = true;
            };
            _pageBox.LostFocus += (_, _) => SyncPage();
            ToolTip.SetTip(_pageBox, T("cmd.goToPage"));
            var up = Chrome.IconButton(Icons.ChevronUp, T("cmd.previousPage"), Editor.PreviousPage, 16, 6);
            var down = Chrome.IconButton(Icons.ChevronDown, T("cmd.nextPage"), Editor.NextPage, 16, 6);
            _zoomButton.Flyout = BuildZoomMenu();
            _zoomButton.Background = Brushes.Transparent;
            ToolTip.SetTip(_zoomButton, T("reader.zoom"));
            var zoomOut = Chrome.IconButton(Icons.ZoomOut, T("cmd.zoomOut"), Editor.ZoomOut, 15, 4);
            var zoomIn = Chrome.IconButton(Icons.ZoomIn, T("cmd.zoomIn"), Editor.ZoomIn, 15, 4);
            var fit = Chrome.IconButton(Icons.FitPage, T("cmd.fitPage"), () => { if (Editor.Fit == FitMode.Page) Editor.FitWidth(); else Editor.FitPage(); }, 17, 6);
            var layout = Chrome.IconButton(Icons.TwoPages, T("reader.layout"), () => { }, 17, 6);
            layout.Flyout = BuildLayoutMenu();
            var read = Chrome.IconButton(Icons.Book, T("cmd.readMode"), () => _main.ToggleReadMode(), 17, 6);

            var bottom = new StackPanel { Spacing = 3, Margin = new Thickness(0, 0, 0, 10), VerticalAlignment = VerticalAlignment.Bottom };
            foreach (var c in new Control[] { _pageBox, _pageTotal, up, down, Gap(), _zoomButton, Ui.Row(0, zoomOut, zoomIn), fit, layout, read })
            {
                c.HorizontalAlignment = HorizontalAlignment.Center;
                bottom.Children.Add(c);
            }
            var rail = new Border
            {
                Width = 52,
                BorderThickness = new Thickness(1, 0, 0, 0),
                Child = new DockPanel { Children = { top, bottom }, LastChildFill = true },
            };
            DockPanel.SetDock(top, Dock.Top);
            return Chrome.Surface(rail);
        }

        private static Control Gap() => new Border { Height = 6 };

        private MenuFlyout BuildZoomMenu()
        {
            var menu = new MenuFlyout();
            foreach (int p in new[] { 50, 75, 100, 125, 150, 200, 300, 400 })
            {
                var item = new MenuItem { Header = $"{p}%" };
                item.Click += (_, _) => Editor.SetZoomPercent(p);
                menu.Items.Add(item);
            }
            menu.Items.Add(new Separator());
            var width = new MenuItem { Header = T("cmd.fitWidth"), InputGesture = new KeyGesture(Key.D2, KeyModifiers.Control) };
            width.Click += (_, _) => Editor.FitWidth();
            var page = new MenuItem { Header = T("cmd.fitPage"), InputGesture = new KeyGesture(Key.D0, KeyModifiers.Control) };
            page.Click += (_, _) => Editor.FitPage();
            var actual = new MenuItem { Header = T("cmd.actualSize"), InputGesture = new KeyGesture(Key.D1, KeyModifiers.Control) };
            actual.Click += (_, _) => Editor.SetZoom(EditorWorkspace.ActualSize);
            menu.Items.Add(width);
            menu.Items.Add(page);
            menu.Items.Add(actual);
            return menu;
        }

        private MenuFlyout BuildLayoutMenu()
        {
            var menu = new MenuFlyout();
            menu.Opening += (_, _) =>
            {
                menu.Items.Clear();
                foreach (var item in _main.LayoutMenuItems()) menu.Items.Add(item);
            };
            menu.Items.Add(new MenuItem { Header = "…" });
            return menu;
        }

        private void SyncPage()
        {
            if (!_pageBox.IsFocused) _pageBox.Text = Editor.HasDocument ? (Editor.CurrentPage + 1).ToString() : "";
            _pageTotal.Text = Editor.HasDocument ? Editor.PageCount.ToString() : "";
            _thumbs?.Highlight();
        }

        /// <summary>Porta il cursore nel numero di pagina (Vai alla pagina).</summary>
        public void FocusPageBox()
        {
            _pageBox.Focus();
            _pageBox.SelectAll();
        }

        // ---- Modalità lettura ---------------------------------------------------------------------------

        /// <summary>Solo le pagine: senza barretta, colonna e pannelli.</summary>
        public void SetReadMode(bool on)
        {
            _readMode = on;
            _quickBar.IsVisible = Editor.HasDocument && !on;
            _rail.IsVisible = !on;
            _side.IsVisible = !on && _panel != SidePanel.None;
            if (on) Editor.HideNotice();
        }
    }
}
