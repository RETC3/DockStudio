using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using DockPost.Engine;
using DockPost.Engine.Calendars;
using DockPost.Mail;
using DockPost.Views;
using DockStudio.Core.Localization;
using MimeKit;
using static DockPost.Text;

namespace DockPost.Calendars
{
    /// <summary>
    /// Il riquadro in cima a una mail con un invito (o un file .ics). Tutto quello che mostra viene da chi ha scritto
    /// la mail: testo semplice, e niente cambia nel calendario o parte senza un clic.
    /// </summary>
    public sealed class InviteCard : Border
    {
        private readonly MailSession _mail;
        private readonly MimeMessage _message;
        private readonly Account? _account;
        private readonly Func<Exception, string> _explain;
        private readonly Action<EventItem>? _show;
        private readonly StackPanel _body = new() { Spacing = 5 };
        private Invitation? _invitation;
        private string _result = "";
        private bool _bad;
        private bool _sendReply = true;
        private string? _calendarId;

        private InviteCard(MailSession mail, MimeMessage message, Account? account, Func<Exception, string> explain, Action<EventItem>? show)
        {
            _mail = mail;
            _message = message;
            _account = account;
            _explain = explain;
            _show = show;
            Child = _body;
            Padding = new Thickness(14, 10);
            Margin = new Thickness(0, 8, 0, 0);
            CornerRadius = new CornerRadius(6);
            BorderThickness = new Thickness(1);
            Background = new SolidColorBrush(AppInfo.Accent, 0.08);
            BorderBrush = new SolidColorBrush(AppInfo.Accent, 0.35);
        }

        private static bool IsCalendar(MimePart p) => p.ContentType.IsMimeType("text", "calendar") || p.ContentType.IsMimeType("application", "ics") || p.FileName?.EndsWith(".ics", StringComparison.OrdinalIgnoreCase) == true;

        /// <summary>Il riquadro per un messaggio, o null se non porta appuntamenti (la posta normale non aspetta niente).</summary>
        public static InviteCard? For(MailSession mail, MessageRow row, MessageContent content, Func<Exception, string> explain, Action<EventItem>? show = null)
        {
            var parts = content.Message.BodyParts.OfType<MimePart>().Where(IsCalendar).ToList();
            if (parts.Count == 0) return null;
            if (mail.Store.FolderById(row.FolderId)?.Kind is FolderKind.Sent or FolderKind.Drafts or FolderKind.Outbox) return null;
            var card = new InviteCard(mail, content.Message, mail.AccountOfFolder(row.FolderId), explain, show) { IsVisible = false };
            // un invito normale è di pochi KB e si legge subito; un file grande non deve fermare la finestra
            if (parts.Sum(p => p.Content?.Stream is { CanSeek: true } s ? s.Length : 0) < 100_000) card.Set(Invitation.Find(content.Message));
            else _ = card.Load();
            return card;
        }

        private async Task Load()
        {
            try { Set(await Task.Run(() => Invitation.Find(_message))); } catch (Exception) { /* resta un allegato */ }
        }

        private void Set(Invitation? invitation)
        {
            // le risposte degli altri e le controproposte non chiedono niente a chi legge
            if (invitation == null || invitation.Method is not ("REQUEST" or "CANCEL" or "PUBLISH")) return;
            _invitation = invitation;
            IsVisible = true;
            // il calendario può cambiare mentre il messaggio è aperto
            AttachedToVisualTree += (_, _) => Build();
            Build();
        }

        // ---- Contenuto -----------------------------------------------------------------------------------

        private Invitee? Me => _account == null || _account.Local ? null : _invitation!.Match(_account.Email, _account.UserName);

        private void Line(string text, bool muted = false, bool bold = false, IBrush? color = null, double size = 13)
        {
            var t = new SelectableTextBlock { Text = text, TextWrapping = TextWrapping.Wrap, FontSize = size, FontWeight = bold ? FontWeight.SemiBold : FontWeight.Normal };
            if (muted) t.Classes.Add("muted");
            if (color != null) t.Foreground = color;
            _body.Children.Add(t);
        }

        private static string Person(Invitee i) => i.Name.Length > 0 && !string.Equals(i.Name, i.Address, StringComparison.OrdinalIgnoreCase) ? $"{i.Name} <{i.Address}>" : i.Address;

