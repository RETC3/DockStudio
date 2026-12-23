using System;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using DockPost.Engine;
using DockPost.Mail;
using DockStudio.UI.Windows;
using UiTextBlock = Avalonia.Controls.TextBlock;

namespace DockPost.Views
{
    /// <summary>Base dei dialoghi dell'account: messaggio di errore, attesa e prova della connessione.</summary>
    public abstract class AccountDialog : DockWindow
    {
        protected readonly MailSession Mail;
        protected readonly Account Account;
        protected readonly UiTextBlock Error = new() { Classes = { "error" }, TextWrapping = TextWrapping.Wrap, IsVisible = false };
        protected readonly ProgressBar Busy = new() { IsIndeterminate = true, IsVisible = false, Height = 4, MinHeight = 4 };

        protected AccountDialog(MailSession mail, Account account, string title) : base(AppInfo.Branding)
        {
            Mail = mail;
            Account = account;
            Title = title;
            Icon = AppInfo.Icon;
            Width = 520;
        }

        protected static string P(string key) => DockPost.Text.T(key);

        protected static UiTextBlock Label(string text) => new() { Text = text, FontSize = 13, Margin = new Thickness(0, 4, 0, -4) };

        protected void ShowError(string? text)
        {
            Error.Text = text;
            Error.IsVisible = text != null;
        }

        /// <summary>
        /// L'errore di una prova di connessione: se l'accesso è rifiutato dice da quale server (ricezione o invio), con
        /// quale nome utente e con quale risposta, perché il motivo vero (casella sospesa, IMAP spento...) sta lì.
        /// </summary>
        internal static string Explain(MailException error, Account account)
        {
            if (error.Kind != MailErrorKind.Authentication) return MainWindow.Explain(error);
            var text = DockPost.Text.F(error.Outgoing ? "account.deniedOutgoing" : "account.deniedIncoming", error.Server, account.UserName);
            var reply = error.InnerException?.Message ?? error.Message;
            return string.IsNullOrWhiteSpace(reply) ? text : text + "\n\n" + DockPost.Text.F("account.serverReply", reply.Trim());
        }

        /// <summary>Campo password con l'occhio per rileggere quello che si è scritto.</summary>
        internal static TextBox PasswordBox() => new() { PasswordChar = '•', Classes = { "revealPasswordButton" } };

        /// <summary>Prova IMAP e SMTP con l'account indicato e la password (o quella salvata).</summary>
        protected async Task<bool> TryConnect(Account candidate, string? password)
        {
            ShowError(null);
            Busy.IsVisible = true;
            try
            {
                if (Mail.Offline) return true;
                var secrets = new MemorySecretStore();
                var pwd = password ?? Mail.Secrets.Read(Account.SecretKey);
                if (pwd != null) secrets.Write(candidate.SecretKey, pwd);
                await using var client = new MailClient(candidate, Mail.Store, secrets, Mail.Microsoft);
                await client.TestAsync(CancellationToken.None);
                return true;
            }
            catch (Exception ex)
            {
                ShowError(Explain(ex is MailException m ? m : MailException.Wrap(ex, candidate.Imap.Host), candidate));
                return false;
            }
            finally { Busy.IsVisible = false; }
        }
    }

