using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Styling;
using DockPost.Editor;
using DockPost.Engine;
using Run = DockPost.Editor.Run;
using DockPost.Mail;
using DockStudio.Core.Localization;
using UiTextBlock = Avalonia.Controls.TextBlock;

namespace DockPost.Views
{
    /// <summary>
    /// Firme: l'elenco con Nuova, Elimina e Rinomina, l'editor con la formattazione, e quale firma usare in ogni
    /// account per i nuovi messaggi e per risposte e inoltri. Si lavora su una copia: Salva e OK la scrivono,
    /// Annulla la lascia perdere. <see cref="Saved"/> dice se qualcosa è stato salvato.
    /// </summary>
    public sealed class SignatureWindow : OrganizeWindow
    {
        /// <summary>L'immagine parte con ogni messaggio: un logo pesante peserebbe su tutta la posta.</summary>
        private const long MaxPicture = 1024 * 1024;

        private readonly MailSession _mail;
        private readonly List<Signature> _items;
        private readonly Dictionary<string, (string? New, string? Reply)> _defaults;
        private readonly ComboBox _account = new() { HorizontalAlignment = HorizontalAlignment.Stretch };
        private readonly ListBox _list = NewList(112);
        private readonly RichTextEditor _editor = new() { MinHeight = 176, MaxNewImageWidth = 320, PasteFormatted = true };
        private readonly ComboBox _font = new() { Width = 150 };
        private readonly ComboBox _size = new() { Width = 70 };
        private readonly ToggleButton _bold = new(), _italic = new(), _underline = new(), _left = new(), _center = new(), _right = new();
        private readonly Border _colorSample = new() { Width = 44, Height = 12, CornerRadius = new CornerRadius(2) };
        private readonly ComboBox _forNew = new() { HorizontalAlignment = HorizontalAlignment.Stretch };
        private readonly ComboBox _forReplies = new() { HorizontalAlignment = HorizontalAlignment.Stretch };
        private readonly Button _save, _delete, _rename, _templates;
        private readonly Control _bar;
        private readonly Border _page;
        private readonly UiTextBlock _note = new() { Classes = { "muted" }, FontSize = 12, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center };
        private Signature? _current;
        private bool _loading;
        private bool _dirty;

        public SignatureWindow(MailSession mail, string? accountId = null) : base(DockPost.Text.T("signature.title"))
        {
            Width = 820;
            MaxHeight = 780;
            _mail = mail;
            _items = mail.Signatures.Items.Select(s => s.Copy()).ToList();
            _defaults = mail.Accounts.Items.ToDictionary(a => a.Id, a => (a.NewSignatureId, a.ReplySignatureId));

            _account.ItemsSource = mail.Accounts.Items.Select(a => a.Title).ToList();
            _account.SelectedIndex = Math.Max(0, mail.Accounts.Items.ToList().FindIndex(a => a.Id == accountId));
            _account.SelectionChanged += (_, _) => ShowDefaults();

            _delete = Small(P("signature.delete"), async () => await Delete());
            _rename = Small(P("signature.rename"), async () => await Rename());
            _list.SelectionChanged += (_, _) => { if (!_loading && _list.SelectedIndex >= 0) Select(_items[_list.SelectedIndex]); };

            _save = new Button { Content = P("common.save"), MinWidth = 90, HorizontalContentAlignment = HorizontalAlignment.Center };
            _save.Click += (_, _) => Save();
            _templates = EditorTools.Flat(Icons.Signature, P("signature.templates"), P("signature.templatesTip"), dropDown: true);
            _templates.Flyout = TemplatesMenu();

            _bar = BuildBar();
            _editor.TextChanged += () => { if (!_loading) Touch(); };
            _editor.SelectionChanged += UpdateBar;
            _editor.PastingFormatted += busy => _note.Text = busy ? P("signature.pasting") : P("signature.pasted");
            _editor.PasteFoundNothing += () => _note.Text = P("signature.pasteNothing");
            // la pagina resta chiara anche con il tema scuro: si vede come la vedrà chi riceve il messaggio
            _page = new Border
            {
                Background = Brushes.White, BorderThickness = new Thickness(1), BorderBrush = new SolidColorBrush(Colors.Gray, 0.5), CornerRadius = new CornerRadius(4),
                Child = new ThemeVariantScope
                {
                    RequestedThemeVariant = ThemeVariant.Light,
                    Child = new ScrollViewer
                    {
                        Height = 190, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
                        Content = new Border { Padding = new Thickness(8, 6), Child = _editor },
                    },
                },
            };

            _forNew.SelectionChanged += (_, _) => DefaultChosen();
            _forReplies.SelectionChanged += (_, _) => DefaultChosen();

            var saveRow = new DockPanel();
            var left = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { _save, _templates } };
            DockPanel.SetDock(left, Dock.Left);
            _note.Margin = new Thickness(12, 0, 0, 0);
            saveRow.Children.Add(left);
            saveRow.Children.Add(_note);

