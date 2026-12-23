using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia;
using Avalonia.VisualTree;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using DockPost.Engine;
using DockPost.Mail;
using DockStudio.Core.Localization;
using static DockPost.Text;
using UiTextBlock = Avalonia.Controls.TextBlock;

namespace DockPost.Views
{
    /// <summary>Riquadro delle cartelle: Preferiti (viste unificate), un ramo per account, cartelle di ricerca, moduli.</summary>
    public sealed partial class MainWindow
    {
        private sealed record SectionTag(string Key);
        private sealed record ActionTag(Action Run);

        private Control BuildFolderPane()
        {
            _folders.Background = Brushes.Transparent;
            _folders.SelectionChanged += (_, _) =>
            {
                if (_rebuilding) return;
                switch (_folders.SelectedItem)
                {
                    case ListBoxItem { Tag: ListSource source }:
                        if (source.Key == _source?.Key && string.IsNullOrEmpty(_search.Text)) return;
                        OpenSource(source);
                        break;
                    case ListBoxItem { Tag: SectionTag section }:
                        ToggleSection(section.Key);
                        break;
                    case ListBoxItem { Tag: ActionTag action }:
                        RebuildFolders();
                        action.Run();
                        break;
                }
            };

            // un clic sulla cartella già scelta, durante una ricerca, chiude la ricerca e torna alla cartella
            _folders.Tapped += (_, e) =>
            {
                if (_rebuilding || string.IsNullOrEmpty(_search.Text)) return;
                if (e.Source is Visual v && v.FindAncestorOfType<ListBoxItem>(includeSelf: true) is { Tag: ListSource source }
                    && source.Key == _source?.Key)
                    OpenSource(source);
            };

            // freccia destra e sinistra: apre e chiude le sottocartelle della cartella scelta
            _folders.AddHandler(KeyDownEvent, (_, e) =>
            {
                if (e.Key is not (Key.Left or Key.Right) || e.KeyModifiers != KeyModifiers.None) return;
                if (_source?.AccountId is not { } id || _source.Folders is not { Count: 1 } ids) return;
                var row = FolderTree.Rows(_mail.Store.Folders(id), App.Settings.ExpandedFolders).FirstOrDefault(r => r.Folder.Id == ids.First());
                if (row is not { HasChildren: true } || row.Expanded == (e.Key == Key.Right)) return;
                ToggleFolder(row.Folder);
                (_folders.SelectedItem as ListBoxItem)?.Focus();
                e.Handled = true;
            }, RoutingStrategies.Tunnel);

            // moduli in basso: per ora solo la posta
            var modules = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(8, 4), Spacing = 4 };
            var mail = new Button { Content = Icons.Glyph(Icons.Mail, 18, new SolidColorBrush(AppInfo.Accent)), Classes = { "flat" }, Padding = new Thickness(12, 6) };
            mail.Background = new SolidColorBrush(AppInfo.Accent, 0.14);
            ToolTip.SetTip(mail, T("module.mail"));
            modules.Children.Add(mail);
            var bottom = new Border { Child = modules, BorderThickness = new Thickness(0, 1, 0, 0) };
            bottom.Bind(Border.BorderBrushProperty, bottom.GetResourceObservable("DockLine"));

            var pane = new DockPanel();
            DockPanel.SetDock(bottom, Dock.Bottom);
            pane.Children.Add(bottom);
            pane.Children.Add(_folders);
            return pane;
        }

        private void ToggleSection(string key)
        {
            var s = App.Settings;
            switch (key)
            {
                case "favorites": s.FavoritesCollapsed = !s.FavoritesCollapsed; break;
                case "searches": s.SearchFoldersCollapsed = !s.SearchFoldersCollapsed; break;
                case "hide": ToggleFolderPane(); return;
                default:
                    if (!s.CollapsedAccounts.Remove(key)) s.CollapsedAccounts.Add(key);
                    break;
            }
            App.SettingsStore.Save(s);
            RebuildFolders();
        }

