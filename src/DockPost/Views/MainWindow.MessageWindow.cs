using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Styling;
using DockPost.Engine;
using static DockPost.Text;

namespace DockPost.Views
{
    public sealed partial class MainWindow
    {
        /// <summary>
        /// Apri in un'altra finestra: il messaggio con la barra superiore (File, Messaggio), il nastro Messaggio e i
        /// pulsanti di risposta accanto al mittente.
        /// </summary>
        private async void OpenInWindow(MessageRow row)
        {
            try
            {
                var content = await _mail.OpenAsync(row, CancellationToken.None);
                if (content == null) return;
                new MessageWindow(this, row, content).Show(this);
                // aprirlo in una finestra è leggerlo, anche con «segna letto alla selezione» spento
                if (!row.Seen) await _mail.SetFlagsAsync(row, true, null);
            }
            catch (Exception ex) { _status.Text = Explain(ex); }
        }

        /// <summary>Il menu "⋯" accanto ai pulsanti di risposta, nel riquadro di lettura e nella finestra del messaggio.</summary>
        internal void FillRespondMore(MenuFlyout m, Func<MessageRow?> target, Window owner, bool inWindow)
        {
            m.Items.Add(Item(T("home.forwardAttachment"), async () => { if (target() is { } r) await ForwardAsAttachment(r); }, icon: Icons.Glyph(Icons.Attach, 13)));
            if (!inWindow) m.Items.Add(Item(T("action.openWindow"), () => { if (target() is { } r) OpenInWindow(r); }, icon: Icons.Glyph(Icons.OpenWindow, 13)));
            m.Items.Add(new Separator());
            m.Items.Add(Item(T("file.print"), async () =>
            {
                if (target() is not { } r) return;
                try
                {
                    if (await _mail.OpenAsync(r, CancellationToken.None) is { } c) await Backstage.PrintMessage(r, c);
                }
                catch (Exception ex) { _status.Text = Explain(ex); }
            }, icon: Icons.Glyph(Icons.Print, 13)));
        }

        internal Task ToggleReadRow(MessageRow row) => Run(() => _mail.SetFlagsAsync(row, !row.Seen, null));

        /// <summary>Risposta dalla finestra del messaggio: in una finestra a parte, come in Outlook.</summary>
        internal void RespondInWindow(MessageRow row, DraftKind kind) => Compose(row, kind, inWindow: true);

