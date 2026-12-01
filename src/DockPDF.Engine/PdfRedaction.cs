using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using PdfSharp.Pdf;
using PdfSharp.Pdf.Advanced;
using PdfSharp.Pdf.IO;
using SkiaSharp;

namespace DockPDF.Engine
{
    /// <summary>Una zona da oscurare: quello che c'è sotto si toglie davvero dal file e al suo posto resta un riquadro.</summary>
    public sealed record RedactionItem(int Page, PageRect Box) : EditItem(Page);

    /// <summary>Com'è andato l'oscuramento.</summary>
    public sealed record RedactionResult(byte[] Pdf, int TextRemoved, int ImagesChanged, int AnnotationsRemoved, int Unreachable);

    /// <summary>Le informazioni personali che si possono cercare per oscurarle tutte insieme.</summary>
    public enum RedactPattern
    {
        Email,
        Phone,
        TaxCode,
        Iban,
    }

    /// <summary>
    /// Oscuramento (redazione): nelle zone indicate si tolgono il testo (anche solo alcune lettere di una riga, il
    /// resto resta con il suo carattere), i pixel delle immagini, i disegni e le annotazioni; poi si disegna un
    /// riquadro pieno. Il file si riscrive da capo, così non restano copie nascoste di quello che c'era.
    /// </summary>
    public static partial class PdfRedaction
    {
        public static RedactionResult Apply(byte[] bytes, IReadOnlyList<RedactionItem> areas, Argb fill)
        {
            if (areas.Count == 0) return new RedactionResult(bytes, 0, 0, 0, 0);
            byte[] redacted;
            int text, images, annots, unreachable;
            using (var file = PdfFile.Open(bytes, "documento"))
                (redacted, text, images, annots, unreachable) = file.Redact(areas, fill);
            // si riscrive con PDFsharp: restano solo gli oggetti raggiungibili (niente vecchi contenuti) e i campi
            // del modulo i cui riquadri sono stati tolti escono anche dal modulo (con i loro valori)
            using var document = PdfReader.Open(new MemoryStream(redacted), PdfDocumentOpenMode.Modify);
            PdfFormDesign.RemoveOrphanFields(document);
            using var output = new MemoryStream();
            document.Save(output, false);
            return new RedactionResult(output.ToArray(), text, images, annots, unreachable);
        }

        // ---- Ricerca delle informazioni personali -------------------------------------------------------

        [GeneratedRegex(@"[A-Za-z0-9._%+\-]+@[A-Za-z0-9.\-]+\.[A-Za-z]{2,}")]
        private static partial Regex EmailPattern();

        [GeneratedRegex(@"(?<![\w+])(?:\+\d{1,3}[\s.\-]?)?(?:\(?\d{2,4}\)?[\s.\-]?)?\d{3,4}[\s.\-]?\d{3,4}(?![\w])")]
        private static partial Regex PhonePattern();

        [GeneratedRegex(@"\b[A-Z]{6}\d{2}[A-EHLMPR-T]\d{2}[A-Z]\d{3}[A-Z]\b", RegexOptions.IgnoreCase)]
        private static partial Regex TaxCodePattern();

        [GeneratedRegex(@"\b[A-Z]{2}\d{2}(?:\s?[A-Z0-9]{4}){2,7}(?:\s?[A-Z0-9]{1,4})?\b")]
        private static partial Regex IbanPattern();

        private static Regex Pattern(RedactPattern p) => p switch
        {
            RedactPattern.Email => EmailPattern(),
            RedactPattern.Phone => PhonePattern(),
            RedactPattern.TaxCode => TaxCodePattern(),
            _ => IbanPattern(),
        };

        /// <summary>
        /// Dove compare nella pagina il testo cercato (o le informazioni personali scelte): i riquadri da oscurare.
        /// </summary>
        public static IReadOnlyList<(string Text, IReadOnlyList<PageRect> Boxes)> Find(PdfFile file, int page, string? text, bool matchCase, bool wholeWords,
            IReadOnlyCollection<RedactPattern> patterns)
        {
            var result = new List<(string, IReadOnlyList<PageRect>)>();
            string content = file.Text(page);
            var regexes = new List<Regex>();
            if (!string.IsNullOrWhiteSpace(text))
            {
                string pattern = Regex.Escape(text.Trim());
                if (wholeWords) pattern = @"(?<!\w)" + pattern + @"(?!\w)";
                regexes.Add(new Regex(pattern, matchCase ? RegexOptions.None : RegexOptions.IgnoreCase | RegexOptions.CultureInvariant));
            }
            regexes.AddRange(patterns.Select(Pattern));
            foreach (var regex in regexes)
                foreach (Match m in regex.Matches(content))
                {
                    // un "telefono" deve avere almeno 8 cifre
                    if (regex == PhonePattern() && m.Value.Count(char.IsDigit) < 8) continue;
                    var (_, boxes) = file.TextRange(page, m.Index, m.Length);
                    if (boxes.Count > 0) result.Add((m.Value, boxes));
                }
            return result;
        }
    }

