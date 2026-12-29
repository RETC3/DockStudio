using System;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Platform;
using DockStudio.Core;
using DockStudio.Core.Localization;
using DockStudio.Core.Updates;
using DockStudio.UI;

namespace DockPost
{
    /// <summary>Chi è DockPost per il nucleo e per l'interfaccia comune.</summary>
    public static class AppInfo
    {
        public static readonly AppIdentity Identity = new(
            Name: "DockPost",
            SiteUrl: "https://getdockstudio.it/dockpost",
            PagesUrl: "https://dockstudio.pages.dev/dockpost",
            GitHubRepo: null,
            SetupAssetPattern: @"^DockPost-Setup-[\d.]+\.exe$",
            EnvPrefix: "DOCKPOST",
            StatsUrl: AppIdentity.SuiteStatsUrl);

        /// <summary>Arancio: caldo, distinto dal blu della suite, dal verde di DockSpace e dal rosso di DockPDF.</summary>
        public static readonly Color DefaultAccent = Color.Parse("#0897A8");

        /// <summary>Colori che si possono scegliere in Opzioni › Colore principale.</summary>
        public static readonly string[] AccentChoices = { "#0897A8", "#F07A1A", "#1A73E8", "#5B5BD6", "#8E44AD", "#C2255C", "#D63031", "#2B8A3E" };

        /// <summary>Colore principale: quello scelto nelle Opzioni, altrimenti il turchese di DockPost.</summary>
        public static Color Accent =>
            App.Settings.AccentColor is { } hex && Color.TryParse(hex, out var c) ? c : DefaultAccent;

        private static WindowIcon? _icon;

        public static WindowIcon Icon => _icon ??= new WindowIcon(AssetLoader.Open(new Uri("avares://DockPost/Assets/app.ico")));

        public static readonly UpdateClient Updates = new(Identity, typeof(AppInfo).Assembly);
        public static readonly UsageStats Usage = new(Updates);
        public static readonly ErrorReports Errors = new(Updates);

        public static DockBranding Branding => new(Identity, Accent, Text.Strings["app.tagline"]);

        public static Version Version => typeof(AppInfo).Assembly.GetName().Version ?? new Version(0, 0, 0);
    }

    /// <summary>Testi di DockPost (Lang/*.json).</summary>
    public static class Text
    {
        public static readonly Localizer Strings = new(typeof(Text).Assembly, "DockPost.Lang.");

        public static string T(string key) => Strings[key];

        public static string F(string key, params object?[] args) => Strings.Format(key, args);
    }

    /// <summary>Impostazioni salvate di DockPost (gli account stanno a parte, in accounts.json).</summary>
    public sealed class Settings : IUsageStatsSettings
    {
        public bool CheckForUpdates => true;
        public bool PrivacyChoiceMade { get; set; }
        public bool SendUsageStats { get; set; }
        public bool SendErrorReports { get; set; }
        public int UsageMinutes { get; set; }
        public string? InstallId { get; set; }

        public void ApplyPrivacy(bool usage, bool errors)
        {
            PrivacyChoiceMade = true;
            SendUsageStats = usage;
            SendErrorReports = errors;
            if (usage) return;
            InstallId = null;
            UsageMinutes = 0;
        }

        public string Appearance { get; set; } = "System";
        public string Language { get; set; } = Languages.Auto;
        public DateTime? LastUpdateCheck { get; set; }
        public double? Width { get; set; }
        public double? Height { get; set; }
        public double FolderPaneWidth { get; set; } = 230;
        public double ListPaneWidth { get; set; } = 380;

        /// <summary>Ogni quanti minuti controllare la posta nuova (0 = solo a mano).</summary>
        public int CheckEveryMinutes { get; set; } = 5;

        /// <summary>Ricevi la posta appena arriva: la Posta in arrivo resta in ascolto del server (IDLE).</summary>
        public bool InstantMail { get; set; } = true;

