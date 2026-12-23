using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using DockPost.Engine;
using DockStudio.Core.Localization;
using static DockPost.Text;
using UiTextBlock = Avalonia.Controls.TextBlock;

namespace DockPost.Views
{
    /// <summary>Elenco dei messaggi: schede Tutti/Da leggere, ordine, gruppi per data, avatar con le iniziali.</summary>
    public sealed partial class MainWindow
    {
        private static readonly string[] AvatarColors =
        {
            "#E8590C", "#2B8A3E", "#1971C2", "#C2255C", "#6741D9", "#0B7285", "#A61E4D", "#5C940D", "#D9480F", "#364FC7",
        };

        private Control BuildMessageList()
        {
            _messages.ItemTemplate = new FuncDataTemplate<ListEntry>((entry, _) => entry switch
            {
                GroupEntry g => GroupView(g),
                MessageEntry m => SingleView ? ColumnRow(m) : MessageView(m),
                _ => new Panel(), // righe riciclate: Avalonia può chiedere per un attimo un elemento null
            });
            _messages.SelectionMode = SelectionMode.Multiple;
            _messages.Background = Brushes.Transparent;
            _messages.SelectionChanged += (_, _) =>
            {
                // mentre l'elenco si ricarica la scelta la rimette LoadMessages: niente riapertura (che segnerebbe letto)
                if (_reloadingList) return;
                if (ShowMany()) return;
                if (_messages.SelectedItem is GroupEntry g)
                {
                    // un clic sull'intestazione apre o chiude il gruppo
                    if (!_collapsedGroups.Remove(g.Key)) _collapsedGroups.Add(g.Key);
                    LoadMessages(keepSelection: true);
                    return;
                }
                OpenSelected();
                // conversazione scelta: si apre (e si chiudono le altre), se così vogliono le Impostazioni conversazioni
                if (_messages.SelectedItem is MessageEntry { IsThread: true, Expanded: false, Thread: { } key } && App.Settings.ConversationAutoExpand)
                {
                    _expandedThreads.Clear();
                    _expandedThreads.Add(key);
                    Avalonia.Threading.Dispatcher.UIThread.Post(() => LoadMessages(keepSelection: true));
                }
            };
            _messages.DoubleTapped += (_, e) => { if (e.Source is Visual v && IsReadMark(v)) return; if (One is { } r) OpenInWindow(r); };
            _messages.ContextMenu = BuildMessageMenu();
            EnableDragging();

            _showFolders.Content = Icons.Glyph(Icons.ChevronRight, 10);
            _showFolders.Classes.Add("flat");
            _showFolders.Padding = new Thickness(4, 2);
            _showFolders.Margin = new Thickness(0, 0, 6, 0);
            ToolTip.SetTip(_showFolders, T("view.showFolders"));
            _showFolders.Click += (_, _) => ToggleFolderPane();

            var title = new DockPanel { Margin = new Thickness(14, 10, 10, 2) };
            DockPanel.SetDock(_showFolders, Dock.Left);
            title.Children.Add(_showFolders);
            title.Children.Add(_listTitle);

            // schede e ordine
            _filterAll.Content = T("filter.all");
            _filterUnread.Content = T("filter.unread");
            foreach (var b in new[] { _filterAll, _filterUnread }) b.Classes.Add("tab");
            _filterAll.Click += (_, _) => SetFilter(ListFilter.All);
            _filterUnread.Click += (_, _) => SetFilter(ListFilter.Unread);
            _focusTab.Content = T("focused.focused");
            _otherTab.Content = T("focused.other");
            foreach (var b in new[] { _focusTab, _otherTab })
            {
                b.Classes.Add("tab");
                Avalonia.Automation.AutomationProperties.SetName(b, (string)b.Content!);
            }
            _focusTab.Click += (_, _) => ShowOther(false);
            _otherTab.Click += (_, _) => ShowOther(true);
            _filterMore.Content = Icons.Glyph(Icons.More, 12);
            _filterMore.Classes.Add("flat");
            ToolTip.SetTip(_filterMore, T("filter.title"));
            Avalonia.Automation.AutomationProperties.SetName(_filterMore, T("filter.title"));
            _filterMore.Flyout = Menu(m =>
            {
                foreach (var (filter, key) in new[] { (ListFilter.All, "filter.all"), (ListFilter.Unread, "filter.unread"), (ListFilter.Flagged, "filter.flagged"), (ListFilter.Attachments, "filter.attachments") })
                    m.Items.Add(Radio(T(key), _filter == filter, () => SetFilter(filter)));
            });
            _sortButton.Classes.Add("flat");
            _sortButton.FontSize = 12;
            _sortButton.Flyout = WithMenu(new Button(),
                (T("sort.date"), () => SetSort(MessageSort.Date)),
                (T("sort.sender"), () => SetSort(MessageSort.Sender)),
                (T("sort.subject"), () => SetSort(MessageSort.Subject)),
                (T("sort.size"), () => SetSort(MessageSort.Size))).Flyout;
            _sortDirection.Classes.Add("flat");
            _sortDirection.Click += (_, _) =>
            {
                App.Settings.SortDescending = !App.Settings.SortDescending;
                App.SettingsStore.Save(App.Settings);
                LoadMessages(true);
            };
            ToolTip.SetTip(_sortDirection, T("sort.direction"));
            var tabs = new DockPanel { Margin = new Thickness(8, 0, 6, 4) };
            var sort = new StackPanel { Orientation = Orientation.Horizontal, Children = { _sortButton, _sortDirection } };
            DockPanel.SetDock(sort, Dock.Right);
            tabs.Children.Add(sort);
            tabs.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Spacing = 2, Children = { _focusTab, _otherTab, _filterAll, _filterUnread, _filterMore } });
            UpdateListHeader();