    public sealed unsafe partial class PdfFile
    {
        /// <summary>Applica l'oscuramento con PDFium (vedi <see cref="PdfRedaction.Apply"/>).</summary>
        internal (byte[] Pdf, int Text, int Images, int Annotations, int Unreachable) Redact(IReadOnlyList<RedactionItem> areas, Argb fill)
        {
            int textRemoved = 0, imagesChanged = 0, annotsRemoved = 0, unreachable = 0;
            lock (Pdfium.Sync)
            {
                ObjectDisposedException.ThrowIf(_document == IntPtr.Zero, this);
                foreach (var group in areas.GroupBy(a => a.Page))
                {
                    if (group.Key < 0 || group.Key >= PageCount) continue;
                    var page = LoadPage(group.Key);
                    var textPage = IntPtr.Zero;
                    try
                    {
                        var g = GeometryOf(page);
                        // le zone nello spazio del PDF
                        var zones = group.Select(a =>
                        {
                            var p1 = g.FromView(a.Box.X, a.Box.Y);
                            var p2 = g.FromView(a.Box.Right, a.Box.Bottom);
                            return (L: Math.Min(p1.X, p2.X), B: Math.Min(p1.Y, p2.Y), R: Math.Max(p1.X, p2.X), T: Math.Max(p1.Y, p2.Y));
                        }).ToList();
                        bool Inside(double x, double y) => zones.Any(z => x >= z.L && x <= z.R && y >= z.B && y <= z.T);
                        bool Touches(double l, double b, double r, double t) => zones.Any(z => l < z.R && r > z.L && b < z.T && t > z.B);
                        bool Within(double l, double b, double r, double t) => zones.Any(z => l >= z.L - 0.5 && r <= z.R + 0.5 && b >= z.B - 0.5 && t <= z.T + 0.5);

                        // ---- testo: le lettere di ogni oggetto, con quelle da togliere
                        textPage = Pdfium.FPDFText_LoadPage(page);
                        var letters = new Dictionary<IntPtr, List<(char Ch, double X, double Y, bool Hit)>>();
                        int chars = textPage == IntPtr.Zero ? 0 : Pdfium.FPDFText_CountChars(textPage);
                        for (int i = 0; i < chars; i++)
                        {
                            var obj = Pdfium.FPDFText_GetTextObject(textPage, i);
                            if (obj == IntPtr.Zero) continue;
                            double l, r, b, t, ox, oy;
                            if (Pdfium.FPDFText_GetCharBox(textPage, i, &l, &r, &b, &t) == 0) continue;
                            Pdfium.FPDFText_GetCharOrigin(textPage, i, &ox, &oy);
                            bool hit = Inside((l + r) / 2, (b + t) / 2) || (r - l < 0.01 && Inside(ox, oy));
                            if (!letters.TryGetValue(obj, out var list)) letters[obj] = list = new();
                            list.Add(((char)Pdfium.FPDFText_GetUnicode(textPage, i), ox, oy, hit));
                        }

                        var remove = new List<IntPtr>();
                        var add = new List<IntPtr>();
                        int count = Pdfium.FPDFPage_CountObjects(page);
                        var topLevel = new HashSet<IntPtr>();
                        for (int k = 0; k < count; k++)
                        {
                            var obj = Pdfium.FPDFPage_GetObject(page, k);
                            if (obj == IntPtr.Zero) continue;
                            topLevel.Add(obj);
                            int type = Pdfium.FPDFPageObj_GetType(obj);
                            float fl, fb, fr, ft;
                            if (Pdfium.FPDFPageObj_GetBounds(obj, &fl, &fb, &fr, &ft) == 0) continue;
                            if (!Touches(fl, fb, fr, ft)) continue;
                            switch (type)
                            {
                                case Pdfium.FPDF_PAGEOBJ_TEXT:
                                {
                                    if (!letters.TryGetValue(obj, out var list) || !list.Any(c => c.Hit))
                                    {
                                        if (!letters.ContainsKey(obj) && Within(fl, fb, fr, ft)) remove.Add(obj);
                                        break;
                                    }
                                    textRemoved += list.Count(c => c.Hit && !char.IsWhiteSpace(c.Ch));
                                    remove.Add(obj);
                                    if (list.All(c => c.Hit)) break;
                                    // il resto della riga resta com'era: un oggetto nuovo per ogni pezzo, con lo stesso carattere
                                    var run = new List<(char Ch, double X, double Y, bool Hit)>();
                                    foreach (var c in list.Append(('\0', 0, 0, true)))
                                    {
                                        if (!c.Hit) { run.Add(c); continue; }
                                        if (run.Count > 0 && run.Any(x => !char.IsWhiteSpace(x.Ch)) && CloneRun(obj, run) is { } piece) add.Add(piece);
                                        run.Clear();
                                    }
                                    break;
                                }
                                case Pdfium.FPDF_PAGEOBJ_IMAGE:
                                    if (Within(fl, fb, fr, ft)) remove.Add(obj);
                                    else if (!BlankImagePart(page, obj, zones, fill)) remove.Add(obj);
                                    imagesChanged++;
                                    break;
                                case Pdfium.FPDF_PAGEOBJ_PATH:
                                    if (Within(fl, fb, fr, ft)) remove.Add(obj);
                                    break;
                                default:
                                    // gruppi (form XObject): tolti se stanno tutti nella zona, altrimenti restano coperti
                                    if (Within(fl, fb, fr, ft)) remove.Add(obj);
                                    else if (letters.Keys.Any(o => !topLevel.Contains(o) && letters[o].Any(c => c.Hit))) unreachable++;
                                    break;
                            }
                        }
                        // testo dentro i gruppi: non si toglie, si conta
                        foreach (var (obj, list) in letters)
                            if (!topLevel.Contains(obj) && list.Any(c => c.Hit) && unreachable == 0) unreachable++;

                        foreach (var obj in remove.Distinct())
                            if (Pdfium.FPDFPage_RemoveObject(page, obj) != 0) Pdfium.FPDFPageObj_Destroy(obj);
                        foreach (var obj in add) Pdfium.FPDFPage_InsertObject(page, obj);

                        // ---- annotazioni (commenti, link, campi) che toccano la zona
                        for (int a = Pdfium.FPDFPage_GetAnnotCount(page) - 1; a >= 0; a--)
                        {
                            var annot = Pdfium.FPDFPage_GetAnnot(page, a);
                            if (annot == IntPtr.Zero) continue;
                            Pdfium.FsRectF rect;
                            bool touches = Pdfium.FPDFAnnot_GetRect(annot, &rect) != 0
                                           && Touches(Math.Min(rect.Left, rect.Right), Math.Min(rect.Bottom, rect.Top), Math.Max(rect.Left, rect.Right), Math.Max(rect.Bottom, rect.Top));
                            Pdfium.FPDFPage_CloseAnnot(annot);
                            if (touches && Pdfium.FPDFPage_RemoveAnnot(page, a) != 0) annotsRemoved++;
                        }

                        // ---- il riquadro pieno al posto di quello che c'era
                        foreach (var z in zones)
                        {
                            var rectObj = Pdfium.FPDFPageObj_CreateNewRect((float)z.L, (float)z.B, (float)(z.R - z.L), (float)(z.T - z.B));
                            if (rectObj == IntPtr.Zero) continue;
                            Pdfium.FPDFPageObj_SetFillColor(rectObj, fill.R, fill.G, fill.B, 255);
                            Pdfium.FPDFPath_SetDrawMode(rectObj, Pdfium.FPDF_FILLMODE_WINDING, 0);
                            Pdfium.FPDFPage_InsertObject(page, rectObj);
                        }
                        if (Pdfium.FPDFPage_GenerateContent(page) == 0) throw new IOException($"Pagina {group.Key + 1} non riscritta");
                    }
                    finally
                    {
                        if (textPage != IntPtr.Zero) Pdfium.FPDFText_ClosePage(textPage);
                        Pdfium.FPDF_ClosePage(page);
                    }
                }
                using var output = new MemoryStream();
                if (!Pdfium.SaveAsCopy(_document, output, Pdfium.FPDF_NO_INCREMENTAL)) throw new IOException($"Salvataggio non riuscito: {Name}");
                return (output.ToArray(), textRemoved, imagesChanged, annotsRemoved, unreachable);
            }
        }

