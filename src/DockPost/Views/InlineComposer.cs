using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.LogicalTree;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using DockPost.Editor;
using DockPost.Engine;
using DockPost.Mail;
using DockStudio.Core.Localization;
using MimeKit;
using static DockPost.Text;
using static DockPost.Views.EditorTools;
using UiTextBlock = Avalonia.Controls.TextBlock;

namespace DockPost.Views
{
    /// <summary>
    /// Scrittura di un messaggio, nel riquadro di lettura o in una finestra: barra di formattazione (editor ricco),
    /// opzioni (bozza, Ccn, testo normale, importanza, conferma di lettura), pulsante Invia accanto a Da/A/Cc,
    /// oggetto, testo e, per risposte e inoltri, l'originale citato sotto.
    /// </summary>
    public sealed class InlineComposer : Border
    {
        private const long AttachmentWarning = 20L * 1024 * 1024;

        private readonly MailSession _mail;
        private readonly Draft _draft;
        private readonly RichTextEditor _editor = new() { MinHeight = 160, PasteFormatted = true, MaxNewImageWidth = 640 };
        private readonly ComboBox _from = new() { HorizontalAlignment = HorizontalAlignment.Stretch, BorderThickness = new Thickness(0), Background = Brushes.Transparent };
        private readonly RecipientField _to = new(T("compose.to")) { Placeholder = T("compose.toHint") };
        private readonly RecipientField _cc = new(T("compose.cc"));
        private readonly RecipientField _bcc = new(T("compose.bcc"));
        private readonly TextBox _subject = new() { BorderThickness = new Thickness(0, 0, 0, 1), Background = Brushes.Transparent };
        private readonly WrapPanel _attachments = new();
        private readonly UiTextBlock _status = new() { Classes = { "muted" }, TextWrapping = TextWrapping.Wrap, FontSize = 12 };
        private readonly Button _send = new();
        private readonly ComboBox _font = new() { Width = 140 };
        private readonly ComboBox _size = new() { Width = 64 };
        private readonly ToggleButton _bold = new(), _italic = new(), _underline = new(), _strike = new();
        private readonly ToggleButton _copyFormat = new();
        private DateTime _copyFormatAt;
        private readonly ToggleButton _bullets = new(), _numbers = new();
        private readonly ToggleButton _left = new(), _center = new(), _right = new();
        private readonly ToggleButton _showBcc = new(), _plain = new(), _high = new(), _low = new(), _receipt = new();
        private readonly UiTextBlock _words = new() { Classes = { "muted" }, FontSize = 12, VerticalAlignment = VerticalAlignment.Center };
        private readonly Control _bccRow;
        private readonly WrapPanel _formatBar;
        private readonly RecipientSuggest _toSuggest, _ccSuggest, _bccSuggest;
        private AddressBook? _addressBook;
        private bool _updatingBar;
        private bool _dirty;
        private string? _signatureId;
        private string _signatureAsInserted = "";
        private bool _sent;

