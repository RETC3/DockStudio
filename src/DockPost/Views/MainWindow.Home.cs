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
using UiTextBlock = Avalonia.Controls.TextBlock;

namespace DockPost.Views
{
    /// <summary>
    /// Scheda Home a gruppi, come nei programmi di posta classici: Nuovo, Elimina, Rispondi, Azioni rapide, Sposta,
    /// Categorie, Trova. Pulsanti grandi (icona sopra, testo sotto) e colonne di tre pulsanti piccoli.
    /// </summary>
    public sealed partial class MainWindow
    {
        private const double RibbonHeight = 68;
        /// <summary>Quanto è stretto il nastro Home: 0 = largo, 1 = Rispondi in colonna, 2 = anche Elimina e Azioni rapide, 3 = Azioni rapide in un menu, 4 = senza il riquadro delle cartelle.</summary>
        private int _homeLevel;
        private readonly double[] _homeWidths = new double[5];

        // ---- Pezzi del nastro ------------------------------------------------------------------------------

        private static Button Big(string glyph, string text, Action? click, bool dropDown = false, IBrush? iconBrush = null, double labelWidth = 72)
        {
            var panel = new StackPanel { Spacing = 3, HorizontalAlignment = HorizontalAlignment.Center };
            panel.Children.Add(Icons.Glyph(glyph, 22, iconBrush));
            // la freccia del menu segue il testo (anche sulla seconda riga), come nei nastri classici
            var label = new UiTextBlock
            {
                FontSize = 12, TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center,
                MaxWidth = labelWidth, HorizontalAlignment = HorizontalAlignment.Center,
            };
            label.Inlines!.Add(new Avalonia.Controls.Documents.Run(text));
            if (dropDown)
                label.Inlines.Add(new Avalonia.Controls.Documents.Run(" " + Icons.ChevronDown) { FontFamily = Icons.Font, FontSize = 8 });
            panel.Children.Add(label);
            var b = new Button
            {
                Content = panel, Classes = { "flat" }, Padding = new Thickness(6, 5, 6, 3), MinWidth = 54,
                VerticalAlignment = VerticalAlignment.Stretch, VerticalContentAlignment = VerticalAlignment.Top,
                HorizontalContentAlignment = HorizontalAlignment.Center,
            };
            Avalonia.Automation.AutomationProperties.SetName(b, text);
            if (click != null) b.Click += (_, _) => click();
            return b;
        }

        private static Button Small(string glyph, string text, Action? click, bool dropDown = false)
        {
            var label = Icons.Label(glyph, text, dropDown);
            label.Spacing = 5;
            ((UiTextBlock)label.Children[1]).FontSize = 12;
            ((UiTextBlock)label.Children[0]).FontSize = 13;
            var b = new Button { Content = label, Classes = { "flat" }, Padding = new Thickness(6, 2), Height = 22, HorizontalAlignment = HorizontalAlignment.Left };
            Avalonia.Automation.AutomationProperties.SetName(b, text);
            if (click != null) b.Click += (_, _) => click();
            return b;
        }

        private static StackPanel Stack(params Control[] items)
        {
            var s = new StackPanel { Spacing = 0, VerticalAlignment = VerticalAlignment.Top };
            foreach (var i in items) s.Children.Add(i);
            return s;
        }

