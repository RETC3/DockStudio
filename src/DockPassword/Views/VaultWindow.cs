using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using DockPassword.Engine;
using DockStudio.Core.Licensing;
using DockStudio.Core.Suite;
using DockStudio.Core.Updates;
using DockStudio.UI;
using DockStudio.UI.Windows;

namespace DockPassword.Views
{
    /// <summary>
    /// La tabella Titolo, Utente, Password, Note con il campo Cerca. Un clic su utente o password copia;
    /// "Modifica" (o il doppio clic) rende scrivibile la riga, che si salva da sola.
    /// </summary>
    /// <summary>I profili per la tabella: l'elenco, quello aperto e come si apre l'archivio di un profilo.</summary>
    public sealed record ProfileChoice(Profiles All, Profile Active, Func<Profile, Vault> Open);

    public sealed class VaultWindow : Window
    {
        private const string Columns = "1.1*,1.3*,1.8*,1.2*,164";
        private const string Dots = "••••••••";

        private Vault _vault;
        private readonly ProfileChoice? _profiles;
        private readonly Button _profileButton = new();
        private readonly MenuItem _clearAll;
        private readonly Func<string, bool, bool> _copy;
        private readonly Online? _online;
        private readonly Button _update;
        private readonly DispatcherTimer _save = new() { Interval = TimeSpan.FromMilliseconds(500) };
        private readonly DispatcherTimer _idle = new() { Interval = TimeSpan.FromMinutes(5) };
        private readonly ItemsControl _rows;
        private readonly Grid _header;
        private readonly ContentControl _empty = new();
        private readonly TextBlock _status = new() { TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center };
        private readonly Button _undo;
        private VaultEntry? _editing;
        private bool _saveFailed;
        private Action? _undoAction;
        private string _query = "";
        // L'ordine scelto resta finché DockPassword è aperta, anche chiudendo e riaprendo la tabella.
        private static SortBy _sortBy = SortBy.Title;
        private static bool _sortDown;
        private readonly Dictionary<SortBy, Button> _sortButtons = new();

        public TextBox Search { get; }

