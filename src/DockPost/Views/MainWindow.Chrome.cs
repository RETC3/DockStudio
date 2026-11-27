using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Styling;
using DockPost.Engine;
using DockStudio.Core.Localization;
using DockStudio.UI;
using static DockPost.Text;
using UiTextBlock = Avalonia.Controls.TextBlock;

namespace DockPost.Views
{
    /// <summary>Barra del titolo, menu (File, Home, Invia/Ricevi, Visualizza) e nastro dei comandi.</summary>
    public sealed partial class MainWindow
    {
        private readonly List<Control> _selectionButtons = new();
        private readonly List<Control> _accountButtons = new();
        private UiTextBlock? _readButtonLabel;
        private UiTextBlock? _flagButtonLabel;

        private Grid? _titleBar;

        private Control BuildTitleBar()
        {
            bool colored = !App.Settings.PlainTitleBar;
            var bar = _titleBar = new Grid
            {
                ColumnDefinitions = new ColumnDefinitions(App.Settings.SystemTitleBar ? "Auto,*,Auto,8" : "Auto,*,Auto,150"),
                Height = 44,
                Background = colored ? new SolidColorBrush(AppInfo.Accent) : Brushes.Transparent,
            };
            if (colored)
            {
                // sulla barra colorata testo e icone bianchi, linea della scheda bianca
                bar.Styles.Add(new Avalonia.Styling.Style(x => x.OfType<Button>().Class("tab"))
                { Setters = { new Avalonia.Styling.Setter(Button.ForegroundProperty, Brushes.White) } });
                bar.Styles.Add(new Avalonia.Styling.Style(x => x.OfType<Button>().Class("tab").Class("selected"))
                { Setters = { new Avalonia.Styling.Setter(Button.BorderBrushProperty, Brushes.White) } });
                bar.Styles.Add(new Avalonia.Styling.Style(x => x.OfType<Button>().Class("flat"))
                { Setters = { new Avalonia.Styling.Setter(Button.ForegroundProperty, Brushes.White) } });
            }
            // trascinando lo sfondo si sposta la finestra; doppio clic la ingrandisce
            bar.PointerPressed += (_, e) =>
            {
                if (e.Source != bar || !e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
                if (e.ClickCount == 2) WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
                else BeginMoveDrag(e);
            };

            var left = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4, Margin = new Thickness(12, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
            left.Children.Add(new LogoMark { Width = 22, Height = 22, Margin = new Thickness(0, 0, 10, 0) });
            foreach (var (key, label) in new[] { ("file", T("menu.file")), ("home", T("menu.home")), ("sendReceive", T("menu.sendReceive")), ("view", T("menu.view")) })
            {
                var tab = new Button { Content = label, Classes = { "tab" } };
                tab.Click += (_, _) =>
                {
                    if (key == "file") { ShowBackstage("info"); return; }
                    // con il nastro nascosto, un clic sulla scheda lo mostra (o lo nasconde se è già quella)
                    if (App.Settings.HideRibbon) _ribbonCard.IsVisible = !(_ribbonCard.IsVisible && _tab == key);
                    ShowTab(key);
                };
                _tabs[key] = tab;
                left.Children.Add(tab);
            }
            bar.Children.Add(left);

            // ricerca al centro, con l'ambito (cartella, cassetta, tutte)
            _searchScope.ItemsSource = new[] { T("search.scopeFolder"), T("search.scopeMailbox"), T("search.scopeAll") };
            _searchScope.SelectedIndex = 1;
            _searchScope.BorderThickness = new Thickness(0);
            _searchScope.Background = Brushes.Transparent;
            _searchScope.FontSize = 12;
            _searchScope.MinHeight = 0;
            _searchScope.Padding = new Thickness(6, 0, 4, 0);
            _searchScope.VerticalAlignment = VerticalAlignment.Center;
            _searchScope.VerticalContentAlignment = VerticalAlignment.Center;
            _searchScope.SelectionChanged += (_, _) => { if (!string.IsNullOrWhiteSpace(_search.Text)) LoadMessages(false); };
            _search.PlaceholderText = T("search.watermark");
            _search.BorderThickness = new Thickness(0);
            _search.Background = Brushes.Transparent;
            _search.VerticalContentAlignment = VerticalAlignment.Center;
            ToolTip.SetTip(_search, T("search.tip"));
            var searchRow = new DockPanel();
            var searchIcon = Icons.Glyph(Icons.Search, 14);
            searchIcon.Margin = new Thickness(10, 0, 4, 0);
            var scopeBorder = new Border { Child = _searchScope, BorderThickness = new Thickness(0, 0, 1, 0), Margin = new Thickness(0, 6) };
            scopeBorder.Bind(Border.BorderBrushProperty, scopeBorder.GetResourceObservable("DockLine"));
            DockPanel.SetDock(searchIcon, Dock.Left);
            DockPanel.SetDock(scopeBorder, Dock.Left);
            searchRow.Children.Add(searchIcon);
            searchRow.Children.Add(scopeBorder);
            searchRow.Children.Add(_search);
            var searchBox = new Border
            {
                Child = searchRow, CornerRadius = new CornerRadius(6), BorderThickness = new Thickness(1), Height = 32,
                MaxWidth = 640, Margin = new Thickness(16, 0), VerticalAlignment = VerticalAlignment.Center,
            };
            searchBox.Bind(Border.BackgroundProperty, searchBox.GetResourceObservable("DockSurface"));
            searchBox.Bind(Border.BorderBrushProperty, searchBox.GetResourceObservable("DockLine"));
            Grid.SetColumn(searchBox, 1);
            bar.Children.Add(searchBox);

            var icons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 2, VerticalAlignment = VerticalAlignment.Center };
            _update.Click += (_, _) => { if (_available != null) ShowUpdate(_available); };
            icons.Children.Add(_update);
            var sync = FlatButton(Icons.Sync, null, SyncNow, tip: T("action.syncTip"));
            var settings = FlatButton(Icons.Settings, null, () => ShowBackstage("options"), tip: T("menu.settings"));
            var theme = FlatButton(Icons.Theme, null, ToggleTheme, tip: T("menu.appearance"));
            _accountButtons.Add(sync);
            foreach (var b in new[] { sync, settings, theme }) icons.Children.Add(b);
            Grid.SetColumn(icons, 2);
            bar.Children.Add(icons);
            return bar;
        }

        internal void ShowBackstage(string page)
        {
            _backstageHost.Children.Clear();
            var backstage = new Backstage(this, page);
            backstage.Back += HideBackstage;
            _backstageHost.Children.Add(backstage);
            _backstageHost.IsVisible = true;
            _mainArea.IsVisible = false;
            _ribbonCard.IsVisible = false;
            foreach (var (k, b) in _tabs) b.Classes.Set("selected", k == "file");
        }

        internal void HideBackstage()
        {
            _backstageHost.Children.Clear();
            _backstageHost.IsVisible = false;
            _mainArea.IsVisible = true;
            _ribbonCard.IsVisible = !App.Settings.HideRibbon;
            ShowTab(_tab == "file" ? "home" : _tab);
            RefreshAll();
        }

        private void ToggleTheme()
        {
            var dark = ActualThemeVariant == Avalonia.Styling.ThemeVariant.Dark;
            var next = dark ? Appearance.Light : Appearance.Dark;
            App.Settings.Appearance = next.ToString();
            DockTheme.SetAppearance(Application.Current!, next);
            App.SettingsStore.Save(App.Settings);
            RefreshAll();
        }

        private void ShowTab(string key)
        {
            _tab = key;
            foreach (var (k, b) in _tabs) b.Classes.Set("selected", k == key && (!App.Settings.HideRibbon || _ribbonCard.IsVisible));
            _selectionButtons.Clear();
            _accountButtons.RemoveAll(c => c is Button { Tag: "ribbon" });
            _ribbon.Content = key switch
            {
                "sendReceive" => BuildSendReceiveRibbon(),
                "view" => BuildViewRibbon(),
                _ => BuildHomeRibbon(),
            };
            UpdateButtons();
        }

        private static Border Divider() => new() { Width = 1, Margin = new Thickness(6, 6), Background = new SolidColorBrush(Colors.Gray, 0.3) };

        private static Control Row(params Control[] items)
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 2 };
            foreach (var i in items) row.Children.Add(i);
            return new ScrollViewer { Content = row, HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Hidden, VerticalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled };
        }

