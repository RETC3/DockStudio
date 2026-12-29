using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.Threading;
using DockPost.Engine;
using DockPost.Mail;
using DockStudio.Core.Updates;
using static DockPost.Text;
using UiTextBlock = Avalonia.Controls.TextBlock;

namespace DockPost.Views
{
    /// <summary>Cosa mostra l'elenco dei messaggi: una cartella, una vista unificata dei Preferiti o una cartella di ricerca.</summary>
    public sealed record ListSource(string Key, string Title, IReadOnlyCollection<long>? Folders, string? AccountId, string? Query = null, FolderKind? Kind = null);

    /// <summary>Riga dell'elenco: intestazione di un gruppo di date o messaggio.</summary>
    public abstract record ListEntry;
    public sealed record GroupEntry(string Key, string Label, int Count, bool Collapsed) : ListEntry
    {
        /// <summary>Il nome letto dagli strumenti di accessibilità.</summary>
        public override string ToString() => Label;
    }
    /// <summary>
    /// Un messaggio dell'elenco. Con Mostra come conversazioni la riga della conversazione ha <see cref="Members"/>
    /// (tutti i suoi messaggi, dal più recente) e, aperta, sotto i messaggi con <see cref="Depth"/> 1;
    /// <see cref="Folder"/> è la cartella di un messaggio che sta altrove (Posta inviata).
    /// </summary>
    public sealed record MessageEntry(MessageRow Row, int Depth = 0, IReadOnlyList<MessageRow>? Members = null, string? Thread = null,
        bool Expanded = false, string? Folder = null) : ListEntry
    {
        public int Count => Members?.Count ?? 1;
        public bool IsThread => Depth == 0 && Count > 1;
        public int Unread => Members?.Count(r => !r.Seen) ?? (Row.Seen ? 0 : 1);

        /// <summary>Il nome letto dagli strumenti di accessibilità: mittente, oggetto e, per una conversazione, quanti messaggi.</summary>
        public override string ToString() => Row.Sender + ", " + Row.Subject + (IsThread ? " (" + Count + ")" : "");
    }

    public enum ListFilter { All, Unread, Flagged, Attachments }

    /// <summary>
    /// Finestra principale: barra del titolo dell'app (menu, ricerca, icone), nastro dei comandi, riquadro delle
    /// cartelle con Preferiti e cartelle di ricerca, elenco dei messaggi raggruppato per data, riquadro di lettura
    /// in cui si scrive anche la risposta, barra di stato.
    /// </summary>
    public sealed partial class MainWindow : Window
    {
        private readonly MailSession _mail;
        private readonly StartOptions _start;

        // barra del titolo e nastro
        private readonly TextBox _search = new() { MinWidth = 260 };
        private readonly ComboBox _searchScope = new() { MinWidth = 150 };
        private readonly ContentControl _ribbon = new();
        private readonly Dictionary<string, Button> _tabs = new();
        private string _tab = "home";
        private readonly Button _update = new() { IsVisible = false, Classes = { "accent" }, Padding = new Thickness(10, 3) };
        private UpdateInfo? _available;

        // riquadri
        private readonly ListBox _folders = new();
        private readonly ListBox _messages = new();
        private readonly UiTextBlock _listTitle = new() { FontSize = 20, FontWeight = FontWeight.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis };
        private readonly UiTextBlock _listEmpty = new() { Classes = { "muted" }, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(16), IsVisible = false };
        private readonly ReadingPane _reading = new();
        private readonly Panel _readingHost = new();
        private InlineComposer? _composer;
        private readonly Border _folderCard;
        private readonly Border _listCard;
        private readonly Border _readCard;
        private readonly Grid _workspace = new() { Margin = new Thickness(8, 0, 8, 0) };
        private readonly Border _welcome;
        private readonly Button _filterAll = new(), _filterUnread = new();
        private readonly Button _filterMore = new();
        private readonly Button _sortButton = new();
        private readonly Button _sortDirection = new();
        private readonly Button _showFolders = new();

