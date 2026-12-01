using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using PdfSharp.Pdf;
using PdfSharp.Pdf.Advanced;
using PdfSharp.Pdf.IO;

namespace DockPDF.Engine
{
    /// <summary>Cosa togliere con "Togli le informazioni nascoste".</summary>
    public sealed record SanitizeOptions
    {
        /// <summary>Autore, titolo, programmi, date, metadati XMP e dati privati dei programmi.</summary>
        public bool Metadata { get; init; } = true;

        /// <summary>I file allegati al documento (anche quelli nei commenti).</summary>
        public bool Attachments { get; init; } = true;

        /// <summary>Script JavaScript e azioni che si avviano da sole o aprono programmi.</summary>
        public bool Scripts { get; init; } = true;

        /// <summary>Tutti i commenti (i link e i campi del modulo restano).</summary>
        public bool Comments { get; init; }

        /// <summary>Le miniature salvate nelle pagine e i livelli nascosti.</summary>
        public bool Thumbnails { get; init; } = true;
    }

    /// <summary>Cosa è stato tolto.</summary>
    public sealed record SanitizeReport(int Metadata, int Attachments, int Scripts, int Comments, int Other)
    {
        public int Total => Metadata + Attachments + Scripts + Comments + Other;
    }

    /// <summary>
    /// "Togli le informazioni nascoste": metadati, allegati, script, commenti e altri dati che non si vedono nelle
    /// pagine ma restano nel file.
    /// </summary>
    public static class PdfSanitize
    {
        public static (byte[] Pdf, SanitizeReport Report) Clean(byte[] bytes, SanitizeOptions options)
        {
            using var document = PdfReader.Open(new MemoryStream(bytes), PdfDocumentOpenMode.Modify);
            var catalog = document.Internals.Catalog;
            int metadata = 0, attachments = 0, scripts = 0, comments = 0, other = 0;

            if (options.Metadata)
            {
                var info = document.Info;
                foreach (var key in info.Elements.Keys.ToList())
                {
                    info.Elements.Remove(key);
                    metadata++;
                }
                if (catalog.Elements.ContainsKey("/Metadata")) { catalog.Elements.Remove("/Metadata"); metadata++; }
                if (catalog.Elements.ContainsKey("/PieceInfo")) { catalog.Elements.Remove("/PieceInfo"); metadata++; }
                foreach (var page in document.Pages)
                    foreach (var key in new[] { "/Metadata", "/PieceInfo" })
                        if (page.Elements.ContainsKey(key)) { page.Elements.Remove(key); metadata++; }
            }

            var names = R(catalog.Elements["/Names"]) as PdfDictionary;
            if (options.Attachments && names != null && names.Elements.ContainsKey("/EmbeddedFiles"))
            {
                attachments += CountNames(R(names.Elements["/EmbeddedFiles"]) as PdfDictionary);
                names.Elements.Remove("/EmbeddedFiles");
            }
            if (options.Scripts)
            {
                if (names != null && names.Elements.ContainsKey("/JavaScript"))
                {
                    scripts += Math.Max(1, CountNames(R(names.Elements["/JavaScript"]) as PdfDictionary));
                    names.Elements.Remove("/JavaScript");
                }
                if (IsActive(R(catalog.Elements["/OpenAction"]))) { catalog.Elements.Remove("/OpenAction"); scripts++; }
                if (catalog.Elements.ContainsKey("/AA")) { catalog.Elements.Remove("/AA"); scripts++; }
                foreach (var page in document.Pages)
                    if (page.Elements.ContainsKey("/AA")) { page.Elements.Remove("/AA"); scripts++; }
                if (R(catalog.Elements["/AcroForm"]) is PdfDictionary acro && acro.Elements.ContainsKey("/XFA")) { acro.Elements.Remove("/XFA"); other++; }
            }
            if (options.Thumbnails)
            {
                foreach (var page in document.Pages)
                    if (page.Elements.ContainsKey("/Thumb")) { page.Elements.Remove("/Thumb"); other++; }
            }

            foreach (var page in document.Pages)
            {
                if (R(page.Elements["/Annots"]) is not PdfArray annots) continue;
                for (int i = annots.Elements.Count - 1; i >= 0; i--)
                {
                    if (R(annots.Elements[i]) is not PdfDictionary annot) continue;
                    string subtype = R(annot.Elements["/Subtype"]) is PdfName n ? n.Value : "";
                    bool remove = (options.Attachments && subtype == "/FileAttachment")
                                  || (options.Comments && subtype is not ("/Link" or "/Widget"));
                    if (remove)
                    {
                        annots.Elements.RemoveAt(i);
                        if (subtype == "/FileAttachment") attachments++;
                        else if (subtype != "/Popup") comments++;
                        continue;
                    }
                    if (options.Scripts)
                    {
                        if (annot.Elements.ContainsKey("/AA")) { annot.Elements.Remove("/AA"); scripts++; }
                        if (IsActive(R(annot.Elements["/A"]))) { annot.Elements.Remove("/A"); scripts++; }
                        // i campi (genitori) possono avere le loro azioni
                        if (R(annot.Elements["/Parent"]) is PdfDictionary parent && parent.Elements.ContainsKey("/AA")) { parent.Elements.Remove("/AA"); scripts++; }
                    }
                }
                if (annots.Elements.Count == 0) page.Elements.Remove("/Annots");
            }

            using var output = new MemoryStream();
            document.Save(output, false);
            return (output.ToArray(), new SanitizeReport(metadata, attachments, scripts, comments, other));
        }