        /// <summary>
        /// Apre o chiude le sottocartelle. Se la cartella che si sta leggendo resta nascosta si passa a quella chiusa,
        /// come in Outlook.
        /// </summary>
        private void ToggleFolder(FolderInfo folder)
        {
            var open = App.Settings.ExpandedFolders;
            var key = FolderTree.Key(folder);
            bool closing = open.Remove(key);
            if (!closing) open.Add(key);
            App.SettingsStore.Save(App.Settings);
            if (closing && _source is { AccountId: { } id, Folders: { Count: 1 } ids } && id == folder.AccountId
                && FolderTree.IsInside(_mail.Store.Folders(id), ids.First(), folder.Id))
                OpenSource(SourceOf(folder));
            RebuildFolders();
        }

        private static ListSource SourceOf(FolderInfo f) => new("folder:" + f.Id, FolderTitle(f), new[] { f.Id }, f.AccountId, Kind: f.Kind);

        internal static string FolderTitle(FolderInfo f) => f.Kind switch
        {
            FolderKind.Inbox => T("folder.inbox"),
            FolderKind.Drafts => T("folder.drafts"),
            FolderKind.Sent => T("folder.sent"),
            FolderKind.Archive => T("folder.archive"),
            FolderKind.Junk => T("folder.junk"),
            FolderKind.Trash => T("folder.trash"),
            FolderKind.Outbox => T("folder.outbox"),
            _ => f.Name,
        };

        private static string KindTitle(FolderKind kind) => kind switch
        {
            FolderKind.Inbox => T("folder.inbox"),
            FolderKind.Drafts => T("folder.drafts"),
            FolderKind.Sent => T("folder.sent"),
            _ => kind.ToString(),
        };

        internal static string FolderGlyph(FolderKind kind) => kind switch
        {
            FolderKind.Inbox => Icons.Inbox,
            FolderKind.Drafts => Icons.Drafts,
            FolderKind.Sent => Icons.Sent,
            FolderKind.Archive => Icons.Archive,
            FolderKind.Junk => Icons.Junk,
            FolderKind.Trash => Icons.Delete,
            FolderKind.Outbox => Icons.Outbox,
            _ => Icons.Folder,
        };

        private static ListBoxItem SectionItem(string text, string key, bool collapsed, Control? extra = null, bool bold = false, IBrush? dot = null)
        {
            var row = new DockPanel();
            if (extra != null) { DockPanel.SetDock(extra, Dock.Right); row.Children.Add(extra); }
            var chevron = Icons.Glyph(collapsed ? Icons.ChevronRight : Icons.ChevronDown, 9);
            chevron.Margin = new Thickness(0, 0, 8, 0);
            DockPanel.SetDock(chevron, Dock.Left);
            row.Children.Add(chevron);
            if (dot != null)
            {
                var d = new Border { Width = 7, Height = 7, CornerRadius = new CornerRadius(4), Background = dot, Margin = new Thickness(0, 0, 7, 0), VerticalAlignment = VerticalAlignment.Center };
                DockPanel.SetDock(d, Dock.Left);
                row.Children.Add(d);
            }
            var label = new UiTextBlock { Text = text, TextTrimming = TextTrimming.CharacterEllipsis, FontSize = bold ? 13 : 12, FontWeight = FontWeight.SemiBold };
            if (!bold) label.Classes.Add("muted");
            row.Children.Add(label);
            return new ListBoxItem { Content = row, Tag = new SectionTag(key), Padding = new Thickness(10, bold ? 10 : 8, 10, 4) };
        }