        // barra di stato
        private readonly UiTextBlock _counts = new() { Classes = { "muted" }, FontSize = 12 };
        private readonly UiTextBlock _status = new() { Classes = { "muted" }, FontSize = 12, TextTrimming = TextTrimming.CharacterEllipsis };
        private readonly ProgressBar _progress = new() { IsVisible = false, Width = 120, Height = 4, MinHeight = 4, VerticalAlignment = VerticalAlignment.Center };

        // stato
        private ListSource? _source;
        private ListFilter _filter = ListFilter.All;
        private readonly HashSet<string> _collapsedGroups = new();
        private MessageRow? _selected;
        private long? _shownId;
        private CancellationTokenSource? _openCancel;
        private CancellationTokenSource? _syncCancel;
        private readonly DispatcherTimer _searchDelay = new() { Interval = TimeSpan.FromMilliseconds(300) };
        private readonly DispatcherTimer _autoSync = new();
        private bool _refreshQueued;
        private bool _rebuilding;
        private bool _closingConfirmed;
        private bool _exiting;
        private bool _reopening;
        private Border _ribbonCard = null!;
        private Panel _mainArea = null!;
        private Panel _backstageHost = null!;

        private Panel? _drawnTitle;
        private Control? _drawnButtons;
        private Control? _drawnFullScreen;

        private void FitDrawnDecorations()
        {
            if (_drawnTitle == null || _drawnButtons == null || _drawnFullScreen == null)
            {
                Visual top = this;
                while (Avalonia.VisualTree.VisualExtensions.GetVisualParent(top) is Visual parent) top = parent;
                foreach (var v in Avalonia.VisualTree.VisualExtensions.GetVisualDescendants(top))
                {
                    if (v is Panel { Name: "PART_TitleTextPanel" } title) _drawnTitle = title;
                    else if (v is Control { Name: "PART_OverlayPanel" } buttons) _drawnButtons = buttons;
                    else if (v is Control { Name: "PART_FullScreenButton" } full) _drawnFullScreen = full;
                    if (_drawnTitle != null && _drawnButtons != null && _drawnFullScreen != null) break;
                }
            }
            if (_drawnTitle is { IsVisible: true }) _drawnTitle.IsVisible = false;
            // niente pulsante "schermo intero": restano riduci, ingrandisci e chiudi, come nelle altre app
            if (_drawnFullScreen is { IsVisible: true }) _drawnFullScreen.IsVisible = false;
            if (_drawnButtons != null && _titleBar != null && _drawnButtons.Bounds.Width > 0)
            {
                var width = new GridLength(_drawnButtons.Bounds.Width + 8);
                if (_titleBar.ColumnDefinitions[3].Width != width) _titleBar.ColumnDefinitions[3].Width = width;
            }
        }

        private void FitToScreen()
        {
            if (WindowState != WindowState.Normal || Screens.ScreenFromWindow(this) is not { } screen) return;
            var area = screen.WorkingArea;
            var scale = screen.Scaling;
            double maxW = area.Width / scale, maxH = area.Height / scale;
            if (Width <= maxW && Height <= maxH && Position.Y >= area.Y && Position.X >= area.X) return;
            Width = Math.Min(Width, maxW);
            Height = Math.Min(Height, maxH);
            Position = new PixelPoint(
                area.X + Math.Max(0, (area.Width - (int)(Width * scale)) / 2),
                area.Y + Math.Max(0, (area.Height - (int)(Height * scale)) / 2));
        }

        /// <summary>Chiude davvero (Esci): anche con l'opzione dell'area di notifica.</summary>
        internal void Exit()
        {
            _exiting = true;
            Close();
        }

        /// <summary>Chiusa per essere sostituita da una finestra nuova (lingua, colore, barre cambiati).</summary>
        internal void CloseForReopen()
        {
            _reopening = true;
            _closingConfirmed = true;
            Close();
        }