        public InlineComposer(MailSession mail, Draft draft, bool inWindow = false)
        {
            _mail = mail;
            _draft = draft;
            this.Bind(BackgroundProperty, this.GetResourceObservable("DockSurface"));

            RichDocument document;
            if (draft.Reopened)
            {
                // bozza riaperta dalle Bozze: il testo com'era, con la firma già dentro e le sue immagini
                document = draft.HtmlBody != null
                    ? HtmlPaste.ToDocument(draft.HtmlBody, draft.InlineImages.ToDictionary(i => "cid:" + i.ContentId, i => (i.Data, i.ContentType, i.Name), StringComparer.OrdinalIgnoreCase))
                    : RichDocument.FromPlainText(draft.Body);
                // la conversione HTML nasce per le firme e segna tutto come firma: qui è il testo del messaggio,
                // che il menu Firma non deve sostituire
                foreach (var p in document.Paras) p.Signature = false;
                _signatureAsInserted = "\0riaperta"; // cambiando account la firma non si aggiunge
            }
            else
            {
                document = RichDocument.FromPlainText(draft.Body);
                var signature = mail.Signatures.For(mail.Accounts.Find(draft.AccountId), draft.IsResponse);
                document.SetSignature(signature?.ToDocument());
                SignatureApplied(signature, document);
            }
            _editor.Document = document;
            _editor.SetCaret(new Pos(0, 0));
            _editor.TextChanged += () => { _dirty = true; _words.Text = F("compose.words", _editor.Document.WordCount); };
            _editor.SelectionChanged += UpdateBar;
            // incollando da una mail o da una pagina arrivano formattazione e immagini (le immagini possono richiedere qualche secondo)
            _editor.PastingFormatted += busy => _status.Text = busy ? T("compose.pasting") : null;
            _editor.CopyingFormatChanged += () =>
            {
                _copyFormat.IsChecked = _editor.CopyingFormat;
                _status.Text = _editor.CopyingFormat ? T("compose.copyingFormat") : null;
            };
            _editor.PasteFoundNothing += () => _status.Text = T("compose.pasteNothing");
            _words.Text = F("compose.words", _editor.Document.WordCount);

            _from.ItemsSource = mail.Accounts.Items.Select(a => a.Title).ToList();
            _from.SelectedIndex = Math.Max(0, mail.Accounts.Items.ToList().FindIndex(a => a.Id == draft.AccountId));
            _from.SelectionChanged += (_, _) => AccountChanged();
            _to.Text = draft.To;
            _cc.Text = draft.Cc;
            _bcc.Text = draft.Bcc;
            _subject.Text = draft.Subject;
            // Avalonia avvisa dopo, anche per il testo messo qui sopra: conta solo quello che cambia davvero
            var subject = _subject.Text ?? "";
            _subject.TextChanged += (_, _) => { if ((_subject.Text ?? "") != subject) _dirty = true; };
            foreach (var field in new[] { _to, _cc, _bcc })
            {
                var initial = field.Text;
                field.Changed += () => { if (field.Text != initial) _dirty = true; };
            }

            _formatBar = BuildFormatBar();
            var options = BuildOptionsBar(inWindow);

            // Invia a sinistra, accanto a Da/A/Cc
            _send.Content = new StackPanel
            {
                Spacing = 4, HorizontalAlignment = HorizontalAlignment.Center,
                Children = { Icons.Glyph(Icons.Send, 22, new SolidColorBrush(AppInfo.Accent)), new UiTextBlock { Text = T("compose.send"), HorizontalAlignment = HorizontalAlignment.Center } },
            };
            _send.Width = 72;
            _send.VerticalAlignment = VerticalAlignment.Stretch;
            _send.HorizontalContentAlignment = HorizontalAlignment.Center;
            _send.VerticalContentAlignment = VerticalAlignment.Center;
            _send.Click += async (_, _) => await Send();

            var fields = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,64,*"), RowDefinitions = new RowDefinitions("Auto,Auto,Auto,Auto"), ColumnSpacing = 10, RowSpacing = 6 };
            Grid.SetRowSpan(_send, 3);
            fields.Children.Add(_send);
            void Field(int row, string label, Control box, bool button = true)
            {
                Control l = button
                    ? new Button { Content = label, HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Center, Padding = new Thickness(4, 4) }
                    : new UiTextBlock { Text = label, Classes = { "muted" }, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Right };
                if (l is Button b) b.Click += (_, _) =>
                    (box as TextBox ?? box.GetLogicalDescendants().OfType<TextBox>().FirstOrDefault() as InputElement ?? box)?.Focus();
                Grid.SetRow(l, row); Grid.SetColumn(l, 1);
                Grid.SetRow(box, row); Grid.SetColumn(box, 2);
                fields.Children.Add(l);
                fields.Children.Add(box);
            }
            Field(0, T("compose.from"), _from);
            // suggerimenti degli indirizzi già usati sotto A, Cc e Ccn
            _toSuggest = new RecipientSuggest(_to, AddressBookFor);
            _ccSuggest = new RecipientSuggest(_cc, AddressBookFor);
            _bccSuggest = new RecipientSuggest(_bcc, AddressBookFor);
            Field(1, T("compose.to"), _toSuggest);
            var ccRow = new Grid { ColumnDefinitions = new ColumnDefinitions("*") };
            ccRow.Children.Add(_ccSuggest);
            Field(2, T("compose.cc"), ccRow);
            var bccBox = new Grid();
            bccBox.Children.Add(_bccSuggest);
            Field(3, T("compose.bcc"), bccBox);
            _bccRow = bccBox;
            foreach (var c in fields.Children.Where(c => Grid.GetRow(c) == 3)) c.IsVisible = !string.IsNullOrWhiteSpace(draft.Bcc);
            _showBcc.IsChecked = !string.IsNullOrWhiteSpace(draft.Bcc);
            _showBcc.IsCheckedChanged += (_, _) =>
            {
                foreach (var c in fields.Children.Where(c => Grid.GetRow(c) == 3)) c.IsVisible = _showBcc.IsChecked == true;
            };
            _ = new RecipientGroup(_to, _cc, _bcc, () => _showBcc.IsChecked == true, show => _showBcc.IsChecked = show);
            if (mail.Accounts.Items.Count < 2) _from.IsEnabled = false;

            var subjectRow = new Grid { ColumnDefinitions = new ColumnDefinitions("146,*"), ColumnSpacing = 10, Margin = new Thickness(0, 6, 0, 0) };
            var subjectLabel = new UiTextBlock { Text = T("compose.subject"), Classes = { "muted" }, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Right };
            Grid.SetColumn(_subject, 1);
            subjectRow.Children.Add(subjectLabel);
            subjectRow.Children.Add(_subject);

            foreach (var path in draft.Attachments) AddAttachmentChip(path, null);
            foreach (var carried in draft.CarriedAttachments) AddAttachmentChip(null, carried.Name);
            _attachments.Margin = new Thickness(156, 6, 0, 0);

            var body = new StackPanel { Spacing = 0, Margin = new Thickness(0, 10, 0, 0) };
            body.Children.Add(new Border { Child = _editor, Padding = new Thickness(4, 6), MinHeight = 180 });
            if (draft.QuotedHtml != null)
            {
                // l'originale, come verrà citato sotto il testo
                var quoted = new StackPanel { Spacing = 8, Margin = new Thickness(4, 8, 4, 16) };
                var original = Blocks.FromHtml(draft.QuotedHtml, cid => draft.InlineImages.FirstOrDefault(i => i.ContentId == cid).Data);
                void Quote()
                {
                    bool dark = ActualThemeVariant == Avalonia.Styling.ThemeVariant.Dark;
                    quoted.Children.Clear();
                    ReadingPane.Fill(quoted, original, new ReadingPane.Look(dark, MailColors.Page(dark), true), loadImages: false, default);
                }
                Quote();
                ActualThemeVariantChanged += (_, _) => Quote();
                body.Children.Add(quoted);
            }

            var scroll = new ScrollViewer { Content = body, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
            var top = new StackPanel { Spacing = 6 };
            top.Children.Add(new Border { Child = _formatBar, Classes = { "card" }, Padding = new Thickness(6, 4) });
            top.Children.Add(options);
            top.Children.Add(fields);
            top.Children.Add(subjectRow);
            top.Children.Add(_attachments);
            var layout = new DockPanel { Margin = new Thickness(14, 10, 14, 6) };
            DockPanel.SetDock(top, Dock.Top);
            DockPanel.SetDock(_status, Dock.Bottom);
            layout.Children.Add(top);
            layout.Children.Add(_status);
            layout.Children.Add(scroll);
            Child = layout;

            AddHandler(KeyDownEvent, async (_, e) =>
            {
                if (e.Key == Key.Enter && e.KeyModifiers.HasFlag(KeyModifiers.Control)) { e.Handled = true; await Send(); }
                if (e.Key == Key.S && e.KeyModifiers.HasFlag(KeyModifiers.Control)) { e.Handled = true; await SaveDraft(); }
            }, Avalonia.Interactivity.RoutingStrategies.Tunnel);
            _dirty = false;
            UpdateBar();
        }

        /// <summary>Scrittura chiusa: true se il messaggio è partito.</summary>
        public event Action<bool>? Closed;

        /// <summary>Chiede di continuare in una finestra separata.</summary>
        public event Action? PopOut;

        public Draft Draft => _draft;

        internal RichDocument DocumentForChecks => _editor.Document;
        internal bool PastesFormattedForChecks => _editor.PasteFormatted;

        public bool HasWork => _dirty && !_sent;

        public void FocusFirst()
        {
            if (_to.IsBlank) _to.Box.Focus();
            else _editor.Focus();
        }

        // ---- Barre ----------------------------------------------------------------------------------------

        private WrapPanel BuildFormatBar()
        {
            _font.ItemsSource = Fonts;
            _font.SelectedIndex = 0;
            _font.SelectionChanged += (_, _) => { if (!_updatingBar && _font.SelectedItem is string f) { _editor.SetFont(f == _editor.DefaultFont ? null : f); _editor.Focus(); } };
            _size.ItemsSource = Sizes.Select(s => s.ToString(Languages.Culture)).ToList();
            _size.SelectedIndex = Array.IndexOf(Sizes, 11.0);
            _size.SelectionChanged += (_, _) =>
            {
                if (_updatingBar || _size.SelectedIndex < 0) return;
                var size = Sizes[_size.SelectedIndex];
                _editor.SetSize(Math.Abs(size - _editor.DefaultSize) < 0.01 ? null : size);
                _editor.Focus();
            };

            var color = new Button { Content = Icons.Label(Icons.FontColor, null, dropDown: true), Padding = new Thickness(7, 5), Background = Brushes.Transparent, BorderThickness = new Thickness(0) };
            ToolTip.SetTip(color, T("format.color"));
            color.Flyout = ColorFlyout(_editor, Palette, c => _editor.SetColor(c));
            var highlight = new Button { Content = Icons.Label(Icons.Highlight, null, dropDown: true), Padding = new Thickness(7, 5), Background = Brushes.Transparent, BorderThickness = new Thickness(0) };
            ToolTip.SetTip(highlight, T("format.highlight"));
            highlight.Flyout = ColorFlyout(_editor, HighlightPalette, c => _editor.SetHighlight(c));

            var signature = Flat(Icons.Signature, T("compose.signature"), null, dropDown: true);
            signature.Flyout = new MainWindow.FilledMenuFlyout(FillSignatureMenu);

            var wrap = new WrapPanel { Orientation = Orientation.Horizontal, ItemSpacing = 2, LineSpacing = 2 };
            foreach (var c in new Control[]
                     {
                         Flat(Icons.PasteValues, T("edit.pasteValues"), T("edit.pasteValuesTip"), async () => { _editor.Focus(); await _editor.PasteValuesAsync(); }),
                         CopyFormatButton(), Separator(),
                         _font, _size, Separator(),
                         Toggle(_bold, Icons.Bold, T("format.bold"), () => { _editor.ToggleBold(); _editor.Focus(); }),
                         Toggle(_italic, Icons.Italic, T("format.italic"), () => { _editor.ToggleItalic(); _editor.Focus(); }),
                         Toggle(_underline, Icons.Underline, T("format.underline"), () => { _editor.ToggleUnderline(); _editor.Focus(); }),
                         Toggle(_strike, "S̶", T("format.strike"), () => { _editor.ToggleStrike(); _editor.Focus(); }),
                         color, highlight, Separator(),
                         Toggle(_bullets, Icons.Bullets, T("format.bullets"), () => { _editor.ToggleList(ListKind.Bullet); _editor.Focus(); }),
                         Toggle(_numbers, "1.", T("format.numbers"), () => { _editor.ToggleList(ListKind.Number); _editor.Focus(); }),
                         Flat("⇤", null, T("format.outdent"), () => { _editor.Indent(-1); _editor.Focus(); }),
                         Flat("⇥", null, T("format.indent"), () => { _editor.Indent(1); _editor.Focus(); }),
                         Separator(),
                         Toggle(_left, Icons.AlignLeft, T("format.left"), () => { _editor.SetAlign(TextAlignment.Left); _editor.Focus(); }),
                         Toggle(_center, Icons.AlignCenter, T("format.center"), () => { _editor.SetAlign(TextAlignment.Center); _editor.Focus(); }),
                         Toggle(_right, Icons.AlignRight, T("format.right"), () => { _editor.SetAlign(TextAlignment.Right); _editor.Focus(); }),
                         Flat(Icons.ClearFormat, null, T("format.clear"), () => { _editor.ClearFormatting(); _editor.Focus(); }),
                         Separator(),
                         Flat(Icons.Attach, T("compose.attachFile"), null, async () => await PickAttachments()),
                         Flat(Icons.Link, T("compose.link"), null, async () => await InsertLink()),
                         Flat(Icons.Picture, T("compose.pictures"), null, async () => await InsertPicture()),
                         signature,
                         Flat(Icons.Calendar, T("compose.dateTime"), null, () => { _editor.InsertText(DateTime.Now.ToString("f", Languages.Culture)); _editor.Focus(); }),
                         Separator(),
                         _words,
                     })
            {
                if (c is ComboBox) c.Margin = new Thickness(0, 0, 4, 0);
                c.VerticalAlignment = VerticalAlignment.Center;
                wrap.Children.Add(c);
            }
            _words.Text = F("compose.words", 0);
            _words.Margin = new Thickness(6, 0);
            return wrap;
        }

        /// <summary>Copia formato: un clic vale per una selezione, il doppio clic finché non si preme Esc o si rifà clic.</summary>
        private ToggleButton CopyFormatButton()
        {
            Toggle(_copyFormat, "", T("edit.copyFormatTip"), () =>
            {
                bool second = DateTime.UtcNow - _copyFormatAt < TimeSpan.FromMilliseconds(500);
                _copyFormatAt = DateTime.UtcNow;
                if (!_editor.CopyingFormat) _editor.CopyFormat();
                else if (second) _editor.CopyFormat(keep: true);
                else _editor.StopCopyingFormat();
                _copyFormat.IsChecked = _editor.CopyingFormat;
                _editor.Focus();
            });
            _copyFormat.Content = new StackPanel
            {
                Orientation = Orientation.Horizontal, Spacing = 6,
                Children = { Icons.Brush(15), new UiTextBlock { Text = T("edit.copyFormat"), VerticalAlignment = VerticalAlignment.Center } },
            };
            return _copyFormat;
        }

        internal ToggleButton CopyFormatForChecks => _copyFormat;
        internal RichTextEditor EditorForChecks => _editor;

        private Control BuildOptionsBar(bool inWindow)
        {
            var save = Flat(Icons.Save, T("compose.saveDraft"), "Ctrl+S", async () => await SaveDraft());
            _showBcc.Content = Icons.Label(Icons.Contact, T("compose.bcc"));
            _plain.Content = T("compose.plainText");
            _high.Content = Icons.Glyph(Icons.Important, 13, new SolidColorBrush(Color.Parse("#D9480F")));
            _low.Content = Icons.Glyph(Icons.Down, 13, new SolidColorBrush(Color.Parse("#1A5FB4")));
            _receipt.Content = T("compose.readReceipt");
            foreach (var t in new[] { _showBcc, _plain, _high, _low, _receipt })
            {
                t.Padding = new Thickness(7, 4);
                t.Background = Brushes.Transparent;
                t.BorderThickness = new Thickness(0);
            }
            ToolTip.SetTip(_plain, T("compose.plainTextTip"));
            ToolTip.SetTip(_high, T("compose.importanceHigh"));
            ToolTip.SetTip(_low, T("compose.importanceLow"));
            ToolTip.SetTip(_receipt, T("compose.readReceiptTip"));
            _high.IsChecked = _draft.Importance == MessageImportance.High;
            _low.IsChecked = _draft.Importance == MessageImportance.Low;
            _receipt.IsChecked = _draft.RequestReadReceipt;
            _plain.IsChecked = _draft.PlainTextOnly;
            _high.IsCheckedChanged += (_, _) => { if (_high.IsChecked == true) _low.IsChecked = false; };
            _low.IsCheckedChanged += (_, _) => { if (_low.IsChecked == true) _high.IsChecked = false; };
            _plain.IsCheckedChanged += (_, _) => _formatBar.IsEnabled = _plain.IsChecked != true;

            var discard = Flat(Icons.Discard, T("compose.discardShort"), null, async () => await Discard());
            var popOut = Flat(Icons.OpenWindow, T("compose.popOut"), null, () => PopOut?.Invoke());
            popOut.IsVisible = !inWindow;

            var row = new DockPanel();
            var right = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 2 };
            right.Children.Add(discard);
            right.Children.Add(popOut);
            DockPanel.SetDock(right, Dock.Right);
            var left = new WrapPanel();
            foreach (var c in new Control[] { save, _showBcc, _plain, _high, _low, _receipt }) left.Children.Add(c);
            row.Children.Add(right);
            row.Children.Add(left);
            return row;
        }

