using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;

namespace DockPDF.Engine
{
    public sealed unsafe partial class PdfFile
    {
        private const string ArtifactMark = "Artifact";
        private const string KindParam = "DockPDF";
        private const string SpecParam = "DockPDFSpec";

        /// <summary>Il PDF com'è ora (senza protezione), in memoria.</summary>
        public byte[] SaveToBytes()
        {
            lock (Pdfium.Sync)
            {
                ObjectDisposedException.ThrowIf(_document == IntPtr.Zero, this);
                using var output = new System.IO.MemoryStream();
                if (!Pdfium.SaveAsCopy(_document, output, Pdfium.FPDF_NO_INCREMENTAL))
                    throw new System.IO.IOException($"Salvataggio non riuscito: {Name}");
                return output.ToArray();
            }
        }

        /// <summary>
        /// Le aggiunte già nel documento (intestazione, filigrana, sfondo), con le impostazioni salvate da
        /// DockPDF quando ci sono (null per quelle fatte da altri programmi).
        /// </summary>
        public IReadOnlyDictionary<MarkKind, string?> Marks()
        {
            var found = new Dictionary<MarkKind, string?>();
            lock (Pdfium.Sync)
            {
                ObjectDisposedException.ThrowIf(_document == IntPtr.Zero, this);
                for (int p = 0; p < PageCount; p++)
                {
                    var page = LoadPage(p);
                    try
                    {
                        int count = Pdfium.FPDFPage_CountObjects(page);
                        for (int i = 0; i < count; i++)
                        {
                            var obj = Pdfium.FPDFPage_GetObject(page, i);
                            if (obj == IntPtr.Zero || MarkOf(obj, out var spec) is not { } kind) continue;
                            if (!found.TryGetValue(kind, out var existing) || existing == null) found[kind] = spec;
                        }
                    }
                    finally
                    {
                        Pdfium.FPDF_ClosePage(page);
                    }
                    if (found.Count == 3 && found.Values.All(v => v != null)) break;
                }
            }
            return found;
        }

        /// <summary>Toglie le aggiunte del tipo indicato; restituisce quante ne ha tolte.</summary>
        internal int RemoveMarks(MarkKind kind)
        {
            int removed = 0;
            lock (Pdfium.Sync)
            {
                ObjectDisposedException.ThrowIf(_document == IntPtr.Zero, this);
                for (int p = 0; p < PageCount; p++)
                {
                    var page = LoadPage(p);
                    try
                    {
                        var targets = new List<IntPtr>();
                        int count = Pdfium.FPDFPage_CountObjects(page);
                        for (int i = 0; i < count; i++)
                        {
                            var obj = Pdfium.FPDFPage_GetObject(page, i);
                            if (obj != IntPtr.Zero && MarkOf(obj, out _) == kind) targets.Add(obj);
                        }
                        if (targets.Count == 0) continue;
                        foreach (var obj in targets)
                            if (Pdfium.FPDFPage_RemoveObject(page, obj) != 0)
                            {
                                Pdfium.FPDFPageObj_Destroy(obj);
                                removed++;
                            }
                        if (Pdfium.FPDFPage_GenerateContent(page) == 0) throw new System.IO.IOException($"Pagina {p + 1} non riscritta");
                    }
                    finally
                    {
                        Pdfium.FPDF_ClosePage(page);
                    }
                }
            }
            return removed;
        }

        /// <summary>
        /// Incolla le pagine di <paramref name="overlay"/> (una per pagina indicata) come gruppi marcati "Artifact",
        /// sopra il contenuto o, per sfondi e filigrane dietro, sotto.
        /// </summary>
        internal void InsertMarks(MarkSpec spec, byte[] overlay, IReadOnlyList<int> pages)
        {
            bool behind = spec is BackgroundSpec || spec is WatermarkSpec { Behind: true };
            string subtype = spec.Kind switch
            {
                MarkKind.HeaderFooter => "Header",
                MarkKind.Watermark => "Watermark",
                _ => "Background",
            };
            string json = PdfMarks.Serialize(spec);
            lock (Pdfium.Sync)
            {
                ObjectDisposedException.ThrowIf(_document == IntPtr.Zero, this);
                IntPtr data = Marshal.AllocHGlobal(overlay.Length);
                IntPtr overlayDoc = IntPtr.Zero;
                try
                {
                    Marshal.Copy(overlay, 0, data, overlay.Length);
                    overlayDoc = Pdfium.FPDF_LoadMemDocument64((void*)data, (nuint)overlay.Length, null);
                    if (overlayDoc == IntPtr.Zero) throw new System.IO.IOException("Aggiunta non leggibile");
                    for (int k = 0; k < pages.Count; k++)
                    {
                        var page = LoadPage(pages[k]);
                        try
                        {
                            var geometry = GeometryOf(page);
                            var xobject = Pdfium.FPDF_NewXObjectFromPage(_document, overlayDoc, k);
                            if (xobject == IntPtr.Zero) throw new System.IO.IOException("Aggiunta non applicata");
                            try
                            {
                                var form = Pdfium.FPDF_NewFormObjectFromXObject(xobject);
                                if (form == IntPtr.Zero) throw new System.IO.IOException("Aggiunta non applicata");
                                Pdfium.FPDFPageObj_Transform(form, 1, 0, 0, 1, geometry.Left, geometry.Bottom);
                                var mark = Pdfium.FPDFPageObj_AddMark(form, ArtifactMark);
                                if (mark != IntPtr.Zero)
                                {
                                    Pdfium.FPDFPageObjMark_SetStringParam(_document, form, mark, "Type", "Pagination");
                                    Pdfium.FPDFPageObjMark_SetStringParam(_document, form, mark, "Subtype", subtype);
                                    Pdfium.FPDFPageObjMark_SetStringParam(_document, form, mark, KindParam, spec.Kind.ToString());
                                    // le impostazioni (per "Aggiorna") bastano sulla prima pagina
                                    if (k == 0 && json.Length > 0) Pdfium.FPDFPageObjMark_SetStringParam(_document, form, mark, SpecParam, json);
                                }
                                if (behind) Pdfium.FPDFPage_InsertObjectAtIndex(page, form, 0);
                                else Pdfium.FPDFPage_InsertObject(page, form);
                            }
                            finally
                            {
                                Pdfium.FPDF_CloseXObject(xobject);
                            }
                            if (Pdfium.FPDFPage_GenerateContent(page) == 0) throw new System.IO.IOException($"Pagina {pages[k] + 1} non riscritta");
                        }
                        finally
                        {
                            Pdfium.FPDF_ClosePage(page);
                        }
                    }
                }
                finally
                {
                    if (overlayDoc != IntPtr.Zero) Pdfium.FPDF_CloseDocument(overlayDoc);
                    Marshal.FreeHGlobal(data);
                }
            }
        }