        /// <param name="vault">L'archivio già aperto.</param>
        /// <param name="copy">Copia negli appunti (testo, è un segreto); false se non riesce.</param>
        /// <param name="online">Aggiornamenti e statistiche; null nei controlli automatici, che non usano internet.</param>
        /// <param name="profiles">I profili; null (nei controlli) per una tabella senza il pulsante dei profili.</param>
        public VaultWindow(Vault vault, Func<string, bool, bool> copy, Online? online = null, ProfileChoice? profiles = null)
        {
            _vault = vault;
            _profiles = profiles;
            Active = profiles?.Active ?? new Profile("", "", Path.GetFileName(vault.FilePath));
            _copy = copy;
            _online = online;
            Title = "DockPassword";
            Icon = AppInfo.Icon;
            Classes.Add("dock");
            WindowDecorations = WindowDecorations.BorderOnly;
            WindowStartupLocation = WindowStartupLocation.Manual;
            Topmost = true;
            Width = 860;
            Height = 480;
            MinWidth = 680;
            MinHeight = 320;

            Search = new TextBox { PlaceholderText = T("search"), MinHeight = 38, VerticalContentAlignment = VerticalAlignment.Center };
            AutomationProperties.SetName(Search, T("search"));
            Search.TextChanged += (_, _) =>
            {
                // L'avviso arriva in ritardo: se la ricerca svuotata da Aggiungi è già applicata, la riga nuova resta aperta.
                if ((Search.Text ?? "") == _query) return;
                if (_editing != null) EndEdit();
                else Refresh();
            };

            var generator = Make(T("generator.button"), OpenGenerator);
            ToolTip.SetTip(generator, T("generator.tip"));
            var add = Make(T("add"), AddEntry);
            add.Classes.Add("accent");
            var more = new Button { Content = T("more") };
            more.Flyout = new MenuFlyout
            {
                Items =
                {
                    Item("import", () => _ = ImportAsync()),
                    Item("export", () => _ = ExportAsync()),
                    (_clearAll = Item("clearAll", () => _ = ClearAllAsync())),
                    new Separator(),
                    Item("menu.checkUpdates", () => _ = CheckUpdatesAsync()),
                    Item("menu.privacy", AskPrivacy),
                    Item("menu.about", ShowAbout),
                },
            };
            _update = Make("", () => { if (_online?.Available is { } update) ShowUpdate(update); });
            _update.Classes.Add("accent");
            var close = Make("✕", Close);
            close.Background = Brushes.Transparent;
            AutomationProperties.SetName(close, T("close"));
            ToolTip.SetTip(close, T("close"));
            foreach (var b in new[] { _update, generator, add, more, close }) b.MinHeight = 38;

            _profileButton.MinHeight = 38;
            _profileButton.MaxWidth = 200;
            _profileButton.IsVisible = profiles != null;
            var top = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,Auto,*,Auto,Auto,Auto,Auto,Auto"), ColumnSpacing = 8, Background = Brushes.Transparent };
            Place(top, new DockMascot { Width = 38, Height = 38, Animated = false }, _profileButton, Search, generator, _update, add, more, close);
            // Senza barra del titolo, la finestra si sposta prendendola dalla riga in alto.
            top.PointerPressed += (_, e) => { if (e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) BeginMoveDrag(e); };

            _header = new Grid { ColumnDefinitions = new ColumnDefinitions(Columns), ColumnSpacing = 8, Margin = new Thickness(10, 12, 10, 6) };
            Place(_header, SortButton(SortBy.Title, "col.title"), SortButton(SortBy.User, "col.user"), Label("col.password"), SortButton(SortBy.Notes, "col.notes"));
            ShowSort();

            _rows = new ItemsControl
            {
                ItemsPanel = new FuncTemplate<Panel?>(() => new VirtualizingStackPanel()),
                ItemTemplate = new FuncDataTemplate<VaultEntry>((entry, _) => entry == null ? null : Row(entry)),
            };
            var list = new Panel { Children = { new ScrollViewer { Content = _rows, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled }, _empty } };

            _undo = Make(T("undo"), () =>
            {
                var action = _undoAction;
                Say("");
                action?.Invoke();
            });
            AutomationProperties.SetLiveSetting(_status, AutomationLiveSetting.Polite);
            var bottom = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), MinHeight = 36, Margin = new Thickness(10, 8, 10, 0) };
            Place(bottom, _status, _undo);

            var layout = new Grid { RowDefinitions = new RowDefinitions("Auto,Auto,*,Auto"), Margin = new Thickness(14) };
            Control[] parts = { top, _header, list, bottom };
            for (int i = 0; i < parts.Length; i++)
            {
                Grid.SetRow(parts[i], i);
                layout.Children.Add(parts[i]);
            }
            Content = layout;

            _save.Tick += (_, _) => SaveNow();
            // Con una finestra aperta sopra (per esempio un aggiornamento che si scarica) non ci si chiude.
            _idle.Tick += (_, _) => { if (OwnedWindows.Count == 0) Close(); };
            _idle.Start();
            AddHandler(PointerMovedEvent, (_, _) => KeepOpen(), RoutingStrategies.Tunnel, handledEventsToo: true);
            AddHandler(KeyDownEvent, (_, _) => KeepOpen(), RoutingStrategies.Tunnel, handledEventsToo: true);
            KeyDown += OnKey;
            Opened += (_, _) => Search.Focus();
            Closing += (_, _) =>
            {
                if (_editing != null) EndEdit();
                if (_save.IsEnabled) SaveNow();
            };
            Closed += (_, _) => { _idle.Stop(); _save.Stop(); };
            if (_online != null)
            {
                _online.Changed += ShowAvailable;
                Closed += (_, _) => _online.Changed -= ShowAvailable;
            }
            ShowAvailable();

