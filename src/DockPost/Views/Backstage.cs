using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using DockPost.Engine;
using DockStudio.Core.Licensing;
using DockStudio.Core.Localization;
using DockStudio.UI;
using DockStudio.UI.Windows;
using static DockPost.Text;
using UiTextBlock = Avalonia.Controls.TextBlock;

namespace DockPost.Views
{
    /// <summary>
    /// La pagina File: a sinistra Indietro, Info, Apri ed esporta, Salva con nome, Salva allegati, Stampa, Opzioni,
    /// Informazioni, Esci; a destra la pagina scelta, a schede con righe "titolo, spiegazione, comando".
    /// </summary>
    public sealed class Backstage : Grid
    {
        private readonly MainWindow _main;
        private readonly StackPanel _nav = new() { Spacing = 2, Margin = new Thickness(0, 12, 0, 0) };
        private readonly ScrollViewer _content = new() { HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
        private readonly Dictionary<string, Button> _items = new();
        private string _page = "";
        private Account? _account;

        public Backstage(MainWindow main, string page)
        {
            _main = main;
            ColumnDefinitions = new ColumnDefinitions("210,*");
            var left = new Border { Child = _nav, BorderThickness = new Thickness(0, 0, 1, 0) };
            left.Bind(Border.BorderBrushProperty, left.GetResourceObservable("DockLine"));
            left.Bind(Border.BackgroundProperty, left.GetResourceObservable("DockSurface"));
            Children.Add(left);
            Grid.SetColumn(_content, 1);
            Children.Add(_content);

            AddItem("back", Icons.Back, T("file.back"), () => Back?.Invoke());
            AddGap();
            AddItem("info", Icons.Info, T("file.info"), () => Show("info"));
            AddItem("open", Icons.Folder, T("file.open"), () => Show("open"));
            AddGap();
            var selected = main.SelectedMessage != null;
            AddItem("saveAs", Icons.Save, T("file.saveAs"), async () => await SaveAs(), selected);
            AddItem("saveAttachments", Icons.Attach, T("file.saveAttachments"), async () => await SaveAttachments(), selected && main.SelectedMessage!.HasAttachments);
            AddItem("print", Icons.Print, T("file.print"), async () => await Print(), selected);
            AddGap();
            AddItem("options", Icons.Settings, T("file.options"), () => Show("options"));
            AddItem("about", Icons.Star, T("file.about"), () => Show("about"));
            AddItem("exit", Icons.Close, T("menu.exit"), main.Exit);
            _account = main.Mail.Accounts.Items.FirstOrDefault();
            Show(page);
        }

        public event Action? Back;

        private void AddGap() => _nav.Children.Add(new Border { Height = 10 });

        private void AddItem(string key, string glyph, string text, Action action, bool enabled = true)
        {
            var b = new Button
            {
                Content = Icons.Label(glyph, text), Classes = { "flat" }, HorizontalAlignment = HorizontalAlignment.Stretch,
                HorizontalContentAlignment = HorizontalAlignment.Left, Padding = new Thickness(16, 9), CornerRadius = new CornerRadius(0),
                BorderThickness = new Thickness(3, 0, 0, 0), BorderBrush = Brushes.Transparent, IsEnabled = enabled,
            };
            b.Click += (_, _) => action();
            _items[key] = b;
            _nav.Children.Add(b);
        }

        private void Show(string page)
        {
            _page = page;
            foreach (var (k, b) in _items)
            {
                bool on = k == page;
                b.BorderBrush = on ? new SolidColorBrush(AppInfo.Accent) : Brushes.Transparent;
                b.Background = on ? new SolidColorBrush(AppInfo.Accent, 0.16) : Brushes.Transparent;
                b.FontWeight = on ? FontWeight.SemiBold : FontWeight.Normal;
            }
            var body = new StackPanel { Spacing = 18, Margin = new Thickness(36, 24, 36, 36), MaxWidth = 820, HorizontalAlignment = HorizontalAlignment.Left };
            switch (page)
            {
                case "open": BuildOpen(body); break;
                case "options": BuildOptions(body); break;
                case "about": BuildAbout(body); break;
                default: BuildInfo(body); break;
            }
            _content.Content = body;
            _content.Offset = default;
        }

        // ---- Mattoni delle pagine -------------------------------------------------------------------------

        private static UiTextBlock Title(string text) => new() { Text = text, FontSize = 24, FontWeight = FontWeight.SemiBold };

        private static UiTextBlock Muted(string text, double size = 12) =>
            new() { Text = text, Classes = { "muted" }, FontSize = size, TextWrapping = TextWrapping.Wrap };

        /// <summary>Scheda con titolo, spiegazione e righe separate da una linea.</summary>
        private static Border Card(string title, string? intro, params Control[] rows)
        {
            var panel = new StackPanel { Spacing = 0 };
            panel.Children.Add(new UiTextBlock { Text = title, FontWeight = FontWeight.SemiBold, FontSize = 15, Margin = new Thickness(0, 0, 0, 4) });
            if (intro != null) panel.Children.Add(Muted(intro, 12.5));
            for (int i = 0; i < rows.Length; i++)
            {
                if (i > 0 || intro != null)
                {
                    var line = new Border { Height = 1, Margin = new Thickness(0, 10) };
                    line.Bind(Border.BackgroundProperty, line.GetResourceObservable("DockLine"));
                    if (i > 0) panel.Children.Add(line);
                    else panel.Children.Add(new Border { Height = 8 });
                }
                panel.Children.Add(rows[i]);
            }
            return new Border { Classes = { "card" }, Child = panel, Padding = new Thickness(20, 16) };
        }

        /// <summary>Un periodo di posta da sincronizzare, in parole ("Ultimi 90 giorni", "Ultimi 2 anni").</summary>
        internal static string PeriodName(int days) => days switch
        {
            0 => T("info.allMail"),
            365 => T("info.year"),
            _ when days % 365 == 0 => F("info.years", days / 365),
            _ => F("info.days", days),
        };

        /// <summary>Riga: titolo e spiegazione a sinistra, comandi a destra.</summary>
        private static Control Row(string title, string? detail, params Control[] commands)
        {
            var row = new DockPanel();
            var right = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(16, 0, 0, 0) };
            foreach (var c in commands) right.Children.Add(c);
            DockPanel.SetDock(right, Dock.Right);
            row.Children.Add(right);
            var text = new StackPanel { Spacing = 2, VerticalAlignment = VerticalAlignment.Center };
            text.Children.Add(new UiTextBlock { Text = title, TextWrapping = TextWrapping.Wrap });
            if (!string.IsNullOrEmpty(detail)) text.Children.Add(Muted(detail));
            row.Children.Add(text);
            return row;
        }

