using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using DockPost.Engine;
using static DockPost.Text;
using UiTextBlock = Avalonia.Controls.TextBlock;

namespace DockPost.Views
{
    /// <summary>
    /// Scheda Visualizza a gruppi, come nei programmi di posta classici: Visualizzazione corrente, Messaggi
    /// (conversazioni), Disposizione (anteprima, ordine, colonne, gruppi), Layout (riquadri e Barra Da fare), Finestra.
    /// </summary>
    public sealed partial class MainWindow
    {
        /// <summary>Le colonne della visualizzazione Singola, nell'ordine in cui le propone Aggiungi colonne.</summary>
        internal static readonly string[] AllColumns = { "Attachment", "Flag", "From", "To", "Subject", "Date", "Size", "Categories", "Folder" };

        /// <summary>Le disposizioni: le prime otto sono le tessere della raccolta, tutte nella tendina.</summary>
        private static readonly (MessageSort Sort, string Key, string Glyph)[] Arrangements =
        {
            (MessageSort.Date, "arrange.date", Icons.Calendar),
            (MessageSort.Sender, "arrange.sender", Icons.Contact),
            (MessageSort.To, "arrange.to", Icons.People),
            (MessageSort.Categories, "arrange.categories", Icons.Category),
            (MessageSort.Flag, "arrange.flag", Icons.Flag),
            (MessageSort.FlagStart, "arrange.flagStart", Icons.FlagStart),
            (MessageSort.FlagDue, "arrange.flagDue", Icons.Clock),
            (MessageSort.Size, "arrange.size", Icons.Size),
            (MessageSort.Subject, "arrange.subject", Icons.Subject),
            (MessageSort.Attachments, "arrange.attachments", Icons.Attach),
        };

        /// <summary>Quanto è stretto il nastro Visualizza: 0 = largo, 1 = Visualizzazione corrente e Finestra in colonna,
        /// 2 = riquadri del Layout in colonna, 3 = testi brevi (gli interi nel suggerimento), 4 = raccolta con due
        /// tessere per riga, 5 = raccolta in un menu.</summary>
        private int _viewLevel;
        private readonly double[] _viewWidths = new double[6];

        private bool SingleView => App.Settings.ListView == "Single";

