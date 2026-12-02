using System;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Threading;
using DockStudio.Core;
using DockStudio.Core.Localization;
using DockStudio.Core.Suite;
using DockStudio.Launcher.Views;
using DockStudio.UI;

namespace DockStudio.Launcher
{
    /// <summary>
    /// Opzioni da riga di comando: "--tray" resta nell'area di notifica senza finestra (avvio con Windows),
    /// "--exit" chiude la copia già aperta. <paramref name="Automatic"/> false (solo nei controlli automatici)
    /// evita quello che il launcher fa da solo: privacy, elenco dal sito, aggiornamenti e statistiche.
    /// </summary>
    public sealed record StartOptions(bool TrayOnly, bool Exit, bool Automatic = true)
    {
        public static readonly StartOptions None = new(false, false);

        public static StartOptions Parse(string[] args) => new(args.Contains("--tray"), args.Contains("--exit"));
    }

    public sealed class LauncherApp : Application
    {
        public static readonly JsonSettingsStore<Settings> SettingsStore = new(AppInfo.Identity);
        public static Settings Settings { get; private set; } = new();
        public static StartOptions Start { get; set; } = StartOptions.None;

        private IClassicDesktopStyleApplicationLifetime? _desktop;
        private MainWindow? _main;
        private TrayIcon? _tray;
        private Library? _library;
        private bool _automaticStarted;

        public static new LauncherApp? Current => Application.Current as LauncherApp;

        /// <summary>Lo stato condiviso da finestra e area di notifica.</summary>
        public Library Library => _library ??= new Library();

        public override void Initialize()
        {
            Settings = SettingsStore.Load();
            WatchErrors();
            Languages.Set(Settings.Language);
            var appearance = Enum.TryParse<Appearance>(Settings.Appearance, out var a) ? a : Appearance.System;
            DockTheme.Apply(this, AppInfo.Accent, appearance);
        }

        public static void ApplyPrivacy(bool usage, bool errors)
        {
            Settings.ApplyPrivacy(usage, errors);
            SettingsStore.Save(Settings);
        }

        private void WatchErrors()
        {
            Dispatcher.UIThread.UnhandledException += (_, args) =>
            {
                _ = AppInfo.Errors.SendAsync(Settings, args.Exception);
                args.Handled = true;
                _main?.SetStatus(Text.F("status.unexpected", args.Exception.Message));
            };
            AppDomain.CurrentDomain.UnhandledException += (_, args) =>
            {
                if (args.ExceptionObject is not Exception ex) return;
                try { System.Threading.Tasks.Task.Run(() => AppInfo.Errors.SendAsync(Settings, ex, fatal: true, TimeSpan.FromSeconds(3))).Wait(4000); }
                catch { /* niente */ }
            };
            System.Threading.Tasks.TaskScheduler.UnobservedTaskException += (_, args) =>
            {
                _ = AppInfo.Errors.SendAsync(Settings, args.Exception);
                args.SetObserved();
            };
        }

        public override void OnFrameworkInitializationCompleted()
        {
            if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
            {
                _desktop = desktop;
                bool tray = Settings.KeepInTray || Start.TrayOnly;
                desktop.ShutdownMode = tray ? ShutdownMode.OnExplicitShutdown : ShutdownMode.OnMainWindowClose;
                desktop.ShutdownRequested += (_, _) => SettingsStore.Save(Settings);
                if (tray) CreateTray();
                if (!Start.TrayOnly) desktop.MainWindow = EnsureMain();
                else if (Start.Automatic) Dispatcher.UIThread.Post(StartBackground);
            }
            // Il launcher si iscrive al registro della suite: così le app sanno che c'è e lasciano a lui l'area di notifica.
            var exe = Environment.ProcessPath;
            if (exe != null && Start.Automatic) new SuiteRegistry().Register(AppInfo.Identity.Name, AppInfo.Version, exe);
            base.OnFrameworkInitializationCompleted();
        }

        private MainWindow EnsureMain()
        {
            if (_main != null) return _main;
            _main = new MainWindow(Library, Start with { Automatic = Start.Automatic && !_automaticStarted });
            _automaticStarted = true;
            _main.Closed += (_, _) => _main = null;
            return _main;
        }

        /// <summary>Avviato nell'area di notifica: elenco e aggiornamenti si controllano anche senza finestra.</summary>
        private async void StartBackground()
        {
            _automaticStarted = true;
            await Library.RefreshCatalogAsync();
            await CheckUpdatesAutomaticAsync();
        }

        // ---- Aggiornamenti automatici -------------------------------------------------------------------

        /// <summary>Ogni quanto si cercano le nuove versioni mentre DockStudio è aperto (anche solo nell'area di notifica).</summary>
        public static readonly TimeSpan UpdateInterval = TimeSpan.FromHours(1);

