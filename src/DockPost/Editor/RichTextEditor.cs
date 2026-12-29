using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Media.TextFormatting;
using Avalonia.Threading;
using Avalonia.Utilities;

namespace DockPost.Editor
{
    /// <summary>
    /// Editor di testo ricco: grassetto, corsivo, sottolineato, barrato, colori, caratteri e dimensioni, elenchi,
    /// rientri, allineamento, link e immagini. Disegna ogni paragrafo con un TextLayout di Avalonia; tastiera e mouse
    /// come in un normale editor (frecce, Maiusc, Ctrl, doppio clic, trascinamento); annulla e ripeti.
    /// Messo in uno ScrollViewer cresce in altezza con il testo.
    /// </summary>
    public sealed class RichTextEditor : Control
    {
        private const double ParaSpacing = 4;
        private const double IndentWidth = 28;
        private const double ListGutter = 22;

        private RichDocument _doc = new();
        private Pos _caret;
        private Pos _anchor;
        private RunStyle? _pending;
        private double? _desiredX;
        private bool _caretVisible = true;
        private readonly DispatcherTimer _blink = new() { Interval = TimeSpan.FromMilliseconds(530) };
        private readonly List<(RichDocument Doc, Pos Caret)> _undo = new();
        private readonly List<(RichDocument Doc, Pos Caret)> _redo = new();
        private string _lastEdit = "";
        private DateTime _lastEditTime;

        private sealed class Laid
        {
            public double Top;
            public double Left;
            public double Height;
            public TextLayout? Layout;
            public Bitmap? Image;
            public Size ImageSize;

            /// <summary>0 = a tutta larghezza; 1 = immagine con il testo accanto; 2 = testo accanto a un'immagine.</summary>
            public int Side;

            /// <summary>Fin dove arriva il paragrafo per i clic (per l'immagine e l'ultimo paragrafo accanto: fondo del gruppo).</summary>
            public double HitBottom;

            /// <summary>Riga verticale tra immagine e testo (x), o null.</summary>
            public double? RuleX;
        }

        private const double BesideGap = 12;

        private List<Laid>? _layout;
        private double _layoutWidth = -1;
        private readonly Dictionary<Para, Bitmap?> _bitmaps = new();

        public RichTextEditor()
        {
            Focusable = true;
            Cursor = new Cursor(StandardCursorType.Ibeam);
            ClipToBounds = false;
            _blink.Tick += (_, _) => { _caretVisible = !_caretVisible; InvalidateVisual(); };
        }

        public string DefaultFont { get; set; } = "Segoe UI";
        public double DefaultSize { get; set; } = 11; // punti

        /// <summary>Larghezza massima con cui entra un'immagine nuova (null = quella originale); poi si cambia con il clic destro.</summary>
        public double? MaxNewImageWidth { get; set; }

        /// <summary>Il documento è cambiato (per il conteggio delle parole e "modificato").</summary>
        public event Action? TextChanged;

        /// <summary>La posizione o la selezione è cambiata (per accendere i pulsanti della barra).</summary>
        public event Action? SelectionChanged;

        public RichDocument Document
        {
            get => _doc;
            set
            {
                _doc = value;
                _caret = _anchor = _doc.End;
                _undo.Clear();
                _redo.Clear();
                Invalidate();
                TextChanged?.Invoke();
            }
        }

        public bool HasSelection => _caret != _anchor;
        public Pos SelectionStart => _caret < _anchor ? _caret : _anchor;
        public Pos SelectionEnd => _caret < _anchor ? _anchor : _caret;

        public void SetCaret(Pos pos, bool extend = false)
        {
            _caret = _doc.Clamp(pos);
            if (!extend) _anchor = _caret;
            _pending = null;
            _desiredX = null;
            ResetBlink();
            InvalidateVisual();
            SelectionChanged?.Invoke();
            ShowCaret();
        }

        /// <summary>Scorre quanto serve perché il cursore si veda mentre si scrive.</summary>
        private void ShowCaret()
        {
            if (!IsFocused) return;
            Dispatcher.UIThread.Post(() => { if (IsFocused && Bounds.Width > 0) this.BringIntoView(CaretRect().Inflate(4)); }, DispatcherPriority.Background);
        }

        public void SelectAll()
        {
            _anchor = new Pos(0, 0);
            _caret = _doc.End;
            InvalidateVisual();
            SelectionChanged?.Invoke();
        }

        /// <summary>Stile in vigore al cursore (per i pulsanti della barra).</summary>
        public RunStyle CurrentStyle =>
            _pending ?? (HasSelection
                ? _doc.Paras[SelectionStart.Para].StyleAt(Math.Min(SelectionStart.Offset + 1, _doc.Paras[SelectionStart.Para].Length))
                : _doc.Paras[_caret.Para].StyleAt(_caret.Offset));

        public Para CurrentParagraph => _doc.Paras[_caret.Para];

        // ---- Modifiche con annulla ------------------------------------------------------------------------

        private void Snapshot(string kind)
        {
            bool coalesce = kind == "type" && _lastEdit == "type" && DateTime.UtcNow - _lastEditTime < TimeSpan.FromSeconds(1.5);
            _lastEdit = kind;
            _lastEditTime = DateTime.UtcNow;
            if (coalesce) return;
            _undo.Add((_doc.Clone(), _caret));
            if (_undo.Count > 200) _undo.RemoveAt(0);
            _redo.Clear();
        }