        /// <summary>Rete a consumo: "Ask" (chiedi), "Download" (scarica lo stesso) o "Hold" (non scaricare da solo).</summary>
        public string MeteredNetwork { get; set; } = "Ask";

        /// <summary>Stato invio/ricezione: "Non visualizzare questa finestra durante l'invio o la ricezione".</summary>
        public bool HideSyncStatus { get; set; }
        /// <summary>Stato invio/ricezione con i dettagli aperti (schede Attività ed Errori).</summary>
        public bool SyncStatusDetails { get; set; } = true;

        /// <summary>Lavora offline: nessuna connessione finché non si toglie (Invia/Ricevi › Offline).</summary>
        public bool WorkOffline { get; set; }

        /// <summary>Mittenti di cui mostrare sempre le immagini remote (indirizzi in minuscolo).</summary>
        public System.Collections.Generic.List<string> TrustedImageSenders { get; set; } = new();

        // ---- Visualizza ----
        /// <summary>"Right", "Bottom" o "Off".</summary>
        public string ReadingPane { get; set; } = "Right";
        public bool FolderPaneVisible { get; set; } = true;
        public bool GroupByDate { get; set; } = true;
        /// <summary>Nome di <see cref="DockPost.Engine.MessageSort"/>.</summary>
        public string Sort { get; set; } = "Date";
        public bool SortDescending { get; set; } = true;
        /// <summary>Cambia visualizzazione: "Compact" (schede con mittente, oggetto e anteprima) o "Single" (tabella a colonne).</summary>
        public string ListView { get; set; } = "Compact";
        /// <summary>Colonne della visualizzazione Singola, nell'ordine (Aggiungi colonne).</summary>
        public System.Collections.Generic.List<string> ListColumns { get; set; } = new(DefaultColumns);
        public static readonly string[] DefaultColumns = { "Attachment", "From", "Subject", "Date", "Size", "Categories", "Flag" };
        /// <summary>Righe di anteprima del testo nell'elenco (0 = nessuna).</summary>
        public int PreviewLines { get; set; } = 1;
        /// <summary>Riduci spaziatura: righe più fitte nell'elenco.</summary>
        public bool CompactSpacing { get; set; }
        /// <summary>Mostra come conversazioni.</summary>
        public bool Conversations { get; set; }
        /// <summary>Impostazioni conversazioni: anche i messaggi di altre cartelle (Posta inviata).</summary>
        public bool ConversationOtherFolders { get; set; } = true;
        /// <summary>Impostazioni conversazioni: apri sempre la conversazione scelta.</summary>
        public bool ConversationAutoExpand { get; set; } = true;
        /// <summary>Barra Da fare a destra con i messaggi da completare.</summary>
        public bool ToDoBar { get; set; }
        public double ToDoBarWidth { get; set; } = 260;
        /// <summary>Giorno (yyyy-MM-dd) in cui la Finestra promemoria si è aperta da sola: una volta al giorno.</summary>
        public string? RemindersShownOn { get; set; }
        /// <summary>Mostra Posta in arrivo evidenziata: la Posta in arrivo divisa in Evidenziata e Altro.</summary>
        public bool FocusedInbox { get; set; }
        /// <summary>Mittenti spostati a mano: sempre in Evidenziata, o sempre in Altro.</summary>
        public System.Collections.Generic.List<string> FocusedSenders { get; set; } = new();
        public System.Collections.Generic.List<string> OtherSenders { get; set; } = new();
        public bool FavoritesCollapsed { get; set; }
        public bool SearchFoldersCollapsed { get; set; }
        public System.Collections.Generic.List<string> CollapsedAccounts { get; set; } = new();
        /// <summary>Cartelle con le sottocartelle in vista (account|percorso); le altre sono chiuse.</summary>
        public System.Collections.Generic.List<string> ExpandedFolders { get; set; } = new();

