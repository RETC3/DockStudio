using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using DockPost.Engine;
using static DockPost.Text;

namespace DockPost.Views
{
    /// <summary>
    /// Scheda Invia/Ricevi a gruppi, come nei programmi di posta classici: Invia e ricevi, Download, Server,
    /// Preferenze (con Offline).
    /// </summary>
    public sealed partial class MainWindow
    {
        private Control BuildSendReceiveRibbon()
        {
            // Invia e ricevi
            var all = Account(Big(Icons.Sync, T("sr.syncAll"), SyncNow, labelWidth: 104));
            var refresh = Account(Small(Icons.RefreshFolder, T("sr.refreshFolder"), () => RefreshFolder(headersOnly: false)));
            var sendAll = Account(Small(Icons.SendAll, T("sr.sendAll"), SendAll));
            var groups = Account(Small(Icons.Groups, T("sr.groups"), null, dropDown: true));
            groups.Flyout = Menu(FillGroupsMenu);

            // Download
            var status = Big(Icons.Status, T("sr.showStatus"), ShowSyncStatus);
            var cancel = Account(Big(Icons.CancelAll, T("sr.cancelAll"), CancelAll));

            // Server
            var headers = Account(Big(Icons.Headers, T("sr.downloadHeaders"), () => RefreshFolder(headersOnly: true)));
            var mark = Account(Small(Icons.Download, T("sr.mark"), null, dropDown: true));
            mark.Flyout = Menu(m =>
            {
                m.Items.Add(Item(T("sr.markSelected"), () => MarkForDownload(selectedOnly: true, on: true), _selected is { HasBody: false }));
                m.Items.Add(Item(T("sr.markFolder"), () => MarkForDownload(selectedOnly: false, on: true), _source != null));
            });
            var unmark = Account(Small(Icons.Unmark, T("sr.unmark"), null, dropDown: true));
            unmark.Flyout = Menu(m =>
            {
                m.Items.Add(Item(T("sr.unmarkSelected"), () => MarkForDownload(selectedOnly: true, on: false), _selected is { MarkedForDownload: true }));
                m.Items.Add(Item(T("sr.unmarkFolder"), () => MarkForDownload(selectedOnly: false, on: false), _source != null));
            });
            var process = Account(Small(Icons.Process, T("sr.process"), null, dropDown: true));
            process.Flyout = Menu(m =>
            {
                m.Items.Add(Item(T("sr.processFolder"), () => ProcessMarked(allFolders: false), _source?.Folders is { Count: > 0 }));
                m.Items.Add(Item(T("sr.processAll"), () => ProcessMarked(allFolders: true)));
            });

            // Preferenze
            var preferences = Account(Big(Icons.Preferences, T("sr.preferences"), null, dropDown: true));
            preferences.Flyout = Menu(FillDownloadPreferences);
            var offline = Big(Icons.Offline, T("sr.offline"), ToggleOffline);
            ToolTip.SetTip(offline, T(_mail.WorkOffline ? "sr.offlineOnTip" : "sr.offlineTip"));
            if (_mail.WorkOffline) offline.Background = new SolidColorBrush(AppInfo.Accent, 0.22);
            Avalonia.Automation.AutomationProperties.SetName(offline, T("sr.offline") + (_mail.WorkOffline ? " ✓" : ""));

            var groupsPanel = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 2 };
            foreach (var c in new[]
            {
                Group(T("sr.groupSendReceive"), all, Stack(refresh, sendAll, groups)), Divider(),
                Group(T("sr.groupDownload"), status, cancel), Divider(),
                Group(T("sr.groupServer"), headers, Stack(mark, unmark, process)), Divider(),
                Group(T("sr.groupPreferences"), preferences, offline),
            })
                groupsPanel.Children.Add(c);
            return new ScrollViewer
            {
                Content = groupsPanel,
                HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto,
                VerticalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled,
            };
        }

        private static MenuItem Radio(string text, bool on, Action action)
        {
            var item = new MenuItem { Header = text, ToggleType = MenuItemToggleType.Radio, IsChecked = on };
            item.Click += (_, _) => action();
            return item;
        }

