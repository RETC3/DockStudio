using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using DockStudio.Core.Licensing;
using DockStudio.Core.Suite;
using DockStudio.Core.Updates;
using DockStudio.UI;
using DockStudio.UI.Windows;
using static DockPDF.Text;

namespace DockPDF.Views
{
    /// <summary>
    /// Finestra principale, come un lettore di PDF: in alto le schede (Home, i documenti aperti, gli strumenti),
    /// sotto i menu con le schede delle modalità e la ricerca dei comandi; a sinistra il pannello degli strumenti,
    /// al centro la scheda attiva. Chiudendola DockPDF resta nell'area di notifica (se l'impostazione è attiva).
    /// </summary>
    public sealed partial class MainWindow : Window
    {
        private readonly List<TabEntry> _tabs = new();
        private readonly StackPanel _tabStrip = new() { Orientation = Orientation.Horizontal, Spacing = 2 };
        private readonly ToggleButton _homeTab;
        private readonly Border _tabBar;
        private readonly Border _menuRow;
        private readonly Menu _menu = new() { VerticalAlignment = VerticalAlignment.Center };
        private readonly Dictionary<ToolMode, ToggleButton> _modeButtons = new();
        private readonly Button _update = new() { IsVisible = false, Classes = { "accent" }, Padding = new Thickness(10, 3), FontSize = 12 };
        private readonly ToolsPanel _toolsPanel;
        private readonly ContentControl _host = new();
        private readonly Toast _toast = new();
        private readonly CommandPalette _palette;
        private readonly HomeView _home;
        private readonly StartOptions _start;
        private TabEntry? _active;
        private UpdateInfo? _available;
        private bool _exiting;
        private bool _readMode;
        private List<AppCommand>? _commands;

        /// <summary>Una scheda: la home, un documento o uno strumento (Unisci, Dividi…).</summary>
        private sealed class TabEntry
        {
            public required Control Content { get; init; }
            public DocumentTab? Document { get; init; }
            public Workspace? Tool { get; init; }
            public Control? Header { get; set; }
            public TextBlock? Label { get; set; }
            public bool IsHome => Document == null && Tool == null;
            public Workspace? Workspace => Document?.Editor ?? Tool;
        }

