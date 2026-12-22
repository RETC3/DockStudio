using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using DockPost.Mail;
using static DockPost.Text;

namespace DockPost.Views
{
    /// <summary>
    /// Stato invio/ricezione, sul modello di Outlook: quante attività (account) sono completate con la barra
    /// generale, Annulla tutto e Dettagli; nei dettagli le schede Attività (una riga per account con stato e
    /// quanto resta) ed Errori, e in basso cosa sta facendo l'account scelto con Annulla attività.
    /// Aperta da Invia/Ricevi si chiude da sola a fine giro, se non ci sono errori.
    /// </summary>
    public sealed class SyncStatusWindow : DockStudio.UI.Windows.DockWindow
    {
        private readonly MailSession _mail;
        private readonly TextBlock _summary = new() { VerticalAlignment = VerticalAlignment.Center };
        private readonly ProgressBar _overall = new() { Minimum = 0, Height = 14, MinHeight = 14 };
        private readonly Button _details = new();
        private readonly CheckBox _dontShow = new();
        private readonly Control _detailPanel;
        private readonly TabControl _tabs = new();
        private readonly ListBox _activities = new() { Height = 170 };
        private readonly ListBox _errors = new() { Height = 170 };
        private readonly TextBlock _currentAccount = new() { FontWeight = FontWeight.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis };
        private readonly TextBlock _currentPhase = new() { TextTrimming = TextTrimming.CharacterEllipsis };
        private readonly TextBlock _outbox = new() { Classes = { "muted" }, FontSize = 12, TextWrapping = TextWrapping.Wrap };
        private readonly Button _cancelOne = new() { Content = T("sr.cancelTask") };
        private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(400) };
        private readonly Dictionary<string, Row> _rows = new();
        private int _errorCount = -1;
        private bool _closing;

        // i testi di DockPost: DockWindow ha i suoi T e F (quelli della libreria comune) che altrimenti li coprono
        private static new string T(string key) => DockPost.Text.T(key);
        private static new string F(string key, params object?[] args) => DockPost.Text.F(key, args);

        /// <summary>Aperta da Invia/Ricevi: si chiude da sola quando il giro seguito finisce senza errori.</summary>
        public bool CloseWhenDone { get; private set; }

        /// <summary>Il giro di Invia/Ricevi che fa chiudere la finestra alla fine (quello partito col clic).</summary>
        private SyncRun? _followed;
        private DateTimeOffset? _closeAt;

        private sealed class Row
        {
            public required string AccountId;
            public required ListBoxItem Item;
            public required TextBlock Name;
            public required ProgressBar Bar;
            public required TextBlock Remaining;
        }