        private void Changed()
        {
            Invalidate();
            ResetBlink();
            TextChanged?.Invoke();
            SelectionChanged?.Invoke();
            ShowCaret();
        }

        public void Undo()
        {
            if (_undo.Count == 0) return;
            _redo.Add((_doc.Clone(), _caret));
            var (doc, caret) = _undo[^1];
            _undo.RemoveAt(_undo.Count - 1);
            _doc = doc;
            _caret = _anchor = _doc.Clamp(caret);
            _lastEdit = "";
            Changed();
        }

        public void Redo()
        {
            if (_redo.Count == 0) return;
            _undo.Add((_doc.Clone(), _caret));
            var (doc, caret) = _redo[^1];
            _redo.RemoveAt(_redo.Count - 1);
            _doc = doc;
            _caret = _anchor = _doc.Clamp(caret);
            _lastEdit = "";
            Changed();
        }

        private void DeleteSelection()
        {
            if (!HasSelection) return;
            _caret = _anchor = _doc.Delete(SelectionStart, SelectionEnd);
        }

        public void InsertText(string text)
        {
            if (string.IsNullOrEmpty(text)) return;
            Snapshot(text.Length == 1 && text != "\n" ? "type" : "insert");
            var style = CurrentStyle;
            if (style.Link != null && !HasSelection && _pending == null) style = style with { Link = null, Underline = false, Color = null };
            DeleteSelection();
            _caret = _anchor = _doc.Insert(_caret, text, style);
            _pending = null;
            _desiredX = null;
            Changed();
        }

        /// <summary>Applica uno stile alla selezione, oppure a quello che si scriverà se non c'è selezione.</summary>
        public void ApplyStyle(Func<RunStyle, RunStyle> change)
        {
            if (!HasSelection)
            {
                _pending = change(CurrentStyle);
                SelectionChanged?.Invoke();
                return;
            }
            Snapshot("style");
            _doc.ApplyStyle(SelectionStart, SelectionEnd, change);
            Changed();
        }

        public bool SelectionAll(Func<RunStyle, bool> test) =>
            HasSelection ? _doc.All(SelectionStart, SelectionEnd, test) : test(CurrentStyle);

        public void ToggleBold() { bool on = SelectionAll(s => s.Bold); ApplyStyle(s => s with { Bold = !on }); }
        public void ToggleItalic() { bool on = SelectionAll(s => s.Italic); ApplyStyle(s => s with { Italic = !on }); }
        public void ToggleUnderline() { bool on = SelectionAll(s => s.Underline); ApplyStyle(s => s with { Underline = !on }); }
        public void ToggleStrike() { bool on = SelectionAll(s => s.Strike); ApplyStyle(s => s with { Strike = !on }); }
        public void SetColor(Color? color) => ApplyStyle(s => s with { Color = color });
        public void SetHighlight(Color? color) => ApplyStyle(s => s with { Highlight = color });
        public void SetFont(string? font) => ApplyStyle(s => s with { Font = font });
        public void SetSize(double? size) => ApplyStyle(s => s with { Size = size });

        public void ClearFormatting()
        {
            if (HasSelection) ApplyStyle(s => s with { Bold = false, Italic = false, Underline = false, Strike = false, Color = null, Highlight = null, Font = null, Size = null });
            else _pending = default;
            foreach (var p in _doc.ParagraphsIn(SelectionStart, SelectionEnd)) { p.Align = TextAlignment.Left; p.List = ListKind.None; p.Indent = 0; }
            Changed();
        }

        // ---- Copia formato -------------------------------------------------------------------------------

        private sealed record CopiedFormat(RunStyle Style, TextAlignment Align, ListKind List, int Indent, bool Paragraph);
        private CopiedFormat? _format;
        private bool _keepFormat;
        private static readonly Cursor TextCursor = new(StandardCursorType.Ibeam);
        private static readonly Cursor FormatCursor = new(StandardCursorType.Cross);

        /// <summary>Copia formato è attivo: il prossimo testo selezionato prende il formato copiato.</summary>
        public bool CopyingFormat => _format != null;

        /// <summary>Copia formato si è acceso o spento (per il pulsante della barra).</summary>
        public event Action? CopyingFormatChanged;

        /// <summary>
        /// Copia il formato della selezione (o del punto in cui si scrive) per darlo al testo che si seleziona dopo.
        /// Con <paramref name="keep"/> vale per più selezioni, fino a Esc o a un altro clic sul pulsante.
        /// </summary>
        public void CopyFormat(bool keep = false)
        {
            var style = CurrentStyle;
            // il colore e la sottolineatura di un link sono del link, non del formato
            if (style.Link != null) style = style with { Link = null, Underline = false, Color = null };
            var para = _doc.Paras[SelectionStart.Para];
            // elenco, rientro e allineamento solo se si è scelto un paragrafo intero, come in Word
            bool whole = !HasSelection || WholeParagraphs(SelectionStart, SelectionEnd).Any();
            _format = new CopiedFormat(style, para.Align, para.List, para.Indent, whole);
            _keepFormat = keep;
            Cursor = FormatCursor;
            CopyingFormatChanged?.Invoke();
        }

        public void StopCopyingFormat()
        {
            if (_format == null) return;
            _format = null;
            Cursor = TextCursor;
            CopyingFormatChanged?.Invoke();
        }

        private IEnumerable<Para> WholeParagraphs(Pos from, Pos to)
        {
            for (int i = from.Para; i <= to.Para; i++)
                if (_doc.Paras[i] is { Image: null } p && (i > from.Para || from.Offset == 0) && (i < to.Para || to.Offset >= p.Length) && (p.Length > 0 || i < to.Para)) yield return p;
        }