        internal MailSession Mail => _mail;
        internal MessageRow? SelectedMessage => One;
        private string? _lastFailure;

        public MainWindow(MailSession mail, StartOptions start)
        {
            _mail = mail;
            _start = start;
            Classes.Add("dock");
            Title = "DockPost";
            Icon = AppInfo.Icon;
            Width = App.Settings.Width ?? 1440;
            Height = App.Settings.Height ?? 900;
            MinWidth = 900;
            MinHeight = 560;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            // la barra del titolo la disegna l'app (salvo scelta nelle Opzioni); i pulsanti della finestra restano quelli di Windows
            if (!App.Settings.SystemTitleBar)
            {
                ExtendClientAreaToDecorationsHint = true;
                ExtendClientAreaTitleBarHeightHint = 44;
                // Avalonia disegna la cornice (Windows 10): via il suo titolo, che finirebbe sopra logo e schede,
                // e spazio a destra largo quanto i pulsanti della finestra
                LayoutUpdated += (_, _) => FitDrawnDecorations();
            }
            // avvio con Windows: la finestra parte nascosta (la posta si sincronizza lo stesso) e si apre dall'icona
            if (start.Tray && !start.Sample)
            {
                Opacity = 0;
                ShowInTaskbar = false;
                ShowActivated = false;
                Opened += (_, _) =>
                {
                    Hide();
                    Opacity = 1;
                    ShowInTaskbar = true;
                    ShowActivated = true;
                };
            }
            // una finestra più grande dello schermo (portatili, risoluzioni basse) finirebbe con la barra fuori
            Opened += (_, _) => { FitToScreen(); App.QueueTrayCount(); };
            AddFlatStyles(Styles);

            _folderCard = new Border { Classes = { "card" }, Padding = new Thickness(0), ClipToBounds = true, Child = BuildFolderPane() };
            _listCard = new Border { Classes = { "card" }, Padding = new Thickness(0), ClipToBounds = true, Child = BuildMessageList() };
            _readingHost.Children.Add(_reading);
            _readCard = new Border { Classes = { "card" }, Padding = new Thickness(0), ClipToBounds = true, Child = _readingHost };
            _welcome = BuildWelcome();

            var root = new DockPanel();
            var title = BuildTitleBar();
            var ribbon = _ribbonCard = new Border { Classes = { "card" }, Padding = new Thickness(6, 3), Margin = new Thickness(8, 6, 8, 6), Child = _ribbon, IsVisible = !App.Settings.HideRibbon };
            var status = BuildStatusBar();
            DockPanel.SetDock(title, Dock.Top);
            DockPanel.SetDock(ribbon, Dock.Top);
            DockPanel.SetDock(status, Dock.Bottom);
            root.Children.Add(title);
            root.Children.Add(ribbon);
            root.Children.Add(status);
            _mainArea = new Panel { Children = { _welcome, _workspace } };
            _backstageHost = new Panel { IsVisible = false };
            root.Children.Add(new Panel { Children = { _mainArea, _backstageHost } });
            Content = root;
            ShowTab("home");
            ApplyLayout();

            KeyDown += OnKey;
            Action<Account, Exception> failed = (account, ex) => Dispatcher.UIThread.Post(() => ShowFailure(account, ex));
            Action<SyncProgress> progress = p => Dispatcher.UIThread.Post(() =>
            {
                if (p.Done >= p.Total) return;
                _progress.IsIndeterminate = false;
                _progress.Maximum = Math.Max(1, p.Total);
                _progress.Value = p.Done;
                _status.Text = F("status.syncingCount", p.Folder, p.Done + 1, p.Total);
            });
            Action<Draft> queued = _ => Dispatcher.UIThread.Post(() => _status.Text = T("status.queued"));
            _mail.Changed += QueueRefresh;
            _mail.Failed += failed;
            _mail.Progress += progress;
            _mail.Queued += queued;
            Closed += (_, _) =>
            {
                _mail.Queued -= queued;
                _mail.Changed -= QueueRefresh;
                _mail.Failed -= failed;
                _mail.Progress -= progress;
            };
            // Rispondi, Rispondi a tutti, Inoltra e "⋯" accanto al mittente, come nel nastro Home
            _reading.Respond += kind => Compose(One, kind);
            _reading.Invite = InviteFor;
            _reading.FillMoreMenu = m => FillRespondMore(m, () => _selected, this, inWindow: false);
            _reading.TrustSender += address =>
            {
                if (!App.Settings.TrustedImageSenders.Contains(address)) App.Settings.TrustedImageSenders.Add(address);
                App.SettingsStore.Save(App.Settings);
            };
            _searchDelay.Tick += (_, _) => { _searchDelay.Stop(); LoadMessages(keepSelection: false); };
            _search.TextChanged += (_, _) => { _searchDelay.Stop(); _searchDelay.Start(); };
            _search.KeyDown += (_, e) => { if (e.Key == Key.Escape) _search.Text = ""; };
            _autoSync.Tick += (_, _) => { if (_mail.AutomaticHeld) AskMetered(); else SyncNow(); };
            FollowMetered();

            RefreshAll();
            UpdateButtons();

            Opened += (_, _) =>
            {
                if (_start.Automatic) StartAutomatic();
                UpdateOfflineBadge();
                if (_mail.AutomaticHeld) MeteredChanged();
                else if (_mail.Accounts.Items.Count > 0 && !_mail.LocalOnly) SyncNow();
                // scadenze di Completa arrivate: la Finestra promemoria si apre da sola (una volta al giorno)
                if (!_start.Sample) Dispatcher.UIThread.Post(() => ShowReminders(automatic: true), DispatcherPriority.Background);
                RestartAutoSync();
            };
            Closing += async (_, e) =>
            {
                // con l'opzione attiva la finestra si nasconde e DockPost resta nell'area di notifica
                if (App.StaysInTray && !_exiting && !_reopening && !_mail.Offline)
                {
                    e.Cancel = true;
                    Hide();
                    return;
                }
                if (_composer is { HasWork: true } && !_closingConfirmed && !_reopening)
                {
                    e.Cancel = true;
                    var confirm = new ConfirmWindow(T("compose.discardTitle"), T("compose.discardBody"), T("compose.discard"));
                    if (!await confirm.ShowDialog<bool>(this)) return;
                    _closingConfirmed = true;
                    Close();
                    return;
                }
                _syncCancel?.Cancel();
                _autoSync.Stop();
                _mail.InstantMail = false;
                if (WindowState == WindowState.Normal)
                {
                    App.Settings.Width = Width;
                    App.Settings.Height = Height;
                }
                SavePaneWidths();
                App.SettingsStore.Save(App.Settings);
            };
        }

