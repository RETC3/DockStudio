using System;
using System.Collections.Generic;
using DockStudio.Imaging;
using SkiaSharp;

namespace DockPDF.Engine
{
    public sealed unsafe partial class PdfFile
    {
        /// <summary>
        /// Le immagini della pagina (solo quelle direttamente nel contenuto, non dentro i gruppi), dal fondo verso
        /// l'alto, con il riquadro dove si vedono.
        /// </summary>
        public IReadOnlyList<PdfPageImage> PageImages(int index)
        {
            var result = new List<PdfPageImage>();
            lock (Pdfium.Sync)
            {
                var page = LoadPage(index);
                try
                {
                    var geometry = GeometryOf(page);
                    int count = Pdfium.FPDFPage_CountObjects(page);
                    for (int i = 0; i < count; i++)
                    {
                        var obj = Pdfium.FPDFPage_GetObject(page, i);
                        if (obj == IntPtr.Zero || Pdfium.FPDFPageObj_GetType(obj) != Pdfium.FPDF_PAGEOBJ_IMAGE) continue;
                        float l, b, r, t;
                        if (Pdfium.FPDFPageObj_GetBounds(obj, &l, &b, &r, &t) == 0) continue;
                        var box = geometry.ToView(l, b, r, t);
                        // le immagini minuscole (puntini, righe) non si propongono
                        if (box.Width < 4 || box.Height < 4) continue;
                        // la parte visibile (le immagini possono uscire dalla pagina)
                        double x1 = Math.Max(0, box.X), y1 = Math.Max(0, box.Y);
                        double x2 = Math.Min(geometry.ViewWidth, box.Right), y2 = Math.Min(geometry.ViewHeight, box.Bottom);
                        if (x2 - x1 < 4 || y2 - y1 < 4) continue;
                        int w = 0, h = 0;
                        var bitmap = Pdfium.FPDFImageObj_GetBitmap(obj);
                        if (bitmap != IntPtr.Zero)
                        {
                            w = Pdfium.FPDFBitmap_GetWidth(bitmap);
                            h = Pdfium.FPDFBitmap_GetHeight(bitmap);
                            Pdfium.FPDFBitmap_Destroy(bitmap);
                        }
                        result.Add(new PdfPageImage(index, i, box, w, h));
                    }
                }
                finally
                {
                    Pdfium.FPDF_ClosePage(page);
                }
            }
            return result;
        }

        /// <summary>
        /// I pixel dell'immagine (oggetto <paramref name="obj"/> della pagina), così come sono nel file; null se
        /// non si riescono a leggere.
        /// </summary>
        public SKBitmap? ImagePixels(int index, int obj)
        {
            lock (Pdfium.Sync)
            {
                var page = LoadPage(index);
                try
                {
                    var o = Pdfium.FPDFPage_GetObject(page, obj);
                    if (o == IntPtr.Zero || Pdfium.FPDFPageObj_GetType(o) != Pdfium.FPDF_PAGEOBJ_IMAGE) return null;
                    var bitmap = Pdfium.FPDFImageObj_GetBitmap(o);
                    if (bitmap == IntPtr.Zero) bitmap = Pdfium.FPDFImageObj_GetRenderedBitmap(_document, page, o);
                    if (bitmap == IntPtr.Zero) return null;
                    try { return ToSkia(bitmap); }
                    finally { Pdfium.FPDFBitmap_Destroy(bitmap); }
                }
                finally
                {
                    Pdfium.FPDF_ClosePage(page);
                }
            }
        }

        /// <summary>Copia una bitmap di PDFium (grigio, BGR, BGRx o BGRA) in una bitmap di Skia.</summary>
        private static SKBitmap? ToSkia(IntPtr bitmap)
        {
            int w = Pdfium.FPDFBitmap_GetWidth(bitmap), h = Pdfium.FPDFBitmap_GetHeight(bitmap);
            int stride = Pdfium.FPDFBitmap_GetStride(bitmap), format = Pdfium.FPDFBitmap_GetFormat(bitmap);
            byte* src = (byte*)Pdfium.FPDFBitmap_GetBuffer(bitmap);
            if (w <= 0 || h <= 0 || src == null) return null;
            var result = new SKBitmap(new SKImageInfo(w, h, SKColorType.Bgra8888, SKAlphaType.Unpremul));
            byte* dst = (byte*)result.GetPixels();
            int dstStride = result.RowBytes;
            for (int y = 0; y < h; y++)
            {
                byte* s = src + (long)y * stride;
                byte* d = dst + (long)y * dstStride;
                for (int x = 0; x < w; x++)
                {
                    switch (format)
                    {
                        case 1: // grigio
                            d[0] = d[1] = d[2] = s[x];
                            d[3] = 255;
                            break;
                        case 2: // BGR
                            d[0] = s[x * 3];
                            d[1] = s[x * 3 + 1];
                            d[2] = s[x * 3 + 2];
                            d[3] = 255;
                            break;
                        case 3: // BGRx
                            d[0] = s[x * 4];
                            d[1] = s[x * 4 + 1];
                            d[2] = s[x * 4 + 2];
                            d[3] = 255;
                            break;
                        default: // BGRA
                            d[0] = s[x * 4];
                            d[1] = s[x * 4 + 1];
                            d[2] = s[x * 4 + 2];
                            d[3] = s[x * 4 + 3];
                            break;
                    }
                    d += 4;
                }
            }
            result.NotifyPixelsChanged();
            return result;
        }