        /// <summary>Scegliendo un messaggio lo si segna letto; spento, resta da leggere finché non lo si segna.</summary>
        public bool MarkReadOnSelect { get; set; } = true;
        /// <summary>Quante volte si è spostata la posta in ogni cartella (account|percorso), per il riquadro Sposta.</summary>
        public System.Collections.Generic.List<MoveTarget> MoveTargets { get; set; } = new();

        // ---- Calendario ----
        /// <summary>Vista del calendario: Day, WorkWeek, Week o Month.</summary>
        public string CalendarView { get; set; } = "WorkWeek";
        /// <summary>Promemoria dei nuovi appuntamenti, in minuti prima (-1: nessuno).</summary>
        public int DefaultReminder { get; set; } = 15;
        /// <summary>L'ultimo calendario in cui si è creato un appuntamento.</summary>
        public string? LastCalendar { get; set; }

        // ---- Opzioni ----
        /// <summary>Colore principale scelto (#RRGGBB) o null per il turchese di DockPost.</summary>
        public string? AccentColor { get; set; }
        /// <summary>Con il tema scuro, i messaggi restano su pagina chiara con i loro colori.</summary>
        public bool LightMessages { get; set; }
        /// <summary>Barra superiore nei colori dei riquadri invece che nel colore principale.</summary>
        public bool PlainTitleBar { get; set; }
        /// <summary>Nastro nascosto: le schede restano, un clic lo mostra.</summary>
        public bool HideRibbon { get; set; }
        /// <summary>Barra del titolo di Windows (dal prossimo avvio).</summary>
        public bool SystemTitleBar { get; set; }
        /// <summary>Formato delle date: "system" o un formato .NET (yyyy-MM-dd, dd/MM/yyyy, d MMM yyyy).</summary>
        public string DateFormat { get; set; } = "system";
        public bool Clock12 { get; set; }
        /// <summary>Data e ora complete nell'elenco dei messaggi.</summary>
        public bool FullDateInList { get; set; }
        /// <summary>Chiudendo la finestra DockPost resta nell'area di notifica e controlla la posta.</summary>
        public bool KeepRunningInTray { get; set; } = true;
        /// <summary>Avviso sul desktop quando arriva posta nuova in Posta in arrivo (non con la finestra in primo piano).</summary>
        public bool NewMailAlert { get; set; } = true;
        /// <summary>
        /// Versione delle impostazioni salvate, per cambiare un valore iniziale anche a chi le ha già:
        /// 1 = DockPost resta nell'area di notifica a finestra chiusa (dalla 1.6.0).
        /// </summary>
        public int SettingsVersion { get; set; }

        /// <summary>Cartelle di ricerca: nome e testo della ricerca (stesso linguaggio della casella di ricerca).</summary>
        public System.Collections.Generic.List<SavedSearch> SavedSearches { get; set; } = new();

        // ---- Organizzare la posta ----
        /// <summary>Categorie colorate; null = quelle iniziali, nella lingua del programma.</summary>
        public System.Collections.Generic.List<DockPost.Engine.MailCategory>? Categories { get; set; }
        /// <summary>Regole sulla posta in arrivo, nell'ordine in cui si applicano.</summary>
        public System.Collections.Generic.List<DockPost.Engine.MailRule> Rules { get; set; } = new();
        /// <summary>Azioni rapide; null = quelle iniziali.</summary>
        public System.Collections.Generic.List<DockPost.Engine.QuickStep>? QuickSteps { get; set; }
        /// <summary>Mittenti bloccati: indirizzi o domini ("@esempio.it"), in minuscolo.</summary>
        public System.Collections.Generic.List<string> BlockedSenders { get; set; } = new();
    }

    /// <summary>Una cartella in cui si è spostata la posta, e quante volte.</summary>
    public sealed class MoveTarget
    {
        public string Folder { get; set; } = "";
        public int Count { get; set; }
    }

    public sealed class SavedSearch
    {
        public string Name { get; set; } = "";
        public string Query { get; set; } = "";
    }
}
