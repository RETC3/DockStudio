using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;
using PdfSharp.Drawing;
using PdfSharp.Pdf;
using SkiaSharp;

namespace DockPDF.Engine
{
    /// <summary>Le aggiunte che valgono per tutte le pagine (o per un intervallo).</summary>
    public enum MarkKind
    {
        HeaderFooter,
        Watermark,
        Background,
    }

    /// <summary>Le pagine a cui si applica un'aggiunta: da <see cref="First"/> a <see cref="Last"/> (0 = prima; -1 = ultima).</summary>
    public abstract record MarkSpec
    {
        public int First { get; init; }
        public int Last { get; init; } = -1;

        public bool Applies(int page, int count)
        {
            int last = Last < 0 || Last >= count ? count - 1 : Last;
            return page >= Math.Max(0, First) && page <= last;
        }

        [JsonIgnore] public abstract MarkKind Kind { get; }
    }

    /// <summary>
    /// Intestazione e piè di pagina: tre testi in alto e tre in basso. Nei testi {n} è il numero della pagina
    /// (da <see cref="StartNumber"/>), {N} il numero di pagine, {date} la data e {file} il nome del file.
    /// </summary>
    public sealed record HeaderFooterSpec : MarkSpec
    {
        public string HeaderLeft { get; init; } = "";
        public string HeaderCenter { get; init; } = "";
        public string HeaderRight { get; init; } = "";
        public string FooterLeft { get; init; } = "";
        public string FooterCenter { get; init; } = "";
        public string FooterRight { get; init; } = "";
        public FontFamilyKind Family { get; init; } = FontFamilyKind.Sans;
        public double Size { get; init; } = 10;
        public uint Color { get; init; } = 0xFF000000;

        /// <summary>Margini dal bordo della pagina, in punti.</summary>
        public double Top { get; init; } = 28;
        public double Bottom { get; init; } = 28;
        public double Side { get; init; } = 50;

        public int StartNumber { get; init; } = 1;

        /// <summary>Il nome del file per {file} (non si salva nelle impostazioni).</summary>
        [JsonIgnore] public string FileName { get; init; } = "";

        [JsonIgnore] public DateTime Date { get; init; } = DateTime.Now;

        public override MarkKind Kind => MarkKind.HeaderFooter;

        public bool IsEmpty => new[] { HeaderLeft, HeaderCenter, HeaderRight, FooterLeft, FooterCenter, FooterRight }.All(string.IsNullOrWhiteSpace);

        /// <summary>Il testo con i segnaposto sostituiti.</summary>
        public string Expand(string text, int page, int count) => text
            .Replace("{n}", (StartNumber + page - Math.Max(0, First)).ToString())
            .Replace("{N}", count.ToString())
            .Replace("{date}", Date.ToString("d"))
            .Replace("{file}", FileName);
    }

    /// <summary>Filigrana: un testo o un'immagine al centro della pagina, trasparente e inclinata.</summary>
    public sealed record WatermarkSpec : MarkSpec
    {
        public string Text { get; init; } = "";

        /// <summary>Immagine (PNG o JPEG) al posto del testo. Non si salva nelle impostazioni.</summary>
        [JsonIgnore] public byte[]? Image { get; init; }

        public FontFamilyKind Family { get; init; } = FontFamilyKind.Sans;
        public bool Bold { get; init; } = true;

        /// <summary>Dimensione del testo in punti; 0 = la più grande che entra nella pagina.</summary>
        public double Size { get; init; }

        public uint Color { get; init; } = 0xFF9AA0A6;

        /// <summary>Opacità tra 0 e 1.</summary>
        public double Opacity { get; init; } = 0.35;

        /// <summary>Inclinazione in gradi (positiva = sale verso destra).</summary>
        public double Rotation { get; init; } = 45;

        /// <summary>Dietro al contenuto della pagina invece che sopra.</summary>
        public bool Behind { get; init; }

        /// <summary>Larghezza dell'immagine rispetto alla pagina.</summary>
        public double Scale { get; init; } = 0.5;

        public override MarkKind Kind => MarkKind.Watermark;
    }

    /// <summary>Sfondo: un colore o un'immagine (adattata alla pagina) dietro al contenuto.</summary>
    public sealed record BackgroundSpec : MarkSpec
    {
        public uint Color { get; init; } = 0xFFFFF6DA;

        [JsonIgnore] public byte[]? Image { get; init; }

        public double Opacity { get; init; } = 1;

        public override MarkKind Kind => MarkKind.Background;
    }

    /// <summary>Disegno delle aggiunte (con PDFsharp) e impostazioni salvate nel file.</summary>
    public static class PdfMarks
    {
        private static readonly JsonSerializerOptions Json = new() { WriteIndented = false };