        private static ListBoxItem SourceItem(ListSource source, string glyph, string text, int count, int depth, bool countTotal = false,
            bool? expanded = null, Action? toggle = null, bool hiddenUnread = false)
        {
            var row = new DockPanel();
            if (expanded is { } open)
            {
                // la freccetta occupa il margine a sinistra: le icone restano allineate
                var arrow = new Button
                {
                    Content = Icons.Glyph(open ? Icons.ChevronDown : Icons.ChevronRight, 9), Classes = { "flat" }, Width = ArrowWidth, Focusable = false,
                    Padding = new Thickness(0), Margin = new Thickness(0, -6), VerticalAlignment = VerticalAlignment.Stretch,
                    HorizontalContentAlignment = HorizontalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center,
                };
                var tip = T(open ? "folder.collapse" : "folder.expand");
                ToolTip.SetTip(arrow, tip);
                Avalonia.Automation.AutomationProperties.SetName(arrow, tip + ": " + text);
                arrow.Click += (_, _) => toggle?.Invoke();
                DockPanel.SetDock(arrow, Dock.Left);
                row.Children.Add(arrow);
            }
            if (count > 0)
            {
                var c = new UiTextBlock
                {
                    Text = count.ToString(Languages.Culture), FontWeight = FontWeight.SemiBold, Margin = new Thickness(6, 0, 0, 0),
                    Foreground = countTotal ? null : new SolidColorBrush(AppInfo.Accent),
                };
                DockPanel.SetDock(c, Dock.Right);
                row.Children.Add(c);
            }
            var icon = Icons.Glyph(glyph, 14);
            icon.Margin = new Thickness(0, 0, 10, 0);
            DockPanel.SetDock(icon, Dock.Left);
            row.Children.Add(icon);
            row.Children.Add(new UiTextBlock
            {
                Text = text, TextTrimming = TextTrimming.CharacterEllipsis,
                FontWeight = (count > 0 && !countTotal) || hiddenUnread ? FontWeight.SemiBold : FontWeight.Normal,
            });
            return new ListBoxItem { Content = row, Tag = source, Padding = new Thickness(22 + 14 * depth - (expanded != null ? ArrowWidth : 0), 6, 10, 6) };
        }

        private const double ArrowWidth = 20;