        /// <summary>Accende i pulsanti della barra secondo lo stile al cursore.</summary>
        /// <summary>La rubrica si prepara la prima volta che serve, poi resta per tutta la scrittura.</summary>
        private AddressBook? AddressBookFor()
        {
            if (_addressBook != null) return _addressBook;
            try { _addressBook = _mail.Store.AddressBook(_mail.Accounts.Items.Select(a => a.Email)); }
            catch { _addressBook = null; }
            return _addressBook;
        }

        /// <summary>Per i controlli automatici: scrive nel campo A e restituisce i suggerimenti.</summary>
        internal void SuggestToForChecks(string text)
        {
            _to.Box.Focus();
            _to.Box.Text = text;
            _to.Box.CaretIndex = text.Length;
        }

        internal IReadOnlyList<Contact> ToSuggestionsForChecks => _toSuggest.Shown;

        internal void AcceptToSuggestionForChecks() => _toSuggest.Accept();

        internal string ToText => _to.Text;
        internal IReadOnlyList<RecipientField> RecipientFieldsForChecks => new[] { _to, _cc, _bcc };

        private void UpdateBar()
        {
            _updatingBar = true;
            try
            {
                var s = _editor.CurrentStyle;
                _bold.IsChecked = _editor.SelectionAll(x => x.Bold);
                _italic.IsChecked = _editor.SelectionAll(x => x.Italic);
                _underline.IsChecked = _editor.SelectionAll(x => x.Underline);
                _strike.IsChecked = _editor.SelectionAll(x => x.Strike);
                var p = _editor.CurrentParagraph;
                _bullets.IsChecked = p.List == ListKind.Bullet;
                _numbers.IsChecked = p.List == ListKind.Number;
                _left.IsChecked = p.Align == TextAlignment.Left;
                _center.IsChecked = p.Align == TextAlignment.Center;
                _right.IsChecked = p.Align == TextAlignment.Right;
                _font.SelectedItem = Fonts.Contains(s.Font ?? _editor.DefaultFont) ? s.Font ?? _editor.DefaultFont : null;
                _size.SelectedIndex = Array.IndexOf(Sizes, s.Size ?? _editor.DefaultSize);
            }
            finally { _updatingBar = false; }
        }

