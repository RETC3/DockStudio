using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using static DockPDF.Text;

namespace DockPDF.Views
{
    /// <summary>
    /// La home: benvenuto, strumenti consigliati, strumenti e cartelle fissati, file recenti. I PDF si aprono
    /// anche trascinandoli qui.
    /// </summary>
    public sealed class HomeView : ScrollViewer
    {
        private static readonly PdfTool[] Recommended = { PdfTool.Organize, PdfTool.Edit, PdfTool.Sign, PdfTool.Compress, PdfTool.Protect };

        private readonly MainWindow _main;
        private readonly StackPanel _panel = new() { Spacing = 6, Margin = new Thickness(36, 28, 36, 36), MaxWidth = 1120 };

        public HomeView(MainWindow main)
        {
            _main = main;
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled;
            Content = _panel;
            this.Bind(BackgroundProperty, this.GetResourceObservable("DockBackground"));
            RecentFiles.Changed += Rebuild;
            DetachedFromVisualTree += (_, _) => RecentFiles.Changed -= Rebuild;
            AttachedToVisualTree += (_, _) => { RecentFiles.Changed -= Rebuild; RecentFiles.Changed += Rebuild; };
            Rebuild();
        }

        public void Rebuild()
        {
            _panel.Children.Clear();
            _panel.Children.Add(new TextBlock { Text = T("home.welcome"), Classes = { "title" }, FontSize = 26 });
            _panel.Children.Add(new TextBlock { Text = T("home.subtitle"), Classes = { "muted" }, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 14) });

            // strumenti consigliati e "Apri file"
            var cards = new WrapPanel { Orientation = Orientation.Horizontal };
            foreach (var tool in Recommended) cards.Children.Add(ToolCard(tool));
            cards.Children.Add(OpenCard());
            _panel.Children.Add(Card(T("home.recommended"), cards));

            // strumenti fissati
            var pinned = App.Settings.PinnedTools.Select(Tools.Parse).OfType<PdfTool>().ToList();
            var pinMenu = new MenuFlyout();
            foreach (var tool in Tools.All)
            {
                bool on = pinned.Contains(tool);
                var item = new MenuItem { Header = Tools.Name(tool), ToggleType = MenuItemToggleType.CheckBox, IsChecked = on };
                item.Click += (_, _) => TogglePin(tool);
                pinMenu.Items.Add(item);
            }
            var pinButton = HeaderButton(Icons.Pin, T("home.pinTool"), () => { });
            pinButton.Flyout = pinMenu;
            Control pinnedBody = pinned.Count == 0
                ? Muted(T("home.pinnedEmpty"))
                : Wrap(pinned.Select(ToolCard));
            _panel.Children.Add(SectionTitle(T("home.pinned"), pinButton));
            _panel.Children.Add(pinnedBody);

            // cartelle fissate, con i PDF più recenti che contengono
            _panel.Children.Add(SectionTitle(T("home.folders"), HeaderButton(Icons.Folder, T("home.pinFolder"), async () =>
            {
                var folder = await Pick.Folder(this, T("home.pinFolder"), App.Settings.LastFolder);
                if (folder == null) return;
                if (!App.Settings.PinnedFolders.Contains(folder, StringComparer.OrdinalIgnoreCase)) App.Settings.PinnedFolders.Add(folder);
                App.SettingsStore.Save(App.Settings);
                Rebuild();
            })));
            if (App.Settings.PinnedFolders.Count == 0) _panel.Children.Add(Muted(T("home.foldersEmpty")));
            foreach (var folder in App.Settings.PinnedFolders.ToList()) _panel.Children.Add(FolderBlock(folder));

            // recenti
            var recent = RecentFiles.All.Where(File.Exists).Take(20).ToList();
            _panel.Children.Add(SectionTitle(T("home.recent"), recent.Count == 0 ? null : HeaderButton(Icons.Trash, T("home.clearRecent"), RecentFiles.Clear)));
            if (recent.Count == 0) _panel.Children.Add(Muted(T("home.recentEmpty")));
            else _panel.Children.Add(FileList(recent, remove: RecentFiles.Remove));
        }

