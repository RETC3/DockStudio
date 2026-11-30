using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;

namespace DockPDF.Engine
{
    /// <summary>Un risultato della ricerca: pagina, posizione nel testo della pagina e riquadri (come si vede la pagina).</summary>
    public sealed record PdfMatch(int Page, int Start, int Length, IReadOnlyList<PageRect> Boxes);

    /// <summary>Un segnalibro (con i figli): titolo e pagina di destinazione (-1 se manca), oppure un indirizzo web.</summary>
    public sealed record PdfBookmark(string Title, int Page, string? Url, IReadOnlyList<PdfBookmark> Children);

    /// <summary>Un link sulla pagina: riquadro e destinazione (pagina del documento oppure indirizzo).</summary>
    public sealed record PdfLink(PageRect Box, int Page, string? Url);

    /// <summary>Un file allegato al PDF.</summary>
    public sealed record PdfAttachment(int Index, string Name, long Size);

    /// <summary>Le proprietà del documento (Titolo, Autore, …) e la versione del formato.</summary>
    public sealed record PdfProperties(string Title, string Author, string Subject, string Keywords, string Creator,
        string Producer, DateTime? Created, DateTime? Modified, string Version);

    /// <summary>Quello che serve per leggere un PDF: ricerca, selezione del testo, segnalibri, link, allegati, proprietà.</summary>
    public sealed unsafe partial class PdfFile
    {
        /// <summary>
        /// Cerca <paramref name="text"/> in tutte le pagine (oppure da <paramref name="fromPage"/> in poi, al massimo
        /// <paramref name="limit"/> risultati).
        /// </summary>
        public IReadOnlyList<PdfMatch> Find(string text, bool matchCase = false, bool wholeWords = false, int fromPage = 0, int limit = 5000)
        {
            var result = new List<PdfMatch>();
            if (string.IsNullOrEmpty(text)) return result;
            for (int p = Math.Max(0, fromPage); p < PageCount && result.Count < limit; p++)
                result.AddRange(FindInPage(p, text, matchCase, wholeWords, limit - result.Count));
            return result;
        }

        public IReadOnlyList<PdfMatch> FindInPage(int index, string text, bool matchCase = false, bool wholeWords = false, int limit = 5000)
        {
            var result = new List<PdfMatch>();
            if (string.IsNullOrEmpty(text)) return result;
            uint flags = (matchCase ? Pdfium.FPDF_MATCHCASE : 0) | (wholeWords ? Pdfium.FPDF_MATCHWHOLEWORD : 0);
            lock (Pdfium.Sync)
            {
                var page = LoadPage(index);
                var textPage = Pdfium.FPDFText_LoadPage(page);
                try
                {
                    if (textPage == IntPtr.Zero) return result;
                    var geometry = GeometryOf(page);
                    fixed (char* what = text + "\0")
                    {
                        var handle = Pdfium.FPDFText_FindStart(textPage, (ushort*)what, flags, 0);
                        if (handle == IntPtr.Zero) return result;
                        try
                        {
                            while (result.Count < limit && Pdfium.FPDFText_FindNext(handle) != 0)
                            {
                                int start = Pdfium.FPDFText_GetSchResultIndex(handle);
                                int count = Pdfium.FPDFText_GetSchCount(handle);
                                result.Add(new PdfMatch(index, start, count, RectsOf(textPage, geometry, start, count)));
                            }
                        }
                        finally
                        {
                            Pdfium.FPDFText_FindClose(handle);
                        }
                    }
                    return result;
                }
                finally
                {
                    if (textPage != IntPtr.Zero) Pdfium.FPDFText_ClosePage(textPage);
                    Pdfium.FPDF_ClosePage(page);
                }
            }
        }

        private static List<PageRect> RectsOf(IntPtr textPage, PageGeometry geometry, int start, int count)
        {
            var boxes = new List<PageRect>();
            int n = Pdfium.FPDFText_CountRects(textPage, start, count);
            for (int i = 0; i < n; i++)
            {
                double l, t, r, b;
                if (Pdfium.FPDFText_GetRect(textPage, i, &l, &t, &r, &b) != 0) boxes.Add(geometry.ToView(l, b, r, t));
            }
            return boxes;
        }