        // ---- Contenuti ------------------------------------------------------------------------------------

        private void AddAttachmentChip(string? path, string? carriedName)
        {
            var name = carriedName ?? Path.GetFileName(path!);
            var chip = new Border
            {
                CornerRadius = new CornerRadius(6), Padding = new Thickness(8, 3), Margin = new Thickness(0, 0, 6, 6),
                Background = new SolidColorBrush(AppInfo.Accent, 0.12),
            };
            var remove = new Button { Content = "✕", Padding = new Thickness(6, 0), Background = Brushes.Transparent, FontSize = 11 };
            remove.Click += (_, _) =>
            {
                if (path != null) _draft.Attachments.Remove(path);
                else _draft.CarriedAttachments.RemoveAll(c => c.Name == carriedName);
                _attachments.Children.Remove(chip);
                _dirty = true;
            };
            string size = path != null && File.Exists(path) ? ReadingPane.FormatSize(new FileInfo(path).Length) :
                carriedName != null ? ReadingPane.FormatSize(_draft.CarriedAttachments.First(c => c.Name == carriedName).Data.Length) : "";
            chip.Child = new StackPanel
            {
                Orientation = Orientation.Horizontal, Spacing = 4,
                Children = { Icons.Glyph(Icons.Attach, 12), new UiTextBlock { Text = $"{name}  ({size})", VerticalAlignment = VerticalAlignment.Center }, remove },
            };
            _attachments.Children.Add(chip);
        }

