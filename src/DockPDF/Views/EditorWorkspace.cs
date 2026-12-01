using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using DockPDF.Engine;
using SkiaSharp;
using static DockPDF.Text;

namespace DockPDF.Views
{
    /// <summary>Stile corrente per le modifiche nuove (e per quella selezionata).</summary>
    public sealed record EditStyle
    {
        public Argb Color { get; init; } = Argb.FromRgb(0x1D, 0x1F, 0x24);
        public double FontSize { get; init; } = 12;
        public FontFamilyKind Family { get; init; } = FontFamilyKind.Sans;
        public bool Bold { get; init; }
        public bool Italic { get; init; }
        public double StrokeWidth { get; init; } = 2;
        public Argb Highlight { get; init; } = new(0x80FFE14D);
    }

    /// <summary>Come si adatta lo zoom alla finestra.</summary>
    public enum FitMode
    {
        None,
        Width,
        Page,
    }

    /// <summary>Il testo selezionato con il mouse: pagina e caratteri (inizio compreso, fine compresa).</summary>
    public sealed record TextSelection(int Page, int Start, int End, IReadOnlyList<PageRect> Boxes);

    /// <summary>
    /// Il documento aperto in una scheda: le pagine del PDF da leggere (una sotto l'altra, una alla volta o a due a
    /// due), con la ricerca, la selezione del testo, i link e gli strumenti per scrivere, correggere il testo,
    /// evidenziare, coprire, disegnare, aggiungere immagini e firme, compilare i moduli e firmare digitalmente.
    /// Le modifiche restano separate (spostabili, annullabili) finché non si salva.
    /// </summary>
    public sealed partial class EditorWorkspace : Workspace
    {
        private static readonly Argb[] Swatches =
        {
            Argb.FromRgb(0x1D, 0x1F, 0x24), Argb.FromRgb(0x1B, 0x2A, 0x6B), Argb.FromRgb(0x1E, 0x6F, 0xE0),
            Argb.FromRgb(0xD3, 0x2F, 0x2F), Argb.FromRgb(0x2E, 0x7D, 0x32), Argb.FromRgb(0xF5, 0x9E, 0x0B),
        };

        private static readonly double[] FontSizes = { 8, 9, 10, 11, 12, 14, 16, 18, 20, 24, 28, 32, 40, 48, 64 };
        private static readonly double[] StrokeWidths = { 0.75, 1, 1.5, 2, 3, 4, 6, 8 };

        /// <summary>Zoom 100%: la pagina grande come sulla carta (1 punto = 1/72 di pollice, lo schermo a 96).</summary>
        public const double ActualSize = 96.0 / 72.0;

        private readonly List<EditItem> _items = new();
        private readonly Stack<Snapshot> _undo = new();
        private readonly Dictionary<int, IReadOnlyList<PdfTextBlock>> _blocks = new();
        private readonly Dictionary<int, IReadOnlyList<PdfPageImage>> _images = new();
        private readonly Dictionary<string, string> _fieldValues = new(StringComparer.Ordinal);
        private readonly Dictionary<string, string> _fieldOriginal = new(StringComparer.Ordinal);
        private IReadOnlyList<FormField> _fields = Array.Empty<FormField>();

        private readonly PageLayoutPanel _pagesPanel = new() { HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(24, 20, 24, 28) };
        private readonly ScrollViewer _scroller = new() { HorizontalScrollBarVisibility = ScrollBarVisibility.Auto };
        private readonly StackPanel _styleBar = new() { Orientation = Orientation.Horizontal, Spacing = 6 };
        private readonly Border _styleHost;
        private readonly ComboBox _size = new() { Width = 86 };
        private readonly ComboBox _family = new() { Width = 170 };
        private readonly ToggleButton _bold = new() { Content = "G", FontWeight = FontWeight.Bold, Padding = new Thickness(10, 5) };
        private readonly ToggleButton _italic = new() { Content = "C", FontStyle = FontStyle.Italic, Padding = new Thickness(10, 5) };
        private readonly StackPanel _imageBar = new() { Orientation = Orientation.Horizontal, Spacing = 6, IsVisible = false };
        private readonly StackPanel _fieldBar = new() { Orientation = Orientation.Horizontal, Spacing = 6, IsVisible = false };
        private readonly TextBlock _fieldLabel = new() { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 6, 0) };
        private readonly Button _fieldProps;
        private readonly Button _fieldDelete;
        private readonly Border _notice = new() { IsVisible = false, Padding = new Thickness(12, 8), CornerRadius = new CornerRadius(8), Margin = new Thickness(12, 8, 12, 0) };
        private readonly TextBlock _noticeText = new() { TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center };
        private readonly Button _noticeAction = new() { IsVisible = false };
        private readonly Control _emptyHint;
        private readonly Panel _board;

        private OpenedPdf? _file;
        private bool _syncingStyle;
        private TextBox? _inline;
        private int _inlineIndex = -1;
        private bool _editing;
        private int _currentPage;
        private bool _continuous = true;
        private FitMode _fit = FitMode.Width;
        private IReadOnlyList<PdfMatch> _matches = Array.Empty<PdfMatch>();
        private int _currentMatch = -1;

        // In attesa di essere messi sulla pagina con un clic
        private byte[]? _pendingImage;
        private HandSignature? _pendingSignature;
        private DigitalSignRequest? _digital;

        private sealed record Snapshot(List<EditItem> Items, Dictionary<string, string> Fields, DigitalSignRequest? Digital, List<PdfComment> Comments,
            List<EditableLink> Links, byte[]? Working, List<DesignField> Design);

        public EditorWorkspace(MainWindow main, PdfTool tool) : base(main, tool)
        {
            Margin = new Thickness(0);
            _fieldProps = Ui.Button(T("field.properties"), () => _ = EditSelectedFieldAsync());
            _fieldDelete = Ui.Button(T("field.delete"), () => { if (SelectedFieldId is { } id) DeleteField(id); });
            _styleHost = new Border { Child = BuildStyleBar(), Padding = new Thickness(12, 8), IsVisible = false, BorderThickness = new Thickness(0, 0, 0, 1) };
            _styleHost.Bind(Border.BackgroundProperty, _styleHost.GetResourceObservable("DockSurface"));
            _styleHost.Bind(Border.BorderBrushProperty, _styleHost.GetResourceObservable("DockLine"));
            DockPanel.SetDock(_styleHost, Dock.Top);

            _notice.Child = new DockPanel { Children = { _noticeAction, _noticeText } };
            DockPanel.SetDock(_noticeAction, Dock.Right);
            _noticeAction.Margin = new Thickness(12, 0, 0, 0);
            _notice.Background = new SolidColorBrush(Color.FromArgb(36, 27, 42, 107));
            DockPanel.SetDock(_notice, Dock.Top);

            var open = Ui.Button(T("editor.open"), async () => await PickAsync(), accent: true);
            open.HorizontalAlignment = HorizontalAlignment.Center;
            _emptyHint = DropHint(T(tool == PdfTool.Sign ? "editor.emptySign" : "editor.empty"), open);
            _scroller.Content = _pagesPanel;
            _board = new Panel { Children = { _scroller, _emptyHint } };
            _board.Bind(Panel.BackgroundProperty, _board.GetResourceObservable("DockBackground"));
            _board.ClipToBounds = true;

            Children.Add(_styleHost);
            Children.Add(_notice);
            Children.Add(_board);

            Pick.AcceptDrops(this, p => Pick.IsPdf(p) || (_file != null && Pick.IsImage(p)), files => _ = DroppedAsync(files));
            KeyDown += OnKeyDown;
            _scroller.AddHandler(PointerWheelChangedEvent, OnWheel, Avalonia.Interactivity.RoutingStrategies.Tunnel);
            _scroller.ScrollChanged += (_, _) => TrackCurrentPage();
            _scroller.SizeChanged += (_, e) =>
            {
                if (_file != null && _fit != FitMode.None && Math.Abs(e.NewSize.Width - e.PreviousSize.Width) + Math.Abs(e.NewSize.Height - e.PreviousSize.Height) > 1)
                    ApplyFit();
            };
            SetTool(tool == PdfTool.Sign ? EditTool.Signature : EditTool.Select, ask: false);
            UpdateState();
        }

        // ---- Stato condiviso con le pagine e con la scheda ----------------------------------------------

        public PdfFile Document => _file?.File ?? throw new InvalidOperationException("Nessun PDF aperto");
        public bool HasDocument => _file != null;
        public string? FilePath => _file?.Path;
        public string? FileName => _file?.Name;
        public int PageCount => _file?.PageCount ?? 0;
        internal OpenedPdf? Opened => _file;
        public IReadOnlyList<EditItem> Items => _items;
        public EditTool ActiveTool { get; private set; } = EditTool.Select;
        public EditStyle Style { get; private set; } = new();
        public int? SelectedIndex { get; private set; }
        public int EditingIndex => _inlineIndex;
        public double Zoom { get; private set; } = 1.25;

