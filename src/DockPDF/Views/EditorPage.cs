using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using DockPDF.Engine;

namespace DockPDF.Views
{
    /// <summary>Gli strumenti dell'editor.</summary>
    public enum EditTool
    {
        Select,
        Hand,
        EditText,
        Text,
        Highlight,
        Whiteout,
        Rectangle,
        Ellipse,
        Line,
        Arrow,
        Pen,
        Image,
        Signature,
        DigitalSignature,

        // commenti (annotazioni del PDF); anche Evidenzia e Penna sono commenti
        Note,
        TextBox,
        Underline,
        StrikeOut,
        Squiggly,
        Stamp,
        CommentRectangle,
        CommentEllipse,
        CommentLine,
        CommentArrow,

        // modifica avanzata
        Link,
        Crop,

        // preparazione del modulo: scegliere e spostare i campi, aggiungerne di ogni tipo
        FormSelect,
        FieldText,
        FieldDate,
        FieldCheck,
        FieldRadio,
        FieldCombo,
        FieldList,
        FieldButton,
        FieldSignature,

        // compila e firma: segni e data
        Check,
        Cross,
        Dot,
        LineMark,
        Date,

        // proteggi: zona da oscurare
        Redact,
    }

    /// <summary>Disegno delle modifiche con Avalonia, uguale (a meno dei dettagli dei caratteri) a quello nel PDF.</summary>
    internal static class EditDrawing
    {
        public static FontFamily Family(FontFamilyKind kind) => kind switch
        {
            FontFamilyKind.Serif => new FontFamily("Times New Roman, Liberation Serif, serif"),
            FontFamilyKind.Mono => new FontFamily("Courier New, Liberation Mono, monospace"),
            FontFamilyKind.Script => new FontFamily("Segoe Script, Ink Free, Brush Script MT, cursive"),
            _ => new FontFamily("Arial, Liberation Sans, sans-serif"),
        };

        public static Typeface Typeface(FontFamilyKind kind, bool bold, bool italic) =>
            new(Family(kind), italic ? FontStyle.Italic : FontStyle.Normal, bold ? FontWeight.Bold : FontWeight.Normal);

        public static Color ToColor(Argb c) => Color.FromArgb(c.A, c.R, c.G, c.B);

        public static IBrush Brush(Argb c) => new SolidColorBrush(ToColor(c));

        public static FormattedText Text(string text, FontFamilyKind family, double size, Argb color, bool bold, bool italic, double z, double? width)
        {
            var ft = new FormattedText(text.Length == 0 ? " " : text, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight,
                Typeface(family, bold, italic), Math.Max(1, size * z), Brush(color))
            {
                LineHeight = size * 1.2 * z,
            };
            if (width is { } w && w > 0) ft.MaxTextWidth = w * z;
            return ft;
        }

        private static readonly ConditionalWeakTable<byte[], Bitmap> Images = new();

        public static Bitmap? Image(byte[] data)
        {
            if (Images.TryGetValue(data, out var bitmap)) return bitmap;
            try
            {
                bitmap = new Bitmap(new MemoryStream(data));
                Images.AddOrUpdate(data, bitmap);
                return bitmap;
            }
            catch (Exception)
            {
                return null;
            }
        }

        public static Rect Scale(PageRect r, double z) => new(r.X * z, r.Y * z, r.Width * z, r.Height * z);

        /// <summary>Il riquadro che occupa una modifica (per selezionarla e spostarla), in punti.</summary>
        public static PageRect Bounds(EditItem item, double measuredTextHeight = 0)
        {
            switch (item)
            {
                case TextItem t: return t.Box with { Height = Math.Max(t.Size * 1.2, measuredTextHeight > 0 ? measuredTextHeight : t.Box.Height) };
                case TextReplacement r: return r.Box;
                case ImageChange c: return c.Deleted ? default : c.Box;
                case ShapeItem s: return s.Box;
                case ImageItem i: return i.Box;
                case SignatureItem s: return s.Box;
                case SymbolItem s: return s.Box;
                case RedactionItem r: return r.Box;
                case LineItem l:
                {
                    var r = PageRect.FromCorners(l.From.X, l.From.Y, l.To.X, l.To.Y);
                    double pad = Math.Max(4, l.Width * 2);
                    return new PageRect(r.X - pad, r.Y - pad, r.Width + 2 * pad, r.Height + 2 * pad);
                }
                case InkItem ink:
                {
                    var points = ink.Strokes.SelectMany(s => s).ToList();
                    if (points.Count == 0) return default;
                    double pad = Math.Max(3, ink.Width);
                    double x1 = points.Min(p => p.X), y1 = points.Min(p => p.Y), x2 = points.Max(p => p.X), y2 = points.Max(p => p.Y);
                    return new PageRect(x1 - pad, y1 - pad, x2 - x1 + 2 * pad, y2 - y1 + 2 * pad);
                }
                default: return default;
            }
        }

        /// <summary>La stessa modifica spostata di (dx, dy) punti.</summary>
        public static EditItem Move(EditItem item, double dx, double dy)
        {
            PageRect M(PageRect r) => r with { X = r.X + dx, Y = r.Y + dy };
            PagePoint P(PagePoint p) => new(p.X + dx, p.Y + dy);
            return item switch
            {
                TextItem t => t with { Box = M(t.Box) },
                ShapeItem s => s with { Box = M(s.Box) },
                ImageItem i => i with { Box = M(i.Box) },
                ImageChange c => c with { Box = M(c.Box) },
                TextReplacement r => r with { Dx = r.Dx + dx, Dy = r.Dy + dy },
                SignatureItem s => s with { Box = M(s.Box) },
                SymbolItem s => s with { Box = M(s.Box) },
                RedactionItem r => r with { Box = M(r.Box) },
                LineItem l => l with { From = P(l.From), To = P(l.To) },
                InkItem ink => ink with { Strokes = ink.Strokes.Select(s => (IReadOnlyList<PagePoint>)s.Select(P).ToList()).ToList() },
                _ => item,
            };
        }

        /// <summary>La stessa modifica con un riquadro nuovo (solo quelle con un riquadro).</summary>
        public static EditItem Resize(EditItem item, PageRect box) => item switch
        {
            TextItem t => t with { Box = box },
            ShapeItem s => s with { Box = box },
            ImageItem i => i with { Box = box },
            ImageChange c => c with { Box = box },
            SignatureItem s => s with { Box = box },
            SymbolItem s => s with { Box = box },
            RedactionItem r => r with { Box = box },
            _ => item,
        };

        public static bool CanResize(EditItem item) => item is TextItem or ShapeItem or ImageItem or SignatureItem or SymbolItem or RedactionItem or ImageChange { Deleted: false };

