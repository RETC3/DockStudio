using System;
using System.IO;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Threading;
using DockPost.Engine;
using DockPost.Mail;
using DockPost.Views;
using DockStudio.Core;
using DockStudio.Core.Localization;
using DockStudio.Core.Suite;
using DockStudio.UI;

namespace DockPost
{
    /// <summary>
    /// Opzioni da riga di comando. "--sample" apre una casella di prova senza server (in una cartella temporanea):
    /// per provare l'interfaccia e per le immagini del sito. <paramref name="Automatic"/> false (solo nei controlli
    /// automatici) evita la domanda sulla privacy, il controllo degli aggiornamenti e le statistiche.
    /// </summary>
    public sealed record StartOptions(bool Sample, bool Automatic = true)
    {
        public static StartOptions Parse(string[] args) =>
            Array.Exists(args, a => a == "--sample")
                // la casella di prova non chiede la privacy, non cerca aggiornamenti e non conta il tempo d'uso
                ? new(true, Automatic: false)
                : new(false);
    }

    public sealed class App : Application
    {
        private static JsonSettingsStore<Settings>? _settingsStore;

        /// <summary>
        /// Impostazioni dell'utente; la casella di prova (--sample) ne usa una copia a parte, nella cartella temporanea,
        /// così le prove non toccano mai quelle vere (anche con DockPost aperto nello stesso momento).
        /// </summary>
        public static JsonSettingsStore<Settings> SettingsStore => _settingsStore ??= Start.Sample
            ? new JsonSettingsStore<Settings>(Path.Combine(Path.GetTempPath(), "DockPost-prova-impostazioni", "settings.json"))
            : new JsonSettingsStore<Settings>(AppInfo.Identity);
        public static Settings Settings { get; private set; } = new();
        public static StartOptions Start { get; set; } = new(false);

