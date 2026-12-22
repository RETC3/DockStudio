using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Threading;
using DockPassword.Engine;
using DockPassword.Views;
using DockStudio.Core;
using DockStudio.Core.Localization;
using DockStudio.Core.Suite;
using DockStudio.Core.Windows;
using DockStudio.UI;

namespace DockPassword
{
    public sealed class App : Application
    {
        private static readonly JsonSettingsStore<Settings> Store = new(Path.Combine(AppInfo.DataFolder, "settings.json"));

        private readonly DispatcherTimer _forget = new() { Interval = TimeSpan.FromSeconds(30) };
        private Settings _settings = new();
        private IClassicDesktopStyleApplicationLifetime? _desktop;
        private MascotWindow? _mascot;
        private VaultWindow? _panel;
        private TrayIcon? _tray;
        private Vault? _vault;
        private Profiles? _profiles;
        private Profile? _profile;
        private uint? _secretCopied;
        private Online? _online;

        internal static SingleInstance? Instance { get; set; }

        public override void Initialize()
        {
            _settings = Store.Load();
            Languages.Set(_settings.Language);
            DockTheme.Apply(this, AppInfo.Accent, Enum.TryParse<Appearance>(_settings.Appearance, out var a) ? a : Appearance.System);
        }

        public override void OnFrameworkInitializationCompleted()
        {
            if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop && OperatingSystem.IsWindows())
            {
                _desktop = desktop;
                desktop.Exit += (_, _) => ForgetSecret();
                _profiles = new Profiles(AppInfo.DataFolder, Text.T("profile.first"), Text.T("profile.found"));
                _profiles.PurgeRemoved();
                _profile = _profiles.Find(_settings.ActiveProfile);
                _vault = OpenProfile(_profile);
                _forget.Tick += (_, _) => ForgetSecret();
                _online = new Online(_settings, Store, Exit);
                var minutes = new DispatcherTimer { Interval = TimeSpan.FromMinutes(1) };
                minutes.Tick += (_, _) => { if (_panel is { IsActive: true }) _online.CountMinute(); };
                minutes.Start();

                // Un errore in un'azione non deve far sparire la mascotte: si mostra e si continua.
                Dispatcher.UIThread.UnhandledException += (_, e) =>
                {
                    e.Handled = true;
                    _panel?.ShowError(e.Exception.Message);
                    _ = _online!.Report(e.Exception);
                };
                // Errore che chiude l'app: si prova a segnalarlo (se scelto) prima di uscire.
                AppDomain.CurrentDomain.UnhandledException += (_, e) =>
                {
                    if (e.ExceptionObject is Exception ex) Task.Run(() => _online!.Report(ex, fatal: true)).Wait(4000);
                };

                _mascot = new MascotWindow(_settings);
                _mascot.Clicked += TogglePanel;
                _mascot.Moved += () => Store.Save(_settings);
                _mascot.HideRequested += () => SetMascotVisible(false);
                _mascot.ExitRequested += Exit;
                // Chiusa da tastiera (Alt+F4), la mascotte si nasconde: l'app resta nell'area di notifica.
                _mascot.Closing += (_, e) =>
                {
                    if (e.CloseReason != WindowCloseReason.WindowClosing) return;
                    e.Cancel = true;
                    SetMascotVisible(false);
                };
                CreateTray();
                if (!_settings.MascotHidden) _mascot.Show();

                // Seconda apertura dell'exe: ricompaiono la mascotte e la tabella. Con --exit, invece, si chiude.
                Instance?.ListenForShowRequests(args => Dispatcher.UIThread.Post(args.Contains(Program.ExitArgument) ? Exit : ShowAll), AppInfo.Identity);
                _online.Start();

                if (Environment.ProcessPath is { } exe) new SuiteRegistry().Register(AppInfo.Identity.Name, AppInfo.Version, exe);
            }
            base.OnFrameworkInitializationCompleted();
        }

