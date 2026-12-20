using System;
using System.IO;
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
        private uint? _secretCopied;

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
                _vault = new Vault(AppInfo.VaultPath, new WindowsProtector());
                _forget.Tick += (_, _) => ForgetSecret();

                // Un errore in un'azione non deve far sparire la mascotte: si mostra e si continua.
                Dispatcher.UIThread.UnhandledException += (_, e) =>
                {
                    e.Handled = true;
                    _panel?.ShowError(e.Exception.Message);
                };

                _mascot = new MascotWindow(_settings);
                _mascot.Clicked += TogglePanel;
                _mascot.Moved += () => Store.Save(_settings);
                _mascot.HideRequested += () => SetMascotVisible(false);
                _mascot.ExitRequested += Exit;
                CreateTray();
                if (!_settings.MascotHidden) _mascot.Show();

                // Seconda apertura dell'exe: ricompaiono la mascotte e la tabella.
                Instance?.ListenForShowRequests(() => Dispatcher.UIThread.Post(ShowAll));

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
            _panel = new VaultWindow(_vault!, Copy);
            _panel.Closed += (_, _) =>
            {
                _panel = null;
                _mascot!.Mascot.IsOpen = false;
            };
            _mascot!.Mascot.IsOpen = true;
            _panel.ShowBeside(_mascot);
        }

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
        [STAThread]
        public static int Main(string[] args)
        {
            if (!OperatingSystem.IsWindows()) return 1;
            using var instance = SingleInstance.TryAcquire(AppInfo.Identity);
            if (instance == null)
            {
                SingleInstance.RequestShow(AppInfo.Identity);
                return 0;
            }
            App.Instance = instance;
            // Si resta attivi anche con la mascotte nascosta: si esce solo da Esci.
            return BuildAvaloniaApp().StartWithClassicDesktopLifetime(args, ShutdownMode.OnExplicitShutdown);
        }

        public static AppBuilder BuildAvaloniaApp() =>
            AppBuilder.Configure<App>().UsePlatformDetect().LogToTrace();
    }
}