        public static void Draw(DrawingContext dc, EditItem item, double z)
        {
            switch (item)
            {
                case TextItem t:
                    dc.DrawText(Text(t.Text, t.Family, t.Size, t.Color, t.Bold, t.Italic, z, t.Box.Width), new Point(t.Box.X * z, t.Box.Y * z));
                    break;
                case TextReplacement r:
                {
                    var b = r.Block;
                    // si copre il testo vecchio (nel PDF verrà tolto davvero) e si scrive quello nuovo sulla stessa base
                    dc.DrawRectangle(Brushes.White, null, Scale(new PageRect(b.Box.X - 1, b.Box.Y - 1, b.Box.Width + 2, b.Box.Height + 2), z));
                    var ft = Text(r.NewText, b.Family, b.Size, b.Color, b.Bold, b.Italic, z, null);
                    dc.DrawText(ft, new Point((b.Box.X + r.Dx) * z, (b.Baseline + r.Dy) * z - ft.Baseline));
                    break;
                }
                case ShapeItem s:
                {
                    IBrush? fill = s.Fill.A > 0 ? Brush(s.Fill) : null;
                    IPen? pen = s.Stroke.A > 0 && s.StrokeWidth > 0 ? new Pen(Brush(s.Stroke), s.StrokeWidth * z, lineJoin: PenLineJoin.Round) : null;
                    var rect = Scale(s.Box, z);
                    if (s.Ellipse) dc.DrawEllipse(fill, pen, rect.Center, rect.Width / 2, rect.Height / 2);
                    else dc.DrawRectangle(fill, pen, rect);
                    break;
                }
                case LineItem l:
                {
                    var pen = new Pen(Brush(l.Color), l.Width * z, lineCap: PenLineCap.Round);
                    var a = new Point(l.From.X * z, l.From.Y * z);
                    var b = new Point(l.To.X * z, l.To.Y * z);
                    dc.DrawLine(pen, a, b);
                    if (l.Arrow)
                    {
                        var d = b - a;
                        double length = Math.Sqrt(d.X * d.X + d.Y * d.Y);
                        if (length > 0.01)
                        {
                            double ux = d.X / length, uy = d.Y / length, head = Math.Max(6, l.Width * 4) * z;
                            var g = new StreamGeometry();
                            using (var ctx = g.Open())
                            {
                                ctx.BeginFigure(b, true);
                                ctx.LineTo(new Point(b.X - head * ux + head * 0.5 * uy, b.Y - head * uy - head * 0.5 * ux));
                                ctx.LineTo(new Point(b.X - head * ux - head * 0.5 * uy, b.Y - head * uy + head * 0.5 * ux));
                                ctx.EndFigure(true);
                            }
                            dc.DrawGeometry(Brush(l.Color), null, g);
                        }
                    }
                    break;
                }
                case InkItem ink:
                    DrawStrokes(dc, ink.Strokes.Select(s => s.Select(p => new Point(p.X * z, p.Y * z)).ToList()), Brush(ink.Color), ink.Width * z);
                    break;
                case ImageItem img:
                    if (Image(img.Data) is { } bitmap) DrawFitted(dc, bitmap, Scale(img.Box, z));
                    break;
                case SignatureItem sig:
                    DrawSignature(dc, sig.Signature, Scale(sig.Box, z));
                    break;
                case SymbolItem symbol:
                    DrawSymbol(dc, symbol.Kind, Brush(symbol.Color), Scale(symbol.Box, z));
                    break;
                case RedactionItem redaction:
                {
                    // da oscurare: si vede ancora sotto (scuro), con il bordo rosso; al salvataggio diventa nero pieno
                    var r = Scale(redaction.Box, z);
                    dc.DrawRectangle(new SolidColorBrush(Color.FromArgb(150, 0, 0, 0)), new Pen(new SolidColorBrush(Color.FromRgb(0xD3, 0x2F, 0x2F)), 1.5), r);
                    break;
                }
            }
        }

        /// <summary>Spunta, croce, punto o linea nel riquadro (come nel PDF salvato).</summary>
        public static void DrawSymbol(DrawingContext dc, SymbolKind kind, IBrush brush, Rect b)
        {
            var pen = new Pen(brush, Math.Max(0.8, Math.Min(b.Width, b.Height) * 0.12), lineCap: PenLineCap.Round, lineJoin: PenLineJoin.Round);
            switch (kind)
            {
                case SymbolKind.Check:
                {
                    var g = new StreamGeometry();
                    using (var ctx = g.Open())
                    {
                        ctx.BeginFigure(new Point(b.X + b.Width * 0.08, b.Y + b.Height * 0.55), false);
                        ctx.LineTo(new Point(b.X + b.Width * 0.38, b.Y + b.Height * 0.85));
                        ctx.LineTo(new Point(b.X + b.Width * 0.92, b.Y + b.Height * 0.15));
                        ctx.EndFigure(false);
                    }
                    dc.DrawGeometry(null, pen, g);
                    break;
                }
                case SymbolKind.Cross:
                    dc.DrawLine(pen, new Point(b.X + b.Width * 0.12, b.Y + b.Height * 0.12), new Point(b.X + b.Width * 0.88, b.Y + b.Height * 0.88));
                    dc.DrawLine(pen, new Point(b.X + b.Width * 0.88, b.Y + b.Height * 0.12), new Point(b.X + b.Width * 0.12, b.Y + b.Height * 0.88));
                    break;
                case SymbolKind.Dot:
                    dc.DrawEllipse(brush, null, b.Center, b.Width * 0.3, b.Height * 0.3);
                    break;
                case SymbolKind.Line:
                    dc.DrawLine(new Pen(brush, Math.Max(0.8, b.Height * 0.3), lineCap: PenLineCap.Round),
                        new Point(b.X, b.Y + b.Height / 2), new Point(b.Right, b.Y + b.Height / 2));
                    break;
            }
        }

        public static void DrawStrokes(DrawingContext dc, IEnumerable<IReadOnlyList<Point>> strokes, IBrush brush, double width)
        {
            var pen = new Pen(brush, Math.Max(0.5, width), lineCap: PenLineCap.Round, lineJoin: PenLineJoin.Round);
            foreach (var stroke in strokes)
            {
                if (stroke.Count == 0) continue;
                if (stroke.Count == 1)
                {
                    dc.DrawEllipse(brush, null, stroke[0], width / 2, width / 2);
                    continue;
                }
                var g = new StreamGeometry();
                using (var ctx = g.Open())
                {
                    ctx.BeginFigure(stroke[0], false);
                    for (int i = 1; i < stroke.Count; i++) ctx.LineTo(stroke[i]);
                    ctx.EndFigure(false);
                }
                dc.DrawGeometry(null, pen, g);
            }
        }

        private static void DrawFitted(DrawingContext dc, Bitmap bitmap, Rect box)
        {
            double ratio = bitmap.Size.Width / Math.Max(1, bitmap.Size.Height);
            double w = box.Width, h = box.Width / ratio;
            if (h > box.Height) { h = box.Height; w = h * ratio; }
            dc.DrawImage(bitmap, new Rect(box.X + (box.Width - w) / 2, box.Y + (box.Height - h) / 2, w, h));
        }

        /// <summary>Firma dentro il riquadro, centrata, come nel PDF.</summary>
        public static void DrawSignature(DrawingContext dc, HandSignature signature, Rect box)
        {
            var brush = Brush(signature.Color);
            if (signature.Strokes is { Count: > 0 } strokes)
            {
                double ratio = Math.Max(0.1, signature.AspectRatio);
                double w = box.Width, h = box.Width / ratio;
                if (h > box.Height) { h = box.Height; w = h * ratio; }
                double x0 = box.X + (box.Width - w) / 2, y0 = box.Y + (box.Height - h) / 2;
                DrawStrokes(dc, strokes.Select(s => s.Select(p => new Point(x0 + p.X * w, y0 + p.Y * h)).ToList()), brush, Math.Max(0.6, signature.StrokeRatio * h));
            }
            else if (!string.IsNullOrWhiteSpace(signature.TypedName))
            {
                double size = box.Height * 0.7;
                var ft = new FormattedText(signature.TypedName, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight,
                    Typeface(FontFamilyKind.Script, false, false), Math.Max(1, size), brush);
                if (ft.Width > box.Width)
                {
                    size *= box.Width / ft.Width;
                    ft = new FormattedText(signature.TypedName, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight,
                        Typeface(FontFamilyKind.Script, false, false), Math.Max(1, size), brush);
                }
                dc.DrawText(ft, new Point(box.X + (box.Width - ft.Width) / 2, box.Y + (box.Height - ft.Height) / 2));
            }
            else if (signature.Image is { Length: > 0 } data && Image(data) is { } bitmap)
            {
                DrawFitted(dc, bitmap, box);
            }
        }
    }