        /// <summary>Dà il formato copiato alla selezione, o alla parola su cui si è fatto clic; si annulla con Ctrl+Z.</summary>
        internal void PasteFormat()
        {
            if (_format is not { } format) return;
            var (from, to) = (SelectionStart, SelectionEnd);
            if (from == to)
            {
                var text = _doc.Paras[from.Para].Text;
                int start = Math.Min(from.Offset, text.Length), end = start;
                while (start > 0 && !char.IsWhiteSpace(text[start - 1])) start--;
                while (end < text.Length && !char.IsWhiteSpace(text[end])) end++;
                (from, to) = (new Pos(from.Para, start), new Pos(from.Para, end));
            }
            // clic nel vuoto: si aspetta ancora il testo
            if (from == to) return;
            Snapshot("style");
            _doc.ApplyStyle(from, to, s => s.Link == null ? format.Style : format.Style with { Link = s.Link, Underline = s.Underline, Color = s.Color });
            if (format.Paragraph && HasSelection)
                foreach (var p in WholeParagraphs(from, to)) (p.Align, p.List, p.Indent) = (format.Align, format.List, format.Indent);
            if (!_keepFormat) StopCopyingFormat();
            Changed();
        }

        private void ChangeParagraphs(Action<Para> change)
        {
            Snapshot("para");
            foreach (var p in _doc.ParagraphsIn(SelectionStart, SelectionEnd)) change(p);
            Changed();
        }

        public void SetAlign(TextAlignment align) => ChangeParagraphs(p => p.Align = align);

        public void ToggleList(ListKind kind)
        {
            bool all = _doc.ParagraphsIn(SelectionStart, SelectionEnd).All(p => p.List == kind);
            ChangeParagraphs(p => p.List = all ? ListKind.None : kind);
        }

        public void Indent(int delta) => ChangeParagraphs(p => p.Indent = Math.Clamp(p.Indent + delta, 0, 8));

        public void InsertLink(string url, string? text)
        {
            var link = Engine.Blocks.SafeLink(url);
            if (link == null) return;
            Snapshot("link");
            var linkStyle = CurrentStyle with { Link = link, Underline = true, Color = Color.Parse("#1A5FB4") };
            if (HasSelection && string.IsNullOrEmpty(text))
                _doc.ApplyStyle(SelectionStart, SelectionEnd, s => s with { Link = link, Underline = true, Color = Color.Parse("#1A5FB4") });
            else
            {
                DeleteSelection();
                _caret = _anchor = _doc.Insert(_caret, string.IsNullOrEmpty(text) ? url : text!, linkStyle);
            }
            Changed();
        }

        public void InsertImage(byte[] data, string name, string type)
        {
            Snapshot("image");
            DeleteSelection();
            _caret = _anchor = _doc.InsertImage(_caret, data, name, type);
            var para = _doc.Paras[_caret.Para - 1];
            if (MaxNewImageWidth is { } max && BitmapOf(para) is { } bmp && bmp.Size.Width > max) para.ImageWidth = max;
            Changed();
        }

        /// <summary>Inserisce al cursore i paragrafi di un altro documento, con il loro stile.</summary>
        public void InsertDocument(RichDocument other)
        {
            Snapshot("insert");
            DeleteSelection();
            _caret = _anchor = _doc.InsertDocument(_caret, other);
            _pending = null;
            Changed();
        }

        /// <summary>Cambia la firma del messaggio (null la toglie); si annulla con Ctrl+Z.</summary>
        public void SetSignature(RichDocument? signature)
        {
            Snapshot("signature");
            _doc.SetSignature(signature);
            _caret = _anchor = _doc.Clamp(_caret);
            _pending = null;
            Changed();
        }

        private Bitmap? BitmapOf(Para p)
        {
            if (_bitmaps.TryGetValue(p, out var bmp)) return bmp;
            try { using var ms = new MemoryStream(p.Image!); bmp = new Bitmap(ms); } catch (Exception) { bmp = null; }
            return _bitmaps[p] = bmp;
        }

        private void ShowEditMenu()
        {
            var menu = new MenuFlyout();
            MenuItem Item(string key, string glyph, string gesture, bool enabled, Func<System.Threading.Tasks.Task> run)
            {
                var item = new MenuItem { Header = DockPost.Text.T(key), Icon = Views.Icons.Glyph(glyph, 13), InputGesture = KeyGesture.Parse(gesture), IsEnabled = enabled };
                item.Click += async (_, _) => await run();
                menu.Items.Add(item);
                return item;
            }
            Item("edit.cut", Views.Icons.Cut, "Ctrl+X", HasSelection, async () =>
            {
                await CopyAsync();
                Snapshot("delete");
                DeleteSelection();
                Changed();
            });
            Item("edit.copy", Views.Icons.Copy, "Ctrl+C", HasSelection, CopyAsync);
            Item("edit.paste", Views.Icons.Paste, "Ctrl+V", true, PasteAsync);
            Item("edit.pasteValues", Views.Icons.PasteValues, "Ctrl+Shift+V", true, PasteValuesAsync);
            menu.Items.Add(new Separator());
            var format = new MenuItem { Header = DockPost.Text.T("edit.copyFormat"), Icon = Views.Icons.Brush(13) };
            format.Click += (_, _) => CopyFormat();
            menu.Items.Add(format);
            menu.Items.Add(new Separator());
            Item("edit.selectAll", Views.Icons.CheckMark, "Ctrl+A", true, () => { SelectAll(); return System.Threading.Tasks.Task.CompletedTask; });
            menu.ShowAt(this, showAtPointer: true);
        }