        /// <summary>Apre un messaggio dall'avviso della posta nuova: nell'elenco se c'è, se no in una finestra sua.</summary>
        internal void OpenMessage(MessageRow row) => OpenFromElsewhere(row);

        internal void RestartAutoSync()
        {
            _mail.InstantMail = App.Settings.InstantMail;
            _autoSync.Stop();
            if (App.Settings.CheckEveryMinutes <= 0 || _mail.Offline) return;
            _autoSync.Interval = TimeSpan.FromMinutes(App.Settings.CheckEveryMinutes);
            _autoSync.Start();
        }

        /// <summary>Pulsanti "piatti" del nastro e schede del menu.</summary>
        /// <summary>Pulsanti piatti, schede, righe scelte: anche per la finestra del messaggio.</summary>
        internal static void AddFlatStyles(Avalonia.Styling.Styles styles)
        {
            styles.Add(new Style(x => x.OfType<Button>().Class("flat"))
            {
                Setters =
                {
                    new Setter(Button.BackgroundProperty, Brushes.Transparent),
                    new Setter(Button.BorderThicknessProperty, new Thickness(0)),
                    new Setter(Button.PaddingProperty, new Thickness(8, 5)),
                },
            });
            // riga scelta negli elenchi: un velo del colore d'accento, non il colore pieno
            var soft = new SolidColorBrush(AppInfo.Accent, 0.22);
            var softHover = new SolidColorBrush(AppInfo.Accent, 0.30);
            void Selected(Func<Selector?, Selector> state, IBrush brush) =>
                styles.Add(new Style(x => state(x).Template().OfType<Avalonia.Controls.Presenters.ContentPresenter>().Name("PART_ContentPresenter"))
                {
                    Setters = { new Setter(Avalonia.Controls.Presenters.ContentPresenter.BackgroundProperty, brush) },
                });
            Selected(x => x.OfType<ListBoxItem>().Class(":selected"), soft);
            Selected(x => x.OfType<ListBoxItem>().Class(":selected").Class(":focus"), soft);
            Selected(x => x.OfType<ListBoxItem>().Class(":selected").Class(":pointerover"), softHover);
            Selected(x => x.OfType<ListBoxItem>().Class(":selected").Class(":pressed"), softHover);
            // elenco dei messaggi: Riduci spaziatura e visualizzazione Singola (righe a colonne) più fitte
            void ItemPadding(Func<Selector?, Selector> list, Thickness padding) =>
                styles.Add(new Style(x => list(x).Descendant().OfType<ListBoxItem>()) { Setters = { new Setter(ListBoxItem.PaddingProperty, padding) } });
            ItemPadding(x => x.OfType<ListBox>().Class("tight"), new Thickness(12, 4, 12, 5));
            ItemPadding(x => x.OfType<ListBox>().Class("single"), new Thickness(12, 4, 12, 4));
            ItemPadding(x => x.OfType<ListBox>().Class("single").Class("tight"), new Thickness(12, 1, 12, 1));
            // pulsanti piatti spenti: solo il testo più chiaro, senza il fondo grigio
            styles.Add(new Style(x => x.OfType<Button>().Class("flat").Class(":disabled").Template().OfType<Avalonia.Controls.Presenters.ContentPresenter>().Name("PART_ContentPresenter"))
            {
                Setters = { new Setter(Avalonia.Controls.Presenters.ContentPresenter.BackgroundProperty, Brushes.Transparent) },
            });
            styles.Add(new Style(x => x.OfType<Button>().Class("tab"))
            {
                Setters =
                {
                    new Setter(Button.BackgroundProperty, Brushes.Transparent),
                    new Setter(Button.BorderThicknessProperty, new Thickness(0, 0, 0, 2)),
                    new Setter(Button.BorderBrushProperty, Brushes.Transparent),
                    new Setter(Button.PaddingProperty, new Thickness(8, 4)),
                    new Setter(Button.CornerRadiusProperty, new CornerRadius(0)),
                },
            });
            styles.Add(new Style(x => x.OfType<Button>().Class("tab").Class("selected"))
            {
                Setters =
                {
                    new Setter(Button.BorderBrushProperty, new SolidColorBrush(AppInfo.Accent)),
                    new Setter(Button.FontWeightProperty, FontWeight.SemiBold),
                },
            });
        }