        public MainWindow(StartOptions start)
        {
            _start = start;
            Classes.Add("dock");
            Title = "DockPDF";
            Icon = AppInfo.Icon;
            Width = App.Settings.Width ?? 1240;
            Height = App.Settings.Height ?? 800;
            MinWidth = 760;
            MinHeight = 500;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;

            _home = new HomeView(this);
            _toolsPanel = new ToolsPanel(this) { IsVisible = App.Settings.ToolsPanelOpen };
            _palette = new CommandPalette(() => Commands().Concat(RecentCommands()));

            // riga 1: home, schede, "Apri", aggiornamento, aiuto, impostazioni
            Chrome.InstallStyles(this);
            _homeTab = new ToggleButton
            {
                Classes = { "flat" },
                Content = new IconGlyph(Icons.Home, 17),
                Padding = new Thickness(9, 6),
                CornerRadius = new CornerRadius(7),
                Background = Brushes.Transparent,
                BorderThickness = new Thickness(0),
                VerticalAlignment = VerticalAlignment.Center,
            };
            ToolTip.SetTip(_homeTab, T("tabs.home"));
            _homeTab.Click += (_, _) => ShowHome();
            var open = new Button
            {
                Content = Ui.Row(6, new IconGlyph(Icons.Plus, 15), new TextBlock { Text = T("tabs.open") }),
                Background = Brushes.Transparent,
                BorderThickness = new Thickness(0),
                Padding = new Thickness(10, 5),
                VerticalAlignment = VerticalAlignment.Center,
            };
            ToolTip.SetTip(open, T("cmd.open") + " (Ctrl+O)");
            open.Click += (_, _) => PickAndOpen();
            _update.Click += (_, _) => { if (_available != null) ShowUpdate(_available); };
            var help = Chrome.IconButton(Icons.Help, T("cmd.shortcuts"), ShowShortcuts, 16, 6);
            var radial = Chrome.IconButton(Icons.Grip, T("menu.radial"), () => App.Current?.ShowRadial(), 16, 6);
            var settings = Chrome.IconButton(Icons.Gear, T("tabs.settings"), () => { }, 16, 6);
            settings.Flyout = BuildSettingsMenu();
            var right = Ui.Row(2, _update, radial, help, settings);
            var tabsScroll = new ScrollViewer
            {
                Content = Ui.Row(4, _tabStrip, open),
                HorizontalScrollBarVisibility = ScrollBarVisibility.Hidden,
                VerticalScrollBarVisibility = ScrollBarVisibility.Disabled,
            };
            var tabRow = new DockPanel { Margin = new Thickness(6, 4, 8, 0) };
            DockPanel.SetDock(_homeTab, Dock.Left);
            DockPanel.SetDock(right, Dock.Right);
            tabRow.Children.Add(_homeTab);
            tabRow.Children.Add(right);
            tabRow.Children.Add(tabsScroll);
            _tabBar = new Border { Child = tabRow, MinHeight = 40 };
            _tabBar.Bind(Border.BackgroundProperty, _tabBar.GetResourceObservable("DockBackground"));

            // riga 2: menu, modalità, ricerca dei comandi, informazioni, salva, stampa
            _menuRow = BuildMenuRow();

            // corpo: pannello degli strumenti, scheda attiva, avvisi e ricerca dei comandi sopra
            var body = new DockPanel();
            DockPanel.SetDock(_toolsPanel, Dock.Left);
            body.Children.Add(_toolsPanel);
            body.Children.Add(_host);
            var layers = new Panel { Children = { body, _toast, _palette } };

            var root = new DockPanel();
            DockPanel.SetDock(_tabBar, Dock.Top);
            DockPanel.SetDock(_menuRow, Dock.Top);
            root.Children.Add(_tabBar);
            root.Children.Add(_menuRow);
            root.Children.Add(layers);
            Content = root;

            ShowHome();
            SetMode(ToolMode.AllTools);
            RebuildMenu();

            // PDF trascinati sulla finestra: una scheda ciascuno; immagini → Da immagini a PDF
            Pick.AcceptDrops(this, p => Pick.IsPdf(p) || Pick.IsImage(p), OpenFiles);
            AddHandler(KeyDownEvent, OnKeyDown, Avalonia.Interactivity.RoutingStrategies.Tunnel);

            Opened += (_, _) =>
            {
                if (_start.Tool != null) OpenTool(_start.Tool.Value, _start.Files);
                else if (_start.Files.Count > 0) OpenFiles(_start.Files);
                if (_start.Automatic) StartAutomatic();
            };
            Closing += OnClosing;
        }

        /// <summary>Lo strumento o il documento della scheda attiva, o null sulla home.</summary>
        internal Workspace? Current => _active?.Workspace;

        /// <summary>La scheda del documento attiva, se è un documento.</summary>
        internal DocumentTab? ActiveDocument => _active?.Document;

        internal EditorWorkspace? ActiveEditor => _active?.Document?.Editor;

        public ToolMode Mode { get; private set; } = ToolMode.AllTools;

        // ---- Righe in alto ------------------------------------------------------------------------------