        /// <summary>Ricostruisce il riquadro (pochi elementi: righe pronte, senza modello di riga).</summary>
        private void RebuildFolders()
        {
            var s = App.Settings;
            var items = new List<ListBoxItem>();
            var sources = new List<ListSource>();
            ListBoxItem? selected = null;

            void Add(ListBoxItem item)
            {
                items.Add(item);
                if (item.Tag is ListSource src)
                {
                    sources.Add(src);
                    if (src.Key == _source?.Key) selected = item;
                }
            }

            // Preferiti: le stesse cartelle di tutti gli account insieme
            var hide = new Button { Content = Icons.Glyph(Icons.ChevronLeft, 10), Classes = { "flat" }, Padding = new Thickness(6, 2) };
            ToolTip.SetTip(hide, T("view.hideFolders"));
            hide.Click += (_, _) => ToggleFolderPane();
            Add(SectionItem(T("folder.favorites"), "favorites", s.FavoritesCollapsed, hide));
            if (!s.FavoritesCollapsed)
            {
                foreach (var kind in new[] { FolderKind.Inbox, FolderKind.Sent, FolderKind.Drafts })
                {
                    var ids = _mail.Store.FolderIdsOfKind(kind);
                    var (total, unread) = _mail.Store.Counts(ids);
                    var src = new ListSource("fav:" + kind, KindTitle(kind), ids, null, Kind: kind);
                    Add(SourceItem(src, FolderGlyph(kind), KindTitle(kind), kind == FolderKind.Drafts ? total : unread, 0, kind == FolderKind.Drafts));
                }
            }

            foreach (var account in _mail.Accounts.All)
            {
                bool collapsed = s.CollapsedAccounts.Contains(account.Id);
                var section = SectionItem(account.Label, account.Id, collapsed, account.Local ? LocalMark() : null, bold: true,
                    dot: account.Local ? null : new SolidColorBrush(AppInfo.Accent));
                if (account.Local) section.ContextMenu = ArchiveMenu(account);
                Add(section);
                if (collapsed) continue;
                var folders = _mail.Store.Folders(account.Id);
                if (folders.Count == 0)
                {
                    items.Add(new ListBoxItem { Content = new UiTextBlock { Text = T("folder.loading"), Classes = { "muted" } }, IsEnabled = false, Padding = new Thickness(36, 4, 10, 4) });
                    continue;
                }
                foreach (var line in FolderTree.Rows(folders, s.ExpandedFolders))
                {
                    var f = line.Folder;
                    var src = SourceOf(f);
                    bool showTotal = f.Kind is FolderKind.Drafts or FolderKind.Outbox;
                    // una Posta in uscita vuota non serve vederla
                    if (f.Kind == FolderKind.Outbox && f.Total == 0) continue;
                    // e nemmeno il Cestino vuoto di un archivio
                    if (account.Local && f.Kind == FolderKind.Trash && f.Total == 0) continue;
                    Add(SourceItem(src, FolderGlyph(f.Kind), FolderTitle(f), showTotal ? f.Total : f.Unread, line.Depth, showTotal,
                        line.HasChildren ? line.Expanded : null, () => ToggleFolder(f), line.HiddenUnread > 0));
                }
            }

            // Cartelle di ricerca: ricerche salvate, sempre aggiornate
            Add(SectionItem(T("folder.searchFolders"), "searches", s.SearchFoldersCollapsed));
            if (!s.SearchFoldersCollapsed)
            {
                foreach (var saved in s.SavedSearches)
                {
                    var src = new ListSource("search:" + saved.Name, saved.Name, null, null, saved.Query);
                    var item = SourceItem(src, Icons.SearchFolder, saved.Name, 0, 0);
                    var menu = new ContextMenu();
                    var remove = new MenuItem { Header = T("searchFolder.remove") };
                    remove.Click += (_, _) =>
                    {
                        s.SavedSearches.Remove(saved);
                        App.SettingsStore.Save(s);
                        if (_source?.Key == src.Key) _source = null;
                        RefreshAll();
                    };
                    menu.Items.Add(remove);
                    item.ContextMenu = menu;
                    Add(item);
                }
                var addRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10, Children = { Icons.Glyph(Icons.Add, 12), new UiTextBlock { Text = T("searchFolder.new") } } };
                items.Add(new ListBoxItem { Content = addRow, Tag = new ActionTag(async () => await NewSearchFolder()), Padding = new Thickness(22, 6, 10, 6) });
            }

            // la scelta di prima, se c'è ancora; altrimenti la Posta in arrivo
            if (selected == null)
            {
                var fallback = sources.FirstOrDefault(x => x.Key == "fav:" + FolderKind.Inbox && !s.FavoritesCollapsed)
                               ?? sources.FirstOrDefault(x => x.Kind == FolderKind.Inbox)
                               ?? sources.FirstOrDefault();
                if (fallback != null)
                {
                    _source = fallback;
                    selected = items.FirstOrDefault(i => i.Tag is ListSource ls && ls.Key == fallback.Key);
                }
            }
            else _source = (ListSource)selected.Tag!;