        internal static Button FlatButton(string glyph, string? text, Action? click, bool dropDown = false, string? tip = null)
        {
            var b = new Button { Content = Icons.Label(glyph, text, dropDown), Classes = { "flat" }, VerticalAlignment = VerticalAlignment.Center };
            if (click != null) b.Click += (_, _) => click();
            if (tip != null) ToolTip.SetTip(b, tip);
            return b;
        }

        // ---- Disposizione dei riquadri --------------------------------------------------------------------

        private static double Clamp(double v, double min, double max) => double.IsNaN(v) || v <= 0 ? min : Math.Clamp(v, min, max);

        private void SavePaneWidths()
        {
            var cols = _workspace.ColumnDefinitions;
            if (App.Settings.FolderPaneVisible && cols.Count > 0 && cols[0].ActualWidth > 0) App.Settings.FolderPaneWidth = cols[0].ActualWidth;
            if (App.Settings.ReadingPane == "Right" && cols.Count >= 5 && cols[2].ActualWidth > 0) App.Settings.ListPaneWidth = cols[2].ActualWidth;
            if (_todoCard?.Parent == _workspace && cols.Count > 0 && cols[^1].ActualWidth > 0) App.Settings.ToDoBarWidth = cols[^1].ActualWidth;
        }

        /// <summary>Dispone cartelle, elenco e lettura secondo Visualizza (lettura a destra, sotto o spenta).</summary>
        private void ApplyLayout()
        {
            if (_workspace.Children.Count > 0) SavePaneWidths();
            foreach (var card in new Control?[] { _folderCard, _listCard, _readCard, _todoCard })
                if (card?.Parent is Panel p) p.Children.Remove(card);
            _workspace.Children.Clear();
            var s = App.Settings;
            double folderWidth = s.FolderPaneVisible ? Clamp(s.FolderPaneWidth, 180, 420) : 0;
            _showFolders.IsVisible = !s.FolderPaneVisible;

            GridSplitter Splitter(GridResizeDirection d) => new() { ResizeDirection = d, Background = Brushes.Transparent };
            void Put(Control c, Grid g, int col, int row = 0) { Grid.SetColumn(c, col); Grid.SetRow(c, row); g.Children.Add(c); }
            string gap = s.FolderPaneVisible ? "6" : "0";

            switch (s.ReadingPane)
            {
                case "Bottom":
                {
                    _workspace.ColumnDefinitions = new ColumnDefinitions($"{folderWidth},{gap},*");
                    var right = new Grid { RowDefinitions = new RowDefinitions("2*,6,3*") };
                    Put(_listCard, right, 0, 0);
                    Put(Splitter(GridResizeDirection.Rows), right, 0, 1);
                    Put(_readCard, right, 0, 2);
                    Put(right, _workspace, 2);
                    break;
                }
                case "Off":
                    _workspace.ColumnDefinitions = new ColumnDefinitions($"{folderWidth},{gap},*");
                    Put(_listCard, _workspace, 2);
                    break;
                default:
                    _workspace.ColumnDefinitions = new ColumnDefinitions($"{folderWidth},{gap},{Clamp(s.ListPaneWidth, 300, 700)},6,*");
                    _workspace.ColumnDefinitions[2].MinWidth = 280;
                    _workspace.ColumnDefinitions[4].MinWidth = 320;
                    Put(_listCard, _workspace, 2);
                    Put(Splitter(GridResizeDirection.Columns), _workspace, 3);
                    Put(_readCard, _workspace, 4);
                    break;
            }
            if (s.FolderPaneVisible)
            {
                _workspace.ColumnDefinitions[0].MinWidth = 160;
                Put(_folderCard, _workspace, 0);
                Put(Splitter(GridResizeDirection.Columns), _workspace, 1);
            }
            // Barra Da fare: a destra di tutto
            if (s.ToDoBar)
            {
                var defs = _workspace.ColumnDefinitions;
                defs.Add(new ColumnDefinition(6, GridUnitType.Pixel));
                defs.Add(new ColumnDefinition(Clamp(s.ToDoBarWidth, 200, 480), GridUnitType.Pixel) { MinWidth = 200 });
                Put(Splitter(GridResizeDirection.Columns), _workspace, defs.Count - 2);
                Put(ToDoCard(), _workspace, defs.Count - 1);
            }
        }