        private void ShowImageMenu(Para para)
        {
            var menu = new MenuFlyout();
            foreach (var width in new double?[] { 80, 120, 200, 320, 480, null })
            {
                var item = new MenuItem
                {
                    Header = width is { } w ? DockPost.Text.F("image.width", w) : DockPost.Text.T("image.original"),
                    Icon = para.ImageWidth == width ? Views.Icons.Glyph(Views.Icons.CheckMark, 12) : null,
                };
                item.Click += (_, _) =>
                {
                    if (!_doc.Paras.Contains(para)) return;
                    Snapshot("image");
                    para.ImageWidth = width;
                    Changed();
                };
                menu.Items.Add(item);
            }
            menu.Items.Add(new Separator());
            void Place(string key, bool beside, bool rule, bool check)
            {
                var item = new MenuItem { Header = DockPost.Text.T(key), Icon = check ? Views.Icons.Glyph(Views.Icons.CheckMark, 12) : null };
                item.Click += (_, _) => SetImageBeside(para, beside, rule);
                menu.Items.Add(item);
            }
            Place("image.above", false, false, !para.ImageBeside);
            Place("image.beside", true, para.BesideRule, para.ImageBeside && !para.BesideRule);
            Place("image.besideRule", true, true, para.ImageBeside && para.BesideRule);
            menu.ShowAt(this, showAtPointer: true);
        }

        /// <summary>Testo accanto all'immagine (a destra, con o senza riga verticale) oppure sotto; si annulla con Ctrl+Z.</summary>
        public void SetImageBeside(Para image, bool beside, bool rule)
        {
            if (!_doc.Paras.Contains(image)) return;
            Snapshot("image");
            _doc.SetBeside(image, beside, rule);
            _caret = _anchor = _doc.Clamp(_caret);
            Changed();
        }

        // ---- Disposizione e disegno ----------------------------------------------------------------------

        private void Invalidate()
        {
            _layout = null;
            InvalidateMeasure();
            InvalidateVisual();
        }

        private IBrush TextBrush => (IBrush?)this.FindResource(ActualThemeVariant, "DockText") ?? Brushes.Black;

        /// <summary>
        /// Con il tema scuro i colori scuri (il grigio di una firma) si vedrebbero appena: si schiariscono solo sullo
        /// schermo, nel messaggio restano quelli scelti.
        /// </summary>
        private Color Readable(Color c)
        {
            if (ActualThemeVariant != Avalonia.Styling.ThemeVariant.Dark) return c;
            var hsl = c.ToHsl();
            return hsl.L >= 0.55 ? c : new HslColor(1, hsl.H, hsl.S, 1 - hsl.L).ToRgb();
        }

        private static double Px(double points) => points * 96.0 / 72.0;

        private Typeface Face(RunStyle s) => new(s.Font ?? DefaultFont, s.Italic ? FontStyle.Italic : FontStyle.Normal, s.Bold ? FontWeight.Bold : FontWeight.Normal);

        private List<Laid> Layout(double width)
        {
            if (_layout != null && Math.Abs(_layoutWidth - width) < 0.5) return _layout;
            foreach (var l in _layout ?? new()) l.Layout?.Dispose();
            _layoutWidth = width;
            var list = new List<Laid>();
            double y = 0;
            var brush = TextBrush;
            // immagine con il testo accanto: i paragrafi che seguono partono dalla sua cima, spostati a destra
            int besideLeft = 0;
            double besideOffset = 0, groupBottom = 0;
            Laid? groupImage = null;
            for (int index = 0; index < _doc.Paras.Count; index++)
            {
                var p = _doc.Paras[index];
                bool inGroup = besideLeft > 0 && p.Image == null;
                var laid = new Laid { Top = y, Left = (inGroup ? besideOffset : 0) + p.Indent * IndentWidth + (p.List != ListKind.None ? ListGutter : 0), Side = inGroup ? 2 : 0 };
                double maxW = Math.Max(40, width - laid.Left);
                int beside = p.Image != null ? _doc.BesideCount(index) : 0;
                if (p.Image != null)
                {
                    var bmp = BitmapOf(p);
                    laid.Image = bmp;
                    var size = bmp?.Size ?? new Size(120, 80);
                    double room = beside > 0 ? Math.Max(40, width * 0.45) : maxW;
                    double scale = Math.Min(p.ImageWidth ?? size.Width, room) / Math.Max(1, size.Width);
                    laid.ImageSize = new Size(size.Width * scale, size.Height * scale);
                    laid.Height = laid.ImageSize.Height;
                    if (beside == 0 && p.Align == TextAlignment.Center) laid.Left += (maxW - laid.ImageSize.Width) / 2;
                    else if (beside == 0 && p.Align == TextAlignment.Right) laid.Left += maxW - laid.ImageSize.Width;
                }
                else
                {
                    var text = p.Text;
                    var first = p.Runs.Count > 0 ? p.Runs[0].Style : default;
                    var overrides = new List<ValueSpan<TextRunProperties>>();
                    int pos = 0;
                    foreach (var r in p.Runs)
                    {
                        if (r.Text.Length == 0) continue;
                        var s = r.Style;
                        TextDecorationCollection? deco = null;
                        if (s.Underline && s.Strike) deco = new TextDecorationCollection(TextDecorations.Underline.Concat(TextDecorations.Strikethrough));
                        else if (s.Underline) deco = TextDecorations.Underline;
                        else if (s.Strike) deco = TextDecorations.Strikethrough;
                        var props = new GenericTextRunProperties(Face(s), Px(s.Size ?? DefaultSize), deco,
                            s.Color is { } c ? new SolidColorBrush(s.Highlight == null ? Readable(c) : c) : brush,
                            s.Highlight is { } h ? new SolidColorBrush(h) : null);
                        overrides.Add(new ValueSpan<TextRunProperties>(pos, r.Text.Length, props));
                        pos += r.Text.Length;
                    }
                    laid.Layout = new TextLayout(text.Length == 0 ? "​" : text, Face(first), Px(first.Size ?? DefaultSize), brush,
                        textAlignment: p.Align, textWrapping: TextWrapping.Wrap, maxWidth: maxW,
                        textStyleOverrides: text.Length == 0 ? null : overrides);
                    laid.Height = laid.Layout.Height;
                }
                laid.HitBottom = laid.Top + laid.Height;
                list.Add(laid);
                if (beside > 0)
                {
                    laid.Side = 1;
                    besideLeft = beside;
                    besideOffset = laid.Left + laid.ImageSize.Width + BesideGap * 2 + (p.BesideRule ? 1 : 0);
                    if (p.BesideRule) laid.RuleX = laid.Left + laid.ImageSize.Width + BesideGap;
                    groupBottom = laid.Top + laid.Height;
                    groupImage = laid;
                    continue; // il testo comincia alla stessa altezza
                }
                y += laid.Height + ParaSpacing;
                if (inGroup && --besideLeft == 0 && groupImage != null)
                {
                    double bottom = Math.Max(groupBottom, laid.Top + laid.Height);
                    groupImage.HitBottom = laid.HitBottom = bottom;
                    y = bottom + ParaSpacing;
                    groupImage = null;
                }
            }
            _layout = list;
            return list;
        }