        internal static string RepeatText(RepeatRule r)
        {
            var c = Languages.Culture;
            if (r.Kind == RepeatKind.None) return "";
            var text = T("repeat." + r.Kind.ToString().ToLowerInvariant());
            if (r.Kind == RepeatKind.Weekly && r.Days.Count > 0) text += " (" + string.Join(", ", r.Days.OrderBy(d => ((int)d + 6) % 7).Select(d => c.DateTimeFormat.GetDayName(d))) + ")";
            if (r.Until is { } until) text += ", " + F("invite.until", until.ToString("d", c));
            else if (r.Count is { } n) text += ", " + F("invite.times", n);
            return text;
        }

        private void Build()
        {
            var invitation = _invitation!;
            _body.Children.Clear();
            InviteState state;
            IReadOnlyList<CalendarInfo> calendars;
            try { state = _mail.Calendar.StateOf(invitation); calendars = _mail.Calendar.Calendars().Where(c => !c.Online).ToList(); }
            catch (Exception ex) { Line(F("calendar.unreadable", ex.Message)); return; }

            var item = invitation.Item;
            var warn = new SolidColorBrush(ActualThemeVariant == Avalonia.Styling.ThemeVariant.Dark ? Color.Parse("#FFB45C") : Color.Parse("#9A4B00"));
            bool invited = invitation.IsRequest && Me != null;
            bool wasKnown = state.Known != null;
            string title = invitation.Several ? T("invite.file")
                : invitation.IsCancel ? T("invite.cancelled")
                : !invitation.IsRequest ? T("invite.event")
                : state.Status == InviteStatus.Updated ? T("invite.updated") : T("invite.title");
            var head = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { Icons.Glyph(Icons.Calendar, 15, new SolidColorBrush(AppInfo.Accent)), new TextBlock { Text = title, FontWeight = FontWeight.SemiBold, FontSize = 13 } } };
            _body.Children.Add(head);

            if (invitation.Several)
            {
                Line(T("invite.several"));
                Buttons((T("invite.import"), true, ImportFile));
                Result();
                return;
            }

            Line(item.Title.Length > 0 ? item.Title : T("event.untitled"), bold: true, size: 15);
            Line(EventBlock.Describe(item));
            if (RepeatText(invitation.Repeat) is { Length: > 0 } repeat) Line(repeat);
            if (item.Location.Length > 0) Line(item.Location);
            if (invitation.Organizer is { } organizer)
            {
                int others = invitation.Invitees.Count(i => i.Address != organizer.Address);
                Line(F("invite.organizer", Person(organizer)) + (others > 1 ? " · " + F("invite.invitees", others) : ""), muted: true);
                var sender = _message.From.Mailboxes.FirstOrDefault()?.Address;
                if (sender != null && !string.Equals(sender, organizer.Address, StringComparison.OrdinalIgnoreCase)) Line(F("invite.otherSender", sender, organizer.Address), color: warn);
            }
            if (invitation.UnknownZone) Line(T("event.unknownZone"), color: warn);

            if (state.Status == InviteStatus.Stranger) { Line(T("invite.stranger"), color: warn); return; }
            if (state.Status == InviteStatus.Outdated && !invitation.IsCancel) { Line(T("invite.outdated"), color: warn); Show(state.Known); return; }

            if (invitation.IsCancel)
            {
                if (wasKnown && state.Status != InviteStatus.Outdated) Buttons((T("invite.remove"), true, () => { Change(() => _mail.Calendar.RemoveInvited(invitation), T("invite.removed")); return Task.CompletedTask; }));
                else if (_result.Length == 0) Line(T(wasKnown ? "invite.outdated" : "invite.notInCalendar"), muted: true);
                Result();
                return;
            }

            if (state.Status == InviteStatus.Updated && state.Known is { } old)
            {
                if (old.Start != item.Start || old.End != item.End || old.AllDay != item.AllDay) Line(F("invite.wasWhen", EventBlock.Describe(old)), color: warn);
                if (old.Location != item.Location) Line(old.Location.Length > 0 ? F("invite.wasWhere", old.Location) : T("invite.newPlace"), color: warn);
            }
            Conflicts(calendars, item);

            if (state.Status == InviteStatus.Answered) Line(T(state.Response switch { InviteResponse.Accepted => "invite.accepted", InviteResponse.Tentative => "invite.tentative", InviteResponse.Pending => "invite.pending", InviteResponse.Declined => "invite.declined", _ => "invite.added" }), bold: true);