        private Border BuildWelcome()
        {
            var panel = new StackPanel { Spacing = 12, MaxWidth = 520, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            panel.Children.Add(new LogoMark { Width = 64, Height = 64, HorizontalAlignment = HorizontalAlignment.Center });
            panel.Children.Add(new UiTextBlock { Text = T("welcome.title"), Classes = { "title" }, TextAlignment = TextAlignment.Center });
            panel.Children.Add(new UiTextBlock { Text = T("welcome.body"), Classes = { "muted" }, TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center });
            var add = new Button { Content = T("welcome.add"), Classes = { "accent" }, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 8, 0, 0) };
            add.Click += async (_, _) => await AddAccount();
            panel.Children.Add(add);
            // il calendario sul computer si usa anche senza account
            var calendar = new Button { Content = T("welcome.calendar"), Classes = { "flat" }, HorizontalAlignment = HorizontalAlignment.Center };
            calendar.Click += (_, _) => ShowModule(true);
            panel.Children.Add(calendar);
            return new Border { Child = panel, Margin = new Thickness(16) };
        }

        private Control BuildStatusBar()
        {
            var bar = new DockPanel { Margin = new Thickness(14, 4, 14, 6) };
            var right = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10 };
            right.Children.Add(_offlineBadge);
            right.Children.Add(_meteredBadge);
            right.Children.Add(_status);
            right.Children.Add(_progress);
            DockPanel.SetDock(right, Dock.Right);
            bar.Children.Add(right);
            bar.Children.Add(_counts);
            return bar;
        }