    /// <summary>
    /// Una pagina nell'editor: l'immagine della pagina (disegnata quando entra in vista), il livello che disegna le
    /// modifiche e riceve mouse e penna, e i campi del modulo.
    /// </summary>
    public sealed class EditorPage : Panel
    {
        private readonly EditorWorkspace _editor;
        private readonly Image _image = new() { Stretch = Stretch.Fill };
        private readonly EditLayer _layer;
        private readonly Canvas _fields = new();
        private readonly Canvas _overlay = new();
        private double _renderedZoom;
        private CancellationTokenSource? _render;

        public EditorPage(EditorWorkspace editor, int index, PageGeometry geometry)
        {
            _editor = editor;
            Index = index;
            Geometry = geometry;
            Background = Brushes.White;
            HorizontalAlignment = HorizontalAlignment.Center;
            _layer = new EditLayer(editor, this);
            Children.Add(_image);
            Children.Add(_layer);
            // Campi e testo in linea stanno su una pagina bianca: sempre con l'aspetto chiaro.
            Children.Add(new ThemeVariantScope { RequestedThemeVariant = Avalonia.Styling.ThemeVariant.Light, Child = new Panel { Children = { _fields, _overlay } } });
            EffectiveViewportChanged += (_, e) =>
            {
                bool visible = e.EffectiveViewport.Width > 0 && e.EffectiveViewport.Height > 0
                               && e.EffectiveViewport.Bottom > -800 && e.EffectiveViewport.Top < Bounds.Height + 800;
                if (visible) EnsureRendered();
                else if (_image.Source != null && (e.EffectiveViewport.Top > Bounds.Height + 4000 || e.EffectiveViewport.Bottom < -4000)) Release();
            };
        }

        public int Index { get; }
        public PageGeometry Geometry { get; }
        public double Zoom => _editor.Zoom;
        internal EditLayer Layer => _layer;

        /// <summary>I controlli dei campi del modulo.</summary>
        internal Canvas FieldsCanvas => _fields;

        /// <summary>Canvas sopra tutto, per l'editor del testo in linea.</summary>
        internal Canvas Overlay => _overlay;

        public void ApplyZoom()
        {
            Width = Geometry.ViewWidth * Zoom;
            Height = Geometry.ViewHeight * Zoom;
            _layer.InvalidateVisual();
            _editor.LayoutFields(this, _fields);
            if (_image.Source != null && Math.Abs(_renderedZoom - Zoom) > 0.01) { _renderedZoom = 0; EnsureRendered(); }
        }

        private void EnsureRendered()
        {
            if (_renderedZoom > 0 && Math.Abs(_renderedZoom - Zoom) < 0.01) return;
            _render?.Cancel();
            var cancel = _render = new CancellationTokenSource();
            double zoom = Zoom;
            // Un po' più di definizione sugli schermi ad alta densità, senza esagerare con la memoria.
            double scaling = TopLevel.GetTopLevel(this)?.RenderScaling ?? 1;
            int width = (int)Math.Clamp(Geometry.ViewWidth * zoom * scaling, 50, 4200);
            _renderedZoom = zoom;
            _ = Task.Run(() =>
            {
                if (cancel.IsCancellationRequested) return null;
                using var skia = _editor.Document.Render(Index, width);
                return Thumbs.ToAvalonia(skia);
            }).ContinueWith(t =>
            {
                if (t.IsCompletedSuccessfully && t.Result != null && !cancel.IsCancellationRequested)
                    Dispatcher.UIThread.Post(() => _image.Source = t.Result);
            });
        }

        /// <summary>Ridisegna la pagina (dopo il salvataggio, per esempio).</summary>
        public void Refresh()
        {
            _renderedZoom = 0;
            EnsureRendered();
        }

        private void Release()
        {
            _render?.Cancel();
            _image.Source = null;
            _renderedZoom = 0;
        }

        public void InvalidateItems() => _layer.InvalidateVisual();

        internal bool HasImage => _image.Source != null;
    }

    /// <summary>
    /// Il livello delle modifiche di una pagina: le disegna, mostra la selezione e traduce mouse e penna nelle
    /// azioni dello strumento scelto.
    /// </summary>
    public sealed class EditLayer : Control
    {
        private const double Handle = 9;
        private readonly EditorWorkspace _editor;
        private readonly EditorPage _page;

        // trascinamento in corso
        private Point? _start;
        private Point _current;
        private int _dragItem = -1;
        private bool _resizing;
        private EditItem? _original;
        private List<Point>? _ink;
        private Point? _pan;
        private int _textFrom = -1;
        private Point _lastText;
        private PdfLink? _linkPressed;
        private PdfComment? _dragComment;
        private bool _markupArea;
        private bool _dragIsNew;
        private bool _openOnClick;
        private PdfTextBlock? _pendingBlock;
        private EditableLink? _dragLink;
        private bool _drawingLink;
        private DesignField? _dragField;
        private bool _drawingField;

        private PdfLink? LinkAt(Point p)
        {
            var pp = ToPage(p);
            foreach (var link in _editor.LinksOf(_page.Index))
                if (link.Box.Contains(pp.X, pp.Y)) return link;
            return null;
        }

        /// <summary>Doppio clic su una parola: si seleziona la parola intera.</summary>
        private void SelectWord(int index)
        {
            var doc = _editor.Document;
            var text = doc.Text(_page.Index);
            if (index >= text.Length) return;
            static bool Word(char c) => char.IsLetterOrDigit(c) || c is '_' or '\'' or '’' or '-';
            if (!Word(text[index])) return;
            int start = index, end = index;
            while (start > 0 && Word(text[start - 1])) start--;
            while (end < text.Length - 1 && Word(text[end + 1])) end++;
            _editor.SelectText(_page.Index, start, end);
            _textFrom = -1;
        }

        public EditLayer(EditorWorkspace editor, EditorPage page)
        {
            _editor = editor;
            _page = page;
            Focusable = false;
            ClipToBounds = true;
        }

        private double Z => _page.Zoom;

        private PagePoint ToPage(Point p) => new(p.X / Z, p.Y / Z);