        /// <summary>
        /// Il nastro Messaggio della finestra di un messaggio: Elimina, Rispondi, Azioni rapide, Sposta e Categorie,
        /// sugli stessi comandi della scheda Home ma per quel messaggio. Quando il messaggio lascia la cartella
        /// (eliminato, archiviato, spostato) la finestra si chiude.
        /// </summary>
        internal Control BuildMessageRibbon(MessageWindow window)
        {
            MessageRow? Row() => window.CurrentRow;
            void Gone() => window.Close();

            // Elimina
            var ignore = Small(Icons.Ignore, T("home.ignore"), async () => { if (Row() is { } r && await IgnoreRow(r, window)) Gone(); });
            var junk = Small(Icons.Junk, T("home.junk"), null, dropDown: true);
            junk.Flyout = Menu(m =>
            {
                m.Items.Add(Item(T("home.blockSender"), async () => { if (Row() is { } r && await BlockSender(r)) Gone(); }));
                m.Items.Add(Item(T("action.junk"), async () => { if (Row() is { } r) { await MoveRowTo(r, FolderKind.Junk); Gone(); } }));
                m.Items.Add(Item(T("action.notJunk"), async () => { if (Row() is { } r) { await MoveRowTo(r, FolderKind.Inbox); Gone(); } }));
                m.Items.Add(new Separator());
                m.Items.Add(Item(T("home.blockedSenders"), async () => await ManageBlockedSenders()));
            });
            var delete = Big(Icons.Delete, T("action.delete"), async () => { if (Row() is { } r && await DeleteRow(r, false, window)) Gone(); });
            ToolTip.SetTip(delete, T("action.deleteTip"));
            var archive = Big(Icons.Archive, T("action.archive"), async () => { if (Row() is { } r) { await MoveRowTo(r, FolderKind.Archive); Gone(); } });

            // Rispondi
            var reply = Big(Icons.Reply, T("action.reply"), () => { if (Row() is { } r) RespondInWindow(r, DraftKind.Reply); });
            var replyAll = Big(Icons.ReplyAll, T("action.replyAll"), () => { if (Row() is { } r) RespondInWindow(r, DraftKind.ReplyAll); });
            var forward = Big(Icons.Forward, T("action.forward"), () => { if (Row() is { } r) RespondInWindow(r, DraftKind.Forward); });
            var more = Small(Icons.More, T("home.more"), null, dropDown: true);
            more.Flyout = Menu(m => m.Items.Add(Item(T("home.forwardAttachment"), async () => { if (Row() is { } r) await ForwardAsAttachment(r); }, icon: Icons.Glyph(Icons.Attach, 13))));

            // Azioni rapide
            var steps = Big(Icons.QuickStep, T("home.groupQuickSteps"), null, dropDown: true);
            steps.Flyout = Menu(m => FillQuickStepsMenu(m, Row, Gone));

            // Sposta
            var move = Big(Icons.Move, T("home.move"), null, dropDown: true);
            move.Flyout = Menu(m => FillMoveMenu(m, Row(), Gone));
            var rules = Small(Icons.Rules, T("home.rules"), null, dropDown: true);
            rules.Flyout = Menu(m =>
            {
                if (Row() is { } r)
                {
                    m.Items.Add(Item(F("home.alwaysMoveFrom", r.Sender), async () => await EditRule(RuleFrom(r, move: true))));
                    m.Items.Add(new Separator());
                }
                m.Items.Add(Item(T("home.createRule"), async () => await EditRule(Row() is { } s ? RuleFrom(s, move: false) : null)));
                m.Items.Add(Item(T("home.manageRules"), async () => await ManageRules()));
            });

            // Categorie
            var read = Small(Icons.Read, T("action.markUnread"), null);
            var readLabel = read.Content is StackPanel sp ? sp.Children.OfType<TextBlock>().LastOrDefault() : null;
            void ReadLabel() { if (readLabel != null) readLabel.Text = Row() is { Seen: false } ? T("action.markRead") : T("action.markUnread"); }
            read.Click += async (_, _) =>
            {
                if (Row() is not { } r) return;
                await ToggleReadRow(r);
                ReadLabel();
            };
            window.Opened += (_, _) => ReadLabel();
            Action changed = () => Avalonia.Threading.Dispatcher.UIThread.Post(ReadLabel);
            _mail.Changed += changed;
            window.Closed += (_, _) => _mail.Changed -= changed;
            var categorize = Small(Icons.Category, T("home.categorize"), null, dropDown: true);
            categorize.Flyout = Menu(m => FillCategoryMenu(m, Row()));
            var complete = Small(Icons.Flag, T("home.followUp"), null, dropDown: true);
            complete.Flyout = Menu(m => FillFollowUpMenu(m, Row()));

            var groups = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 2 };
            foreach (var c in new Control[]
            {
                Group(T("home.groupDelete"), Stack(ignore, junk), delete, archive), Divider(),
                Group(T("home.groupRespond"), reply, replyAll, forward, Stack(more)), Divider(),
                Group(T("home.groupQuickSteps"), steps), Divider(),
                Group(T("home.groupMove"), move, Stack(rules)), Divider(),
                Group(T("home.groupTags"), Stack(read, categorize, complete)),
            }) groups.Children.Add(c);
            return new ScrollViewer
            {
                Content = new Border { Child = groups, Padding = new Thickness(0, 0, 0, 8) }, HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto,
                VerticalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled,
            };
        }
    }

    /// <summary>
    /// Un messaggio nella sua finestra: barra superiore con File e Messaggio, il nastro Messaggio e il messaggio
    /// con i pulsanti di risposta accanto al mittente. Ctrl+R, Ctrl+Maiusc+R, Ctrl+F, Canc ed Esc come in Outlook.
    /// </summary>
    public sealed class MessageWindow : Window
    {
        private readonly MainWindow _main;
        private readonly long _id;
        private MessageRow _last;
        private readonly MessageContent _content;
        private readonly Border _ribbon;

        public ReadingPane Pane { get; } = new();

        /// <summary>Il messaggio com'è ora nell'archivio (letto, categorie, contrassegno), o null se non c'è più.</summary>
        public MessageRow? CurrentRow
        {
            get
            {
                var row = _main.Mail.Store.Message(_id);
                if (row != null) _last = row;
                return row;
            }
        }

        public MessageWindow(MainWindow main, MessageRow row, MessageContent content)
        {
            _main = main;
            _id = row.Id;
            _last = row;
            _content = content;
            Title = string.IsNullOrWhiteSpace(row.Subject) ? T("message.noSubject") : row.Subject;
            Icon = AppInfo.Icon;
            Width = 1080;
            Height = 800;
            MinWidth = 560;
            MinHeight = 400;
            Classes.Add("dock");
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            MainWindow.AddFlatStyles(Styles);

            Pane.Respond += kind => { if (CurrentRow is { } r) main.RespondInWindow(r, kind); };
            Pane.Invite = main.InviteFor;
            Pane.FillMoreMenu = m => main.FillRespondMore(m, () => CurrentRow, this, inWindow: true);
            Pane.TrustSender += address =>
            {
                if (!App.Settings.TrustedImageSenders.Contains(address)) App.Settings.TrustedImageSenders.Add(address);
                App.SettingsStore.Save(App.Settings);
            };
            Pane.Show(row, content, App.Settings.TrustedImageSenders.Contains(row.FromAddress.ToLowerInvariant()));

            _ribbon = new Border { Classes = { "card" }, Padding = new Thickness(6, 3), Margin = new Thickness(8, 6, 8, 6), Child = main.BuildMessageRibbon(this) };
            var top = TopBar();
            var reading = new Border { Classes = { "card" }, Padding = new Thickness(0), Margin = new Thickness(8, 0, 8, 8), ClipToBounds = true, Child = Pane };
            var root = new DockPanel();
            DockPanel.SetDock(top, Dock.Top);
            DockPanel.SetDock(_ribbon, Dock.Top);
            root.Children.Add(top);
            root.Children.Add(_ribbon);
            root.Children.Add(reading);
            Content = root;

            KeyDown += OnKey;
        }

        /// <summary>La barra superiore nel colore principale (o in quello dei riquadri), con File e Messaggio.</summary>
        private Control TopBar()
        {
            bool colored = !App.Settings.PlainTitleBar;
            var bar = new StackPanel
            {
                Orientation = Orientation.Horizontal, Spacing = 4, Height = 40,
                Background = colored ? new SolidColorBrush(AppInfo.Accent) : Brushes.Transparent,
            };
            if (colored)
            {
                bar.Styles.Add(new Avalonia.Styling.Style(x => x.OfType<Button>().Class("tab"))
                { Setters = { new Avalonia.Styling.Setter(Button.ForegroundProperty, Brushes.White) } });
                bar.Styles.Add(new Avalonia.Styling.Style(x => x.OfType<Button>().Class("tab").Class("selected"))
                { Setters = { new Avalonia.Styling.Setter(Button.BorderBrushProperty, Brushes.White) } });
            }
            bar.Children.Add(new LogoMark { Width = 20, Height = 20, Margin = new Thickness(12, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center });
            var file = new Button { Content = T("menu.file"), Classes = { "tab" }, VerticalAlignment = VerticalAlignment.Center };
            file.Flyout = new MainWindow.FilledMenuFlyout(FillFileMenu);
            var message = new Button { Content = T("menu.message"), Classes = { "tab", "selected" }, VerticalAlignment = VerticalAlignment.Center };
            message.Click += (_, _) => _ribbon.IsVisible = !_ribbon.IsVisible;
            bar.Children.Add(file);
            bar.Children.Add(message);
            return bar;
        }

        private void FillFileMenu(MenuFlyout m)
        {
            void Add(string text, string glyph, Action action, bool enabled = true)
            {
                var item = new MenuItem { Header = text, Icon = Icons.Glyph(glyph, 13), IsEnabled = enabled };
                item.Click += (_, _) => action();
                m.Items.Add(item);
            }
            Add(T("file.saveAs"), Icons.Save, async () => await Backstage.SaveMessageAs(this, _last, _content));
            Add(T("file.saveAttachments"), Icons.Attach, async () => await Backstage.SaveMessageAttachments(this, _content), _content.Attachments.Count > 0);
            Add(T("file.print"), Icons.Print, async () => await Backstage.PrintMessage(_last, _content));
            m.Items.Add(new Separator());
            Add(T("common.close"), Icons.Close, Close);
        }

        private void OnKey(object? sender, KeyEventArgs e)
        {
            bool ctrl = e.KeyModifiers.HasFlag(KeyModifiers.Control), shift = e.KeyModifiers.HasFlag(KeyModifiers.Shift);
            DraftKind? kind = e.Key switch
            {
                Key.R when ctrl && shift => DraftKind.ReplyAll,
                Key.R when ctrl => DraftKind.Reply,
                Key.F when ctrl => DraftKind.Forward,
                _ => null,
            };
            if (kind is { } k)
            {
                if (CurrentRow is { } r) _main.RespondInWindow(r, k);
                e.Handled = true;
            }
            else if (e.Key == Key.Q && ctrl)
            {
                if (CurrentRow is { } r) _ = _main.ToggleReadRow(r);
                e.Handled = true;
            }
            else if (e.Key == Key.Escape) { Close(); e.Handled = true; }
            else if (e.Key == Key.Delete && CurrentRow is { } row)
            {
                e.Handled = true;
                _ = DeleteAndClose(row);
            }
        }

        private async Task DeleteAndClose(MessageRow row)
        {
            if (await _main.DeleteRow(row, false, this)) Close();
        }

        // ---- per i controlli ----
        internal Control RibbonForChecks => _ribbon;
    }
}
