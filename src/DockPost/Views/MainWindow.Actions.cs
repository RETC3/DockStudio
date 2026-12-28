using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Threading;
using DockPost.Engine;
using DockStudio.Core.Licensing;
using DockStudio.Core.Localization;
using DockStudio.Core.Suite;
using DockStudio.Core.Updates;
using DockStudio.UI.Windows;
using static DockPost.Text;

namespace DockPost.Views
{
    /// <summary>Azioni: scrivere (nel riquadro di lettura), eliminare, spostare, sincronizzare; avvio, privacy, aggiornamenti.</summary>
    public sealed partial class MainWindow
    {
        private void OnKey(object? sender, KeyEventArgs e)
        {
            if (ModuleKey(e)) { e.Handled = true; return; }
            if (e.Source is TextBox || e.Source is Editor.RichTextEditor || _backstageHost.IsVisible && InCalendar) return;
            if (InCalendar)
            {
                e.Handled = _calendarPage!.HandleKey(e);
                return;
            }
            var ctrl = e.KeyModifiers.HasFlag(KeyModifiers.Control);
            var shift = e.KeyModifiers.HasFlag(KeyModifiers.Shift);
            switch (e.Key)
            {
                case Key.N when ctrl: Compose(null, DraftKind.New); break;
                case Key.R when ctrl && shift: Compose(One, DraftKind.ReplyAll); break;
                case Key.R when ctrl: Compose(One, DraftKind.Reply); break;
                case Key.F when ctrl && shift: Compose(One, DraftKind.Forward); break;
                case Key.E when ctrl: _search.Focus(); break;
                case Key.Q when ctrl: _ = ToggleReadSelected(); break;
                case Key.U when ctrl: _ = MarkSelected(false); break;
                case Key.Delete: _ = DeleteSelected(shift); break;
                case Key.F5: SendReceive(); break;
                default: return;
            }
            e.Handled = true;
        }

        private async Task Run(Func<Task> action)
        {
            try { await action(); }
            catch (Exception ex) { _status.Text = Explain(ex); }
        }

        private int SelectedListIndex => FirstSelectedIndex;

        /// <summary>Dopo aver tolto un messaggio si passa al successivo, come nei programmi di posta più diffusi.</summary>
        private void SelectNear(int index)
        {
            if (_messages.ItemsSource is not System.Collections.Generic.IList<ListEntry> items || items.Count == 0) return;
            for (int i = Math.Min(index, items.Count - 1); i < items.Count; i++)
                if (items[i] is MessageEntry) { _messages.SelectedIndex = i; return; }
            for (int i = Math.Min(index, items.Count - 1); i >= 0; i--)
                if (items[i] is MessageEntry) { _messages.SelectedIndex = i; return; }
        }

        private async Task DeleteSelected(bool permanent)
        {
            if (SelectedRows is not { Count: > 0 } rows) return;
            int index = SelectedListIndex;
            if (await DeleteRows(rows, permanent, this)) AfterRemoval(index);
        }

        /// <summary>Elimina un messaggio (dal nastro o da una finestra del messaggio); false se non si è confermato.</summary>
        internal Task<bool> DeleteRow(MessageRow row, bool permanent, Window owner) => DeleteRows(new[] { row }, permanent, owner);

        private async Task<bool> DeleteRows(IReadOnlyList<MessageRow> rows, bool permanent, Window owner)
        {
            bool Forever(long id)
            {
                var folder = _mail.Store.FolderById(id);
                return permanent || folder?.Kind == FolderKind.Trash || _mail.Store.Folders(folder?.AccountId ?? "").All(f => f.Kind != FolderKind.Trash);
            }
            int lost = rows.GroupBy(r => r.FolderId).Where(g => Forever(g.Key)).Sum(g => g.Count());
            bool forever = lost > 0;
            if (forever)
            {
                var confirm = new ConfirmWindow(T("delete.title"), lost > 1 ? F("delete.foreverMany", lost) : T("delete.forever"), T("action.delete"));
                if (!await confirm.ShowDialog<bool>(owner)) return false;
            }
            await Run(async () =>
            {
                bool gone = await _mail.DeleteAsync(rows, permanent);
                _status.Text = rows.Count > 1 ? F(gone ? "status.deletedForeverMany" : "status.deletedMany", rows.Count) : gone ? T("status.deletedForever") : T("status.deleted");
            });
            return true;
        }

