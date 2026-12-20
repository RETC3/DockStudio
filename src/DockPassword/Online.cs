using System;
using System.Threading.Tasks;
using Avalonia.Threading;
using DockStudio.Core;
using DockStudio.Core.Updates;
using DockStudio.Core.Windows;

namespace DockPassword
{
    /// <summary>
    /// Tutto quello che DockPassword fa su internet sta qui: cercare aggiornamenti e, solo se l'utente l'ha scelto,
    /// statistiche anonime e segnalazioni degli errori. L'archivio non passa mai da questa classe.
    /// </summary>
    public sealed class Online
    {
        private static readonly UpdateClient Client = new(AppInfo.Identity, typeof(AppInfo).Assembly);
        private static readonly UsageStats Usage = new(Client);
        private static readonly ErrorReports Errors = new(Client);

        private readonly Settings _settings;
        private readonly JsonSettingsStore<Settings> _store;
        private readonly Action _exit;
        private readonly DispatcherTimer _hourly = new() { Interval = TimeSpan.FromHours(1) };

        /// <param name="settings">Le impostazioni dell'app.</param>
        /// <param name="store">Dove si salvano.</param>
        /// <param name="exit">Chiude l'app, dopo aver avviato l'installer di un aggiornamento.</param>
        public Online(Settings settings, JsonSettingsStore<Settings> store, Action exit)
        {
            _settings = settings;
            _store = store;
            _exit = exit;
            _hourly.Tick += (_, _) => _ = CheckDailyAsync();
        }

        public UpdateClient Updates => Client;

        /// <summary>La nuova versione trovata, o null.</summary>
        public UpdateInfo? Available { get; private set; }

        /// <summary>È cambiata <see cref="Available"/>.</summary>
        public event Action? Changed;

        /// <summary>L'utente ha già scelto cosa condividere (nell'installer o nella finestra dell'app).</summary>
        public bool PrivacyChosen => _settings.PrivacyChoiceMade;

        public bool UsageChosen => UsageStats.Allowed(_settings);

        public bool ErrorsChosen => ErrorReports.Allowed(_settings);

        /// <summary>
        /// All'avvio: riprende la scelta fatta nell'installer e cerca aggiornamenti, poi li ricerca ogni giorno
        /// finché l'app resta aperta.
        /// </summary>
        public void Start()
        {
            if (!_settings.PrivacyChoiceMade && OperatingSystem.IsWindows() && InstallerPrivacyChoice.Take(AppInfo.Identity) is { } choice)
                ApplyPrivacy(choice.UsageStats, choice.ErrorReports);
            _ = CheckDailyAsync();
            _hourly.Start();
        }

        public void ApplyPrivacy(bool usage, bool errors)
        {
            _settings.ApplyPrivacy(usage, errors);
            _store.Save(_settings);
        }

        private async Task CheckDailyAsync()
        {
            if (_settings.LastUpdateCheck is { } last && DateTime.UtcNow - last < TimeSpan.FromHours(20)) return;
            try { await CheckAsync(); }
            catch (Exception) { return; } // senza internet non si disturba: si riprova tra un'ora
            await Usage.SendAsync(_settings, Installed);
            _store.Save(_settings);
        }

        /// <summary>Cerca subito una nuova versione. Lancia un'eccezione se il sito non risponde.</summary>
        public async Task<UpdateInfo?> CheckAsync()
        {
            Available = await Client.CheckAsync();
            _settings.LastUpdateCheck = DateTime.UtcNow;
            _store.Save(_settings);
            Changed?.Invoke();
            return Available;
        }

        /// <summary>Un minuto con la tabella in uso (conta solo se le statistiche sono state scelte).</summary>
        public void CountMinute()
        {
            if (UsageStats.AddUsageMinute(_settings)) _store.Save(_settings);
        }

        public Task Report(Exception error, bool fatal = false) =>
            Errors.SendAsync(_settings, error, fatal, fatal ? TimeSpan.FromSeconds(3) : null);

        /// <summary>Avvia l'installer scaricato e chiude l'app; null nella versione portatile, che non si aggiorna da sola.</summary>
        public Action<string>? Launch => !Installed ? null : setup =>
        {
            if (OperatingSystem.IsWindows()) InnoSetup.LaunchUpdate(setup);
            // L'installer aspetta che DockPassword sia chiusa, poi la riapre.
            _exit();
        };

        private static bool Installed => OperatingSystem.IsWindows() && InnoSetup.IsInstalled;
    }
}
