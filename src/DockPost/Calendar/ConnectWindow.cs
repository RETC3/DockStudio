using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using DockPost.Engine;
using DockPost.Mail;
using DockPost.Views;

namespace DockPost.Calendars
{
    /// <summary>Collega il calendario di un account Microsoft: spiega, apre il browser e aspetta.</summary>
    public sealed class ConnectWindow : OrganizeWindow
    {
        private sealed record Choice(Account Account) { public override string ToString() => Account.Email; }

        private readonly MailSession _mail;
        private readonly ComboBox _account = new() { MinWidth = 300 };
        private readonly TextBlock _state = Text("", "muted");
        private readonly TextBlock _error = Text("", "error");
        private readonly Button? _connect;
        private CancellationTokenSource? _work;

        public ConnectWindow(MailSession mail, Account? account = null) : base(DockPost.Text.T("online.connectTitle"))
        {
            _mail = mail;
            Width = 500;
            _state.IsVisible = _error.IsVisible = false;
            var all = account != null ? new List<Account> { account } : mail.Online.Available.Where(a => !mail.Online.IsConnected(a)).ToList();
            if (all.Count == 0)
            {
                SetBody(Text(Title!, "heading"), Text(P(mail.Online.Available.Count == 0 ? "online.noAccount" : "online.allConnected")), Buttons(ButtonFor(P("common.close"), () => Close(false), accent: true)));
            }
            else
            {
                _account.ItemsSource = all.Select(a => new Choice(a)).ToList();
                _account.SelectedIndex = 0;
                AutomationProperties.SetName(_account, P("online.account"));
                _connect = ButtonFor(P("online.connect"), Connect, accent: true);
                SetBody(Text(Title!, "heading"), Text(P("online.explain")), Labeled(P("online.account"), all.Count > 1 ? _account : Text(all[0].Email)), Text(P("online.admin"), "muted"), _state, _error,
                    Buttons(ButtonFor(P("common.cancel"), Close), _connect));
            }
            KeyDown += (_, e) => { if (e.Key == Key.Escape) Close(); };
            // chiudendo la finestra non si aspetta più il browser
            Closing += (_, _) => _work?.Cancel();
        }

        private async void Connect()
        {
            if (_work != null || _account.SelectedItem is not Choice { Account: var account }) return;
            var work = _work = new CancellationTokenSource();
            _connect!.IsEnabled = _account.IsEnabled = false;
            _error.IsVisible = false;
            _state.Text = P("online.waiting");
            _state.IsVisible = true;
            try
            {
                await _mail.Online.ConnectAsync(account, work.Token);
                if (work.IsCancellationRequested) return;
                Close(true);
            }
            catch (OperationCanceledException) when (work.IsCancellationRequested) { }
            catch (Exception ex)
            {
                if (work.IsCancellationRequested) return;
                _error.Text = Describe(ex, account);
                _error.IsVisible = true;
            }
            finally
            {
                _work = null;
                _state.IsVisible = false;
                _connect.IsEnabled = _account.IsEnabled = true;
            }
        }

        internal static string Describe(Exception ex, Account account)
        {
            if (ex is CalendarConsentException c)
                return c.Problem switch
                {
                    ConsentProblem.OtherAccount => PF("online.otherAccount", account.UserName),
                    ConsentProblem.Administrator => P("online.needsAdmin"),
                    ConsentProblem.Refused => P("online.refused"),
                    _ => PF("online.failed", ex.Message),
                };
            return OnlineCalendars.Explain(ex).Problem switch
            {
                OnlineProblem.Network => P("online.network"),
                OnlineProblem.Busy => P("online.busy"),
                OnlineProblem.SignIn => P("online.denied") + "\n\n" + ex.Message,
                _ => PF("online.failed", ex.Message),
            };
        }

        internal Button? ConnectForChecks => _connect;
        internal string ErrorForChecks => _error.IsVisible ? _error.Text ?? "" : "";
    }
}