            // l'elenco resta dov'era: rifarlo non deve riportare alla cartella scelta
            var scroll = _folders.Scroll;
            var offset = scroll?.Offset ?? default;
            _rebuilding = true;
            try
            {
                _folders.AutoScrollToSelectedItem = scroll == null;
                _folders.ItemsSource = items;
                _folders.SelectedItem = selected;
                if (scroll != null)
                {
                    _folders.UpdateLayout();
                    scroll.Offset = offset;
                }
            }
            finally { _rebuilding = false; }
        }

        /// <summary>Dice che l'archivio sta solo su questo computer.</summary>
        private static Control LocalMark()
        {
            var mark = new UiTextBlock { Text = T("archive.local"), Classes = { "muted" }, FontSize = 11, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 0, 0) };
            ToolTip.SetTip(mark, T("archive.localTip"));
            return mark;
        }

        /// <summary>Menu di un archivio locale: esporta, rinomina, rimuovi.</summary>
        private ContextMenu ArchiveMenu(Account archive)
        {
            var menu = new ContextMenu();
            void Item(string key, Func<System.Threading.Tasks.Task> action)
            {
                var item = new MenuItem { Header = T(key) };
                item.Click += async (_, _) => await action();
                menu.Items.Add(item);
            }
            Item("archive.export", () => new ExportPstWindow(_mail, archive).ShowDialog(this));
            Item("archive.rename", async () =>
            {
                var taken = _mail.Accounts.Archives.Where(a => a != archive).Select(a => a.DisplayName).ToList();
                if (await new ArchiveNameWindow(archive.DisplayName, taken).ShowDialog<string?>(this) is { } name) _mail.RenameArchive(archive, name);
            });
            Item("archive.remove", async () =>
            {
                int count = _mail.Store.FolderSizes(archive.Id).Values.Sum(v => v.Count);
                if (!await new ConfirmWindow(T("archive.removeTitle"), F("archive.removeText", archive.DisplayName, count.ToString("N0", Languages.Culture)), T("archive.removeButton"),
                        T("archive.removeDetail")).ShowDialog<bool>(this)) return;
                if (_source?.AccountId == archive.Id) _source = null;
                await _mail.RemoveAccountAsync(archive);
            });
            return menu;
        }

        /// <summary>Mostra una cartella (o vista unificata): una ricerca in corso si chiude, come in Outlook.</summary>
        private void OpenSource(ListSource source)
        {
            _source = source;
            if (!string.IsNullOrEmpty(_search.Text))
            {
                _search.Text = "";
                _searchDelay.Stop();
            }
            _collapsedGroups.Clear();
            if (_composer == null) _reading.ShowEmpty();
            LoadMessages(keepSelection: false);
        }

        private async System.Threading.Tasks.Task NewSearchFolder()
        {
            var window = new SearchFolderWindow(_search.Text ?? "");
            var result = await window.ShowDialog<SavedSearch?>(this);
            if (result == null) return;
            App.Settings.SavedSearches.RemoveAll(x => x.Name == result.Name);
            App.Settings.SavedSearches.Add(result);
            App.Settings.SearchFoldersCollapsed = false;
            App.SettingsStore.Save(App.Settings);
            _source = new ListSource("search:" + result.Name, result.Name, null, null, result.Query);
            _search.Text = "";
            RefreshAll();
        }
    }

    /// <summary>Nuova cartella di ricerca: nome e ricerca (con lo stesso linguaggio della casella di ricerca).</summary>
    public sealed class SearchFolderWindow : DockStudio.UI.Windows.DockWindow
    {
        public SearchFolderWindow(string query) : base(AppInfo.Branding)
        {
            Title = DockPost.Text.T("searchFolder.new");
            Icon = AppInfo.Icon;
            var name = new TextBox();
            var text = new TextBox { Text = query, PlaceholderText = "da:anna ha:allegato" };
            var error = Text("", "error");
            error.IsVisible = false;
            void Ok()
            {
                var n = (name.Text ?? "").Trim();
                var q = (text.Text ?? "").Trim();
                if (n.Length == 0 || SearchQuery.Parse(q).IsEmpty) { error.Text = DockPost.Text.T("searchFolder.missing"); error.IsVisible = true; return; }
                Close(new SavedSearch { Name = n.Length > 60 ? n[..60] : n, Query = q });
            }
            SetBody(
                Text(DockPost.Text.T("searchFolder.new"), "heading"),
                Text(DockPost.Text.T("searchFolder.intro"), "muted"),
                Text(DockPost.Text.T("searchFolder.name"), "muted"), name,
                Text(DockPost.Text.T("searchFolder.query"), "muted"), text,
                error,
                Buttons(ButtonFor(DockPost.Text.T("common.cancel"), () => Close(null)), ButtonFor(DockPost.Text.T("searchFolder.create"), Ok, accent: true)));
            Opened += (_, _) => name.Focus();
        }
    }
}