        /// <summary>Un'azione che fa qualcosa da sola: script, avvio di programmi, invio di dati, importazione.</summary>
        private static bool IsActive(PdfItem? action) =>
            action is PdfDictionary d && R(d.Elements["/S"]) is PdfName s && s.Value is "/JavaScript" or "/Launch" or "/SubmitForm" or "/ImportData" or "/Rendition";

        private static int CountNames(PdfDictionary? tree)
        {
            if (tree == null) return 0;
            int n = R(tree.Elements["/Names"]) is PdfArray names ? names.Elements.Count / 2 : 0;
            if (R(tree.Elements["/Kids"]) is PdfArray kids)
                foreach (var kid in kids.Elements) n += CountNames(R(kid) as PdfDictionary);
            return n;
        }

        private static PdfItem? R(PdfItem? item) => item is PdfReference r ? r.Value : item;
    }

    public sealed unsafe partial class PdfFile
    {
        /// <summary>I permessi del documento (bit del PDF: 4 stampa, 8 modifica, 16 copia, 32 commenti, 256 moduli, 1024 pagine).</summary>
        public uint Permissions
        {
            get
            {
                lock (Pdfium.Sync)
                {
                    ObjectDisposedException.ThrowIf(_document == IntPtr.Zero, this);
                    return Pdfium.FPDF_GetDocPermissions(_document);
                }
            }
        }

        /// <summary>
        /// Allegati aggiunti (nome e contenuto) e tolti (indici di <see cref="Attachments"/>). Restituisce il PDF
        /// nuovo, in memoria.
        /// </summary>
        public byte[] ChangeAttachments(IEnumerable<(string Name, byte[] Data)> add, IEnumerable<int> remove)
        {
            lock (Pdfium.Sync)
            {
                ObjectDisposedException.ThrowIf(_document == IntPtr.Zero, this);
                foreach (int index in remove.Distinct().OrderByDescending(i => i))
                    if (Pdfium.FPDFDoc_DeleteAttachment(_document, index) == 0) throw new IOException($"Allegato {index + 1} non tolto");
                var taken = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                int count = Pdfium.FPDFDoc_GetAttachmentCount(_document);
                foreach (var (name, data) in add)
                {
                    // un nome già usato si cambia: "nota.txt" → "nota (2).txt"
                    string unique = name;
                    var existing = Attachments().Select(a => a.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
                    for (int n = 2; existing.Contains(unique) || taken.Contains(unique); n++)
                        unique = $"{Path.GetFileNameWithoutExtension(name)} ({n}){Path.GetExtension(name)}";
                    taken.Add(unique);
                    IntPtr attachment;
                    fixed (char* p = unique + "\0") attachment = Pdfium.FPDFDoc_AddAttachment(_document, (ushort*)p);
                    if (attachment == IntPtr.Zero) throw new IOException($"Allegato non aggiunto: {name}");
                    fixed (byte* d = data)
                        if (Pdfium.FPDFAttachment_SetFile(attachment, _document, d, new System.Runtime.InteropServices.CULong((uint)data.Length)) == 0)
                            throw new IOException($"Allegato non aggiunto: {name}");
                    count++;
                }
                using var output = new MemoryStream();
                if (!Pdfium.SaveAsCopy(_document, output, Pdfium.FPDF_NO_INCREMENTAL)) throw new IOException($"Salvataggio non riuscito: {Name}");
                return output.ToArray();
            }
        }
    }
}