        /// <summary>Lo zoom come lo mostrano i lettori di PDF: 100% = grandezza reale.</summary>
        public double ZoomPercent => Zoom / ActualSize * 100;

        public FitMode Fit => _fit;
        public PageMode Mode => _pagesPanel.Mode;
        public bool Continuous => _continuous;
        public bool Cover => _pagesPanel.Cover;
        public int CurrentPage => _currentPage;
        public PageRect? DigitalBox => _digital?.Box;
        public int DigitalPage => _digital?.Page ?? -1;
        public TextSelection? Selection { get; private set; }
        public IReadOnlyList<PdfMatch> Matches => _matches;
        public int CurrentMatch => _currentMatch;
        internal ScrollViewer Scroller => _scroller;

        /// <summary>Controlli che galleggiano sopra le pagine (barretta degli strumenti, ricerca), sotto le barre.</summary>
        internal void AddOverlay(Control control) => _board.Children.Add(control);

        internal IEnumerable<EditorPage> Pages => _pagesPanel.Children.OfType<EditorPage>();
        internal IReadOnlyList<FormField> Fields => _fields;
        internal IReadOnlyDictionary<string, string> FieldValues => _fieldValues;
        internal DigitalSignRequest? Digital => _digital;

        /// <summary>Documento aperto, modifiche, salvataggio: la scheda aggiorna titolo e pulsanti.</summary>
        public event Action? StateChanged;

        /// <summary>La pagina in vista è cambiata.</summary>
        public event Action? PageChanged;

        /// <summary>Lo strumento scelto o lo zoom sono cambiati.</summary>
        public event Action? ViewChanged;

        public IReadOnlyList<PdfTextBlock> BlocksOf(int page)
        {
            if (_file == null) return Array.Empty<PdfTextBlock>();
            if (!_blocks.TryGetValue(page, out var blocks))
            {
                try { blocks = _file.File.TextBlocks(page); }
                catch (Exception) { blocks = Array.Empty<PdfTextBlock>(); }
                _blocks[page] = blocks;
            }
            // i blocchi già sostituiti non si propongono di nuovo
            var replaced = _items.OfType<TextReplacement>().Where(r => r.Page == page).Select(r => r.Block).ToHashSet();
            return blocks.Where(b => !replaced.Contains(b)).ToList();
        }

        /// <summary>I link della pagina come sono ora (anche quelli modificati e non ancora salvati).</summary>
        public IReadOnlyList<PdfLink> LinksOf(int page) =>
            _file == null ? Array.Empty<PdfLink>() : _links.Where(l => l.Page == page && l.HasTarget).Select(l => l.ToLink()).ToList();

        /// <summary>Le immagini della pagina che si possono ancora modificare (quelle già cambiate sono modifiche).</summary>
        public IReadOnlyList<PdfPageImage> ImagesOf(int page)
        {
            if (_file == null) return Array.Empty<PdfPageImage>();
            if (!_images.TryGetValue(page, out var images))
            {
                try { images = _file.File.PageImages(page); }
                catch (Exception) { images = Array.Empty<PdfPageImage>(); }
                _images[page] = images;
            }
            var changed = _items.OfType<ImageChange>().Where(c => c.Page == page).Select(c => c.Image.Object).ToHashSet();
            return images.Where(i => !changed.Contains(i.Object)).ToList();
        }

        // ---- Barra dello stile (mentre si modifica) -------------------------------------------------------

        /// <summary>True mentre si modifica: si vede la barra con colore, carattere e spessore.</summary>
        public bool Editing
        {
            get => _editing;
            set
            {
                _editing = value;
                _styleHost.IsVisible = value && _file != null;
                if (!value && ActiveTool is not (EditTool.Select or EditTool.Hand)) SetTool(EditTool.Select, ask: false);
            }
        }

        private Control BuildStyleBar()
        {
            foreach (var color in Swatches)
            {
                var swatch = new Button
                {
                    Width = 24,
                    Height = 24,
                    Padding = new Thickness(0),
                    CornerRadius = new CornerRadius(12),
                    Background = EditDrawing.Brush(color),
                    BorderThickness = new Thickness(1),
                    BorderBrush = Brushes.Gray,
                };
                swatch.Click += (_, _) => ChangeStyle(Style with { Color = color });
                _styleBar.Children.Add(swatch);
            }
            _family.ItemsSource = new[] { T("font.sans"), T("font.serif"), T("font.mono"), T("font.script") };
            _family.SelectedIndex = 0;
            _family.SelectionChanged += (_, _) => { if (!_syncingStyle) ChangeStyle(Style with { Family = (FontFamilyKind)Math.Max(0, _family.SelectedIndex) }); };
            _size.SelectionChanged += (_, _) =>
            {
                if (_syncingStyle || _size.SelectedItem is not string s) return;
                double v = double.Parse(s.Replace(" pt", ""), System.Globalization.CultureInfo.InvariantCulture);
                ChangeStyle(IsTextTool ? Style with { FontSize = v } : Style with { StrokeWidth = v });
            };
            _bold.Click += (_, _) => ChangeStyle(Style with { Bold = _bold.IsChecked == true });
            _italic.Click += (_, _) => ChangeStyle(Style with { Italic = _italic.IsChecked == true });
            ToolTip.SetTip(_bold, T("editor.bold"));
            ToolTip.SetTip(_italic, T("editor.italic"));

            _styleBar.Children.Add(new Border { Width = 8 });
            _styleBar.Children.Add(_size);
            _styleBar.Children.Add(_family);
            _styleBar.Children.Add(_bold);
            _styleBar.Children.Add(_italic);

            // immagine già nella pagina scelta: sostituisci, salva, elimina
            _imageBar.Children.Add(new TextBlock { Text = T("image.selected"), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 6, 0) });
            _imageBar.Children.Add(Ui.Button(T("image.replace"), () => _ = ReplaceSelectedImageAsync()));
            _imageBar.Children.Add(Ui.Button(T("image.save"), () => _ = SaveSelectedImageAsync()));
            _imageBar.Children.Add(Ui.Button(T("image.delete"), DeleteSelectedImage));
            _styleBar.Children.Add(_imageBar);