        private static Button Command(string text, Action action, bool danger = false)
        {
            var b = new Button { Content = text, Padding = new Thickness(10, 4) };
            if (danger) b.Foreground = new SolidColorBrush(Color.Parse("#E5484D"));
            b.Click += (_, _) => action();
            return b;
        }

        private static ToggleSwitch Switch(bool value, Action<bool> changed)
        {
            var t = new ToggleSwitch { IsChecked = value, OnContent = "", OffContent = "", MinWidth = 0 };
            t.IsCheckedChanged += (_, _) => changed(t.IsChecked == true);
            return t;
        }

        /// <summary>Scelta tra poche voci affiancate (Sistema | Chiaro | Scuro).</summary>
        private static Control Segmented(IReadOnlyList<(string Text, object Value)> options, object current, Action<object> chosen)
        {
            var panel = new StackPanel { Orientation = Orientation.Horizontal };
            var buttons = new List<ToggleButton>();
            foreach (var (text, value) in options)
            {
                var b = new ToggleButton { Content = text, IsChecked = Equals(value, current), Padding = new Thickness(10, 3), CornerRadius = new CornerRadius(0), Margin = new Thickness(0) };
                b.Click += (_, _) =>
                {
                    foreach (var other in buttons) other.IsChecked = other == b;
                    chosen(value);
                };
                buttons.Add(b);
                panel.Children.Add(b);
            }
            var border = new Border { Child = panel, CornerRadius = new CornerRadius(6), ClipToBounds = true, BorderThickness = new Thickness(1) };
            border.Bind(Border.BorderBrushProperty, border.GetResourceObservable("DockLine"));
            return border;
        }