        private async Task MoveSelectedTo(FolderKind kind)
        {
            if (SelectedRows is not { Count: > 0 } rows) return;
            int index = SelectedListIndex;
            if (rows.Count == 1) await MoveRowTo(rows[0], kind);
            else
                await Run(async () =>
                {
                    var (count, target) = await _mail.MoveToKindAsync(rows, kind);
                    _status.Text = target == null ? F("status.noFolder", KindName(kind)) : F("status.movedMany", count, FolderTitle(target));
                });
            AfterRemoval(index);
        }

        /// <summary>Sposta un messaggio nella cartella del tipo indicato (Archivio, Posta indesiderata, Posta in arrivo).</summary>
        internal async Task MoveRowTo(MessageRow row, FolderKind kind) =>
            await Run(async () =>
            {
                var target = await _mail.MoveToKindAsync(row, kind);
                _status.Text = target == null ? F("status.noFolder", KindName(kind)) : F("status.moved", FolderTitle(target));
            });

        private static string KindName(FolderKind kind) => kind switch
        {
            FolderKind.Archive => T("folder.archive"),
            FolderKind.Junk => T("folder.junk"),
            FolderKind.Inbox => T("folder.inbox"),
            _ => kind.ToString(),
        };

        // ---- Scrittura nel riquadro di lettura -------------------------------------------------------------

        private QuoteLabels Labels => new(T("compose.replyPrefix"), T("compose.forwardPrefix"), T("quote.from"), T("quote.sent"),
            T("quote.to"), T("quote.cc"), T("quote.subject"));

        private async void Compose(MessageRow? original, DraftKind kind, bool inWindow = false) => await ComposeAsync(original, kind, inWindow);

        /// <summary>Apre la scrittura; <paramref name="adjust"/> ritocca la bozza prima di mostrarla (destinatari delle azioni rapide).</summary>
        private async Task ComposeAsync(MessageRow? original, DraftKind kind, bool inWindow = false, Action<Draft>? adjust = null)
        {
            if (_mail.Accounts.Items.Count == 0) return;
            if (kind != DraftKind.New && original == null) return;
            if (!inWindow) ShowModule(false);
            try
            {
                Draft draft;
                if (original == null)
                {
                    var account = _source?.AccountId is { } id && _mail.Accounts.Find(id) is { Local: false } a ? a : _mail.Accounts.Items[0];
                    draft = new Draft { AccountId = account.Id };
                }
                else
                {
                    var account = _mail.SenderFor(original.FolderId) ?? _mail.Accounts.Items[0];
                    var content = await _mail.OpenAsync(original, CancellationToken.None);
                    if (content == null) return;
                    draft = Composer.Respond(kind, content, account, Labels, Languages.Culture);
                    // un messaggio di un archivio locale non ha un originale sul server da segnare "risposto"
                    if (kind != DraftKind.Forward && _mail.AccountOfFolder(original.FolderId) is { Local: false }) draft.Answers = (original.FolderId, original.Uid);
                }
                adjust?.Invoke(draft);
                await ShowDraft(draft, inWindow);
            }
            catch (Exception ex) { _status.Text = Explain(ex); }
        }

        /// <summary>Bozza nel riquadro di lettura, o in una finestra (se richiesto o senza riquadro di lettura).</summary>
        private async Task ShowDraft(Draft draft, bool inWindow)
        {
            if (inWindow || App.Settings.ReadingPane == "Off") { OpenComposeWindow(draft, null); return; }
            if (_composer != null && !await CloseComposer()) return;
            ShowComposer(new InlineComposer(_mail, draft));
        }

        /// <summary>Inoltra come allegato: il messaggio originale intero (.eml) allegato a un messaggio nuovo.</summary>
        private async Task ForwardAsAttachment(MessageRow row)
        {
            if (_mail.SenderFor(row.FolderId) is not { } account) return;
            try
            {
                if (await _mail.OpenAsync(row, CancellationToken.None) == null || _mail.Store.BodyPath(row.Id) is not { } path) return;
                var data = await System.IO.File.ReadAllBytesAsync(path);
                var draft = new Draft { AccountId = account.Id, Subject = Composer.PrefixSubject(row.Subject, T("compose.forwardPrefix")), IsResponse = true };
                draft.CarriedAttachments.Add((AttachmentName(row.Subject) + ".eml", data, "message/rfc822"));
                await ShowDraft(draft, false);
            }
            catch (Exception ex) { _status.Text = Explain(ex); }
        }