        /// <summary>Le statistiche d'uso partono al massimo una volta ogni 20 ore, come prima.</summary>
        private static readonly TimeSpan UsageInterval = TimeSpan.FromHours(20);

        private DispatcherTimer? _updateTimer;
        private bool _checking;
        private UpdateToast? _toast;

        /// <summary>
        /// Cerca subito le nuove versioni di tutte le app e del launcher, poi continua ogni ora. Se trova una
        /// versione mai segnalata prima, mostra l'avviso in basso a destra.
        /// </summary>
        public async System.Threading.Tasks.Task<int> CheckUpdatesAutomaticAsync()
        {
            StartUpdateTimer();
            if (_checking) return -1;
            _checking = true;
            try
            {
                int found = await Library.CheckUpdatesAsync();
                Settings.LastUpdateCheck = DateTime.UtcNow;
                SettingsStore.Save(Settings);
                if (Settings.PrivacyChoiceMade && (Settings.LastUsagePing is not DateTime ping || DateTime.UtcNow - ping >= UsageInterval))
                    _ = MainWindow.SendUsageStatsAsync();
                NotifyNewUpdates();
                return found;
            }
            finally
            {
                _checking = false;
            }
        }

        /// <summary>Ogni 5 minuti guarda se è passata un'ora dall'ultimo controllo (così regge anche sospensione e ripresa).</summary>
        private void StartUpdateTimer()
        {
            if (_updateTimer != null || !Start.Automatic) return;
            _updateTimer = new DispatcherTimer { Interval = TimeSpan.FromMinutes(5) };
            _updateTimer.Tick += async (_, _) =>
            {
                if (Settings.LastUpdateCheck is DateTime last && DateTime.UtcNow - last < UpdateInterval) return;
                await CheckUpdatesAutomaticAsync();
            };
            _updateTimer.Start();
        }

        /// <summary>Le versioni trovate ora, come "slug@versione" (il launcher è "dockstudio").</summary>
        private System.Collections.Generic.List<(string Key, string Label)> CurrentUpdates()
        {
            var list = new System.Collections.Generic.List<(string, string)>();
            foreach (var app in Library.Apps)
                if (Library.Installed.ContainsKey(app.Slug) && !Library.Jobs.ContainsKey(app.Slug) && Library.Updates.TryGetValue(app.Slug, out var u))
                    list.Add(($"{app.Slug}@{u.Version}", $"{app.Name} {u.Version.ToString(3)}"));
            if (Library.LauncherUpdate is { } self)
                list.Add(($"{AppInfo.Identity.Name.ToLowerInvariant()}@{self.Version}", $"{AppInfo.Identity.Name} {self.Version.ToString(3)}"));
            return list;
        }

        /// <summary>
        /// Avviso per le versioni nuove, una volta sola per versione. Con la finestra di DockStudio in primo
        /// piano non serve: lì c'è già il pulsante "Aggiorna".
        /// </summary>
        private void NotifyNewUpdates()
        {
            var current = CurrentUpdates();
            var seen = new System.Collections.Generic.HashSet<string>(Settings.NotifiedUpdates, StringComparer.OrdinalIgnoreCase);
            bool fresh = current.Any(u => !seen.Contains(u.Key));
            Settings.NotifiedUpdates = current.Select(u => u.Key).ToList();
            SettingsStore.Save(Settings);
            if (!fresh) return;
            if (_main is { IsVisible: true, IsActive: true } main)
            {
                main.SetStatus(Text.F("update.found", current.Count));
                return;
            }
            ShowToast(current.Select(u => u.Label).ToList());
        }

        /// <summary>Segna come già viste le versioni trovate ora (per esempio dopo un controllo dal menu).</summary>
        public void MarkUpdatesSeen()
        {
            Settings.NotifiedUpdates = CurrentUpdates().Select(u => u.Key).ToList();
            SettingsStore.Save(Settings);
        }

        public void ShowToast(System.Collections.Generic.IReadOnlyList<string> names)
        {
            _toast?.Dismiss();
            var toast = new UpdateToast(names);
            toast.OpenChosen += ShowMain;
            toast.UpdateChosen += () => _ = UpdateEverythingAsync();
            toast.Closed += (_, _) => { if (_toast == toast) _toast = null; };
            _toast = toast;
            toast.Show();
        }

        /// <summary>Dal pulsante "Aggiorna" dell'avviso: le app una dopo l'altra, poi (se c'è) il launcher stesso.</summary>
        private async System.Threading.Tasks.Task UpdateEverythingAsync()
        {
            ShowMain();
            if (Library.PendingUpdates > 0) await Library.UpdateAllAsync();
            if (Library.LauncherUpdate is { } self) _main?.ShowSelfUpdate(self);
        }