            var panel = new DockPanel();
            DockPanel.SetDock(title, Dock.Top);
            DockPanel.SetDock(tabs, Dock.Top);
            DockPanel.SetDock(_columnHeader, Dock.Top);
            panel.Children.Add(title);
            panel.Children.Add(tabs);
            panel.Children.Add(_columnHeader);
            panel.Children.Add(new Panel { Children = { _messages, _listEmpty } });
            return panel;
        }

        private MessageSort CurrentSort => Enum.TryParse<MessageSort>(App.Settings.Sort, out var s) ? s : MessageSort.Date;

        private void UpdateListHeader()
        {
            // con la Posta in arrivo evidenziata le schede sono Evidenziata e Altro, i filtri vanno nel menu ⋯
            bool focused = FocusedShown;
            _focusTab.IsVisible = _otherTab.IsVisible = focused;
            _filterAll.IsVisible = _filterUnread.IsVisible = !focused;
            _focusTab.Classes.Set("selected", !_showingOther);
            _otherTab.Classes.Set("selected", _showingOther);
            _filterAll.Classes.Set("selected", _filter == ListFilter.All);
            _filterUnread.Classes.Set("selected", _filter == ListFilter.Unread);
            _filterMore.Content = _filter switch
            {
                ListFilter.Flagged => Icons.Label(Icons.Flag, T("filter.flagged")),
                ListFilter.Attachments => Icons.Label(Icons.Attach, T("filter.attachments")),
                ListFilter.Unread when focused => Icons.Label(Icons.Read, T("filter.unread")),
                _ => Icons.Glyph(Icons.More, 12),
            };
            _filterMore.Classes.Set("selected", _filter is ListFilter.Flagged or ListFilter.Attachments || (focused && _filter == ListFilter.Unread));
            _sortButton.Content = Icons.Label(Icons.ChevronDown, F("sort.by", T("sort." + CurrentSort.ToString().ToLowerInvariant())));
            _sortDirection.Content = Icons.Glyph(App.Settings.SortDescending ? Icons.Down : Icons.Up, 12);
            _messages.Classes.Set("tight", App.Settings.CompactSpacing);
            _messages.Classes.Set("single", SingleView);
            BuildColumnHeader();
        }

        private void SetFilter(ListFilter filter)
        {
            _filter = filter;
            UpdateListHeader();
            LoadMessages(keepSelection: false);
        }

        /// <summary>Ordina per un campo; di nuovo lo stesso campo inverte l'ordine (salvo <paramref name="keepDirection"/>).</summary>
        private void SetSort(MessageSort sort, bool keepDirection = false)
        {
            if (CurrentSort == sort) { if (!keepDirection) App.Settings.SortDescending = !App.Settings.SortDescending; }
            else App.Settings.SortDescending = sort is MessageSort.Date or MessageSort.Size;
            App.Settings.Sort = sort.ToString();
            App.SettingsStore.Save(App.Settings);
            UpdateListHeader();
            LoadMessages(keepSelection: true);
            if (_tab == "view") ShowTab("view");
        }

        /// <summary>Carica l'elenco secondo cartella, ricerca (con il suo ambito), scheda e ordine.</summary>
        private void LoadMessages(bool keepSelection)
        {
            if (_source is not { } source) return;
            // aperta (o lasciata) una Posta in arrivo: le schede Evidenziata e Altro compaiono o spariscono
            if (_focusTab.IsVisible != FocusedShown) UpdateListHeader();
            _folderLabels = null;
            var typed = SearchQuery.Parse(_search.Text ?? "");
            bool searching = !typed.IsEmpty;
            var query = source.Query != null ? SearchQuery.Parse(source.Query + " " + (_search.Text ?? "")) : typed;
            switch (_filter)
            {
                case ListFilter.Unread: query.Unread = true; break;
                case ListFilter.Flagged: query.Flagged = true; break;
                case ListFilter.Attachments: query.HasAttachment = true; break;
            }

            IReadOnlyCollection<long>? folders = source.Folders;
            string? account = source.AccountId;
            if (searching && source.Query == null)
            {
                switch (_searchScope.SelectedIndex)
                {
                    case 1: // cassetta postale corrente: tutto l'account (o tutti, dai Preferiti)
                        folders = null;
                        break;
                    case 2:
                        folders = null;
                        account = null;
                        break;
                }
            }
            if (source.Query != null) { folders = null; account = null; }

            var rows = _mail.Store.Messages(folders, query.IsEmpty ? null : query, CurrentSort, App.Settings.SortDescending, ListLimit, account);
            if (FocusedShown && !searching)
            {
                var people = Correspondents();
                var s = App.Settings;
                rows = rows.Where(r => FocusedInbox.IsFocused(r, people, s.FocusedSenders, s.OtherSenders) != _showingOther).ToList();
            }
            _listTitle.Text = searching ? F("list.results", rows.Count) : source.Title;

            var items = App.Settings.Conversations && !searching ? ThreadEntries(rows) : rows.Select(r => new MessageEntry(r)).ToList();
            IEnumerable<ListEntry> Open(MessageEntry e) => e is { IsThread: true, Expanded: true }
                ? e.Members!.Select(m => (ListEntry)new MessageEntry(m, 1, Folder: FolderLabel(m, rows))).Prepend(e)
                : new ListEntry[] { e };
            var entries = new List<ListEntry>();
            _groupKeys.Clear();
            _searching = searching;
            if (GroupsShown)
            {
                foreach (var group in items.GroupBy(e => DateGroupKey(e.Row.Date)))
                {
                    var key = group.Key;
                    _groupKeys.Add(key);
                    bool collapsed = _collapsedGroups.Contains(key);
                    entries.Add(new GroupEntry(key, DateGroupLabel(key), group.Count(), collapsed));
                    if (!collapsed) entries.AddRange(group.SelectMany(Open));
                }
            }
            else entries.AddRange(items.SelectMany(Open));

            var keep = keepSelection ? _selected?.Id : null;
            int keepDepth = (_messages.SelectedItem as MessageEntry)?.Depth ?? 0;
            var anchor = keepSelection ? EntryAt(_messages.Selection.AnchorIndex) as MessageEntry : null;
            if (!keepSelection) _many.Clear();
            _reloadingList = true;
            try { _messages.ItemsSource = entries; }
            finally { _reloadingList = false; }
            _listEmpty.Text = searching || _filter != ListFilter.All ? T("list.noResults") : T("list.empty");
            _listEmpty.IsVisible = rows.Count == 0;
            int unread = rows.Count(r => !r.Seen);
            _counts.Text = F("status.counts", rows.Count, unread);

            bool hadMany = _many.Count > 1;
            if (hadMany && RestoreMany(entries)) { }
            else if (keep != null && (entries.OfType<MessageEntry>().FirstOrDefault(e => e.Row.Id == keep && e.Depth == keepDepth)
                                 ?? entries.OfType<MessageEntry>().FirstOrDefault(e => e.Row.Id == keep)) is { } again)
            {
                _selected = again.Row;
                _reloadingList = true;
                try { _messages.SelectedItem = again; }
                finally { _reloadingList = false; }
                // dei messaggi scelti ne è rimasto uno: si legge quello
                if (hadMany) OpenSelected();
            }
            else if (!keepSelection || _selected != null)
            {
                _selected = null;
                _shownId = null;
                if (_composer == null) _reading.ShowEmpty();
            }
            RestoreAnchor(anchor, entries);
            UpdateButtons();
        }

        // ---- Posta in arrivo evidenziata ---------------------------------------------------------------------

        private readonly Button _focusTab = new(), _otherTab = new();
        private bool _showingOther;
        private HashSet<string>? _correspondents;
        private DateTime _correspondentsAt;

        /// <summary>Le schede Evidenziata e Altro si vedono: scelte in Visualizza e aperta una Posta in arrivo.</summary>
        private bool FocusedShown => App.Settings.FocusedInbox && _source is { Kind: FolderKind.Inbox, Query: null };

        /// <summary>Le persone a cui hai scritto, rilette dall'archivio al più ogni minuto.</summary>
        private HashSet<string> Correspondents()
        {
            if (_correspondents == null || DateTime.UtcNow - _correspondentsAt > TimeSpan.FromMinutes(1))
            {
                _correspondents = _mail.Store.Correspondents();
                _correspondentsAt = DateTime.UtcNow;
            }
            return _correspondents;
        }

        private void ShowOther(bool other)
        {
            _showingOther = other;
            UpdateListHeader();
            LoadMessages(keepSelection: false);
        }

        /// <summary>Sposta sempre in Evidenziata o in Altro i messaggi di questo mittente.</summary>
        private void MoveSenderTo(bool focused)
        {
            var addresses = SelectedRows.Select(r => r.FromAddress).Where(a => !string.IsNullOrEmpty(a)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            if (addresses.Count == 0) return;
            var s = App.Settings;
            s.FocusedSenders.RemoveAll(a => addresses.Contains(a, StringComparer.OrdinalIgnoreCase));
            s.OtherSenders.RemoveAll(a => addresses.Contains(a, StringComparer.OrdinalIgnoreCase));
            (focused ? s.FocusedSenders : s.OtherSenders).AddRange(addresses);
            App.SettingsStore.Save(s);
            _status.Text = F(focused ? "focused.movedFocused" : "focused.movedOther", string.Join(", ", addresses));
            LoadMessages(keepSelection: false);
        }

        // ---- Conversazioni ---------------------------------------------------------------------------------

        private readonly HashSet<string> _expandedThreads = new();
        private readonly List<string> _threadKeys = new();
        private readonly List<string> _groupKeys = new();
        private bool _searching;
        private Dictionary<long, string>? _folderLabels;

        /// <summary>I gruppi per data si vedono: scelti, ordine per data, senza ricerca.</summary>
        private bool GroupsShown => App.Settings.GroupByDate && CurrentSort == MessageSort.Date && !_searching;

        /// <summary>
        /// Una riga per conversazione: il messaggio più recente dell'elenco, con tutti i messaggi della conversazione
        /// (anche quelli di Posta inviata, se scelto nelle Impostazioni conversazioni).
        /// </summary>
        private List<MessageEntry> ThreadEntries(IReadOnlyList<MessageRow> rows)
        {
            var here = rows.Select(r => r.Id).ToHashSet();
            var all = new List<MessageRow>(rows);
            if (App.Settings.ConversationOtherFolders)
            {
                var accounts = rows.Select(r => r.FolderId).Distinct().Select(f => _mail.AccountOfFolder(f)?.Id).Where(a => a != null).Distinct();
                var added = new HashSet<long>(here);
                foreach (var account in accounts)
                    foreach (var r in _mail.Store.MessagesOfKind(account!, FolderKind.Sent, 1000))
                        if (added.Add(r.Id)) all.Add(r);
            }
            var result = new List<MessageEntry>();
            _threadKeys.Clear();
            foreach (var members in Conversations.Threads(all))
            {
                if (members.FirstOrDefault(m => here.Contains(m.Id)) is not { } head) continue; // solo messaggi d'altre cartelle
                if (members.Count == 1) { result.Add(new MessageEntry(head)); continue; }
                var key = members[^1].Key;
                _threadKeys.Add(key);
                result.Add(new MessageEntry(head, 0, members, key, _expandedThreads.Contains(key)));
            }
            return result;
        }

        /// <summary>Nome della cartella di un messaggio della conversazione che non è nell'elenco (null se c'è).</summary>
        private string? FolderLabel(MessageRow row, IReadOnlyList<MessageRow> rows) =>
            _source?.Folders?.Contains(row.FolderId) == true ? null : FolderName(row.FolderId);

        private void ToggleThread(string key)
        {
            if (!_expandedThreads.Remove(key)) _expandedThreads.Add(key);
            LoadMessages(keepSelection: true);
        }

        private Button ThreadChevron(MessageEntry e)
        {
            var b = new Button
            {
                Content = Icons.Glyph(e.Expanded ? Icons.ChevronDown : Icons.ChevronRight, 9), Classes = { "flat" },
                Padding = new Thickness(4, 3), VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 0, 2, 0),
            };
            var tip = T(e.Expanded ? "list.collapseConversation" : "list.expandConversation");
            ToolTip.SetTip(b, tip);
            Avalonia.Automation.AutomationProperties.SetName(b, tip);
            b.Click += (_, ev) => { ev.Handled = true; ToggleThread(e.Thread!); };
            return b;
        }

        /// <summary>Mittenti della conversazione, dal più recente, senza ripetizioni.</summary>
        private static string ThreadSenders(MessageEntry e) =>
            string.Join("; ", (e.Members ?? new[] { e.Row }).Select(r => r.Sender).Distinct(StringComparer.CurrentCultureIgnoreCase).Take(4));

        // ---- Gruppi per data -----------------------------------------------------------------------------

        /// <summary>
        /// Chiave del gruppo: oggi, ieri, i giorni di questa settimana, la settimana scorsa, due e tre settimane fa,
        /// il mese scorso, meno recenti (come nei programmi di posta più diffusi; la settimana inizia di lunedì).
        /// </summary>
        public static string DateGroupKey(DateTimeOffset date, DateTime? today = null)
        {
            var day = date.ToLocalTime().Date;
            var now = (today ?? DateTime.Now).Date;
            if (day > now) return "future";
            if (day == now) return "today";
            if (day == now.AddDays(-1)) return "yesterday";
            int sinceMonday = ((int)now.DayOfWeek + 6) % 7;
            var weekStart = now.AddDays(-sinceMonday);
            if (day >= weekStart) return "day:" + (int)day.DayOfWeek;
            int weeks = (int)Math.Floor(((weekStart - day).TotalDays - 1) / 7.0) + 1;
            if (weeks == 1) return "week1";
            if (weeks == 2) return "week2";
            if (weeks == 3) return "week3";
            var lastMonth = new DateTime(now.Year, now.Month, 1).AddMonths(-1);
            if (day >= lastMonth) return "month";
            return "older";
        }

        public static string DateGroupLabel(string key) => key switch
        {
            _ when key.StartsWith("day:") => Languages.Culture.DateTimeFormat.GetDayName((DayOfWeek)int.Parse(key[4..], CultureInfo.InvariantCulture)),
            _ => T("group." + key),
        };

        private Control GroupView(GroupEntry g)
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Margin = new Thickness(2, 4, 0, 2) };
            row.Children.Add(Icons.Glyph(g.Collapsed ? Icons.ChevronRight : Icons.ChevronDown, 9));
            row.Children.Add(new UiTextBlock { Text = g.Label, FontWeight = FontWeight.SemiBold, FontSize = 13 });
            if (g.Collapsed) row.Children.Add(new UiTextBlock { Text = g.Count.ToString(Languages.Culture), Classes = { "muted" }, FontSize = 12 });
            return row;
        }

        // ---- Righe ---------------------------------------------------------------------------------------

        public static string Initials(string name, string address)
        {
            var source = string.IsNullOrWhiteSpace(name) ? address.Split('@')[0] : name;
            var letters = source.Split(new[] { ' ', '.', '_', '-' }, StringSplitOptions.RemoveEmptyEntries)
                .Select(w => w.FirstOrDefault(char.IsLetterOrDigit)).Where(c => c != default).Take(2);
            var s = new string(letters.ToArray()).ToUpper(Languages.Culture);
            return s.Length == 0 ? "?" : s;
        }

        private static Color AvatarColor(string address)
        {
            int hash = 0;
            foreach (var ch in address.ToLowerInvariant()) hash = unchecked(hash * 31 + ch);
            return Color.Parse(AvatarColors[(int)((uint)hash % AvatarColors.Length)]);
        }

        internal static Control Avatar(string name, string address, double size = 34)
        {
            return new Border
            {
                Width = size, Height = size, CornerRadius = new CornerRadius(size / 2),
                Background = new SolidColorBrush(AvatarColor(address)),
                VerticalAlignment = VerticalAlignment.Top,
                Child = new UiTextBlock
                {
                    Text = Initials(name, address), Foreground = Brushes.White, FontWeight = FontWeight.SemiBold,
                    FontSize = size * 0.38, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
                },
            };
        }

        /// <summary>Bozze e Posta in uscita non si segnano lette o da leggere.</summary>
        private bool CanMark(MessageRow row) => _mail.Store.FolderById(row.FolderId)?.Kind is not (FolderKind.Drafts or FolderKind.Outbox);

        private static string ReadMarkTip(bool unread) => T(unread ? "action.markRead" : "action.markUnread") + " (Ctrl+Q)";

        /// <summary>Il bordo sinistro della riga, con la barra colorata di chi è da leggere: un clic cambia letto e da leggere.</summary>
        private static Control ReadMarkArea(bool unread, int columns, int rows)
        {
            var area = new Border { Background = Brushes.Transparent, Margin = new Thickness(-12, -4, 0, -4), Classes = { "readmark" }, Cursor = new Cursor(StandardCursorType.Hand) };
            ToolTip.SetTip(area, ReadMarkTip(unread));
            Grid.SetColumnSpan(area, columns);
            Grid.SetRowSpan(area, rows);
            return area;
        }

        /// <summary>Il cerchio con le iniziali cambia letto e da leggere: sotto il puntatore mostra la busta.</summary>
        private static void MakeReadMark(Control avatar, bool unread)
        {
            avatar.Classes.Add("readmark");
            avatar.Cursor = new Cursor(StandardCursorType.Hand);
            ToolTip.SetTip(avatar, ReadMarkTip(unread));
            if (avatar is not Border { Child: { } initials } circle) return;
            circle.PointerEntered += (_, _) => circle.Child = Icons.Glyph(unread ? Icons.Read : Icons.Mail, circle.Width * 0.42, Brushes.White);
            circle.PointerExited += (_, _) => circle.Child = initials;
        }

        private Control MessageView(MessageEntry entry)
        {
            var row = entry.Row;
            bool child = entry.Depth > 0, thread = entry.IsThread, tight = App.Settings.CompactSpacing;
            bool unread = thread ? entry.Unread > 0 : !row.Seen;
            var weight = unread ? FontWeight.SemiBold : FontWeight.Normal;
            var accent = new SolidColorBrush(AppInfo.Accent);
            var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("3,Auto,*,Auto"), RowDefinitions = new RowDefinitions("Auto,Auto,Auto"), Margin = new Thickness(child ? 26 : 0, tight ? 0 : 3, 0, tight ? 0 : 3) };
            var bar = new Border { Width = 3, CornerRadius = new CornerRadius(2), Background = unread ? accent : Brushes.Transparent };
            Grid.SetRowSpan(bar, 3);
            grid.Children.Add(bar);
            bool draft = !thread && IsDraftRow(row);
            bool markable = CanMark(row);
            if (markable) grid.Children.Add(ReadMarkArea(unread, 2, 3));
            double size = child ? 24 : tight ? 28 : 34;
            // bozza: come Outlook, «[Bozza]» in rosso e i destinatari al posto del mittente
            var (toName, toAddress, recipients) = draft ? DraftRecipients(row.To) : ("", "", "");
            var avatar = draft ? Avatar(toName, toAddress, size) : Avatar(row.FromName, row.FromAddress, size);
            avatar.Margin = new Thickness(thread ? 0 : 8, 2, 10, 0);
            if (markable) MakeReadMark(avatar, unread);
            Control left = avatar;
            if (thread)
                left = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Top, Children = { ThreadChevron(entry), avatar } };
            Grid.SetColumn(left, 1);
            Grid.SetRowSpan(left, 3);
            grid.Children.Add(left);

            // mittente e, se c'è un nome, il dominio dell'indirizzo (conversazione: chi ha scritto)
            var sender = new UiTextBlock { TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 0, 8, 0) };
            if (draft)
            {
                sender.Inlines!.Add(new Avalonia.Controls.Documents.Run(T("list.draftTag") + " ") { Foreground = new SolidColorBrush(Color.Parse("#D13438")) });
                sender.Inlines.Add(new Avalonia.Controls.Documents.Run(recipients.Length > 0 ? recipients : T("list.noRecipients")) { FontWeight = weight });
            }
            else sender.Inlines!.Add(new Avalonia.Controls.Documents.Run(thread ? ThreadSenders(entry) : row.Sender) { FontWeight = weight });
            if (thread)
                sender.Inlines.Add(new Avalonia.Controls.Documents.Run("  (" + entry.Count.ToString(Languages.Culture) + ")") { FontSize = 11, Foreground = (IBrush?)this.FindResource(ActualThemeVariant, "DockMuted") });
            else if (!draft && !string.IsNullOrWhiteSpace(row.FromName) && row.FromAddress.Contains('@'))
                sender.Inlines.Add(new Avalonia.Controls.Documents.Run("  <…@" + row.FromAddress[(row.FromAddress.IndexOf('@') + 1)..] + ">") { FontSize = 11, Foreground = (IBrush?)this.FindResource(ActualThemeVariant, "DockMuted") });
            Grid.SetColumn(sender, 2);
            grid.Children.Add(sender);
            var date = new UiTextBlock { Text = FormatDate(row.Date), FontSize = 11, VerticalAlignment = VerticalAlignment.Center, FontWeight = weight };
            if (unread) date.Foreground = accent; else date.Classes.Add("muted");
            Grid.SetColumn(date, 3);
            grid.Children.Add(date);

            if (child)
            {
                // nella conversazione aperta: mittente, data e la cartella se il messaggio sta altrove
                sender.FontSize = 12;
                if (entry.Folder != null)
                    sender.Inlines.Add(new Avalonia.Controls.Documents.Run("  · " + entry.Folder) { FontSize = 11, Foreground = (IBrush?)this.FindResource(ActualThemeVariant, "DockMuted") });
            }
            var subject = new UiTextBlock
            {
                IsVisible = !child,
                Text = string.IsNullOrWhiteSpace(row.Subject) ? T("message.noSubject") : row.Subject,
                FontWeight = weight, TextTrimming = TextTrimming.CharacterEllipsis, FontSize = 13, Margin = new Thickness(0, 1, 8, 0),
            };
            if (unread) subject.Foreground = accent;
            Grid.SetColumn(subject, 2);
            Grid.SetRow(subject, 1);
            grid.Children.Add(subject);
            var marks = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4, HorizontalAlignment = HorizontalAlignment.Right };
            if (row.MarkedForDownload && !row.HasBody)
            {
                var mark = Icons.Glyph(Icons.Download, 11, accent);
                ToolTip.SetTip(mark, T("list.markedForDownload"));
                marks.Children.Add(mark);
            }
            if (row.HasAttachments) marks.Children.Add(Icons.Glyph(Icons.Attach, 11));
            if (row.Answered) marks.Children.Add(Icons.Glyph(Icons.Reply, 11));
            if (row.Completed && !row.Flagged) marks.Children.Add(Icons.Glyph(Icons.CheckMark, 11, new SolidColorBrush(Color.Parse("#107C10"))));
            else if (row.Flagged)
            {
                var flag = Icons.Glyph(Icons.Flag, 11, new SolidColorBrush(Color.Parse("#D9480F")));
                if (row.Due is { } due) ToolTip.SetTip(flag, F("list.due", FormatDay(due.DateTime)));
                marks.Children.Add(flag);
            }
            Grid.SetColumn(marks, 3);
            Grid.SetRow(marks, 1);
            grid.Children.Add(marks);
            int lines = child ? Math.Min(1, App.Settings.PreviewLines) : App.Settings.PreviewLines;
            var preview = new UiTextBlock
            {
                Text = row.Preview, Classes = { "muted" }, FontSize = 12, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 1, 0, 0),
                IsVisible = lines > 0, MaxLines = Math.Max(1, lines), TextWrapping = lines > 1 ? TextWrapping.Wrap : TextWrapping.NoWrap,
            };
            Grid.SetColumn(preview, 2);
            Grid.SetColumnSpan(preview, row.Tags.Length > 0 ? 1 : 2);
            Grid.SetRow(preview, 2);
            grid.Children.Add(preview);
            if (row.Tags.Length > 0)
            {
                // categorie: etichette colorate (la prima col nome, le altre solo col colore)
                var tags = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 3, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center };
                for (int i = 0; i < row.Tags.Length; i++)
                {
                    var color = CategoryColor(row.Tags[i]);
                    Control chip = i == 0
                        ? new Border
                        {
                            Background = Swatch(color).Background, CornerRadius = new CornerRadius(3), Padding = new Thickness(5, 0), MaxWidth = 110,
                            Child = new UiTextBlock { Text = row.Tags[i], FontSize = 10, Foreground = Brushes.White, TextTrimming = TextTrimming.CharacterEllipsis },
                        }
                        : Swatch(color, 10);
                    ToolTip.SetTip(chip, row.Tags[i]);
                    tags.Children.Add(chip);
                }
                Grid.SetColumn(tags, 3);
                Grid.SetRow(tags, 2);
                grid.Children.Add(tags);
            }
            return grid;
        }

        // ---- Visualizzazione Singola (a colonne) --------------------------------------------------------------

        private readonly Grid _columnHeader = new() { Margin = new Thickness(12, 0, 12, 2), IsVisible = false };

        private static IReadOnlyList<string> VisibleColumns
        {
            get
            {
                var list = App.Settings.ListColumns.Where(c => AllColumns.Contains(c)).Distinct().ToList();
                return list.Count == 0 ? new[] { "Subject" } : list;
            }
        }

        private static string ColumnWidth(string column) => column switch
        {
            "Attachment" or "Flag" => "22",
            "From" or "To" => "2*",
            "Subject" => "3*",
            "Date" => "74",
            "Size" => "54",
            "Categories" => "64",
            _ => "1.2*",
        };

        private static ColumnDefinitions ColumnDefinitionsFor(IReadOnlyList<string> columns)
        {
            var defs = new ColumnDefinitions("3," + string.Join(",", columns.Select(ColumnWidth)));
            if (!columns.Any(c => ColumnWidth(c).EndsWith('*'))) defs.Add(new ColumnDefinition(1, GridUnitType.Star));
            return defs;
        }

        /// <summary>Per cosa ordina un clic sull'intestazione di una colonna (null: la colonna non ordina).</summary>
        internal static MessageSort? ColumnSort(string column) => column switch
        {
            "From" => MessageSort.Sender,
            "To" => MessageSort.To,
            "Subject" => MessageSort.Subject,
            "Date" => MessageSort.Date,
            "Size" => MessageSort.Size,
            "Categories" => MessageSort.Categories,
            "Flag" => MessageSort.Flag,
            "Attachment" => MessageSort.Attachments,
            _ => null,
        };

        /// <summary>Intestazioni delle colonne: un clic ordina per quella colonna, un altro inverte l'ordine.</summary>
        private void BuildColumnHeader()
        {
            _columnHeader.Children.Clear();
            _columnHeader.IsVisible = SingleView;
            if (!SingleView) return;
            var columns = VisibleColumns;
            _columnHeader.ColumnDefinitions = ColumnDefinitionsFor(columns);
            for (int i = 0; i < columns.Count; i++)
            {
                var column = columns[i];
                var name = T("column." + column);
                var sort = ColumnSort(column);
                var content = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4 };
                content.Children.Add(column switch
                {
                    "Attachment" => Icons.Glyph(Icons.Attach, 11),
                    "Flag" => Icons.Glyph(Icons.Flag, 11),
                    _ => new UiTextBlock { Text = name, FontSize = 12, TextTrimming = TextTrimming.CharacterEllipsis },
                });
                if (sort == CurrentSort && column is not ("Attachment" or "Flag"))
                    content.Children.Add(Icons.Glyph(App.Settings.SortDescending ? Icons.Down : Icons.Up, 9));
                var b = new Button
                {
                    Content = content, Classes = { "flat" }, Padding = new Thickness(4, 3), FontSize = 12,
                    HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Left,
                };
                if (sort == CurrentSort) b.FontWeight = FontWeight.SemiBold;
                ToolTip.SetTip(b, name);
                Avalonia.Automation.AutomationProperties.SetName(b, F("list.columnHeader", name));
                if (sort is { } by) b.Click += (_, _) => SetSort(by);
                else b.IsHitTestVisible = false;
                Grid.SetColumn(b, i + 1);
                _columnHeader.Children.Add(b);
            }
        }

        private string FolderName(long folderId)
        {
            if (_folderLabels == null)
            {
                _folderLabels = new Dictionary<long, string>();
                foreach (var account in _mail.Accounts.All)
                    foreach (var f in _mail.Store.Folders(account.Id))
                        _folderLabels[f.Id] = FolderTitle(f);
            }
            return _folderLabels.TryGetValue(folderId, out var name) ? name : "";
        }

        /// <summary>Una riga della visualizzazione Singola: una cella per colonna, su una riga sola.</summary>
        private Control ColumnRow(MessageEntry entry)
        {
            var row = entry.Row;
            bool thread = entry.IsThread, child = entry.Depth > 0;
            bool unread = thread ? entry.Unread > 0 : !row.Seen;
            var weight = unread ? FontWeight.SemiBold : FontWeight.Normal;
            var accent = new SolidColorBrush(AppInfo.Accent);
            var columns = VisibleColumns;
            var grid = new Grid { ColumnDefinitions = ColumnDefinitionsFor(columns), MinHeight = 20 };
            grid.Children.Add(new Border { Width = 3, CornerRadius = new CornerRadius(2), Background = unread ? accent : Brushes.Transparent });
            if (CanMark(row)) grid.Children.Add(ReadMarkArea(unread, 1, 1));

            UiTextBlock Cell(string text, bool muted = false)
            {
                var t = new UiTextBlock
                {
                    Text = text, FontWeight = weight, FontSize = 12.5, TextTrimming = TextTrimming.CharacterEllipsis,
                    VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(4, 0),
                };
                if (muted) t.Classes.Add("muted");
                return t;
            }

            for (int i = 0; i < columns.Count; i++)
            {
                Control cell;
                switch (columns[i])
                {
                    case "From":
                        cell = Cell(thread ? ThreadSenders(entry) : row.Sender);
                        break;
                    case "To":
                        cell = Cell(row.To);
                        break;
                    case "Subject":
                    {
                        var subject = Cell(string.IsNullOrWhiteSpace(row.Subject) ? T("message.noSubject") : row.Subject, muted: child);
                        if (unread && !child) subject.Foreground = accent;
                        var dock = new DockPanel { Margin = new Thickness(child ? 18 : 0, 0, 0, 0) };
                        if (thread)
                        {
                            var chevron = ThreadChevron(entry);
                            chevron.VerticalAlignment = VerticalAlignment.Center;
                            DockPanel.SetDock(chevron, Dock.Left);
                            dock.Children.Add(chevron);
                            var count = Cell("(" + entry.Count.ToString(Languages.Culture) + ")", muted: true);
                            DockPanel.SetDock(count, Dock.Right);
                            dock.Children.Add(count);
                        }
                        if (child && entry.Folder != null)
                        {
                            var folder = Cell(entry.Folder, muted: true);
                            DockPanel.SetDock(folder, Dock.Right);
                            dock.Children.Add(folder);
                        }
                        dock.Children.Add(subject);
                        cell = dock;
                        break;
                    }
                    case "Date":
                    {
                        var date = Cell(FormatDate(row.Date));
                        if (unread) date.Foreground = accent;
                        cell = date;
                        break;
                    }
                    case "Size":
                        cell = Cell(ReadingPane.FormatSize(row.Size), muted: true);
                        break;
                    case "Folder":
                        cell = Cell(FolderName(row.FolderId), muted: true);
                        break;
                    case "Attachment":
                        cell = row.HasAttachments ? Icons.Glyph(Icons.Attach, 11) : new Panel();
                        break;
                    case "Flag":
                    {
                        if (row.Completed && !row.Flagged) cell = Icons.Glyph(Icons.CheckMark, 11, new SolidColorBrush(Color.Parse("#107C10")));
                        else if (row.Flagged)
                        {
                            cell = Icons.Glyph(Icons.Flag, 11, new SolidColorBrush(Color.Parse("#D9480F")));
                            if (row.Due is { } due) ToolTip.SetTip(cell, F("list.due", FormatDay(due.DateTime)));
                        }
                        else cell = new Panel();
                        break;
                    }
                    default: // Categories: un quadratino colorato per categoria, il nome nel suggerimento
                    {
                        var tags = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 3, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(4, 0), ClipToBounds = true };
                        foreach (var tag in row.Tags)
                        {
                            var chip = Swatch(CategoryColor(tag), 11);
                            ToolTip.SetTip(chip, tag);
                            tags.Children.Add(chip);
                        }
                        cell = tags;
                        break;
                    }
                }
                if (columns[i] is "Attachment" or "Flag") cell.HorizontalAlignment = HorizontalAlignment.Center;
                cell.VerticalAlignment = VerticalAlignment.Center;
                Grid.SetColumn(cell, i + 1);
                grid.Children.Add(cell);
            }
            return grid;
        }

        /// <summary>Oggi: l'ora; questa settimana: giorno e ora; quest'anno: giorno e mese; prima: la data intera.</summary>
        public static string FormatDate(DateTimeOffset date, DateTime? today = null)
        {
            var c = Languages.Culture;
            var local = date.ToLocalTime().DateTime;
            var now = today ?? DateTime.Now;
            if (App.Settings.FullDateInList) return FormatDay(local) + " " + FormatTime(local);
            if (local.Date == now.Date) return FormatTime(local);
            if (local.Date > now.Date.AddDays(-6) && local.Date < now.Date) return local.ToString("ddd ", c) + FormatTime(local);
            if (local.Year == now.Year && App.Settings.DateFormat == "system") return local.ToString("d MMM", c);
            return FormatDay(local);
        }

        /// <summary>Ora nel formato scelto nelle Opzioni (24 o 12 ore).</summary>
        public static string FormatTime(DateTime t) =>
            t.ToString(App.Settings.Clock12 ? "h:mm tt" : "HH:mm", App.Settings.Clock12 ? CultureInfo.GetCultureInfo("en-US") : Languages.Culture);

        /// <summary>Data nel formato scelto nelle Opzioni ("system" = quello della lingua).</summary>
        public static string FormatDay(DateTime d) =>
            App.Settings.DateFormat == "system" ? d.ToString("d", Languages.Culture) : d.ToString(App.Settings.DateFormat, Languages.Culture);

        private ContextMenu BuildMessageMenu()
        {
            var menu = new ContextMenu();
            var single = new List<MenuItem>();
            void Add(string key, Action action)
            {
                var item = new MenuItem { Header = T(key) };
                item.Click += (_, _) => action();
                menu.Items.Add(item);
                if (key is "action.reply" or "action.replyAll" or "action.forward" or "home.ignore" or "home.forwardAttachment" or "action.openWindow") single.Add(item);
            }
            Add("action.reply", () => Compose(One, DraftKind.Reply));
            Add("action.replyAll", () => Compose(One, DraftKind.ReplyAll));
            Add("action.forward", () => Compose(One, DraftKind.Forward));
            var respondLine = new Separator();
            menu.Items.Add(respondLine);
            Add("action.toggleRead", async () => await ToggleReadSelected());
            var categorize = new MenuItem { Header = T("home.categorize"), Icon = Icons.Glyph(Icons.Category, 13) };
            categorize.Items.Add(new MenuItem()); // il sottomenu si riempie all'apertura
            categorize.SubmenuOpened += (_, _) => FillSubmenu(categorize, FillCategoryMenu);
            menu.Items.Add(categorize);
            var followUp = new MenuItem { Header = T("home.followUp"), Icon = Icons.Glyph(Icons.Flag, 13) };
            followUp.Items.Add(new MenuItem());
            followUp.SubmenuOpened += (_, _) => FillSubmenu(followUp, FillFollowUpMenu);
            menu.Items.Add(followUp);
            Add("home.ignore", async () => await IgnoreSelected());
            Add("home.blockSender", async () => await BlockSelectedSender());
            Add("home.forwardAttachment", async () => { if (One is { } r) await ForwardAsAttachment(r); });
            Add("action.openWindow", () => { if (One is { } r) OpenInWindow(r); });
            var toFocused = new MenuItem { Header = T("focused.alwaysFocused") };
            toFocused.Click += (_, _) => MoveSenderTo(focused: true);
            var toOther = new MenuItem { Header = T("focused.alwaysOther") };
            toOther.Click += (_, _) => MoveSenderTo(focused: false);
            menu.Items.Add(toFocused);
            menu.Items.Add(toOther);
            menu.Items.Add(new Separator());
            Add("action.archive", async () => await MoveSelectedTo(FolderKind.Archive));
            Add("action.junk", async () => await MoveSelectedTo(FolderKind.Junk));
            Add("action.delete", async () => await DeleteSelected(false));
            menu.Opening += (_, e) =>
            {
                if (_selected == null) { e.Cancel = true; return; }
                // più messaggi: restano le azioni che valgono per tutti
                bool one = One != null;
                foreach (var item in single) item.IsVisible = one;
                respondLine.IsVisible = one;
                // nella Posta in arrivo evidenziata: sposta il mittente nell'altra scheda
                toFocused.IsVisible = FocusedShown && _showingOther;
                toOther.IsVisible = FocusedShown && !_showingOther;
            };
            return menu;
        }

        private bool _reloadingList;

        /// <summary>Messaggi mostrati al massimo in un elenco.</summary>
        private const int ListLimit = 50000;

        private void FillMoveMenu(MenuFlyout flyout) => FillMoveMenu(flyout, SelectedRows, () => AfterRemoval(_moveFrom));

        /// <summary>Le cartelle dell'account del messaggio; <paramref name="moved"/> dopo lo spostamento.</summary>
        internal void FillMoveMenu(MenuFlyout flyout, MessageRow? target, Action? moved) =>
            FillMoveMenu(flyout, target is { } row ? new[] { row } : Array.Empty<MessageRow>(), moved);

        private int _moveFrom;

        private void FillMoveMenu(MenuFlyout flyout, IReadOnlyList<MessageRow> rows, Action? moved)
        {
            flyout.Items.Clear();
            if (rows.Count == 0 || _mail.AccountOfFolder(rows[0].FolderId) is not { } account) return;
            if (rows.Any(r => _mail.AccountOfFolder(r.FolderId)?.Id != account.Id))
            {
                // le cartelle sono di un account: messaggi di account diversi non si spostano insieme
                flyout.Items.Add(new MenuItem { Header = T("move.manyAccounts"), IsEnabled = false });
                return;
            }
            // senza il riquadro nel nastro (finestra stretta) le cartelle più usate stanno in cima al menu
            if (_homeLevel >= BoxHiddenLevel && FrequentFolders(account.Id).Where(f => rows.Any(r => r.FolderId != f.Id)).ToList() is { Count: > 0 } frequent)
            {
                foreach (var f in frequent)
                    flyout.Items.Add(Item(FolderTitle(f), async () => await MoveRows(rows, f, moved), icon: Icons.Glyph(FolderGlyph(f.Kind), 13)));
                flyout.Items.Add(new Separator());
            }
            foreach (var f in _mail.Store.Folders(account.Id).Where(f => rows.Any(r => r.FolderId != f.Id) && f.Kind != FolderKind.Outbox))
            {
                var item = new MenuItem { Header = new string(' ', f.Depth * 3) + FolderTitle(f), Icon = Icons.Glyph(FolderGlyph(f.Kind), 13) };
                item.Click += async (_, _) => await MoveRows(rows, f, moved);
                flyout.Items.Add(item);
            }
        }

        private async Task MoveRows(IReadOnlyList<MessageRow> rows, FolderInfo f, Action? moved)
        {
            _moveFrom = FirstSelectedIndex;
            await Run(async () =>
            {
                await _mail.MoveAsync(rows, f.Id);
                RememberMove(f.Id);
                _status.Text = rows.Count > 1 ? F("status.movedMany", rows.Count, FolderTitle(f)) : F("status.moved", FolderTitle(f));
            });
            moved?.Invoke();
        }

        // ---- Lettura --------------------------------------------------------------------------------------

        /// <summary>Destinatari di una bozza per l'elenco: il primo (per l'avatar) e i nomi separati da «; ».</summary>
        internal static (string Name, string Address, string Text) DraftRecipients(string to)
        {
            if (string.IsNullOrWhiteSpace(to) || !MimeKit.InternetAddressList.TryParse(to, out var list)) return ("", "", (to ?? "").Trim());
            var boxes = list.Mailboxes.ToList();
            if (boxes.Count == 0) return ("", "", to.Trim());
            var names = boxes.Select(b => string.IsNullOrWhiteSpace(b.Name) ? b.Address : b.Name).Distinct(StringComparer.CurrentCultureIgnoreCase);
            return (boxes[0].Name ?? "", boxes[0].Address, string.Join("; ", names));
        }

        /// <summary>Messaggio della cartella Bozze di un account.</summary>
        private bool IsDraftRow(MessageRow row) => _mail.Store.FolderById(row.FolderId)?.Kind == FolderKind.Drafts;

        private async void OpenSelected()
        {
            var row = (_messages.SelectedItem as MessageEntry)?.Row;
            if (row != null && (row.Id == _shownId || ComposerShows(row)))
            {
                if (_composer != null) _shownId = row.Id;
                _selected = row;
                UpdateButtons();
                return;
            }
            _selected = row;
            _shownId = null;
            _many.Clear();
            UpdateButtons();
            _openCancel?.Cancel();
            if (row == null) return;
            if (_composer != null && !await CloseComposer()) return;
            var cancel = (_openCancel = new CancellationTokenSource()).Token;
            if (_mail.Store.BodyPath(row.Id) == null) _reading.ShowPlaceholder(T("reading.loading"));
            try
            {
                var content = await _mail.OpenAsync(row, cancel);
                if (cancel.IsCancellationRequested) return;
                if (content == null) { _reading.ShowPlaceholder(_mail.WorkOffline ? T("reading.offline") : T("reading.unavailable")); return; }
                if (IsDraftRow(row) && App.Settings.ReadingPane != "Off" && await OpenSavedDraft(row, content)) return;
                _reading.Show(row, content, App.Settings.TrustedImageSenders.Contains(row.FromAddress.ToLowerInvariant()));
                _shownId = row.Id;
                UpdateButtons();
                if (!row.Seen && App.Settings.MarkReadOnSelect)
                {
                    _selected = row with { Seen = true };
                    await _mail.SetFlagsAsync(row, true, null);
                }
            }
            catch (OperationCanceledException) { }
            catch (Exception ex)
            {
                if (!cancel.IsCancellationRequested) _reading.ShowPlaceholder(Explain(ex));
            }
        }
    }
}