        /// <summary>
        /// Il carattere più vicino al punto (coordinate della pagina come si vede), o -1 se non c'è testo vicino.
        /// <paramref name="tolerance"/> in punti.
        /// </summary>
        public int CharAt(int index, PagePoint at, double tolerance = 6)
        {
            lock (Pdfium.Sync)
            {
                var page = LoadPage(index);
                var textPage = Pdfium.FPDFText_LoadPage(page);
                try
                {
                    if (textPage == IntPtr.Zero) return -1;
                    var pdf = GeometryOf(page).FromView(at.X, at.Y);
                    int i = Pdfium.FPDFText_GetCharIndexAtPos(textPage, pdf.X, pdf.Y, tolerance, tolerance);
                    return i >= 0 ? i : -1;
                }
                finally
                {
                    if (textPage != IntPtr.Zero) Pdfium.FPDFText_ClosePage(textPage);
                    Pdfium.FPDF_ClosePage(page);
                }
            }
        }

        /// <summary>Numero di caratteri del testo della pagina.</summary>
        public int CharCount(int index)
        {
            lock (Pdfium.Sync)
            {
                var page = LoadPage(index);
                var textPage = Pdfium.FPDFText_LoadPage(page);
                try { return textPage == IntPtr.Zero ? 0 : Math.Max(0, Pdfium.FPDFText_CountChars(textPage)); }
                finally
                {
                    if (textPage != IntPtr.Zero) Pdfium.FPDFText_ClosePage(textPage);
                    Pdfium.FPDF_ClosePage(page);
                }
            }
        }

        /// <summary>Il testo da <paramref name="start"/> per <paramref name="count"/> caratteri e i riquadri che occupa.</summary>
        public (string Text, IReadOnlyList<PageRect> Boxes) TextRange(int index, int start, int count)
        {
            lock (Pdfium.Sync)
            {
                var page = LoadPage(index);
                var textPage = Pdfium.FPDFText_LoadPage(page);
                try
                {
                    if (textPage == IntPtr.Zero || count <= 0) return ("", Array.Empty<PageRect>());
                    int total = Pdfium.FPDFText_CountChars(textPage);
                    start = Math.Clamp(start, 0, Math.Max(0, total - 1));
                    count = Math.Clamp(count, 0, total - start);
                    var buffer = new ushort[count + 1];
                    string text;
                    fixed (ushort* b = buffer)
                    {
                        int written = Pdfium.FPDFText_GetText(textPage, start, count, b);
                        text = new string((char*)b, 0, Math.Max(0, written - 1));
                    }
                    return (text.Replace("\r\n", "\n").Replace('\r', '\n'), RectsOf(textPage, GeometryOf(page), start, count));
                }
                finally
                {
                    if (textPage != IntPtr.Zero) Pdfium.FPDFText_ClosePage(textPage);
                    Pdfium.FPDF_ClosePage(page);
                }
            }
        }

        // ---- Segnalibri e link ----------------------------------------------------------------------------

        /// <summary>I segnalibri del documento (vuoto se non ce ne sono).</summary>
        public IReadOnlyList<PdfBookmark> Bookmarks()
        {
            lock (Pdfium.Sync)
            {
                ObjectDisposedException.ThrowIf(_document == IntPtr.Zero, this);
                var seen = new HashSet<IntPtr>();
                return ReadBookmarks(IntPtr.Zero, seen, 0);
            }
        }

        private List<PdfBookmark> ReadBookmarks(IntPtr parent, HashSet<IntPtr> seen, int depth)
        {
            var list = new List<PdfBookmark>();
            if (depth > 32) return list;
            var item = Pdfium.FPDFBookmark_GetFirstChild(_document, parent);
            // i PDF rovinati possono avere segnalibri in cerchio: si guarda ognuno una volta sola
            while (item != IntPtr.Zero && seen.Add(item) && list.Count < 10000)
            {
                var title = Utf16(b => Pdfium.FPDFBookmark_GetTitle(item, b, new CULong(0)), (b, n) => Pdfium.FPDFBookmark_GetTitle(item, b, n));
                int page = -1;
                string? url = null;
                var dest = Pdfium.FPDFBookmark_GetDest(_document, item);
                if (dest == IntPtr.Zero)
                {
                    var action = Pdfium.FPDFBookmark_GetAction(item);
                    (page, url) = Target(IntPtr.Zero, action);
                }
                else
                {
                    page = Pdfium.FPDFDest_GetDestPageIndex(_document, dest);
                }
                list.Add(new PdfBookmark(title.Trim(), page, url, ReadBookmarks(item, seen, depth + 1)));
                item = Pdfium.FPDFBookmark_GetNextSibling(_document, item);
            }
            return list;
        }

