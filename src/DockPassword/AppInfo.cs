using System;
using System.IO;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Platform;
using DockStudio.Core;
using DockStudio.Core.Localization;
using DockStudio.Core.Updates;
using DockStudio.UI;

namespace DockPassword
{
    /// <summary>Chi è DockPassword per il nucleo e per l'interfaccia comune.</summary>
    public static class AppInfo
    {
        public static readonly AppIdentity Identity = new(
            Name: "DockPassword",
            SiteUrl: "https://getdockstudio.it/dockpassword",
            PagesUrl: "https://dockstudio.pages.dev/dockpassword",
            GitHubRepo: null,
            SetupAssetPattern: @"^DockPassword-Setup-[\d.]+\.exe$",
            EnvPrefix: "DOCKPASSWORD",
            StatsUrl: AppIdentity.SuiteStatsUrl);

        /// <summary>Il blu della suite, lo stesso della mascotte.</summary>
        public static readonly Color Accent = DockTheme.SuiteBlue;

        private static WindowIcon? _icon;

        public static WindowIcon Icon => _icon ??= new WindowIcon(AssetLoader.Open(new Uri("avares://DockPassword/Assets/app.ico")));

        public static DockBranding Branding => new(Identity, Accent, Text.Strings["app.tagline"]);

        public static Version Version => typeof(AppInfo).Assembly.GetName().Version ?? new Version(0, 0, 0);

        /// <summary>Cartella di archivio e impostazioni; DOCKPASSWORD_DATA la sostituisce per le prove.</summary>
        public static string DataFolder => Identity.Env("DATA") ?? Identity.DataFolder;

    }

    /// <summary>Testi di DockPassword (Lang/*.json).</summary>
    public static class Text
    {
        public static readonly Localizer Strings = new(typeof(Text).Assembly, "DockPassword.Lang.");

        public static string T(string key) => Strings[key];

        public static string F(string key, params object?[] args) => Strings.Format(key, args);
    }

    /// <summary>Impostazioni salvate. Mai password qui: il file non è cifrato.</summary>
    public sealed class Settings : IUsageStatsSettings
    {
        public string Language { get; set; } = Languages.Auto;
        public string Appearance { get; set; } = "System";

        /// <summary>Posizione della mascotte in pixel dello schermo; null = in basso a destra.</summary>
        public int? X { get; set; }
        public int? Y { get; set; }
        public bool MascotHidden { get; set; }

        /// <summary>Id del profilo aperto l'ultima volta (vedi Profiles); null = il primo.</summary>
        public string? ActiveProfile { get; set; }

        /// <summary>Ultimo controllo automatico degli aggiornamenti (UTC): al massimo uno al giorno.</summary>
        public DateTime? LastUpdateCheck { get; set; }

        public bool CheckForUpdates => true;

        /// <summary>Finché è false non si invia nulla.</summary>
        public bool PrivacyChoiceMade { get; set; }
        public bool SendUsageStats { get; set; }
        public bool SendErrorReports { get; set; }
        public string? InstallId { get; set; }
        public int UsageMinutes { get; set; }

        /// <summary>Registra la scelta; senza statistiche si cancellano codice e minuti accumulati.</summary>
        public void ApplyPrivacy(bool usage, bool errors)
        {
            PrivacyChoiceMade = true;
            SendUsageStats = usage;
            SendErrorReports = errors;
            if (usage) return;
            InstallId = null;
            UsageMinutes = 0;
        }
    }
}
