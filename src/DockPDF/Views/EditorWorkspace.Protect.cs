using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using DockPDF.Engine;
using static DockPDF.Text;

namespace DockPDF.Views
{
    /// <summary>
    /// Proteggere il documento: oscurare (il contenuto sotto si toglie davvero), togliere le informazioni nascoste,
    /// aggiungere e togliere allegati.
    /// </summary>
    public sealed partial class EditorWorkspace
    {
        /// <summary>Quante zone da oscurare ci sono (si applicano al salvataggio o con "Applica").</summary>
        public int PendingRedactions => _items.Count(i => i is RedactionItem);

        /// <summary>
        /// Segna da oscurare il testo cercato e/o le informazioni personali scelte, in tutte le pagine. Restituisce
        /// quante volte li ha trovati.
        /// </summary>
        public async Task<int> MarkRedactionsAsync(string? text, bool matchCase, bool wholeWords, IReadOnlyCollection<RedactPattern> patterns)
        {
            CommitInlineEditor();
            if (_file == null || (string.IsNullOrWhiteSpace(text) && patterns.Count == 0)) return 0;
            var file = _file.File;
            int count = _file.PageCount;
            var found = await Task.Run(() => Enumerable.Range(0, count).SelectMany(p =>
            {
                try { return PdfRedaction.Find(file, p, text, matchCase, wholeWords, patterns).Select(f => (Page: p, f.Boxes)); }
                catch (Exception) { return Enumerable.Empty<(int, IReadOnlyList<PageRect>)>(); }
            }).ToList());
            if (_file?.File != file) return 0;
            var added = new List<RedactionItem>();
            foreach (var (page, boxes) in found)
                foreach (var box in boxes)
                {
                    // un po' più grande delle lettere, così non restano pezzi
                    var r = new PageRect(box.X - 1, box.Y - 1, box.Width + 2, box.Height + 2);
                    if (!_items.OfType<RedactionItem>().Concat(added).Any(x => x.Page == page && Math.Abs(x.Box.X - r.X) < 0.5 && Math.Abs(x.Box.Y - r.Y) < 0.5))
                        added.Add(new RedactionItem(page, r));
                }
            if (added.Count > 0)
            {
                PushUndo();
                _items.AddRange(added);
                SelectedIndex = null;
                foreach (var p in added.Select(a => a.Page).Distinct()) InvalidatePage(p);
                UpdateState();
            }
            return found.Count;
        }

        public async Task AskRedactSearchAsync()
        {
            if (_file == null) return;
            await new RedactSearchWindow(this).ShowDialog(Main);
        }

        /// <summary>Applica subito gli oscuramenti alla copia di lavoro (si può annullare finché non si salva).</summary>
        public async Task<bool> ApplyRedactionsAsync()
        {
            if (PendingRedactions == 0)
            {
                Main.ShowToast(T("redact.none"));
                return false;
            }
            int n = PendingRedactions;
            // BakeAsync applica tutte le modifiche in sospeso: anche gli oscuramenti
            bool ok = await BakeAsync(T("redact.applying"), bytes => bytes);
            if (ok) Main.ShowToast(F("redact.applied", n));
            return ok;
        }

        public async Task AskSanitizeAsync()
        {
            if (_file == null) return;
            var options = await new SanitizeWindow().ShowDialog<SanitizeOptions?>(Main);
            if (options != null) await SanitizeAsync(options);
        }

        public async Task<SanitizeReport?> SanitizeAsync(SanitizeOptions options)
        {
            SanitizeReport? report = null;
            bool ok = await BakeAsync(T("sanitize.applying"), bytes =>
            {
                var (pdf, r) = PdfSanitize.Clean(bytes, options);
                report = r;
                return pdf;
            });
            if (ok && report != null) Main.ShowToast(report.Total > 0 ? F("sanitize.done", report.Total) : T("sanitize.nothing"));
            return ok ? report : null;
        }

        // ---- Allegati -----------------------------------------------------------------------------------

        public async Task<bool> AddAttachmentsAsync(IReadOnlyList<string>? files = null)
        {
            if (_file == null) return false;
            files ??= await Pick.Files(this, T("attachments.addTitle"), true);
            if (files.Count == 0) return false;
            var data = files.Select(f => (Path.GetFileName(f), File.ReadAllBytes(f))).ToList();
            var name = _file.Name;
            bool ok = await BakeAsync(T("attachments.adding"), bytes =>
            {
                using var pdf = PdfFile.Open(bytes, name);
                return pdf.ChangeAttachments(data, Array.Empty<int>());
            });
            if (ok) Main.ShowToast(F("attachments.added", files.Count));
            return ok;
        }

        public async Task<bool> RemoveAttachmentAsync(int index)
        {
            if (_file == null) return false;
            var name = _file.Name;
            bool ok = await BakeAsync(T("attachments.removing"), bytes =>
            {
                using var pdf = PdfFile.Open(bytes, name);
                return pdf.ChangeAttachments(Array.Empty<(string, byte[])>(), new[] { index });
            });
            if (ok) Main.ShowToast(T("attachments.removed"));
            return ok;
        }
    }
}
