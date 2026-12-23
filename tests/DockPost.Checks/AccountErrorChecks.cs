using System;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Controls;
using DockPost.Engine;
using DockPost.Mail;
using DockPost.Views;

namespace DockPost.Checks
{
    /// <summary>Accesso rifiutato aggiungendo un account: si dice quale server (ricezione o invio) e che cosa ha risposto.</summary>
    internal static class AccountErrorChecks
    {
        /// <summary>Server SMTP minimo che rifiuta sempre l'accesso.</summary>
        private static TcpListener RefusingSmtp(string reply)
        {
            var listener = new TcpListener(IPAddress.Loopback, 0);
            listener.Start();
            _ = Task.Run(async () =>
            {
                try
                {
                    while (true)
                    {
                        using var c = await listener.AcceptTcpClientAsync();
                        var reader = new StreamReader(c.GetStream(), Encoding.ASCII);
                        var writer = new StreamWriter(c.GetStream(), Encoding.ASCII) { NewLine = "\r\n", AutoFlush = true };
                        await writer.WriteLineAsync("220 prova");
                        while (await reader.ReadLineAsync() is { } line)
                        {
                            if (line.StartsWith("EHLO")) { await writer.WriteLineAsync("250-prova"); await writer.WriteLineAsync("250 AUTH PLAIN"); }
                            else if (line.StartsWith("AUTH")) await writer.WriteLineAsync("535 " + reply);
                            else { await writer.WriteLineAsync("221 ciao"); break; }
                        }
                    }
                }
                catch { /* fine prova */ }
            });
            return listener;
        }

        private static MailException? Try(Account account, MailStore store)
        {
            var secrets = new MemorySecretStore();
            secrets.Write(account.SecretKey, "prova");
            var client = new MailClient(account, store, secrets, null);
            try { client.TestAsync(CancellationToken.None).GetAwaiter().GetResult(); return null; }
            catch (MailException ex) { return ex; }
            finally { client.DisposeAsync().AsTask().Wait(3000); }
        }

        public static void Run(Action<bool, string> check, Func<string, string> tempFolder)
        {
            var store = new MailStore(tempFolder("accesso"));
            using var imap = new InstantMailChecks.FakeImap(idle: false);
            var smtp = RefusingSmtp("casella non abilitata all'invio");
            var account = InstantMailChecks.AccountFor(imap, "accesso");
            account.Smtp = new ServerSettings("127.0.0.1", ((IPEndPoint)smtp.LocalEndpoint).Port, Security.None);

            var sending = Try(account, store);
            check(sending is { Kind: MailErrorKind.Authentication, Outgoing: true }, "ricezione riuscita e invio rifiutato: si riconosce");
            var text = AccountDialog.Explain(sending!, account);
            check(text.Contains("SMTP") && text.Contains("casella non abilitata"), "invio rifiutato: il messaggio dice SMTP e la risposta del server");

            imap.Refuse = "casella sospesa";
            var receiving = Try(account, store);
            check(receiving is { Kind: MailErrorKind.Authentication, Outgoing: false }, "ricezione rifiutata: si riconosce");
            text = AccountDialog.Explain(receiving!, account);
            check(text.Contains("IMAP") && text.Contains("casella sospesa") && text.Contains(account.UserName), "ricezione rifiutata: server, nome utente e risposta");
            smtp.Stop();
        }

        public static void Windows(Action<bool, string> check, Action pump, Action<Window, string> save, string suffix)
        {
            var window = new AccountWindow(App.CreateSession(new StartOptions(true, Automatic: false)));
            window.Show();
            window.ShowFormForChecks("imap", "giulia@example.com");
            window.TypeImapHostForChecks("posta-in-arrivo.example.com");
            window.ExpandManualForChecks();
            var account = new Account { Email = "giulia@example.com", UserName = "giulia@example.com" };
            var refused = MailException.Wrap(new MailKit.Security.AuthenticationException("Authentication failed."), "posta-in-arrivo.example.com");
            window.ShowErrorForChecks("segreta", refused, account);
            pump();
            save(window, "account-rifiutato-" + suffix);
            window.Close();
        }
    }
}