        /// <summary>
        /// La trasformazione (nello spazio del PDF) che porta il riquadro <paramref name="from"/> della vista sul
        /// riquadro <paramref name="to"/>.
        /// </summary>
        private static (double A, double B, double C, double D, double E, double F) BoxTransform(PageGeometry g, PageRect from, PageRect to)
        {
            double sx = from.Width > 0 ? to.Width / from.Width : 1, sy = from.Height > 0 ? to.Height / from.Height : 1;
            PagePoint Map(double px, double py)
            {
                var v = g.ToView(px, py);
                return g.FromView(to.X + (v.X - from.X) * sx, to.Y + (v.Y - from.Y) * sy);
            }
            var o = Map(0, 0);
            var x = Map(1, 0);
            var y = Map(0, 1);
            return (x.X - o.X, x.Y - o.Y, y.X - o.X, y.Y - o.Y, o.X, o.Y);
        }

        /// <summary>Applica alle immagini spostamenti e sostituzioni (gli oggetti sono già stati trovati).</summary>
        private void ApplyImageChange(IntPtr page, PageGeometry g, IntPtr obj, ImageChange change)
        {
            if (change.Replacement is { Length: > 0 } data)
            {
                using var decoded = SKBitmap.Decode(data);
                if (decoded == null) return;
                using var bgra = new SKBitmap(new SKImageInfo(decoded.Width, decoded.Height, SKColorType.Bgra8888, SKAlphaType.Unpremul));
                if (!decoded.CopyTo(bgra, SKColorType.Bgra8888))
                {
                    using var canvas = new SKCanvas(bgra);
                    canvas.Clear(SKColors.Transparent);
                    canvas.DrawBitmap(decoded, 0, 0);
                }
                var fpdf = Pdfium.FPDFBitmap_CreateEx(bgra.Width, bgra.Height, Pdfium.FPDFBitmap_BGRA, (void*)bgra.GetPixels(), bgra.RowBytes);
                try
                {
                    IntPtr p = page;
                    if (Pdfium.FPDFImageObj_SetBitmap(&p, 1, obj, fpdf) == 0) return;
                }
                finally
                {
                    Pdfium.FPDFBitmap_Destroy(fpdf);
                }
                // dentro il riquadro, senza deformarla, dritta come si vede la pagina
                double ratio = bgra.Width / (double)Math.Max(1, bgra.Height);
                var box = change.Box;
                double w = box.Width, h = box.Width / ratio;
                if (h > box.Height) { h = box.Height; w = h * ratio; }
                double x = box.X + (box.Width - w) / 2, y = box.Y + (box.Height - h) / 2;
                var origin = g.FromView(x, y + h);
                var right = g.FromView(x + w, y + h);
                var top = g.FromView(x, y);
                var m = new Pdfium.FsMatrix
                {
                    A = (float)(right.X - origin.X), B = (float)(right.Y - origin.Y),
                    C = (float)(top.X - origin.X), D = (float)(top.Y - origin.Y),
                    E = (float)origin.X, F = (float)origin.Y,
                };
                // il ritaglio della vecchia immagine non vale per quella nuova: lo si porta nel riquadro nuovo
                var (ca, cb, cc, cd, ce, cf) = BoxTransform(g, change.Image.Box, change.Box);
                Pdfium.FPDFPageObj_TransformClipPath(obj, ca, cb, cc, cd, ce, cf);
                Pdfium.FPDFPageObj_SetMatrix(obj, &m);
                return;
            }
            if (!change.IsMoved) return;
            var (a, b, c, d, e, f) = BoxTransform(g, change.Image.Box, change.Box);
            Pdfium.FPDFPageObj_Transform(obj, a, b, c, d, e, f);
            Pdfium.FPDFPageObj_TransformClipPath(obj, a, b, c, d, e, f);
        }
    }
}