        protected override Size MeasureOverride(Size availableSize)
        {
            double width = double.IsInfinity(availableSize.Width) ? 600 : availableSize.Width;
            var l = Layout(width);
            double height = l.Count == 0 ? 20 : l.Max(x => x.HitBottom);
            return new Size(width, Math.Max(height + 8, MinHeight));
        }

        protected override void OnSizeChanged(SizeChangedEventArgs e)
        {
            base.OnSizeChanged(e);
            if (Math.Abs(e.NewSize.Width - _layoutWidth) > 0.5) Invalidate();
        }

        public override void Render(DrawingContext context)
        {
            context.FillRectangle(Brushes.Transparent, new Rect(Bounds.Size));
            var l = Layout(Bounds.Width);
            var selBrush = new SolidColorBrush(AppInfo.Accent, IsFocused ? 0.30 : 0.15);
            var (s, e) = (SelectionStart, SelectionEnd);
            int number = 0;
            for (int i = 0; i < l.Count; i++)
            {
                var laid = l[i];
                var p = _doc.Paras[i];
                if (laid.Top > Bounds.Height + 2000) break;
                if (p.List == ListKind.Number) number++; else if (p.List == ListKind.None) number = 0;
                if (p.List != ListKind.None && laid.Layout != null)
                {
                    var bullet = p.List == ListKind.Bullet ? (p.Indent % 2 == 0 ? "•" : "◦") : number + ".";
                    var firstStyle = p.Runs.Count > 0 ? p.Runs[0].Style : default;
                    using var bl = new TextLayout(bullet, Face(default), Px(firstStyle.Size ?? DefaultSize), TextBrush);
                    bl.Draw(context, new Point(laid.Left - ListGutter + 2, laid.Top));
                }
                if (laid.RuleX is { } rx)
                    context.FillRectangle(new SolidColorBrush(Colors.Gray, 0.7), new Rect(rx, laid.Top, 1, laid.HitBottom - laid.Top));
                if (laid.Image != null)
                {
                    context.DrawImage(laid.Image, new Rect(laid.Left, laid.Top, laid.ImageSize.Width, laid.ImageSize.Height));
                    if (HasSelection && i >= s.Para && i <= e.Para && !(i == e.Para && e.Offset == 0))
                        context.FillRectangle(selBrush, new Rect(laid.Left, laid.Top, laid.ImageSize.Width, laid.ImageSize.Height));
                }
                else if (laid.Layout != null)
                {
                    if (HasSelection && i >= s.Para && i <= e.Para)
                    {
                        int start = i == s.Para ? s.Offset : 0;
                        int end = i == e.Para ? e.Offset : p.Length;
                        if (end > start)
                            foreach (var r in laid.Layout.HitTestTextRange(start, end - start))
                                context.FillRectangle(selBrush, r.Translate(new Vector(laid.Left, laid.Top)));
                        else if (i != e.Para)
                            context.FillRectangle(selBrush, new Rect(laid.Left, laid.Top, 6, laid.Height));
                    }
                    laid.Layout.Draw(context, new Point(laid.Left, laid.Top));
                }
            }
            if (IsFocused && _caretVisible && !HasSelection)
            {
                var r = CaretRect();
                context.FillRectangle(TextBrush, new Rect(r.X, r.Y, 1.5, r.Height));
            }
        }