        public static string Serialize(MarkSpec spec) => spec switch
        {
            HeaderFooterSpec h => JsonSerializer.Serialize(h, Json),
            WatermarkSpec w => JsonSerializer.Serialize(w, Json),
            BackgroundSpec b => JsonSerializer.Serialize(b, Json),
            _ => "",
        };

        public static MarkSpec? Deserialize(MarkKind kind, string? json)
        {
            if (string.IsNullOrWhiteSpace(json)) return null;
            try
            {
                return kind switch
                {
                    MarkKind.HeaderFooter => JsonSerializer.Deserialize<HeaderFooterSpec>(json, Json),
                    MarkKind.Watermark => JsonSerializer.Deserialize<WatermarkSpec>(json, Json),
                    _ => JsonSerializer.Deserialize<BackgroundSpec>(json, Json),
                };
            }
            catch (JsonException)
            {
                return null;
            }
        }

        /// <summary>
        /// Disegna l'aggiunta della pagina <paramref name="page"/> (di <paramref name="count"/>) su <paramref name="gfx"/>,
        /// nelle coordinate della pagina come si vede (larga <paramref name="width"/>, alta <paramref name="height"/>).
        /// </summary>
        public static void Draw(XGraphics gfx, MarkSpec spec, int page, int count, double width, double height)
        {
            switch (spec)
            {
                case HeaderFooterSpec h:
                {
                    var font = PdfEditor.Font(h.Family, h.Size);
                    var brush = new XSolidBrush(PdfEditor.Color(new Argb(h.Color)));
                    double headerY = h.Top, footerY = height - h.Bottom;
                    foreach (var (text, x, format, y) in new[]
                    {
                        (h.HeaderLeft, h.Side, XStringFormats.TopLeft, headerY),
                        (h.HeaderCenter, width / 2, XStringFormats.TopCenter, headerY),
                        (h.HeaderRight, width - h.Side, XStringFormats.TopRight, headerY),
                        (h.FooterLeft, h.Side, XStringFormats.BottomLeft, footerY),
                        (h.FooterCenter, width / 2, XStringFormats.BottomCenter, footerY),
                        (h.FooterRight, width - h.Side, XStringFormats.BottomRight, footerY),
                    })
                    {
                        if (string.IsNullOrWhiteSpace(text)) continue;
                        gfx.DrawString(h.Expand(text, page, count), font, brush, x, y, format);
                    }
                    break;
                }
                case WatermarkSpec w:
                {
                    var state = gfx.Save();
                    gfx.RotateAtTransform(-w.Rotation, new XPoint(width / 2, height / 2));
                    if (w.Image is { Length: > 0 } image)
                    {
                        using var img = TransparentImage(image, w.Opacity);
                        double ratio = img.PixelWidth / (double)Math.Max(1, img.PixelHeight);
                        double iw = width * Math.Clamp(w.Scale, 0.05, 1.5), ih = iw / ratio;
                        gfx.DrawImage(img, (width - iw) / 2, (height - ih) / 2, iw, ih);
                    }
                    else if (!string.IsNullOrWhiteSpace(w.Text))
                    {
                        double size = w.Size > 0 ? w.Size : FitSize(gfx, w, width, height);
                        var font = PdfEditor.Font(w.Family, size, w.Bold);
                        var c = new Argb(w.Color);
                        var color = XColor.FromArgb((int)Math.Round(Math.Clamp(w.Opacity, 0, 1) * 255), c.R, c.G, c.B);
                        gfx.DrawString(w.Text, font, new XSolidBrush(color), new XPoint(width / 2, height / 2), XStringFormats.Center);
                    }
                    gfx.Restore(state);
                    break;
                }
                case BackgroundSpec b:
                {
                    if (b.Image is { Length: > 0 } image)
                    {
                        using var img = TransparentImage(image, b.Opacity);
                        // tutta la pagina, senza deformare l'immagine
                        double ratio = img.PixelWidth / (double)Math.Max(1, img.PixelHeight);
                        double iw = width, ih = width / ratio;
                        if (ih > height) { ih = height; iw = ih * ratio; }
                        gfx.DrawImage(img, (width - iw) / 2, (height - ih) / 2, iw, ih);
                    }
                    else
                    {
                        var c = new Argb(b.Color);
                        var color = XColor.FromArgb((int)Math.Round(Math.Clamp(b.Opacity, 0, 1) * c.A), c.R, c.G, c.B);
                        gfx.DrawRectangle(new XSolidBrush(color), 0, 0, width, height);
                    }
                    break;
                }
            }
        }

        /// <summary>La dimensione del testo della filigrana che, inclinato, entra nella pagina con un po' di margine.</summary>
        public static double FitSize(XGraphics gfx, WatermarkSpec w, double width, double height)
        {
            var probe = PdfEditor.Font(w.Family, 100, w.Bold);
            var m = gfx.MeasureString(w.Text, probe);
            return FitSize(m.Width / 100, 1.0, w.Rotation, width, height);
        }

