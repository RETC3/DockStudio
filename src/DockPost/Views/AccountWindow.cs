using System;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Automation;
using Avalonia.Media;
using Avalonia.Threading;
using DockPost.Engine;
using DockPost.Mail;
using DockStudio.UI.Windows;
using UiTextBlock = Avalonia.Controls.TextBlock;

namespace DockPost.Views
{
    /// <summary>
    /// Aggiunta di un account: nome, indirizzo e password; DockPost riconosce il provider e prova la connessione
    /// prima di salvare. Per Outlook.com e Microsoft 365 l'accesso si fa nel browser. Le impostazioni dei server si
    /// possono correggere a mano. ShowDialog&lt;Account?&gt; restituisce l'account aggiunto, o null.
    /// </summary>
    public sealed class AccountWindow : DockWindow
    {
        private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(10) };

        private readonly MailSession _mail;
        private readonly TextBox _name = new();
        private readonly TextBox _email = new();
        private readonly TextBox _password = AccountDialog.PasswordBox();
        private readonly UiTextBlock _passwordLabel;
        private readonly ComboBox _period = new() { HorizontalAlignment = HorizontalAlignment.Stretch };
        private readonly UiTextBlock _provider = new() { Classes = { "muted" }, TextWrapping = TextWrapping.Wrap, IsVisible = false };
        private readonly UiTextBlock _note = new() { TextWrapping = TextWrapping.Wrap, IsVisible = false };
        private readonly UiTextBlock _error = new() { Classes = { "error" }, TextWrapping = TextWrapping.Wrap, IsVisible = false };
        private readonly Expander _manual = new();
        private readonly TextBox _imapHost = new();
        private readonly NumericUpDown _imapPort = new() { Minimum = 1, Maximum = 65535, FormatString = "0", Increment = 1, ShowButtonSpinner = false, HorizontalContentAlignment = HorizontalAlignment.Center };
        private readonly ComboBox _imapSecurity = new() { MinWidth = 120 };
        private readonly TextBox _smtpHost = new();
        private readonly NumericUpDown _smtpPort = new() { Minimum = 1, Maximum = 65535, FormatString = "0", Increment = 1, ShowButtonSpinner = false, HorizontalContentAlignment = HorizontalAlignment.Center };
        private readonly ComboBox _smtpSecurity = new() { MinWidth = 120 };
        private readonly TextBox _user = new();
        private readonly Button _connect;
        private readonly Button _cancel;
        private readonly ProgressBar _busy = new() { IsIndeterminate = true, IsVisible = false, Height = 4, MinHeight = 4 };
        private ProviderGuess? _guess;
        private string? _guessedFor;
        /// <summary>Tipo scelto nella prima pagina (Providers.Kinds); "imap" riconosce il provider dall'indirizzo.</summary>
        private string _kind = "imap";
        private CancellationTokenSource? _work;

        private static string P(string key) => DockPost.Text.T(key);
        private static string PF(string key, params object?[] args) => DockPost.Text.F(key, args);

        public AccountWindow(MailSession mail) : base(AppInfo.Branding)
        {
            _mail = mail;
            Title = P("account.title");
            Icon = AppInfo.Icon;
            Width = 600; // i nomi dei server si devono leggere per intero

            foreach (var box in new[] { _imapSecurity, _smtpSecurity })
                box.ItemsSource = new[] { "SSL/TLS", "STARTTLS", P("account.noSecurity") };
            foreach (var days in Account.Periods) _period.Items.Add(new ComboBoxItem { Content = Backstage.PeriodName(days), Tag = days });
            _period.SelectedIndex = Account.Periods.ToList().IndexOf(new Account().DaysToKeep);
            AutomationProperties.SetName(_period, P("account.period"));
            _email.PlaceholderText = "nome@esempio.it";
            _passwordLabel = Label(P("account.password"));
            _email.LostFocus += async (_, _) => await Detect(force: false);
            _email.TextChanged += (_, _) => { if (_guessedFor != null && _guessedFor != _email.Text?.Trim()) ShowGuess(Providers.ForKind(_kind, _email.Text ?? "")); };

            _manual.Header = P("account.manual");
            _manual.Content = BuildManual();
            _manual.HorizontalAlignment = HorizontalAlignment.Stretch;

            _connect = ButtonFor(P("account.connect"), async () => await Connect(), accent: true);
            _cancel = ButtonFor(P("common.cancel"), () => { _work?.Cancel(); Close(null); });

            ShowKinds();
        }