        /// <summary>Che aggiunta è l'oggetto (null se non lo è) e le impostazioni salvate, se ci sono.</summary>
        private static MarkKind? MarkOf(IntPtr obj, out string? spec)
        {
            spec = null;
            int marks = Pdfium.FPDFPageObj_CountMarks(obj);
            for (int m = 0; m < marks; m++)
            {
                var mark = Pdfium.FPDFPageObj_GetMark(obj, new CULong((uint)m));
                if (mark == IntPtr.Zero || MarkName(mark) != ArtifactMark) continue;
                var ours = MarkParam(mark, KindParam);
                if (ours != null && Enum.TryParse<MarkKind>(ours, out var kind))
                {
                    spec = MarkParam(mark, SpecParam);
                    return kind;
                }
                // altri programmi: /Subtype dell'Artifact
                switch (MarkParam(mark, "Subtype"))
                {
                    case "Header":
                    case "Footer":
                        return MarkKind.HeaderFooter;
                    case "Watermark":
                        return MarkKind.Watermark;
                    case "Background":
                        return MarkKind.Background;
                }
            }
            return null;
        }

        private static string? MarkName(IntPtr mark)
        {
            CULong length;
            if (Pdfium.FPDFPageObjMark_GetName(mark, null, new CULong(0), &length) == 0 || length.Value < 2) return null;
            var buffer = new ushort[(int)length.Value / 2];
            fixed (ushort* p = buffer)
                if (Pdfium.FPDFPageObjMark_GetName(mark, p, length, &length) == 0) return null;
            return new string(buffer.Select(c => (char)c).ToArray()).TrimEnd('\0');
        }

        private static string? MarkParam(IntPtr mark, string key)
        {
            CULong length;
            if (Pdfium.FPDFPageObjMark_GetParamStringValue(mark, key, null, new CULong(0), &length) == 0 || length.Value < 2) return null;
            var buffer = new ushort[(int)length.Value / 2];
            fixed (ushort* p = buffer)
                if (Pdfium.FPDFPageObjMark_GetParamStringValue(mark, key, p, length, &length) == 0) return null;
            return new string(buffer.Select(c => (char)c).ToArray()).TrimEnd('\0');
        }

        /// <summary>Ritaglia le pagine togliendo i margini indicati (in punti, come si vede la pagina).</summary>
        internal void Crop(IReadOnlyCollection<int> pages, double left, double top, double right, double bottom)
        {
            lock (Pdfium.Sync)
            {
                ObjectDisposedException.ThrowIf(_document == IntPtr.Zero, this);
                foreach (var index in pages)
                {
                    if (index < 0 || index >= PageCount) continue;
                    var page = LoadPage(index);
                    try
                    {
                        var g = GeometryOf(page);
                        // almeno mezzo pollice per lato
                        double x1 = Math.Clamp(left, 0, Math.Max(0, g.ViewWidth - 36)), y1 = Math.Clamp(top, 0, Math.Max(0, g.ViewHeight - 36));
                        double x2 = Math.Max(x1 + 36, g.ViewWidth - Math.Max(0, right)), y2 = Math.Max(y1 + 36, g.ViewHeight - Math.Max(0, bottom));
                        var a = g.FromView(x1, y1);
                        var b = g.FromView(x2, y2);
                        Pdfium.FPDFPage_SetCropBox(page, (float)Math.Min(a.X, b.X), (float)Math.Min(a.Y, b.Y), (float)Math.Max(a.X, b.X), (float)Math.Max(a.Y, b.Y));
                    }
                    finally
                    {
                        Pdfium.FPDF_ClosePage(page);
                    }
                }
            }
        }
    }
}