        private Rect CaretRect()
        {
            var l = Layout(Bounds.Width);
            var laid = l[_caret.Para];
            if (laid.Layout == null)
                return new Rect(laid.Left + (_caret.Offset > 0 ? laid.ImageSize.Width + 2 : -3), laid.Top, 1, laid.Height);
            var r = laid.Layout.HitTestTextPosition(_doc.Paras[_caret.Para].Length == 0 ? 0 : _caret.Offset);
            return new Rect(laid.Left + r.X, laid.Top + r.Y, 1, Math.Max(r.Height, 14));
        }

        /// <summary>Posizione del documento più vicina a un punto del controllo.</summary>
        public Pos HitTest(Point point)
        {
            var l = Layout(Bounds.Width);
            int index = l.Count - 1;
            for (int i = 0; i < l.Count; i++)
            {
                var c = l[i];
                if (point.Y >= c.HitBottom + ParaSpacing / 2) continue;
                // accanto a un'immagine: conta anche da che parte si clicca
                if (c.Side == 1 && point.X > c.Left + c.ImageSize.Width + BesideGap) continue;
                if (c.Side == 2 && point.X < c.Left - BesideGap && point.Y >= c.Top) continue;
                index = i;
                break;
            }
            var laid = l[index];
            if (laid.Layout == null) return new Pos(index, point.X > laid.Left + laid.ImageSize.Width / 2 ? 1 : 0);
            var hit = laid.Layout.HitTestPoint(new Point(point.X - laid.Left, Math.Clamp(point.Y - laid.Top, 0, laid.Height - 1)));
            return _doc.Clamp(new Pos(index, hit.TextPosition));
        }

        // ---- Tastiera ------------------------------------------------------------------------------------

        private void ResetBlink()
        {
            _caretVisible = true;
            _blink.Stop();
            if (IsFocused) _blink.Start();
        }

        protected override void OnGotFocus(FocusChangedEventArgs e)
        {
            base.OnGotFocus(e);
            ResetBlink();
            InvalidateVisual();
        }

        protected override void OnLostFocus(FocusChangedEventArgs e)
        {
            base.OnLostFocus(e);
            _blink.Stop();
            InvalidateVisual();
        }

        protected override void OnTextInput(TextInputEventArgs e)
        {
            base.OnTextInput(e);
            if (string.IsNullOrEmpty(e.Text)) return;
            var text = new string(e.Text.Where(ch => !char.IsControl(ch)).ToArray());
            if (text.Length == 0) return;
            InsertText(text);
            e.Handled = true;
        }

        private Pos Left(Pos p, bool word)
        {
            if (p.Offset == 0) return p.Para == 0 ? p : new Pos(p.Para - 1, _doc.Paras[p.Para - 1].Length);
            if (!word) return new Pos(p.Para, p.Offset - 1);
            var text = _doc.Paras[p.Para].Text;
            int i = Math.Min(p.Offset, text.Length);
            while (i > 0 && char.IsWhiteSpace(text[i - 1])) i--;
            while (i > 0 && !char.IsWhiteSpace(text[i - 1])) i--;
            return new Pos(p.Para, i);
        }

        private Pos Right(Pos p, bool word)
        {
            int len = _doc.Paras[p.Para].Length;
            if (p.Offset >= len) return p.Para >= _doc.Paras.Count - 1 ? p : new Pos(p.Para + 1, 0);
            if (!word) return new Pos(p.Para, p.Offset + 1);
            var text = _doc.Paras[p.Para].Text;
            int i = p.Offset;
            while (i < text.Length && !char.IsWhiteSpace(text[i])) i++;
            while (i < text.Length && char.IsWhiteSpace(text[i])) i++;
            return new Pos(p.Para, i);
        }

        private (int Start, int End) LineAt(Pos p)
        {
            var laid = Layout(Bounds.Width)[p.Para];
            if (laid.Layout == null) return (0, _doc.Paras[p.Para].Length);
            int li = laid.Layout.GetLineIndexFromCharacterIndex(p.Offset, false);
            var line = laid.Layout.TextLines[Math.Clamp(li, 0, laid.Layout.TextLines.Count - 1)];
            int end = line.FirstTextSourceIndex + line.Length - line.NewLineLength;
            if (end > line.FirstTextSourceIndex && li < laid.Layout.TextLines.Count - 1 && line.TrailingWhitespaceLength > 0) end--;
            return (line.FirstTextSourceIndex, Math.Min(end, _doc.Paras[p.Para].Length));
        }

        private Pos Vertical(Pos p, int direction)
        {
            var rect = CaretRectFor(p);
            _desiredX ??= rect.X;
            double y = direction < 0 ? rect.Y - 4 : rect.Bottom + 4;
            if (y < 0) return new Pos(0, 0);
            var l = Layout(Bounds.Width);
            if (y > l.Max(x => x.HitBottom)) return _doc.End;
            return HitTest(new Point(_desiredX.Value, y));
        }

        private Rect CaretRectFor(Pos p)
        {
            var saved = _caret;
            _caret = p;
            var r = CaretRect();
            _caret = saved;
            return r;
        }