        private void FillGroupsMenu(MenuFlyout m)
        {
            m.Items.Add(new MenuItem { Header = T("sr.every"), IsEnabled = false });
            foreach (var minutes in new[] { 0, 5, 15, 30, 60 })
            {
                var label = minutes == 0 ? T("every.never") : F("every.minutes", minutes);
                m.Items.Add(Radio(label, App.Settings.CheckEveryMinutes == minutes, () => SetEvery(minutes)));
            }
            if (_mail.Accounts.Items.Count > 1)
            {
                m.Items.Add(new Separator());
                foreach (var account in _mail.Accounts.Items)
                    m.Items.Add(Item(F("sr.syncOnly", account.Email), () => SyncNow(account), icon: Icons.Glyph(Icons.Sync, 13)));
            }
            m.Items.Add(new Separator());
            m.Items.Add(Item(T("menu.addAccount"), async () => await AddAccount(), icon: Icons.Glyph(Icons.Add, 13)));
        }

        private void FillDownloadPreferences(MenuFlyout m)
        {
            bool several = _mail.Accounts.Items.Count > 1;
            foreach (var account in _mail.Accounts.Items)
            {
                if (several)
                {
                    if (m.Items.Count > 0) m.Items.Add(new Separator());
                    m.Items.Add(new MenuItem { Header = account.Email, IsEnabled = false });
                }
                m.Items.Add(Radio(T("sr.full"), !account.HeadersOnly, () => _mail.SetHeadersOnly(account, false)));
                m.Items.Add(Radio(T("sr.headersOnly"), account.HeadersOnly, () => _mail.SetHeadersOnly(account, true)));
            }
        }

        // ---- Azioni --------------------------------------------------------------------------------------

        /// <summary>Le cartelle vere della vista attuale (quelle dei Preferiti uniti, o la cartella aperta).</summary>
        private IReadOnlyList<long> CurrentFolders => _source?.Folders?.ToList() ?? new List<long>();

        private void RefreshFolder(bool headersOnly)
        {
            var folders = CurrentFolders;
            if (folders.Count == 0) { SyncNow(); return; }
            RunMailWork(async token =>
            {
                foreach (var folder in folders) await _mail.RefreshFolderAsync(folder, token, headersOnly);
            }, T(headersOnly ? "status.headersStart" : "status.refreshStart"),
                () => F("status.synced", DateTime.Now.ToString("t", DockStudio.Core.Localization.Languages.Culture)));
        }

        private void SendAll()
        {
            if (_mail.OutboxCount == 0 && !_mail.WorkOffline) { _status.Text = T("status.outboxEmpty"); return; }
            int sent = 0;
            RunMailWork(async token => sent = await _mail.SendAllAsync(token), T("status.sending"), () => F("status.sentAll", sent));
        }

        private void CancelAll()
        {
            _syncCancel?.Cancel();
            _mail.CancelAll();
            _status.Text = T("status.cancelled");
        }

        private SyncStatusWindow? _statusWindow;

        /// <summary>"Offline" in basso a destra finché si lavora offline.</summary>
        private readonly Border _offlineBadge = new()
        {
            Padding = new Thickness(7, 1), CornerRadius = new CornerRadius(3), IsVisible = false, VerticalAlignment = VerticalAlignment.Center,
            Child = new TextBlock { FontSize = 11, FontWeight = FontWeight.SemiBold },
        };

        private void UpdateOfflineBadge()
        {
            _offlineBadge.IsVisible = _mail.WorkOffline;
            _offlineBadge.Background = new SolidColorBrush(AppInfo.Accent, 0.22);
            ((TextBlock)_offlineBadge.Child!).Text = T("status.offlineBadge");
        }

        private void ShowSyncStatus()
        {
            if (_statusWindow is { } open) { open.Activate(); return; }
            _statusWindow = new SyncStatusWindow(_mail, CancelAll);
            _statusWindow.Closed += (_, _) => _statusWindow = null;
            _statusWindow.Show(this);
        }

        private void MarkForDownload(bool selectedOnly, bool on)
        {
            IEnumerable<MessageRow> rows = selectedOnly
                ? (_selected is { } r ? new[] { r } : Array.Empty<MessageRow>())
                : _mail.Store.Messages(CurrentFolders, null, MessageSort.Date, true).Where(r => !r.HasBody || !on);
            var list = rows.ToList();
            if (list.Count == 0) return;
            _mail.MarkForDownload(list, on);
            _status.Text = F(on ? "status.marked" : "status.unmarked", list.Count);
        }