        private static string AttachmentName(string subject)
        {
            var name = new string((subject ?? "").Select(c => System.IO.Path.GetInvalidFileNameChars().Contains(c) ? '_' : c).ToArray()).Trim();
            if (name.Length > 80) name = name[..80].Trim();
            return name.Length == 0 ? T("message.noSubject").Trim('(', ')') : name;
        }

        private void ShowComposer(InlineComposer composer)
        {
            _composer = composer;
            _reading.IsVisible = false;
            _readingHost.Children.Add(composer);
            composer.Closed += sent =>
            {
                RemoveComposer();
                if (sent) _status.Text = T("status.sent");
            };
            composer.PopOut += () =>
            {
                RemoveComposer();
                OpenComposeWindow(composer.Draft, composer);
            };
            Dispatcher.UIThread.Post(composer.FocusFirst, DispatcherPriority.Background);
        }

        private void RemoveComposer()
        {
            if (_composer == null) return;
            bool reopened = _composer.Draft.Reopened;
            _readingHost.Children.Remove(_composer);
            _composer = null;
            _reading.IsVisible = true;
            // la bozza riaperta occupava il posto del messaggio: il riquadro non mostra niente di vecchio
            if (reopened) _shownId = null;
            if (_shownId == null) _reading.ShowEmpty();
        }

        /// <summary>
        /// Bozza della cartella Bozze scelta nell'elenco: si apre subito da modificare nel riquadro di lettura,
        /// come in Outlook. Lasciandola (altro messaggio) si salva da sola.
        /// </summary>
        private async Task<bool> OpenSavedDraft(MessageRow row, MessageContent content)
        {
            if (_mail.AccountOfFolder(row.FolderId) is not { } account) return false;
            var draft = Composer.FromSaved(content.Message, account, row.Uid);
            var composer = new InlineComposer(_mail, draft);
            ShowComposer(composer);
            _shownId = row.Id;
            return true;
        }

        /// <summary>La bozza aperta nel riquadro è questa riga dell'elenco (anche dopo un salvataggio, che cambia l'UID).</summary>
        private bool ComposerShows(MessageRow row) =>
            _composer is { Draft.Reopened: true } c && (row.Id == _shownId || (c.Draft.MessageId != null && row.MessageId == c.Draft.MessageId));

        /// <summary>Chiude la scrittura aperta nel riquadro, chiedendo prima se c'è qualcosa di scritto.</summary>
        private async Task<bool> CloseComposer()
        {
            if (_composer == null) return true;
            if (_composer.Draft.Reopened)
            {
                // una bozza riaperta si salva da sola, senza domande
                await _composer.SaveIfChanged();
            }
            else if (_composer.HasWork)
            {
                var confirm = new ConfirmWindow(T("compose.discardTitle"), T("compose.discardBody"), T("compose.discard"));
                if (!await confirm.ShowDialog<bool>(this)) return false;
            }
            RemoveComposer();
            return true;
        }

        /// <summary>
        /// Nuovo messaggio da un link mailto:. Da un altro programma (<paramref name="external"/>) si apre in una
        /// finestra a sé, in primo piano, anche con DockPost nascosto nell'area di notifica; dai messaggi, come
        /// "Nuovo messaggio".
        /// </summary>
        internal void ComposeMailto(string link, bool external)
        {
            if (MailtoLink.Parse(link) is not { } mailto) return;
            if (_mail.Accounts.Items.Count == 0)
            {
                if (external) (Application.Current as App)?.ShowMain();
                _status.Text = T("mailto.noAccount");
                return;
            }
            var account = _source?.AccountId is { } id && _mail.Accounts.Find(id) is { Local: false } a ? a : _mail.Accounts.Items[0];
            var draft = new Draft
            {
                AccountId = account.Id, To = mailto.To, Cc = mailto.Cc, Bcc = mailto.Bcc, Subject = mailto.Subject,
                Body = mailto.Body,
            };
            if (external || App.Settings.ReadingPane == "Off" || _composer is { HasWork: true })
            {
                var window = new ComposeWindow(_mail, draft, null);
                window.Sent += () => _status.Text = T("status.sent");
                if (IsVisible) window.Show(this); else window.Show();
                window.Activate();
                return;
            }
            _ = ShowInlineDraft(draft);
        }