        /// <summary>Pagina o indirizzo di una destinazione / azione.</summary>
        private (int Page, string? Url) Target(IntPtr dest, IntPtr action)
        {
            if (dest != IntPtr.Zero) return (Pdfium.FPDFDest_GetDestPageIndex(_document, dest), null);
            if (action == IntPtr.Zero) return (-1, null);
            uint type = (uint)Pdfium.FPDFAction_GetType(action).Value;
            if (type == Pdfium.PDFACTION_GOTO)
            {
                var d = Pdfium.FPDFAction_GetDest(_document, action);
                return (d == IntPtr.Zero ? -1 : Pdfium.FPDFDest_GetDestPageIndex(_document, d), null);
            }
            if (type == Pdfium.PDFACTION_URI)
            {
                int size = (int)Pdfium.FPDFAction_GetURIPath(_document, action, null, new CULong(0)).Value;
                if (size <= 1) return (-1, null);
                var buffer = new byte[size];
                fixed (byte* b = buffer) Pdfium.FPDFAction_GetURIPath(_document, action, b, new CULong((nuint)size));
                return (-1, Encoding.UTF8.GetString(buffer, 0, size - 1));
            }
            return (-1, null);
        }

        /// <summary>I link della pagina (verso altre pagine o indirizzi web).</summary>
        public IReadOnlyList<PdfLink> Links(int index)
        {
            var result = new List<PdfLink>();
            lock (Pdfium.Sync)
            {
                var page = LoadPage(index);
                try
                {
                    var geometry = GeometryOf(page);
                    int pos = 0;
                    IntPtr link;
                    while (result.Count < 5000 && Pdfium.FPDFLink_Enumerate(page, &pos, &link) != 0)
                    {
                        if (link == IntPtr.Zero) continue;
                        Pdfium.FsRectF r;
                        if (Pdfium.FPDFLink_GetAnnotRect(link, &r) == 0) continue;
                        var (target, url) = Target(Pdfium.FPDFLink_GetDest(_document, link), Pdfium.FPDFLink_GetAction(link));
                        if (target < 0 && url == null) continue;
                        result.Add(new PdfLink(geometry.ToView(Math.Min(r.Left, r.Right), Math.Min(r.Top, r.Bottom), Math.Max(r.Left, r.Right), Math.Max(r.Top, r.Bottom)), target, url));
                    }
                }
                finally
                {
                    Pdfium.FPDF_ClosePage(page);
                }
            }
            return result;
        }

        // ---- Allegati, proprietà, etichette -----------------------------------------------------------------

        public IReadOnlyList<PdfAttachment> Attachments()
        {
            var result = new List<PdfAttachment>();
            lock (Pdfium.Sync)
            {
                ObjectDisposedException.ThrowIf(_document == IntPtr.Zero, this);
                int count = Pdfium.FPDFDoc_GetAttachmentCount(_document);
                for (int i = 0; i < count; i++)
                {
                    var a = Pdfium.FPDFDoc_GetAttachment(_document, i);
                    if (a == IntPtr.Zero) continue;
                    var name = Utf16(b => Pdfium.FPDFAttachment_GetName(a, (ushort*)b, new CULong(0)), (b, n) => Pdfium.FPDFAttachment_GetName(a, (ushort*)b, n));
                    CULong size;
                    long length = Pdfium.FPDFAttachment_GetFile(a, null, new CULong(0), &size) != 0 ? (long)size.Value : -1;
                    result.Add(new PdfAttachment(i, string.IsNullOrWhiteSpace(name) ? $"allegato-{i + 1}" : name, length));
                }
            }
            return result;
        }

        /// <summary>Il contenuto di un allegato (null se non si legge).</summary>
        public byte[]? AttachmentData(int index)
        {
            lock (Pdfium.Sync)
            {
                ObjectDisposedException.ThrowIf(_document == IntPtr.Zero, this);
                var a = Pdfium.FPDFDoc_GetAttachment(_document, index);
                if (a == IntPtr.Zero) return null;
                CULong size;
                if (Pdfium.FPDFAttachment_GetFile(a, null, new CULong(0), &size) == 0) return null;
                var data = new byte[(int)size.Value];
                fixed (byte* d = data)
                    if (Pdfium.FPDFAttachment_GetFile(a, d, new CULong((nuint)data.Length), &size) == 0) return null;
                return data;
            }
        }