        private Control BuildViewRibbon()
        {
            var s = App.Settings;
            int level = _viewLevel;
            bool brief = level >= 3;
            Button Cmd(string glyph, string key, Action? click, bool dropDown = false, double width = 84, bool small = false) =>
                small ? Small(glyph, T(key), click, dropDown) : Big(glyph, T(key), click, dropDown, labelWidth: width);
            // testo breve nel nastro stretto; quello intero resta nel suggerimento e per l'accessibilità
            Button Brief(Button b, string key) => brief ? Short(b, T(key)) : b;

            // Visualizzazione corrente
            var change = Big(Icons.ChangeView, T("view.change"), null, dropDown: true, labelWidth: 100);
            change.Flyout = Menu(m =>
            {
                m.Items.Add(Radio(T("view.compact"), !SingleView, () => SetListView("Compact")));
                m.Items.Add(Radio(T("view.single"), SingleView, () => SetListView("Single")));
            });
            var settings = Brief(Cmd(Icons.Settings, brief ? "view.settingsShort" : "view.settings", async () => await ShowViewSettings(), width: 96, small: level >= 1), "view.settings");
            var reset = Brief(Cmd(Icons.ResetView, brief ? "view.resetShort" : "view.reset", ResetView, width: 150, small: level >= 1), "view.reset");

            // Messaggi
            var conversations = new CheckBox
            {
                Content = new UiTextBlock { Text = T(brief ? "view.conversationsShort" : "view.conversations"), FontSize = 12 },
                IsChecked = s.Conversations, Padding = new Thickness(6, 0), MinHeight = 22, Margin = new Thickness(4, 0, 0, 0),
            };
            Avalonia.Automation.AutomationProperties.SetName(conversations, T("view.conversations"));
            conversations.IsCheckedChanged += (_, _) => SetConversations(conversations.IsChecked == true);
            if (brief) ToolTip.SetTip(conversations, T("view.conversations"));
            var conversationSettings = Brief(Small(Icons.Conversation, T(brief ? "view.settingsShort" : "view.conversationSettings"), null, dropDown: true), "view.conversationSettings");
            conversationSettings.Flyout = Menu(FillConversationMenu);
            // come nei programmi classici: senza conversazioni le loro impostazioni non servono
            conversationSettings.IsEnabled = s.Conversations;

            // Posta in arrivo evidenziata
            var focused = Toggled(Brief(Big(Icons.Focused, T(brief ? "view.focusedShort" : "view.focused"), ToggleFocusedInbox, labelWidth: 112), "view.focused"), s.FocusedInbox);

            // Disposizione
            var preview = Big(Icons.Preview, T("view.preview"), null, dropDown: true);
            preview.Flyout = Menu(m =>
            {
                m.Items.Add(Radio(T("view.previewOff"), s.PreviewLines == 0, () => SetPreviewLines(0)));
                for (int n = 1; n <= 3; n++)
                {
                    int lines = n;
                    m.Items.Add(Radio(F(n == 1 ? "view.previewLine" : "view.previewLines", n), s.PreviewLines == n, () => SetPreviewLines(lines)));
                }
            });
            Control gallery;
            if (level >= 5)
            {
                var arrange = Big(Icons.Sort, T("view.arrangement"), null, dropDown: true);
                arrange.Flyout = Menu(FillArrangementMenu);
                gallery = arrange;
            }
            else gallery = ArrangementGallery(level >= 4 ? 2 : 4);
            var reverse = Small(Icons.Sort, T("view.reverse"), ReverseSort);
            var columns = Small(Icons.Columns, T("view.addColumns"), async () => await ShowColumns());
            var expand = Small(Icons.ExpandCollapse, T("view.expandCollapse"), null, dropDown: true);
            expand.Flyout = Menu(FillExpandMenu);

            // Layout
            var spacing = Toggled(Big(Icons.Spacing, T("view.spacing"), ToggleSpacing), s.CompactSpacing);
            bool smallPanes = level >= 2;
            var folderPane = Cmd(Icons.Folder, "view.folderPane", null, dropDown: true, width: 88, small: smallPanes);
            folderPane.Flyout = Menu(m =>
            {
                m.Items.Add(Radio(T("view.normal"), App.Settings.FolderPaneVisible, () => SetFolderPane(true)));
                m.Items.Add(Radio(T("view.off"), !App.Settings.FolderPaneVisible, () => SetFolderPane(false)));
            });
            var readingPane = Cmd(Icons.ReadingPane, "view.readingPane", null, dropDown: true, width: 76, small: smallPanes);
            readingPane.Flyout = Menu(m =>
            {
                foreach (var (where, key) in new[] { ("Right", "view.right"), ("Bottom", "view.bottom"), ("Off", "view.off") })
                    m.Items.Add(Radio(T(key), App.Settings.ReadingPane == where, () => SetReadingPane(where)));
            });
            var todo = Cmd(Icons.ToDo, "view.todoBar", null, dropDown: true, width: 72, small: smallPanes);
            todo.Flyout = Menu(m =>
            {
                m.Items.Add(Radio(T("view.todoTasks"), App.Settings.ToDoBar, () => SetToDoBar(true)));
                m.Items.Add(Radio(T("view.off"), !App.Settings.ToDoBar, () => SetToDoBar(false)));
            });

            // Finestra
            bool smallWindow = level >= 1;
            var reminders = Cmd(Icons.Reminder, "view.reminders", () => ShowReminders(automatic: false), width: 76, small: smallWindow);
            var openWindow = Single(Cmd(Icons.OpenWindow, "view.openWindow", () => { if (One is { } r) OpenInWindow(r); }, width: 96, small: smallWindow));
            var closeAll = Cmd(Icons.CloseAll, "view.closeAll", CloseAllItems, width: 80, small: smallWindow);

            var groups = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 2 };
            foreach (var c in new[]
            {
                level >= 1 ? Group(T("view.groupCurrent"), change, Stack(settings, reset)) : Group(T("view.groupCurrent"), change, settings, reset), Divider(),
                Group(T("view.groupMessages"), Stack(conversations, conversationSettings)), Divider(),
                Group(T(brief ? "view.groupFocusedShort" : "view.groupFocused"), focused), Divider(),
                Group(T("view.groupArrangement"), preview, gallery, Stack(reverse, columns, expand)), Divider(),
                smallPanes ? Group(T("view.groupLayout"), spacing, Stack(folderPane, readingPane, todo)) : Group(T("view.groupLayout"), spacing, folderPane, readingPane, todo), Divider(),
                smallWindow ? Group(T("view.groupWindow"), Stack(reminders, openWindow, closeAll)) : Group(T("view.groupWindow"), reminders, openWindow, closeAll),
            })
                groups.Children.Add(c);
            return AdaptiveRibbon(groups, "view", () => _viewLevel, l => _viewLevel = l, _viewWidths);
        }

        private static Button Short(Button b, string full)
        {
            ToolTip.SetTip(b, full);
            Avalonia.Automation.AutomationProperties.SetName(b, full);
            return b;
        }

