using System;
using System.Collections.Generic;
using System.Linq;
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
    /// <summary>Base delle finestre per organizzare la posta: testi di DockPost e un elenco con pulsanti a lato.</summary>
    public abstract class OrganizeWindow : DockWindow
    {
        protected OrganizeWindow(string title) : base(AppInfo.Branding)
        {
            Title = title;
            Icon = AppInfo.Icon;
            Width = 540;
        }

        protected static string P(string key) => DockPost.Text.T(key);
        protected static string PF(string key, params object?[] args) => DockPost.Text.F(key, args);

        protected static Button Small(string text, Action click, bool accent = false)
        {
            var b = new Button { Content = text, HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Center };
            if (accent) b.Classes.Add("accent");
            b.Click += (_, _) => click();
            return b;
        }

        /// <summary>Elenco a sinistra, pulsanti in colonna a destra.</summary>
        protected static Grid ListWithButtons(Control list, params Control[] buttons)
        {
            var side = new StackPanel { Spacing = 6, Width = 150 };
            foreach (var b in buttons) side.Children.Add(b);
            var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 12 };
            grid.Children.Add(list);
            Grid.SetColumn(side, 1);
            grid.Children.Add(side);
            return grid;
        }

        protected static ListBox NewList(double height = 260) => new()
        {
            Height = height, SelectionMode = SelectionMode.Single,
            [ScrollViewer.HorizontalScrollBarVisibilityProperty] = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled,
        };

        protected static Control Labeled(string label, Control control)
        {
            var panel = new StackPanel { Spacing = 4 };
            panel.Children.Add(new UiTextBlock { Text = label, Classes = { "muted" } });
            panel.Children.Add(control);
            return panel;
        }
    }

    // ---- Categorie ---------------------------------------------------------------------------------------

    /// <summary>Tutte le categorie: nuova, rinomina, colore, elimina. Le modifiche valgono subito sui messaggi.</summary>
    public sealed class CategoriesWindow : OrganizeWindow
    {
        public static readonly string[] Palette =
        {
            "#E74856", "#F7630C", "#FFB900", "#16C60C", "#0078D4", "#8764B8",
            "#C239B3", "#00B7C3", "#8E562E", "#498205", "#69797E", "#E3008C",
        };

        private readonly List<MailCategory> _categories;
        private readonly MailSession _mail;
        private readonly ListBox _list = NewList();

        public CategoriesWindow(List<MailCategory> categories, MailSession mail) : base(DockPost.Text.T("categories.title"))
        {
            _categories = categories;
            _mail = mail;
            _list.ItemTemplate = new Avalonia.Controls.Templates.FuncDataTemplate<MailCategory>((c, _) => c == null ? new Panel() : new StackPanel
            {
                Orientation = Orientation.Horizontal, Spacing = 10,
                Children = { MainWindow.Swatch(c.Color, 14), new UiTextBlock { Text = c.Name, VerticalAlignment = VerticalAlignment.Center } },
            });
            Refresh();
            SetBody(
                Text(P("categories.title"), "heading"),
                Text(P("categories.detail"), "muted"),
                ListWithButtons(_list,
                    Small(P("categories.new"), async () => await Edit(null)),
                    Small(P("categories.rename"), async () => { if (_list.SelectedItem is MailCategory c) await Edit(c); }),
                    Small(P("categories.delete"), Delete)),
                Buttons(ButtonFor(P("common.close"), Close, accent: true)));
        }

        private void Refresh(MailCategory? select = null)
        {
            _list.ItemsSource = null;
            _list.ItemsSource = _categories.ToList();
            if (select != null) _list.SelectedItem = select;
        }

        private async System.Threading.Tasks.Task Edit(MailCategory? category)
        {
            var editor = new CategoryEditorWindow(category?.Name ?? "", category?.Color ?? Palette[_categories.Count % Palette.Length], _categories.Where(c => c != category).Select(c => c.Name));
            if (!await editor.ShowDialog<bool>(this)) return;
            if (category == null)
            {
                category = new MailCategory { Name = editor.CategoryName, Color = editor.Color };
                _categories.Add(category);
            }
            else
            {
                if (category.Name != editor.CategoryName) _mail.Store.RenameCategory(category.Name, editor.CategoryName);
                category.Name = editor.CategoryName;
                category.Color = editor.Color;
            }
            Refresh(category);
        }

        private async void Delete()
        {
            if (_list.SelectedItem is not MailCategory c) return;
            var confirm = new ConfirmWindow(P("categories.delete"), PF("categories.deleteMessage", c.Name), P("categories.delete"));
            if (!await confirm.ShowDialog<bool>(this)) return;
            _mail.Store.RenameCategory(c.Name, null);
            _categories.Remove(c);
            Refresh();
        }
    }

    public sealed class CategoryEditorWindow : OrganizeWindow
    {
        private readonly TextBox _name = new();
        private readonly WrapPanel _colors = new() { Orientation = Orientation.Horizontal };
        private readonly UiTextBlock _error = new() { Classes = { "error" }, IsVisible = false };

        public string CategoryName => (_name.Text ?? "").Trim();
        public string Color { get; private set; }

        public CategoryEditorWindow(string name, string color, IEnumerable<string> taken) : base(DockPost.Text.T("categories.edit"))
        {
            Width = 420;
            Color = color;
            _name.Text = name;
            var others = taken.ToHashSet(StringComparer.OrdinalIgnoreCase);
            foreach (var c in CategoriesWindow.Palette) _colors.Children.Add(ColorButton(c));
            SetBody(
                Text(P("categories.edit"), "heading"),
                Labeled(P("categories.name"), _name),
                Labeled(P("categories.color"), _colors),
                _error,
                Buttons(
                    ButtonFor(P("common.cancel"), () => Close(false)),
                    ButtonFor(P("common.ok"), () =>
                    {
                        if (CategoryName.Length == 0 || others.Contains(CategoryName))
                        {
                            _error.Text = CategoryName.Length == 0 ? P("categories.nameMissing") : P("categories.nameTaken");
                            _error.IsVisible = true;
                            return;
                        }
                        Close(true);
                    }, accent: true)));
            Opened += (_, _) => _name.Focus();
        }

        private Button ColorButton(string color)
        {
            var b = new Button { Content = MainWindow.Swatch(color, 20), Padding = new Thickness(4), Margin = new Thickness(0, 0, 6, 6), Classes = { "flat" } };
            b.Click += (_, _) => { Color = color; Mark(); };
            b.Tag = color;
            b.AttachedToVisualTree += (_, _) => Mark();
            return b;
        }

        private void Mark()
        {
            foreach (var b in _colors.Children.OfType<Button>())
            {
                bool on = string.Equals((string?)b.Tag, Color, StringComparison.OrdinalIgnoreCase);
                b.BorderThickness = new Thickness(on ? 2 : 0);
                b.BorderBrush = on ? new SolidColorBrush(AppInfo.Accent) : null;
            }
        }
    }

    // ---- Mittenti bloccati -------------------------------------------------------------------------------

    public sealed class BlockedSendersWindow : OrganizeWindow
    {
        private readonly List<string> _blocked;
        private readonly ListBox _list = NewList(220);
        private readonly TextBox _add = new();

        public BlockedSendersWindow(List<string> blocked) : base(DockPost.Text.T("blocked.title"))
        {
            _blocked = blocked;
            _add.PlaceholderText = P("blocked.watermark");
            Refresh();
            SetBody(
                Text(P("blocked.title"), "heading"),
                Text(P("blocked.detail"), "muted"),
                ListWithButtons(_list,
                    Small(P("blocked.remove"), () =>
                    {
                        if (_list.SelectedItem is string s) { _blocked.Remove(s); Refresh(); }
                    })),
                new Grid
                {
                    ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 8,
                    Children = { _add, WithColumn(Small(P("blocked.add"), Add), 1) },
                },
                Buttons(ButtonFor(P("common.close"), Close, accent: true)));
        }

        private static Control WithColumn(Control c, int column) { Grid.SetColumn(c, column); return c; }

        private void Add()
        {
            var text = (_add.Text ?? "").Trim().ToLowerInvariant();
            if (text.Length == 0) return;
            if (!text.Contains('@')) text = "@" + text;
            if (!_blocked.Contains(text)) _blocked.Add(text);
            _add.Text = "";
            Refresh();
        }

        private void Refresh()
        {
            _list.ItemsSource = null;
            _list.ItemsSource = _blocked.OrderBy(s => s).ToList();
        }
    }

    // ---- Azioni (condivise da regole e azioni rapide) ------------------------------------------------------

    /// <summary>Una riga "fai questo": tipo di azione, e cartella / categoria / destinatari se servono.</summary>
    internal sealed class ActionRow : Grid
    {
        private readonly ComboBox _kind = new() { MinWidth = 210 };
        private readonly ComboBox _folder = new() { MinWidth = 180, IsVisible = false };
        private readonly ComboBox _category = new() { MinWidth = 180, IsVisible = false };
        private readonly TextBox _address = new() { MinWidth = 180, IsVisible = false };
        private readonly MailActionKind[] _kinds;
        private readonly List<FolderInfo> _folders;

        public event Action? Remove;

        public ActionRow(MailAction action, bool forRules, MailSession mail, IReadOnlyList<MailCategory> categories)
        {
            _kinds = Enum.GetValues<MailActionKind>().Where(k => !forRules || !IsCompose(k)).ToArray();
            _kind.ItemsSource = _kinds.Select(k => DockPost.Text.T("ruleAction." + k)).ToList();
            _kind.SelectedIndex = Math.Max(0, Array.IndexOf(_kinds, action.Kind));
            _folders = mail.Accounts.Items.SelectMany(a => mail.Store.Folders(a.Id)).ToList();
            bool many = mail.Accounts.Items.Count > 1;
            _folder.ItemsSource = _folders.Select(f => many ? (mail.Accounts.Find(f.AccountId)?.Email ?? "") + " › " + f.Path : f.Path).ToList();
            _folder.SelectedIndex = _folders.FindIndex(f => f.Path == action.FolderPath && (action.AccountId == null || f.AccountId == action.AccountId));
            _category.ItemsSource = categories.Select(c => c.Name).ToList();
            _category.SelectedItem = action.Category ?? categories.FirstOrDefault()?.Name;
            _address.Text = action.Address;
            _address.PlaceholderText = DockPost.Text.T("ruleAction.addressWatermark");
            _kind.SelectionChanged += (_, _) => Update();
            Update();

            var remove = new Button { Content = Icons.Glyph(Icons.Close, 10), Classes = { "flat" }, VerticalAlignment = VerticalAlignment.Center };
            remove.Click += (_, _) => Remove?.Invoke();
            ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto");
            ColumnSpacing = 8;
            var extra = new Panel { Children = { _folder, _category, _address } };
            Children.Add(_kind);
            SetColumn(extra, 1);
            Children.Add(extra);
            SetColumn(remove, 2);
            Children.Add(remove);
        }

        private static bool IsCompose(MailActionKind k) => new MailAction { Kind = k }.Composes;

        private MailActionKind Kind => _kinds[Math.Max(0, _kind.SelectedIndex)];

        private void Update()
        {
            _folder.IsVisible = Kind == MailActionKind.MoveTo;
            _category.IsVisible = Kind == MailActionKind.Category;
            _address.IsVisible = Kind is MailActionKind.Forward or MailActionKind.NewMessage;
        }

        public MailAction? Value
        {
            get
            {
                var a = new MailAction { Kind = Kind };
                switch (Kind)
                {
                    case MailActionKind.MoveTo:
                        if (_folder.SelectedIndex < 0) return null;
                        a.AccountId = _folders[_folder.SelectedIndex].AccountId;
                        a.FolderPath = _folders[_folder.SelectedIndex].Path;
                        break;
                    case MailActionKind.Category:
                        if (_category.SelectedItem is not string c) return null;
                        a.Category = c;
                        break;
                    case MailActionKind.Forward or MailActionKind.NewMessage:
                        a.Address = string.IsNullOrWhiteSpace(_address.Text) ? null : _address.Text.Trim();
                        break;
                }
                return a;
            }
        }
    }

    /// <summary>Una riga "se": campo e testo da cercare.</summary>
    internal sealed class ConditionRow : Grid
    {
        private static readonly RuleField[] Fields = { RuleField.From, RuleField.ToOrCc, RuleField.Subject, RuleField.SubjectOrPreview, RuleField.HasAttachment };
        private readonly ComboBox _field = new() { MinWidth = 210 };
        private readonly TextBox _value = new();

        public event Action? Remove;

        public ConditionRow(RuleCondition condition)
        {
            _field.ItemsSource = Fields.Select(f => DockPost.Text.T("ruleField." + f)).ToList();
            _field.SelectedIndex = Math.Max(0, Array.IndexOf(Fields, condition.Field));
            _value.Text = condition.Value;
            _value.PlaceholderText = DockPost.Text.T("ruleField.watermark");
            _field.SelectionChanged += (_, _) => _value.IsVisible = Field != RuleField.HasAttachment;
            _value.IsVisible = Field != RuleField.HasAttachment;
            var remove = new Button { Content = Icons.Glyph(Icons.Close, 10), Classes = { "flat" }, VerticalAlignment = VerticalAlignment.Center };
            remove.Click += (_, _) => Remove?.Invoke();
            ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto");
            ColumnSpacing = 8;
            Children.Add(_field);
            SetColumn(_value, 1);
            Children.Add(_value);
            SetColumn(remove, 2);
            Children.Add(remove);
        }

        private RuleField Field => Fields[Math.Max(0, _field.SelectedIndex)];

        public RuleCondition? Value =>
            Field == RuleField.HasAttachment ? new RuleCondition { Field = Field }
            : string.IsNullOrWhiteSpace(_value.Text) ? null
            : new RuleCondition { Field = Field, Value = _value.Text.Trim() };
    }

    /// <summary>Un elenco di righe con "Aggiungi" sotto.</summary>
    internal sealed class RowList<TRow> : StackPanel where TRow : Control
    {
        private readonly StackPanel _rows = new() { Spacing = 6 };
        private readonly Func<TRow> _create;

        public RowList(string addText, Func<TRow> create, Action<TRow, Action> hookRemove, IEnumerable<TRow> initial)
        {
            _create = create;
            Spacing = 6;
            HookRemove = hookRemove;
            foreach (var r in initial) AddRow(r);
            var add = new Button { Content = Icons.Label(Icons.Add, addText), Classes = { "flat" }, HorizontalAlignment = HorizontalAlignment.Left };
            add.Click += (_, _) => AddRow(_create());
            Children.Add(_rows);
            Children.Add(add);
        }

        private Action<TRow, Action> HookRemove { get; }

        private void AddRow(TRow row)
        {
            HookRemove(row, () => _rows.Children.Remove(row));
            _rows.Children.Add(row);
        }

        public IEnumerable<TRow> Rows => _rows.Children.OfType<TRow>();
    }

    // ---- Regole ------------------------------------------------------------------------------------------

    public sealed class RulesWindow : OrganizeWindow
    {
        private readonly List<MailRule> _rules;
        private readonly MailSession _mail;
        private readonly IReadOnlyList<MailCategory> _categories;
        private readonly ListBox _list = NewList();

        public RulesWindow(List<MailRule> rules, MailSession mail, IReadOnlyList<MailCategory> categories, Window owner) : base(DockPost.Text.T("rules.title"))
        {
            _rules = rules;
            _mail = mail;
            _categories = categories;
            Width = 600;
            _list.ItemTemplate = new Avalonia.Controls.Templates.FuncDataTemplate<MailRule>((r, _) =>
            {
                if (r == null) return new Panel();
                var check = new CheckBox { IsChecked = r.Enabled, Content = r.Name.Length > 0 ? r.Name : P("rules.unnamed") };
                check.IsCheckedChanged += (_, _) => r.Enabled = check.IsChecked == true;
                return check;
            });
            Refresh();
            SetBody(
                Text(P("rules.title"), "heading"),
                Text(P("rules.detail"), "muted"),
                ListWithButtons(_list,
                    Small(P("rules.new"), async () => await Edit(null)),
                    Small(P("rules.edit"), async () => { if (_list.SelectedItem is MailRule r) await Edit(r); }),
                    Small(P("rules.up"), () => MoveSelected(-1)),
                    Small(P("rules.down"), () => MoveSelected(1)),
                    Small(P("rules.delete"), Delete),
                    Small(P("rules.runNow"), async () => await RunNow())),
                Buttons(ButtonFor(P("common.close"), Close, accent: true)));
        }

        private void Refresh(MailRule? select = null)
        {
            _list.ItemsSource = null;
            _list.ItemsSource = _rules.ToList();
            if (select != null) _list.SelectedItem = select;
        }

        private async System.Threading.Tasks.Task Edit(MailRule? rule)
        {
            var editor = new RuleEditorWindow(rule?.Clone() ?? new MailRule(), _mail, _categories, isNew: rule == null);
            if (!await editor.ShowDialog<bool>(this)) return;
            if (rule == null) _rules.Add(editor.Rule);
            else _rules[_rules.IndexOf(rule)] = editor.Rule;
            Refresh(editor.Rule);
        }

        private void MoveSelected(int delta)
        {
            if (_list.SelectedItem is not MailRule r) return;
            int i = _rules.IndexOf(r), j = i + delta;
            if (j < 0 || j >= _rules.Count) return;
            (_rules[i], _rules[j]) = (_rules[j], _rules[i]);
            Refresh(r);
        }

        private async void Delete()
        {
            if (_list.SelectedItem is not MailRule r) return;
            var confirm = new ConfirmWindow(P("rules.delete"), PF("rules.deleteMessage", r.Name), P("rules.delete"));
            if (!await confirm.ShowDialog<bool>(this)) return;
            _rules.Remove(r);
            Refresh();
        }

        /// <summary>Applica subito le regole scelte ai messaggi già in Posta in arrivo.</summary>
        private async System.Threading.Tasks.Task RunNow()
        {
            var rules = _list.SelectedItem is MailRule one ? new List<MailRule> { one } : _rules.Where(r => r.Enabled).ToList();
            if (rules.Count == 0) return;
            var confirm = new ConfirmWindow(P("rules.runNow"), PF("rules.runNowMessage", rules.Count), P("rules.runNow"));
            if (!await confirm.ShowDialog<bool>(this)) return;
            int n = 0;
            foreach (var account in _mail.Accounts.Items.ToList())
            {
                var inbox = _mail.Store.Folders(account.Id).Where(f => f.Kind == FolderKind.Inbox).Select(f => f.Id).ToList();
                if (inbox.Count == 0) continue;
                foreach (var row in _mail.Store.Messages(inbox, null, MessageSort.Date, true, 5000))
                {
                    foreach (var rule in rules)
                    {
                        if (!rule.Matches(row, account.Id)) continue;
                        try { await _mail.ApplyActionsAsync(row, rule.Actions); n++; }
                        catch { /* il messaggio può essere già stato spostato */ }
                        if (rule.StopProcessing || rule.Actions.Any(a => a.Removes)) break;
                    }
                }
            }
            await new ConfirmWindow(P("rules.runNow"), PF("rules.runNowDone", n), P("common.ok")).ShowDialog<bool>(this);
        }
    }

    public sealed class RuleEditorWindow : OrganizeWindow
    {
        private readonly TextBox _name = new();
        private readonly ComboBox _match = new();
        private readonly ComboBox _account = new();
        private readonly CheckBox _stop = new();
        private readonly RowList<ConditionRow> _conditions;
        private readonly RowList<ConditionRow> _exceptions;
        private readonly RowList<ActionRow> _actions;
        private readonly UiTextBlock _error = new() { Classes = { "error" }, IsVisible = false, TextWrapping = TextWrapping.Wrap };
        private readonly MailSession _mail;

        public MailRule Rule { get; private set; }

        public RuleEditorWindow(MailRule rule, MailSession mail, IReadOnlyList<MailCategory> categories, bool isNew) : base(DockPost.Text.T(isNew ? "rules.new" : "rules.edit"))
        {
            Rule = rule;
            _mail = mail;
            Width = 680;
            _name.Text = rule.Name;
            _match.ItemsSource = new[] { P("rules.matchAll"), P("rules.matchAny") };
            _match.SelectedIndex = rule.MatchAll ? 0 : 1;
            var accounts = mail.Accounts.Items.ToList();
            _account.ItemsSource = new[] { P("rules.allAccounts") }.Concat(accounts.Select(a => a.Title)).ToList();
            _account.SelectedIndex = rule.AccountId == null ? 0 : accounts.FindIndex(a => a.Id == rule.AccountId) + 1;
            _stop.Content = P("rules.stop");
            _stop.IsChecked = rule.StopProcessing;

            ConditionRow NewCondition(RuleCondition c) => new(c);
            void Hook<T>(T row, Action remove) where T : Control
            {
                if (row is ConditionRow cr) cr.Remove += remove;
                if (row is ActionRow ar) ar.Remove += remove;
            }
            _conditions = new RowList<ConditionRow>(P("rules.addCondition"), () => NewCondition(new RuleCondition()), Hook,
                (rule.Conditions.Count > 0 ? rule.Conditions : new List<RuleCondition> { new() }).Select(NewCondition).ToList());
            _exceptions = new RowList<ConditionRow>(P("rules.addException"), () => NewCondition(new RuleCondition()), Hook,
                rule.Exceptions.Select(NewCondition).ToList());
            _actions = new RowList<ActionRow>(P("rules.addAction"), () => new ActionRow(new MailAction(), true, mail, categories), Hook,
                (rule.Actions.Count > 0 ? rule.Actions : new List<MailAction> { new() }).Select(a => new ActionRow(a, true, mail, categories)).ToList());

            SetBody(
                Text(P(isNew ? "rules.new" : "rules.edit"), "heading"),
                Labeled(P("rules.name"), _name),
                new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10, Children = { new UiTextBlock { Text = P("rules.when"), VerticalAlignment = VerticalAlignment.Center }, _match, new UiTextBlock { Text = P("rules.in"), VerticalAlignment = VerticalAlignment.Center }, _account } },
                Card(_conditions),
                Text(P("rules.do"), "subheading"),
                Card(_actions),
                Text(P("rules.except"), "subheading"),
                Card(_exceptions),
                _stop,
                Text(P("rules.note"), "muted"),
                _error,
                Buttons(
                    ButtonFor(P("common.cancel"), () => Close(false)),
                    ButtonFor(P("common.save"), Save, accent: true)));
        }

        private void Save()
        {
            var conditions = _conditions.Rows.Select(r => r.Value).OfType<RuleCondition>().ToList();
            var actions = _actions.Rows.Select(r => r.Value).OfType<MailAction>().ToList();
            string? problem = conditions.Count == 0 ? P("rules.needCondition") : actions.Count == 0 ? P("rules.needAction") : null;
            if (problem != null)
            {
                _error.Text = problem;
                _error.IsVisible = true;
                return;
            }
            var accounts = _mail.Accounts.Items.ToList();
            Rule = new MailRule
            {
                Name = string.IsNullOrWhiteSpace(_name.Text) ? Describe(conditions[0]) : _name.Text.Trim(),
                Enabled = Rule.Enabled,
                MatchAll = _match.SelectedIndex != 1,
                AccountId = _account.SelectedIndex > 0 ? accounts[_account.SelectedIndex - 1].Id : null,
                StopProcessing = _stop.IsChecked == true,
                Conditions = conditions,
                Exceptions = _exceptions.Rows.Select(r => r.Value).OfType<RuleCondition>().ToList(),
                Actions = actions,
            };
            Close(true);
        }

        private static string Describe(RuleCondition c) => P("ruleField." + c.Field) + (c.Value.Length > 0 ? " " + c.Value : "");
    }

    // ---- Azioni rapide -----------------------------------------------------------------------------------

    public sealed class QuickStepsWindow : OrganizeWindow
    {
        private readonly List<QuickStep> _steps;
        private readonly MailSession _mail;
        private readonly IReadOnlyList<MailCategory> _categories;
        private readonly ListBox _list = NewList();

        public QuickStepsWindow(List<QuickStep> steps, MailSession mail, IReadOnlyList<MailCategory> categories) : base(DockPost.Text.T("quick.title"))
        {
            _steps = steps;
            _mail = mail;
            _categories = categories;
            _list.ItemTemplate = new Avalonia.Controls.Templates.FuncDataTemplate<QuickStep>((s, _) => s == null ? new Panel() : Icons.Label(MainWindow.StepGlyph(s), s.Name));
            Refresh();
            SetBody(
                Text(P("quick.title"), "heading"),
                Text(P("quick.detail"), "muted"),
                ListWithButtons(_list,
                    Small(P("quick.new"), async () => await Edit(null)),
                    Small(P("quick.edit"), async () => { if (_list.SelectedItem is QuickStep s) await Edit(s); }),
                    Small(P("rules.up"), () => MoveSelected(-1)),
                    Small(P("rules.down"), () => MoveSelected(1)),
                    Small(P("quick.delete"), () => { if (_list.SelectedItem is QuickStep s) { _steps.Remove(s); Refresh(); } }),
                    Small(P("quick.reset"), () => { _steps.Clear(); _steps.AddRange(MainWindow.DefaultQuickSteps()); Refresh(); })),
                Buttons(ButtonFor(P("common.close"), Close, accent: true)));
        }

        private void Refresh(QuickStep? select = null)
        {
            _list.ItemsSource = null;
            _list.ItemsSource = _steps.ToList();
            if (select != null) _list.SelectedItem = select;
        }

        private void MoveSelected(int delta)
        {
            if (_list.SelectedItem is not QuickStep s) return;
            int i = _steps.IndexOf(s), j = i + delta;
            if (j < 0 || j >= _steps.Count) return;
            (_steps[i], _steps[j]) = (_steps[j], _steps[i]);
            Refresh(s);
        }

        private async System.Threading.Tasks.Task Edit(QuickStep? step)
        {
            var editor = new QuickStepEditorWindow(step?.Clone() ?? new QuickStep(), _mail, _categories);
            if (!await editor.ShowDialog<bool>(this)) return;
            if (step == null) _steps.Add(editor.Step);
            else _steps[_steps.IndexOf(step)] = editor.Step;
            Refresh(editor.Step);
        }
    }

    public sealed class QuickStepEditorWindow : OrganizeWindow
    {
        private readonly TextBox _name = new();
        private readonly RowList<ActionRow> _actions;
        private readonly UiTextBlock _error = new() { Classes = { "error" }, IsVisible = false };

        public QuickStep Step { get; private set; }

        public QuickStepEditorWindow(QuickStep step, MailSession mail, IReadOnlyList<MailCategory> categories) : base(DockPost.Text.T("quick.edit"))
        {
            Step = step;
            Width = 620;
            _name.Text = step.Name;
            _actions = new RowList<ActionRow>(P("rules.addAction"), () => new ActionRow(new MailAction(), false, mail, categories),
                (row, remove) => row.Remove += remove,
                (step.Actions.Count > 0 ? step.Actions : new List<MailAction> { new() }).Select(a => new ActionRow(a, false, mail, categories)).ToList());
            SetBody(
                Text(P("quick.edit"), "heading"),
                Labeled(P("quick.name"), _name),
                Text(P("quick.actions"), "subheading"),
                Card(_actions),
                Text(P("quick.note"), "muted"),
                _error,
                Buttons(
                    ButtonFor(P("common.cancel"), () => Close(false)),
                    ButtonFor(P("common.save"), Save, accent: true)));
            Opened += (_, _) => _name.Focus();
        }

        private void Save()
        {
            var actions = _actions.Rows.Select(r => r.Value).OfType<MailAction>().ToList();
            var name = (_name.Text ?? "").Trim();
            if (name.Length == 0 || actions.Count == 0)
            {
                _error.Text = name.Length == 0 ? P("quick.needName") : P("rules.needAction");
                _error.IsVisible = true;
                return;
            }
            // una sola azione di scrittura: la prima
            var compose = actions.FirstOrDefault(a => a.Composes);
            actions = actions.Where(a => !a.Composes || a == compose).ToList();
            Step = new QuickStep { Name = name, Glyph = Step.Glyph, Actions = actions };
            Close(true);
        }
    }
}