        private IStorageProvider? Storage => TopLevel.GetTopLevel(this)?.StorageProvider;

        private async Task PickAttachments()
        {
            if (Storage is not { } storage) return;
            var files = await storage.OpenFilePickerAsync(new FilePickerOpenOptions { AllowMultiple = true, Title = T("compose.attachFile") });
            foreach (var f in files)
            {
                var path = f.TryGetLocalPath();
                if (path == null || _draft.Attachments.Contains(path)) continue;
                _draft.Attachments.Add(path);
                AddAttachmentChip(path, null);
                _dirty = true;
            }
        }

        private async Task InsertPicture()
        {
            if (Storage is not { } storage) return;
            foreach (var (data, name, type) in await PickPictures(storage, 10 * 1024 * 1024, () => _status.Text = T("compose.pictureTooBig")))
                _editor.InsertImage(data, name, type);
            _editor.Focus();
        }

        private async Task InsertLink()
        {
            var window = TopLevel.GetTopLevel(this) as Window;
            if (window == null) return;
            var dialog = new LinkWindow();
            var result = await dialog.ShowDialog<(string Url, string Text)?>(window);
            if (result is { } r) _editor.InsertLink(r.Url, r.Text);
            _editor.Focus();
        }

        // ---- Firma ----------------------------------------------------------------------------------------