        /// <summary>Un pezzo di riga da tenere: nuovo oggetto di testo con lo stesso carattere, colore e matrice, dalla prima lettera.</summary>
        private IntPtr CloneRun(IntPtr source, List<(char Ch, double X, double Y, bool Hit)> run)
        {
            var font = Pdfium.FPDFTextObj_GetFont(source);
            float size;
            if (font == IntPtr.Zero || Pdfium.FPDFTextObj_GetFontSize(source, &size) == 0) return IntPtr.Zero;
            Pdfium.FsMatrix m;
            if (Pdfium.FPDFPageObj_GetMatrix(source, &m) == 0) return IntPtr.Zero;
            var obj = Pdfium.FPDFPageObj_CreateTextObj(_document, font, size);
            if (obj == IntPtr.Zero) return IntPtr.Zero;
            string text = new string(run.Select(c => c.Ch).ToArray()).TrimEnd();
            fixed (char* p = text + "\0") Pdfium.FPDFText_SetText(obj, p);
            m.E = (float)run[0].X;
            m.F = (float)run[0].Y;
            Pdfium.FPDFPageObj_SetMatrix(obj, &m);
            uint r, g, b, a;
            if (Pdfium.FPDFPageObj_GetFillColor(source, &r, &g, &b, &a) != 0) Pdfium.FPDFPageObj_SetFillColor(obj, r, g, b, a);
            if (Pdfium.FPDFPageObj_GetStrokeColor(source, &r, &g, &b, &a) != 0) Pdfium.FPDFPageObj_SetStrokeColor(obj, r, g, b, a);
            Pdfium.FPDFTextObj_SetTextRenderMode(obj, Pdfium.FPDFTextObj_GetTextRenderMode(source));
            return obj;
        }