        /// <summary>Un pulsante che resta acceso (sfondo colorato, ✓ per l'accessibilità) quando la sua scelta è attiva.</summary>
        private static Button Toggled(Button b, bool on)
        {
            if (!on) return b;
            b.Background = new SolidColorBrush(AppInfo.Accent, 0.22);
            Avalonia.Automation.AutomationProperties.SetName(b, Avalonia.Automation.AutomationProperties.GetName(b) + " ✓");
            return b;
        }

        /// <summary>Raccolta della Disposizione: le tessere su due righe (quattro o due per riga), le altre nella tendina.</summary>
        private Control ArrangementGallery(int perRow)
        {
            var tiles = new Grid { RowDefinitions = new RowDefinitions("Auto,Auto") };
            for (int i = 0; i < perRow; i++) tiles.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Auto));
            int count = perRow * 2;
            for (int i = 0; i < count; i++)
            {
                var (sort, key, glyph) = Arrangements[i];
                // le tessere dei contrassegni hanno un testo breve; quello intero è nel suggerimento e per l'accessibilità
                var tile = Short(Small(glyph, T(TileKey(key)), () => SetSort(sort, keepDirection: true)), T(key));
                tile.MinWidth = 70;
                tile.MaxWidth = 150;
                tile.HorizontalAlignment = HorizontalAlignment.Stretch;
                if (((StackPanel)tile.Content!).Children[1] is UiTextBlock text) text.TextTrimming = TextTrimming.CharacterEllipsis;
                if (CurrentSort == sort) tile.Background = new SolidColorBrush(AppInfo.Accent, 0.22);
                Grid.SetColumn(tile, i % perRow);
                Grid.SetRow(tile, i / perRow);
                tiles.Children.Add(tile);
            }
            var more = new Button
            {
                Content = Icons.Glyph(Icons.ChevronDown, 9), Classes = { "flat" }, Padding = new Thickness(3, 2), VerticalAlignment = VerticalAlignment.Stretch,
                Flyout = Menu(FillArrangementMenu),
            };
            Avalonia.Automation.AutomationProperties.SetName(more, T("view.arrangement"));
            ToolTip.SetTip(more, T("view.arrangement"));
            var row = new DockPanel();
            DockPanel.SetDock(more, Dock.Right);
            row.Children.Add(more);
            row.Children.Add(tiles);
            return new Border
            {
                Child = row, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(4), Margin = new Thickness(4, 2, 4, 6),
                BorderBrush = new SolidColorBrush(Colors.Gray, 0.35), VerticalAlignment = VerticalAlignment.Top,
            };
        }

        private static string TileKey(string key) => key is "arrange.flagStart" or "arrange.flagDue" ? key + "Tile" : key;

        private void FillArrangementMenu(MenuFlyout m)
        {
            foreach (var (sort, key, glyph) in Arrangements)
                m.Items.Add(Radio(T(key), CurrentSort == sort, () => SetSort(sort, keepDirection: true)));
            m.Items.Add(new Separator());
            var groups = new MenuItem { Header = T("view.showGroups"), ToggleType = MenuItemToggleType.CheckBox, IsChecked = App.Settings.GroupByDate };
            groups.Click += (_, _) => SetGroupByDate(!App.Settings.GroupByDate);
            m.Items.Add(groups);
            m.Items.Add(Item(T("view.reverse"), ReverseSort, icon: Icons.Glyph(Icons.Sort, 13)));
        }

        private void FillConversationMenu(MenuFlyout m)
        {
            var other = new MenuItem { Header = T("view.convOtherFolders"), ToggleType = MenuItemToggleType.CheckBox, IsChecked = App.Settings.ConversationOtherFolders };
            other.Click += (_, _) => SaveView(() => App.Settings.ConversationOtherFolders = !App.Settings.ConversationOtherFolders);
            var auto = new MenuItem { Header = T("view.convAutoExpand"), ToggleType = MenuItemToggleType.CheckBox, IsChecked = App.Settings.ConversationAutoExpand };
            auto.Click += (_, _) => SaveView(() => App.Settings.ConversationAutoExpand = !App.Settings.ConversationAutoExpand);
            m.Items.Add(other);
            m.Items.Add(auto);
            m.Items.Add(new Separator());
            m.Items.Add(Item(T("view.expandConversations"), () => SetAllThreads(expand: true), App.Settings.Conversations));
            m.Items.Add(Item(T("view.collapseConversations"), () => SetAllThreads(expand: false), App.Settings.Conversations));
        }

        private void FillExpandMenu(MenuFlyout m)
        {
            bool grouped = GroupsShown;
            string? current = _selected is { } row && grouped ? DateGroupKey(row.Date) : null;
            m.Items.Add(Item(T("view.collapseGroup"), () => { _collapsedGroups.Add(current!); LoadMessages(true); }, current != null && !_collapsedGroups.Contains(current)));
            m.Items.Add(Item(T("view.expandGroup"), () => { _collapsedGroups.Remove(current!); LoadMessages(true); }, current != null && _collapsedGroups.Contains(current)));
            m.Items.Add(new Separator());
            m.Items.Add(Item(T("view.collapseAll"), () => { foreach (var k in _groupKeys) _collapsedGroups.Add(k); LoadMessages(true); }, grouped));
            m.Items.Add(Item(T("view.expandAll"), () => { _collapsedGroups.Clear(); LoadMessages(true); }, grouped));
            if (App.Settings.Conversations)
            {
                m.Items.Add(new Separator());
                m.Items.Add(Item(T("view.expandConversations"), () => SetAllThreads(expand: true)));
                m.Items.Add(Item(T("view.collapseConversations"), () => SetAllThreads(expand: false)));
            }
        }

        // ---- Azioni ---------------------------------------------------------------------------------------

        /// <summary>Cambia un'impostazione di Visualizza, la salva, ricarica l'elenco e la scheda.</summary>
        private void SaveView(Action change)
        {
            change();
            App.SettingsStore.Save(App.Settings);
            UpdateListHeader();
            LoadMessages(keepSelection: true);
            if (_tab == "view") ShowTab("view");
        }

        private void SetListView(string view) => SaveView(() => App.Settings.ListView = view);
        private void SetPreviewLines(int lines) => SaveView(() => App.Settings.PreviewLines = Math.Clamp(lines, 0, 3));
        private void SetGroupByDate(bool on) => SaveView(() => App.Settings.GroupByDate = on);

        private void ToggleFocusedInbox()
        {
            _showingOther = false;
            SaveView(() => App.Settings.FocusedInbox = !App.Settings.FocusedInbox);
        }
        private void ToggleSpacing() => SaveView(() => App.Settings.CompactSpacing = !App.Settings.CompactSpacing);

        private void SetConversations(bool on)
        {
            if (App.Settings.Conversations == on) return;
            _expandedThreads.Clear();
            SaveView(() => App.Settings.Conversations = on);
        }

        private void SetAllThreads(bool expand)
        {
            _expandedThreads.Clear();
            if (expand) foreach (var k in _threadKeys) _expandedThreads.Add(k);
            LoadMessages(keepSelection: true);
        }

        private void ReverseSort() => SaveView(() => App.Settings.SortDescending = !App.Settings.SortDescending);

        private void SetFolderPane(bool visible)
        {
            if (App.Settings.FolderPaneVisible != visible) ToggleFolderPane();
        }

        private void SetToDoBar(bool on)
        {
            App.Settings.ToDoBar = on;
            App.SettingsStore.Save(App.Settings);
            ApplyLayout();
            RefreshToDo();
        }

        /// <summary>Ripristina visualizzazione corrente: schede, ordine per data, gruppi, una riga di anteprima.</summary>
        private void ResetView()
        {
            _filter = ListFilter.All;
            _collapsedGroups.Clear();
            _expandedThreads.Clear();
            SaveView(() =>
            {
                var s = App.Settings;
                s.ListView = "Compact";
                s.ListColumns = new List<string>(Settings.DefaultColumns);
                s.PreviewLines = 1;
                s.CompactSpacing = false;
                s.Conversations = false;
                s.GroupByDate = true;
                s.Sort = MessageSort.Date.ToString();
                s.SortDescending = true;
            });
            _status.Text = T("view.resetDone");
        }

        private async System.Threading.Tasks.Task ShowViewSettings()
        {
            var window = new ViewSettingsWindow(_filter);
            if (!await window.ShowDialog<bool>(this)) return;
            _filter = window.Filter;
            _expandedThreads.Clear();
            SaveView(window.Apply);
        }

        private async System.Threading.Tasks.Task ShowColumns()
        {
            var window = new ColumnsWindow(App.Settings.ListColumns);
            if (!await window.ShowDialog<bool>(this)) return;
            SaveView(() =>
            {
                App.Settings.ListColumns = window.Columns;
                // le colonne si vedono nella visualizzazione Singola
                App.Settings.ListView = "Single";
            });
        }

        /// <summary>Chiudi tutti gli elementi: i messaggi aperti nelle loro finestre e le altre finestre di DockPost.</summary>
        private void CloseAllItems()
        {
            var windows = OwnedWindows.ToList();
            foreach (var w in windows) w.Close();
            _status.Text = F("view.closedAll", windows.Count);
        }

        // ---- Per i controlli automatici ----------------------------------------------------------------------

        /// <summary>Rimette elenco, riquadri e scheda secondo le impostazioni di Visualizza (cambiate da fuori).</summary>
        internal void ApplyViewForChecks()
        {
            UpdateListHeader();
            ApplyLayout();
            LoadMessages(keepSelection: true);
            RefreshToDo();
            ShowTab(_tab);
        }

        internal void ExpandAllForChecks() => SetAllThreads(expand: true);
        internal int ViewLevelForChecks => _viewLevel;
        internal void SelectFirstForChecks() => _messages.SelectedItem = EntriesForChecks.FirstOrDefault();
        internal bool OtherTabForChecks => _showingOther;

        internal bool ColumnHeaderVisible => _columnHeader.IsVisible;
        internal IReadOnlyList<MessageEntry> EntriesForChecks => (_messages.ItemsSource as IEnumerable<ListEntry>)?.OfType<MessageEntry>().ToList() ?? new List<MessageEntry>();

        // ---- Barra Da fare --------------------------------------------------------------------------------

        private readonly StackPanel _todoList = new() { Spacing = 1 };
        private readonly UiTextBlock _todoCount = new() { Classes = { "muted" }, FontSize = 12, VerticalAlignment = VerticalAlignment.Center };
        private Border? _todoCard;

        private Border ToDoCard()
        {
            if (_todoCard != null) return _todoCard;
            var title = new UiTextBlock { Text = T("todo.title"), FontSize = 16, FontWeight = FontWeight.SemiBold };
            var close = new Button { Content = Icons.Glyph(Icons.Close, 10), Classes = { "flat" }, Padding = new Thickness(6, 4) };
            ToolTip.SetTip(close, T("todo.hide"));
            Avalonia.Automation.AutomationProperties.SetName(close, T("todo.hide"));
            close.Click += (_, _) => SetToDoBar(false);
            var header = new DockPanel { Margin = new Thickness(12, 10, 6, 6) };
            DockPanel.SetDock(close, Dock.Right);
            header.Children.Add(close);
            header.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { title, _todoCount } });
            var panel = new DockPanel();
            DockPanel.SetDock(header, Dock.Top);
            panel.Children.Add(header);
            panel.Children.Add(new ScrollViewer { Content = _todoList, Padding = new Thickness(6, 0, 6, 8) });
            return _todoCard = new Border { Classes = { "card" }, Padding = new Thickness(0), ClipToBounds = true, Child = panel };
        }

        /// <summary>Gruppo della Barra Da fare per una scadenza: scaduti, oggi, domani, questa settimana, la prossima, più avanti, senza data.</summary>
        public static string ToDoBucket(DateTimeOffset? due, DateTime? today = null)
        {
            if (due is not { } d) return "noDate";
            var day = d.ToLocalTime().Date;
            var now = (today ?? DateTime.Now).Date;
            if (day < now) return "overdue";
            if (day == now) return "today";
            if (day == now.AddDays(1)) return "tomorrow";
            var endOfWeek = now.AddDays(6 - ((int)now.DayOfWeek + 6) % 7); // domenica
            if (day <= endOfWeek) return "thisWeek";
            if (day <= endOfWeek.AddDays(7)) return "nextWeek";
            return "later";
        }

        private static readonly string[] ToDoBuckets = { "overdue", "today", "tomorrow", "thisWeek", "nextWeek", "later", "noDate" };

        internal int ToDoCountForChecks => _todoList.Children.OfType<Button>().Count();

        private void RefreshToDo()
        {
            if (!App.Settings.ToDoBar || _todoCard == null) return;
            _todoList.Children.Clear();
            var rows = _mail.Store.ToDo();
            _todoCount.Text = rows.Count.ToString(DockStudio.Core.Localization.Languages.Culture);
            if (rows.Count == 0)
            {
                _todoList.Children.Add(new UiTextBlock { Text = T("todo.empty"), Classes = { "muted" }, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(8, 4) });
                return;
            }
            var red = new SolidColorBrush(Color.Parse("#C42B1C"));
            foreach (var group in rows.GroupBy(r => ToDoBucket(r.Due)).OrderBy(g => Array.IndexOf(ToDoBuckets, g.Key)))
            {
                var label = new UiTextBlock { Text = T("todo." + group.Key), FontWeight = FontWeight.SemiBold, FontSize = 12, Margin = new Thickness(8, 8, 0, 2) };
                if (group.Key == "overdue") label.Foreground = red;
                _todoList.Children.Add(label);
                foreach (var row in group.OrderBy(r => r.Due ?? DateTimeOffset.MaxValue).ThenByDescending(r => r.Date))
                    _todoList.Children.Add(ToDoItem(row, group.Key == "overdue" ? red : null));
            }
        }

        private Button ToDoItem(MessageRow row, IBrush? dueBrush)
        {
            var done = new Button { Content = Icons.Glyph(Icons.CheckMark, 11), Classes = { "flat" }, Padding = new Thickness(5), VerticalAlignment = VerticalAlignment.Top };
            ToolTip.SetTip(done, T("followUp.complete"));
            Avalonia.Automation.AutomationProperties.SetName(done, T("followUp.complete"));
            done.Click += async (_, e) =>
            {
                e.Handled = true;
                await Run(() => _mail.SetFollowUpAsync(row, FollowUp.Complete));
            };
            var subject = new UiTextBlock
            {
                Text = string.IsNullOrWhiteSpace(row.Subject) ? T("message.noSubject") : row.Subject,
                FontWeight = FontWeight.SemiBold, FontSize = 12, TextTrimming = TextTrimming.CharacterEllipsis,
            };
            var detail = new UiTextBlock
            {
                Text = row.Due is { } due ? row.Sender + " · " + F("list.due", FormatDay(due.DateTime)) : row.Sender,
                FontSize = 11, Classes = { "muted" }, TextTrimming = TextTrimming.CharacterEllipsis,
            };
            if (dueBrush != null) { detail.Classes.Remove("muted"); detail.Foreground = dueBrush; }
            var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*") };
            grid.Children.Add(done);
            var text = new StackPanel { Spacing = 1, Margin = new Thickness(4, 2, 0, 2), Children = { subject, detail } };
            Grid.SetColumn(text, 1);
            grid.Children.Add(text);
            var item = new Button
            {
                Content = grid, Classes = { "flat" }, Padding = new Thickness(2, 3), HorizontalAlignment = HorizontalAlignment.Stretch,
                HorizontalContentAlignment = HorizontalAlignment.Stretch,
            };
            Avalonia.Automation.AutomationProperties.SetName(item, subject.Text);
            item.Click += (_, _) => OpenFromElsewhere(row);
            return item;
        }

        /// <summary>Apre un messaggio scelto fuori dall'elenco: se è nell'elenco lo seleziona, se no lo apre in una finestra.</summary>
        private void OpenFromElsewhere(MessageRow row)
        {
            ShowModule(false);
            if (_messages.ItemsSource is IEnumerable<ListEntry> items && items.OfType<MessageEntry>().FirstOrDefault(e => e.Row.Id == row.Id) is { } entry)
            {
                _messages.SelectedItem = entry;
                _messages.ScrollIntoView(entry);
            }
            else OpenInWindow(row);
        }

        // ---- Finestra promemoria ---------------------------------------------------------------------------

        /// <summary>Messaggi da completare con la scadenza arrivata (oggi o prima).</summary>
        internal IReadOnlyList<MessageRow> DueReminders() =>
            _mail.Store.ToDo().Where(r => r.Due is { } d && d.ToLocalTime().Date <= DateTime.Today).OrderBy(r => r.Due).ToList();

        private void ShowReminders(bool automatic)
        {
            if (OwnedWindows.OfType<RemindersWindow>().FirstOrDefault() is { } open) { open.Activate(); return; }
            if (automatic)
            {
                var today = DateTime.Today.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
                if (App.Settings.RemindersShownOn == today || DueReminders().Count == 0) return;
                App.Settings.RemindersShownOn = today;
                App.SettingsStore.Save(App.Settings);
            }
            new RemindersWindow(_mail, DueReminders, OpenFromElsewhere).Show(this);
        }
    }

    // ---- Finestre di Visualizza ---------------------------------------------------------------------------

    /// <summary>Impostazioni visualizzazione: colonne, gruppi, ordine, filtro e altre impostazioni dell'elenco.</summary>
    public sealed class ViewSettingsWindow : OrganizeWindow
    {
        private readonly ComboBox _view = new() { MinWidth = 200 };
        private readonly ComboBox _sort = new() { MinWidth = 200 };
        private readonly ComboBox _direction = new() { MinWidth = 160 };
        private readonly ComboBox _filter = new() { MinWidth = 200 };
        private readonly ComboBox _preview = new() { MinWidth = 160 };
        private readonly CheckBox _groups = new();
        private readonly CheckBox _conversations = new();
        private readonly CheckBox _spacing = new();
        private List<string> _columns = new(App.Settings.ListColumns);

        public ListFilter Filter { get; private set; }

        public ViewSettingsWindow(ListFilter filter) : base(DockPost.Text.T("view.settings"))
        {
            var s = App.Settings;
            Width = 520;
            SizeToContent = SizeToContent.Height;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            _view.ItemsSource = new[] { P("view.compact"), P("view.single") };
            _view.SelectedIndex = s.ListView == "Single" ? 1 : 0;
            var sorts = Enum.GetValues<MessageSort>();
            _sort.ItemsSource = sorts.Select(x => P("sort." + Key(x))).ToList();
            _sort.SelectedIndex = Math.Max(0, Array.IndexOf(sorts, Enum.TryParse<MessageSort>(s.Sort, out var cur) ? cur : MessageSort.Date));
            _direction.ItemsSource = new[] { P("view.descending"), P("view.ascending") };
            _direction.SelectedIndex = s.SortDescending ? 0 : 1;
            _filter.ItemsSource = new[] { P("filter.all"), P("filter.unread"), P("filter.flagged"), P("filter.attachments") };
            _filter.SelectedIndex = (int)filter;
            _preview.ItemsSource = new[] { P("view.previewOff"), PF("view.previewLine", 1), PF("view.previewLines", 2), PF("view.previewLines", 3) };
            _preview.SelectedIndex = Math.Clamp(s.PreviewLines, 0, 3);
            _groups.Content = P("view.showGroups");
            _groups.IsChecked = s.GroupByDate;
            _conversations.Content = P("view.conversations");
            _conversations.IsChecked = s.Conversations;
            _spacing.Content = P("view.spacing");
            _spacing.IsChecked = s.CompactSpacing;
            var columns = Small(P("view.addColumns") + "…", async () =>
            {
                var window = new ColumnsWindow(_columns);
                if (await window.ShowDialog<bool>(this)) _columns = window.Columns;
            });
            columns.HorizontalAlignment = HorizontalAlignment.Left;

            Grid Pair(Control a, Control b)
            {
                var g = new Grid { ColumnDefinitions = new ColumnDefinitions("*,*"), ColumnSpacing = 12 };
                g.Children.Add(a);
                Grid.SetColumn(b, 1);
                g.Children.Add(b);
                return g;
            }
            var ok = ButtonFor(P("common.ok"), () => Close(true), accent: true);
            var cancel = ButtonFor(P("common.cancel"), () => Close(false));
            SetBody(
                Text(P("view.settings"), "heading"),
                Pair(Labeled(P("view.change"), _view), Labeled(P("view.addColumns"), columns)),
                Pair(Labeled(P("view.sortBy"), _sort), Labeled(P("view.direction"), _direction)),
                Pair(Labeled(P("view.filter"), _filter), Labeled(P("view.preview"), _preview)),
                new StackPanel { Spacing = 4, Children = { _groups, _conversations, _spacing } },
                Buttons(cancel, ok));
        }

        internal static string Key(MessageSort sort) => sort.ToString().ToLowerInvariant();

        /// <summary>Applica le scelte alle impostazioni (le salva chi chiama).</summary>
        public void Apply()
        {
            var s = App.Settings;
            s.ListView = _view.SelectedIndex == 1 ? "Single" : "Compact";
            s.ListColumns = _columns;
            s.Sort = Enum.GetValues<MessageSort>()[Math.Max(0, _sort.SelectedIndex)].ToString();
            s.SortDescending = _direction.SelectedIndex != 1;
            s.PreviewLines = Math.Max(0, _preview.SelectedIndex);
            s.GroupByDate = _groups.IsChecked == true;
            s.Conversations = _conversations.IsChecked == true;
            s.CompactSpacing = _spacing.IsChecked == true;
            Filter = (ListFilter)Math.Max(0, _filter.SelectedIndex);
        }

        protected override void OnClosing(WindowClosingEventArgs e)
        {
            Filter = (ListFilter)Math.Max(0, _filter.SelectedIndex);
            base.OnClosing(e);
        }
    }

    /// <summary>Aggiungi colonne: quali colonne mostra la visualizzazione Singola e in che ordine.</summary>
    public sealed class ColumnsWindow : OrganizeWindow
    {
        private readonly List<(string Key, bool On)> _items;
        private readonly ListBox _list = NewList(300);

        public List<string> Columns => _items.Where(i => i.On).Select(i => i.Key).ToList();

        public ColumnsWindow(IEnumerable<string> current) : base(DockPost.Text.T("view.addColumns"))
        {
            SizeToContent = SizeToContent.Height;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            var chosen = current.Where(MainWindow.AllColumns.Contains).Distinct().ToList();
            _items = chosen.Select(c => (c, true)).Concat(MainWindow.AllColumns.Except(chosen).Select(c => (c, false))).ToList();
            Refresh(null);
            SetBody(
                Text(P("view.addColumns"), "heading"),
                Text(P("view.columnsDetail"), "muted"),
                ListWithButtons(_list,
                    Small(P("view.moveUp"), () => Move(-1)),
                    Small(P("view.moveDown"), () => Move(1)),
                    Small(P("view.columnsDefault"), () =>
                    {
                        _items.Clear();
                        _items.AddRange(Settings.DefaultColumns.Select(c => (c, true)).Concat(MainWindow.AllColumns.Except(Settings.DefaultColumns).Select(c => (c, false))));
                        Refresh(null);
                    })),
                Buttons(ButtonFor(P("common.cancel"), () => Close(false)), ButtonFor(P("common.ok"), () => Close(true), accent: true)));
        }

        private void Refresh(int? select)
        {
            _list.ItemsSource = _items.Select((item, i) =>
            {
                var check = new CheckBox { Content = P("column." + item.Key), IsChecked = item.On };
                int index = i;
                check.IsCheckedChanged += (_, _) => _items[index] = (_items[index].Key, check.IsChecked == true);
                return check;
            }).ToList();
            if (select is { } s) _list.SelectedIndex = s;
        }

        private void Move(int delta)
        {
            int i = _list.SelectedIndex, j = i + delta;
            if (i < 0 || j < 0 || j >= _items.Count) return;
            (_items[i], _items[j]) = (_items[j], _items[i]);
            Refresh(j);
        }
    }

    /// <summary>Finestra promemoria: i messaggi con la scadenza di Completa arrivata. Apri, Completa, Posticipa.</summary>
    public sealed class RemindersWindow : OrganizeWindow
    {
        private readonly DockPost.Mail.MailSession _mail;
        private readonly Func<IReadOnlyList<MessageRow>> _load;
        private readonly ListBox _list = NewList(240);
        private readonly UiTextBlock _count = new() { Classes = { "muted" } };

        public RemindersWindow(DockPost.Mail.MailSession mail, Func<IReadOnlyList<MessageRow>> load, Action<MessageRow> open) : base(DockPost.Text.T("reminders.title"))
        {
            _mail = mail;
            _load = load;
            Width = 600;
            SizeToContent = SizeToContent.Height;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            _list.ItemTemplate = new Avalonia.Controls.Templates.FuncDataTemplate<MessageRow>((row, _) => row == null ? new Panel() : Line(row));
            _list.DoubleTapped += (_, _) => { if (_list.SelectedItem is MessageRow r) open(r); };
            var postpone = Small(P("reminders.postpone"), () => { });
            postpone.Flyout = new MenuFlyout
            {
                Items =
                {
                    PostponeItem(P("followUp.tomorrow"), FollowUp.Tomorrow),
                    PostponeItem(P("followUp.thisWeek"), FollowUp.ThisWeek),
                    PostponeItem(P("followUp.nextWeek"), FollowUp.NextWeek),
                },
            };
            SetBody(
                Text(P("reminders.title"), "heading"),
                _count,
                ListWithButtons(_list,
                    Small(P("reminders.open"), () => { if (_list.SelectedItem is MessageRow r) open(r); }),
                    Small(P("followUp.complete"), async () => await Act(FollowUp.Complete)),
                    postpone,
                    Small(P("reminders.dismissAll"), Close)),
                Buttons(ButtonFor(P("common.close"), Close, accent: true)));
            mail.Changed += OnChanged;
            Closed += (_, _) => mail.Changed -= OnChanged;
            Refresh();
        }

        private MenuItem PostponeItem(string text, FollowUp when)
        {
            var item = new MenuItem { Header = text };
            item.Click += async (_, _) => await Act(when);
            return item;
        }

        private void OnChanged() => Avalonia.Threading.Dispatcher.UIThread.Post(Refresh);

        private static Control Line(MessageRow row)
        {
            var overdue = row.Due is { } d && d.ToLocalTime().Date < DateTime.Today;
            var due = new UiTextBlock
            {
                Text = row.Due is { } due2 ? PF("list.due", MainWindow.FormatDay(due2.DateTime)) : "",
                FontSize = 12, Foreground = overdue ? new SolidColorBrush(Color.Parse("#C42B1C")) : null,
            };
            if (!overdue) due.Classes.Add("muted");
            return new StackPanel
            {
                Spacing = 1,
                Children =
                {
                    new UiTextBlock { Text = string.IsNullOrWhiteSpace(row.Subject) ? P("message.noSubject") : row.Subject, FontWeight = FontWeight.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis },
                    new UiTextBlock { Text = row.Sender, FontSize = 12, Classes = { "muted" }, TextTrimming = TextTrimming.CharacterEllipsis },
                    due,
                },
            };
        }

        private void Refresh()
        {
            int keep = _list.SelectedIndex;
            var rows = _load();
            _list.ItemsSource = rows;
            _count.Text = rows.Count == 0 ? P("reminders.none") : PF("reminders.count", rows.Count);
            if (rows.Count > 0) _list.SelectedIndex = Math.Clamp(keep, 0, rows.Count - 1);
        }

        private async System.Threading.Tasks.Task Act(FollowUp what)
        {
            if (_list.SelectedItem is not MessageRow row) return;
            try { await _mail.SetFollowUpAsync(row, what); }
            catch (Exception ex) { _count.Text = ex.Message; return; }
            Refresh();
        }

        internal int CountForChecks => (_list.ItemsSource as IReadOnlyList<MessageRow>)?.Count ?? 0;
    }
}