        private void TogglePin(PdfTool tool)
        {
            var key = Tools.Key(tool);
            var list = App.Settings.PinnedTools;
            if (list.Contains(key)) list.Remove(key);
            else list.Add(key);
            App.SettingsStore.Save(App.Settings);
            Rebuild();
        }

        // ---- Pezzi --------------------------------------------------------------------------------------

        private static Border Card(string title, Control body)
        {
            var card = new Border
            {
                CornerRadius = new CornerRadius(12),
                BorderThickness = new Thickness(1),
                Padding = new Thickness(18, 14, 18, 16),
                Margin = new Thickness(0, 4, 0, 18),
                Child = new StackPanel { Spacing = 10, Children = { new TextBlock { Text = title, Classes = { "heading" } }, body } },
            };
            return Chrome.Surface(card);
        }

        private static WrapPanel Wrap(IEnumerable<Control> items)
        {
            var wrap = new WrapPanel { Orientation = Orientation.Horizontal };
            foreach (var c in items) wrap.Children.Add(c);
            return wrap;
        }

        private static TextBlock Muted(string text) => new() { Text = text, Classes = { "muted" }, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 14) };

        private static Control SectionTitle(string text, Control? action)
        {
            var row = new DockPanel { Margin = new Thickness(0, 10, 0, 4) };
            if (action != null)
            {
                DockPanel.SetDock(action, Dock.Right);
                row.Children.Add(action);
            }
            row.Children.Add(new TextBlock { Text = text, Classes = { "heading" }, FontSize = 17, VerticalAlignment = VerticalAlignment.Center });
            return row;
        }

        private static Button HeaderButton(string icon, string text, Action click)
        {
            var b = new Button
            {
                Content = Ui.Row(8, new IconGlyph(icon, 16), new TextBlock { Text = text }),
                Background = Brushes.Transparent,
                BorderThickness = new Thickness(0),
                Padding = new Thickness(8, 4),
            };
            b.Click += (_, _) => click();
            return b;
        }

        private Control ToolCard(PdfTool tool)
        {
            var title = Ui.Row(8, new ToolIcon(tool, 22) { Stroke = ToolsPanel.Color(tool) }, new TextBlock { Text = Tools.Name(tool), FontWeight = FontWeight.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = 150 });
            var body = new TextBlock { Text = Tools.Description(tool), Classes = { "muted" }, FontSize = 12, TextWrapping = TextWrapping.Wrap, MaxHeight = 34, TextTrimming = TextTrimming.CharacterEllipsis };
            var use = new TextBlock { Text = T("home.useNow"), Foreground = Chrome.AccentBrush, FontSize = 13, FontWeight = FontWeight.SemiBold };
            var button = new Button
            {
                Content = new StackPanel { Spacing = 6, Children = { title, body, use } },
                Width = 196,
                Height = 112,
                Margin = new Thickness(0, 0, 10, 10),
                Padding = new Thickness(14, 12),
                HorizontalContentAlignment = HorizontalAlignment.Left,
                VerticalContentAlignment = VerticalAlignment.Top,
                CornerRadius = new CornerRadius(10),
                BorderThickness = new Thickness(1),
                Classes = { "toolCard" },
                Cursor = new Cursor(StandardCursorType.Hand),
            };
            button.Bind(BackgroundProperty, button.GetResourceObservable("DockSurface"));
            button.Bind(BorderBrushProperty, button.GetResourceObservable("DockLine"));
            ToolTip.SetTip(button, Tools.Description(tool));
            button.Click += (_, _) => _main.OpenTool(tool);
            return button;
        }

        private Control OpenCard()
        {
            var button = new Button
            {
                Content = new StackPanel
                {
                    Spacing = 8,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center,
                    Children =
                    {
                        new IconGlyph(Icons.FolderOpen, 26) { HorizontalAlignment = HorizontalAlignment.Center },
                        new TextBlock { Text = T("home.openFile"), FontWeight = FontWeight.SemiBold, HorizontalAlignment = HorizontalAlignment.Center },
                    },
                },
                Width = 196,
                Height = 112,
                Margin = new Thickness(0, 0, 10, 10),
                HorizontalContentAlignment = HorizontalAlignment.Center,
                VerticalContentAlignment = VerticalAlignment.Center,
                CornerRadius = new CornerRadius(10),
                Cursor = new Cursor(StandardCursorType.Hand),
            };
            button.Bind(BackgroundProperty, button.GetResourceObservable("DockBackground"));
            button.Click += (_, _) => _main.PickAndOpen();
            return button;
        }

        private Control FolderBlock(string folder)
        {
            var header = new DockPanel { Margin = new Thickness(0, 4, 0, 2) };
            var unpin = Chrome.IconButton(Icons.Close, T("home.unpinFolder"), () =>
            {
                App.Settings.PinnedFolders.RemoveAll(f => string.Equals(f, folder, StringComparison.OrdinalIgnoreCase));
                App.SettingsStore.Save(App.Settings);
                Rebuild();
            }, 13, 5);
            DockPanel.SetDock(unpin, Dock.Right);
            header.Children.Add(unpin);
            header.Children.Add(Ui.Row(8, new IconGlyph(Icons.Folder, 16), new TextBlock { Text = folder, FontWeight = FontWeight.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis }));
            List<string> files;
            try
            {
                files = Directory.Exists(folder)
                    ? new DirectoryInfo(folder).EnumerateFiles("*.pdf").OrderByDescending(f => f.LastWriteTimeUtc).Take(8).Select(f => f.FullName).ToList()
                    : new List<string>();
            }
            catch (Exception)
            {
                files = new List<string>();
            }
            var block = new StackPanel { Spacing = 2, Margin = new Thickness(0, 0, 0, 12) };
            block.Children.Add(header);
            block.Children.Add(files.Count == 0 ? Muted(T("home.folderEmpty")) : FileList(files, remove: null));
            return block;
        }

        private Control FileList(IReadOnlyList<string> files, Action<string>? remove)
        {
            var list = new StackPanel { Spacing = 0 };
            foreach (var path in files)
            {
                FileInfo info;
                try { info = new FileInfo(path); } catch (Exception) { continue; }
                var name = new TextBlock { Text = info.Name, TextTrimming = TextTrimming.CharacterEllipsis };
                var folder = new TextBlock { Text = info.DirectoryName, Classes = { "muted" }, FontSize = 12, TextTrimming = TextTrimming.CharacterEllipsis };
                var meta = new TextBlock
                {
                    Text = info.Exists ? $"{Chrome.Size(info.Length)}  ·  {info.LastWriteTime:g}" : "",
                    Classes = { "muted" },
                    FontSize = 12,
                    VerticalAlignment = VerticalAlignment.Center,
                    Margin = new Thickness(12, 0),
                };
                var row = new DockPanel();
                if (remove != null)
                {
                    var x = Chrome.IconButton(Icons.Close, T("home.removeRecent"), () => remove(path), 12, 5);
                    DockPanel.SetDock(x, Dock.Right);
                    row.Children.Add(x);
                }
                DockPanel.SetDock(meta, Dock.Right);
                row.Children.Add(meta);
                var icon = new IconGlyph(Icons.File, 20) { Stroke = ToolsPanel.Color(PdfTool.Compress), Margin = new Thickness(0, 0, 12, 0) };
                DockPanel.SetDock(icon, Dock.Left);
                row.Children.Add(icon);
                row.Children.Add(new StackPanel { Children = { name, folder } });
                var button = new Button
                {
                    Content = row,
                    HorizontalAlignment = HorizontalAlignment.Stretch,
                    HorizontalContentAlignment = HorizontalAlignment.Stretch,
                    Background = Brushes.Transparent,
                    BorderThickness = new Thickness(0),
                    Padding = new Thickness(10, 6),
                    CornerRadius = new CornerRadius(6),
                };
                ToolTip.SetTip(button, path);
                button.Click += (_, _) => _main.OpenFiles(new[] { path });
                list.Children.Add(button);
            }
            return list;
        }
    }
}