        /// <summary>
        /// Riempie del colore dato i pixel dell'immagine che cadono nelle zone (solo immagini dritte). False se
        /// l'immagine non si può cambiare: allora la si toglie tutta.
        /// </summary>
        private bool BlankImagePart(IntPtr page, IntPtr obj, List<(double L, double B, double R, double T)> zones, Argb fill)
        {
            Pdfium.FsMatrix m;
            if (Pdfium.FPDFPageObj_GetMatrix(obj, &m) == 0) return false;
            if (Math.Abs(m.B) > 1e-3 || Math.Abs(m.C) > 1e-3 || Math.Abs(m.A) < 1e-6 || Math.Abs(m.D) < 1e-6) return false;
            var raw = Pdfium.FPDFImageObj_GetBitmap(obj);
            if (raw == IntPtr.Zero) return false;
            SKBitmap? pixels;
            try { pixels = ToSkia(raw); }
            finally { Pdfium.FPDFBitmap_Destroy(raw); }
            if (pixels == null) return false;
            using (pixels)
            {
                int w = pixels.Width, h = pixels.Height;
                using (var canvas = new SKCanvas(pixels))
                using (var paint = new SKPaint { Color = new SKColor(fill.R, fill.G, fill.B, 255), BlendMode = SKBlendMode.Src })
                    foreach (var z in zones)
                    {
                        // dallo spazio della pagina al quadrato unitario dell'immagine (v verso l'alto), poi ai pixel
                        double u1 = (z.L - m.E) / m.A, u2 = (z.R - m.E) / m.A;
                        double v1 = (z.B - m.F) / m.D, v2 = (z.T - m.F) / m.D;
                        double x1 = Math.Min(u1, u2) * w, x2 = Math.Max(u1, u2) * w;
                        double y1 = (1 - Math.Max(v1, v2)) * h, y2 = (1 - Math.Min(v1, v2)) * h;
                        var r = new SKRect((float)Math.Floor(Math.Max(0, x1)), (float)Math.Floor(Math.Max(0, y1)), (float)Math.Ceiling(Math.Min(w, x2)), (float)Math.Ceiling(Math.Min(h, y2)));
                        if (r.Width > 0 && r.Height > 0) canvas.DrawRect(r, paint);
                    }
                var fpdf = Pdfium.FPDFBitmap_CreateEx(w, h, Pdfium.FPDFBitmap_BGRA, (void*)pixels.GetPixels(), pixels.RowBytes);
                try
                {
                    IntPtr p = page;
                    return Pdfium.FPDFImageObj_SetBitmap(&p, 1, obj, fpdf) != 0;
                }
                finally
                {
                    Pdfium.FPDFBitmap_Destroy(fpdf);
                }
            }
        }
    }
}