            SetBody(
                Row(P("signature.account"), _account),
                Section(P("signature.choose"), ListWithButtons(_list, Small(P("signature.new"), async () => await New()), _delete, _rename)),
                Section(P("signature.edit"), _bar, _page, saveRow),
                Section(P("signature.defaults"), Row(P("signature.forNew"), _forNew), Row(P("signature.forReplies"), _forReplies)),
                Buttons(ButtonFor(P("common.cancel"), Close), ButtonFor(P("common.ok"), () => { if (Save()) Close(); }, accent: true)));

            ShowList(_items.FirstOrDefault(s => s.Id == DefaultsNow.New) ?? _items.FirstOrDefault());
            ShowDefaults();
            Opened += (_, _) => { if (_current != null) _editor.Focus(); };
            Closing += async (_, e) =>
            {
                if (!_dirty) return;
                e.Cancel = true;
                if (!await new ConfirmWindow(P("signature.discardTitle"), P("signature.discardBody"), P("signature.discard")).ShowDialog<bool>(this)) return;
                _dirty = false;
                Close();
            };
        }

        /// <summary>True se almeno una volta le firme sono state salvate.</summary>
        public bool Saved { get; private set; }

        private static Control Row(string label, Control control)
        {
            var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("190,*"), ColumnSpacing = 10 };
            grid.Children.Add(new UiTextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center });
            Grid.SetColumn(control, 1);
            grid.Children.Add(control);
            return grid;
        }

        private static Control Section(string title, params Control[] content)
        {
            var panel = new StackPanel { Spacing = 8 };
            panel.Children.Add(new UiTextBlock { Text = title, FontWeight = FontWeight.SemiBold });
            foreach (var c in content) panel.Children.Add(c);
            return panel;
        }

        // ---- Barra di formattazione ----------------------------------------------------------------------

        private Control BuildBar()
        {
            void Do(Action action) { action(); _editor.Focus(); }
            _font.ItemsSource = EditorTools.Fonts;
            _font.SelectionChanged += (_, _) => { if (!_loading && _font.SelectedItem is string f) Do(() => _editor.SetFont(f == _editor.DefaultFont ? null : f)); };
            _size.ItemsSource = EditorTools.Sizes.Select(s => s.ToString(Languages.Culture)).ToList();
            _size.SelectionChanged += (_, _) =>
            {
                if (_loading || _size.SelectedIndex < 0) return;
                var size = EditorTools.Sizes[_size.SelectedIndex];
                Do(() => _editor.SetSize(Math.Abs(size - _editor.DefaultSize) < 0.01 ? null : size));
            };
            var color = new Button
            {
                Padding = new Thickness(8, 7), Background = Brushes.Transparent,
                Content = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { _colorSample, Icons.Glyph(Icons.ChevronDown, 9) } },
                Flyout = EditorTools.ColorFlyout(_editor, EditorTools.Palette, c => _editor.SetColor(c)),
            };
            ToolTip.SetTip(color, P("format.color"));
            Avalonia.Automation.AutomationProperties.SetName(color, P("format.color"));

            var wrap = new WrapPanel { ItemSpacing = 2, LineSpacing = 2 };
            foreach (var c in new Control[]
                     {
                         _font, _size, EditorTools.Separator(),
                         EditorTools.Toggle(_bold, Icons.Bold, P("format.bold"), () => Do(_editor.ToggleBold)),
                         EditorTools.Toggle(_italic, Icons.Italic, P("format.italic"), () => Do(_editor.ToggleItalic)),
                         EditorTools.Toggle(_underline, Icons.Underline, P("format.underline"), () => Do(_editor.ToggleUnderline)),
                         color, EditorTools.Separator(),
                         EditorTools.Toggle(_left, Icons.AlignLeft, P("format.left"), () => Do(() => _editor.SetAlign(TextAlignment.Left))),
                         EditorTools.Toggle(_center, Icons.AlignCenter, P("format.center"), () => Do(() => _editor.SetAlign(TextAlignment.Center))),
                         EditorTools.Toggle(_right, Icons.AlignRight, P("format.right"), () => Do(() => _editor.SetAlign(TextAlignment.Right))),
                         EditorTools.Separator(),
                         EditorTools.Flat(Icons.Paste, P("edit.paste"), P("signature.pasteTip"), async () => { _editor.Focus(); await _editor.PasteAsync(); }),
                         EditorTools.Separator(),
                         EditorTools.Flat(Icons.Contact, P("signature.card"), P("signature.cardTip"), async () => await InsertCard()),
                         EditorTools.Separator(),
                         EditorTools.Flat(Icons.Picture, null, P("signature.picture"), async () => await InsertPicture()),
                         EditorTools.Flat(Icons.Link, null, P("compose.link"), async () => await InsertLink()),
                     })
            {
                if (c is ComboBox) c.Margin = new Thickness(0, 0, 4, 0);
                c.VerticalAlignment = VerticalAlignment.Center;
                wrap.Children.Add(c);
            }
            return wrap;
        }

        private void UpdateBar()
        {
            bool was = _loading;
            _loading = true;
            try
            {
                var s = _editor.CurrentStyle;
                var p = _editor.CurrentParagraph;
                _bold.IsChecked = _editor.SelectionAll(x => x.Bold);
                _italic.IsChecked = _editor.SelectionAll(x => x.Italic);
                _underline.IsChecked = _editor.SelectionAll(x => x.Underline);
                _left.IsChecked = p.Align == TextAlignment.Left;
                _center.IsChecked = p.Align == TextAlignment.Center;
                _right.IsChecked = p.Align == TextAlignment.Right;
                var font = s.Font ?? _editor.DefaultFont;
                _font.SelectedItem = EditorTools.Fonts.Contains(font) ? font : null;
                _size.SelectedIndex = Array.IndexOf(EditorTools.Sizes, s.Size ?? _editor.DefaultSize);
                _colorSample.Background = new SolidColorBrush(s.Color ?? Colors.Black);
            }
            finally { _loading = was; }
        }

        private async Task InsertPicture()
        {
            _note.Text = null;
            foreach (var (data, name, type) in await EditorTools.PickPictures(StorageProvider, MaxPicture, () => _note.Text = P("signature.pictureTooBig")))
            {
                _editor.InsertImage(data, name, type);
                _note.Text = P("signature.pictureHint");
            }
            _editor.Focus();
        }

        private async Task InsertLink()
        {
            if (await new LinkWindow().ShowDialog<(string Url, string Text)?>(this) is { } r) _editor.InsertLink(r.Url, r.Text);
            _editor.Focus();
        }

        private async Task InsertCard()
        {
            if (await new BusinessCardWindow(CardOfAccount()).ShowDialog<BusinessCard?>(this) is { } card)
                _editor.InsertDocument(card.ToDocument(CardLayout.Classic));
            _editor.Focus();
        }

        private BusinessCard CardOfAccount()
        {
            var a = AccountNow;
            return new BusinessCard { Name = a?.DisplayName ?? "", Email = a?.Email ?? "" };
        }

        private MenuFlyout TemplatesMenu()
        {
            var menu = new MenuFlyout();
            foreach (var (layout, key) in new[] { (CardLayout.Classic, "signature.templateClassic"), (CardLayout.Accent, "signature.templateAccent"), (CardLayout.Compact, "signature.templateCompact") })
            {
                var item = new MenuItem { Header = P(key) };
                item.Click += (_, _) => UseTemplate(layout);
                menu.Items.Add(item);
            }
            return menu;
        }

        /// <summary>Il modello prende il posto di quello che c'è (Ctrl+Z torna indietro), con i dati mancanti da completare.</summary>
        private void UseTemplate(CardLayout layout)
        {
            if (_current == null) return;
            var card = CardOfAccount();
            if (card.Name.Length == 0) card.Name = P("card.name");
            card.Role = P("card.role");
            card.Company = P("card.company");
            card.Phone = P("card.phone");
            card.Address = P("card.address");
            _editor.SelectAll();
            _editor.InsertDocument(card.ToDocument(layout));
            _note.Text = P("signature.templateHint");
            _editor.Focus();
        }

        // ---- Elenco --------------------------------------------------------------------------------------

        private void ShowList(Signature? select)
        {
            _loading = true;
            _list.ItemsSource = _items.Select(s => s.Name).ToList();
            _list.SelectedIndex = select == null ? -1 : _items.IndexOf(select);
            _loading = false;
            Select(select);
        }

        private void Select(Signature? signature)
        {
            if (signature == null || signature != _current)
            {
                StoreCurrent();
                _current = signature;
                _loading = true;
                _editor.Document = signature?.ToDocument() ?? new RichDocument();
                _editor.SetCaret(new Pos(0, 0));
                _loading = false;
            }
            bool any = _current != null;
            _bar.IsEnabled = _page.IsEnabled = _templates.IsEnabled = _delete.IsEnabled = _rename.IsEnabled = any;
            _page.Opacity = any ? 1 : 0.5;
            _note.Text = any ? null : P("signature.none");
            _save.IsEnabled = _dirty;
            UpdateBar();
        }

        private void StoreCurrent()
        {
            if (_current != null && _items.Contains(_current)) _current.Paras = Signature.FromParas(_editor.Document.Paras);
        }

        private void Touch()
        {
            _dirty = true;
            _save.IsEnabled = true;
        }

        private async Task New()
        {
            var name = await new SignatureNameWindow("", _items.Select(s => s.Name)).ShowDialog<string?>(this);
            if (name != null) AddSignature(name);
        }

        private void AddSignature(string name)
        {
            var signature = new Signature { Name = name, Paras = Signature.FromParas(new RichDocument().Paras) };
            _items.Add(signature);
            // la prima firma si usa subito nei nuovi messaggi dell'account scelto
            if (_items.Count == 1 && AccountNow is { } a) _defaults[a.Id] = (signature.Id, DefaultsNow.Reply);
            Touch();
            ShowList(signature);
            ShowDefaults();
            _editor.Focus();
        }

        private async Task Rename()
        {
            if (_current is not { } signature) return;
            var name = await new SignatureNameWindow(signature.Name, _items.Where(s => s != signature).Select(s => s.Name)).ShowDialog<string?>(this);
            if (name == null || name == signature.Name) return;
            signature.Name = name;
            Touch();
            ShowList(signature);
            ShowDefaults();
        }

        private async Task Delete()
        {
            if (_current is not { } signature) return;
            if (!await new ConfirmWindow(PF("signature.deleteTitle", signature.Name), P("signature.deleteBody"), P("signature.delete")).ShowDialog<bool>(this)) return;
            DeleteCurrent();
        }

        private void DeleteCurrent()
        {
            if (_current is not { } signature) return;
            int index = _items.IndexOf(signature);
            _items.Remove(signature);
            foreach (var (id, d) in _defaults.ToList())
                _defaults[id] = (d.New == signature.Id ? null : d.New, d.Reply == signature.Id ? null : d.Reply);
            Touch();
            ShowList(_items.Count == 0 ? null : _items[Math.Min(index, _items.Count - 1)]);
            ShowDefaults();
        }

        // ---- Firme predefinite ---------------------------------------------------------------------------

        private Account? AccountNow => _account.SelectedIndex >= 0 && _account.SelectedIndex < _mail.Accounts.Items.Count ? _mail.Accounts.Items[_account.SelectedIndex] : null;

        private (string? New, string? Reply) DefaultsNow => AccountNow is { } a && _defaults.TryGetValue(a.Id, out var d) ? d : (null, null);

        private void ShowDefaults()
        {
            bool was = _loading;
            _loading = true;
            var names = new List<string> { P("signature.noneOption") };
            names.AddRange(_items.Select(s => s.Name));
            foreach (var (box, id) in new[] { (_forNew, DefaultsNow.New), (_forReplies, DefaultsNow.Reply) })
            {
                box.ItemsSource = names;
                box.SelectedIndex = _items.FindIndex(s => s.Id == id) + 1;
                box.IsEnabled = AccountNow != null;
            }
            _loading = was;
        }

        private void DefaultChosen()
        {
            if (_loading || AccountNow is not { } a) return;
            string? Id(ComboBox box) => box.SelectedIndex > 0 ? _items[box.SelectedIndex - 1].Id : null;
            _defaults[a.Id] = (Id(_forNew), Id(_forReplies));
            Touch();
        }

        private bool Save()
        {
            if (!_dirty) return true;
            StoreCurrent();
            try
            {
                _mail.Signatures.Replace(_items.Select(s => s.Copy()));
                foreach (var a in _mail.Accounts.Items)
                    if (_defaults.TryGetValue(a.Id, out var d)) (a.NewSignatureId, a.ReplySignatureId) = d;
                _mail.Accounts.Save();
            }
            catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException)
            {
                _note.Text = PF("signature.saveFailed", ex.Message);
                return false;
            }
            _dirty = false;
            Saved = true;
            _save.IsEnabled = false;
            return true;
        }

        // ---- Per i controlli automatici ------------------------------------------------------------------
        internal RichTextEditor Editor => _editor;
        internal void AddForChecks(string name) => AddSignature(name);
        internal void SelectForChecks(int index) => _list.SelectedIndex = index;
        internal void DeleteForChecks() => DeleteCurrent();
        internal void TemplateForChecks(CardLayout layout) => UseTemplate(layout);
        internal void RepliesForChecks(int index) => _forReplies.SelectedIndex = index;
        internal (int New, int Reply) DefaultsForChecks => (_forNew.SelectedIndex, _forReplies.SelectedIndex);
        internal bool SaveForChecks() => Save();
    }

    /// <summary>Nome di una firma nuova o da rinominare; null se si annulla.</summary>
    public sealed class SignatureNameWindow : OrganizeWindow
    {
        public SignatureNameWindow(string name, IEnumerable<string> taken) : base(DockPost.Text.T(name.Length == 0 ? "signature.newTitle" : "signature.renameTitle"))
        {
            Width = 420;
            var others = taken.ToList();
            var box = new TextBox { Text = name, MaxLength = 80 };
            var error = Text("", "error");
            error.IsVisible = false;
            void Ok()
            {
                var value = (box.Text ?? "").Trim();
                var problem = value.Length == 0 ? P("signature.nameMissing")
                    : others.Contains(value, StringComparer.CurrentCultureIgnoreCase) ? P("signature.nameTaken") : null;
                error.Text = problem;
                error.IsVisible = problem != null;
                if (problem == null) Close(value);
            }
            box.KeyDown += (_, e) => { if (e.Key == Key.Enter) Ok(); };
            SetBody(
                Labeled(P("signature.name"), box), error,
                Buttons(ButtonFor(P("common.cancel"), () => Close(null)), ButtonFor(P("common.ok"), Ok, accent: true)));
            Opened += (_, _) => { box.Focus(); box.SelectAll(); };
        }
    }

    internal enum CardLayout { Classic, Accent, Compact }

    /// <summary>I dati di un biglietto da visita e come diventano una firma.</summary>
    internal sealed class BusinessCard
    {
        public string Name { get; set; } = "";
        public string Role { get; set; } = "";
        public string Company { get; set; } = "";
        public string Phone { get; set; } = "";
        public string Email { get; set; } = "";
        public string Website { get; set; } = "";
        public string Address { get; set; } = "";

        private static readonly Color Gray = Color.Parse("#7F7F7F");
        private static readonly Color Blue = Color.Parse("#1A5FB4");

        public RichDocument ToDocument(CardLayout layout)
        {
            var paras = new List<Para>();
            void Line(params (string Text, RunStyle Style)[] runs)
            {
                var kept = runs.Where(r => r.Text.Length > 0).ToList();
                if (kept.Count > 0) paras.Add(new Para { Runs = kept.Select(r => new Run(r.Text, r.Style)).ToList() });
            }
            (string Text, RunStyle Style) Link(string text, string url) =>
                (text, Blocks.SafeLink(url) is { } link ? new RunStyle(Underline: true, Color: Blue, Link: link) : default);
            var mail = Link(Email, "mailto:" + Email);
            var site = Link(Website, Website.Contains("://") ? Website : "https://" + Website);
            var gray = new RunStyle(Color: Gray);

            if (layout == CardLayout.Compact)
            {
                var job = string.Join(", ", new[] { Role, Company }.Where(t => t.Length > 0));
                Line((Name, new RunStyle(Bold: true)), (Name.Length > 0 && job.Length > 0 ? " – " : "", default), (job, default));
                var contacts = new List<(string Text, RunStyle Style)>();
                foreach (var part in new[] { (Text: Phone, Style: default(RunStyle)), mail, site, (Address, default) })
                {
                    if (part.Text.Length == 0) continue;
                    if (contacts.Count > 0) contacts.Add(("  |  ", gray));
                    contacts.Add(part);
                }
                Line(contacts.ToArray());
            }
            else
            {
                bool accent = layout == CardLayout.Accent;
                Line((Name, accent ? new RunStyle(Bold: true, Size: 14, Color: Blue) : new RunStyle(Bold: true)));
                Line((Role, new RunStyle(Italic: true)));
                Line((Company, accent ? new RunStyle(Bold: true, Color: Gray) : new RunStyle(Bold: true)));
                if (paras.Count > 0 && (Phone + Email + Website + Address).Length > 0) paras.Add(new Para { Runs = { new Run("", default) } });
                Line((Phone, gray));
                Line(mail);
                Line(site);
                Line((Address, gray));
            }
            return RichDocument.FromParas(paras);
        }
    }

    /// <summary>Biglietto da visita: i dati da mettere nella firma, già formattati.</summary>
    internal sealed class BusinessCardWindow : OrganizeWindow
    {
        public BusinessCardWindow(BusinessCard card) : base(DockPost.Text.T("signature.card"))
        {
            Width = 460;
            TextBox Box(string value) => new() { Text = value };
            TextBox name = Box(card.Name), role = Box(card.Role), company = Box(card.Company), phone = Box(card.Phone);
            TextBox email = Box(card.Email), site = Box(card.Website), address = Box(card.Address);
            string V(TextBox b) => (b.Text ?? "").Trim();
            var fields = new StackPanel
            {
                Spacing = 8,
                Children =
                {
                    Labeled(P("card.name"), name), Labeled(P("card.role"), role), Labeled(P("card.company"), company), Labeled(P("card.phone"), phone),
                    Labeled(P("card.email"), email), Labeled(P("card.website"), site), Labeled(P("card.address"), address),
                },
            };
            SetBody(
                Text(P("signature.card"), "heading"),
                Text(P("card.detail"), "muted"),
                fields,
                Buttons(ButtonFor(P("common.cancel"), () => Close(null)), ButtonFor(P("link.insert"), () =>
                {
                    var filled = new BusinessCard { Name = V(name), Role = V(role), Company = V(company), Phone = V(phone), Email = V(email), Website = V(site), Address = V(address) };
                    bool empty = (filled.Name + filled.Role + filled.Company + filled.Phone + filled.Email + filled.Website + filled.Address).Length == 0;
                    Close(empty ? null : filled);
                }, accent: true)));
            Opened += (_, _) => role.Focus();
        }
    }
}