        private Border BuildMenuRow()
        {
            var modes = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 2, Margin = new Thickness(14, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
            foreach (var (mode, key) in new[] { (ToolMode.AllTools, "mode.allTools"), (ToolMode.Edit, "mode.edit"), (ToolMode.Convert, "mode.convert"), (ToolMode.Sign, "mode.sign") })
            {
                var b = new ToggleButton
                {
                    Classes = { "flat" },
                    Content = T(key),
                    Background = Brushes.Transparent,
                    BorderThickness = new Thickness(0),
                    Padding = new Thickness(11, 6),
                    CornerRadius = new CornerRadius(6),
                    FontWeight = FontWeight.Medium,
                };
                b.Click += (_, _) => SetMode(mode);
                _modeButtons[mode] = b;
                modes.Children.Add(b);
            }
            var separator = Chrome.Rule(vertical: true);
            separator.Height = 22;
            separator.Margin = new Thickness(10, 0, 0, 0);

            var search = new Button
            {
                Content = new DockPanel
                {
                    Width = 250,
                    Children =
                    {
                        new TextBlock { Text = "Ctrl+K", Classes = { "muted" }, FontSize = 11, VerticalAlignment = VerticalAlignment.Center, [DockPanel.DockProperty] = Dock.Right },
                        Ui.Row(8, new IconGlyph(Icons.Search, 15), new TextBlock { Text = T("palette.button"), Classes = { "muted" } }),
                    },
                },
                Padding = new Thickness(12, 5),
                CornerRadius = new CornerRadius(16),
                BorderThickness = new Thickness(1),
                VerticalAlignment = VerticalAlignment.Center,
            };
            search.Bind(BackgroundProperty, search.GetResourceObservable("DockBackground"));
            search.Bind(BorderBrushProperty, search.GetResourceObservable("DockLine"));
            search.Click += (_, _) => _palette.Show();
            var info = Chrome.IconButton(Icons.Info, T("cmd.properties"), () => ShowProperties(), 17, 7);
            var save = Chrome.IconButton(Icons.Save, T("cmd.save"), () => _ = SaveActiveAsync(), 17, 7);
            var print = Chrome.IconButton(Icons.Print, T("cmd.print"), () => _ = PrintAsync(), 17, 7);
            var right = Ui.Row(4, search, info, save, print);

            var row = new DockPanel { Margin = new Thickness(8, 4, 10, 4) };
            DockPanel.SetDock(_menu, Dock.Left);
            DockPanel.SetDock(separator, Dock.Left);
            DockPanel.SetDock(modes, Dock.Left);
            DockPanel.SetDock(right, Dock.Right);
            row.Children.Add(_menu);
            row.Children.Add(separator);
            row.Children.Add(modes);
            row.Children.Add(right);
            row.Children.Add(new Border());
            var border = new Border { Child = row, BorderThickness = new Thickness(0, 1, 0, 1) };
            return Chrome.Surface(border);
        }

        // ---- Schede -------------------------------------------------------------------------------------

        private Control TabHeader(TabEntry entry, string icon, string title)
        {
            var label = new TextBlock { Text = title, VerticalAlignment = VerticalAlignment.Center, MaxWidth = 200, TextTrimming = TextTrimming.CharacterEllipsis };
            var close = new Button
            {
                Content = new IconGlyph(Icons.Close, 11),
                Padding = new Thickness(4),
                Background = Brushes.Transparent,
                BorderThickness = new Thickness(0),
                CornerRadius = new CornerRadius(4),
                VerticalAlignment = VerticalAlignment.Center,
            };
            ToolTip.SetTip(close, T("cmd.closeTab") + " (Ctrl+W)");
            close.Click += (_, _) => _ = CloseTabAsync(entry);
            var content = Ui.Row(8, new IconGlyph(icon, 15) { Stroke = Chrome.AccentBrush }, label, close);
            var header = new Border
            {
                Child = content,
                Padding = new Thickness(12, 6, 6, 6),
                CornerRadius = new CornerRadius(8, 8, 0, 0),
                Cursor = new Cursor(StandardCursorType.Hand),
                Background = Brushes.Transparent,
                Margin = new Thickness(0, 2, 0, 0),
            };
            header.PointerPressed += (_, e) =>
            {
                var point = e.GetCurrentPoint(header).Properties;
                if (point.IsMiddleButtonPressed) _ = CloseTabAsync(entry);
                else if (point.IsLeftButtonPressed) Activate(entry);
            };
            ToolTip.SetTip(header, entry.Document?.Editor.FilePath ?? title);
            entry.Label = label;
            entry.Header = header;
            return header;
        }

        private void AddTab(TabEntry entry, string icon, string title)
        {
            _tabs.Add(entry);
            _tabStrip.Children.Add(TabHeader(entry, icon, title));
            Activate(entry);
        }

        private void Activate(TabEntry entry)
        {
            _active = entry;
            _host.Content = entry.Content;
            _homeTab.IsChecked = entry.IsHome;
            foreach (var t in _tabs)
                if (t.Header is Border b)
                {
                    bool on = t == entry;
                    if (on) b.Bind(Border.BackgroundProperty, b.GetResourceObservable("DockSurface"));
                    else b.Background = Brushes.Transparent;
                    if (t.Label != null) t.Label.FontWeight = on ? FontWeight.SemiBold : FontWeight.Normal;
                }
            if (entry.Document is { } doc)
            {
                doc.SetReadMode(_readMode);
                Dispatcher.UIThread.Post(() => doc.Editor.Focus(), DispatcherPriority.Background);
            }
            UpdateTitle();
            _toolsPanel.Rebuild(Mode, entry.Document);
        }

        public void ShowHome()
        {
            var home = _tabs.FirstOrDefault(t => t.IsHome);
            if (home == null)
            {
                home = new TabEntry { Content = _home };
                _tabs.Insert(0, home);
            }
            _home.Rebuild();
            Activate(home);
        }

        private void UpdateTitle()
        {
            foreach (var t in _tabs)
                if (t.Label != null && t.Document != null) t.Label.Text = t.Document.Title;
            Title = _active?.Document is { } d && d.Editor.HasDocument ? $"{d.Title} — DockPDF"
                : _active?.Tool is { } tool ? $"{Tools.Name(tool.Tool)} — DockPDF"
                : "DockPDF";
        }

        /// <summary>Chiude la scheda (se il documento ha modifiche non salvate, chiede prima).</summary>
        private async Task<bool> CloseTabAsync(TabEntry entry)
        {
            if (entry.IsHome) return false;
            if (entry.Document is { } doc && doc.Editor.HasChanges)
            {
                Activate(entry);
                var answer = await new SaveChangesWindow(doc.Editor.FileName ?? "").ShowDialog<bool?>(this);
                if (answer == null) return false;
                if (answer == true && !await doc.Editor.SaveAsync()) return false;
            }
            int index = _tabs.IndexOf(entry);
            _tabs.Remove(entry);
            if (entry.Header != null) _tabStrip.Children.Remove(entry.Header);
            (entry.Workspace as IDisposable)?.Dispose();
            if (_active == entry)
            {
                var next = _tabs.Where(t => !t.IsHome).ElementAtOrDefault(Math.Max(0, index - 2)) ?? _tabs.LastOrDefault(t => !t.IsHome);
                if (next != null) Activate(next);
                else ShowHome();
            }
            return true;
        }

        public async Task<bool> CloseAllAsync()
        {
            foreach (var t in _tabs.Where(t => !t.IsHome).ToList())
                if (!await CloseTabAsync(t)) return false;
            return true;
        }

        private void CycleTab(int step)
        {
            if (_tabs.Count == 0 || _active == null) return;
            int i = _tabs.IndexOf(_active);
            Activate(_tabs[((i + step) % _tabs.Count + _tabs.Count) % _tabs.Count]);
        }

        // ---- Documenti e strumenti ----------------------------------------------------------------------

        private DocumentTab NewDocumentTab(PdfTool tool = PdfTool.Edit)
        {
            var doc = new DocumentTab(this, tool);
            var entry = new TabEntry { Content = doc, Document = doc };
            doc.TitleChanged += () =>
            {
                UpdateTitle();
                if (_active == entry) _toolsPanel.Rebuild(Mode, doc);
            };
            AddTab(entry, Icons.File, doc.Title);
            return doc;
        }

        /// <summary>Apre i PDF in schede (uno già aperto si porta davanti); le immagini vanno in "Da immagini a PDF".</summary>
        public void OpenFiles(IReadOnlyList<string> files)
        {
            foreach (var pdf in files.Where(Pick.IsPdf)) _ = OpenDocumentAsync(pdf);
            var images = files.Where(Pick.IsImage).ToList();
            if (images.Count > 0) OpenTool(PdfTool.ImagesToPdf, images);
        }

        public async Task<DocumentTab?> OpenDocumentAsync(string path)
        {
            string full;
            try { full = Path.GetFullPath(path); } catch (Exception) { return null; }
            var existing = _tabs.FirstOrDefault(t => t.Document?.Editor.FilePath is { } p && string.Equals(p, full, StringComparison.OrdinalIgnoreCase));
            if (existing != null)
            {
                Activate(existing);
                return existing.Document;
            }
            // una scheda vuota (aperta da "Modifica" senza file) si riusa
            var doc = _active?.Document is { } a && !a.Editor.HasDocument ? a : NewDocumentTab();
            await doc.Editor.LoadAsync(full, confirm: false);
            if (!doc.Editor.HasDocument && _tabs.FirstOrDefault(t => t.Document == doc) is { } failed)
            {
                // file non leggibile o password annullata: la scheda vuota si chiude
                await CloseTabAsync(failed);
                return null;
            }
            return doc;
        }

        /// <summary>Sceglie uno o più PDF e li apre.</summary>
        public async void PickAndOpen()
        {
            var files = await Pick.Files(this, T("editor.openTitle"), true, Pick.PdfFiles);
            if (files.Count > 0) OpenFiles(files);
        }

        /// <summary>
        /// Apre lo strumento. Modifica e Firma lavorano sul documento della scheda attiva (o su quello indicato,
        /// in una scheda); gli altri si aprono in una scheda loro, con il documento attivo già caricato.
        /// </summary>
        public void OpenTool(PdfTool tool, IReadOnlyList<string>? files = null)
        {
            if (!Tools.IsReady(tool)) return;
            if (tool is PdfTool.Edit or PdfTool.Sign or PdfTool.Comment)
            {
                SetMode(tool switch { PdfTool.Edit => ToolMode.Edit, PdfTool.Comment => ToolMode.Comment, _ => ToolMode.Sign });
                if (tool == PdfTool.Comment && ActiveDocument is { } current && current.Editor.HasDocument) current.ShowPanel(SidePanel.Comments, toggle: false);
                var pdfs = files?.Where(Pick.IsPdf).ToList() ?? new List<string>();
                if (pdfs.Count > 0)
                {
                    foreach (var pdf in pdfs) _ = OpenDocumentAsync(pdf);
                    return;
                }
                if (_active?.Document == null)
                {
                    var doc = NewDocumentTab(tool);
                    if (tool == PdfTool.Sign) doc.Editor.Editing = true;
                }
                return;
            }

            // il documento attivo (salvato) va allo strumento, se non se ne indicano altri
            if ((files == null || files.Count == 0) && ActiveEditor is { HasDocument: true } editor && editor.FilePath is { } path && tool != PdfTool.ImagesToPdf)
                files = new[] { path };

            var entry = _tabs.FirstOrDefault(t => t.Tool?.Tool == tool);
            if (entry == null)
            {
                Workspace workspace = tool switch
                {
                    PdfTool.Organize or PdfTool.Merge => new PagesWorkspace(this, tool),
                    PdfTool.Split => new SplitWorkspace(this),
                    PdfTool.ImagesToPdf => new ImagesWorkspace(this),
                    PdfTool.PdfToImages => new ExportWorkspace(this),
                    PdfTool.Protect => new ProtectWorkspace(this, protect: true),
                    PdfTool.Compress => new CompressWorkspace(this),
                    PdfTool.Ocr => new OcrWorkspace(this),
                    _ => new ProtectWorkspace(this, protect: false),
                };
                workspace.Margin = new Thickness(18, 14, 18, 12);
                var host = new Border { Child = workspace };
                host.Bind(Border.BackgroundProperty, host.GetResourceObservable("DockBackground"));
                entry = new TabEntry { Content = host, Tool = workspace };
                AddTab(entry, Icons.Grip, Tools.Name(tool));
                SetStatus(Tools.Description(tool));
            }
            else
            {
                Activate(entry);
            }
            if (files is { Count: > 0 }) _ = entry.Tool!.AddFilesAsync(files);
        }

        /// <summary>Cambia la modalità (Tutti gli strumenti, Modifica, Converti, Firma).</summary>
        public void SetMode(ToolMode mode)
        {
            Mode = mode;
            foreach (var (m, b) in _modeButtons) b.IsChecked = m == mode;
            if (!_toolsPanel.IsVisible && !_readMode) ToggleToolsPanel();
            if (ActiveEditor is { } editor)
            {
                // uscendo dalla preparazione del modulo si torna a compilare
                if (mode != ToolMode.Form && EditorWorkspace.IsFormTool(editor.ActiveTool)) editor.SetTool(EditTool.Select, ask: false);
                editor.Editing = mode is ToolMode.Edit or ToolMode.Sign or ToolMode.Comment or ToolMode.Form || editor.ActiveTool is not (EditTool.Select or EditTool.Hand);
            }
            _toolsPanel.Rebuild(mode, _active?.Document);
        }

        /// <summary>Prepara un modulo: i campi del documento si scelgono, spostano e aggiungono.</summary>
        public void OpenFormMode()
        {
            if (ActiveEditor is { HasDocument: true } editor)
            {
                editor.SetTool(EditTool.FormSelect, ask: false);
                SetMode(ToolMode.Form);
                if (!editor.HasDesignFields) ShowToast(T("form.emptyHint"));
                return;
            }
            SetMode(ToolMode.Form);
            if (_active?.Document == null) NewDocumentTab(PdfTool.Sign);
        }

        /// <summary>Crea un ID digitale fatto da sé (file .pfx con password).</summary>
        public async System.Threading.Tasks.Task CreateDigitalIdAsync()
        {
            var window = new CreateIdWindow();
            var cert = await window.ShowDialog<System.Security.Cryptography.X509Certificates.X509Certificate2?>(this);
            if (cert == null || window.CreatedPath == null) return;
            ShowToast(F("digitalId.created", System.IO.Path.GetFileName(window.CreatedPath)), revealPath: window.CreatedPath);
            cert.Dispose();
        }

        /// <summary>Il documento ha cambiato strumento o stato: il pannello a sinistra si aggiorna.</summary>
        internal void ToolsPanelChanged(DocumentTab doc)
        {
            if (_active?.Document == doc) _toolsPanel.Rebuild(Mode, doc);
        }

        public void ToggleToolsPanel()
        {
            _toolsPanel.IsVisible = !_toolsPanel.IsVisible;
            App.Settings.ToolsPanelOpen = _toolsPanel.IsVisible;
        }

        /// <summary>Solo le pagine (Ctrl+H); Esc torna indietro.</summary>
        public void ToggleReadMode() => SetReadMode(!_readMode);

        private void SetReadMode(bool on)
        {
            _readMode = on;
            _tabBar.IsVisible = !on;
            _menuRow.IsVisible = !on;
            _toolsPanel.IsVisible = !on && App.Settings.ToolsPanelOpen;
            ActiveDocument?.SetReadMode(on);
            if (on) ShowToast(T("reader.readModeHint"));
        }

        private void ToggleFullScreen()
        {
            bool full = WindowState != WindowState.FullScreen;
            WindowState = full ? WindowState.FullScreen : WindowState.Normal;
            SetReadMode(full);
        }

        // ---- Messaggi -----------------------------------------------------------------------------------

        /// <summary>Un suggerimento o un messaggio breve, in basso al centro.</summary>
        public void SetStatus(string text) => _toast.Show(text);

        /// <summary>L'ultimo messaggio mostrato in basso (per i controlli automatici).</summary>
        internal string LastMessage => _toast.Message;

        /// <summary>Esito di un'operazione: un PDF si può aprire in una scheda, gli altri file mostrare nella cartella.</summary>
        public void ShowToast(string message, bool error = false, string? path = null, string? revealPath = null)
        {
            if (path != null && Pick.IsPdf(path) && File.Exists(path) && !_tabs.Any(t => string.Equals(t.Document?.Editor.FilePath, path, StringComparison.OrdinalIgnoreCase)))
                _toast.Show(message, error, T("result.open"), () => OpenFiles(new[] { path }), path);
            else
                _toast.Show(message, error, revealPath: revealPath ?? path);
        }

        /// <summary>Un errore non previsto: un messaggio (la segnalazione parte a parte, se scelta).</summary>
        internal void ShowError(Exception ex) => ShowToast(F("status.unexpected", ex.Message), error: true);

        /// <summary>
        /// Chiede la password di un PDF protetto e la prova; null se si annulla.
        /// </summary>
        public async Task<string?> AskPassword(string path)
        {
            bool wrong = false;
            while (true)
            {
                var password = await new PasswordWindow(Path.GetFileName(path), wrong).ShowDialog<string?>(this);
                if (password == null) return null;
                try
                {
                    using var _ = Engine.PdfFile.Open(path, password);
                    return password;
                }
                catch (Engine.PdfPasswordException)
                {
                    wrong = true;
                }
            }
        }

        // ---- Salvataggio, stampa, proprietà -------------------------------------------------------------

        private async Task SaveActiveAsync()
        {
            if (ActiveEditor is { HasDocument: true } editor) await editor.SaveAsync();
        }

        public void ShowProperties()
        {
            if (ActiveEditor is not { HasDocument: true } editor) return;
            _ = new PropertiesWindow(editor).ShowDialog(this);
        }

        public async Task PrintAsync()
        {
            if (ActiveEditor is not { HasDocument: true } editor || !OperatingSystem.IsWindows()) return;
            var job = await new PrintWindow(editor.FileName ?? "", editor.PageCount, editor.CurrentPage).ShowDialog<Platform.PrintJob?>(this);
            if (job == null) return;
            // le modifiche non ancora salvate non si stampano: si avvisa
            if (editor.HasChanges) ShowToast(T("print.unsavedNote"));
            var document = editor.Document;
            var name = editor.FileName ?? "DockPDF";
            int total = job.Pages.Count * Math.Max(1, job.Copies);
            SetStatus(F("print.sending", 0, total));
            try
            {
                bool done = await Task.Run(() => Platform.Printing.Print(document, name, job,
                    n => Dispatcher.UIThread.Post(() => SetStatus(F("print.sending", n, total))), default));
                ShowToast(done ? F("print.done", total, job.Printer) : T("print.canceled"));
            }
            catch (Exception ex)
            {
                ShowToast(F("print.error", ex.Message), error: true);
            }
        }

        // ---- Chiusura -----------------------------------------------------------------------------------

        private async void ExitApp()
        {
            if (_tabs.Any(t => t.Document?.Editor.HasChanges == true))
            {
                Show();
                if (!await CloseAllAsync()) return;
            }
            _exiting = true;
            if (App.Current is { } app) app.Exit();
            else Close();
        }

        /// <summary>
        /// Chiudere la finestra con l'area di notifica attiva la nasconde soltanto (i documenti restano aperti).
        /// La prima volta si spiega dove trovare DockPDF (e si può scegliere di chiuderlo del tutto).
        /// </summary>
        private async void OnClosing(object? sender, WindowClosingEventArgs e)
        {
            if (WindowState == WindowState.Normal)
            {
                App.Settings.Width = Width;
                App.Settings.Height = Height;
            }
            if (_exiting) return;
            if (!App.Settings.KeepInTray || App.Current == null)
            {
                if (_tabs.Any(t => t.Document?.Editor.HasChanges == true))
                {
                    e.Cancel = true;
                    if (await CloseAllAsync())
                    {
                        _exiting = true;
                        Close();
                    }
                }
                return;
            }
            e.Cancel = true;
            if (!App.Settings.TrayHintShown)
            {
                App.Settings.TrayHintShown = true;
                App.SettingsStore.Save(App.Settings);
                bool stay = await new ConfirmWindow(T("trayHint.title"), T(App.LauncherInstalled ? "trayHint.bodyLauncher" : "trayHint.body"), T("trayHint.stay"), T("trayHint.exit"))
                    .ShowDialog<bool>(this);
                if (!stay)
                {
                    ExitApp();
                    return;
                }
            }
            if (_readMode) SetReadMode(false);
            Hide();
        }

        // ---- Avvio, privacy e statistiche ----------------------------------------------------------------

        /// <summary>Quello che DockPDF fa da solo all'apertura: scelta sulla privacy, aggiornamenti, minuti d'uso.</summary>
        private async void StartAutomatic()
        {
            if (!App.Settings.PrivacyChoiceMade)
            {
                if (Shell.TakeInstallerPrivacyChoice() is { } choice) App.ApplyPrivacy(choice.Usage, choice.Errors);
                else await AskPrivacy();
            }
            CheckForUpdates(manual: false);
            StartUsageTimer();
        }

        /// <summary>"Aiutaci a migliorare": al primo avvio (se l'installer non l'ha già chiesto) e dal menu.</summary>
        private async Task AskPrivacy()
        {
            var s = App.Settings;
            var window = new PrivacyWindow(AppInfo.Branding, s.PrivacyChoiceMade && s.SendUsageStats, s.PrivacyChoiceMade && s.SendErrorReports)
            {
                Icon = AppInfo.Icon,
            };
            // Chiudere la finestra senza confermare vale come "nessuna delle due".
            window.Chosen += App.ApplyPrivacy;
            await window.ShowDialog(this);
        }

        private int _unsavedMinutes;

        /// <summary>
        /// Tempo di utilizzo: ogni minuto con la finestra di DockPDF in primo piano conta un minuto (solo se le
        /// statistiche sono state scelte). Si salva ogni 5 minuti e alla chiusura.
        /// </summary>
        private void StartUsageTimer()
        {
            var timer = new DispatcherTimer { Interval = TimeSpan.FromMinutes(1) };
            timer.Tick += (_, _) =>
            {
                if (!IsActive || !UsageStats.AddUsageMinute(App.Settings)) return;
                if (++_unsavedMinutes < 5) return;
                _unsavedMinutes = 0;
                App.SettingsStore.Save(App.Settings);
            };
            timer.Start();
            Closed += (_, _) => timer.Stop();
        }

        /// <summary>Statistiche anonime insieme al controllo automatico (al massimo una volta al giorno), se scelte.</summary>
        private static async Task SendUsageStatsAsync()
        {
            var hadId = App.Settings.InstallId;
            bool sent = await AppInfo.Usage.SendAsync(App.Settings, Shell.IsInstalled);
            if (sent || App.Settings.InstallId != hadId) App.SettingsStore.Save(App.Settings); // minuti azzerati o codice nuovo
        }

        // ---- Aggiornamenti ------------------------------------------------------------------------------

        /// <summary>
        /// Cerca una nuova versione. Automatico: al massimo una volta al giorno, in silenzio; se c'è, compare il
        /// pulsante "Aggiorna". Dal menu: sempre, con l'esito in basso.
        /// </summary>
        private async void CheckForUpdates(bool manual)
        {
            if (!manual && App.Settings.LastUpdateCheck is DateTime last && DateTime.UtcNow - last < TimeSpan.FromHours(20)) return;
            if (manual) SetStatus(T("update.checking"));
            try
            {
                var update = await AppInfo.Updates.CheckAsync();
                App.Settings.LastUpdateCheck = DateTime.UtcNow;
                App.SettingsStore.Save(App.Settings);
                if (!manual) _ = SendUsageStatsAsync();
                _available = update;
                _update.IsVisible = update != null;
                if (update != null)
                {
                    _update.Content = F("update.button", update.Version.ToString(3));
                    if (manual) ShowUpdate(update);
                }
                else if (manual)
                {
                    SetStatus(F("update.none", AppInfo.Updates.CurrentVersion.ToString(3)));
                }
            }
            catch (Exception ex)
            {
                // Senza internet o con il sito irraggiungibile: in automatico non si disturba.
                if (manual) ShowToast(F("update.failed", ex.Message), error: true);
            }
        }

        private void ShowUpdate(UpdateInfo update)
        {
            Action<string>? launch = Shell.IsInstalled
                ? setup =>
                {
                    Shell.LaunchUpdate(setup);
                    // L'installer aspetta che DockPDF sia chiuso, poi lo riapre.
                    _exiting = true;
                    App.Current?.Exit();
                }
                : null; // versione portatile: solo il link alla pagina
            var window = new UpdateWindow(AppInfo.Branding, AppInfo.Updates, update, launch) { Icon = AppInfo.Icon };
            window.ShowDialog(this);
        }

        private void ShowAbout()
        {
            var licenses = new LicenseManager(AppInfo.Identity.Name);
            var check = licenses.Check();
            var window = new AboutWindow(AppInfo.Branding, AppInfo.Version, portable: false, check,
                new SuiteRegistry().Installed(),
                openLicense: () =>
                {
                    var lw = new LicenseWindow(AppInfo.Branding, licenses) { Icon = AppInfo.Icon };
                    lw.Show(licenses.Check());
                }) { Icon = AppInfo.Icon };
            window.ShowDialog(this);
        }
    }

    /// <summary>
    /// "Salvare le modifiche?" alla chiusura di un documento: true = salva, false = non salvare, null = annulla.
    /// </summary>
    public sealed class SaveChangesWindow : DockWindow
    {
        public SaveChangesWindow(string fileName) : base(AppInfo.Branding)
        {
            Title = T("save.title");
            Icon = AppInfo.Icon;
            SetBody(
                Text(T("save.title"), "heading"),
                Text(F("save.body", fileName)),
                Buttons(
                    ButtonFor(T("common.cancel"), () => Close(null)),
                    ButtonFor(T("save.discard"), () => Close(false)),
                    ButtonFor(T("save.save"), () => Close(true), accent: true)));
        }
    }
}