        public SyncStatusWindow(MailSession mail, Action cancelAll) : base(AppInfo.Branding)
        {
            _mail = mail;
            Title = T("sr.statusTitle");
            Icon = AppInfo.Icon;
            Width = 560;
            CanResize = false;
            SizeToContent = SizeToContent.Height;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;

            var cancel = new Button { Content = T("sr.cancelAll"), HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Center };
            cancel.Click += (_, _) => { cancelAll(); Refresh(); };
            _details.HorizontalAlignment = HorizontalAlignment.Stretch;
            _details.HorizontalContentAlignment = HorizontalAlignment.Center;
            _details.Click += (_, _) => SetDetails(!App.Settings.SyncStatusDetails);
            var buttons = new StackPanel { Spacing = 8, Width = 140, Children = { cancel, _details } };

            var top = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), RowDefinitions = new RowDefinitions("Auto,Auto") };
            var left = new StackPanel { Spacing = 10, Margin = new Thickness(0, 4, 16, 0), Children = { _summary, _overall } };
            top.Children.Add(left);
            Grid.SetColumn(buttons, 1);
            top.Children.Add(buttons);

            _dontShow.Content = T("sr.dontShow");
            _dontShow.IsChecked = App.Settings.HideSyncStatus;
            _dontShow.IsCheckedChanged += (_, _) =>
            {
                App.Settings.HideSyncStatus = _dontShow.IsChecked == true;
                App.SettingsStore.Save(App.Settings);
            };

            // Attività: intestazione e una riga per account
            var header = RowGrid(Cell(T("sr.colName"), true), Cell(T("sr.colStatus"), true, center: true), Cell(T("sr.colRemaining"), true));
            header.Margin = new Thickness(10, 0, 10, 4);
            _activities.SelectionChanged += (_, _) => UpdateCurrent();
            var activities = new StackPanel { Spacing = 0, Margin = new Thickness(0, 8, 0, 0), Children = { header, _activities, _outbox } };
            _outbox.Margin = new Thickness(2, 8, 0, 0);
            var errors = new StackPanel { Margin = new Thickness(0, 8, 0, 0), Children = { _errors } };
            _tabs.Items.Add(new TabItem { Header = T("sr.tabTasks"), Content = activities, FontSize = 14 });
            _tabs.Items.Add(new TabItem { Header = T("sr.tabErrors"), Content = errors, FontSize = 14 });

            _cancelOne.VerticalAlignment = VerticalAlignment.Bottom;
            _cancelOne.Click += (_, _) =>
            {
                if (SelectedAccount is { } id) _mail.CancelAccount(id);
                Refresh();
            };
            var current = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), Margin = new Thickness(0, 10, 0, 0) };
            var currentText = new StackPanel { Spacing = 2, Children = { _currentAccount, _currentPhase } };
            current.Children.Add(currentText);
            Grid.SetColumn(_cancelOne, 1);
            current.Children.Add(_cancelOne);

            _detailPanel = new StackPanel { Spacing = 0, Children = { new Separator { Margin = new Thickness(0, 4, 0, 4) }, _tabs, current } };

            Content = new StackPanel
            {
                Margin = new Thickness(18, 16, 18, 16), Spacing = 12,
                Children = { top, _dontShow, _detailPanel },
            };
            SetDetails(App.Settings.SyncStatusDetails, save: false);

            _timer.Tick += (_, _) => Refresh();
            Opened += (_, _) => { Refresh(); _timer.Start(); };
            Closed += (_, _) => _timer.Stop();
        }

        /// <summary>
        /// Segue il giro di Invia/Ricevi appena partito: alla fine, senza errori, la finestra si chiude da sola.
        /// </summary>
        public void Follow(bool closeWhenDone)
        {
            _followed = _mail.CurrentRun;
            _closeAt = null;
            CloseWhenDone = closeWhenDone && _followed != null;
            _closing = false;
            if (IsVisible) Refresh();
        }

        private void SetDetails(bool on, bool save = true)
        {
            _detailPanel.IsVisible = on;
            _details.Content = on ? "<< " + T("sr.details") : T("sr.details") + " >>";
            if (!save) return;
            App.Settings.SyncStatusDetails = on;
            App.SettingsStore.Save(App.Settings);
        }

        private static Grid RowGrid(Control name, Control status, Control remaining)
        {
            var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,150,110") };
            grid.Children.Add(name);
            Grid.SetColumn(status, 1);
            grid.Children.Add(status);
            Grid.SetColumn(remaining, 2);
            grid.Children.Add(remaining);
            return grid;
        }

        private static TextBlock Cell(string text, bool header = false, bool center = false) => new()
        {
            Text = text, FontSize = header ? 12 : 13, Opacity = header ? 0.75 : 1, VerticalAlignment = VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 0, 10, 0),
            HorizontalAlignment = center ? HorizontalAlignment.Center : HorizontalAlignment.Left,
        };

        private string? SelectedAccount => (_activities.SelectedItem as ListBoxItem)?.Tag as string;

        private string AccountName(string id) => _mail.Accounts.Find(id)?.Email ?? id;

        private static bool EndedIn(AccountSyncState s, SyncRun? run) => run != null && !s.Running && s.Ended is { } e && e >= run.Started;

        private void Refresh()
        {
            var states = _mail.States;
            var run = _mail.CurrentRun;
            var ids = run?.AccountIds.Where(id => states.Any(s => s.AccountId == id)).ToList() ?? states.Select(s => s.AccountId).ToList();
            var tracked = states.Where(s => ids.Contains(s.AccountId)).ToList();

            // righe: si ricreano solo se cambiano gli account (la scelta resta)
            if (!_rows.Keys.OrderBy(k => k).SequenceEqual(ids.OrderBy(k => k)))
            {
                var selected = SelectedAccount;
                _rows.Clear();
                _activities.Items.Clear();
                foreach (var id in ids)
                {
                    var name = Cell(AccountName(id));
                    var bar = new ProgressBar { Minimum = 0, Maximum = 1, Height = 12, MinHeight = 12, Margin = new Thickness(0, 0, 14, 0), VerticalAlignment = VerticalAlignment.Center };
                    var remaining = Cell("");
                    var item = new ListBoxItem { Tag = id, Content = RowGrid(name, bar, remaining), Padding = new Thickness(10, 5) };
                    Avalonia.Automation.AutomationProperties.SetName(item, AccountName(id));
                    _rows[id] = new Row { AccountId = id, Item = item, Name = name, Bar = bar, Remaining = remaining };
                    _activities.Items.Add(item);
                }
                _activities.SelectedItem = _rows.TryGetValue(selected ?? "", out var keep) ? keep.Item : _rows.Values.FirstOrDefault()?.Item;
            }

            int done = 0;
            double progress = 0;
            foreach (var s in tracked)
            {
                var row = _rows[s.AccountId];
                bool ended = run == null ? !s.Running : EndedIn(s, run);
                if (ended) done++;
                double fraction = ended ? 1 : s.Running ? Fraction(s) : 0;
                progress += fraction;
                row.Bar.IsIndeterminate = s.Running && (s.Phase != SyncPhase.Folders || s.Total == 0);
                row.Bar.Value = s.Error != null || s.Cancelled ? 0 : fraction;
                row.Remaining.Text = Remaining(s, ended);
                row.Remaining.Foreground = s.Error != null ? new SolidColorBrush(Color.Parse("#C42B1C")) : null;
            }
            _summary.Text = F("sr.tasksDone", done, tracked.Count);
            _overall.Maximum = Math.Max(1, tracked.Count);
            _overall.Value = progress;
            _outbox.Text = F("sr.summary", _mail.OutboxCount, _mail.PendingCount)
                           + (_mail.Accounts.Items.Any(a => a.HeadersOnly) ? "  " + T("sr.summaryHeaders") : "");

            var errors = _mail.Errors;
            if (errors.Count != _errorCount)
            {
                _errorCount = errors.Count;
                _errors.Items.Clear();
                if (errors.Count == 0) _errors.Items.Add(new ListBoxItem { Content = new TextBlock { Text = T("sr.noErrors"), Classes = { "muted" } }, IsEnabled = false });
                foreach (var e in errors)
                {
                    var when = e.At.ToLocalTime().ToString("t", DockStudio.Core.Localization.Languages.Culture);
                    _errors.Items.Add(new ListBoxItem
                    {
                        Padding = new Thickness(10, 6),
                        Content = new StackPanel
                        {
                            Spacing = 2,
                            Children =
                            {
                                new TextBlock { Text = AccountName(e.AccountId) + "  ·  " + when, FontWeight = FontWeight.SemiBold },
                                new TextBlock { Text = e.Message, TextWrapping = TextWrapping.Wrap },
                            },
                        },
                    });
                }
                ((TabItem)_tabs.Items[1]!).Header = errors.Count == 0 ? T("sr.tabErrors") : F("sr.tabErrorsCount", errors.Count);
            }
            UpdateCurrent();

            // fine del giro: senza errori si chiude, con errori resta aperta sugli errori
            if (run != null && ReferenceEquals(run, _followed) && tracked.Count > 0 && done == tracked.Count && !_closing)
            {
                bool failed = tracked.Any(s => s.Error != null && EndedIn(s, run));
                if (failed && CloseWhenDone)
                {
                    CloseWhenDone = false;
                    SetDetails(true, save: false);
                    _tabs.SelectedIndex = 1;
                }
                else if (CloseWhenDone)
                {
                    // un attimo per vedere "2 di 2 attività completate", poi si chiude
                    _closeAt ??= DateTimeOffset.Now.AddMilliseconds(700);
                    if (DateTimeOffset.Now >= _closeAt)
                    {
                        _closing = true;
                        Close();
                    }
                }
            }
        }

        private static double Fraction(AccountSyncState s) => s.Phase switch
        {
            SyncPhase.Folders when s.Total > 0 => 0.1 + 0.85 * Math.Min(1, (double)s.Done / s.Total),
            SyncPhase.NewMail => 0.97,
            SyncPhase.Outbox => 0.08,
            SyncPhase.Pending => 0.04,
            _ => 0.02,
        };

        private string Remaining(AccountSyncState s, bool ended)
        {
            if (_mail.WorkOffline) return T("sr.remainOffline");
            if (s.Error != null) return T("sr.remainError");
            if (s.Cancelled) return T("sr.remainCancelled");
            if (ended && s.Finished != null) return T("sr.remainDone");
            if (s.Running && s.Phase == SyncPhase.Folders && s.Total > 0)
            {
                int left = Math.Max(1, s.Total - s.Done);
                return left == 1 ? T("sr.remainOneFolder") : F("sr.remainFolders", left);
            }
            return "";
        }

        /// <summary>In basso: l'account scelto e cosa sta facendo; Annulla attività solo mentre lavora.</summary>
        private void UpdateCurrent()
        {
            var id = SelectedAccount;
            var s = id == null ? null : _mail.States.FirstOrDefault(x => x.AccountId == id);
            _currentAccount.Text = id == null ? "" : AccountName(id);
            _currentPhase.Text = s == null ? "" : PhaseText(s);
            _cancelOne.IsEnabled = s is { Running: true };
        }

        internal string PhaseText(AccountSyncState s)
        {
            if (_mail.WorkOffline) return T("sr.stateOffline");
            if (!s.Running)
            {
                if (s.Error != null) return F("sr.stateError", s.Error);
                if (s.Cancelled) return T("sr.stateCancelled");
                if (s.Finished is { } when) return F("sr.stateDone", when.ToLocalTime().ToString("t", DockStudio.Core.Localization.Languages.Culture));
                return T("sr.stateIdle");
            }
            return s.Phase switch
            {
                SyncPhase.Pending => T("sr.phasePending"),
                SyncPhase.Outbox => T("sr.phaseOutbox"),
                SyncPhase.Folders when s.Total > 0 && s.Done < s.Total => F("sr.phaseFolder", FolderName(s.Folder), s.Done + 1, s.Total),
                SyncPhase.Folders => T("sr.phaseFolders"),
                SyncPhase.NewMail => T("sr.phaseNewMail"),
                _ => T("sr.phaseConnecting"),
            };
        }

        private static string FolderName(string name) =>
            string.Equals(name, "INBOX", StringComparison.OrdinalIgnoreCase) || name == "Inbox" ? T("folder.inbox") : name;

        // ---- per i controlli ----
        internal string SummaryForChecks => _summary.Text ?? "";
        internal bool DetailsVisibleForChecks => _detailPanel.IsVisible;
        internal int ErrorTabForChecks => _tabs.SelectedIndex;
        internal string CurrentPhaseForChecks => _currentPhase.Text ?? "";
        internal IReadOnlyList<string> RemainingForChecks => _rows.Values.Select(r => r.Remaining.Text ?? "").ToList();
        internal void RefreshForChecks() => Refresh();
        internal void ToggleDetailsForChecks() => SetDetails(!_detailPanel.IsVisible, save: false);
    }
}