        public override void Render(DrawingContext dc)
        {
            // trasparente ma "pieno": così riceve i clic su tutta la pagina
            dc.DrawRectangle(Brushes.Transparent, null, new Rect(Bounds.Size));

            // risultati della ricerca (quello corrente più acceso) e testo selezionato
            var matches = _editor.Matches;
            if (matches.Count > 0)
            {
                var all = new SolidColorBrush(Color.FromArgb(90, 255, 200, 0));
                var current = new SolidColorBrush(Color.FromArgb(150, 255, 120, 0));
                for (int m = 0; m < matches.Count; m++)
                {
                    if (matches[m].Page != _page.Index) continue;
                    foreach (var box in matches[m].Boxes) dc.DrawRectangle(m == _editor.CurrentMatch ? current : all, null, EditDrawing.Scale(box, Z).Inflate(1));
                }
            }
            if (_editor.Selection is { } selection && selection.Page == _page.Index)
            {
                var tint = new SolidColorBrush(Color.FromArgb(80, 30, 111, 224));
                foreach (var box in selection.Boxes) dc.DrawRectangle(tint, null, EditDrawing.Scale(box, Z));
            }

            var items = _editor.Items;
            // Prima il testo corretto (sta "dentro" la pagina), poi le aggiunte sopra, come nel PDF salvato.
            foreach (bool replacements in new[] { true, false })
                for (int i = 0; i < items.Count; i++)
                {
                    if (items[i].Page != _page.Index || i == _editor.EditingIndex || (items[i] is TextReplacement or ImageChange) != replacements) continue;
                    if (items[i] is ImageChange change) DrawImageChange(dc, change);
                    else EditDrawing.Draw(dc, items[i], Z);
                }

            // commenti nuovi o cambiati (gli altri li disegna il PDF) e quello selezionato
            foreach (var c in _editor.Comments)
                if (c.Page == _page.Index && c.Id != _editor.EditingCommentId && _editor.DrawsComment(c))
                    CommentDrawing.Draw(dc, c, Z);
            if (_editor.SelectedComment is { } selected && selected.Page == _page.Index && selected.Id != _editor.EditingCommentId)
            {
                var r = EditDrawing.Scale(CommentDrawing.Bounds(selected), Z).Inflate(3);
                var accent = new SolidColorBrush(AppInfo.Accent);
                dc.DrawRectangle(null, new Pen(accent, 1.2, new DashStyle(new double[] { 4, 2 }, 0)), r);
                if (selected.CanResize)
                    dc.DrawRectangle(Brushes.White, new Pen(accent, 1.5), new Rect(r.Right - Handle / 2, r.Bottom - Handle / 2, Handle, Handle));
            }

            // blocchi di testo e immagini modificabili
            if (_editor.ActiveTool == EditTool.EditText)
            {
                var dash = new Pen(new SolidColorBrush(Color.FromArgb(200, AppInfo.Accent.R, AppInfo.Accent.G, AppInfo.Accent.B)), 1, new DashStyle(new double[] { 3, 2 }, 0));
                var tint = new SolidColorBrush(Color.FromArgb(24, AppInfo.Accent.R, AppInfo.Accent.G, AppInfo.Accent.B));
                foreach (var block in _editor.BlocksOf(_page.Index))
                    dc.DrawRectangle(tint, dash, EditDrawing.Scale(block.Box, Z).Inflate(2));
                var imagePen = new Pen(new SolidColorBrush(Color.FromArgb(200, 0x2E, 0x7D, 0x32)), 1.2, new DashStyle(new double[] { 5, 3 }, 0));
                foreach (var image in _editor.ImagesOf(_page.Index))
                    dc.DrawRectangle(null, imagePen, EditDrawing.Scale(image.Box, Z).Inflate(1));
            }

            // link (con lo strumento Link)
            if (_editor.ActiveTool == EditTool.Link)
            {
                var blue = Color.FromRgb(0x1E, 0x6F, 0xE0);
                var pen = new Pen(new SolidColorBrush(blue), 1.2, new DashStyle(new double[] { 4, 2 }, 0));
                var tint = new SolidColorBrush(Color.FromArgb(30, blue.R, blue.G, blue.B));
                foreach (var link in _editor.EditLinks)
                {
                    if (link.Page != _page.Index) continue;
                    var r = EditDrawing.Scale(link.Box, Z);
                    bool isSelected = link.Id == _editor.SelectedLinkId;
                    dc.DrawRectangle(tint, isSelected ? new Pen(new SolidColorBrush(AppInfo.Accent), 2) : pen, r);
                    if (isSelected)
                        dc.DrawRectangle(Brushes.White, new Pen(new SolidColorBrush(AppInfo.Accent), 1.5), new Rect(r.Right - Handle / 2, r.Bottom - Handle / 2, Handle, Handle));
                }
            }

            // campi del modulo (preparazione del modulo)
            if (EditorWorkspace.IsFormTool(_editor.ActiveTool)) DrawDesignFields(dc, onlyChanged: false);
            else if (_editor.DesignChanges > 0) DrawDesignFields(dc, onlyChanged: true);
            // campi firma vuoti: si sceglie dove firmare digitalmente
            if (_editor.ActiveTool == EditTool.DigitalSignature)
            {
                var pen = new Pen(new SolidColorBrush(Color.FromRgb(27, 42, 107)), 1.2, new DashStyle(new double[] { 4, 3 }, 0));
                foreach (var f in _editor.EmptySignatureFields(_page.Index))
                    dc.DrawRectangle(new SolidColorBrush(Color.FromArgb(40, 126, 87, 194)), pen, EditDrawing.Scale(f.Box, Z));
            }

            // firma digitale da applicare al salvataggio
            if (_editor.DigitalBox is { } digital && _editor.DigitalPage == _page.Index)
            {
                var r = EditDrawing.Scale(digital, Z);
                dc.DrawRectangle(new SolidColorBrush(Color.FromArgb(30, 27, 42, 107)), new Pen(new SolidColorBrush(Color.FromRgb(27, 42, 107)), 1.2, new DashStyle(new double[] { 4, 3 }, 0)), r);
                var ft = new FormattedText(Text.T("editor.digitalBox"), CultureInfo.CurrentUICulture, FlowDirection.LeftToRight,
                    new Typeface(FontFamily.Default, FontStyle.Normal, FontWeight.SemiBold), Math.Clamp(r.Height / 5, 8, 13), new SolidColorBrush(Color.FromRgb(27, 42, 107)))
                { MaxTextWidth = Math.Max(10, r.Width - 8) };
                dc.DrawText(ft, new Point(r.X + 4, r.Y + 4));
            }

            // selezione
            if (_editor.SelectedIndex is int sel && sel >= 0 && sel < items.Count && items[sel].Page == _page.Index && sel != _editor.EditingIndex)
            {
                var r = EditDrawing.Scale(EditDrawing.Bounds(items[sel], MeasureTextHeight(items[sel])), Z).Inflate(3);
                var accent = new SolidColorBrush(AppInfo.Accent);
                dc.DrawRectangle(null, new Pen(accent, 1.2, new DashStyle(new double[] { 4, 2 }, 0)), r);
                if (EditDrawing.CanResize(items[sel]))
                    dc.DrawRectangle(Brushes.White, new Pen(accent, 1.5), new Rect(r.Right - Handle / 2, r.Bottom - Handle / 2, Handle, Handle));
            }

            // disegno in corso
            if (_start is { } s)
            {
                var accent = new SolidColorBrush(AppInfo.Accent);
                var style = _editor.Style;
                switch (_editor.ActiveTool)
                {
                    case EditTool.Highlight when _markupArea:
                        dc.DrawRectangle(EditDrawing.Brush(style.Highlight), null, new Rect(s, _current).Normalize());
                        break;
                    case EditTool.Stamp:
                    case EditTool.TextBox:
                        dc.DrawRectangle(null, new Pen(accent, 1.2, new DashStyle(new double[] { 4, 2 }, 0)), new Rect(s, _current).Normalize());
                        break;
                    case EditTool.CommentRectangle:
                        dc.DrawRectangle(null, new Pen(EditDrawing.Brush(style.Color), style.StrokeWidth * Z), new Rect(s, _current).Normalize());
                        break;
                    case EditTool.CommentEllipse:
                    {
                        var r = new Rect(s, _current).Normalize();
                        dc.DrawEllipse(null, new Pen(EditDrawing.Brush(style.Color), style.StrokeWidth * Z), r.Center, r.Width / 2, r.Height / 2);
                        break;
                    }
                    case EditTool.Whiteout:
                        dc.DrawRectangle(Brushes.White, new Pen(Brushes.LightGray, 1), new Rect(s, _current).Normalize());
                        break;
                    case EditTool.Redact:
                        dc.DrawRectangle(new SolidColorBrush(Color.FromArgb(150, 0, 0, 0)), new Pen(new SolidColorBrush(Color.FromRgb(0xD3, 0x2F, 0x2F)), 1.5), new Rect(s, _current).Normalize());
                        break;
                    case EditTool.Rectangle:
                    case EditTool.Image:
                    case EditTool.Signature:
                    case EditTool.DigitalSignature:
                    case EditTool.Link when _drawingLink:
                    case var t when EditorWorkspace.IsFieldTool(t) && _drawingField:
                        dc.DrawRectangle(null, new Pen(accent, 1.2, new DashStyle(new double[] { 4, 2 }, 0)), new Rect(s, _current).Normalize());
                        break;
                    case EditTool.Crop:
                    {
                        // fuori dal ritaglio la pagina si scurisce
                        var keep = new Rect(s, _current).Normalize();
                        var shade = new SolidColorBrush(Color.FromArgb(110, 0, 0, 0));
                        var all = new Rect(Bounds.Size);
                        dc.DrawRectangle(shade, null, new Rect(0, 0, all.Width, keep.Top));
                        dc.DrawRectangle(shade, null, new Rect(0, keep.Bottom, all.Width, all.Height - keep.Bottom));
                        dc.DrawRectangle(shade, null, new Rect(0, keep.Top, keep.Left, keep.Height));
                        dc.DrawRectangle(shade, null, new Rect(keep.Right, keep.Top, all.Width - keep.Right, keep.Height));
                        dc.DrawRectangle(null, new Pen(accent, 1.5), keep);
                        break;
                    }
                    case EditTool.Ellipse:
                    {
                        var r = new Rect(s, _current).Normalize();
                        dc.DrawEllipse(null, new Pen(EditDrawing.Brush(style.Color), style.StrokeWidth * Z), r.Center, r.Width / 2, r.Height / 2);
                        break;
                    }
                    case EditTool.Line:
                    case EditTool.Arrow:
                    case EditTool.CommentLine:
                    case EditTool.CommentArrow:
                        dc.DrawLine(new Pen(EditDrawing.Brush(style.Color), style.StrokeWidth * Z, lineCap: PenLineCap.Round), s, _current);
                        break;
                    case EditTool.Pen when _ink != null:
                        EditDrawing.DrawStrokes(dc, new[] { (IReadOnlyList<Point>)_ink }, EditDrawing.Brush(style.Color), style.StrokeWidth * Z);
                        break;
                }
            }
        }