        private void CreateTray()
        {
            NativeMenuItem Item(string key, Action run)
            {
                var item = new NativeMenuItem(Text.T(key));
                item.Click += (_, _) => run();
                return item;
            }
            var menu = new NativeMenu();
            menu.Items.Add(Item("menu.open", OpenPanel));
            menu.Items.Add(Item("menu.show", () => SetMascotVisible(true)));
            menu.Items.Add(new NativeMenuItemSeparator());
            menu.Items.Add(Item("menu.exit", Exit));
            _tray = new TrayIcon { Icon = AppInfo.Icon, ToolTipText = "DockPassword", Menu = menu };
            _tray.Clicked += (_, _) => ShowAll();
            TrayIcon.SetIcons(this, new TrayIcons { _tray });
        }

        private void ShowAll()
        {
            SetMascotVisible(true);
            OpenPanel();
        }

        private void SetMascotVisible(bool visible)
        {
            _settings.MascotHidden = !visible;
            Store.Save(_settings);
            if (visible) _mascot!.Show();
            else _mascot!.Hide();
        }

        private void TogglePanel()
        {
            if (_panel != null) _panel.Close();
            else OpenPanel();
        }

        private void OpenPanel()
        {
            if (_panel != null)
            {
                _panel.Activate();
                return;
            }
            _panel = new VaultWindow(_vault!, Copy, _online, new ProfileChoice(_profiles!, _profile!, OpenProfile));
            _panel.ProfileChanged += (profile, vault) =>
            {
                _profile = profile;
                _vault = vault;
                _settings.ActiveProfile = profile.Id;
                Store.Save(_settings);
            };
            _panel.Closed += (_, _) =>
            {
                _panel = null;
                _mascot!.Mascot.IsOpen = false;
            };
            _mascot!.Mascot.IsOpen = true;
            _panel.ShowBeside(_mascot);
            if (!_online!.PrivacyChosen) _panel.AskPrivacy();
        }

#pragma warning disable CA1416 // DockPassword gira solo su Windows (vedi OnFrameworkInitializationCompleted)
        private Vault OpenProfile(Profile profile) => new(_profiles!.PathOf(profile), new WindowsProtector());
#pragma warning restore CA1416

        private bool Copy(string text, bool secret)
        {
            var version = Shell.Copy(_panel?.TryGetPlatformHandle()?.Handle ?? IntPtr.Zero, text, secret);
            _forget.Stop();
            _secretCopied = secret ? version : null;
            if (_secretCopied != null) _forget.Start();
            return version != null;
        }

        private void ForgetSecret()
        {
            _forget.Stop();
            if (_secretCopied is { } version) Shell.ClearIfUnchanged(version);
            _secretCopied = null;
        }

        private void Exit()
        {
            _panel?.Close();
            _tray?.Dispose();
            _desktop?.Shutdown();
        }
    }

    internal static class Program
    {
        /// <summary>Lo stesso nome sta in installer/DockPassword.iss (AppMutexName).</summary>
        public const string RunningMutexName = "DockPassword.Running";

        /// <summary>Chiude la copia già aperta: lo usano l'installer e il launcher DockStudio prima di aggiornare.</summary>
        public const string ExitArgument = "--exit";

        [STAThread]
        public static int Main(string[] args)
        {
            if (!OperatingSystem.IsWindows()) return 1;
            using var instance = SingleInstance.TryAcquire(AppInfo.Identity);
            if (instance == null)
            {
                SingleInstance.RequestShow(AppInfo.Identity, args);
                return 0;
            }
            if (args.Contains(ExitArgument)) return 0; // niente da chiudere
            App.Instance = instance;
            using var running = new Mutex(false, RunningMutexName); // "è aperta", per installer e launcher
            // Si resta attivi anche con la mascotte nascosta: si esce solo da Esci.
            return BuildAvaloniaApp().StartWithClassicDesktopLifetime(args, ShutdownMode.OnExplicitShutdown);
        }

        public static AppBuilder BuildAvaloniaApp() =>
            AppBuilder.Configure<App>().UsePlatformDetect().LogToTrace();
    }
}