        /// <summary>Prima pagina: dove sta la posta (Microsoft 365, Outlook.com, Google, Yahoo, iCloud o un'altra casella IMAP).</summary>
        private void ShowKinds()
        {
            var tiles = new WrapPanel { Orientation = Orientation.Horizontal, ItemSpacing = 10, LineSpacing = 10 };
            foreach (var kind in Providers.Kinds)
            {
                var tile = new Button
                {
                    Width = 140, Height = 96, Padding = new Thickness(6),
                    HorizontalContentAlignment = HorizontalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center,
                    Content = new StackPanel
                    {
                        Spacing = 8,
                        Children =
                        {
                            KindMark(kind),
                            new UiTextBlock { Text = P("account.kind." + kind), HorizontalAlignment = HorizontalAlignment.Center, TextAlignment = TextAlignment.Center, TextWrapping = TextWrapping.Wrap },
                        },
                    },
                };
                tile.BorderThickness = new Thickness(1);
                tile.CornerRadius = new CornerRadius(8);
                tile.Bind(Button.BackgroundProperty, tile.GetResourceObservable("DockSurface"));
                tile.Bind(Button.BorderBrushProperty, tile.GetResourceObservable("DockLine"));
                AutomationProperties.SetName(tile, P("account.kind." + kind));
                tile.Click += (_, _) => ShowForm(kind);
                tiles.Children.Add(tile);
            }
            SetBody(
                Text(P("account.heading"), "heading"),
                Text(P("account.kindIntro"), "muted"),
                tiles,
                Buttons(ButtonFor(P("common.cancel"), () => Close(null))));
        }

        /// <summary>Simbolo del riquadro: icone di sistema e lettere, nei colori del tema (niente marchi altrui).</summary>
        private static Control KindMark(string kind)
        {
            var accent = new SolidColorBrush(AppInfo.Accent);
            return kind switch
            {
                "google" => new UiTextBlock { Text = "G", FontSize = 26, FontWeight = FontWeight.Bold, Foreground = accent, HorizontalAlignment = HorizontalAlignment.Center },
                "yahoo" => new UiTextBlock { Text = "Y!", FontSize = 24, FontWeight = FontWeight.Bold, Foreground = accent, HorizontalAlignment = HorizontalAlignment.Center },
                "microsoft365" => Icons.Glyph("", 26, accent),
                "outlook" => Icons.Glyph(Icons.Mail, 26, accent),
                "icloud" => Icons.Glyph("", 26, accent),
                _ => Icons.Glyph("", 26, accent),
            };
        }

        /// <summary>Seconda pagina: nome, indirizzo e password (o accesso Microsoft), già impostata per il tipo scelto.</summary>
        private void ShowForm(string kind)
        {
            _kind = kind;
            Error(null);
            _guessedFor = null;
            _email.PlaceholderText = P("account.emailHint." + kind);
            // tipo scelto: impostazioni note subito (accesso Microsoft o password per le app), senza cercarle in rete
            ShowGuess(Providers.ForKind(kind, _email.Text ?? ""));
            _manual.IsExpanded = false;
            var back = ButtonFor(P("file.back"), () => { _work?.Cancel(); ShowKinds(); });
            // i campi restano gli stessi tra un passaggio e l'altro (quello che si è scritto non si perde): si staccano
            // dalla pagina di prima
            foreach (Control c in new Control[] { _name, _email, _passwordLabel, _password, _period, _provider, _note, _manual, _busy, _error, _cancel, _connect })
                if (c.Parent is Panel parent) parent.Children.Remove(c);
            SetBody(
                Text(P("account.kind." + kind), "heading"),
                Text(P(kind == "imap" ? "account.intro" : "account.introKnown"), "muted"),
                Label(P("account.name")), _name,
                Label(P("account.email")), _email,
                _passwordLabel, _password,
                _provider, _note,
                Label(P("account.period")), _period, Text(P("account.periodNote"), "muted"),
                _manual,
                _busy, _error,
                Buttons(back, _cancel, _connect));
            Dispatcher.UIThread.Post(() => _name.Focus(), DispatcherPriority.Background);
        }

        /// <summary>
        /// Accesso Microsoft riuscito nel browser ma rifiutato dal server della posta: quale (IMAP o SMTP), la risposta
        /// del server (Microsoft scrive il motivo, per esempio "SmtpClientAuthentication is disabled") e cosa fare.
        /// </summary>
        internal static string MicrosoftDenied(MailException error, Account account)
        {
            var server = error.Server.Equals(account.Smtp.Host, StringComparison.OrdinalIgnoreCase) ? "SMTP" : "IMAP";
            var text = error.Server == GraphMail.Host
                ? P("account.graphDenied")
                : PF("account.microsoftDenied", server, error.Server);
            if (!account.UserName.Equals(account.Email, StringComparison.OrdinalIgnoreCase))
                text += " " + PF("account.microsoftOtherUser", account.UserName, account.Email);
            var reply = error.InnerException?.Message ?? error.Message;
            if (!string.IsNullOrWhiteSpace(reply)) text += "\n\n" + PF("account.serverReply", reply.Trim());
            return text;
        }

