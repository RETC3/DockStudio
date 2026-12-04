using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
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
                MessageEntry m => MessageView(m.Row),
                _ => new Panel(), // righe riciclate: Avalonia può chiedere per un attimo un elemento null
            });
            _messages.SelectionMode = SelectionMode.Single;
            _messages.Background = Brushes.Transparent;
            _messages.SelectionChanged += (_, _) =>
            {
                // mentre l'elenco si ricarica la scelta la rimette LoadMessages: niente riapertura (che segnerebbe letto)
                if (_reloadingList) return;
                if (_messages.SelectedItem is GroupEntry g)
                {
                    // un clic sull'intestazione apre o chiude il gruppo
                    if (!_collapsedGroups.Remove(g.Key)) _collapsedGroups.Add(g.Key);
                    LoadMessages(keepSelection: true);
                    return;
                }
                OpenSelected();
            };
            _messages.DoubleTapped += (_, _) => { if (_selected != null) OpenInWindow(_selected); };
            _messages.ContextMenu = BuildMessageMenu();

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
            _filterMore.Content = Icons.Glyph(Icons.More, 12);
            _filterMore.Classes.Add("flat");
            _filterMore.Flyout = WithMenu(new Button(),
                (T("filter.flagged"), () => SetFilter(ListFilter.Flagged)),
                (T("filter.attachments"), () => SetFilter(ListFilter.Attachments))).Flyout;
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
            tabs.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Spacing = 2, Children = { _filterAll, _filterUnread, _filterMore } });
            UpdateListHeader();

            var panel = new DockPanel();
            DockPanel.SetDock(title, Dock.Top);
            DockPanel.SetDock(tabs, Dock.Top);
            panel.Children.Add(title);
            panel.Children.Add(tabs);
            panel.Children.Add(new Panel { Children = { _messages, _listEmpty } });
            return panel;
        }

        private MessageSort CurrentSort => Enum.TryParse<MessageSort>(App.Settings.Sort, out var s) ? s : MessageSort.Date;

        private void UpdateListHeader()
        {
            _filterAll.Classes.Set("selected", _filter == ListFilter.All);
            _filterUnread.Classes.Set("selected", _filter == ListFilter.Unread);
            _filterMore.Content = _filter switch
            {
                ListFilter.Flagged => Icons.Label(Icons.Flag, T("filter.flagged")),
                ListFilter.Attachments => Icons.Label(Icons.Attach, T("filter.attachments")),
                _ => Icons.Glyph(Icons.More, 12),
            };
            _filterMore.Classes.Set("selected", _filter is ListFilter.Flagged or ListFilter.Attachments);
            _sortButton.Content = Icons.Label(Icons.ChevronDown, F("sort.by", T("sort." + CurrentSort.ToString().ToLowerInvariant())));
            _sortDirection.Content = Icons.Glyph(App.Settings.SortDescending ? Icons.Down : Icons.Up, 12);
        }

        private void SetFilter(ListFilter filter)
        {
            _filter = filter;
            UpdateListHeader();
            LoadMessages(keepSelection: false);
        }

        private void SetSort(MessageSort sort)
        {
            if (CurrentSort == sort) App.Settings.SortDescending = !App.Settings.SortDescending;
            else App.Settings.SortDescending = sort is MessageSort.Date or MessageSort.Size;
            App.Settings.Sort = sort.ToString();
            App.SettingsStore.Save(App.Settings);
            UpdateListHeader();
            LoadMessages(keepSelection: true);
        }

        /// <summary>Carica l'elenco secondo cartella, ricerca (con il suo ambito), scheda e ordine.</summary>
        private void LoadMessages(bool keepSelection)
        {
            if (_source is not { } source) return;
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

            var rows = _mail.Store.Messages(folders, query.IsEmpty ? null : query, CurrentSort, App.Settings.SortDescending, 5000, account);
            _listTitle.Text = searching ? F("list.results", rows.Count) : source.Title;

            var entries = new List<ListEntry>();
            if (App.Settings.GroupByDate && CurrentSort == MessageSort.Date && !searching)
            {
                foreach (var group in rows.GroupBy(r => DateGroupKey(r.Date)))
                {
                    var key = group.Key;
                    bool collapsed = _collapsedGroups.Contains(key);
                    entries.Add(new GroupEntry(key, DateGroupLabel(key), group.Count(), collapsed));
                    if (!collapsed) entries.AddRange(group.Select(r => new MessageEntry(r)));
                }
            }
            else entries.AddRange(rows.Select(r => new MessageEntry(r)));

            var keep = keepSelection ? _selected?.Id : null;
            _reloadingList = true;
            try { _messages.ItemsSource = entries; }
            finally { _reloadingList = false; }
            _listEmpty.Text = searching || _filter != ListFilter.All ? T("list.noResults") : T("list.empty");
            _listEmpty.IsVisible = rows.Count == 0;
            int unread = rows.Count(r => !r.Seen);
            _counts.Text = F("status.counts", rows.Count, unread);

            if (keep != null && entries.OfType<MessageEntry>().FirstOrDefault(e => e.Row.Id == keep) is { } again)
            {
                _selected = again.Row;
                _reloadingList = true;
                try { _messages.SelectedItem = again; }
                finally { _reloadingList = false; }
            }
            else if (!keepSelection || _selected != null)
            {
                _selected = null;
                _shownId = null;
                if (_composer == null) _reading.ShowEmpty();
            }
            UpdateButtons();
        }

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

        private Control MessageView(MessageRow row)
        {
            bool unread = !row.Seen;
            var weight = unread ? FontWeight.SemiBold : FontWeight.Normal;
            var accent = new SolidColorBrush(AppInfo.Accent);
            var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("3,Auto,*,Auto"), RowDefinitions = new RowDefinitions("Auto,Auto,Auto"), Margin = new Thickness(0, 3) };
            var bar = new Border { Width = 3, CornerRadius = new CornerRadius(2), Background = unread ? accent : Brushes.Transparent };
            Grid.SetRowSpan(bar, 3);
            grid.Children.Add(bar);
            var avatar = Avatar(row.FromName, row.FromAddress);
            avatar.Margin = new Thickness(8, 2, 10, 0);
            Grid.SetColumn(avatar, 1);
            Grid.SetRowSpan(avatar, 3);
            grid.Children.Add(avatar);

            // mittente e, se c'è un nome, il dominio dell'indirizzo
            var sender = new UiTextBlock { TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 0, 8, 0) };
            sender.Inlines!.Add(new Avalonia.Controls.Documents.Run(row.Sender) { FontWeight = weight });
            if (!string.IsNullOrWhiteSpace(row.FromName) && row.FromAddress.Contains('@'))
                sender.Inlines.Add(new Avalonia.Controls.Documents.Run("  <…@" + row.FromAddress[(row.FromAddress.IndexOf('@') + 1)..] + ">") { FontSize = 11, Foreground = (IBrush?)this.FindResource(ActualThemeVariant, "DockMuted") });
            Grid.SetColumn(sender, 2);
            grid.Children.Add(sender);
            var date = new UiTextBlock { Text = FormatDate(row.Date), FontSize = 11, VerticalAlignment = VerticalAlignment.Center, FontWeight = weight };
            if (unread) date.Foreground = accent; else date.Classes.Add("muted");
            Grid.SetColumn(date, 3);
            grid.Children.Add(date);

            var subject = new UiTextBlock
            {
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
            var preview = new UiTextBlock { Text = row.Preview, Classes = { "muted" }, FontSize = 12, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 1, 0, 0) };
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
            void Add(string key, Action action)
            {
                var item = new MenuItem { Header = T(key) };
                item.Click += (_, _) => action();
                menu.Items.Add(item);
            }
            Add("action.reply", () => Compose(_selected, DraftKind.Reply));
            Add("action.replyAll", () => Compose(_selected, DraftKind.ReplyAll));
            Add("action.forward", () => Compose(_selected, DraftKind.Forward));
            menu.Items.Add(new Separator());
            Add("action.toggleRead", async () => { if (_selected is { } r) await _mail.SetFlagsAsync(r, !r.Seen, null); });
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
            Add("home.forwardAttachment", async () => { if (_selected is { } r) await ForwardAsAttachment(r); });
            Add("action.openWindow", () => { if (_selected is { } r) OpenInWindow(r); });
            menu.Items.Add(new Separator());
            Add("action.archive", async () => await MoveSelectedTo(FolderKind.Archive));
            Add("action.junk", async () => await MoveSelectedTo(FolderKind.Junk));
            Add("action.delete", async () => await DeleteSelected(false));
            menu.Opening += (_, e) => { if (_selected == null) e.Cancel = true; };
            return menu;
        }

        private bool _reloadingList;

        private void FillMoveMenu(MenuFlyout flyout)
        {
            flyout.Items.Clear();
            if (_selected is not { } row || _mail.AccountOfFolder(row.FolderId) is not { } account) return;
            foreach (var f in _mail.Store.Folders(account.Id).Where(f => f.Id != row.FolderId && f.Kind != FolderKind.Outbox))
            {
                var item = new MenuItem { Header = new string(' ', f.Depth * 3) + FolderTitle(f), Icon = Icons.Glyph(FolderGlyph(f.Kind), 13) };
                item.Click += async (_, _) => await Run(async () =>
                {
                    await _mail.MoveAsync(row, f.Id);
                    _status.Text = F("status.moved", FolderTitle(f));
                });
                flyout.Items.Add(item);
            }
        }

        // ---- Lettura --------------------------------------------------------------------------------------

        private async void OpenSelected()
        {
            var row = (_messages.SelectedItem as MessageEntry)?.Row;
            if (row != null && row.Id == _shownId)
            {
                _selected = row;
                UpdateButtons();
                return;
            }
            _selected = row;
            _shownId = null;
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
                _reading.Show(row, content, App.Settings.TrustedImageSenders.Contains(row.FromAddress.ToLowerInvariant()));
                _shownId = row.Id;
                if (!row.Seen)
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

        private async void OpenInWindow(MessageRow row)
        {
            try
            {
                var content = await _mail.OpenAsync(row, CancellationToken.None);
                if (content == null) return;
                var pane = new ReadingPane();
                pane.Show(row, content, App.Settings.TrustedImageSenders.Contains(row.FromAddress.ToLowerInvariant()));
                var window = new Window
                {
                    Title = string.IsNullOrWhiteSpace(row.Subject) ? T("message.noSubject") : row.Subject,
                    Icon = AppInfo.Icon, Width = 900, Height = 760, Content = pane, Classes = { "dock" },
                    WindowStartupLocation = WindowStartupLocation.CenterOwner,
                };
                window.Show(this);
            }
            catch (Exception ex) { _status.Text = Explain(ex); }
        }
    }
}