            // in quale calendario: solo se ce n'è più di uno
            bool online = Connected, knownOnline = state.Known is { } k && calendars.All(c => c.Id != k.CalendarId);
            _calendarId ??= (knownOnline ? null : state.Known?.CalendarId) ?? (calendars.FirstOrDefault(c => c.Id == App.Settings.LastCalendar) ?? calendars[0]).Id;
            if (calendars.All(c => c.Id != _calendarId)) _calendarId = calendars[0].Id;
            var row = new WrapPanel { Orientation = Orientation.Horizontal };
            if (invited)
            {
                foreach (var (key, response) in new[] { ("invite.accept", InviteResponse.Accepted), ("invite.maybe", InviteResponse.Tentative), ("invite.decline", InviteResponse.Declined) })
                    row.Children.Add(Command(T(key), response == InviteResponse.Accepted && (state.Status != InviteStatus.Answered || state.Response == InviteResponse.Pending), () => Reply(response),
                        enabled: !(state.Status == InviteStatus.Answered && state.Response == response)));
            }
            else if (state.Status is InviteStatus.New or InviteStatus.Updated && !knownOnline)
                row.Children.Add(Command(T(state.Status == InviteStatus.Updated ? "invite.update" : "invite.add"), true, () =>
                {
                    Change(() => _mail.Calendar.Answer(invitation, InviteResponse.None, _calendarId!, Reminder(item)), T("invite.addedNow"));
                    return Task.CompletedTask;
                }));
            if (calendars.Count > 1 && row.Children.Count > 0 && !(invited && online))
            {
                var pick = new ComboBox { ItemsSource = calendars, SelectedItem = calendars.First(c => c.Id == _calendarId), MinWidth = 150, Margin = new Thickness(6, 0, 6, 6), VerticalAlignment = VerticalAlignment.Center };
                AutomationProperties.SetName(pick, T("event.calendar"));
                pick.SelectionChanged += (_, _) => _calendarId = (pick.SelectedItem as CalendarInfo)?.Id ?? _calendarId;
                row.Children.Add(pick);
            }
            if (row.Children.Count > 0) { row.Margin = new Thickness(0, 6, 0, 0); _body.Children.Add(row); }
            if (invited)
            {
                var send = new CheckBox { Content = new TextBlock { Text = F("invite.sendReply", invitation.Organizer!.Address), TextWrapping = TextWrapping.Wrap }, IsChecked = _sendReply };
                send.IsCheckedChanged += (_, _) => _sendReply = send.IsChecked == true;
                _body.Children.Add(send);
                if (_account?.Auth == AuthKind.Microsoft && !online) Line(T("invite.microsoft"), muted: true, size: 12);
            }
            else if (invitation.IsRequest) Line(T("invite.notInvited"), muted: true);
            Result();
            Show(state.Known);
        }

        /// <summary>Quello che è già in calendario alla stessa ora (la prima volta, se si ripete).</summary>
        private void Conflicts(IReadOnlyList<CalendarInfo> calendars, EventItem item)
        {
            if (item.AllDay || item.End < DateTime.Now) return;
            var busy = _mail.Calendar.Occurrences(item.Start, item.End).Where(i => i.Uid != _invitation!.Uid && !i.AllDay && i.ShowAs != ShowAs.Free && i.Start < item.End && i.End > item.Start).ToList();
            if (busy.Count == 0) return;
            var names = string.Join(", ", busy.Take(3).Select(i => $"{(i.Title.Length > 0 ? i.Title : T("event.untitled"))} ({MainWindow.FormatTime(i.Start)} – {MainWindow.FormatTime(i.End)})"));
            Line(F("invite.conflict", busy.Count > 3 ? names + ", …" : names), color: new SolidColorBrush(ActualThemeVariant == Avalonia.Styling.ThemeVariant.Dark ? Color.Parse("#FFB45C") : Color.Parse("#9A4B00")));
        }

        private Button Command(string text, bool accent, Func<Task> run, bool enabled = true)
        {
            var b = new Button { Content = text, Padding = new Thickness(14, 5), Margin = new Thickness(0, 0, 6, 6), IsEnabled = enabled };
            if (accent) b.Classes.Add("accent");
            b.Click += async (_, _) =>
            {
                // un secondo clic mentre parte la risposta non ne manda due
                foreach (var x in ((Panel)b.Parent!).Children) x.IsEnabled = false;
                await run();
                Build();
            };
            return b;
        }

        private void Buttons(params (string Text, bool Accent, Func<Task> Run)[] buttons)
        {
            var row = new WrapPanel { Margin = new Thickness(0, 6, 0, 0) };
            foreach (var (text, accent, run) in buttons) row.Children.Add(Command(text, accent, run));
            _body.Children.Add(row);
        }