        /// <summary>Per i controlli automatici: la seconda pagina con un tipo scelto e un indirizzo.</summary>
        internal void ShowFormForChecks(string kind, string email)
        {
            _email.Text = email;
            ShowForm(kind);
        }

        /// <summary>Quanti giorni di posta sincronizzare (0 = tutta).</summary>
        internal int Period => (_period.SelectedItem as ComboBoxItem)?.Tag as int? ?? 90;
        internal ComboBox PeriodForChecks => _period;

        internal void ShowErrorForChecks(string password, MailException error, Account account) { _password.Text = password; Error(AccountDialog.Explain(error, account)); }

        internal bool PasswordVisibleForChecks => _password.IsVisible;

        private static UiTextBlock Label(string text) => new() { Text = text, Margin = new Thickness(0, 4, 0, -4), FontSize = 13 };

        internal void ExpandManualForChecks() => _manual.IsExpanded = true;

        private Control BuildManual()
        {
            var grid = new Grid
            {
                ColumnDefinitions = new ColumnDefinitions("Auto,*,80,Auto"),
                RowDefinitions = new RowDefinitions("Auto,Auto,Auto"),
                ColumnSpacing = 8, RowSpacing = 8, Margin = new Thickness(0, 6, 0, 0),
            };
            void Row(int r, string label, Control host, Control? port, Control? security)
            {
                var l = new UiTextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center };
                Grid.SetRow(l, r);
                grid.Children.Add(l);
                Grid.SetRow(host, r);
                Grid.SetColumn(host, 1);
                if (port == null) Grid.SetColumnSpan(host, 3);
                grid.Children.Add(host);
                if (port != null) { Grid.SetRow(port, r); Grid.SetColumn(port, 2); grid.Children.Add(port); }
                if (security != null) { Grid.SetRow(security, r); Grid.SetColumn(security, 3); grid.Children.Add(security); }
            }
            Row(0, "IMAP", _imapHost, _imapPort, _imapSecurity);
            Row(1, "SMTP", _smtpHost, _smtpPort, _smtpSecurity);
            Row(2, P("account.user"), _user, null, null);
            return grid;
        }

        private static int Index(Security s) => s switch { Security.Tls => 0, Security.StartTls => 1, _ => 2 };
        private static Security FromIndex(int i) => i switch { 0 => Security.Tls, 1 => Security.StartTls, _ => Security.None };

        /// <summary>Riconosce il provider dall'indirizzo e riempie le impostazioni dei server.</summary>
        private async Task<bool> Detect(bool force)
        {
            var email = _email.Text?.Trim() ?? "";
            if (Providers.DomainOf(email) == null) return false;
            if (!force && _guessedFor == email) return true;
            if (Providers.ForKind(_kind, email) is { } chosen)
            {
                ShowGuess(chosen);
                _guessedFor = email;
                return true;
            }
            _work?.Cancel();
            _work = new CancellationTokenSource();
            Busy(true);
            try
            {
                var guess = await Providers.DetectAsync(email, Http, _work.Token);
                if (_email.Text?.Trim() != email) return false;
                ShowGuess(guess);
                _guessedFor = email;
                return guess != null;
            }
            catch (OperationCanceledException) { return false; }
            finally { Busy(false); }
        }

        private void ShowGuess(ProviderGuess? guess)
        {
            // indirizzo non (più) riconosciuto: via i server messi dal riconoscimento di prima (per esempio quelli
            // Microsoft dopo essere tornati indietro e aver scelto IMAP), ma non quelli scritti a mano
            if (guess == null && _filled is { } old && FilledUnchanged(old)) ClearServers();
            _guess = guess;
            _guessedFor = null;
            _provider.IsVisible = guess != null && guess.Source != "chosen";
            _note.IsVisible = guess?.NoteKey != null;
            bool microsoft = guess?.Auth == AuthKind.Microsoft;
            _password.IsVisible = _passwordLabel.IsVisible = !microsoft;
            _connect.Content = microsoft ? P("account.signInMicrosoft") : P("account.connect");
            if (guess == null) return;
            _provider.Text = guess.Source == "guess" ? P("account.guessed") : PF("account.recognized", guess.Name);
            if (guess.NoteKey != null) _note.Text = P(guess.NoteKey);
            _imapHost.Text = guess.Imap.Host;
            _imapPort.Value = guess.Imap.Port;
            _imapSecurity.SelectedIndex = Index(guess.Imap.Security);
            _smtpHost.Text = guess.Smtp.Host;
            _smtpPort.Value = guess.Smtp.Port;
            _smtpSecurity.SelectedIndex = Index(guess.Smtp.Security);
            _user.Text = guess.UserName;
            _filled = guess;
            if (guess.Source == "guess") _manual.IsExpanded = true;
        }

        /// <summary>Le impostazioni messe nei campi dall'ultimo riconoscimento (null se scritte a mano o vuote).</summary>
        private ProviderGuess? _filled;

        private bool FilledUnchanged(ProviderGuess g) =>
            (_imapHost.Text ?? "") == g.Imap.Host && (_smtpHost.Text ?? "") == g.Smtp.Host && (_user.Text ?? "") == g.UserName
            && (int)(_imapPort.Value ?? 0) == g.Imap.Port && (int)(_smtpPort.Value ?? 0) == g.Smtp.Port;

        private void ClearServers()
        {
            _imapHost.Text = _smtpHost.Text = _user.Text = "";
            _imapPort.Value = 993;
            _smtpPort.Value = 465;
            _imapSecurity.SelectedIndex = _smtpSecurity.SelectedIndex = Index(Security.Tls);
            _filled = null;
        }

        internal string ImapHostForChecks => _imapHost.Text ?? "";
        internal string SmtpHostForChecks => _smtpHost.Text ?? "";
        internal void TypeImapHostForChecks(string host) => _imapHost.Text = host;

        private void Busy(bool busy)
        {
            _busy.IsVisible = busy;
            _connect.IsEnabled = !busy;
        }

        private void Error(string? text)
        {
            _error.Text = text;
            _error.IsVisible = text != null;
            // con le impostazioni dei server aperte l'errore finirebbe sotto il bordo: si scorre fino ai pulsanti
            if (text != null) Dispatcher.UIThread.Post(() => _connect.BringIntoView(), DispatcherPriority.Background);
        }

        private async Task Connect()
        {
            Error(null);
            var email = _email.Text?.Trim() ?? "";
            if (Providers.DomainOf(email) == null) { Error(P("account.badEmail")); return; }
            if (_guessedFor != email && !await Detect(force: true) && _guess == null) { Error(P("account.notFound")); return; }
            var guess = _guess!;
            var account = new Account
            {
                DisplayName = (_name.Text ?? "").Trim(),
                Email = email,
                UserName = string.IsNullOrWhiteSpace(_user.Text) ? email : _user.Text.Trim(),
                Imap = new ServerSettings((_imapHost.Text ?? "").Trim(), (int)(_imapPort.Value ?? 993), FromIndex(_imapSecurity.SelectedIndex)),
                Smtp = new ServerSettings((_smtpHost.Text ?? "").Trim(), (int)(_smtpPort.Value ?? 465), FromIndex(_smtpSecurity.SelectedIndex)),
                Auth = guess.Auth,
                ProviderId = guess.ProviderId,
                ServerSavesSent = guess.ServerSavesSent,
                DaysToKeep = Period,
            };
            if (account.Imap.Host.Length == 0 || account.Smtp.Host.Length == 0) { _manual.IsExpanded = true; Error(P("account.missingServer")); return; }
            if (account.Imap.Security == Security.None || account.Smtp.Security == Security.None)
            {
                Error(P("account.insecure"));
                return;
            }

            string? password = null;
            _work?.Cancel();
            _work = new CancellationTokenSource();
            var cancel = _work.Token;
            Busy(true);
            try
            {
                if (account.Auth == AuthKind.Microsoft)
                {
                    if (_mail.Microsoft is not { IsConfigured: true } ms) { Error(P("account.microsoftUnavailable")); return; }
                    var signedIn = await ms.SignInAsync(email, cancel);
                    account.UserName = signedIn;
                }
                else
                {
                    password = _password.Text ?? "";
                    if (password.Length == 0) { Error(P("account.noPassword")); return; }
                }
                // prova con un archivio di segreti temporaneo: la password si salva solo se la connessione riesce
                var trial = new MemorySecretStore();
                if (password != null) trial.Write(account.SecretKey, password);
                await using (var client = new MailClient(account, _mail.Store, trial, _mail.Microsoft))
                    await client.TestAsync(cancel);
                _mail.AddAccount(account, password);
                Close(account);
            }
            catch (OperationCanceledException) { }
            catch (Exception ex)
            {
                var wrapped = ex is MailException m ? m : MailException.Wrap(ex, account.Imap.Host);
                Error(account.Auth == AuthKind.Microsoft && (wrapped.Kind == MailErrorKind.Authentication || wrapped.Server == GraphMail.Host)
                    ? MicrosoftDenied(wrapped, account)
                    : AccountDialog.Explain(wrapped, account));
                if (ex is MailException { Kind: MailErrorKind.Network or MailErrorKind.Certificate }) _manual.IsExpanded = true;
            }
            finally { Busy(false); }
        }
    }
}
