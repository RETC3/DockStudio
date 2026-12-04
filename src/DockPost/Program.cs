using System.Linq;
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
    /// "--tray" (avvio con Windows) parte nascosto nell'area di notifica; un link "mailto:..." (DockPost programma di
    /// posta predefinito) apre un nuovo messaggio già compilato.
    /// </summary>
    public sealed record StartOptions(bool Sample, bool Automatic = true, bool Tray = false, string? Mailto = null)
    {
        public static StartOptions Parse(string[] args)
        {
            // la casella di prova non chiede la privacy, non cerca aggiornamenti e non conta il tempo d'uso
            if (Array.Exists(args, a => a == "--sample")) return new(true, Automatic: false, Mailto: Array.Find(args, MailtoLink.IsMailto));
            return new(false, Tray: Array.Exists(args, a => a == "--tray"), Mailto: Array.Find(args, MailtoLink.IsMailto));
        }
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
        public static MailSession CreateSession(StartOptions start) => Organized(CreateBareSession(start));

        /// <summary>Le regole e i mittenti bloccati vengono dalle impostazioni (una copia a ogni giro).</summary>
        private static MailSession Organized(MailSession session)
        {
            session.Rules = () => App.Settings.Rules.Where(r => r.Enabled).ToList();
            session.BlockedSenders = () => App.Settings.BlockedSenders.ToList();
            session.WorkOffline = App.Settings.WorkOffline;
            return session;
        }

        private static MailSession CreateBareSession(StartOptions start)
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
                var main = new MainWindow(session, Start);
                desktop.MainWindow = main;
                // i link mailto: nei messaggi si scrivono in DockPost
                Shell.MailtoHandler = link => (desktop.MainWindow as MainWindow)?.ComposeMailto(link, external: false);
                if (Start.Mailto is { } link) main.Opened += (_, _) => Dispatcher.UIThread.Post(() => main.ComposeMailto(link, external: true));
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
            var next = new MainWindow(Session, Start with { Automatic = false, Tray = false, Mailto = null })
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

        /// <summary>
        /// DockPost resta in esecuzione a finestra chiusa: con l'opzione nelle Opzioni o quando è partito con Windows
        /// ("--tray"), sempre con l'icona nell'area di notifica.
        /// </summary>
        public static bool StaysInTray => (Settings.KeepRunningInTray || Start.Tray) && !Start.Sample;

        /// <summary>Icona nell'area di notifica quando DockPost deve restare in esecuzione a finestra chiusa.</summary>
        public static void UpdateTray()
        {
            if (Current == null) return;
            if (!StaysInTray)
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

        /// <summary>
        /// Richiesta da una seconda copia avviata (icona, menu Start, link mailto: da un altro programma): con un link
        /// si apre il messaggio da scrivere, altrimenti la finestra; "--tray" da solo non mostra nulla.
        /// </summary>
        public void HandleRequest(string[] args)
        {
            var request = StartOptions.Parse(args);
            if (request.Mailto is { } link && ApplicationLifetime is IClassicDesktopStyleApplicationLifetime { MainWindow: MainWindow main })
                main.ComposeMailto(link, external: true);
            else if (!request.Tray)
                ShowMain();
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
                    // gli argomenti (un link mailto:) passano alla copia già aperta
                    DockStudio.Core.Windows.SingleInstance.RequestShow(AppInfo.Identity, args);
                    return 0;
                }
                single.ListenForShowRequests(received => Dispatcher.UIThread.Post(() => (Application.Current as App)?.HandleRequest(received)), AppInfo.Identity);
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