        /// <summary>Gruppo del nastro: i comandi in alto, il nome sotto in piccolo.</summary>
        private static Control Group(string label, params Control[] items)
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 1, Height = RibbonHeight };
            foreach (var i in items) row.Children.Add(i);
            var caption = new UiTextBlock { Text = label, FontSize = 11, Classes = { "muted" }, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 1, 0, 0) };
            var group = new DockPanel { Margin = new Thickness(2, 0) };
            DockPanel.SetDock(caption, Dock.Bottom);
            group.Children.Add(caption);
            group.Children.Add(row);
            return group;
        }

        private Button Account(Button b) { b.Tag = "ribbon"; _accountButtons.Add(b); return b; }

        private static MenuFlyout Menu(Action<MenuFlyout> fill) => new FilledMenuFlyout(fill);

        /// <summary>
        /// Menu che si riempie a ogni apertura. Le voci vanno messe prima di mostrarlo: riempito nell'evento Opening,
        /// su Windows la finestrella del menu veniva misurata ancora vuota (2 pixel di larghezza) e non si vedeva nulla.
        /// </summary>
        internal sealed class FilledMenuFlyout : MenuFlyout
        {
            private readonly Action<MenuFlyout> _fill;
            public FilledMenuFlyout(Action<MenuFlyout> fill) => _fill = fill;

            protected override bool ShowAtCore(Control placementTarget, bool showAtPointer = false)
            {
                Items.Clear();
                _fill(this);
                return Items.Count > 0 && base.ShowAtCore(placementTarget, showAtPointer);
            }
        }

        /// <summary>Riempie il sottomenu di una voce del menu contestuale con le stesse voci di un menu del nastro.</summary>
        private static void FillSubmenu(MenuItem parent, Action<MenuFlyout> fill)
        {
            var temp = new MenuFlyout();
            fill(temp);
            var items = temp.Items.Cast<object>().ToList();
            temp.Items.Clear();
            parent.Items.Clear();
            foreach (var i in items) parent.Items.Add(i);
        }

        private static MenuItem Item(string text, Action action, bool enabled = true, Control? icon = null)
        {
            var item = new MenuItem { Header = text, IsEnabled = enabled, Icon = icon };
            item.Click += (_, _) => action();
            return item;
        }

        internal static Border Swatch(string color, double size = 12) => new()
        {
            Width = size, Height = size, CornerRadius = new CornerRadius(3),
            Background = new SolidColorBrush(Color.TryParse(color, out var c) ? c : Colors.Gray),
        };

        // ---- La scheda Home --------------------------------------------------------------------------------

        private Control BuildHomeRibbon()
        {
            _readButtonLabel = null;
            _flagButtonLabel = null;

            // Nuovo
            var newMail = Account(Big(Icons.NewMail, T("action.new"), () => Compose(null, DraftKind.New), iconBrush: new SolidColorBrush(AppInfo.Accent)));
            var newItems = Account(Big(Icons.NewItems, T("home.newItems"), null, dropDown: true));
            newItems.Flyout = Menu(m =>
            {
                m.Items.Add(Item(T("home.newMessage"), () => Compose(null, DraftKind.New)));
                m.Items.Add(Item(T("action.newWindow"), () => Compose(null, DraftKind.New, inWindow: true)));
                m.Items.Add(new Separator());
                m.Items.Add(Item(T("home.newRule"), async () => await EditRule(null)));
                m.Items.Add(Item(T("home.newQuickStep"), async () => await EditQuickStep(null)));
                m.Items.Add(Item(T("home.newCategory"), async () => await ManageCategories()));
                m.Items.Add(new Separator());
                m.Items.Add(Item(T("menu.addAccount"), async () => await AddAccount()));
            });

            // Elimina
            var ignore = Single(Small(Icons.Ignore, T("home.ignore"), async () => await IgnoreSelected()));
            var clean = Account(Small(Icons.CleanUp, T("home.cleanUp"), null, dropDown: true));
            clean.Flyout = Menu(m =>
            {
                m.Items.Add(Item(T("home.cleanConversation"), async () => await CleanUp(conversation: true), _selected != null));
                m.Items.Add(Item(T("home.cleanFolder"), async () => await CleanUp(conversation: false), _source?.Folders is { Count: > 0 }));
            });
            var junk = Selection(Small(Icons.Junk, T("home.junk"), null, dropDown: true));
            junk.Flyout = Menu(m =>
            {
                m.Items.Add(Item(T("home.blockSender"), async () => await BlockSelectedSender(), _selected != null));
                m.Items.Add(Item(T("action.junk"), async () => await MoveSelectedTo(FolderKind.Junk), _selected != null));
                m.Items.Add(Item(T("action.notJunk"), async () => await MoveSelectedTo(FolderKind.Inbox), _selected != null));
                m.Items.Add(new Separator());
                m.Items.Add(Item(T("home.blockedSenders"), async () => await ManageBlockedSenders()));
            });
            bool narrow = _homeLevel >= 2;
            var delete = Selection(narrow ? Small(Icons.Delete, T("action.delete"), async () => await DeleteSelected(false)) : Big(Icons.Delete, T("action.delete"), async () => await DeleteSelected(false)));
            ToolTip.SetTip(delete, T("action.deleteTip"));
            var deleteMenu = Selection(WithMenu(new Button { Content = Icons.Glyph(Icons.ChevronDown, 9), Classes = { "flat" }, Padding = new Thickness(2, 4), VerticalAlignment = VerticalAlignment.Stretch },
                (T("action.delete"), async () => await DeleteSelected(false)),
                (T("action.deleteForever"), async () => await DeleteSelected(true))));
            var deleteForever = Selection(Small(Icons.Discard, T("action.deleteForever"), async () => await DeleteSelected(true)));
            var archive = Selection(narrow ? Small(Icons.Archive, T("action.archive"), async () => await MoveSelectedTo(FolderKind.Archive)) : Big(Icons.Archive, T("action.archive"), async () => await MoveSelectedTo(FolderKind.Archive)));

            // Rispondi
            // con poco spazio Rispondi, Rispondi a tutti e Inoltra diventano una colonna di pulsanti piccoli
            Func<string, string, Action, Button> respond = _homeLevel >= 1 ? (g, t, a) => Small(g, t, a) : (g, t, a) => Big(g, t, a);
            var reply = Single(respond(Icons.Reply, T("action.reply"), () => Compose(One, DraftKind.Reply)));
            var replyAll = Single(respond(Icons.ReplyAll, T("action.replyAll"), () => Compose(One, DraftKind.ReplyAll)));
            var forward = Single(respond(Icons.Forward, T("action.forward"), () => Compose(One, DraftKind.Forward)));
            var more = Single(Small(Icons.More, T("home.more"), null, dropDown: true));
            more.Flyout = Menu(m =>
            {
                m.Items.Add(Item(T("home.forwardAttachment"), async () => { if (One is { } r) await ForwardAsAttachment(r); }, icon: Icons.Glyph(Icons.Attach, 13)));
                m.Items.Add(Item(T("action.openWindow"), () => { if (One is { } r) OpenInWindow(r); }, icon: Icons.Glyph(Icons.OpenWindow, 13)));
            });

            // Sposta
            bool tight = _homeLevel >= 3;
            var move = Selection(tight ? Small(Icons.Move, T("home.move"), null, dropDown: true) : Big(Icons.Move, T("home.move"), null, dropDown: true));
            move.Flyout = Menu(FillMoveMenu);
            var rules = Account(Small(Icons.Rules, T("home.rules"), null, dropDown: true));
            rules.Flyout = Menu(m =>
            {
                if (One is { } r)
                {
                    m.Items.Add(Item(F("home.alwaysMoveFrom", r.Sender), async () => await EditRule(RuleFrom(r, move: true))));
                    m.Items.Add(new Separator());
                }
                m.Items.Add(Item(T("home.createRule"), async () => await EditRule(One is { } s ? RuleFrom(s, move: false) : null)));
                m.Items.Add(Item(T("home.manageRules"), async () => await ManageRules()));
            });
            var notes = Small(Icons.Notes, T("home.sendToNotes"), null);
            notes.IsEnabled = false; // arriva con DockNotes
            ToolTip.SetTip(notes, T("home.sendToNotesTip"));
            ToolTip.SetShowOnDisabled(notes, true);

            // Categorie
            var read = Selection(Small(Icons.Read, T("home.readUnread"), async () => await ToggleReadSelected()));
            var categorize = Selection(Small(Icons.Category, T("home.categorize"), null, dropDown: true));
            categorize.Flyout = Menu(FillCategoryMenu);
            var complete = Selection(Small(Icons.Flag, T("home.followUp"), null, dropDown: true));
            complete.Flyout = Menu(FillFollowUpMenu);

            // Trova
            var filter = Account(Small(Icons.Filter, T("home.filterMail"), null, dropDown: true));
            filter.Flyout = Menu(m =>
            {
                foreach (var (f, key) in new[] { (ListFilter.All, "filter.all"), (ListFilter.Unread, "filter.unread"), (ListFilter.Flagged, "filter.flagged"), (ListFilter.Attachments, "filter.attachments") })
                {
                    var item = Item(T(key), () => SetFilter(f));
                    item.ToggleType = MenuItemToggleType.Radio;
                    item.IsChecked = _filter == f;
                    m.Items.Add(item);
                }
                m.Items.Add(new Separator());
                m.Items.Add(Item(T("action.markAllRead"), async () => { if (_source?.Folders is { } fs) await _mail.MarkAllReadAsync(fs); }));
            });

            var groups = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 2 };
            foreach (var c in new[]
            {
                Group(T("home.groupNew"), newMail, newItems), Divider(),
                narrow ? Group(T("home.groupDelete"), Stack(ignore, clean, junk), Stack(delete, deleteForever, archive)) : Group(T("home.groupDelete"), Stack(ignore, clean, junk), delete, deleteMenu, archive), Divider(),
                _homeLevel >= 1 ? Group(T("home.groupRespond"), Stack(reply, replyAll, forward), Stack(more, PdfButton(big: false))) : Group(T("home.groupRespond"), reply, replyAll, forward, Stack(more)), Divider(),
                Group(T("home.groupQuickSteps"), _homeLevel >= 3 ? QuickStepsButton() : QuickStepsGallery(narrow ? 1 : 2)), Divider(),
                // ancora più stretto: Sposta, Regole e Filtra posta in una colonna, per tenere il riquadro delle cartelle
                !tight ? Group(T("home.groupMove"), move, MoveBox(), Stack(rules, notes))
                    : _homeLevel >= BoxHiddenLevel ? Group(T("home.groupMoveFind"), Stack(move, rules, filter))
                    : Group(T("home.groupMoveFind"), Stack(move, rules, filter), MoveBox()), Divider(),
                Group(T("home.groupTags"), Stack(read, categorize, complete)),
            })
                groups.Children.Add(c);
            if (!tight)
            {
                groups.Children.Add(Divider());
                groups.Children.Add(Group(T("home.groupFind"), Stack(filter)));
            }
            if (_homeLevel == 0) groups.Children.Add(PdfGroup());
            UpdateMoveBox();
            UpdatePdfButton();

            return AdaptiveRibbon(groups, "home", () => _homeLevel, l => _homeLevel = l, _homeWidths);
        }

        /// <summary>
        /// Il nastro con la freccia per comprimerlo a destra. Se i gruppi non ci stanno passa al livello successivo
        /// (più compatto), e torna indietro quando c'è di nuovo spazio; ogni livello ricorda la larghezza misurata.
        /// </summary>
        private Control AdaptiveRibbon(StackPanel groups, string tab, Func<int> getLevel, Action<int> setLevel, double[] widths)
        {
            var collapse = new Button { Content = Icons.Glyph(Icons.ChevronUp, 10), Classes = { "flat" }, Padding = new Thickness(6, 3), VerticalAlignment = VerticalAlignment.Bottom };
            ToolTip.SetTip(collapse, T("home.collapse"));
            Avalonia.Automation.AutomationProperties.SetName(collapse, T("home.collapseShort"));
            collapse.Click += (_, _) => CollapseRibbon();
            var all = new DockPanel();
            DockPanel.SetDock(collapse, Dock.Right);
            all.Children.Add(collapse);
            all.Children.Add(new ScrollViewer
            {
                Content = groups,
                HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Hidden,
                VerticalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled,
            });
            all.SizeChanged += (_, e) =>
            {
                double room = e.NewSize.Width - collapse.Bounds.Width - 8;
                if (room <= 0) return;
                groups.Measure(Size.Infinity);
                int current = getLevel();
                widths[current] = groups.DesiredSize.Width;
                int level = current;
                if (widths[level] > room && level < widths.Length - 1) level++;
                else if (level > 0 && widths[level - 1] > 0 && widths[level - 1] <= room) level--;
                if (level == current) return;
                setLevel(level);
                Avalonia.Threading.Dispatcher.UIThread.Post(() => { if (_tab == tab) ShowTab(tab); });
            };
            return all;
        }

        /// <summary>Nasconde il nastro (resta la fila delle schede: un clic lo riapre). Lo stesso di Opzioni › Nascondi il nastro.</summary>
        private void CollapseRibbon()
        {
            App.Settings.HideRibbon = true;
            App.SettingsStore.Save(App.Settings);
            _ribbonCard.IsVisible = false;
            foreach (var (_, b) in _tabs) b.Classes.Set("selected", false);
        }

        // ---- Azioni rapide ---------------------------------------------------------------------------------

        private List<QuickStep> QuickSteps => App.Settings.QuickSteps ??= DefaultQuickSteps();

        internal static List<QuickStep> DefaultQuickSteps() => new()
        {
            new QuickStep
            {
                Name = T("quick.done"), Glyph = Icons.CheckMark,
                Actions = { new MailAction { Kind = MailActionKind.MarkRead }, new MailAction { Kind = MailActionKind.Complete }, new MailAction { Kind = MailActionKind.Archive } },
            },
            new QuickStep
            {
                Name = T("quick.replyDelete"), Glyph = Icons.Reply,
                Actions = { new MailAction { Kind = MailActionKind.Reply }, new MailAction { Kind = MailActionKind.Delete } },
            },
            new QuickStep
            {
                Name = T("quick.toManager"), Glyph = Icons.Forward,
                Actions = { new MailAction { Kind = MailActionKind.Forward } },
            },
            new QuickStep
            {
                Name = T("quick.teamMail"), Glyph = Icons.NewMail,
                Actions = { new MailAction { Kind = MailActionKind.NewMessage } },
            },
        };

        /// <summary>Le azioni rapide in una o due colonne (fino a tre per colonna), con il menu per tutte le altre e per gestirle.</summary>
        private Control QuickStepsGallery(int columns)
        {
            var steps = QuickSteps;
            var grid = new Grid { ColumnDefinitions = new ColumnDefinitions(columns == 1 ? "Auto" : "Auto,Auto"), RowDefinitions = new RowDefinitions("Auto,Auto,Auto") };
            for (int i = 0; i < Math.Min(3 * columns, steps.Count); i++)
            {
                var step = steps[i];
                var b = Selection(Small(StepGlyph(step), step.Name, async () => await RunQuickStep(step)));
                b.MaxWidth = 128;
                b.HorizontalAlignment = HorizontalAlignment.Stretch;
                Grid.SetColumn(b, i % columns);
                Grid.SetRow(b, i / columns);
                grid.Children.Add(b);
            }
            if (steps.Count == 0)
            {
                var add = Small(Icons.Add, T("home.newQuickStep"), async () => await EditQuickStep(null));
                grid.Children.Add(add);
            }
            var menu = new Button { Content = Icons.Glyph(Icons.ChevronDown, 9), Classes = { "flat" }, Padding = new Thickness(3, 4), VerticalAlignment = VerticalAlignment.Stretch };
            ToolTip.SetTip(menu, T("home.quickStepsMenu"));
            menu.Flyout = Menu(FillQuickStepsMenu);
            var box = new Border { Child = new DockPanel { Children = { menu, grid } }, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(4), Padding = new Thickness(2), VerticalAlignment = VerticalAlignment.Top };
            DockPanel.SetDock(menu, Dock.Right);
            box.Bind(Border.BorderBrushProperty, box.GetResourceObservable("DockLine"));
            return box;
        }

        /// <summary>Con poco spazio: un solo pulsante che apre l'elenco delle azioni rapide.</summary>
        private Control QuickStepsButton()
        {
            var b = Big(Icons.QuickStep, T("home.groupQuickSteps"), null, dropDown: true);
            b.Flyout = Menu(FillQuickStepsMenu);
            return b;
        }

        private void FillQuickStepsMenu(MenuFlyout m) => FillQuickStepsMenu(m, () => _selected, null);

        /// <summary>Azioni rapide su un messaggio dato; <paramref name="removed"/> dopo un'azione che lo toglie dalla cartella.</summary>
        internal void FillQuickStepsMenu(MenuFlyout m, Func<MessageRow?> target, Action? removed)
        {
            var current = target();
            foreach (var step in QuickSteps)
                m.Items.Add(Item(step.Name, async () =>
                {
                    if (removed == null) { await RunQuickStep(step); return; }
                    if (target() is not { } row) return;
                    await RunQuickStep(step, row);
                    if (step.Actions.Any(a => a.Removes && !a.Composes)) removed();
                }, current != null || step.Actions.All(a => a.Kind == MailActionKind.NewMessage), Icons.Glyph(StepGlyph(step), 13)));
            if (QuickSteps.Count > 0) m.Items.Add(new Separator());
            m.Items.Add(Item(T("home.newQuickStep"), async () => await EditQuickStep(null)));
            m.Items.Add(Item(T("home.manageQuickSteps"), async () => await ManageQuickSteps()));
        }

        internal static string StepGlyph(QuickStep step) =>
            !string.IsNullOrEmpty(step.Glyph) ? step.Glyph! : step.Actions.FirstOrDefault() is { } a ? ActionGlyph(a.Kind) : Icons.QuickStep;

        internal static string ActionGlyph(MailActionKind kind) => kind switch
        {
            MailActionKind.MoveTo => Icons.Move,
            MailActionKind.Archive => Icons.Archive,
            MailActionKind.Delete => Icons.Delete,
            MailActionKind.Junk => Icons.Junk,
            MailActionKind.MarkRead or MailActionKind.MarkUnread => Icons.Read,
            MailActionKind.Flag or MailActionKind.Unflag => Icons.Flag,
            MailActionKind.Complete => Icons.CheckMark,
            MailActionKind.Category or MailActionKind.ClearCategories => Icons.Category,
            MailActionKind.Reply => Icons.Reply,
            MailActionKind.ReplyAll => Icons.ReplyAll,
            MailActionKind.Forward => Icons.Forward,
            MailActionKind.NewMessage => Icons.NewMail,
            _ => Icons.QuickStep,
        };

        private async Task RunQuickStep(QuickStep step)
        {
            var rows = SelectedRows;
            var compose = step.Actions.FirstOrDefault(a => a.Composes);
            if (rows.Count > 1)
            {
                // scrivere a partire da più messaggi non ha senso: si sceglie quello a cui rispondere
                if (compose != null) { _status.Text = T("status.oneOnly"); return; }
                int first = SelectedListIndex;
                foreach (var r in rows) await RunQuickStep(step, r);
                if (step.Actions.Any(a => a.Removes)) AfterRemoval(first);
                return;
            }
            var row = _selected;
            if (row == null && compose?.Kind != MailActionKind.NewMessage) return;
            int index = SelectedListIndex;
            await RunQuickStep(step, row);
            if (row != null && step.Actions.Any(a => a.Removes && !a.Composes)) AfterRemoval(index);
        }

        /// <summary>Esegue un'azione rapida su un messaggio (o senza, se crea solo un messaggio nuovo).</summary>
        internal async Task RunQuickStep(QuickStep step, MessageRow? row)
        {
            var compose = step.Actions.FirstOrDefault(a => a.Composes);
            if (row == null && compose?.Kind != MailActionKind.NewMessage) return;
            await Run(async () =>
            {
                if (compose != null)
                {
                    var kind = compose.Kind switch
                    {
                        MailActionKind.Reply => DraftKind.Reply,
                        MailActionKind.ReplyAll => DraftKind.ReplyAll,
                        MailActionKind.Forward => DraftKind.Forward,
                        _ => DraftKind.New,
                    };
                    await ComposeAsync(kind == DraftKind.New ? null : row, kind, adjust: d =>
                    {
                        if (string.IsNullOrWhiteSpace(compose.Address)) return;
                        d.To = string.IsNullOrWhiteSpace(d.To) ? compose.Address! : d.To + ", " + compose.Address;
                    });
                }
                if (row != null) await _mail.ApplyActionsAsync(row, step.Actions);
                _status.Text = F("status.quickStepDone", step.Name);
            });
        }

        // ---- Categorie e Completa --------------------------------------------------------------------------

        private List<MailCategory> Categories => App.Settings.Categories ??= DefaultCategories();

        internal static List<MailCategory> DefaultCategories() => new()
        {
            new() { Name = T("category.red"), Color = "#E74856" },
            new() { Name = T("category.orange"), Color = "#F7630C" },
            new() { Name = T("category.yellow"), Color = "#FFB900" },
            new() { Name = T("category.green"), Color = "#16C60C" },
            new() { Name = T("category.blue"), Color = "#0078D4" },
            new() { Name = T("category.purple"), Color = "#8764B8" },
        };

        internal string CategoryColor(string name) =>
            Categories.FirstOrDefault(c => string.Equals(c.Name, name, StringComparison.OrdinalIgnoreCase))?.Color ?? "#8A8A8A";

        private void FillCategoryMenu(MenuFlyout m) => FillCategoryMenu(m, SelectedRows);

        internal void FillCategoryMenu(MenuFlyout m, MessageRow? target) => FillCategoryMenu(m, target is { } row ? new[] { row } : Array.Empty<MessageRow>());

        private void FillCategoryMenu(MenuFlyout m, IReadOnlyList<MessageRow> rows)
        {
            if (rows.Count == 0) return;
            foreach (var cat in Categories)
            {
                bool on = rows.All(r => r.Tags.Contains(cat.Name, StringComparer.OrdinalIgnoreCase));
                var item = Item(cat.Name, () => _mail.SetCategory(rows, cat.Name, !on), icon: Swatch(cat.Color));
                item.ToggleType = MenuItemToggleType.CheckBox;
                item.IsChecked = on;
                m.Items.Add(item);
            }
            m.Items.Add(new Separator());
            m.Items.Add(Item(T("home.clearCategories"), () => _mail.ClearCategories(rows), rows.Any(r => r.Tags.Length > 0)));
            m.Items.Add(Item(T("home.allCategories"), async () => await ManageCategories()));
        }

        private void FillFollowUpMenu(MenuFlyout m) => FillFollowUpMenu(m, SelectedRows);

        internal void FillFollowUpMenu(MenuFlyout m, MessageRow? target) => FillFollowUpMenu(m, target is { } row ? new[] { row } : Array.Empty<MessageRow>());

        private void FillFollowUpMenu(MenuFlyout m, IReadOnlyList<MessageRow> rows)
        {
            if (rows.Count == 0) return;
            foreach (var (f, key) in new[] { (FollowUp.Today, "followUp.today"), (FollowUp.Tomorrow, "followUp.tomorrow"), (FollowUp.ThisWeek, "followUp.thisWeek"), (FollowUp.NextWeek, "followUp.nextWeek"), (FollowUp.NoDate, "followUp.noDate") })
            {
                var due = DockPost.Mail.MailSession.DueDate(f, DateTime.Today);
                var text = due is { } d ? T(key) + "  ·  " + FormatDay(d.DateTime) : T(key);
                m.Items.Add(Item(text, async () => await Run(() => _mail.SetFollowUpAsync(rows, f)), icon: Icons.Glyph(Icons.Flag, 13, new SolidColorBrush(Color.Parse("#D9480F")))));
            }
            m.Items.Add(new Separator());
            m.Items.Add(Item(T("followUp.complete"), async () => await Run(() => _mail.SetFollowUpAsync(rows, FollowUp.Complete)), rows.Any(r => r.Flagged || r.Due != null), Icons.Glyph(Icons.CheckMark, 13)));
            m.Items.Add(Item(T("followUp.clear"), async () => await Run(() => _mail.SetFollowUpAsync(rows, FollowUp.Clear)), rows.Any(r => r.Flagged || r.Due != null || r.Completed)));
        }

        // ---- Ignora, Pulisci, Blocca -----------------------------------------------------------------------

        private async Task IgnoreSelected()
        {
            if (One is not { } row) return;
            int index = SelectedListIndex;
            if (await IgnoreRow(row, this)) AfterRemoval(index);
        }

        /// <summary>Ignora la conversazione del messaggio (o smette di ignorarla); true se il messaggio è andato nel Cestino.</summary>
        internal async Task<bool> IgnoreRow(MessageRow row, Window owner)
        {
            bool undo = _mail.IsIgnored(row);
            if (!undo)
            {
                var confirm = new ConfirmWindow(T("ignore.title"), T("ignore.message"), T("home.ignore"));
                if (!await confirm.ShowDialog<bool>(owner)) return false;
            }
            await Run(async () =>
            {
                bool now = await _mail.IgnoreConversationAsync(row);
                _status.Text = now ? T("status.ignored") : T("status.unignored");
            });
            return !undo;
        }

        private async Task CleanUp(bool conversation)
        {
            IReadOnlyList<MessageRow> rows;
            if (conversation) rows = SelectedRows;
            else rows = _source?.Folders is { Count: > 0 } f ? _mail.Store.Messages(f, null, MessageSort.Date, true, 5000) : Array.Empty<MessageRow>();
            if (rows.Count == 0) return;
            if (!conversation)
            {
                var confirm = new ConfirmWindow(T("clean.title"), T("clean.folderMessage"), T("home.cleanUp"));
                if (!await confirm.ShowDialog<bool>(this)) return;
            }
            int index = SelectedListIndex;
            _status.Text = T("status.cleaning");
            await Run(async () =>
            {
                int n = await _mail.CleanUpAsync(rows);
                _status.Text = n == 0 ? T("status.cleanNothing") : F("status.cleaned", n);
            });
            SelectNear(index);
        }

        private async Task BlockSelectedSender()
        {
            if (SelectedRows is not { Count: > 0 } rows) return;
            int index = SelectedListIndex;
            bool any = false;
            foreach (var row in rows) any |= await BlockSender(row);
            if (any) AfterRemoval(index);
        }

        /// <summary>Blocca il mittente del messaggio e lo sposta in Posta indesiderata.</summary>
        internal async Task<bool> BlockSender(MessageRow row)
        {
            if (string.IsNullOrWhiteSpace(row.FromAddress)) return false;
            var address = row.FromAddress.Trim().ToLowerInvariant();
            if (!App.Settings.BlockedSenders.Contains(address)) App.Settings.BlockedSenders.Add(address);
            App.SettingsStore.Save(App.Settings);
            await Run(async () =>
            {
                await _mail.MoveToJunkAsync(row);
                _status.Text = F("status.blocked", address);
            });
            return true;
        }

        // ---- Finestre di gestione --------------------------------------------------------------------------

        private async Task ManageCategories()
        {
            var window = new CategoriesWindow(Categories, _mail);
            await window.ShowDialog(this);
            App.SettingsStore.Save(App.Settings);
            LoadMessages(true);
        }

        private async Task ManageBlockedSenders()
        {
            await new BlockedSendersWindow(App.Settings.BlockedSenders).ShowDialog(this);
            App.SettingsStore.Save(App.Settings);
        }

        private async Task ManageRules()
        {
            await new RulesWindow(App.Settings.Rules, _mail, Categories, this).ShowDialog(this);
            App.SettingsStore.Save(App.Settings);
        }

        private async Task EditRule(MailRule? seed)
        {
            var editor = new RuleEditorWindow(seed ?? new MailRule(), _mail, Categories, isNew: true);
            if (await editor.ShowDialog<bool>(this))
            {
                App.Settings.Rules.Add(editor.Rule);
                App.SettingsStore.Save(App.Settings);
                _status.Text = F("status.ruleSaved", editor.Rule.Name);
            }
        }

        /// <summary>Una regola già impostata sul mittente del messaggio (e sull'oggetto, se non è "sposta sempre").</summary>
        private MailRule RuleFrom(MessageRow row, bool move)
        {
            var rule = new MailRule { Name = row.Sender, AccountId = _mail.SenderFor(row.FolderId)?.Id };
            rule.Conditions.Add(new RuleCondition { Field = RuleField.From, Value = row.FromAddress });
            if (!move && !string.IsNullOrWhiteSpace(row.Subject))
            {
                rule.Name = row.Subject.Trim();
                rule.Conditions.Add(new RuleCondition { Field = RuleField.Subject, Value = Conversations.Topic(row.Subject) });
            }
            rule.Actions.Add(new MailAction { Kind = MailActionKind.MoveTo, AccountId = rule.AccountId });
            return rule;
        }

        private async Task ManageQuickSteps()
        {
            await new QuickStepsWindow(QuickSteps, _mail, Categories).ShowDialog(this);
            App.SettingsStore.Save(App.Settings);
            ShowTab("home");
        }

        private async Task EditQuickStep(QuickStep? step)
        {
            var editor = new QuickStepEditorWindow(step?.Clone() ?? new QuickStep(), _mail, Categories);
            if (!await editor.ShowDialog<bool>(this)) return;
            if (step == null) QuickSteps.Add(editor.Step);
            else QuickSteps[QuickSteps.IndexOf(step)] = editor.Step;
            App.SettingsStore.Save(App.Settings);
            ShowTab("home");
        }
    }
}