        public override void Initialize()
        {
            Settings = SettingsStore.Load();
            // un colore non più in elenco (es. il verde-acqua delle prime prove) lascia il posto al turchese di DockPost
            if (Settings.AccentColor != null && !Array.Exists(AppInfo.AccentChoices, c => string.Equals(c, Settings.AccentColor, StringComparison.OrdinalIgnoreCase)))
                Settings.AccentColor = null;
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

        private static void WatchErrors()
        {
            Dispatcher.UIThread.UnhandledException += (_, args) =>
            {
                _ = AppInfo.Errors.SendAsync(Settings, args.Exception);
                args.Handled = true;
                if (Current?.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime { MainWindow: MainWindow main })
                    main.ShowError(args.Exception);
            };
            AppDomain.CurrentDomain.UnhandledException += (_, args) =>
            {
                if (args.ExceptionObject is not Exception ex) return;
                try { System.Threading.Tasks.Task.Run(() => AppInfo.Errors.SendAsync(Settings, ex, fatal: true, TimeSpan.FromSeconds(3))).Wait(4000); }
                catch { }
            };
            System.Threading.Tasks.TaskScheduler.UnobservedTaskException += (_, args) =>
            {
                _ = AppInfo.Errors.SendAsync(Settings, args.Exception);
                args.SetObserved();
            };
        }

        /// <summary>La sessione della posta: quella vera nella cartella dei dati, o la casella di prova.</summary>
        public static MailSession CreateSession(StartOptions start)
        {
            if (start.Sample)
            {
                var folder = Path.Combine(Path.GetTempPath(), "DockPost-prova-" + Guid.NewGuid().ToString("N")[..8]);
                var session = new MailSession(folder, new MemorySecretStore(), null, offline: true);
                var account = SampleMailbox.Fill(session.Store, Languages.Current == "it");
                session.Accounts.Add(account);
                return session;
            }
            ISecretStore secrets = OperatingSystem.IsWindows() ? new Platform.WindowsCredentialStore() : new MemorySecretStore();
            MicrosoftSignIn? microsoft = null;
            if (OperatingSystem.IsWindows())
            {
                var cache = new Platform.ProtectedFile(Path.Combine(AppInfo.Identity.DataFolder, "microsoft.cache"));
                microsoft = new MicrosoftSignIn(cache.Load, cache.Save);
            }
            return new MailSession(AppInfo.Identity.DataFolder, secrets, microsoft);
        }

        public override void OnFrameworkInitializationCompleted()
        {
            if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
            {
                var session = Session = CreateSession(Start);
                desktop.MainWindow = new MainWindow(session, Start);
                UpdateTray();
                desktop.ShutdownRequested += (_, _) =>
                {
                    SettingsStore.Save(Settings);
                    try { session.DisposeAsync().AsTask().Wait(3000); } catch { }
                };
                // senza, l'icona resterebbe nell'area di notifica finché non ci passa sopra il mouse
                desktop.Exit += (_, _) => { if (_tray != null) { _tray.IsVisible = false; _tray.Dispose(); _tray = null; } };
            }
            var exe = Environment.ProcessPath;
            if (exe != null && !Start.Sample) new SuiteRegistry().Register(AppInfo.Identity.Name, AppInfo.Version, exe);
            base.OnFrameworkInitializationCompleted();
        }

        public static MailSession? Session { get; private set; }

        private static TrayIcon? _tray;

        /// <summary>
        /// Sostituisce la finestra principale con una nuova (dopo un cambio di lingua, colore o barra superiore),
        /// riaprendo la pagina File indicata. La posta e le connessioni restano quelle di prima.
        /// </summary>
        public static void Reopen(string? backstagePage)
        {
            if (Current?.ApplicationLifetime is not IClassicDesktopStyleApplicationLifetime { MainWindow: MainWindow old } desktop || Session == null) return;
            DockTheme.SetAccent(Current, AppInfo.Accent);
            var next = new MainWindow(Session, Start with { Automatic = false })
            {
                Width = old.Width, Height = old.Height, Position = old.Position, WindowState = old.WindowState,
                WindowStartupLocation = WindowStartupLocation.Manual,
            };
            desktop.MainWindow = next;
            next.Show();
            old.CloseForReopen();
            if (backstagePage != null) next.ShowBackstage(backstagePage);
            UpdateTray();
        }

        /// <summary>Icona nell'area di notifica quando DockPost deve restare in esecuzione a finestra chiusa.</summary>
        public static void UpdateTray()
        {
            if (Current == null) return;
            if (!Settings.KeepRunningInTray || Start.Sample)
            {
                if (_tray != null) { _tray.IsVisible = false; _tray.Dispose(); _tray = null; }
                return;
            }
            if (_tray != null) return;
            var menu = new NativeMenu();
            var open = new NativeMenuItem(Text.T("tray.open"));
            open.Click += (_, _) => (Current as App)?.ShowMain();
            var sync = new NativeMenuItem(Text.T("action.syncAll"));
            sync.Click += (_, _) => { if (Session != null) _ = Session.SyncAllAsync(System.Threading.CancellationToken.None); };
            var exit = new NativeMenuItem(Text.T("menu.exit"));
            exit.Click += (_, _) =>
            {
                if (Current?.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime { MainWindow: MainWindow main }) main.Exit();
            };
            menu.Items.Add(open);
            menu.Items.Add(sync);
            menu.Items.Add(new NativeMenuItemSeparator());
            menu.Items.Add(exit);
            _tray = new TrayIcon { Icon = AppInfo.Icon, ToolTipText = "DockPost", Menu = menu, IsVisible = true };
            _tray.Clicked += (_, _) => (Current as App)?.ShowMain();
        }

        /// <summary>Riporta in primo piano la finestra (seconda copia avviata).</summary>
        public void ShowMain()
        {
            if (ApplicationLifetime is not IClassicDesktopStyleApplicationLifetime { MainWindow: { } main }) return;
            if (main.WindowState == WindowState.Minimized) main.WindowState = WindowState.Normal;
            main.Show();
            main.Activate();
        }
    }

    internal static class Program
    {
        /// <summary>Lo stesso nome sta in installer/DockPost.iss (AppMutex).</summary>
        public const string RunningMutexName = "DockPost.Running";

        [STAThread]
        public static int Main(string[] args)
        {
            App.Start = StartOptions.Parse(args);
            DockStudio.Core.Windows.SingleInstance? single = null;
            if (OperatingSystem.IsWindows() && !App.Start.Sample)
            {
                // Una sola finestra della posta: una seconda copia riporta in primo piano quella aperta.
                single = DockStudio.Core.Windows.SingleInstance.TryAcquire(AppInfo.Identity);
                if (single == null)
                {
                    DockStudio.Core.Windows.SingleInstance.RequestShow(AppInfo.Identity);
                    return 0;
                }
                single.ListenForShowRequests(() => Dispatcher.UIThread.Post(() => (Application.Current as App)?.ShowMain()));
            }
            using var running = new System.Threading.Mutex(false, RunningMutexName);
            try
            {
                return BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
            }
            finally { if (OperatingSystem.IsWindows()) single?.Dispose(); }
        }

        public static AppBuilder BuildAvaloniaApp() =>
            AppBuilder.Configure<App>().UsePlatformDetect().LogToTrace();
    }
}