        /// <summary>Altezza del testo a capo (in punti) per la selezione.</summary>
        private double MeasureTextHeight(EditItem item) => item is TextItem t
            ? EditDrawing.Text(t.Text, t.Family, t.Size, t.Color, t.Bold, t.Italic, 1, t.Box.Width).Height
            : 0;

        private int HitItem(Point p)
        {
            var items = _editor.Items;
            for (int i = items.Count - 1; i >= 0; i--)
            {
                if (items[i].Page != _page.Index) continue;
                var r = EditDrawing.Scale(EditDrawing.Bounds(items[i], MeasureTextHeight(items[i])), Z).Inflate(3);
                if (r.Contains(p)) return i;
            }
            return -1;
        }

        private PdfComment? HitComment(Point p)
        {
            if (_editor.CommentsHidden) return null;
            var pp = ToPage(p);
            double tol = 4 / Z;
            // prima quello selezionato, poi dall'ultimo (sopra) al primo
            if (_editor.SelectedComment is { } sel && sel.Page == _page.Index && CommentDrawing.Hit(sel, pp, tol)) return sel;
            for (int i = _editor.Comments.Count - 1; i >= 0; i--)
            {
                var c = _editor.Comments[i];
                if (c.Page == _page.Index && CommentDrawing.Hit(c, pp, tol)) return c;
            }
            return null;
        }

        private bool OnCommentHandle(Point p)
        {
            if (_editor.SelectedComment is not { CanResize: true } c || c.Page != _page.Index) return false;
            var r = EditDrawing.Scale(CommentDrawing.Bounds(c), Z).Inflate(3);
            return new Rect(r.Right - Handle, r.Bottom - Handle, Handle * 2, Handle * 2).Contains(p);
        }

        private bool OnHandle(Point p)
        {
            if (_editor.SelectedIndex is not int sel || sel < 0 || sel >= _editor.Items.Count) return false;
            var item = _editor.Items[sel];
            if (item.Page != _page.Index || !EditDrawing.CanResize(item)) return false;
            var r = EditDrawing.Scale(EditDrawing.Bounds(item, MeasureTextHeight(item)), Z).Inflate(3);
            return new Rect(r.Right - Handle, r.Bottom - Handle, Handle * 2, Handle * 2).Contains(p);
        }