            // preparazione del modulo: il campo scelto
            _fieldBar.Children.Add(_fieldLabel);
            _fieldBar.Children.Add(_fieldProps);
            _fieldBar.Children.Add(_fieldDelete);
            _styleBar.Children.Add(_fieldBar);
            foreach (var c in _styleBar.Children) c.VerticalAlignment = VerticalAlignment.Center;
            SyncStyleBar();
            return _styleBar;
        }

        private bool IsTextTool => (ActiveTool is EditTool.Text or EditTool.EditText && !(SelectedIndex is int j && j < _items.Count && _items[j] is ImageChange))
                                   || (SelectedIndex is int i && i < _items.Count && _items[i] is TextItem or TextReplacement);

        /// <summary>Mostra nella barra lo stile dello strumento (o della modifica selezionata).</summary>
        private void SyncStyleBar()
        {
            _syncingStyle = true;
            bool image = SelectedIndex is int si && si < _items.Count && _items[si] is ImageChange;
            bool form = IsFormTool(ActiveTool);
            foreach (var c in _styleBar.Children) c.IsVisible = form ? c == _fieldBar : (c == _imageBar) == image && c != _fieldBar;
            if (form)
            {
                var field = SelectedField;
                _fieldLabel.Text = field == null ? T("field.noneSelected") : F("field.selected", T("field.kind." + FieldWindow.KindKey(field.Kind)), field.Name);
                _fieldProps.IsEnabled = field != null;
                _fieldDelete.IsEnabled = field is { Signed: false };
                _syncingStyle = false;
                return;
            }
            bool text = IsTextTool;
            var sizes = (text ? FontSizes : StrokeWidths).Select(v => v.ToString(System.Globalization.CultureInfo.InvariantCulture) + " pt").ToList();
            _size.ItemsSource = sizes;
            double current = text ? Style.FontSize : Style.StrokeWidth;
            _size.SelectedItem = sizes.FirstOrDefault(s => s == current.ToString(System.Globalization.CultureInfo.InvariantCulture) + " pt");
            ToolTip.SetTip(_size, T(text ? "editor.fontSize" : "editor.strokeWidth"));
            _family.SelectedIndex = (int)Style.Family;
            _family.IsVisible = _bold.IsVisible = _italic.IsVisible = text && !image;
            _bold.IsChecked = Style.Bold;
            _italic.IsChecked = Style.Italic;
            _syncingStyle = false;
        }

        /// <summary>Nuovo stile: vale per le prossime modifiche e, se ce n'è una selezionata, anche per quella.</summary>
        private void ChangeStyle(EditStyle style)
        {
            var before = Style;
            Style = style;
            if (SelectedComment is { } comment) RestyleComment(comment, before, style);
            if (SelectedIndex is int i && i < _items.Count)
            {
                var item = _items[i];
                EditItem changed = item switch
                {
                    TextItem t => t with { Color = style.Color, Size = style.FontSize, Family = style.Family, Bold = style.Bold, Italic = style.Italic },
                    TextReplacement r => r with { Block = r.Block with { Color = style.Color, Size = style.FontSize, Family = style.Family, Bold = style.Bold, Italic = style.Italic } },
                    ShapeItem s when s.Multiply || s.Stroke.A == 0 => s,
                    ShapeItem s => s with { Stroke = style.Color, StrokeWidth = style.StrokeWidth },
                    LineItem l => l with { Color = style.Color, Width = style.StrokeWidth },
                    InkItem ink => ink with { Color = style.Color, Width = style.StrokeWidth },
                    SignatureItem sig => sig with { Signature = sig.Signature with { Color = style.Color } },
                    _ => item,
                };
                if (!Equals(changed, item))
                {
                    PushUndo();
                    _items[i] = changed;
                    if (_inline != null && _inlineIndex == i) StyleInline(_inline, changed);
                    InvalidatePage(changed.Page);
                }
            }
            SyncStyleBar();
            UpdateState();
        }

        // ---- Strumenti ----------------------------------------------------------------------------------

        public void SetTool(EditTool tool, bool ask = true)
        {
            CommitInlineEditor();
            if (tool != EditTool.Image) _pendingImage = null;
            if (tool != EditTool.Signature) _pendingSignature = null;
            // un segno sul testo con del testo già selezionato: si applica subito
            if (IsMarkupTool(tool) && Selection != null && MarkSelection(tool))
            {
                ViewChanged?.Invoke();
                return;
            }
            bool formBefore = IsFormTool(ActiveTool);
            ActiveTool = tool;
            if (formBefore != IsFormTool(tool))
                foreach (var page in Pages) LayoutFields(page, page.FieldsCanvas);
            if (tool != EditTool.Select)
            {
                Select(null);
                SelectComment(null);
            }
            if (tool != EditTool.Link) SelectLink(null);
            if (!IsFormTool(tool)) SelectField(null);
            ClearSelection();
            SyncStyleBar();
            foreach (var page in Pages) page.InvalidateItems();
            if (tool is not (EditTool.Select or EditTool.Hand)) Main.SetStatus(T("editor.hint." + tool.ToString().ToLowerInvariant()));
            ViewChanged?.Invoke();
            if (ask && tool == EditTool.Image) _ = PickImageAsync();
        }

        private async Task PickImageAsync()
        {
            var files = await Pick.Files(this, T("editor.imageTitle"), false, Pick.ImageFiles);
            if (files.Count == 0)
            {
                SetTool(EditTool.Select);
                return;
            }
            _pendingImage = ImageBytes(files[0]);
            Main.SetStatus(T("editor.hint.image"));
        }

        /// <summary>I byte da mettere nel PDF: JPEG e PNG così come sono, gli altri formati convertiti in PNG.</summary>
        internal static byte[] ImageBytes(string path)
        {
            var bytes = File.ReadAllBytes(path);
            var ext = Path.GetExtension(path).ToLowerInvariant();
            if (ext is ".jpg" or ".jpeg" or ".png") return bytes;
            using var bitmap = SKBitmap.Decode(bytes) ?? throw new InvalidDataException(Path.GetFileName(path));
            using var data = bitmap.Encode(SKEncodedImageFormat.Png, 100);
            return data.ToArray();
        }

        /// <summary>Clic sulla pagina con un'immagine, una firma o la firma digitale da posizionare.</summary>
        internal void PlaceAt(int page, PageRect? drawn, PagePoint at)
        {
            if (ActiveTool == EditTool.Image && _pendingImage != null)
            {
                var size = EditDrawing.Image(_pendingImage)?.Size ?? new Size(400, 300);
                double ratio = size.Width / Math.Max(1, size.Height);
                var box = drawn ?? Centered(at, 200, 200 / ratio, page);
                Add(new ImageItem(page, box, _pendingImage));
                _pendingImage = null;
                SetTool(EditTool.Select);
            }
            else if (ActiveTool == EditTool.Signature && _pendingSignature != null)
            {
                double ratio = _pendingSignature.Strokes != null ? _pendingSignature.AspectRatio
                    : _pendingSignature.Image != null && EditDrawing.Image(_pendingSignature.Image) is { } img ? img.Size.Width / Math.Max(1, img.Size.Height)
                    : 3.2;
                var box = drawn ?? Centered(at, 60 * ratio, 60, page);
                Add(new SignatureItem(page, box, _pendingSignature));
                SetTool(EditTool.Select);
            }
            else if (ActiveTool == EditTool.DigitalSignature && _digital != null)
            {
                PushUndo();
                // dentro un campo firma vuoto: si firma lì
                var empty = drawn == null ? EmptySignatureFields(page).FirstOrDefault(f => f.Box.Contains(at.X, at.Y)) : null;
                _digital = empty != null
                    ? _digital with { Page = page, Box = empty.Box, FieldName = empty.Name }
                    : _digital with { Page = page, Box = drawn ?? Centered(at, 220, 70, page), FieldName = null };
                SetTool(EditTool.Select);
                UpdateState();
                InvalidatePage(page);
            }
            else if (ActiveTool == EditTool.Signature)
            {
                ShowSignatureMenu(null);
            }
        }

        private PageRect Centered(PagePoint at, double w, double h, int page)
        {
            var g = Pages.ElementAt(page).Geometry;
            double x = Math.Clamp(at.X - w / 2, 0, Math.Max(0, g.ViewWidth - w));
            double y = Math.Clamp(at.Y - h / 2, 0, Math.Max(0, g.ViewHeight - h));
            return new PageRect(x, y, w, h);
        }

        // ---- Firme --------------------------------------------------------------------------------------

        /// <summary>Il menu delle firme a mano salvate, accanto al controllo indicato (o al centro dell'area).</summary>
        public void ShowSignatureMenu(Control? anchor) => ShowSignatureMenu(anchor, initials: false);

        /// <summary>Il menu delle sigle (iniziali) salvate.</summary>
        public void ShowInitialsMenu(Control? anchor) => ShowSignatureMenu(anchor, initials: true);

        private void ShowSignatureMenu(Control? anchor, bool initials)
        {
            var flyout = new MenuFlyout();
            var saved = SignatureStore.Load(initials);
            foreach (var signature in saved)
            {
                var item = new MenuItem { Header = new SignaturePreview(signature) { Width = 160, Height = 46 } };
                ToolTip.SetTip(item, T("signature.use"));
                item.Click += (_, _) => UseSignature(signature);
                flyout.Items.Add(item);
            }
            if (saved.Count > 0) flyout.Items.Add(new Separator());
            var create = new MenuItem { Header = T(initials ? "initials.new" : "signature.new") };
            create.Click += async (_, _) => await NewSignatureAsync(initials);
            flyout.Items.Add(create);
            if (saved.Count > 0)
            {
                var forget = new MenuItem { Header = T(initials ? "initials.forget" : "signature.forget") };
                foreach (var signature in saved)
                {
                    var item = new MenuItem { Header = new SignaturePreview(signature) { Width = 120, Height = 34 } };
                    item.Click += (_, _) => SignatureStore.Remove(signature);
                    forget.Items.Add(item);
                }
                flyout.Items.Add(forget);
            }
            flyout.ShowAt(anchor ?? _board);
        }

        private async Task NewSignatureAsync(bool initials = false)
        {
            var window = new SignatureWindow(initials);
            var signature = await window.ShowDialog<HandSignature?>(Main);
            if (signature == null) return;
            if (window.Remember) SignatureStore.Add(signature);
            UseSignature(signature);
        }

        internal void UseSignature(HandSignature signature)
        {
            SetTool(EditTool.Signature, ask: false);
            _pendingSignature = signature;
            Main.SetStatus(T("editor.hint.signaturePlace"));
        }

        public async Task AskDigitalSignatureAsync()
        {
            if (_file == null) { await PickAsync(); if (_file == null) return; }
            var window = new DigitalSignWindow();
            var request = await window.ShowDialog<DigitalSignRequest?>(Main);
            if (request == null) return;
            PushUndo();
            _digital = request with { Box = null };
            UpdateState();
            if (window.Visible)
            {
                SetTool(EditTool.DigitalSignature, ask: false);
                Main.SetStatus(T("editor.hint.digitalsignature"));
            }
            else
            {
                Main.SetStatus(T("editor.digitalReady"));
            }
        }

        // ---- Modifiche ----------------------------------------------------------------------------------

        public int Add(EditItem item, bool select = true)
        {
            PushUndo();
            _items.Add(item);
            if (select) SelectedIndex = _items.Count - 1;
            InvalidatePage(item.Page);
            UpdateState();
            return _items.Count - 1;
        }

        public void Select(int? index)
        {
            // le immagini scelte ma non cambiate non sono modifiche
            if (SelectedIndex is int previous && previous != index && previous < _items.Count && IsNoOp(_items[previous]))
            {
                _items.RemoveAt(previous);
                if (index > previous) index--;
            }
            if (index != null && SelectedLinkId != null) SelectLink(null);
            SelectedIndex = index;
            if (index != null && SelectedCommentId != null) SelectComment(null);
            if (index is int i && i < _items.Count)
            {
                Style = _items[i] switch
                {
                    TextItem t => Style with { Color = t.Color, FontSize = t.Size, Family = t.Family, Bold = t.Bold, Italic = t.Italic },
                    TextReplacement r => Style with { Color = r.Block.Color, FontSize = r.Block.Size, Family = r.Block.Family, Bold = r.Block.Bold, Italic = r.Block.Italic },
                    ShapeItem { Multiply: false, Stroke.A: > 0 } s => Style with { Color = s.Stroke, StrokeWidth = s.StrokeWidth },
                    LineItem l => Style with { Color = l.Color, StrokeWidth = l.Width },
                    InkItem ink => Style with { Color = ink.Color, StrokeWidth = ink.Width },
                    _ => Style,
                };
            }
            SyncStyleBar();
            foreach (var page in Pages) page.InvalidateItems();
            UpdateState();
        }

        /// <summary>Durante il trascinamento: la modifica cambia subito, l'annullamento si registra a fine trascinamento.</summary>
        internal void ReplaceLive(int index, EditItem item)
        {
            _items[index] = item;
            InvalidatePage(item.Page);
        }

        internal void CommitLive(int index, EditItem original)
        {
            var now = _items[index];
            _items[index] = original;
            PushUndo();
            _items[index] = now;
            UpdateState();
        }

        private void RemoveAt(int index)
        {
            PushUndo();
            int page = _items[index].Page;
            _items.RemoveAt(index);
            SelectedIndex = null;
            InvalidatePage(page);
            UpdateState();
        }

        /// <summary>Elimina la modifica selezionata (se ce n'è una).</summary>
        public bool DeleteSelected()
        {
            if (SelectedComment is { } c) { DeleteComment(c.Id); return true; }
            if (SelectedLink is { } l) { DeleteLink(l.Id); return true; }
            if (SelectedField is { Signed: false } field) { DeleteField(field.Id); return true; }
            if (SelectedIndex is not int i || i >= _items.Count) return false;
            DeleteItem(i);
            return true;
        }

        /// <summary>
        /// Elimina la modifica: le immagini e il testo già nel PDF si tolgono davvero dalla pagina, le aggiunte
        /// spariscono.
        /// </summary>
        private void DeleteItem(int index)
        {
            switch (_items[index])
            {
                case ImageChange image:
                    PushUndo();
                    _items[index] = image with { Deleted = true };
                    SelectedIndex = null;
                    InvalidatePage(image.Page);
                    UpdateState();
                    break;
                case TextReplacement text when text.NewText.Length > 0:
                    PushUndo();
                    _items[index] = text with { NewText = "", Dx = 0, Dy = 0 };
                    SelectedIndex = null;
                    InvalidatePage(text.Page);
                    UpdateState();
                    break;
                default:
                    RemoveAt(index);
                    break;
            }
        }

        /// <summary>Modifiche che non cambiano niente: un'immagine scelta ma lasciata com'era.</summary>
        internal static bool IsNoOp(EditItem item) => item is ImageChange { Deleted: false, Replacement: null, IsMoved: false };

        private void PushUndo() => _undo.Push(new Snapshot(_items.ToList(), new Dictionary<string, string>(_fieldValues), _digital, _comments.ToList(),
            _links.ToList(), _file?.Working, _design.ToList()));

        public bool CanUndo => _undo.Count > 0;

        public void Undo()
        {
            CommitInlineEditor();
            if (_undo.Count == 0) return;
            var s = _undo.Pop();
            if (!ReferenceEquals(s.Working, _file?.Working))
            {
                // si torna a una versione precedente del documento intero
                _ = RestoreDocumentAsync(s);
                return;
            }
            RestoreSnapshot(s);
        }

        private void RestoreSnapshot(Snapshot s)
        {
            _items.Clear();
            _items.AddRange(s.Items);
            bool fieldsChanged = !s.Fields.SequenceEqual(_fieldValues);
            _fieldValues.Clear();
            foreach (var (k, v) in s.Fields) _fieldValues[k] = v;
            _digital = s.Digital;
            bool commentsChanged = !s.Comments.SequenceEqual(_comments);
            _comments.Clear();
            _comments.AddRange(s.Comments);
            _links.Clear();
            _links.AddRange(s.Links);
            bool designChanged = !s.Design.SequenceEqual(_design);
            _design.Clear();
            _design.AddRange(s.Design);
            SelectedLinkId = null;
            SelectedFieldId = null;
            SelectedIndex = null;
            if (commentsChanged) CommentsUpdated();
            if (designChanged) SyncHiddenAnnotations();
            foreach (var page in Pages)
            {
                page.InvalidateItems();
                if (fieldsChanged) page.ApplyZoom();
            }
            UpdateState();
        }

        private void InvalidatePage(int page)
        {
            if (page >= 0 && page < _pagesPanel.Children.Count && _pagesPanel.Children[page] is EditorPage p) p.InvalidateItems();
        }

        // ---- Testo in linea -----------------------------------------------------------------------------

        /// <summary>Correggere un testo già presente: si crea la sostituzione e si apre l'editor sopra.</summary>
        internal void StartReplacement(PdfTextBlock block, EditorPage page)
        {
            int index = Add(new TextReplacement(page.Index, block, block.Text));
            EditText(index, page);
        }

        /// <summary>Apre l'editor in linea per un testo nuovo o una sostituzione.</summary>
        internal void EditText(int index, EditorPage page)
        {
            CommitInlineEditor();
            var item = _items[index];
            var box = new TextBox
            {
                AcceptsReturn = true,
                TextWrapping = item is TextItem ? TextWrapping.Wrap : TextWrapping.NoWrap,
                Padding = new Thickness(0),
                MinHeight = 0,
                BorderThickness = new Thickness(1),
                BorderBrush = new SolidColorBrush(AppInfo.Accent),
                Background = new SolidColorBrush(Color.FromArgb(235, 255, 255, 255)),
                Text = item switch { TextItem t => t.Text, TextReplacement r => r.NewText, _ => "" },
            };
            // Il riquadro di modifica ha sempre un aspetto chiaro: sta sopra una pagina bianca.
            StyleInline(box, item);
            box.KeyDown += (_, e) =>
            {
                if (e.Key == Key.Escape) { CommitInlineEditor(); e.Handled = true; }
            };
            box.LostFocus += (_, _) => CommitInlineEditor();
            box.TextChanged += (_, _) =>
            {
                if (_inlineIndex < 0 || _inlineIndex >= _items.Count) return;
                _items[_inlineIndex] = _items[_inlineIndex] switch
                {
                    TextItem t => t with { Text = box.Text ?? "" },
                    TextReplacement r => r with { NewText = box.Text ?? "" },
                    var other => other,
                };
            };
            _inline = box;
            _inlineIndex = index;
            SelectedIndex = index;
            page.Overlay.Children.Add(box);
            page.InvalidateItems();
            // la tastiera va al riquadro dopo che il clic che l'ha aperto è finito (prima la prenderebbe la pagina)
            Dispatcher.UIThread.Post(() =>
            {
                if (_inline != box) return;
                box.Focus();
                box.CaretIndex = box.Text?.Length ?? 0;
            }, DispatcherPriority.Background);
            SyncStyleBar();
        }

        /// <summary>True mentre si scrive nel riquadro di testo sulla pagina.</summary>
        public bool IsTyping => _inline != null;

        private void StyleInline(TextBox box, EditItem item)
        {
            double z = Zoom;
            switch (item)
            {
                case TextItem t:
                    box.FontFamily = EditDrawing.Family(t.Family);
                    box.FontSize = t.Size * z;
                    box.FontWeight = t.Bold ? FontWeight.Bold : FontWeight.Normal;
                    box.FontStyle = t.Italic ? FontStyle.Italic : FontStyle.Normal;
                    box.Foreground = EditDrawing.Brush(t.Color);
                    box.Width = Math.Max(40, t.Box.Width * z);
                    Canvas.SetLeft(box, t.Box.X * z - 1);
                    Canvas.SetTop(box, t.Box.Y * z - 1);
                    break;
                case TextReplacement r:
                    var b = r.Block;
                    box.FontFamily = EditDrawing.Family(b.Family);
                    box.FontSize = b.Size * z;
                    box.FontWeight = b.Bold ? FontWeight.Bold : FontWeight.Normal;
                    box.FontStyle = b.Italic ? FontStyle.Italic : FontStyle.Normal;
                    box.Foreground = EditDrawing.Brush(b.Color);
                    box.MinWidth = Math.Max(40, b.Box.Width * z + 12);
                    box.Background = Brushes.White;
                    Canvas.SetLeft(box, (b.Box.X + r.Dx) * z - 2);
                    Canvas.SetTop(box, (b.Baseline + r.Dy - b.Size * 0.95) * z - 2);
                    break;
            }
        }

        /// <summary>Chiude l'editor in linea: un testo nuovo vuoto si elimina, il resto resta come scritto.</summary>
        public void CommitInlineEditor()
        {
            CommitCommentEditor();
            if (_inline == null) return;
            var box = _inline;
            int index = _inlineIndex;
            _inline = null;
            _inlineIndex = -1;
            (box.Parent as Canvas)?.Children.Remove(box);
            if (index >= 0 && index < _items.Count)
            {
                var item = _items[index];
                if (item is TextItem t && string.IsNullOrWhiteSpace(t.Text))
                {
                    _items.RemoveAt(index);
                    if (_undo.Count > 0) _undo.Pop(); // l'aggiunta del testo vuoto non conta
                    SelectedIndex = null;
                }
                else if (item is TextReplacement r && r.NewText == r.Block.Text && !r.IsMoved)
                {
                    _items.RemoveAt(index); // nessun cambiamento: il testo resta com'era
                    if (_undo.Count > 0) _undo.Pop();
                    SelectedIndex = null;
                }
                else if (item is TextItem text)
                {
                    // il riquadro si adatta al testo scritto
                    double h = EditDrawing.Text(text.Text, text.Family, text.Size, text.Color, text.Bold, text.Italic, 1, text.Box.Width).Height;
                    _items[index] = text with { Box = text.Box with { Height = h } };
                }
                InvalidatePage(item.Page);
            }
            UpdateState();
        }

        // ---- Moduli -------------------------------------------------------------------------------------

        /// <summary>I campi del modulo della pagina, come controlli sopra i riquadri.</summary>
        internal void LayoutFields(EditorPage page, Canvas canvas)
        {
            canvas.Children.Clear();
            // preparando il modulo i campi si spostano, non si compilano
            if (IsFormTool(ActiveTool)) return;
            double z = Zoom;
            var fill = new SolidColorBrush(Color.FromArgb(210, 226, 235, 255));
            foreach (var field in _fields)
                foreach (var widget in field.Widgets.Where(w => w.Page == page.Index && IsWidgetUnchanged(w.Page, w.Box)))
                {
                    var r = EditDrawing.Scale(widget.Box, z);
                    Control control;
                    string value = _fieldValues.TryGetValue(field.Name, out var v) ? v : field.Value;
                    switch (field.Kind)
                    {
                        case FormFieldKind.Text:
                        {
                            var box = new TextBox
                            {
                                Text = value,
                                AcceptsReturn = field.Multiline,
                                TextWrapping = field.Multiline ? TextWrapping.Wrap : TextWrapping.NoWrap,
                                FontSize = Math.Clamp(Math.Min(12, widget.Box.Height * 0.62), 6, 14) * z,
                                Padding = new Thickness(2 * z, 0),
                                MinHeight = 0,
                                VerticalContentAlignment = field.Multiline ? VerticalAlignment.Top : VerticalAlignment.Center,
                                Background = fill,
                                Foreground = Brushes.Black,
                                BorderThickness = new Thickness(0),
                                IsReadOnly = field.ReadOnly,
                            };
                            box.LostFocus += (_, _) => SetField(field.Name, box.Text ?? "");
                            control = box;
                            break;
                        }
                        case FormFieldKind.CheckBox:
                        case FormFieldKind.Radio:
                        {
                            bool radio = field.Kind == FormFieldKind.Radio;
                            bool on = radio ? value == widget.OnState : value == "true";
                            var toggle = new Border
                            {
                                Background = fill,
                                BorderBrush = new SolidColorBrush(Color.FromRgb(90, 110, 170)),
                                BorderThickness = new Thickness(1),
                                CornerRadius = new CornerRadius(radio ? r.Height / 2 : 2),
                                Cursor = new Cursor(StandardCursorType.Hand),
                                Child = new TextBlock
                                {
                                    Text = on ? (radio ? "●" : "✓") : "",
                                    FontSize = r.Height * 0.8,
                                    HorizontalAlignment = HorizontalAlignment.Center,
                                    VerticalAlignment = VerticalAlignment.Center,
                                    Foreground = Brushes.Black,
                                },
                            };
                            if (!field.ReadOnly)
                                toggle.PointerPressed += (_, e) =>
                                {
                                    e.Handled = true;
                                    if (radio) SetField(field.Name, on ? "Off" : widget.OnState ?? "Off");
                                    else SetField(field.Name, on ? "false" : "true");
                                    foreach (var p in Pages) LayoutFields(p, p.FieldsCanvas);
                                };
                            control = toggle;
                            break;
                        }
                        default:
                        {
                            var combo = new ComboBox
                            {
                                ItemsSource = field.Options,
                                SelectedItem = field.Options.Contains(value) ? value : null,
                                FontSize = Math.Clamp(widget.Box.Height * 0.55, 6, 13) * z,
                                Padding = new Thickness(2 * z, 0),
                                MinHeight = 0,
                                Background = fill,
                                IsEnabled = !field.ReadOnly,
                            };
                            combo.SelectionChanged += (_, _) => { if (combo.SelectedItem is string s) SetField(field.Name, s); };
                            control = combo;
                            break;
                        }
                    }
                    control.Width = Math.Max(8, r.Width);
                    control.Height = Math.Max(8, r.Height);
                    ToolTip.SetTip(control, field.Name);
                    Canvas.SetLeft(control, r.X);
                    Canvas.SetTop(control, r.Y);
                    canvas.Children.Add(control);
                }
        }

        internal void SetField(string name, string value)
        {
            string current = _fieldValues.TryGetValue(name, out var v) ? v : _fieldOriginal.GetValueOrDefault(name, "");
            if (current == value) return;
            PushUndo();
            _fieldValues[name] = value;
            UpdateState();
        }

        private Dictionary<string, string> ChangedFields() =>
            _fieldValues.Where(kv => _fieldOriginal.GetValueOrDefault(kv.Key) != kv.Value).ToDictionary(kv => kv.Key, kv => kv.Value);

        /// <summary>Riporta i campi del modulo al valore iniziale (vuoti, se non ne hanno uno). Si può annullare.</summary>
        public void ClearForm()
        {
            if (_fields.Count == 0) return;
            PushUndo();
            var defaults = _originalDesign.GroupBy(f => f.Name).ToDictionary(g => g.Key, g => g.Select(f => f.Props.Default).FirstOrDefault(d => d.Length > 0) ?? "");
            foreach (var f in _fields)
            {
                string d = defaults.GetValueOrDefault(f.Name, "");
                _fieldValues[f.Name] = f.Kind switch
                {
                    FormFieldKind.CheckBox => d.Length > 0 && d != "Off" ? "true" : "false",
                    FormFieldKind.Radio => d.Length > 0 ? d : "Off",
                    _ => d,
                };
            }
            foreach (var p in Pages) LayoutFields(p, p.FieldsCanvas);
            UpdateState();
        }

        public bool HasForm => _fields.Count > 0;

        // ---- Selezione del testo -------------------------------------------------------------------------

        /// <summary>Seleziona il testo della pagina tra due caratteri (nell'ordine in cui sono stati toccati).</summary>
        internal void SelectText(int page, int from, int to)
        {
            if (_file == null || from < 0 || to < 0) return;
            int start = Math.Min(from, to), end = Math.Max(from, to);
            try
            {
                var (_, boxes) = _file.File.TextRange(page, start, end - start + 1);
                Selection = new TextSelection(page, start, end, boxes);
            }
            catch (Exception)
            {
                Selection = null;
            }
            InvalidatePage(page);
            ViewChanged?.Invoke();
        }

        /// <summary>Tutto il testo della pagina in vista.</summary>
        public void SelectAllText()
        {
            if (_file == null) return;
            int count = _file.File.CharCount(_currentPage);
            if (count > 0) SelectText(_currentPage, 0, count - 1);
        }

        public void ClearSelection()
        {
            if (Selection == null) return;
            int page = Selection.Page;
            Selection = null;
            InvalidatePage(page);
            ViewChanged?.Invoke();
        }

        /// <summary>Il testo selezionato (vuoto se non c'è selezione).</summary>
        public string SelectedText()
        {
            if (_file == null || Selection is not { } s) return "";
            try { return _file.File.TextRange(s.Page, s.Start, s.End - s.Start + 1).Text; }
            catch (Exception) { return ""; }
        }

        /// <summary>Copia negli appunti il testo selezionato.</summary>
        public async Task<bool> CopySelectionAsync()
        {
            var text = SelectedText();
            if (text.Length == 0 || TopLevel.GetTopLevel(this)?.Clipboard is not { } clipboard) return false;
            await clipboard.SetTextAsync(text);
            Main.SetStatus(T("reader.copied"));
            return true;
        }

        // ---- Ricerca ------------------------------------------------------------------------------------

        /// <summary>Cerca nel documento e va al primo risultato dalla pagina in vista in poi. Restituisce il numero di risultati.</summary>
        public async Task<int> FindAsync(string text, bool matchCase, bool wholeWords)
        {
            if (_file == null || string.IsNullOrWhiteSpace(text))
            {
                SetMatches(Array.Empty<PdfMatch>(), -1);
                return 0;
            }
            var file = _file;
            IReadOnlyList<PdfMatch> matches;
            try { matches = await Task.Run(() => file.File.Find(text, matchCase, wholeWords)); }
            catch (ObjectDisposedException) { return 0; }
            if (file != _file) return 0;
            int first = matches.Count == 0 ? -1 : Math.Max(0, matches.ToList().FindIndex(m => m.Page >= _currentPage));
            SetMatches(matches, first);
            if (first >= 0) ShowMatch(first);
            return matches.Count;
        }

        public void NextMatch(int step = 1)
        {
            if (_matches.Count == 0) return;
            int next = ((_currentMatch + step) % _matches.Count + _matches.Count) % _matches.Count;
            _currentMatch = next;
            ShowMatch(next);
            foreach (var p in Pages) p.InvalidateItems();
            ViewChanged?.Invoke();
        }

        public void ClearMatches() => SetMatches(Array.Empty<PdfMatch>(), -1);

        private void SetMatches(IReadOnlyList<PdfMatch> matches, int current)
        {
            _matches = matches;
            _currentMatch = current;
            foreach (var p in Pages) p.InvalidateItems();
            ViewChanged?.Invoke();
        }

        private void ShowMatch(int index)
        {
            var m = _matches[index];
            var box = m.Boxes.Count > 0 ? m.Boxes[0] : new PageRect(0, 0, 0, 0);
            GoToPage(m.Page, box.Y);
        }

        // ---- Pagine e vista -------------------------------------------------------------------------------

        /// <summary>
        /// Va alla pagina (da 0). <paramref name="atY"/>: punto della pagina (in punti, dall'alto) da portare in
        /// vista, per esempio un risultato della ricerca.
        /// </summary>
        public void GoToPage(int index, double? atY = null)
        {
            if (_file == null || PageCount == 0) return;
            index = Math.Clamp(index, 0, PageCount - 1);
            if (!_continuous) ShowRowOf(index);
            int request = ++_scrollRequest;
            // con la disposizione già calcolata si scorre subito; altrimenti appena è pronta
            if (_pagesPanel.Bounds.Height > 0)
            {
                UpdateLayout();
                ScrollToPage(index, atY);
            }
            // e di nuovo quando la disposizione è pronta: la ScrollViewer limita lo spostamento all'estensione che
            // conosce, che si aggiorna dopo
            Dispatcher.UIThread.Post(() => { if (request == _scrollRequest) ScrollToPage(index, atY); }, DispatcherPriority.Background);
        }

        private int _scrollRequest;

        private void ScrollToPage(int index, double? atY)
        {
                if (index >= _pagesPanel.Children.Count) return;
                var page = _pagesPanel.Children[index];
                // coordinate nel contenuto: la ScrollViewer sposta il pannello di quanto è scorsa, il margine resta
                double top = _pagesPanel.Margin.Top + page.Bounds.Top;
                double y = atY is double a ? top + a * Zoom - _scroller.Viewport.Height / 3 : top - 12;
                double x = _scroller.Offset.X;
                if (atY != null)
                {
                    // il risultato in orizzontale: si sposta solo se è fuori vista
                    double left = page.Bounds.Left + _pagesPanel.Bounds.Left + _scroller.Offset.X;
                    if (left < x || left + page.Bounds.Width > x + _scroller.Viewport.Width) x = Math.Max(0, left - 12);
                }
                _scroller.Offset = new Vector(x, Math.Max(0, y));
                SetCurrentPage(index);
        }

        public void NextPage()
        {
            if (_pagesPanel.Mode == PageMode.Two)
            {
                var (_, last) = _pagesPanel.PagesOfRow(_pagesPanel.RowOf(_currentPage));
                GoToPage(last + 1);
            }
            else
            {
                GoToPage(_currentPage + 1);
            }
        }

        public void PreviousPage()
        {
            if (_pagesPanel.Mode == PageMode.Two)
            {
                int row = _pagesPanel.RowOf(_currentPage);
                if (row > 0) GoToPage(_pagesPanel.PagesOfRow(row - 1).First);
                else GoToPage(0);
            }
            else
            {
                GoToPage(_currentPage - 1);
            }
        }

        private void SetCurrentPage(int index)
        {
            if (index == _currentPage) return;
            _currentPage = index;
            PageChanged?.Invoke();
        }

        /// <summary>La pagina in vista: quella che occupa la parte alta dell'area visibile.</summary>
        private void TrackCurrentPage()
        {
            if (_file == null || !_continuous) return;
            double line = _scroller.Offset.Y + Math.Min(_scroller.Viewport.Height * 0.35, 240) - _pagesPanel.Margin.Top;
            int found = _currentPage;
            for (int i = 0; i < _pagesPanel.Children.Count; i++)
            {
                var b = _pagesPanel.Children[i].Bounds;
                if (b.Height <= 0) continue;
                if (b.Top <= line) found = i;
                else break;
            }
            // nella vista a due pagine si conta la prima della riga
            if (_pagesPanel.Mode == PageMode.Two) found = _pagesPanel.PagesOfRow(_pagesPanel.RowOf(found)).First;
            SetCurrentPage(found);
        }

        /// <summary>Senza scorrimento continuo si vede solo la riga della pagina indicata.</summary>
        private void ShowRowOf(int index)
        {
            var (first, last) = _pagesPanel.PagesOfRow(_pagesPanel.RowOf(index));
            for (int i = 0; i < _pagesPanel.Children.Count; i++) _pagesPanel.Children[i].IsVisible = i >= first && i <= last;
            _pagesPanel.InvalidateMeasure();
        }

        /// <summary>Una o due pagine per riga, scorrimento continuo o una riga alla volta, copertina da sola.</summary>
        public void SetLayout(PageMode mode, bool continuous, bool? cover = null)
        {
            int page = _currentPage;
            _pagesPanel.Mode = mode;
            if (cover is bool c) _pagesPanel.Cover = c;
            _continuous = continuous;
            if (continuous)
                foreach (var child in _pagesPanel.Children) child.IsVisible = true;
            else
                ShowRowOf(page);
            _pagesPanel.InvalidateMeasure();
            if (_fit != FitMode.None) ApplyFit();
            GoToPage(page);
            ViewChanged?.Invoke();
        }

        public void SetZoom(double zoom, FitMode fit = FitMode.None)
        {
            CommitInlineEditor();
            double oldZoom = Zoom;
            // si tiene fermo il punto in vista
            double relative = _scroller.Offset.Y / Math.Max(1, _pagesPanel.Bounds.Height);
            Zoom = Math.Clamp(zoom, 0.08, 8);
            _fit = fit;
            foreach (var p in Pages)
            {
                p.ApplyZoom();
                if (_inline != null && _inlineIndex >= 0 && _inlineIndex < _items.Count) StyleInline(_inline, _items[_inlineIndex]);
            }
            int request = _scrollRequest;
            if (Math.Abs(oldZoom - Zoom) > 0.001)
                Dispatcher.UIThread.Post(() =>
                {
                    if (request != _scrollRequest) return; // nel frattempo si è andati a una pagina
                    // una pagina alla volta: si resta sulla stessa riga, che si vede già
                    if (_continuous && _pagesPanel.Bounds.Height > 0) _scroller.Offset = new Vector(_scroller.Offset.X, relative * _pagesPanel.Bounds.Height);
                }, DispatcherPriority.Background);
            ViewChanged?.Invoke();
        }

        /// <summary>Zoom in percentuale (100 = grandezza reale).</summary>
        public void SetZoomPercent(double percent) => SetZoom(percent / 100 * ActualSize);

        public void ZoomIn() => SetZoom(NextZoom(+1));

        public void ZoomOut() => SetZoom(NextZoom(-1));

        private static readonly double[] ZoomSteps = { 10, 25, 33, 50, 66, 75, 100, 125, 150, 200, 300, 400, 600 };

        private double NextZoom(int direction)
        {
            double now = ZoomPercent;
            double next = direction > 0
                ? ZoomSteps.FirstOrDefault(s => s > now + 0.5, ZoomSteps[^1])
                : ZoomSteps.LastOrDefault(s => s < now - 0.5, ZoomSteps[0]);
            return next / 100 * ActualSize;
        }

        public void FitWidth() => SetFit(FitMode.Width);

        public void FitPage() => SetFit(FitMode.Page);

        private void SetFit(FitMode mode)
        {
            _fit = mode;
            ApplyFit();
        }

        private void ApplyFit()
        {
            if (_file == null || PageCount == 0) return;
            var pages = Pages.ToList();
            int per = _pagesPanel.Mode == PageMode.Two ? 2 : 1;
            double widest = pages.Select(p => p.Geometry.ViewWidth).DefaultIfEmpty(595).Max() * per;
            double tallest = pages.Select(p => p.Geometry.ViewHeight).DefaultIfEmpty(842).Max();
            double gaps = _pagesPanel.Margin.Left + _pagesPanel.Margin.Right + (per - 1) * _pagesPanel.Gap + 20;
            double availableW = _scroller.Bounds.Width > 100 ? _scroller.Bounds.Width - gaps : 860;
            double availableH = _scroller.Bounds.Height > 100 ? _scroller.Bounds.Height - _pagesPanel.Margin.Top - _pagesPanel.Margin.Bottom : 640;
            double zoom = _fit == FitMode.Page ? Math.Min(availableW / widest, availableH / tallest) : availableW / widest;
            SetZoom(Math.Max(0.08, zoom), _fit);
        }

        private void OnWheel(object? sender, PointerWheelEventArgs e)
        {
            if (e.KeyModifiers.HasFlag(KeyModifiers.Control))
            {
                SetZoom(Zoom * (e.Delta.Y > 0 ? 1.12 : 1 / 1.12));
                e.Handled = true;
                return;
            }
            // una riga alla volta: in fondo (o in cima) alla pagina la rotellina passa alla successiva
            if (!_continuous && _file != null)
            {
                bool atBottom = _scroller.Offset.Y >= _scroller.Extent.Height - _scroller.Viewport.Height - 1;
                bool atTop = _scroller.Offset.Y <= 0.5;
                if (e.Delta.Y < 0 && atBottom) { NextPage(); e.Handled = true; }
                else if (e.Delta.Y > 0 && atTop && _currentPage > 0)
                {
                    PreviousPage();
                    Dispatcher.UIThread.Post(() => _scroller.Offset = new Vector(_scroller.Offset.X, _scroller.Extent.Height), DispatcherPriority.Background);
                    e.Handled = true;
                }
            }
        }

        /// <summary>Lo strumento mano: trascinando si sposta la vista.</summary>
        internal void PanBy(double dx, double dy) => _scroller.Offset = new Vector(_scroller.Offset.X - dx, _scroller.Offset.Y - dy);

        /// <summary>Un clic su un link: pagina del documento o indirizzo web (nel browser).</summary>
        internal void FollowLink(PdfLink link)
        {
            if (link.Page >= 0) GoToPage(link.Page);
            else if (link.Url is { } url && (url.StartsWith("http://", StringComparison.OrdinalIgnoreCase) || url.StartsWith("https://", StringComparison.OrdinalIgnoreCase) || url.StartsWith("mailto:", StringComparison.OrdinalIgnoreCase)))
                Try(() => Shell.Open(url));
        }

        // ---- File ---------------------------------------------------------------------------------------

        private async Task PickAsync()
        {
            var files = await Pick.Files(this, T("editor.openTitle"), false, Pick.PdfFiles);
            if (files.Count > 0) await LoadAsync(files[0]);
        }

        private async Task DroppedAsync(IReadOnlyList<string> files)
        {
            if (_file == null && files.FirstOrDefault(Pick.IsPdf) is { } pdf)
            {
                await LoadAsync(pdf);
                return;
            }
            if (_file != null && files.All(Pick.IsPdf))
            {
                Main.OpenFiles(files); // altri PDF: nuove schede
                return;
            }
            if (_file != null && files.FirstOrDefault(Pick.IsImage) is { } image)
            {
                _pendingImage = ImageBytes(image);
                ActiveTool = EditTool.Image;
                ViewChanged?.Invoke();
                Main.SetStatus(T("editor.hint.image"));
            }
        }

        public override async Task AddFilesAsync(IReadOnlyList<string> files)
        {
            if (files.FirstOrDefault(Pick.IsPdf) is { } pdf) await LoadAsync(pdf);
        }

        /// <summary>Apre un PDF (se ci sono modifiche non salvate, chiede prima).</summary>
        public async Task LoadAsync(string path, bool confirm = true, int page = 0)
        {
            if (confirm && HasChanges)
            {
                bool discard = await new ConfirmWindow(T("editor.discardTitle"), T("editor.discardBody"), T("editor.discard"), T("common.cancel")).ShowDialog<bool>(Main);
                if (!discard) return;
            }
            var opened = await OpenPdf(path);
            if (opened == null) return;
            _undo.Clear();
            _bakedChanges = 0;
            await ShowDocumentAsync(opened, page);
            RecentFiles.Add(opened.Path);
        }

        /// <summary>Mostra il documento (appena aperto, oppure la nuova copia di lavoro): legge campi, commenti e link.</summary>
        private async Task ShowDocumentAsync(OpenedPdf opened, int page)
        {
            CommitInlineEditor();
            _file?.Dispose();
            _file = opened;
            DocumentVersion++;
            _items.Clear();
            _blocks.Clear();
            _images.Clear();
            _fieldValues.Clear();
            _fieldOriginal.Clear();
            _digital = null;
            SelectedIndex = null;
            Selection = null;
            _matches = Array.Empty<PdfMatch>();
            _currentMatch = -1;
            _currentPage = 0;
            ClearResult();

            try
            {
                _fields = await Task.Run(() => opened.Working != null ? PdfForms.Read(opened.Working, opened.File) : PdfForms.Read(opened.Path, opened.Password, opened.File));
            }
            catch (Exception)
            {
                _fields = Array.Empty<FormField>(); // modulo non leggibile: si può comunque scrivere sopra
            }
            foreach (var f in _fields) _fieldOriginal[f.Name] = f.Value;
            await LoadCommentsAsync(opened);
            await LoadLinksAsync(opened);
            await LoadDesignAsync(opened);

            _pagesPanel.Children.Clear();
            for (int i = 0; i < opened.PageCount; i++)
            {
                var p = new EditorPage(this, i, opened.File.Geometry(i));
                _pagesPanel.Children.Add(p);
            }
            if (!_continuous) ShowRowOf(0);
            if (_fit == FitMode.None) SetZoom(Zoom);
            else ApplyFit();
            _styleHost.IsVisible = _editing;
            int signatures = 0;
            try { signatures = opened.File.Signatures().Count; } catch (Exception) { /* niente */ }
            HasSignatures = signatures > 0;
            SignatureCount = signatures;
            SyncHiddenAnnotations();
            ShowNotice(signatures > 0 ? T("editor.alreadySigned")
                : _fields.Count > 0 ? F("editor.formNotice", _fields.Count)
                : null);
            if (page > 0) GoToPage(Math.Min(page, opened.PageCount - 1));
            PageChanged?.Invoke();
            UpdateState();
        }

        /// <summary>True se il PDF ha già firme digitali: salvare sopra le invaliderebbe.</summary>
        public bool HasSignatures { get; private set; }

        /// <summary>Quante firme digitali ha il PDF aperto.</summary>
        public int SignatureCount { get; private set; }

        public bool HasChanges => _items.Any(i => !IsNoOp(i)) || ChangedFields().Count > 0 || _digital != null || CommentChanges > 0
                                  || LinkChanges > 0 || DesignChanges > 0 || _file?.Working != null;

        private void ShowNotice(string? text, string? action = null, Action? onAction = null)
        {
            _notice.IsVisible = text != null;
            _noticeText.Text = text;
            _noticeAction.IsVisible = action != null;
            _noticeAction.Content = action;
            _noticeAction.Click -= NoticeClicked;
            _noticeHandler = onAction;
            if (action != null) _noticeAction.Click += NoticeClicked;
        }

        public void HideNotice() => _notice.IsVisible = false;

        private Action? _noticeHandler;

        private void NoticeClicked(object? sender, Avalonia.Interactivity.RoutedEventArgs e) => _noticeHandler?.Invoke();

        // ---- Tastiera -----------------------------------------------------------------------------------

        private void OnKeyDown(object? sender, KeyEventArgs e)
        {
            if (_inline != null) return; // si sta scrivendo
            if (e.Source is TextBox or ComboBox) return; // un campo del modulo
            bool ctrl = e.KeyModifiers.HasFlag(KeyModifiers.Control);
            if (e.Key is Key.Delete or Key.Back && SelectedIndex is int i && i < _items.Count) { DeleteItem(i); e.Handled = true; }
            else if (e.Key is Key.Delete or Key.Back && SelectedLink is { } sl) { DeleteLink(sl.Id); e.Handled = true; }
            else if (e.Key is Key.Delete or Key.Back && SelectedField is { Signed: false } sf) { DeleteField(sf.Id); e.Handled = true; }
            else if (e.Key is Key.Left or Key.Right or Key.Up or Key.Down && SelectedField is { Signed: false } mf)
            {
                double step = e.KeyModifiers.HasFlag(KeyModifiers.Shift) ? 10 : 1;
                UpdateField(mf with { Box = mf.Box with { X = mf.Box.X + (e.Key == Key.Left ? -step : e.Key == Key.Right ? step : 0), Y = mf.Box.Y + (e.Key == Key.Up ? -step : e.Key == Key.Down ? step : 0) } });
                e.Handled = true;
            }
            else if (e.Key == Key.Enter && SelectedField != null) { _ = EditSelectedFieldAsync(); e.Handled = true; }
            else if (e.Key is Key.Left or Key.Right or Key.Up or Key.Down && SelectedLink is { } ml)
            {
                double step = e.KeyModifiers.HasFlag(KeyModifiers.Shift) ? 10 : 1;
                UpdateLink(ml with { Box = ml.Box with { X = ml.Box.X + (e.Key == Key.Left ? -step : e.Key == Key.Right ? step : 0), Y = ml.Box.Y + (e.Key == Key.Up ? -step : e.Key == Key.Down ? step : 0) } });
                e.Handled = true;
            }
            else if (e.Key is Key.Delete or Key.Back && SelectedComment is { } sc) { DeleteComment(sc.Id); e.Handled = true; }
            else if (e.Key is Key.Left or Key.Right or Key.Up or Key.Down && SelectedComment is { IsTextMarkup: false } mc)
            {
                double step = e.KeyModifiers.HasFlag(KeyModifiers.Shift) ? 10 : 1;
                UpdateComment(mc.Moved(e.Key == Key.Left ? -step : e.Key == Key.Right ? step : 0, e.Key == Key.Up ? -step : e.Key == Key.Down ? step : 0));
                e.Handled = true;
            }
            else if (e.Key == Key.Escape && SelectedFieldId != null) { SelectField(null); e.Handled = true; }
            else if (e.Key == Key.Escape && (ActiveTool != EditTool.Select || Selection != null || SelectedIndex != null || SelectedCommentId != null || SelectedLinkId != null))
            {
                SetTool(IsFieldTool(ActiveTool) ? EditTool.FormSelect : EditTool.Select);
                Select(null);
                SelectComment(null);
                SelectLink(null);
                e.Handled = true;
            }
            else if (e.Key == Key.C && ctrl && Selection != null) { _ = CopySelectionAsync(); e.Handled = true; }
            else if (e.Key == Key.A && ctrl) { SelectAllText(); e.Handled = true; }
            else if (e.Key is Key.Left or Key.Right or Key.Up or Key.Down && SelectedIndex is int s && s < _items.Count)
            {
                double step = e.KeyModifiers.HasFlag(KeyModifiers.Shift) ? 10 : 1;
                double dx = e.Key == Key.Left ? -step : e.Key == Key.Right ? step : 0;
                double dy = e.Key == Key.Up ? -step : e.Key == Key.Down ? step : 0;
                PushUndo();
                _items[s] = EditDrawing.Move(_items[s], dx, dy);
                InvalidatePage(_items[s].Page);
                e.Handled = true;
            }
            else if (!_continuous && e.Key is Key.PageDown or Key.Right) { NextPage(); e.Handled = true; }
            else if (!_continuous && e.Key is Key.PageUp or Key.Left) { PreviousPage(); e.Handled = true; }
            else if (e.Key == Key.Home && ctrl) { GoToPage(0); e.Handled = true; }
            else if (e.Key == Key.End && ctrl) { GoToPage(PageCount - 1); e.Handled = true; }
        }

        // ---- Stato e salvataggio ------------------------------------------------------------------------

        private void UpdateState()
        {
            _emptyHint.IsVisible = _file == null;
            _styleHost.IsVisible = _editing && _file != null;
            StateChanged?.Invoke();
        }

        /// <summary>Riassunto per la barra: pagine, modifiche, firma digitale in attesa.</summary>
        public string Summary()
        {
            if (_file == null) return "";
            int changes = _items.Count(i => !IsNoOp(i)) + ChangedFields().Count + CommentChanges + LinkChanges + DesignChanges + _bakedChanges;
            var parts = new List<string> { F("editor.summaryPages", _file.PageCount) };
            if (changes > 0) parts.Add(F("editor.summaryChanges", changes));
            if (_digital != null)
                parts.Add(F(_digital.Box == null ? "editor.summaryDigitalInvisible" : "editor.summaryDigital", DigitalSigning.DisplayName(_digital.Certificate)));
            return string.Join(" · ", parts);
        }

        /// <summary>L'insieme delle modifiche da applicare (anche per i controlli automatici).</summary>
        internal EditSet BuildEdits()
        {
            var edits = new EditSet();
            edits.Items.AddRange(_items.Where(i => !IsNoOp(i)));
            foreach (var (k, v) in ChangedFields()) edits.Fields[k] = v;
            edits.OriginalComments = _originalComments;
            edits.Comments = _comments.ToList();
            edits.OriginalLinks = _originalLinks;
            edits.Links = _links.ToList();
            edits.RedactionFill = Argb.Black;
            edits.OriginalDesign = _originalDesign;
            edits.Design = _design.ToList();
            return edits;
        }

        /// <summary>
        /// Salva sul file stesso. Con una firma digitale da applicare, o se il file ne ha già (si
        /// invaliderebbero), si chiede invece dove salvare la copia.
        /// </summary>
        public async Task<bool> SaveAsync()
        {
            CommitInlineEditor();
            if (_file == null) return false;
            if (!HasChanges)
            {
                Main.SetStatus(T("reader.nothingToSave"));
                return true;
            }
            if (_digital != null || HasSignatures) return await SaveAsAsync();
            return await SaveToAsync(_file.Path);
        }

        /// <summary>Salva una copia con un nome nuovo, che poi resta aperta.</summary>
        public async Task<bool> SaveAsAsync()
        {
            CommitInlineEditor();
            if (_file == null) return false;
            var name = Path.GetFileNameWithoutExtension(_file.Path);
            var suggested = _digital != null ? F("editor.signedName", name) : HasChanges ? F("editor.editedName", name) : name;
            var output = await Pick.SaveFile(this, T("editor.saveTitle"), suggested, Pick.PdfFiles, Path.GetDirectoryName(_file.Path));
            if (output == null) return false;
            if (!HasChanges)
            {
                // nessuna modifica: una copia identica del file
                bool copied = await RunAsync(T("editor.saving"), () => Task.Run(() => File.Copy(_file.Path, output, overwrite: true)));
                if (copied) await LoadAsync(output, confirm: false, page: _currentPage);
                return copied;
            }
            return await SaveToAsync(output);
        }

        /// <summary>Salva in <paramref name="output"/> (anche il file stesso) e riapre il file salvato, così si continua da lì.</summary>
        internal async Task<bool> SaveToAsync(string output)
        {
            if (_file == null) return false;
            var file = _file;
            var edits = BuildEdits();
            var digital = _digital;
            int page = _currentPage;
            // si scrive accanto e poi si sostituisce: se qualcosa va storto il file resta com'era
            string temp = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(output)) ?? ".", "." + Path.GetFileName(output) + "." + Guid.NewGuid().ToString("N")[..8] + ".tmp");
            bool ok = await RunAsync(T(digital != null ? "editor.signing" : "editor.saving"), () => Task.Run(() =>
            {
                try
                {
                    if (file.Working != null) PdfEditor.Apply(file.Working, edits, temp, digital);
                    else PdfEditor.Apply(file.Path, file.Password, edits, temp, digital);
                    File.Copy(temp, output, overwrite: true);
                }
                finally
                {
                    try { File.Delete(temp); } catch (IOException) { /* resta un file nascosto */ }
                }
            }));
            if (!ok) return false;
            await LoadAsync(output, confirm: false, page: page);
            string message = F(digital != null ? "editor.savedSigned" : "editor.saved", Path.GetFileName(output));
            if (digital != null)
            {
                var checks = await Task.Run(() => DigitalSigning.Verify(output));
                if (!checks.Any(c => c.Valid && c.CoversWholeFile)) message = T("editor.signCheckFailed");
            }
            ShowResult(message, output);
            return true;
        }

        /// <summary>Riapre il file com'è sul disco, buttando le modifiche.</summary>
        public async Task RevertAsync()
        {
            if (_file == null) return;
            await LoadAsync(_file.Path, confirm: true, page: _currentPage);
        }

        public override void Dispose()
        {
            _file?.Dispose();
            _file = null;
        }
    }

    /// <summary>Simbolo (linee su griglia 24×24) e testo per i pulsanti dell'editor.</summary>
    internal sealed class ContentIcon : StackPanel
    {
        public ContentIcon(string geometry, string text)
        {
            Orientation = Orientation.Horizontal;
            Spacing = 6;
            var icon = new PathIcon(Geometry.Parse(geometry)) { Width = 16, Height = 16 };
            Children.Add(icon);
            Children.Add(new TextBlock { Text = text, VerticalAlignment = VerticalAlignment.Center });
        }

        /// <summary>Il simbolo disegnato a tratto, nel colore del testo del pulsante.</summary>
        private sealed class PathIcon : Control
        {
            private readonly Geometry _geometry;

            public PathIcon(Geometry geometry) => _geometry = geometry;

            public override void Render(DrawingContext context)
            {
                double s = Math.Min(Bounds.Width, Bounds.Height) / 24.0;
                var brush = (Parent as StackPanel)?.Children.OfType<TextBlock>().FirstOrDefault()?.Foreground ?? Brushes.Gray;
                var pen = new Pen(brush, 1.8, lineCap: PenLineCap.Round, lineJoin: PenLineJoin.Round);
                using (context.PushTransform(Matrix.CreateScale(s, s)))
                    context.DrawGeometry(null, pen, _geometry);
            }
        }
    }
}