        private async Task ShowInlineDraft(Draft draft)
        {
            if (_composer != null && !await CloseComposer()) return;
            ShowComposer(new InlineComposer(_mail, draft));
        }

        private void OpenComposeWindow(Draft draft, InlineComposer? existing)
        {
            var window = new ComposeWindow(_mail, draft, existing);
            window.Sent += () => _status.Text = T("status.sent");
            window.Show(this);
        }

        // ---- Account e sincronizzazione ------------------------------------------------------------------

        internal async Task AddAccount()
        {
            var window = new AccountWindow(_mail);
            var added = await window.ShowDialog<Account?>(this);
            if (added == null) return;
            _source = null;
            RefreshAll();
            SyncNow();
        }

        internal async Task RemoveAccount(Account account)
        {
            var confirm = new ConfirmWindow(T("remove.title"), F("remove.body", account.Email), T("remove.confirm"), CalendarLoss(account));
            if (!await confirm.ShowDialog<bool>(this)) return;
            await _mail.RemoveAccountAsync(account);
            _source = null;
            _selected = null;
            _reading.ShowEmpty();
            RefreshAll();
        }

        /// <summary>Con l'account se ne vanno anche i suoi calendari: lo si dice, e se qualcosa non è ancora partito anche quello.</summary>
        private string? CalendarLoss(Account account)
        {
            try
            {
                if (!_mail.Online.IsConnected(account)) return null;
                int waiting = _mail.Online.Waiting(account);
                return T("online.removeAccount") + (waiting > 0 ? " " + F("online.lost", waiting) : "");
            }
            catch (Exception) { return null; }
        }

        internal void SyncNow() => SyncNow(null);

        /// <summary>Invia/Ricevi: tutti gli account, o solo <paramref name="only"/>.</summary>
        internal void SyncNow(Account? only) =>
            RunMailWork(token => _mail.SyncAllAsync(token, only), T("status.syncStart"),
                () => F("status.synced", DateTime.Now.ToString("t", Languages.Culture)));

        /// <summary>
        /// Un lavoro di Invia/Ricevi con la barra di avanzamento e il testo in basso. Offline non parte: lo dice
        /// (la casella di prova invece non ha server e non dice niente).
        /// </summary>
        private async void RunMailWork(Func<CancellationToken, Task> work, string start, Func<string>? done)
        {
            if (_mail.WorkOffline && !_mail.Offline) { _status.Text = T("status.offline"); return; }
            if (_mail.LocalOnly || _mail.IsSyncing || _mail.Accounts.Items.Count == 0) return;
            _syncCancel = new CancellationTokenSource();
            _progress.IsVisible = true;
            _progress.IsIndeterminate = true;
            _status.Text = start;
            _lastFailure = null;
            try { await work(_syncCancel.Token); }
            catch (OperationCanceledException) { }
            catch (Exception ex) { _lastFailure = Explain(ex); _status.Text = _lastFailure; }
            finally
            {
                _progress.IsVisible = false;
                if (_lastFailure == null && done != null) _status.Text = done();
            }
        }

        private void ShowFailure(Account account, Exception ex)
        {
            _lastFailure = account.Email + ": " + Explain(ex);
            _status.Text = _lastFailure;
        }

        /// <summary>Spiegazione dell'errore con parole dell'app, non del server.</summary>
        public static string Explain(Exception ex) => ex is MailException m
            ? m.Kind switch
            {
                MailErrorKind.Authentication => T("error.auth"),
                MailErrorKind.Certificate => F("error.certificate", m.Server),
                MailErrorKind.SignIn => T("error.signIn"),
                MailErrorKind.Server => F("error.server", m.Message),
                _ => F("error.network", m.Server),
            }
            : F("error.other", ex.Message);

        // ---- Avvio, privacy, aggiornamenti ----------------------------------------------------------------