        protected override void OnPointerPressed(PointerPressedEventArgs e)
        {
            base.OnPointerPressed(e);
            var point = e.GetCurrentPoint(this);
            if (!point.Properties.IsLeftButtonPressed) return;
            var p = point.Position;
            _editor.CommitInlineEditor();
            _editor.Focus();
            e.Pointer.Capture(this);
            _start = p;
            _current = p;
            _textFrom = -1;
            _linkPressed = null;

            if (_editor.ActiveTool == EditTool.Hand)
            {
                _pan = e.GetPosition(_editor.Scroller);
                return;
            }

            switch (_editor.ActiveTool)
            {
                case EditTool.Select:
                {
                    if (OnCommentHandle(p))
                    {
                        _dragComment = _editor.SelectedComment;
                        _resizing = true;
                        return;
                    }
                    if (OnHandle(p))
                    {
                        _dragItem = _editor.SelectedIndex!.Value;
                        _resizing = true;
                        _original = _editor.Items[_dragItem];
                        return;
                    }
                    int hit = HitItem(p);
                    var comment = hit < 0 ? HitComment(p) : null;
                    _editor.Select(hit >= 0 ? hit : null);
                    _editor.SelectComment(comment?.Id);
                    if (comment != null)
                    {
                        _editor.ClearSelection();
                        if (e.ClickCount >= 2)
                        {
                            _start = null;
                            if (comment.Kind == CommentKind.FreeText) _editor.EditCommentText(comment.Id, _page);
                            else _editor.OpenComment(comment.Id);
                            return;
                        }
                        if (!comment.IsTextMarkup) _dragComment = comment;
                        else _start = null;
                        break;
                    }
                    if (hit >= 0)
                    {
                        if (e.ClickCount >= 2 && _editor.Items[hit] is TextItem or TextReplacement)
                        {
                            _start = null;
                            _editor.EditText(hit, _page);
                            return;
                        }
                        _dragItem = hit;
                        _original = _editor.Items[hit];
                    }
                    else
                    {
                        // un link, oppure l'inizio di una selezione di testo
                        _linkPressed = LinkAt(p);
                        _editor.ClearSelection();
                        _textFrom = _editor.Document.CharAt(_page.Index, ToPage(p), 4);
                        if (e.ClickCount >= 2 && _textFrom >= 0) SelectWord(_textFrom);
                        if (_textFrom < 0 && _linkPressed == null) _start = null;
                    }
                    break;
                }
                case EditTool.EditText:
                {
                    if (OnHandle(p))
                    {
                        _dragItem = _editor.SelectedIndex!.Value;
                        _resizing = true;
                        _original = _editor.Items[_dragItem];
                        return;
                    }
                    // una modifica già fatta (testo o immagine) si sceglie e si trascina; il testo si riapre col clic
                    int existing = HitItem(p);
                    if (existing >= 0)
                    {
                        if (e.ClickCount >= 2 && _editor.Items[existing] is TextReplacement)
                        {
                            _start = null;
                            _editor.EditText(existing, _page);
                            return;
                        }
                        _editor.Select(existing);
                        existing = _editor.SelectedIndex ?? -1;
                        if (existing < 0) { _start = null; break; }
                        _dragItem = existing;
                        _original = _editor.Items[existing];
                        _openOnClick = _original is TextReplacement;
                        break;
                    }
                    var pp = ToPage(p);
                    var block = _editor.BlocksOf(_page.Index).FirstOrDefault(b =>
                        new PageRect(b.Box.X - 2, b.Box.Y - 2, b.Box.Width + 4, b.Box.Height + 4).Contains(pp.X, pp.Y));
                    if (block != null)
                    {
                        // un clic apre il testo, un trascinamento lo sposta
                        _editor.Select(null);
                        _pendingBlock = block;
                        break;
                    }
                    var image = _editor.ImagesOf(_page.Index).LastOrDefault(i => i.Box.Contains(pp.X, pp.Y));
                    if (image != null)
                    {
                        _dragItem = _editor.PickImage(image);
                        _original = _editor.Items[_dragItem];
                        _dragIsNew = true;
                        break;
                    }
                    _editor.Select(null);
                    _start = null;
                    break;
                }
                case EditTool.Link:
                {
                    var selected = _editor.SelectedLink;
                    if (selected != null && selected.Page == _page.Index && OnLinkHandle(p, selected))
                    {
                        _dragLink = selected;
                        _resizing = true;
                        return;
                    }
                    var pp = ToPage(p);
                    var hit = _editor.EditLinks.LastOrDefault(l => l.Page == _page.Index && l.Box.Contains(pp.X, pp.Y));
                    if (hit != null)
                    {
                        _editor.SelectLink(hit.Id);
                        if (e.ClickCount >= 2)
                        {
                            _start = null;
                            _ = _editor.EditLinkAsync(hit.Id);
                            return;
                        }
                        _dragLink = hit;
                        break;
                    }
                    _editor.SelectLink(null);
                    _drawingLink = true;
                    break;
                }
                case var formTool when EditorWorkspace.IsFormTool(formTool):
                {
                    var selected = _editor.SelectedField;
                    if (selected != null && selected.Page == _page.Index && OnBoxHandle(p, selected.Box))
                    {
                        _dragField = selected;
                        _resizing = true;
                        return;
                    }
                    var pp = ToPage(p);
                    var hit = _editor.DesignFields.LastOrDefault(f => f.Page == _page.Index && f.Box.Contains(pp.X, pp.Y));
                    if (hit != null)
                    {
                        _editor.SelectField(hit.Id);
                        if (e.ClickCount >= 2)
                        {
                            _start = null;
                            _ = _editor.EditFieldAsync(hit.Id);
                            return;
                        }
                        if (!hit.Signed) _dragField = hit;
                        else _start = null;
                        break;
                    }
                    _editor.SelectField(null);
                    if (EditorWorkspace.IsFieldTool(formTool)) _drawingField = true;
                    else _start = null;
                    break;
                }
                case EditTool.Check:
                case EditTool.Cross:
                case EditTool.Dot:
                case EditTool.LineMark:
                case EditTool.Date:
                {
                    // un clic mette il segno (o la data) dove si è cliccato
                    _start = null;
                    _editor.PlaceMark(_page.Index, ToPage(p), _page);
                    break;
                }
                case EditTool.Text:
                {
                    _start = null;
                    var pp = ToPage(p);
                    var style = _editor.Style;
                    var item = new TextItem(_page.Index, new PageRect(pp.X, pp.Y - style.FontSize * 0.2, 240, style.FontSize * 1.2), "",
                        style.Family, style.FontSize, style.Color, style.Bold, style.Italic);
                    int index = _editor.Add(item);
                    _editor.EditText(index, _page);
                    break;
                }
                case EditTool.Pen:
                    _ink = new List<Point> { p };
                    break;
                case EditTool.Highlight:
                case EditTool.Underline:
                case EditTool.StrikeOut:
                case EditTool.Squiggly:
                    // sul testo si seleziona il testo; fuori dal testo l'evidenziatore segna un riquadro
                    _editor.ClearSelection();
                    _textFrom = _editor.Document.CharAt(_page.Index, ToPage(p), 4);
                    _markupArea = _textFrom < 0 && _editor.ActiveTool == EditTool.Highlight;
                    if (_textFrom < 0 && !_markupArea) _start = null;
                    break;
            }
            InvalidateVisual();
        }