        private Button Selection(Button b) { _selectionButtons.Add(b); return b; }

        private Button WithMenu(Button b, params (string Text, Action Action)[] items)
        {
            var menu = new MenuFlyout();
            foreach (var (text, action) in items)
            {
                if (text == "-") { menu.Items.Add(new Separator()); continue; }
                var item = new MenuItem { Header = text };
                item.Click += (_, _) => action();
                menu.Items.Add(item);
            }
            b.Flyout = menu;
            return b;
        }

        private Control BuildHomeRibbon()
        {
            var newMail = new Button
            {
                Content = Icons.Label(Icons.NewMail, T("action.new"), dropDown: false),
                Classes = { "accent" }, Padding = new Thickness(12, 5), VerticalAlignment = VerticalAlignment.Center, Tag = "ribbon",
            };
            newMail.Click += (_, _) => Compose(null, DraftKind.New);
            _accountButtons.Add(newMail);
            var newMenu = WithMenu(new Button { Content = Icons.Glyph(Icons.ChevronDown, 10), Classes = { "flat" }, Tag = "ribbon" },
                (T("action.new"), () => Compose(null, DraftKind.New)),
                (T("action.newWindow"), () => Compose(null, DraftKind.New, inWindow: true)),
                ("-", () => { }),
                (T("menu.addAccount"), async () => await AddAccount()));

            var delete = Selection(FlatButton(Icons.Delete, T("action.delete"), async () => await DeleteSelected(false), tip: T("action.deleteTip")));
            var deleteMenu = Selection(WithMenu(new Button { Content = Icons.Glyph(Icons.ChevronDown, 10), Classes = { "flat" } },
                (T("action.delete"), async () => await DeleteSelected(false)),
                (T("action.deleteForever"), async () => await DeleteSelected(true))));
            var archive = Selection(FlatButton(Icons.Archive, T("action.archive"), async () => await MoveSelectedTo(FolderKind.Archive)));
            var junk = Selection(WithMenu(FlatButton(Icons.Junk, T("action.junk"), null, dropDown: true),
                (T("action.junk"), async () => await MoveSelectedTo(FolderKind.Junk)),
                (T("action.notJunk"), async () => await MoveSelectedTo(FolderKind.Inbox))));
            var move = Selection(FlatButton(Icons.Move, T("action.moveTo"), null, dropDown: true));
            var moveMenu = new MenuFlyout();
            moveMenu.Opening += (_, _) => FillMoveMenu(moveMenu);
            move.Flyout = moveMenu;
            var reply = Selection(FlatButton(Icons.Reply, T("action.reply"), () => Compose(_selected, DraftKind.Reply)));
            var replyAll = Selection(FlatButton(Icons.ReplyAll, T("action.replyAll"), () => Compose(_selected, DraftKind.ReplyAll)));
            var forward = Selection(FlatButton(Icons.Forward, T("action.forward"), () => Compose(_selected, DraftKind.Forward)));
            var read = Selection(FlatButton(Icons.Read, T("action.markRead"), async () => { if (_selected is { } r) await _mail.SetFlagsAsync(r, !r.Seen, null); }));
            _readButtonLabel = (UiTextBlock)((StackPanel)read.Content!).Children[1];
            var readMenu = WithMenu(new Button { Content = Icons.Glyph(Icons.ChevronDown, 10), Classes = { "flat" }, Tag = "ribbon" },
                (T("action.markRead"), async () => { if (_selected is { } r) await _mail.SetFlagsAsync(r, true, null); }),
                (T("action.markUnread"), async () => { if (_selected is { } r) await _mail.SetFlagsAsync(r, false, null); }),
                ("-", () => { }),
                (T("action.markAllRead"), async () => { if (_source?.Folders is { } f) await _mail.MarkAllReadAsync(f); }));
            _accountButtons.Add(readMenu);
            var flag = Selection(FlatButton(Icons.Flag, T("action.flag"), async () => { if (_selected is { } r) await _mail.SetFlagsAsync(r, null, !r.Flagged); }));
            _flagButtonLabel = (UiTextBlock)((StackPanel)flag.Content!).Children[1];
            var filter = WithMenu(FlatButton(Icons.Filter, T("action.filter"), null, dropDown: true),
                (T("filter.all"), () => SetFilter(ListFilter.All)),
                (T("filter.unread"), () => SetFilter(ListFilter.Unread)),
                (T("filter.flagged"), () => SetFilter(ListFilter.Flagged)),
                (T("filter.attachments"), () => SetFilter(ListFilter.Attachments)));
            filter.Tag = "ribbon";
            _accountButtons.Add(filter);

            return Row(newMail, newMenu, Divider(), delete, deleteMenu, archive, junk, Divider(), move, Divider(),
                reply, replyAll, forward, Divider(), read, readMenu, flag, Divider(), filter);
        }