        private void SignatureApplied(Signature? signature, RichDocument document)
        {
            _signatureId = signature?.Id;
            _signatureAsInserted = SignatureList.Fingerprint(document.SignatureParas);
        }

        private void UseSignature(Signature? signature)
        {
            _editor.SetSignature(signature?.ToDocument());
            SignatureApplied(signature, _editor.Document);
        }

        /// <summary>Cambiando account cambia la firma, a meno che nel messaggio sia stata ritoccata o tolta a mano.</summary>
        private void AccountChanged()
        {
            if (SignatureList.Fingerprint(_editor.Document.SignatureParas) != _signatureAsInserted) return;
            var signature = _mail.Signatures.For(CurrentAccount(), _draft.IsResponse);
            if (signature?.Id != _signatureId) UseSignature(signature);
        }

        /// <summary>Le firme salvate, nessuna, e Firme… per crearle e modificarle.</summary>
        private void FillSignatureMenu(MenuFlyout menu)
        {
            void Add(string text, bool current, Action action)
            {
                var item = new MenuItem { Header = text, Icon = current ? Icons.Glyph(Icons.CheckMark, 12) : null };
                item.Click += (_, _) => action();
                menu.Items.Add(item);
            }
            bool any = _editor.Document.SignatureParas.Any();
            foreach (var signature in _mail.Signatures.Items)
                Add(signature.Name, any && signature.Id == _signatureId, () => { UseSignature(signature); _editor.Focus(); });
            if (_mail.Signatures.Items.Count > 0)
            {
                Add(T("info.noSignature"), !any, () => { UseSignature(null); _editor.Focus(); });
                menu.Items.Add(new Separator());
            }
            Add(T("info.signatureButton"), false, async () =>
            {
                if (TopLevel.GetTopLevel(this) is not Window owner) return;
                var window = new SignatureWindow(_mail, CurrentAccount()?.Id);
                await window.ShowDialog(owner);
                // chi crea qui la sua prima firma la vuole anche in questo messaggio
                if (window.Saved) AccountChanged();
                _editor.Focus();
            });
        }