        /// <summary>
        /// La dimensione del testo inclinato di <paramref name="rotation"/> gradi che entra nell'85% della pagina,
        /// sapendo quanto è largo e alto (in proporzione alla dimensione) il testo.
        /// </summary>
        public static double FitSize(double widthPerPoint, double heightPerPoint, double rotation, double width, double height)
        {
            double a = Math.Abs(Math.Cos(rotation * Math.PI / 180)), b = Math.Abs(Math.Sin(rotation * Math.PI / 180));
            double needW = widthPerPoint * a + heightPerPoint * b, needH = widthPerPoint * b + heightPerPoint * a;
            double size = Math.Min(width * 0.85 / Math.Max(1e-6, needW), height * 0.85 / Math.Max(1e-6, needH));
            return Math.Clamp(size, 6, 400);
        }

        /// <summary>L'immagine con l'opacità applicata ai pixel (PDFsharp non ha un'opacità per le immagini).</summary>
        private static XImage TransparentImage(byte[] data, double opacity)
        {
            if (opacity >= 0.999)
            {
                var copy = new MemoryStream(data.Length);
                copy.Write(data);
                copy.Position = 0;
                return XImage.FromStream(copy);
            }
            using var decoded = SKBitmap.Decode(data) ?? throw new InvalidDataException("Immagine non leggibile");
            using var bitmap = new SKBitmap(new SKImageInfo(decoded.Width, decoded.Height, SKColorType.Rgba8888, SKAlphaType.Unpremul));
            using (var canvas = new SKCanvas(bitmap))
            {
                canvas.Clear(SKColors.Transparent);
                using var paint = new SKPaint { Color = SKColors.White.WithAlpha((byte)Math.Round(Math.Clamp(opacity, 0, 1) * 255)) };
                canvas.DrawBitmap(decoded, 0, 0, paint);
            }
            using var png = bitmap.Encode(SKEncodedImageFormat.Png, 100);
            var stream = new MemoryStream(png.ToArray());
            return XImage.FromStream(stream);
        }

        /// <summary>Una pagina di PDFsharp per ogni pagina indicata, con l'aggiunta disegnata (come in <see cref="PdfEditor"/>).</summary>
        internal static byte[] Overlay(PdfFile file, MarkSpec spec, IReadOnlyList<int> pages)
        {
            PdfFonts.Install();
            using var layer = new PdfDocument();
            foreach (var index in pages)
            {
                var g = file.Geometry(index);
                var page = layer.AddPage();
                page.Width = XUnit.FromPoint(g.Width);
                page.Height = XUnit.FromPoint(g.Height);
                using var gfx = XGraphics.FromPdfPage(page);
                var (a, b, c, d, e, f) = g.ViewToUnrotatedTopDown();
                gfx.MultiplyTransform(new XMatrix(a, b, c, d, e, f));
                Draw(gfx, spec, index, file.PageCount, g.ViewWidth, g.ViewHeight);
            }
            using var ms = new MemoryStream();
            layer.Save(ms, false);
            return ms.ToArray();
        }

        // ---- Operazioni sul documento intero (byte in entrata, byte in uscita) ---------------------------

        /// <summary>Aggiunge l'intestazione, la filigrana o lo sfondo (togliendo prima quelli dello stesso tipo).</summary>
        public static byte[] Add(byte[] bytes, MarkSpec spec)
        {
            using var file = PdfFile.Open(bytes, "documento");
            var pages = Enumerable.Range(0, file.PageCount).Where(p => spec.Applies(p, file.PageCount)).ToList();
            file.RemoveMarks(spec.Kind);
            if (pages.Count == 0) return file.SaveToBytes();
            var overlay = Overlay(file, spec, pages);
            file.InsertMarks(spec, overlay, pages);
            return file.SaveToBytes();
        }

        /// <summary>Toglie le aggiunte del tipo indicato (anche quelle fatte da altri programmi, se marcate come tali).</summary>
        public static byte[] Remove(byte[] bytes, MarkKind kind)
        {
            using var file = PdfFile.Open(bytes, "documento");
            return file.RemoveMarks(kind) > 0 ? file.SaveToBytes() : bytes;
        }

        /// <summary>
        /// Ritaglia le pagine: si tolgono i margini indicati (in punti, come si vede la pagina) dal riquadro visibile.
        /// </summary>
        public static byte[] Crop(byte[] bytes, IReadOnlyCollection<int> pages, double left, double top, double right, double bottom)
        {
            using var file = PdfFile.Open(bytes, "documento");
            file.Crop(pages, left, top, right, bottom);
            return file.SaveToBytes();
        }
    }
}