        public PdfProperties Properties()
        {
            lock (Pdfium.Sync)
            {
                ObjectDisposedException.ThrowIf(_document == IntPtr.Zero, this);
                string Meta(string tag) => Utf16(b => Pdfium.FPDF_GetMetaText(_document, tag, b, new CULong(0)), (b, n) => Pdfium.FPDF_GetMetaText(_document, tag, b, n)).Trim();
                int version;
                string v = Pdfium.FPDF_GetFileVersion(_document, &version) != 0 ? $"{version / 10}.{version % 10}" : "";
                return new PdfProperties(Meta("Title"), Meta("Author"), Meta("Subject"), Meta("Keywords"), Meta("Creator"), Meta("Producer"),
                    ParseDate(Meta("CreationDate")), ParseDate(Meta("ModDate")), v);
            }
        }

        /// <summary>L'etichetta della pagina ("iv", "A-3", …) se il documento ne ha, altrimenti null.</summary>
        public string? PageLabel(int index)
        {
            lock (Pdfium.Sync)
            {
                ObjectDisposedException.ThrowIf(_document == IntPtr.Zero, this);
                var label = Utf16(b => Pdfium.FPDF_GetPageLabel(_document, index, b, new CULong(0)), (b, n) => Pdfium.FPDF_GetPageLabel(_document, index, b, n));
                return string.IsNullOrEmpty(label) ? null : label;
            }
        }

        /// <summary>Data PDF "D:YYYYMMDDHHmmSS+HH'mm'" (in ora locale), null se manca o non si legge.</summary>
        public static DateTime? ParseDate(string value)
        {
            var s = value.StartsWith("D:", StringComparison.Ordinal) ? value[2..] : value;
            if (s.Length < 4 || !int.TryParse(s[..4], out int year)) return null;
            int Part(int at, int fallback) => s.Length >= at + 2 && int.TryParse(s.AsSpan(at, 2), out int x) ? x : fallback;
            try
            {
                var local = new DateTime(year, Math.Clamp(Part(4, 1), 1, 12), Math.Clamp(Part(6, 1), 1, 28 + 3), Part(8, 0), Part(10, 0), Part(12, 0));
                if (s.Length > 14 && (s[14] == '+' || s[14] == '-'))
                {
                    int sign = s[14] == '+' ? 1 : -1;
                    var offset = new TimeSpan(Part(15, 0), s.Length > 18 ? Part(18, 0) : 0, 0) * sign;
                    return new DateTimeOffset(local, offset).LocalDateTime;
                }
                if (s.Length > 14 && s[14] == 'Z') return DateTime.SpecifyKind(local, DateTimeKind.Utc).ToLocalTime();
                return local;
            }
            catch (ArgumentException)
            {
                return null;
            }
        }

        /// <summary>
        /// Le funzioni di PDFium che restituiscono testo UTF-16 con il terminatore: prima la lunghezza in byte, poi il
        /// testo.
        /// </summary>
        private static string Utf16(SizeOf size, ReadInto read)
        {
            int bytes = (int)size(null).Value;
            if (bytes <= 2) return "";
            var buffer = new byte[bytes];
            fixed (byte* b = buffer) read(b, new CULong((nuint)bytes));
            return Encoding.Unicode.GetString(buffer, 0, bytes - 2);
        }

        private delegate CULong SizeOf(void* buffer);
        private delegate CULong ReadInto(void* buffer, CULong length);

        /// <summary>
        /// Nasconde o rimostra annotazioni della pagina (indici dell'elenco /Annots) nel documento aperto: serve
        /// mentre un commento si modifica, perché lo disegna l'editor. Il file sul disco non cambia.
        /// </summary>
        public void SetAnnotationsHidden(int index, IEnumerable<(int Annotation, bool Hidden)> changes)
        {
            lock (Pdfium.Sync)
            {
                var page = LoadPage(index);
                try
                {
                    int count = Pdfium.FPDFPage_GetAnnotCount(page);
                    foreach (var (at, hidden) in changes)
                    {
                        if (at < 0 || at >= count) continue;
                        var annot = Pdfium.FPDFPage_GetAnnot(page, at);
                        if (annot == IntPtr.Zero) continue;
                        try
                        {
                            int flags = Pdfium.FPDFAnnot_GetFlags(annot);
                            int now = hidden ? flags | Pdfium.FPDF_ANNOT_FLAG_HIDDEN : flags & ~Pdfium.FPDF_ANNOT_FLAG_HIDDEN;
                            if (now != flags) Pdfium.FPDFAnnot_SetFlags(annot, now);
                        }
                        finally
                        {
                            Pdfium.FPDFPage_CloseAnnot(annot);
                        }
                    }
                }
                finally
                {
                    Pdfium.FPDF_ClosePage(page);
                }
            }
        }
    }
}