        private Control BuildSendReceiveRibbon()
        {
            var all = FlatButton(Icons.Sync, T("action.syncAll"), SyncNow);
            all.Tag = "ribbon";
            _accountButtons.Add(all);
            var every = WithMenu(FlatButton(Icons.Clock, F("action.every", EveryLabel()), null, dropDown: true),
                (T("every.never"), () => SetEvery(0)),
                (F("every.minutes", 5), () => SetEvery(5)),
                (F("every.minutes", 15), () => SetEvery(15)),
                (F("every.minutes", 30), () => SetEvery(30)));
            var add = FlatButton(Icons.Add, T("menu.addAccount"), async () => await AddAccount());
            return Row(all, every, Divider(), add);
        }

        private static string EveryLabel() =>
            App.Settings.CheckEveryMinutes <= 0 ? T("every.never") : F("every.minutes", App.Settings.CheckEveryMinutes);

        private void SetEvery(int minutes)
        {
            App.Settings.CheckEveryMinutes = minutes;
            App.SettingsStore.Save(App.Settings);
            RestartAutoSync();
            ShowTab("sendReceive");
        }

        private Control BuildViewRibbon()
        {
            var reading = WithMenu(FlatButton(Icons.OpenWindow, T("view.readingPane"), null, dropDown: true),
                (T("view.right"), () => SetReadingPane("Right")),
                (T("view.bottom"), () => SetReadingPane("Bottom")),
                (T("view.off"), () => SetReadingPane("Off")));
            var folders = FlatButton(Icons.Folder, App.Settings.FolderPaneVisible ? T("view.hideFolders") : T("view.showFolders"), ToggleFolderPane);
            var group = FlatButton(Icons.Calendar, App.Settings.GroupByDate ? T("view.ungroup") : T("view.group"), () =>
            {
                App.Settings.GroupByDate = !App.Settings.GroupByDate;
                App.SettingsStore.Save(App.Settings);
                LoadMessages(true);
                ShowTab("view");
            });
            var sort = WithMenu(FlatButton(Icons.Filter, T("view.sort"), null, dropDown: true),
                (T("sort.date"), () => SetSort(MessageSort.Date)),
                (T("sort.sender"), () => SetSort(MessageSort.Sender)),
                (T("sort.subject"), () => SetSort(MessageSort.Subject)),
                (T("sort.size"), () => SetSort(MessageSort.Size)));
            var appearance = WithMenu(FlatButton(Icons.Theme, T("menu.appearance"), null, dropDown: true),
                Enum.GetValues<Appearance>().Select(a => (T("appearance." + a.ToString().ToLowerInvariant()), (Action)(() =>
                {
                    App.Settings.Appearance = a.ToString();
                    DockTheme.SetAppearance(Application.Current!, a);
                    App.SettingsStore.Save(App.Settings);
                    RefreshAll();
                }))).ToArray());
            return Row(reading, folders, Divider(), group, sort, Divider(), appearance);
        }