        private async void StartAutomatic()
        {
            if (!App.Settings.PrivacyChoiceMade)
            {
                if (Shell.TakeInstallerPrivacyChoice() is { } choice) App.ApplyPrivacy(choice.Usage, choice.Errors);
                else await AskPrivacy();
            }
            _ = CheckForUpdates(manual: false);
            StartUsageTimer();
        }

        internal async Task AskPrivacy()
        {
            var s = App.Settings;
            var window = new PrivacyWindow(AppInfo.Branding, s.PrivacyChoiceMade && s.SendUsageStats, s.PrivacyChoiceMade && s.SendErrorReports) { Icon = AppInfo.Icon };
            window.Chosen += App.ApplyPrivacy;
            await window.ShowDialog(this);
        }

        private int _unsavedMinutes;

        private void StartUsageTimer()
        {
            var timer = new DispatcherTimer { Interval = TimeSpan.FromMinutes(1) };
            timer.Tick += (_, _) =>
            {
                if (!IsActive || !UsageStats.AddUsageMinute(App.Settings)) return;
                if (++_unsavedMinutes < 5) return;
                _unsavedMinutes = 0;
                App.SettingsStore.Save(App.Settings);
            };
            timer.Start();
            Closed += (_, _) => timer.Stop();
        }

        private static async Task SendUsageStatsAsync()
        {
            var hadId = App.Settings.InstallId;
            bool sent = await AppInfo.Usage.SendAsync(App.Settings, Shell.IsInstalled);
            if (sent || App.Settings.InstallId != hadId) App.SettingsStore.Save(App.Settings);
        }

        internal void ShowError(Exception ex) => _status.Text = F("status.unexpected", ex.Message);

        /// <summary>
        /// Cerca una versione nuova. Con <paramref name="manual"/> mostra la finestra dell'aggiornamento se c'è,
        /// e restituisce comunque il risultato da mostrare (aggiornato, disponibile o errore).
        /// </summary>
        internal async Task<string?> CheckForUpdates(bool manual)
        {
            if (!manual && App.Settings.LastUpdateCheck is DateTime last && DateTime.UtcNow - last < TimeSpan.FromHours(20)) return null;
            string? result;
            if (manual) _status.Text = T("update.checking");
            try
            {
                var update = await AppInfo.Updates.CheckAsync();
                App.Settings.LastUpdateCheck = DateTime.UtcNow;
                App.SettingsStore.Save(App.Settings);
                if (!manual) _ = SendUsageStatsAsync();
                _available = update;
                _update.IsVisible = update != null;
                if (update != null)
                {
                    _update.Content = F("update.button", update.Version.ToString(3));
                    result = F("update.available", update.Version.ToString(3));
                    if (manual) ShowUpdate(update);
                }
                else result = F("update.none", AppInfo.Updates.CurrentVersion.ToString(3));
            }
            catch (Exception ex)
            {
                result = F("update.failed", ex.Message);
            }
            if (manual) _status.Text = result;
            return result;
        }

        private void ShowUpdate(UpdateInfo update)
        {
            Action<string>? launch = Shell.IsInstalled
                ? setup =>
                {
                    Shell.LaunchUpdate(setup);
                    // l'installer aspetta che DockPost sia chiuso davvero: niente area di notifica
                    _exiting = true;
                    if (Application.Current?.ApplicationLifetime is Avalonia.Controls.ApplicationLifetimes.IClassicDesktopStyleApplicationLifetime desktop)
                        desktop.Shutdown();
                }
                : null;
            new UpdateWindow(AppInfo.Branding, AppInfo.Updates, update, launch) { Icon = AppInfo.Icon }.ShowDialog(this);
        }

        private void ShowAbout()
        {
            var licenses = new LicenseManager(AppInfo.Identity.Name);
            var window = new AboutWindow(AppInfo.Branding, AppInfo.Version, portable: false, licenses.Check(),
                new SuiteRegistry().Installed(),
                openLicense: () =>
                {
                    var lw = new LicenseWindow(AppInfo.Branding, licenses) { Icon = AppInfo.Icon };
                    lw.Show(licenses.Check());
                }) { Icon = AppInfo.Icon };
            window.ShowDialog(this);
        }
    }
}