        private void ProcessMarked(bool allFolders)
        {
            var folders = allFolders ? null : CurrentFolders;
            int done = 0;
            RunMailWork(async token => done = await _mail.ProcessMarkedAsync(folders, token), T("status.processStart"),
                () => F("status.processed", done));
        }

        private void ToggleOffline()
        {
            bool on = !_mail.WorkOffline;
            App.Settings.WorkOffline = on;
            App.SettingsStore.Save(App.Settings);
            if (on) CancelAll();
            _mail.WorkOffline = on;
            ShowTab("sendReceive");
            UpdateOfflineBadge();
            _status.Text = T(on ? "status.offline" : "status.online");
            // tornando online: subito le azioni in attesa, la Posta in uscita e la posta nuova
            if (!on) SyncNow();
        }
    }

    /// <summary>Mostra stato: avanzamento di Invia/Ricevi per ogni account, Posta in uscita e azioni in attesa.</summary>
    public sealed class SyncStatusWindow : DockStudio.UI.Windows.DockWindow
    {
        private readonly DockPost.Mail.MailSession _mail;
        private readonly StackPanel _rows = new() { Spacing = 10 };
        private readonly TextBlock _summary = new() { TextWrapping = TextWrapping.Wrap };
        private readonly Avalonia.Threading.DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(500) };

        public SyncStatusWindow(DockPost.Mail.MailSession mail, Action cancelAll) : base(AppInfo.Branding)
        {
            _mail = mail;
            Title = T("sr.statusTitle");
            Icon = AppInfo.Icon;
            Width = 520;
            SizeToContent = SizeToContent.Height;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            var cancel = new Button { Content = T("sr.cancelAll") };
            cancel.Click += (_, _) => cancelAll();
            var close = new Button { Content = T("common.close"), Classes = { "accent" } };
            close.Click += (_, _) => Close();
            var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right, Children = { cancel, close } };
            Content = new StackPanel
            {
                Margin = new Thickness(20), Spacing = 14,
                Children = { _rows, _summary, buttons },
            };
            _timer.Tick += (_, _) => Refresh();
            Opened += (_, _) => { Refresh(); _timer.Start(); };
            Closed += (_, _) => _timer.Stop();
        }

        private void Refresh()
        {
            _rows.Children.Clear();
            var states = _mail.States;
            if (states.Count == 0) _rows.Children.Add(new TextBlock { Text = T("sr.noAccounts"), Classes = { "muted" } });
            foreach (var s in states)
            {
                var account = _mail.Accounts.Find(s.AccountId);
                var name = new TextBlock { Text = account?.Email ?? s.AccountId, FontWeight = FontWeight.SemiBold };
                string text = _mail.WorkOffline ? T("sr.stateOffline")
                    : s.Error != null ? F("sr.stateError", s.Error)
                    : s.Running ? F("sr.stateRunning", s.Folder, s.Done + 1, s.Total)
                    : s.Finished is { } when ? F("sr.stateDone", when.ToLocalTime().ToString("t", DockStudio.Core.Localization.Languages.Culture))
                    : T("sr.stateIdle");
                var line = new TextBlock { Text = text, Classes = { "muted" }, TextWrapping = TextWrapping.Wrap };
                if (s.Error != null) line.Foreground = new SolidColorBrush(Color.Parse("#C42B1C"));
                var bar = new ProgressBar { Minimum = 0, Maximum = Math.Max(1, s.Total), Value = s.Running ? s.Done : s.Total > 0 ? s.Total : 0, Height = 4, MinHeight = 4, IsVisible = s.Running };
                _rows.Children.Add(new StackPanel { Spacing = 3, Children = { name, line, bar } });
            }
            _summary.Text = F("sr.summary", _mail.OutboxCount, _mail.PendingCount)
                            + (_mail.Accounts.Items.Any(a => a.HeadersOnly) ? "  " + T("sr.summaryHeaders") : "");
        }
    }
}