        public void ShowMain()
        {
            var main = EnsureMain();
            if (_desktop != null && _desktop.MainWindow == null) _desktop.MainWindow = main;
            if (!main.IsVisible) main.Show();
            if (main.WindowState == WindowState.Minimized) main.WindowState = WindowState.Normal;
            main.Activate();
            Library.RefreshInstalled();
            // Riaprendo la finestra dopo un po', un controllo in più non costa nulla.
            if (Start.Automatic && _automaticStarted && Settings.LastUpdateCheck is DateTime last && DateTime.UtcNow - last >= TimeSpan.FromMinutes(15))
                _ = CheckUpdatesAutomaticAsync();
        }

        /// <summary>Una richiesta da un'altra copia del launcher: mostrarsi o chiudersi.</summary>
        public void Handle(StartOptions request)
        {
            if (request.Exit) Exit();
            else if (!request.TrayOnly) ShowMain();
        }

        public void Exit()
        {
            _updateTimer?.Stop();
            _toast?.Close();
            _tray?.Dispose();
            _desktop?.Shutdown();
        }

        /// <summary>
        /// Icona nell'area di notifica: clic = finestra; tasto destro = le app installate (e il cerchio degli
        /// strumenti di DockPDF), così le app non mettono ciascuna la propria icona.
        /// </summary>
        private void CreateTray()
        {
            _tray = new TrayIcon { Icon = AppInfo.Icon, ToolTipText = "DockStudio" };
            _tray.Clicked += (_, _) => ShowMain();
            RebuildTrayMenu();
            Library.Changed += RebuildTrayMenu;
            TrayIcon.SetIcons(this, new TrayIcons { _tray });
        }

        private void RebuildTrayMenu()
        {
            if (_tray == null) return;
            var menu = new NativeMenu();
            var open = new NativeMenuItem(Text.T("tray.open"));
            open.Click += (_, _) => ShowMain();
            menu.Items.Add(open);
            menu.Items.Add(new NativeMenuItemSeparator());
            foreach (var app in Library.Apps)
            {
                if (!Library.Installed.TryGetValue(app.Slug, out var installed)) continue;
                var item = new NativeMenuItem(app.Name);
                item.Click += (_, _) => Installs.Launch(installed);
                menu.Items.Add(item);
                // DockPDF lascia al launcher l'area di notifica: da qui si apre il suo cerchio degli strumenti.
                if (app.Slug == "dockpdf")
                {
                    var radial = new NativeMenuItem(Text.T("tray.pdfRadial"));
                    radial.Click += (_, _) => Installs.Launch(installed, "--radial");
                    menu.Items.Add(radial);
                }
            }
            int updates = Library.PendingUpdates;
            if (updates > 0)
            {
                menu.Items.Add(new NativeMenuItemSeparator());
                var all = new NativeMenuItem(Text.F("tray.updateAll", updates));
                all.Click += (_, _) => { ShowMain(); _ = Library.UpdateAllAsync(); };
                menu.Items.Add(all);
            }
            menu.Items.Add(new NativeMenuItemSeparator());
            var exit = new NativeMenuItem(Text.T("tray.exit"));
            exit.Click += (_, _) => Exit();
            menu.Items.Add(exit);
            _tray.Menu = menu;
            _tray.ToolTipText = updates > 0 ? Text.F("tray.updates", updates) : "DockStudio";
        }
    }

    internal static class Program
    {
        /// <summary>Lo stesso nome sta in installer/DockStudio.iss (AppMutex) e in CatalogApp.RunningMutex.</summary>
        public const string RunningMutexName = "DockStudio.Running";

        [STAThread]
        public static int Main(string[] args)
        {
            LauncherApp.Start = StartOptions.Parse(args);
            DockStudio.Core.Windows.SingleInstance? single = null;
            if (OperatingSystem.IsWindows())
            {
                single = DockStudio.Core.Windows.SingleInstance.TryAcquire(AppInfo.Identity);
                if (single == null)
                {
                    DockStudio.Core.Windows.SingleInstance.RequestShow(AppInfo.Identity, args);
                    return 0;
                }
                if (LauncherApp.Start.Exit) return 0; // niente da chiudere
                single.ListenForShowRequests(received => Dispatcher.UIThread.Post(() => LauncherApp.Current?.Handle(StartOptions.Parse(received))), AppInfo.Identity);
            }
            using var running = new System.Threading.Mutex(false, RunningMutexName);
            try
            {
                return BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
            }
            finally
            {
                if (OperatingSystem.IsWindows()) single?.Dispose();
            }
        }

        public static AppBuilder BuildAvaloniaApp() =>
            AppBuilder.Configure<LauncherApp>().UsePlatformDetect().LogToTrace();
    }
}