        protected override void OnPointerMoved(PointerEventArgs e)
        {
            base.OnPointerMoved(e);
            var p = e.GetPosition(this);
            if (_editor.ActiveTool == EditTool.Hand)
            {
                Cursor = new Cursor(StandardCursorType.SizeAll);
                if (_pan is { } last)
                {
                    var now = e.GetPosition(_editor.Scroller);
                    _editor.PanBy(now.X - last.X, now.Y - last.Y);
                    _pan = now;
                }
                return;
            }
            if (_start == null && _editor.ActiveTool == EditTool.EditText)
            {
                var pp = ToPage(p);
                Cursor = OnHandle(p) ? new Cursor(StandardCursorType.BottomRightCorner)
                    : HitItem(p) >= 0 ? new Cursor(StandardCursorType.SizeAll)
                    : _editor.BlocksOf(_page.Index).Any(b => b.Box.Contains(pp.X, pp.Y)) ? new Cursor(StandardCursorType.Ibeam)
                    : _editor.ImagesOf(_page.Index).Any(i => i.Box.Contains(pp.X, pp.Y)) ? new Cursor(StandardCursorType.SizeAll)
                    : Cursor.Default;
                return;
            }
            if (_start == null && EditorWorkspace.IsFormTool(_editor.ActiveTool))
            {
                var pp = ToPage(p);
                var selected = _editor.SelectedField;
                Cursor = selected != null && selected.Page == _page.Index && OnBoxHandle(p, selected.Box) ? new Cursor(StandardCursorType.BottomRightCorner)
                    : _editor.DesignFields.Any(f => f.Page == _page.Index && f.Box.Contains(pp.X, pp.Y)) ? new Cursor(StandardCursorType.SizeAll)
                    : EditorWorkspace.IsFieldTool(_editor.ActiveTool) ? new Cursor(StandardCursorType.Cross) : Cursor.Default;
                return;
            }
            if (_start == null && _editor.ActiveTool == EditTool.Link)
            {
                var pp = ToPage(p);
                var selected = _editor.SelectedLink;
                Cursor = selected != null && selected.Page == _page.Index && OnLinkHandle(p, selected) ? new Cursor(StandardCursorType.BottomRightCorner)
                    : _editor.EditLinks.Any(l => l.Page == _page.Index && l.Box.Contains(pp.X, pp.Y)) ? new Cursor(StandardCursorType.SizeAll)
                    : new Cursor(StandardCursorType.Cross);
                return;
            }
            if (_start == null)
            {
                Cursor = _editor.ActiveTool == EditTool.Select
                    ? OnHandle(p) || OnCommentHandle(p) ? new Cursor(StandardCursorType.BottomRightCorner)
                    : HitItem(p) >= 0 ? new Cursor(StandardCursorType.SizeAll)
                    : HitComment(p) is { } hover ? new Cursor(hover.IsTextMarkup ? StandardCursorType.Hand : StandardCursorType.SizeAll)
                    : LinkAt(p) != null ? new Cursor(StandardCursorType.Hand) : Cursor.Default
                    : _editor.ActiveTool == EditTool.Text || _editor.ActiveTool == EditTool.EditText ? new Cursor(StandardCursorType.Ibeam)
                    : EditorWorkspace.IsMarkupTool(_editor.ActiveTool) && _editor.Document.CharAt(_page.Index, ToPage(p), 4) >= 0 ? new Cursor(StandardCursorType.Ibeam)
                    : new Cursor(StandardCursorType.Cross);
                return;
            }
            _current = new Point(Math.Clamp(p.X, 0, Bounds.Width), Math.Clamp(p.Y, 0, Bounds.Height));
            // un blocco di testo trascinato: diventa una correzione che si sposta
            if (_pendingBlock is { } block && Math.Abs(_current.X - _start.Value.X) + Math.Abs(_current.Y - _start.Value.Y) >= 4)
            {
                _dragItem = _editor.AddLive(new TextReplacement(_page.Index, block, block.Text));
                _original = _editor.Items[_dragItem];
                _dragIsNew = true;
                _pendingBlock = null;
            }
            if (_dragField is { } field)
            {
                double dx = (_current.X - _start.Value.X) / Z, dy = (_current.Y - _start.Value.Y) / Z;
                var b = field.Box;
                _editor.ReplaceFieldLive(_resizing
                    ? field with { Box = b with { Width = Math.Max(8, b.Width + dx), Height = Math.Max(8, b.Height + dy) } }
                    : field with { Box = b with { X = b.X + dx, Y = b.Y + dy } });
                return;
            }
            if (_dragLink is { } link)
            {
                double dx = (_current.X - _start.Value.X) / Z, dy = (_current.Y - _start.Value.Y) / Z;
                var b = link.Box;
                _editor.ReplaceLinkLive(_resizing
                    ? link with { Box = b with { Width = Math.Max(6, b.Width + dx), Height = Math.Max(6, b.Height + dy) } }
                    : link with { Box = b with { X = b.X + dx, Y = b.Y + dy } });
                return;
            }
            if (_dragComment is { } dragged)
            {
                double dx = (_current.X - _start.Value.X) / Z, dy = (_current.Y - _start.Value.Y) / Z;
                var b = dragged.Box;
                _editor.ReplaceCommentLive(_resizing
                    ? dragged with { Box = b with { Width = Math.Max(16, b.Width + dx), Height = Math.Max(10, b.Height + dy) } }
                    : dragged.Moved(dx, dy));
                return;
            }
            if (_dragItem >= 0 && _original != null)
            {
                double dx = (_current.X - _start.Value.X) / Z, dy = (_current.Y - _start.Value.Y) / Z;
                EditItem changed;
                if (_resizing)
                {
                    var b = EditDrawing.Bounds(_original);
                    changed = EditDrawing.Resize(_original, b with { Width = Math.Max(8, b.Width + dx), Height = Math.Max(6, b.Height + dy) });
                }
                else
                {
                    changed = EditDrawing.Move(_original, dx, dy);
                }
                _editor.ReplaceLive(_dragItem, changed);
            }
            else if (_ink != null)
            {
                _ink.Add(_current);
            }
            else if (_textFrom >= 0 && (_editor.ActiveTool == EditTool.Select || EditorWorkspace.IsMarkupTool(_editor.ActiveTool)))
            {
                Cursor = new Cursor(StandardCursorType.Ibeam);
                if (Math.Abs(_current.X - _lastText.X) + Math.Abs(_current.Y - _lastText.Y) >= 2)
                {
                    _lastText = _current;
                    int to = _editor.Document.CharAt(_page.Index, ToPage(_current), 12);
                    if (to >= 0) _editor.SelectText(_page.Index, _textFrom, to);
                }
                return;
            }
            InvalidateVisual();
        }

        protected override void OnPointerReleased(PointerReleasedEventArgs e)
        {
            base.OnPointerReleased(e);
            if (_editor.ActiveTool == EditTool.Hand)
            {
                _pan = null;
                _start = null;
                e.Pointer.Capture(null);
                return;
            }
            if (_dragField is { } fieldStart)
            {
                _dragField = null;
                _resizing = false;
                _start = null;
                e.Pointer.Capture(null);
                if (_editor.DesignFields.FirstOrDefault(f => f.Id == fieldStart.Id) is { } now && now != fieldStart) _editor.CommitFieldLive(fieldStart);
                InvalidateVisual();
                return;
            }
            if (_dragLink is { } linkStart)
            {
                _dragLink = null;
                _resizing = false;
                _start = null;
                e.Pointer.Capture(null);
                if (_editor.EditLinks.FirstOrDefault(l => l.Id == linkStart.Id) is { } now && now != linkStart) _editor.CommitLinkLive(linkStart);
                InvalidateVisual();
                return;
            }
            if (_pendingBlock is { } clicked)
            {
                // clic senza trascinare: si corregge il testo
                _pendingBlock = null;
                _start = null;
                e.Pointer.Capture(null);
                _editor.StartReplacement(clicked, _page);
                return;
            }
            if (_dragComment is { } dragStart)
            {
                _dragComment = null;
                _resizing = false;
                _start = null;
                e.Pointer.Capture(null);
                if (_editor.Comments.FirstOrDefault(c => c.Id == dragStart.Id) is { } now && !Equals(now, dragStart))
                {
                    if (now.Kind == CommentKind.FreeText && now.Box.Width != dragStart.Box.Width) _editor.ReplaceCommentLive(now with { Box = EditorWorkspace.FitFreeText(now) });
                    _editor.CommitCommentLive(dragStart);
                }
                InvalidateVisual();
                return;
            }
            if (EditorWorkspace.IsMarkupTool(_editor.ActiveTool) && !_markupArea && _start != null)
            {
                _start = null;
                e.Pointer.Capture(null);
                _textFrom = -1;
                _editor.MarkSelection(_editor.ActiveTool);
                InvalidateVisual();
                return;
            }
            if (_editor.ActiveTool == EditTool.Select && _start is { } down && _dragItem < 0)
            {
                _start = null;
                e.Pointer.Capture(null);
                var up = e.GetPosition(this);
                bool click = Math.Abs(up.X - down.X) + Math.Abs(up.Y - down.Y) < 4;
                if (click && _linkPressed is { } link && _editor.Selection == null) _editor.FollowLink(link);
                _textFrom = -1;
                _linkPressed = null;
                return;
            }
            if (_start is not { } start)
            {
                e.Pointer.Capture(null);
                return;
            }
            var end = _current;
            _start = null;
            e.Pointer.Capture(null);
            var a = ToPage(start);
            var b = ToPage(end);
            var box = PageRect.FromCorners(a.X, a.Y, b.X, b.Y);
            bool tiny = box.Width < 3 && box.Height < 3;
            var style = _editor.Style;
            int page = _page.Index;

            if (_dragItem >= 0 && _original != null)
            {
                bool moved = !ReferenceEquals(_editor.Items[_dragItem], _original);
                if (moved && _dragIsNew) _editor.CommitNewLive(_dragItem);
                else if (moved) _editor.CommitLive(_dragItem, _original);
                else if (_openOnClick && _editor.Items[_dragItem] is TextReplacement) _editor.EditText(_dragItem, _page);
                _dragItem = -1;
                _resizing = false;
                _original = null;
                _dragIsNew = false;
                _openOnClick = false;
                InvalidateVisual();
                return;
            }

            switch (_editor.ActiveTool)
            {
                case EditTool.Highlight:
                case EditTool.Note:
                case EditTool.TextBox:
                case EditTool.Stamp:
                case EditTool.CommentRectangle:
                case EditTool.CommentEllipse:
                case EditTool.CommentLine:
                case EditTool.CommentArrow:
                    _editor.PlaceComment(page, a, b, null, _page);
                    _markupArea = false;
                    break;
                case EditTool.Whiteout when !tiny:
                    _editor.Add(ShapeItem.Whiteout(page, box));
                    break;
                case EditTool.Redact when !tiny:
                    _editor.Add(new RedactionItem(page, box), select: false);
                    break;
                case EditTool.Rectangle when !tiny:
                    _editor.Add(new ShapeItem(page, box, style.Color, Argb.Transparent, style.StrokeWidth));
                    break;
                case EditTool.Ellipse when !tiny:
                    _editor.Add(new ShapeItem(page, box, style.Color, Argb.Transparent, style.StrokeWidth, Ellipse: true));
                    break;
                case EditTool.Line when !tiny:
                case EditTool.Arrow when !tiny:
                    _editor.Add(new LineItem(page, a, b, style.Color, style.StrokeWidth, _editor.ActiveTool == EditTool.Arrow));
                    break;
                case EditTool.Pen when _ink is { Count: > 0 }:
                    _editor.PlaceComment(page, a, b, Simplify(_ink).Select(ToPage).ToList(), _page);
                    break;
                case EditTool.Image:
                case EditTool.Signature:
                case EditTool.DigitalSignature:
                    _editor.PlaceAt(page, tiny ? null : box, a);
                    break;
                case EditTool.Link when _drawingLink && box.Width >= 4 && box.Height >= 4:
                    _ = _editor.NewLinkAsync(page, box);
                    break;
                case EditTool.Crop when box.Width >= 36 && box.Height >= 36:
                    _ = _editor.CropAsync(page, box);
                    break;
                case var t when EditorWorkspace.IsFieldTool(t) && _drawingField:
                    _editor.AddField(EditorWorkspace.FieldKind(t), page, tiny ? null : box, a);
                    break;
            }
            _drawingField = false;
            _drawingLink = false;
            _ink = null;
            InvalidateVisual();
        }