    /// <summary>Nome mostrato, server IMAP e SMTP e nome utente di un account già aggiunto.</summary>
    public sealed class ServerSettingsWindow : AccountDialog
    {
        public ServerSettingsWindow(MailSession mail, Account account) : base(mail, account, P("info.serverSettings"))
        {
            var name = new TextBox { Text = account.DisplayName };
            var user = new TextBox { Text = account.UserName };
            var imapHost = new TextBox { Text = account.Imap.Host };
            var imapPort = new NumericUpDown { Minimum = 1, Maximum = 65535, FormatString = "0", Value = account.Imap.Port, Width = 80, ShowButtonSpinner = false, HorizontalContentAlignment = HorizontalAlignment.Center };
            var imapSec = new ComboBox { ItemsSource = new[] { "SSL/TLS", "STARTTLS" }, SelectedIndex = account.Imap.Security == Security.StartTls ? 1 : 0, Width = 120 };
            var smtpHost = new TextBox { Text = account.Smtp.Host };
            var smtpPort = new NumericUpDown { Minimum = 1, Maximum = 65535, FormatString = "0", Value = account.Smtp.Port, Width = 80, ShowButtonSpinner = false, HorizontalContentAlignment = HorizontalAlignment.Center };
            var smtpSec = new ComboBox { ItemsSource = new[] { "SSL/TLS", "STARTTLS" }, SelectedIndex = account.Smtp.Security == Security.StartTls ? 1 : 0, Width = 120 };

            Control ServerRow(TextBox host, NumericUpDown port, ComboBox sec)
            {
                var row = new DockPanel();
                var right = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Margin = new Thickness(6, 0, 0, 0), Children = { port, sec } };
                DockPanel.SetDock(right, Dock.Right);
                row.Children.Add(right);
                row.Children.Add(host);
                return row;
            }

            var save = ButtonFor(P("info.saveTest"), async () =>
            {
                var candidate = new Account
                {
                    Id = account.Id, Email = account.Email, Auth = account.Auth, ProviderId = account.ProviderId,
                    ServerSavesSent = account.ServerSavesSent, NewSignatureId = account.NewSignatureId, ReplySignatureId = account.ReplySignatureId,
                    DaysToKeep = account.DaysToKeep, HeadersOnly = account.HeadersOnly,
                    DisplayName = (name.Text ?? "").Trim(),
                    UserName = string.IsNullOrWhiteSpace(user.Text) ? account.Email : user.Text.Trim(),
                    Imap = new ServerSettings((imapHost.Text ?? "").Trim(), (int)(imapPort.Value ?? 993), imapSec.SelectedIndex == 1 ? Security.StartTls : Security.Tls),
                    Smtp = new ServerSettings((smtpHost.Text ?? "").Trim(), (int)(smtpPort.Value ?? 465), smtpSec.SelectedIndex == 1 ? Security.StartTls : Security.Tls),
                };
                if (candidate.Imap.Host.Length == 0 || candidate.Smtp.Host.Length == 0) { ShowError(P("account.missingServer")); return; }
                if (!await TryConnect(candidate, null)) return;
                Mail.AddAccount(candidate, null);
                Close(true);
            }, accent: true);

            SetBody(
                Text(P("info.serverSettings"), "heading"),
                Text(account.Email, "muted"),
                Label(P("account.name")), name,
                Label("IMAP"), ServerRow(imapHost, imapPort, imapSec),
                Label("SMTP"), ServerRow(smtpHost, smtpPort, smtpSec),
                Label(P("account.user")), user,
                Busy, Error,
                Buttons(ButtonFor(P("common.cancel"), () => Close(false)), save));
        }
    }

    /// <summary>Nuova password (o password per le app): si prova prima di salvarla.</summary>
    public sealed class PasswordWindow : AccountDialog
    {
        public PasswordWindow(MailSession mail, Account account) : base(mail, account, P("info.password"))
        {
            var password = PasswordBox();
            var save = ButtonFor(P("info.saveTest"), async () =>
            {
                var value = password.Text ?? "";
                if (value.Length == 0) { ShowError(P("account.noPassword")); return; }
                if (!await TryConnect(account, value)) return;
                Mail.AddAccount(account, value);
                Close(true);
            }, accent: true);
            SetBody(
                Text(P("info.password"), "heading"),
                Text(account.Email, "muted"),
                Label(P("account.password")), password,
                Busy, Error,
                Buttons(ButtonFor(P("common.cancel"), () => Close(false)), save));
            Opened += (_, _) => password.Focus();
        }
    }
}