        protected override async void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            bool ctrl = e.KeyModifiers.HasFlag(KeyModifiers.Control) || e.KeyModifiers.HasFlag(KeyModifiers.Meta);
            bool shift = e.KeyModifiers.HasFlag(KeyModifiers.Shift);
            void Move(Pos to, bool keepX = false)
            {
                var x = _desiredX;
                SetCaret(to, shift);
                if (keepX) _desiredX = x;
            }
            switch (e.Key)
            {
                case Key.Left: Move(!shift && HasSelection ? SelectionStart : Left(_caret, ctrl)); break;
                case Key.Right: Move(!shift && HasSelection ? SelectionEnd : Right(_caret, ctrl)); break;
                case Key.Up: Move(Vertical(_caret, -1), keepX: true); break;
                case Key.Down: Move(Vertical(_caret, 1), keepX: true); break;
                case Key.Home: Move(ctrl ? new Pos(0, 0) : new Pos(_caret.Para, LineAt(_caret).Start)); break;
                case Key.End: Move(ctrl ? _doc.End : new Pos(_caret.Para, LineAt(_caret).End)); break;
                case Key.Back:
                    if (HasSelection) { Snapshot("delete"); DeleteSelection(); Changed(); break; }
                    var para = CurrentParagraph;
                    if (_caret.Offset == 0 && (para.List != ListKind.None || para.Indent > 0))
                    {
                        // all'inizio di una riga di elenco: prima si toglie l'elenco o il rientro
                        Snapshot("para");
                        if (para.List != ListKind.None) para.List = ListKind.None; else para.Indent--;
                        Changed();
                        break;
                    }
                    var from = Left(_caret, ctrl);
                    if (from == _caret) break;
                    Snapshot("delete");
                    _caret = _anchor = _doc.Delete(from, _caret);
                    Changed();
                    break;
                case Key.Delete:
                    if (HasSelection) { Snapshot("delete"); DeleteSelection(); Changed(); break; }
                    var to = Right(_caret, ctrl);
                    if (to == _caret) break;
                    Snapshot("delete");
                    _caret = _anchor = _doc.Delete(_caret, to);
                    Changed();
                    break;
                case Key.Enter:
                    if (shift) { InsertText("\n"); break; }
                    var current = CurrentParagraph;
                    if (current.List != ListKind.None && current.Length == 0)
                    {
                        // Invio su una riga di elenco vuota chiude l'elenco
                        Snapshot("para");
                        current.List = ListKind.None;
                        Changed();
                        break;
                    }
                    Snapshot("split");
                    DeleteSelection();
                    var style = CurrentStyle;
                    _caret = _anchor = _doc.SplitParagraph(_caret);
                    _pending = style.Link != null ? style with { Link = null, Underline = false, Color = null } : style;
                    Changed();
                    break;
                case Key.Tab:
                    if (CurrentParagraph.List != ListKind.None || HasSelection) Indent(shift ? -1 : 1);
                    else if (!shift) InsertText("    ");
                    break;
                case Key.A when ctrl: SelectAll(); break;
                case Key.B when ctrl: ToggleBold(); break;
                case Key.I when ctrl: ToggleItalic(); break;
                case Key.U when ctrl: ToggleUnderline(); break;
                case Key.Z when ctrl && shift: Redo(); break;
                case Key.Z when ctrl: Undo(); break;
                case Key.Y when ctrl: Redo(); break;
                case Key.C when ctrl: await CopyAsync(); break;
                case Key.X when ctrl:
                    if (!HasSelection) break;
                    await CopyAsync();
                    Snapshot("delete");
                    DeleteSelection();
                    Changed();
                    break;
                case Key.V when ctrl && shift: await PasteValuesAsync(); break;
                case Key.V when ctrl: await PasteAsync(); break;
                case Key.Escape when CopyingFormat: StopCopyingFormat(); break;
                default: return;
            }
            e.Handled = true;
        }

        private IClipboard? Clipboard => TopLevel.GetTopLevel(this)?.Clipboard;

        private async System.Threading.Tasks.Task CopyAsync()
        {
            if (!HasSelection || Clipboard is not { } cb) return;
            await cb.SetTextAsync(_doc.TextIn(SelectionStart, SelectionEnd));
        }

        /// <summary>
        /// Incolla con la formattazione quello che è stato copiato da una mail o da una pagina (caratteri, colori,
        /// link, immagini, logo accanto al testo). Senza, si incolla solo il testo.
        /// </summary>
        public bool PasteFormatted { get; set; }

        /// <summary>Si sta incollando HTML (true) o si è finito (false): le immagini possono richiedere qualche secondo.</summary>
        public event Action<bool>? PastingFormatted;

        /// <summary>Incolla non ha trovato niente negli appunti (o gli appunti non hanno risposto): chi ospita l'editor lo dice.</summary>
        public event Action? PasteFoundNothing;

        /// <summary>
        /// Gli appunti di Windows a volte non rispondono (il programma che ha copiato è occupato, o li prepara solo quando
        /// servono): dopo qualche secondo si lascia perdere invece di restare fermi per sempre.
        /// </summary>
        private static async System.Threading.Tasks.Task<T?> ReadClipboard<T>(Func<System.Threading.Tasks.Task<T?>> read)
        {
            try
            {
                var task = read();
                var done = await System.Threading.Tasks.Task.WhenAny(task, System.Threading.Tasks.Task.Delay(4000));
                return done == task ? await task : default;
            }
            catch (Exception) { return default; }
        }

        private static readonly DataFormat<byte[]> HtmlFormat = DataFormat.CreateBytesPlatformFormat("HTML Format");

        private async System.Threading.Tasks.Task<bool> PasteHtmlAsync(IClipboard cb)
        {
            byte[]? data = null;
            data = await ReadClipboard(() => cb.TryGetValueAsync(HtmlFormat));
            if (data is not { Length: > 0 }) return false;
            var html = HtmlPaste.FromClipboard(data, out var source);
            PastingFormatted?.Invoke(true);
            try
            {
                var doc = await HtmlPaste.ToDocumentAsync(html, source, System.Threading.CancellationToken.None);
                if (doc.IsEmpty) return false;
                PasteDocument(doc);
                return true;
            }
            catch (Exception) { return false; }
            finally { PastingFormatted?.Invoke(false); }
        }