        private Account? CurrentAccount()
        {
            var accounts = _mail.Accounts.Items;
            return _from.SelectedIndex >= 0 && _from.SelectedIndex < accounts.Count ? accounts[_from.SelectedIndex] : accounts.FirstOrDefault();
        }

        /// <summary>Raccoglie quello che è scritto nella bozza.</summary>
        private void Collect()
        {
            if (CurrentAccount() is { } a) _draft.AccountId = a.Id;
            _draft.To = _to.Text;
            _draft.Cc = _cc.Text;
            _draft.Bcc = _bcc.Text;
            _draft.Subject = _subject.Text ?? "";
            _draft.Body = _editor.Document.ToPlainText();
            _draft.PlainTextOnly = _plain.IsChecked == true;
            _draft.Importance = _high.IsChecked == true ? MessageImportance.High : _low.IsChecked == true ? MessageImportance.Low : MessageImportance.Normal;
            _draft.RequestReadReceipt = _receipt.IsChecked == true;
            // le immagini del testo: quelle nuove dell'editor più quelle dell'originale citato
            var images = new List<(string, string, byte[], string)>();
            _draft.HtmlBody = _editor.Document.ToHtml(_editor.DefaultFont, _editor.DefaultSize, images);
            var quotedImages = _draft.InlineImages.Where(i => _draft.QuotedHtml?.Contains("cid:" + i.ContentId) == true).ToList();
            _draft.InlineImages.Clear();
            _draft.InlineImages.AddRange(quotedImages);
            _draft.InlineImages.AddRange(images);
        }

        /// <summary>Salva la bozza se c'è qualcosa di nuovo (lasciando una bozza riaperta, come Outlook).</summary>
        public async Task SaveIfChanged()
        {
            if (HasWork) await SaveDraft();
        }

        private async Task SaveDraft()
        {
            Collect();
            _status.Text = T("compose.saving");
            try
            {
                await _mail.SaveDraftAsync(_draft, CancellationToken.None);
                _dirty = false;
                _status.Text = F("compose.saved", DateTime.Now.ToString("t", Languages.Culture));
            }
            catch (Exception ex) { _status.Text = F("compose.saveFailed", MainWindow.Explain(ex)); }
        }