        private bool OnBoxHandle(Point p, PageRect box)
        {
            var r = EditDrawing.Scale(box, Z);
            return new Rect(r.Right - Handle, r.Bottom - Handle, Handle * 2, Handle * 2).Contains(p);
        }

        /// <summary>I campi del modulo mentre si prepara: riquadro colorato col nome, quello scelto con la maniglia.</summary>
        private void DrawDesignFields(DrawingContext dc, bool onlyChanged)
        {
            var accent = new SolidColorBrush(AppInfo.Accent);
            var fieldColor = Color.FromRgb(0x1E, 0x6F, 0xE0);
            var tint = new SolidColorBrush(Color.FromArgb(46, fieldColor.R, fieldColor.G, fieldColor.B));
            var line = new Pen(new SolidColorBrush(fieldColor), 1);
            var signTint = new SolidColorBrush(Color.FromArgb(46, 126, 87, 194));
            var label = new SolidColorBrush(Color.FromRgb(0x11, 0x3A, 0x7A));
            foreach (var f in _editor.DesignFields)
            {
                if (f.Page != _page.Index || (onlyChanged && !_editor.IsFieldChanged(f))) continue;
                var r = EditDrawing.Scale(f.Box, Z);
                bool selected = !onlyChanged && f.Id == _editor.SelectedFieldId;
                if (f.Kind is DesignFieldKind.Radio) dc.DrawEllipse(tint, selected ? new Pen(accent, 2) : line, r.Center, r.Width / 2, r.Height / 2);
                else dc.DrawRectangle(f.Kind == DesignFieldKind.Signature ? signTint : tint, selected ? new Pen(accent, 2) : line, r);
                string text = f.Kind is DesignFieldKind.Radio ? f.Props.Export : f.Name;
                double size = Math.Clamp(r.Height * 0.55, 7, 12);
                var ft = new FormattedText(text, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, new Typeface(FontFamily.Default, FontStyle.Normal, FontWeight.SemiBold), size, label)
                {
                    MaxTextWidth = Math.Max(10, f.Kind is DesignFieldKind.CheckBox or DesignFieldKind.Radio ? 160 : r.Width - 4),
                    MaxLineCount = 1,
                    Trimming = TextTrimming.CharacterEllipsis,
                };
                var at = f.Kind is DesignFieldKind.CheckBox or DesignFieldKind.Radio
                    ? new Point(r.Right + 3, r.Y + (r.Height - ft.Height) / 2)
                    : new Point(r.X + 2, r.Y + Math.Max(0, (r.Height - ft.Height) / 2));
                dc.DrawText(ft, at);
                if (selected && !f.Signed)
                    dc.DrawRectangle(Brushes.White, new Pen(accent, 1.5), new Rect(r.Right - Handle / 2, r.Bottom - Handle / 2, Handle, Handle));
            }
        }

        private bool OnLinkHandle(Point p, EditableLink link)
        {
            var r = EditDrawing.Scale(link.Box, Z);
            return new Rect(r.Right - Handle, r.Bottom - Handle, Handle * 2, Handle * 2).Contains(p);
        }

        /// <summary>Immagine già nella pagina spostata, sostituita o tolta: si copre il posto vecchio e la si disegna nel nuovo.</summary>
        private void DrawImageChange(DrawingContext dc, ImageChange change)
        {
            if (EditorWorkspace.IsNoOp(change)) return;
            dc.DrawRectangle(Brushes.White, null, EditDrawing.Scale(change.Image.Box, Z).Inflate(1.5));
            if (change.Deleted || _editor.ImagePreview(change) is not { } bitmap) return;
            var box = EditDrawing.Scale(change.Box, Z);
            if (change.Replacement != null)
            {
                // la nuova immagine entra nel riquadro senza deformarsi
                double ratio = bitmap.Size.Width / Math.Max(1, bitmap.Size.Height);
                double w = box.Width, h = box.Width / ratio;
                if (h > box.Height) { h = box.Height; w = h * ratio; }
                box = new Rect(box.X + (box.Width - w) / 2, box.Y + (box.Height - h) / 2, w, h);
            }
            dc.DrawImage(bitmap, box);
        }

        /// <summary>Toglie i punti troppo vicini (il mouse ne manda moltissimi).</summary>
        private static List<Point> Simplify(List<Point> points)
        {
            var result = new List<Point> { points[0] };
            foreach (var p in points.Skip(1))
            {
                var last = result[^1];
                if (Math.Abs(p.X - last.X) + Math.Abs(p.Y - last.Y) >= 1.5) result.Add(p);
            }
            if (result.Count == 1 && points.Count > 1) result.Add(points[^1]);
            return result;
        }
    }
}