        /// <summary>Inserisce un documento incollato; le immagini senza larghezza entrano al massimo larghe come quelle nuove.</summary>
        public void PasteDocument(RichDocument doc)
        {
            foreach (var p in doc.Paras.Where(p => p.Image != null && p.ImageWidth == null))
                if (MaxNewImageWidth is { } max && BitmapOf(p) is { } bmp && bmp.Size.Width > max) p.ImageWidth = max;
            InsertDocument(doc);
        }

        /// <summary>Incolla quello che c'è negli appunti (Ctrl+V, tasto destro o il pulsante Incolla di chi ospita l'editor).</summary>
        public async System.Threading.Tasks.Task PasteAsync()
        {
            if (Clipboard is not { } cb) { PasteFoundNothing?.Invoke(); return; }
            if (PasteFormatted && await PasteHtmlAsync(cb)) return;
            var text = await ReadClipboard(() => cb.TryGetTextAsync());
            if (!string.IsNullOrEmpty(text)) { InsertText(text); return; }
            using var bitmap = await ReadClipboard(() => cb.TryGetBitmapAsync());
            if (bitmap == null) { PasteFoundNothing?.Invoke(); return; }
            using var ms = new MemoryStream();
            bitmap.Save(ms, PngBitmapEncoderOptions.Default);
            InsertImage(ms.ToArray(), "immagine.png", "image/png");
        }

        /// <summary>
        /// Incolla valori (Ctrl+Maiusc+V): solo il testo degli appunti, che prende il formato del punto in cui si
        /// scrive. Niente caratteri, colori, link o immagini di dove è stato copiato.
        /// </summary>
        public async System.Threading.Tasks.Task PasteValuesAsync()
        {
            var text = Clipboard is { } cb ? await ReadClipboard(() => cb.TryGetTextAsync()) : null;
            if (string.IsNullOrEmpty(text)) PasteFoundNothing?.Invoke();
            else InsertText(text);
        }

        // ---- Mouse ---------------------------------------------------------------------------------------

        private bool _dragging;

        protected override void OnPointerPressed(PointerPressedEventArgs e)
        {
            base.OnPointerPressed(e);
            var point = e.GetCurrentPoint(this);
            if (point.Properties.IsRightButtonPressed && ImageAt(point.Position) is { } image)
            {
                ShowImageMenu(image);
                e.Handled = true;
                return;
            }
            if (point.Properties.IsRightButtonPressed)
            {
                // come in Outlook: taglia, copia e incolla anche con il tasto destro
                Focus();
                ShowEditMenu();
                e.Handled = true;
                return;
            }
            if (!point.Properties.IsLeftButtonPressed) return;
            Focus();
            var pos = HitTest(point.Position);
            if (e.ClickCount == 2)
            {
                var start = Left(Right(pos, false) == pos ? pos : Right(pos, false), true);
                var text = _doc.Paras[pos.Para].Text;
                int end = pos.Offset;
                while (end < text.Length && !char.IsWhiteSpace(text[end])) end++;
                _anchor = start.Para == pos.Para ? start : new Pos(pos.Para, 0);
                _caret = new Pos(pos.Para, end);
                InvalidateVisual();
                SelectionChanged?.Invoke();
            }
            else if (e.ClickCount >= 3)
            {
                _anchor = new Pos(pos.Para, 0);
                _caret = new Pos(pos.Para, _doc.Paras[pos.Para].Length);
                InvalidateVisual();
                SelectionChanged?.Invoke();
            }
            else
            {
                // Ctrl+clic su un link lo apre
                if (e.KeyModifiers.HasFlag(KeyModifiers.Control) && LinkAt(pos) is { } link) { Shell.OpenLink(link); return; }
                SetCaret(pos, e.KeyModifiers.HasFlag(KeyModifiers.Shift));
                _dragging = true;
                e.Pointer.Capture(this);
            }
            e.Handled = true;
        }

        private Para? ImageAt(Point point)
        {
            var l = Layout(Bounds.Width);
            for (int i = 0; i < l.Count; i++)
                if (l[i].Image != null && new Rect(new Point(l[i].Left, l[i].Top), l[i].ImageSize).Contains(point)) return _doc.Paras[i];
            return null;
        }

        private string? LinkAt(Pos pos)
        {
            var p = _doc.Paras[pos.Para];
            int at = 0;
            foreach (var r in p.Runs)
            {
                if (pos.Offset >= at && pos.Offset < at + r.Text.Length) return r.Style.Link;
                at += r.Text.Length;
            }
            return null;
        }

        protected override void OnPointerMoved(PointerEventArgs e)
        {
            base.OnPointerMoved(e);
            var pos = HitTest(e.GetPosition(this));
            ToolTip.SetTip(this, LinkAt(pos) is { } link ? link + "  (Ctrl+clic)" : null);
            if (!_dragging) return;
            _caret = pos;
            InvalidateVisual();
            SelectionChanged?.Invoke();
        }

        protected override void OnPointerReleased(PointerReleasedEventArgs e)
        {
            base.OnPointerReleased(e);
            _dragging = false;
            e.Pointer.Capture(null);
            if (CopyingFormat && e.InitialPressMouseButton == MouseButton.Left) PasteFormat();
        }
    }
}