        private void SetReadingPane(string where)
        {
            App.Settings.ReadingPane = where;
            App.SettingsStore.Save(App.Settings);
            ApplyLayout();
        }

        private void ToggleFolderPane()
        {
            App.Settings.FolderPaneVisible = !App.Settings.FolderPaneVisible;
            App.SettingsStore.Save(App.Settings);
            ApplyLayout();
            if (_tab == "view") ShowTab("view");
        }

        private MenuFlyout BuildFileMenu()
        {
            var flyout = new MenuFlyout();
            void Add(string text, Action action)
            {
                var item = new MenuItem { Header = text };
                item.Click += (_, _) => action();
                flyout.Items.Add(item);
            }
            Add(T("menu.addAccount"), async () => await AddAccount());
            var remove = new MenuItem { Header = T("menu.removeAccount") };
            foreach (var a in _mail.Accounts.Items)
            {
                var item = new MenuItem { Header = a.Title };
                item.Click += async (_, _) => await RemoveAccount(a);
                remove.Items.Add(item);
            }
            remove.IsEnabled = remove.Items.Count > 0;
            flyout.Items.Add(remove);
            flyout.Items.Add(new Separator());
            Add(T("menu.privacy"), async () => await AskPrivacy());
            Add(T("menu.checkUpdates"), () => { _ = CheckForUpdates(manual: true); });
            Add(F("menu.about", "DockPost"), ShowAbout);
            flyout.Items.Add(new Separator());
            Add(T("menu.exit"), Close);
            return flyout;
        }

        private void UpdateButtons()
        {
            bool one = _selected != null;
            foreach (var b in _selectionButtons) b.IsEnabled = one;
            foreach (var b in _accountButtons) b.IsEnabled = _mail.Accounts.Items.Count > 0;
            if (_readButtonLabel != null) _readButtonLabel.Text = _selected is { Seen: true } ? T("action.markUnread") : T("action.markRead");
            if (_flagButtonLabel != null) _flagButtonLabel.Text = _selected is { Flagged: true } ? T("action.unflag") : T("action.flag");
        }
    }
}