        private void Result()
        {
            if (_result.Length == 0) return;
            var t = new TextBlock { Text = _result, TextWrapping = TextWrapping.Wrap };
            t.Classes.Add(_bad ? "error" : "muted");
            _body.Children.Add(t);
        }

        private void Show(EventItem? known)
        {
            if (known == null || _show == null) return;
            var b = new Button { Content = T("invite.show"), Classes = { "flat" }, Padding = new Thickness(0, 2), Foreground = new SolidColorBrush(AppInfo.Accent) };
            b.Click += (_, _) => _show(known);
            _body.Children.Add(b);
        }

        // ---- Risposte ------------------------------------------------------------------------------------

        private static int? Reminder(EventItem item) => item.AllDay || App.Settings.DefaultReminder < 0 ? null : App.Settings.DefaultReminder;

        private void Change(Action action, string done)
        {
            try { action(); (_result, _bad) = (done, false); }
            catch (Exception ex) { (_result, _bad) = (F("calendar.failed", ex.Message), true); }
        }

        /// <summary>Il calendario online di questo account è collegato: risponde Microsoft.</summary>
        private bool Connected => _account?.Auth == AuthKind.Microsoft && _mail.Online.IsConnected(_account);

        /// <summary>Risponde nel calendario online. False: lì l'invito non c'è, si risponde per posta.</summary>
        private async Task<bool> ReplyOnline(InviteResponse response)
        {
            if (_mail.WorkOffline) { (_result, _bad) = (T("invite.needsNetwork"), true); return true; }
            try
            {
                if (!await _mail.Online.RespondAsync(_account!, _invitation!, response, _sendReply)) return false;
                (_result, _bad) = (T(response == InviteResponse.Declined ? "invite.declinedNow" : "invite.addedNow") + " " + T(_sendReply ? "invite.sent" : "invite.notSent"), false);
            }
            catch (Exception ex)
            {
                var (problem, detail) = OnlineCalendars.Explain(ex);
                (_result, _bad) = (problem switch
                {
                    OnlineProblem.Network => T("invite.needsNetwork"),
                    OnlineProblem.SignIn => T("online.signInNeeded"),
                    OnlineProblem.Busy => T("online.busy"),
                    _ => F("calendar.failed", detail),
                }, true);
            }
            return true;
        }

        /// <summary>
        /// Prima la risposta, poi il calendario: se la mail non parte per un errore (non perché manca la rete) non
        /// cambia niente, così il calendario non dice "accettato" mentre l'organizzatore non lo sa.
        /// </summary>
        private async Task Reply(InviteResponse response)
        {
            if (Connected && await ReplyOnline(response)) return;
            var invitation = _invitation!;
            var sent = "";
            if (_sendReply)
            {
                try
                {
                    var key = response switch { InviteResponse.Accepted => "Accepted", InviteResponse.Tentative => "Tentative", _ => "Declined" };
                    var name = _account!.DisplayName.Length > 0 ? _account.DisplayName : _account.Email;
                    var title = invitation.Item.Title.Length > 0 ? invitation.Item.Title : T("event.untitled");
                    var reply = invitation.Reply(_account, response, F("invite.subject" + key, title), F("invite.body" + key, name) + "\n\n" + title + "\n" + EventBlock.Describe(invitation.Item) + "\n", _message.MessageId);
                    sent = T(await _mail.SendPreparedAsync(_account, reply, CancellationToken.None) ? "invite.sent" : "invite.queued");
                }
                catch (Exception ex)
                {
                    (_result, _bad) = (F("invite.sendFailed", _explain(ex)), true);
                    return;
                }
            }
            Change(() => _mail.Calendar.Answer(invitation, response, _calendarId!, Reminder(invitation.Item)),
                (T(response == InviteResponse.Declined ? "invite.declinedNow" : "invite.addedNow") + " " + (sent.Length > 0 ? sent : T("invite.notSent"))).Trim());
        }

        private async Task ImportFile()
        {
            if (TopLevel.GetTopLevel(this) is not Window owner) return;
            if (await CalendarPage.ImportText(_mail, owner, _invitation!.Text, "")) (_result, _bad) = (T("invite.imported"), false);
        }

        internal string TextForChecks => string.Join("\n", Avalonia.VisualTree.VisualExtensions.GetVisualDescendants(this).OfType<TextBlock>().Select(t => t.Text));
        internal IReadOnlyList<Button> ButtonsForChecks => Avalonia.LogicalTree.LogicalExtensions.GetLogicalDescendants(this).OfType<Button>().ToList();
    }
}