        private static ComboBox Choice<T>(IReadOnlyList<(string Text, T Value)> options, T current, Action<T> chosen, double width = 200)
        {
            var combo = new ComboBox { ItemsSource = options.Select(o => o.Text).ToList(), Width = width };
            combo.SelectedIndex = Math.Max(0, options.ToList().FindIndex(o => Equals(o.Value, current)));
            combo.SelectionChanged += (_, _) => { if (combo.SelectedIndex >= 0) chosen(options[combo.SelectedIndex].Value); };
            return combo;
        }

        private static void Save() => App.SettingsStore.Save(App.Settings);

        private Window? Owner => TopLevel.GetTopLevel(this) as Window;

        // ---- Info ----------------------------------------------------------------------------------------

        private void BuildInfo(StackPanel body)
        {
            body.Children.Add(Title(T("info.title")));
            var accounts = _main.Mail.Accounts.Items;
            var add = new Button { Content = Icons.Label(Icons.Add, T("info.addAccount")), Padding = new Thickness(10, 4) };
            add.Click += async (_, _) => { await _main.AddAccount(); _account = _main.Mail.Accounts.Items.LastOrDefault(); Show("info"); };
            if (accounts.Count == 0)
            {
                body.Children.Add(Muted(T("info.noAccounts"), 13));
                body.Children.Add(add);
                return;
            }
            if (_account == null || !accounts.Contains(_account)) _account = accounts[0];
            var account = _account;
            var picker = Choice(accounts.Select(a => (a.Email + "  ·  " + (a.Auth == AuthKind.Microsoft ? "Microsoft" : T("info.imapSmtp")), a)).ToList(), account,
                a => { _account = a; Show("info"); }, 420);
            body.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { picker, add } });

            var server = F("info.servers", account.Imap.Host, account.Imap.Port, account.Smtp.Host, account.Smtp.Port);
            var serverButton = Command(T("info.serverSettings"), async () =>
            {
                if (Owner is not { } owner) return;
                if (await new ServerSettingsWindow(_main.Mail, account).ShowDialog<bool>(owner)) Show("info");
            });
            Control secret = account.Auth == AuthKind.Microsoft
                ? Command(T("info.signInAgain"), async () =>
                {
                    if (_main.Mail.Microsoft is { IsConfigured: true } ms)
                        try { await ms.SignInAsync(account.UserName, CancellationToken.None); } catch (Exception) { }
                })
                : Command(T("info.password"), async () =>
                {
                    if (Owner is { } owner) await new PasswordWindow(_main.Mail, account).ShowDialog<bool>(owner);
                });
            var days = Choice(Account.Periods.Select(d => (PeriodName(d), d)).ToList(), account.DaysToKeep, v =>
            {
                bool wider = v == 0 || (account.DaysToKeep > 0 && v > account.DaysToKeep);
                account.DaysToKeep = v;
                _main.Mail.Accounts.Save();
                // periodo più lungo: si scarica subito la posta più vecchia
                if (wider) _main.SyncNow();
            }, 160);
            body.Children.Add(Card(T("info.accountSettings"), T("info.accountSettingsIntro"),
                Row(string.IsNullOrWhiteSpace(account.DisplayName) ? account.Email : $"{account.DisplayName} <{account.Email}>", server, serverButton, secret),
                Row(T("info.keepMail"), T("info.keepMailDetail"), days),
                Row(T("info.signature"), F("info.signatureDetail",
                        _main.Mail.Signatures.For(account, response: false)?.Name ?? T("info.noSignature"),
                        _main.Mail.Signatures.For(account, response: true)?.Name ?? T("info.noSignature")),
                    Command(T("info.signatureButton"), async () =>
                    {
                        if (Owner is not { } owner) return;
                        var window = new SignatureWindow(_main.Mail, account.Id);
                        await window.ShowDialog(owner);
                        if (window.Saved) Show("info");
                    })),
                Row(T("info.remove"), null, Command(T("info.removeButton"), async () =>
                {
                    await _main.RemoveAccount(account);
                    _account = null;
                    Show("info");
                }, danger: true))));