        // ---- Aggiornamento del contenuto ------------------------------------------------------------------

        private void QueueRefresh()
        {
            if (_refreshQueued) return;
            _refreshQueued = true;
            Dispatcher.UIThread.Post(() =>
            {
                _refreshQueued = false;
                RefreshAll();
            }, DispatcherPriority.Background);
        }

        public void RefreshAll()
        {
            bool hasAccounts = _mail.Accounts.All.Any();
            _welcome.IsVisible = !hasAccounts && !InCalendar;
            _workspace.IsVisible = hasAccounts && !InCalendar;
            if (!hasAccounts)
            {
                _folders.ItemsSource = null;
                _source = null;
                return;
            }
            RebuildFolders();
            LoadMessages(keepSelection: true);
            RefreshToDo();
            UpdateTitle();
        }

        private void UpdateTitle()
        {
            int unread = _mail.Store.Counts(_mail.Store.FolderIdsOfKind(FolderKind.Inbox)).Unread;
            Title = unread > 0 ? $"DockPost ({unread})" : "DockPost";
        }

        // ---- Per i controlli automatici ------------------------------------------------------------------

        internal void SelectMessage(int index)
        {
            if (_messages.ItemsSource is not IList<ListEntry> items) return;
            int n = -1;
            for (int i = 0; i < items.Count; i++)
                if (items[i] is MessageEntry && ++n == index) { _messages.SelectedIndex = i; return; }
        }

        internal void Search(string text) { _search.Text = text; _searchDelay.Stop(); LoadMessages(false); }
        internal int MessageCount => (_messages.ItemsSource as IEnumerable<ListEntry>)?.Count(e => e is MessageEntry) ?? 0;
        internal IDataTemplate? MessageTemplate => _messages.ItemTemplate;
        internal string StatusText => _status.Text ?? "";
        internal InlineComposer? ComposerForChecks => _composer;
        internal void OpenFolderForChecks(FolderInfo f) => OpenSource(SourceOf(f));
        internal ListBox FoldersForChecks => _folders;
        internal string? SourceForChecks => _source?.Key;
        internal void RebuildFoldersForChecks() => RebuildFolders();
        internal void SelectForChecks(MessageRow row) => _messages.SelectedItem = EntriesForChecks.FirstOrDefault(e => e.Row.Id == row.Id);
        internal MessageRow? SelectedForChecks => _selected;
        internal ReadingPane ReadingForChecks => _reading;
        internal void OpenInWindowForChecks(MessageRow row) => OpenInWindow(row);
        internal void ShowTabForChecks(string tab) => ShowTab(tab);
        internal void ClickCurrentFolderForChecks() { if (_source != null) OpenSource(_source); }
        internal string SearchText => _search.Text ?? "";
        internal void ReplyForChecks(DraftKind kind) => Compose(One, kind);
    }
}