        private async Task Discard()
        {
            if (HasWork && TopLevel.GetTopLevel(this) is Window owner)
            {
                var confirm = new ConfirmWindow(T("compose.discardTitle"), T("compose.discardBody"), T("compose.discard"));
                if (!await confirm.ShowDialog<bool>(owner)) return;
            }
            await _mail.DiscardDraftAsync(_draft);
            _sent = false;
            _dirty = false;
            Closed?.Invoke(false);
        }

        private async Task Send()
        {
            if (!_send.IsEnabled) return;
            Collect();
            if (string.IsNullOrWhiteSpace(_draft.To + _draft.Cc + _draft.Bcc)) { _status.Text = T("compose.noRecipients"); return; }
            try { Composer.ParseAddresses(_draft.To); Composer.ParseAddresses(_draft.Cc); Composer.ParseAddresses(_draft.Bcc); }
            catch (AddressException ex) { _status.Text = F("compose.badAddress", ex.Address); return; }
            var owner = TopLevel.GetTopLevel(this) as Window;
            if (string.IsNullOrWhiteSpace(_draft.Subject) && owner != null)
            {
                var confirm = new ConfirmWindow(T("compose.noSubjectTitle"), T("compose.noSubjectBody"), T("compose.send"));
                if (!await confirm.ShowDialog<bool>(owner)) return;
            }
            long total = _draft.Attachments.Where(File.Exists).Sum(p => new FileInfo(p).Length) + _draft.CarriedAttachments.Sum(c => (long)c.Data.Length);
            if (total > AttachmentWarning && owner != null)
            {
                var confirm = new ConfirmWindow(T("compose.bigTitle"), F("compose.bigBody", ReadingPane.FormatSize(total)), T("compose.send"));
                if (!await confirm.ShowDialog<bool>(owner)) return;
            }
            _send.IsEnabled = false;
            _status.Text = T("compose.sending");
            try
            {
                await _mail.SendAsync(_draft, CancellationToken.None);
                _sent = true;
                Closed?.Invoke(true);
            }
            catch (Exception ex)
            {
                _status.Text = F("compose.failed", MainWindow.Explain(ex));
                _send.IsEnabled = true;
            }
        }

        // ---- Per i controlli automatici ------------------------------------------------------------------
        internal RichTextEditor Editor => _editor;
        internal void CollectForChecks() => Collect();
        internal void ChooseAccountForChecks(int index) => _from.SelectedIndex = index;
        internal void FillSignatureMenuForChecks(MenuFlyout menu) => FillSignatureMenu(menu);
    }

    /// <summary>Inserimento di un link: indirizzo e testo da mostrare.</summary>
    public sealed class LinkWindow : DockStudio.UI.Windows.DockWindow
    {
        public LinkWindow() : base(AppInfo.Branding)
        {
            Title = DockPost.Text.T("compose.link");
            Icon = AppInfo.Icon;
            var url = new TextBox { PlaceholderText = "https://" };
            var text = new TextBox { PlaceholderText = DockPost.Text.T("link.textHint") };
            var error = Text("", "error");
            error.IsVisible = false;
            void Ok()
            {
                var value = (url.Text ?? "").Trim();
                if (!value.Contains("://") && !value.StartsWith("mailto:", StringComparison.OrdinalIgnoreCase))
                    value = value.Contains('@') && !value.Contains('/') ? "mailto:" + value : "https://" + value;
                if (Engine.Blocks.SafeLink(value) == null) { error.Text = DockPost.Text.T("link.invalid"); error.IsVisible = true; return; }
                Close(((string, string)?)(value, (text.Text ?? "").Trim()));
            }
            url.KeyDown += (_, e) => { if (e.Key == Key.Enter) Ok(); };
            SetBody(
                Text(DockPost.Text.T("compose.link"), "heading"),
                Text(DockPost.Text.T("link.address"), "muted"), url,
                Text(DockPost.Text.T("link.text"), "muted"), text,
                error,
                Buttons(ButtonFor(DockPost.Text.T("common.cancel"), () => Close(null)), ButtonFor(DockPost.Text.T("link.insert"), Ok, accent: true)));
            Opened += (_, _) => url.Focus();
        }
    }
}