            var trusted = App.Settings.TrustedImageSenders.Count;
            body.Children.Add(Card(T("info.privacy"), T("info.privacyIntro"),
                Row(F("info.trustedSenders", trusted), T("info.trustedDetail"),
                    Command(T("info.forget"), () => { App.Settings.TrustedImageSenders.Clear(); Save(); Show("info"); }))));
        }

        // ---- Apri ed esporta -----------------------------------------------------------------------------

        private void BuildOpen(StackPanel body)
        {
            body.Children.Add(Title(T("open.title")));
            body.Children.Add(Card(T("open.fileTitle"), T("open.fileIntro"),
                Row(T("open.fileNote"), null, Command(T("open.openButton"), async () => await OpenMessageFile()))));
            body.Children.Add(Card(T("pst.importTitle"), T("pst.importIntro"),
                Row(T("pst.importNote"), null, Command(T("pst.importButton"), async () => await ImportPst()))));
            body.Children.Add(Card(T("pst.exportTitle"), T("pst.exportIntro"),
                Row(T("pst.exportNote"), null, Command(T("pst.exportButton"), async () =>
                {
                    if (Owner is { } owner && _main.Mail.Accounts.All.FirstOrDefault() is { } first)
                        await new ExportPstWindow(_main.Mail, _account ?? first).ShowDialog(owner);
                }))));
            var folder = _main.Mail.DataFolder;
            long size = 0;
            try { size = new DirectoryInfo(Path.Combine(folder, "mail")).EnumerateFiles("*", SearchOption.AllDirectories).Sum(f => f.Length); } catch (Exception) { }
            body.Children.Add(Card(T("open.dataTitle"), T("open.dataIntro"),
                Row(folder, F("open.dataSize", ReadingPane.FormatSize(size)),
                    Command(T("open.showFolder"), () => { try { Shell.OpenFile(folder); } catch (Exception) { } }))));
        }

        private async Task ImportPst()
        {
            if (Owner is not { } owner) return;
            var files = await owner.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                Title = T("pst.importTitle"), FileTypeFilter = new[] { ExportPstWindow.FileType },
            });
            if (files.FirstOrDefault()?.TryGetLocalPath() is not { } path) return;
            await new ImportPstWindow(_main.Mail, path).ShowDialog(owner);
        }

        private async Task OpenMessageFile()
        {
            if (Owner?.StorageProvider is not { } storage) return;
            var files = await storage.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                Title = T("open.fileTitle"),
                FileTypeFilter = new[] { new FilePickerFileType(T("open.emlType")) { Patterns = new[] { "*.eml" } } },
            });
            var path = files.FirstOrDefault()?.TryGetLocalPath();
            if (path == null) return;
            try
            {
                var content = MessageContent.Load(path);
                var pane = new ReadingPane();
                var row = new MessageRow(0, 0, 0, content.Message.MessageId, content.Message.Subject ?? "", "", "", "", "", content.Message.Date, true, false, false,
                    content.Attachments.Count > 0, "", true);
                pane.Show(row, content, false);
                new Window
                {
                    Title = Path.GetFileName(path), Icon = AppInfo.Icon, Width = 900, Height = 760, Content = pane, Classes = { "dock" },
                    WindowStartupLocation = WindowStartupLocation.CenterOwner,
                }.Show(Owner!);
            }
            catch (Exception ex)
            {
                if (Owner is { } owner) await new ConfirmWindow(T("open.fileTitle"), F("open.failed", ex.Message), "OK").ShowDialog<bool>(owner);
            }
        }

        // ---- Salva, allegati, stampa ---------------------------------------------------------------------

        private async Task<MessageContent?> SelectedContent()
        {
            if (_main.SelectedMessage is not { } row) return null;
            try { return await _main.Mail.OpenAsync(row, CancellationToken.None); }
            catch (Exception) { return null; }
        }

        private static string SafeName(string subject)
        {
            var name = string.IsNullOrWhiteSpace(subject) ? "messaggio" : subject.Trim();
            foreach (var c in Path.GetInvalidFileNameChars()) name = name.Replace(c, '_');
            return name.Length > 80 ? name[..80] : name;
        }

        private async Task SaveAs()
        {
            if (_main.SelectedMessage is not { } row || Owner is not { } owner) return;
            var content = await SelectedContent();
            if (content == null) return;
            if (await SaveMessageAs(owner, row, content)) Back?.Invoke();
        }

        private async Task SaveAttachments()
        {
            if (Owner is not { } owner) return;
            var content = await SelectedContent();
            if (content == null) return;
            if (await SaveMessageAttachments(owner, content)) Back?.Invoke();
        }

        private async Task Print()
        {
            var content = await SelectedContent();
            if (content == null || _main.SelectedMessage is not { } row) return;
            await PrintMessage(row, content);
            Back?.Invoke();
        }

        /// <summary>Salva con nome: il messaggio in un file .eml. Anche dalla finestra del messaggio.</summary>
        internal static async Task<bool> SaveMessageAs(TopLevel owner, MessageRow row, MessageContent content)
        {
            var file = await owner.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
            {
                Title = T("file.saveAs"),
                SuggestedFileName = SafeName(row.Subject) + ".eml",
                DefaultExtension = "eml",
                FileTypeChoices = new[] { new FilePickerFileType(T("open.emlType")) { Patterns = new[] { "*.eml" } } },
            });
            if (file == null) return false;
            await using var stream = await file.OpenWriteAsync();
            await content.Message.WriteToAsync(stream);
            return true;
        }

        /// <summary>Salva allegati in una cartella scelta, che poi si apre.</summary>
        internal static async Task<bool> SaveMessageAttachments(TopLevel owner, MessageContent content)
        {
            if (content.Attachments.Count == 0) return false;
            var folders = await owner.StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions { Title = T("file.saveAttachments") });
            var folder = folders.FirstOrDefault()?.TryGetLocalPath();
            if (folder == null) return false;
            MessageExport.SaveAttachments(content, folder);
            try { Shell.OpenFile(folder); } catch (Exception) { }
            return true;
        }

        /// <summary>Stampa: il messaggio in una pagina che si apre nel browser, con la finestra di stampa.</summary>
        internal static async Task PrintMessage(MessageRow row, MessageContent content)
        {
            var labels = new QuoteLabels(T("compose.replyPrefix"), T("compose.forwardPrefix"), T("quote.from"), T("quote.sent"), T("quote.to"), T("quote.cc"), T("quote.subject"));
            var html = MessageExport.PrintableHtml(content, labels, Languages.Culture, App.Settings.TrustedImageSenders.Contains(row.FromAddress.ToLowerInvariant()));
            var folder = Path.Combine(Path.GetTempPath(), "DockPost");
            Directory.CreateDirectory(folder);
            var path = Path.Combine(folder, "stampa-" + Guid.NewGuid().ToString("N")[..8] + ".html");
            await File.WriteAllTextAsync(path, html);
            // si apre nel browser, che mostra subito la finestra di stampa
            Shell.OpenFile(path);
        }

        // ---- Opzioni -------------------------------------------------------------------------------------

        private void BuildOptions(StackPanel body)
        {
            var s = App.Settings;
            body.Children.Add(Title(T("file.options")));

            var theme = Segmented(Enum.GetValues<Appearance>().Select(a => (T("appearance." + a.ToString().ToLowerInvariant()), (object)a)).ToList(),
                Enum.TryParse<Appearance>(s.Appearance, out var current) ? current : Appearance.System,
                v =>
                {
                    s.Appearance = v.ToString()!;
                    DockTheme.SetAppearance(Application.Current!, (Appearance)v);
                    Save();
                });

            var swatches = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
            foreach (var hex in AppInfo.AccentChoices)
            {
                var color = Color.Parse(hex);
                bool on = AppInfo.Accent == color;
                var b = new Button
                {
                    Width = 22, Height = 22, Padding = new Thickness(0), CornerRadius = new CornerRadius(11), Background = new SolidColorBrush(color),
                    BorderThickness = new Thickness(on ? 2 : 0), BorderBrush = Brushes.White,
                };
                ToolTip.SetTip(b, hex);
                b.Click += (_, _) =>
                {
                    s.AccentColor = color == AppInfo.DefaultAccent ? null : hex;
                    Save();
                    App.Reopen("options");
                };
                swatches.Children.Add(b);
            }

            var dateFormats = new (string, string)[]
            {
                (T("options.dateSystem") + " (" + DateTime.Today.ToString("d", Languages.Culture) + ")", "system"),
                (DateTime.Today.ToString("yyyy-MM-dd"), "yyyy-MM-dd"),
                (DateTime.Today.ToString("dd/MM/yyyy"), "dd/MM/yyyy"),
                (DateTime.Today.ToString("d MMM yyyy", Languages.Culture), "d MMM yyyy"),
            };
            var languages = new (string, string)[] { (T("options.languageSystem"), Languages.Auto), ("Italiano", "it"), ("English", "en") };

            body.Children.Add(Card(T("options.general"), null,
                Row(T("options.theme"), null, theme),
                Row(T("options.lightMessages"), T("options.lightMessagesDetail"), Switch(s.LightMessages, v => { s.LightMessages = v; Save(); })),
                Row(T("options.accent"), T("options.accentDetail"), swatches),
                Row(T("options.plainTitle"), T("options.plainTitleDetail"), Switch(s.PlainTitleBar, v => { s.PlainTitleBar = v; Save(); App.Reopen("options"); })),
                Row(T("options.hideRibbon"), T("options.hideRibbonDetail"), Switch(s.HideRibbon, v => { s.HideRibbon = v; Save(); })),
                Row(T("options.systemTitle"), T("options.nextStart"), Switch(s.SystemTitleBar, v => { s.SystemTitleBar = v; Save(); })),
                Row(T("options.dates"), T("options.datesDetail"), Choice(dateFormats, s.DateFormat, v => { s.DateFormat = v; Save(); }, 230)),
                Row(T("options.clock"), null, Segmented(new (string, object)[] { (T("options.clock24"), false), (T("options.clock12"), true) }, s.Clock12, v => { s.Clock12 = (bool)v; Save(); })),
                Row(T("options.fullDate"), null, Switch(s.FullDateInList, v => { s.FullDateInList = v; Save(); })),
                Row(T("options.tray"), T("options.trayDetail"), Switch(s.KeepRunningInTray, v => { s.KeepRunningInTray = v; Save(); App.UpdateTray(); })),
                Row(T("options.language"), T("options.languageDetail"), Choice(languages, s.Language, v =>
                {
                    s.Language = v;
                    Save();
                    Languages.Set(v);
                    App.Reopen("options");
                }, 200))));

            // Windows: avvio all'accesso e programma di posta per i link mailto: (solo con DockPost installato)
            if (OperatingSystem.IsWindows() && Shell.IsInstalled)
            {
                bool registered = Platform.WindowsIntegration.IsRegisteredForMailto;
                body.Children.Add(Card(T("options.windows"), null,
                    Row(T("options.startup"), T("options.startupDetail"), Switch(Platform.WindowsIntegration.StartsWithWindows, Platform.WindowsIntegration.SetStartsWithWindows)),
                    Row(T("options.defaultMail"), T(registered ? "options.defaultMailDetail" : "options.defaultMailMissing"),
                        Command(T("options.defaultMailOpen"), Platform.WindowsIntegration.OpenDefaultApps))));
            }

            var every = new (string, int)[] { (T("every.never"), 0), (T("every.minute"), 1), (F("every.minutes", 5), 5), (F("every.minutes", 15), 15), (F("every.minutes", 30), 30) };
            var reading = new (string, string)[] { (T("view.right"), "Right"), (T("view.bottom"), "Bottom"), (T("view.off"), "Off") };
            body.Children.Add(Card(T("options.mail"), null,
                Row(T("options.instant"), T("options.instantDetail"), Switch(s.InstantMail, v => { s.InstantMail = v; Save(); _main.RestartAutoSync(); })),
                Row(T("options.checkEvery"), T("options.checkEveryDetail"), Choice(every, s.CheckEveryMinutes, v => { s.CheckEveryMinutes = v; Save(); _main.RestartAutoSync(); }, 200)),
                Row(T("options.metered"), T("options.meteredDetail"), Choice(new (string, Mail.MeteredChoice)[]
                {
                    (T("options.meteredAsk"), Mail.MeteredChoice.Ask), (T("options.meteredDownload"), Mail.MeteredChoice.Download), (T("options.meteredHold"), Mail.MeteredChoice.Hold),
                }, App.Metered, v => App.Metered = v, 200)),
                Row(T("options.alert"), T("options.alertDetail"), Switch(s.NewMailAlert, v => { s.NewMailAlert = v; Save(); })),
                Row(T("options.markRead"), T("options.markReadDetail"), Switch(s.MarkReadOnSelect, v => { s.MarkReadOnSelect = v; Save(); })),
                Row(T("view.readingPane"), null, Choice(reading, s.ReadingPane, v => { s.ReadingPane = v; Save(); }, 200)),
                Row(T("view.group"), null, Switch(s.GroupByDate, v => { s.GroupByDate = v; Save(); }))));

            var reminders = new[] { -1, 0, 5, 10, 15, 30, 60, 1440 }.Select(m => (Calendars.EventWindow.ReminderName(m), m)).ToArray();
            body.Children.Add(Card(T("module.calendar"), null,
                Row(T("options.reminder"), T("options.reminderDetail"), Choice(reminders, s.DefaultReminder, v => { s.DefaultReminder = v; Save(); }, 200))));

            body.Children.Add(Card(T("options.statsTitle"), T("options.statsIntro"),
                Row(T("menu.privacy").TrimEnd('…'), null, Command(T("options.choose"), async () => await _main.AskPrivacy()))));
        }

        // ---- Informazioni --------------------------------------------------------------------------------

        private void BuildAbout(StackPanel body)
        {
            body.Children.Add(Title(F("menu.about", "DockPost")));
            var licenses = new LicenseManager(AppInfo.Identity.Name);
            var check = licenses.Check();
            var head = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 16 };
            head.Children.Add(new LogoMark { Width = 56, Height = 56 });
            head.Children.Add(new StackPanel
            {
                Spacing = 4, VerticalAlignment = VerticalAlignment.Center,
                Children =
                {
                    new UiTextBlock { Text = "DockPost " + AppInfo.Version.ToString(3), FontSize = 18, FontWeight = FontWeight.SemiBold },
                    Muted(T("about.suite"), 13),
                },
            });
            body.Children.Add(head);
            var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
            // il risultato resta qui, sotto i pulsanti (se c'è una versione nuova si apre anche la sua finestra)
            var updateResult = new UiTextBlock { FontSize = 13, TextWrapping = TextWrapping.Wrap, IsVisible = false };
            Button? checkButton = null;
            checkButton = Command(T("menu.checkUpdates"), async () =>
            {
                checkButton!.IsEnabled = false;
                updateResult.Text = T("update.checking");
                updateResult.IsVisible = true;
                updateResult.Text = await _main.CheckForUpdates(manual: true);
                checkButton.IsEnabled = true;
            });
            buttons.Children.Add(checkButton);
            buttons.Children.Add(Command(T("about.license"), () =>
            {
                var lw = new LicenseWindow(AppInfo.Branding, licenses) { Icon = AppInfo.Icon };
                lw.Show(licenses.Check());
            }));
            body.Children.Add(buttons);
            body.Children.Add(updateResult);
            body.Children.Add(Muted(F("about.edition", check.ToString()), 13));
            foreach (var key in new[] { "about.local", "about.servers", "about.passwords" })
                body.Children.Add(new UiTextBlock { Text = T(key), TextWrapping = TextWrapping.Wrap, FontSize = 13 });
            var site = new Button { Content = "getdockstudio.it/dockpost", Classes = { "flat" }, Foreground = new SolidColorBrush(AppInfo.Accent), Padding = new Thickness(0) };
            site.Click += (_, _) => Shell.OpenLink(AppInfo.Identity.SiteUrl);
            body.Children.Add(site);

            body.Children.Add(new UiTextBlock { Text = T("about.components"), FontWeight = FontWeight.SemiBold, Margin = new Thickness(0, 6, 0, 0) });
            var list = new StackPanel { Spacing = 6 };
            foreach (var (name, license) in new[]
                     {
                         ("Avalonia", "MIT"), ("SkiaSharp", "MIT"), ("MailKit · MimeKit", "MIT"), ("Microsoft.Data.Sqlite · SQLite", "MIT · Public domain"),
                         ("AngleSharp", "MIT"), ("PstBuilder", "MIT"), ("Ical.Net", "MIT"), ("NodaTime", "Apache-2.0"), ("PSTFileFormat (pstfileformat-ng)", "LGPL-3.0"), ("Microsoft Authentication Library (MSAL)", "MIT"), (".NET", "MIT"),
                     })
                list.Children.Add(new UiTextBlock { Text = $"▸  {name} · {license}", FontSize = 13 });
            body.Children.Add(list);
        }
    }
}