            ShowProfile();
            Say(_vault.State == VaultState.Recovered ? T("recovered") : "");
            Refresh();
        }

        // ---- Profili -------------------------------------------------------------------------------------

        /// <summary>Il profilo aperto, con l'archivio appena aperto (l'app lo ricorda per la prossima volta).</summary>
        public event Action<Profile, Vault>? ProfileChanged;

        public Profile Active { get; private set; }

        /// <summary>Le voci del menu dei profili, per i controlli.</summary>
        public IReadOnlyList<string> ProfileMenu => _profileButton.Flyout is MenuFlyout menu
            ? menu.Items.OfType<MenuItem>().Select(i => i.Header as string ?? "").ToList()
            : Array.Empty<string>();

        private void ShowProfile()
        {
            if (_profiles == null) return;
            var label = new TextBlock { Text = Active.Name + "  ▾", TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center };
            _profileButton.Content = label;
            AutomationProperties.SetName(_profileButton, F("profile.button", Active.Name));
            ToolTip.SetTip(_profileButton, F("profile.button", Active.Name));
            var menu = new MenuFlyout();
            foreach (var profile in _profiles.All.All)
            {
                var item = new MenuItem { Header = profile.Name, ToggleType = MenuItemToggleType.Radio, IsChecked = profile.Id == Active.Id };
                item.Click += (_, _) => SwitchTo(profile);
                menu.Items.Add(item);
            }
            menu.Items.Add(new Separator());
            menu.Items.Add(Item("profile.new", () => _ = NewProfileAsync()));
            menu.Items.Add(Item("profile.rename", () => _ = RenameProfileAsync()));
            var delete = Item("profile.delete", () => _ = DeleteProfileAsync());
            // Illeggibile (anche solo occupato da un altro programma): non si sa cosa contiene, quindi non si elimina.
            delete.IsEnabled = _profiles.All.All.Count > 1 && _vault.State != VaultState.Unreadable;
            menu.Items.Add(delete);
            _profileButton.Flyout = menu;
        }

        /// <summary>Apre un altro profilo: la riga in modifica si chiude e si salva nel profilo di prima.</summary>
        public void SwitchTo(Profile profile)
        {
            if (_profiles == null || !SavedBeforeLeaving()) return;
            Active = _profiles.All.Find(profile.Id);
            _vault = _profiles.Open(Active);
            Search.Text = "";
            ShowProfile();
            Say(_vault.State == VaultState.Recovered ? T("recovered") : "");
            Refresh();
            ProfileChanged?.Invoke(Active, _vault);
        }

        private string? NameProblem(string name, IEnumerable<Profile> others) =>
            Profiles.Problem(name, others) is { } problem ? T("profile.name." + problem) : null;

        private async Task NewProfileAsync()
        {
            if (_profiles == null) return;
            var name = await new NameWindow(T("profile.new.title"), T("profile.new.body"), T("profile.create"), "",
                n => NameProblem(n, _profiles.All.All)).ShowDialog<string?>(this);
            if (name == null) return;
            try { SwitchTo(_profiles.All.Create(name)); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { ShowError(F("save.failed", ex.Message)); }
        }

        private async Task RenameProfileAsync()
        {
            if (_profiles == null) return;
            var current = Active;
            var name = await new NameWindow(T("profile.rename.title"), F("profile.rename.body", current.Name), T("profile.rename.confirm"), current.Name,
                n => NameProblem(n, _profiles.All.All.Where(p => p.Id != current.Id))).ShowDialog<string?>(this);
            if (name == null) return;
            try
            {
                _profiles.All.Rename(current, name);
                Active = _profiles.All.Find(current.Id);
                ShowProfile();
                ProfileChanged?.Invoke(Active, _vault);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { ShowError(F("save.failed", ex.Message)); }
        }

        private async Task DeleteProfileAsync()
        {
            if (_profiles == null || _profiles.All.All.Count < 2 || _vault.State == VaultState.Unreadable) return;
            var gone = Active;
            if (!await new ConfirmWindow(F("profile.delete.title", gone.Name), F("profile.delete.body", _vault.Entries.Count),
                    T("profile.delete.confirm")).ShowDialog<bool>(this)) return;
            DeleteProfile(gone);
        }

        /// <summary>Elimina il profilo (senza chiedere: la domanda la fa il menu) e apre quello vicino; Annulla lo rimette.</summary>
        public void DeleteProfile(Profile gone)
        {
            if (_profiles == null || _profiles.All.All.Count < 2) return;
            if (gone.Id == Active.Id && _vault.State == VaultState.Unreadable) return;
            if (gone.Id == Active.Id && !SavedBeforeLeaving()) return;
            int index;
            try { index = _profiles.All.Remove(gone); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                ShowError(F("save.failed", ex.Message));
                return;
            }
            SwitchTo(_profiles.All.All[Math.Min(index, _profiles.All.All.Count - 1)]);
            Say(F("profile.deleted", gone.Name), () =>
            {
                try
                {
                    _profiles.All.Restore(gone, index);
                    SwitchTo(gone);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { ShowError(F("save.failed", ex.Message)); }
            });
        }

        /// <summary>La finestra Genera password, sopra la tabella; una sola alla volta.</summary>
        private void OpenGenerator()
        {
            if (OwnedWindows.OfType<GeneratorWindow>().FirstOrDefault() is { } open)
            {
                open.Activate();
                return;
            }
            if (_editing != null) EndEdit();
            new GeneratorWindow(_copy).ShowDialog(this);
        }

        private async Task ClearAllAsync()
        {
            if (_vault.State == VaultState.Unreadable || _vault.Entries.Count == 0) return;
            if (!await new ConfirmWindow(T("clearAll.title"), F("clearAll.body", _vault.Entries.Count, ProfileName),
                    T("clearAll.confirm")).ShowDialog<bool>(this)) return;
            ClearAll();
        }

        /// <summary>Svuota l'elenco del profilo aperto (senza chiedere: la domanda la fa il menu); Annulla lo rimette.</summary>
        public void ClearAll()
        {
            if (_vault.State == VaultState.Unreadable) return;
            if (_editing != null) EndEdit();
            var vault = _vault;
            var removed = vault.Clear();
            SaveNow();
            Say(F("cleared", removed.Count, ProfileName), () =>
            {
                vault.Restore(removed);
                SaveNow();
                Refresh();
            });
            Refresh();
        }

        private string ProfileName => _profiles != null ? Active.Name : "DockPassword";

        // ---- Finestra ------------------------------------------------------------------------------------

        /// <summary>Si apre accanto alla mascotte, tutta dentro lo schermo: sopra se c'è posto, altrimenti sotto.</summary>
        public void ShowBeside(MascotWindow mascot)
        {
            var screen = Screens.ScreenFromPoint(mascot.Position) ?? Screens.Primary;
            if (screen != null)
            {
                double scale = screen.Scaling;
                Width = Math.Min(Width, screen.WorkingArea.Width / scale);
                Height = Math.Min(Height, screen.WorkingArea.Height / scale);
                int side = (int)(mascot.Mascot.Width * scale);
                Position = Beside(new PixelRect(mascot.Position, new PixelSize(side, side)),
                    new PixelSize((int)(Width * scale), (int)(Height * scale)), screen.WorkingArea, (int)(8 * scale));
            }
            Show();
            Activate();
        }

        public static PixelPoint Beside(PixelRect mascot, PixelSize size, PixelRect area, int gap)
        {
            int y = mascot.Y - gap - size.Height;
            if (y < area.Y) y = mascot.Bottom + gap;
            return new PixelPoint(
                Math.Clamp(mascot.Right - size.Width, area.X, Math.Max(area.X, area.Right - size.Width)),
                Math.Clamp(y, area.Y, Math.Max(area.Y, area.Bottom - size.Height)));
        }

        private void KeepOpen()
        {
            _idle.Stop();
            _idle.Start();
        }

        private void OnKey(object? sender, KeyEventArgs e)
        {
            if (e.Key == Key.Escape)
            {
                if (_editing != null) EndEdit();
                else if (!string.IsNullOrEmpty(Search.Text)) Search.Text = "";
                else Close();
            }
            else if (e.KeyModifiers == KeyModifiers.Control && e.Key == Key.F) Search.Focus();
            else if (e.KeyModifiers == KeyModifiers.Control && e.Key == Key.N) AddEntry();
            else if (e.KeyModifiers == KeyModifiers.Control && e.Key == Key.G) OpenGenerator();
            else return;
            e.Handled = true;
        }

        // ---- Righe ---------------------------------------------------------------------------------------

        private void Refresh()
        {
            _query = Search.Text ?? "";
            var found = _vault.Search(_query, _sortBy, _sortDown);
            // La riga nuova sta in cima finché non è finita, così si vede subito.
            if (_editing is { IsEmpty: true })
            {
                found.Remove(_editing);
                found.Insert(0, _editing);
            }
            _rows.ItemsSource = found;
            _header.IsVisible = found.Count > 0;
            _empty.IsVisible = found.Count == 0;
            _empty.Content = found.Count > 0 ? null : EmptyView();
            _clearAll.IsEnabled = _vault.State != VaultState.Unreadable && _vault.Entries.Any(e => !e.IsEmpty);
        }

        private Control EmptyView()
        {
            var panel = new StackPanel { Spacing = 12, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, MaxWidth = 460 };
            TextBlock Line(string key, string style) => new() { Text = T(key), TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center, Classes = { style } };
            if (_vault.State == VaultState.Unreadable)
            {
                var again = Make(T("unreadable.startOver"), StartOver);
                again.HorizontalAlignment = HorizontalAlignment.Center;
                panel.Children.AddRange(new Control[] { Line("unreadable.title", "heading"), Line("unreadable.body", "muted"), again });
            }
            else if (_vault.Entries.Count == 0)
            {
                var add = Make(T("empty.add"), AddEntry);
                add.Classes.Add("accent");
                var buttons = new StackPanel
                {
                    Orientation = Orientation.Horizontal,
                    Spacing = 8,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    Children = { add, Make(T("import"), () => _ = ImportAsync()) },
                };
                panel.Children.AddRange(new Control[] { Line("empty.title", "heading"), Line("empty.body", "muted"), buttons });
            }
            else panel.Children.Add(Line("noResults", "muted"));
            return panel;
        }

        private Control Row(VaultEntry entry)
        {
            var grid = new Grid { ColumnDefinitions = new ColumnDefinitions(Columns), ColumnSpacing = 8, MinHeight = 44 };
            if (entry == _editing) FillEditor(grid, entry);
            else FillReader(grid, entry);
            var row = new Border { Child = grid, Padding = new Thickness(10, 4), BorderThickness = new Thickness(0, 1, 0, 0), Background = Brushes.Transparent };
            row.Bind(Border.BorderBrushProperty, row.GetResourceObservable("DockLine"));
            if (entry != _editing) row.DoubleTapped += (_, _) => BeginEdit(entry);
            return row;
        }

        private void FillReader(Grid grid, VaultEntry entry)
        {
            var title = Cell(entry.Title);
            title.FontWeight = FontWeight.SemiBold;
            var user = CopyCell(entry.User, entry.User, "copy.user", "copied.user", secret: false);
            var password = CopyCell(entry.Password, Dots, "copy.password", "copied.password", secret: true);

            var both = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
            if (entry.Password.Length > 0)
            {
                Button show = null!;
                show = Quiet("show", entry.Title, () =>
                {
                    var text = (TextBlock)password.Content!;
                    bool hidden = text.Text == Dots;
                    text.Text = hidden ? entry.Password : Dots;
                    show.Content = T(hidden ? "hide" : "show");
                });
                Place(both, password, show);
            }
            Place(grid, title, user, both, Cell(entry.Notes),
                RowButtons(Quiet("edit", entry.Title, () => BeginEdit(entry)), Quiet("delete", entry.Title, () => Delete(entry))));
        }

        private void FillEditor(Grid grid, VaultEntry entry)
        {
            TextBox Box(string key, string text, Action<string> set)
            {
                var box = new TextBox { Text = text, PlaceholderText = T(key), VerticalAlignment = VerticalAlignment.Center };
                AutomationProperties.SetName(box, T(key));
                box.TextChanged += (_, _) =>
                {
                    set(box.Text ?? "");
                    SaveSoon();
                };
                box.KeyDown += (_, e) =>
                {
                    if (e.Key != Key.Enter || box.AcceptsReturn) return;
                    e.Handled = true;
                    EndEdit();
                };
                return box;
            }

            var title = Box("col.title", entry.Title, v => entry.Title = v);
            var user = Box("col.user", entry.User, v => entry.User = v);
            var password = Box("col.password", entry.Password, v => entry.Password = v);
            var notes = Box("col.notes", entry.Notes, v => entry.Notes = v);
            notes.AcceptsReturn = true;
            notes.TextWrapping = TextWrapping.Wrap;
            notes.MaxHeight = 110;

            var generate = Make(T("generate"), () =>
            {
                var old = password.Text ?? "";
                password.Text = PasswordGenerator.Create();
                // Se c'era già una password, la si può riprendere.
                if (old.Length == 0) return;
                Say(T("generated"), () =>
                {
                    entry.Password = old;
                    SaveNow();
                    Refresh();
                });
            });
            generate.FontSize = 13;
            generate.Padding = new Thickness(8, 6);
            generate.VerticalAlignment = VerticalAlignment.Center;
            ToolTip.SetTip(generate, T("generate.tip"));
            var both = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 4 };
            Place(both, password, generate);

            var done = Make(T("done"), EndEdit);
            done.Classes.Add("accent");
            Place(grid, title, user, both, notes, RowButtons(done));
            title.AttachedToVisualTree += (_, _) => Dispatcher.UIThread.Post(() => title.Focus());
        }

        private static StackPanel RowButtons(params Button[] buttons)
        {
            var panel = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center };
            panel.Children.AddRange(buttons);
            return panel;
        }

        private static TextBlock Cell(string text)
        {
            var block = new TextBlock
            {
                Text = text.ReplaceLineEndings(" "),
                TextTrimming = TextTrimming.CharacterEllipsis,
                VerticalAlignment = VerticalAlignment.Center,
            };
            if (text.Length > 0) ToolTip.SetTip(block, text);
            return block;
        }

        private Button CopyCell(string value, string shown, string name, string message, bool secret)
        {
            var button = Make("", () => Say(T(_copy(value, secret) ? message : "copy.failed")));
            button.Content = new TextBlock { Text = shown, TextTrimming = TextTrimming.CharacterEllipsis };
            button.Background = Brushes.Transparent;
            button.Padding = new Thickness(6);
            button.Margin = new Thickness(-7, 0, 0, 0); // il testo resta allineato all'intestazione
            button.MinHeight = 34;
            button.HorizontalAlignment = HorizontalAlignment.Stretch;
            button.HorizontalContentAlignment = HorizontalAlignment.Left;
            button.VerticalAlignment = VerticalAlignment.Center;
            button.VerticalContentAlignment = VerticalAlignment.Center;
            button.IsVisible = value.Length > 0;
            button.Cursor = new Cursor(StandardCursorType.Hand);
            ToolTip.SetTip(button, T("copy.tip"));
            AutomationProperties.SetName(button, T(name));
            return button;
        }

        /// <summary>Pulsante discreto di una riga; chi usa un lettore di schermo sente anche il titolo della voce.</summary>
        private static Button Quiet(string key, string title, Action run)
        {
            var button = Make(T(key), run);
            button.Background = Brushes.Transparent;
            button.Padding = new Thickness(8, 6);
            button.FontSize = 13;
            button.MinHeight = 34;
            button.VerticalAlignment = VerticalAlignment.Center;
            AutomationProperties.SetName(button, $"{T(key)} {title}");
            return button;
        }

        // ---- Azioni --------------------------------------------------------------------------------------

        public void AddEntry()
        {
            if (_vault.State == VaultState.Unreadable) return;
            if (_editing != null) EndEdit();
            Search.Text = "";
            Say("");
            _editing = new VaultEntry();
            _vault.Add(_editing);
            Refresh();
        }

        public void BeginEdit(VaultEntry entry)
        {
            if (_editing != null) EndEdit();
            _editing = entry;
            Refresh();
        }

        public void EndEdit()
        {
            if (_editing is { IsEmpty: true } blank) _vault.Remove(blank);
            _editing = null;
            if (_save.IsEnabled) SaveNow();
            Refresh();
        }

        public void Delete(VaultEntry entry)
        {
            if (_editing != null) EndEdit();
            int index = _vault.Remove(entry);
            if (index < 0) return;
            Say(F("deleted", entry.Title), () =>
            {
                _vault.Insert(index, entry);
                SaveNow();
                Refresh();
            });
            SaveNow();
            Refresh();
        }

        private void StartOver()
        {
            try
            {
                _vault.StartOver();
                Say("");
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                ShowError(F("save.failed", ex.Message));
            }
            Refresh();
        }

        private void SaveSoon()
        {
            _save.Stop();
            _save.Start();
        }

        /// <summary>Salva subito; false (con l'errore a video) se non riesce: le modifiche restano solo qui.</summary>
        private bool SaveNow()
        {
            _save.Stop();
            try
            {
                _vault.Save();
                _saveFailed = false;
            }
            catch (Exception ex)
            {
                _saveFailed = true;
                ShowError(F("save.failed", ex.Message));
            }
            return !_saveFailed;
        }

        /// <summary>Prima di lasciare l'archivio aperto (cambio o eliminazione del profilo): tutto salvato?</summary>
        private bool SavedBeforeLeaving()
        {
            if (_editing != null) EndEdit();
            return !(_save.IsEnabled || _saveFailed) || SaveNow();
        }

        private static readonly FilePickerFileType CsvType = new("CSV") { Patterns = new[] { "*.csv" } };

        private async Task ImportAsync()
        {
            if (_vault.State == VaultState.Unreadable) return;
            var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions { Title = T("import.pick"), FileTypeFilter = new[] { CsvType } });
            if (files.Count == 0 || files[0].TryGetLocalPath() is not { } path) return;
            try { Import(await File.ReadAllTextAsync(path)); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { ShowError(ex.Message); }
        }

        public void Import(string csv)
        {
            List<VaultEntry> entries;
            try { entries = Csv.Import(csv); }
            catch (FormatException)
            {
                ShowError(T("import.unknown"));
                return;
            }
            if (_editing != null) EndEdit();
            int added = _vault.Merge(entries);
            Say(F("imported", added, entries.Count - added));
            if (added > 0) SaveNow();
            Refresh();
        }

        private async Task ExportAsync()
        {
            if (!await new ConfirmWindow(T("export.title"), T("export.warning"), T("export.confirm")).ShowDialog<bool>(this)) return;
            var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
            {
                Title = T("export.title"),
                SuggestedFileName = _profiles == null ? "DockPassword.csv" : SafeFileName($"DockPassword-{Active.Name}.csv"),
                DefaultExtension = "csv",
                FileTypeChoices = new[] { CsvType },
            });
            if (file?.TryGetLocalPath() is not { } path) return;
            try
            {
                await File.WriteAllTextAsync(path, Csv.Export(_vault.Entries), new UTF8Encoding(true));
                Say(T("exported"));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { ShowError(ex.Message); }
        }

        // ---- Aggiornamenti, privacy, informazioni --------------------------------------------------------

        private void ShowAvailable()
        {
            _update.IsVisible = _online?.Available != null;
            if (_online?.Available is { } update) _update.Content = F("update.button", update.Version.ToString(3));
        }

        private async Task CheckUpdatesAsync()
        {
            if (_online == null) return;
            Say(T("update.checking"));
            try
            {
                var update = await _online.CheckAsync();
                if (!IsVisible) return; // tabella chiusa nel frattempo
                Say(update == null ? F("update.none", AppInfo.Version.ToString(3)) : "");
                if (update != null) ShowUpdate(update);
            }
            catch (Exception)
            {
                ShowError(T("update.failed"));
            }
        }

        private void ShowUpdate(UpdateInfo update)
        {
            if (_editing != null) EndEdit();
            new UpdateWindow(AppInfo.Branding, _online!.Updates, update, _online.Launch) { Icon = AppInfo.Icon }.ShowDialog(this);
        }

        /// <summary>"Aiutaci a migliorare": dal menu, e alla prima apertura se l'installer non l'ha già chiesto.</summary>
        public void AskPrivacy()
        {
            if (_online == null) return;
            var window = new PrivacyWindow(AppInfo.Branding, _online.UsageChosen, _online.ErrorsChosen) { Icon = AppInfo.Icon };
            window.Chosen += _online.ApplyPrivacy;
            window.ShowDialog(this);
        }

        private void ShowAbout()
        {
            var licenses = new LicenseManager(AppInfo.Identity.Name);
            new AboutWindow(AppInfo.Branding, AppInfo.Version, _online is { Launch: null }, licenses.Check(), new SuiteRegistry().Installed()) { Icon = AppInfo.Icon }
                .ShowDialog(this);
        }

        // ---- Messaggi e piccoli aiuti --------------------------------------------------------------------

        public string Status => _status.Text ?? "";

        public IReadOnlyList<VaultEntry> Shown => ((IEnumerable<VaultEntry>)_rows.ItemsSource!).ToList();

        public void Undo() => _undo.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

        public void ShowError(string message)
        {
            // Dopo un errore di salvataggio "Annulla" resta: serve ancora.
            _status.Classes.Add("error");
            _status.Text = message;
        }

        private void Say(string message, Action? undo = null)
        {
            _status.Classes.Remove("error");
            _status.Text = message;
            _undoAction = undo;
            _undo.IsVisible = undo != null;
        }

        private static string T(string key) => Text.T(key);

        private static string F(string key, params object?[] args) => Text.F(key, args);

        private static string SafeFileName(string name) =>
            string.Concat(name.Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '-' : c));

        /// <summary>Intestazione cliccabile: ordina per quella colonna; un secondo clic inverte il verso.</summary>
        private Button SortButton(SortBy by, string key)
        {
            var button = new Button
            {
                Background = Brushes.Transparent,
                Padding = new Thickness(0),
                MinHeight = 0,
                HorizontalAlignment = HorizontalAlignment.Left,
                Cursor = new Cursor(StandardCursorType.Hand),
            };
            button.Click += (_, _) =>
            {
                _sortDown = _sortBy == by && !_sortDown;
                _sortBy = by;
                ShowSort();
                Refresh();
            };
            AutomationProperties.SetName(button, F("sort", T(key)));
            ToolTip.SetTip(button, F("sort", T(key)));
            button.Tag = key;
            _sortButtons[by] = button;
            return button;
        }

        private void ShowSort()
        {
            // Grigie come l'intestazione Password; quella con cui si ordina resta scura, con la freccia del verso.
            foreach (var (by, button) in _sortButtons)
            {
                var label = new TextBlock { Text = T((string)button.Tag!), FontSize = 13 };
                if (by == _sortBy) label.Text += _sortDown ? " ▼" : " ▲";
                else label.Classes.Add("muted");
                button.Content = label;
            }
        }

        private static TextBlock Label(string key) => new() { Text = T(key), FontSize = 13, Classes = { "muted" } };

        private static Button Make(string text, Action run)
        {
            var button = new Button { Content = text };
            button.Click += (_, _) => run();
            return button;
        }

        private static MenuItem Item(string key, Action run)
        {
            var item = new MenuItem { Header = T(key) };
            item.Click += (_, _) => run();
            return item;
        }

        private static void Place(Grid grid, params Control[] controls)
        {
            for (int i = 0; i < controls.Length; i++)
            {
                Grid.SetColumn(controls[i], i);
                grid.Children.Add(controls[i]);
            }
        }
    }
}
