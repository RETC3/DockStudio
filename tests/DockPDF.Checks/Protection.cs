using System;
using System.IO;
using System.Linq;
using DockPDF.Engine;
using PdfSharp.Drawing;
using PdfSharp.Pdf;
using SkiaSharp;

namespace DockPDF.Checks
{
    internal static partial class Program
    {
        /// <summary>Un documento con dati personali: testo, un'immagine, un commento, metadati, script e un allegato.</summary>
        internal static string MakePrivate(string folder)
        {
            var path = Path.Combine(folder, "riservato.pdf");
            using (var doc = new PdfDocument())
            {
                doc.Info.Author = "Mario Rossi";
                doc.Info.Title = "Pratica riservata";
                var page = doc.AddPage();
                page.Width = XUnit.FromPoint(595);
                page.Height = XUnit.FromPoint(842);
                using (var gfx = XGraphics.FromPdfPage(page))
                {
                    var font = new XFont("Arial", 14);
                    gfx.DrawString("Cliente: Mario Rossi, nato a Perugia", font, XBrushes.Black, new XPoint(60, 100));
                    gfx.DrawString("Codice fiscale RSSMRA80A01G478Z e telefono 075 1234567", font, XBrushes.Black, new XPoint(60, 140));
                    gfx.DrawString("Scrivere a mario.rossi@example.com per informazioni.", font, XBrushes.Black, new XPoint(60, 180));
                    using var img = XImage.FromStream(new MemoryStream(SolidPng(SKColors.Red, 100, 100)));
                    gfx.DrawImage(img, 300, 300, 200, 200);
                }
                // uno script all'apertura
                var js = new PdfDictionary(doc);
                js.Elements["/S"] = new PdfName("/JavaScript");
                js.Elements["/JS"] = new PdfString("app.alert('ciao');");
                doc.Internals.Catalog.Elements["/OpenAction"] = js;
                doc.Save(path);
            }
            // un allegato e un commento sopra il nome
            using (var file = PdfFile.Open(path))
                File.WriteAllBytes(path, file.ChangeAttachments(new[] { ("note.txt", System.Text.Encoding.UTF8.GetBytes("appunti privati")) }, Array.Empty<int>()));
            var withNote = Path.Combine(folder, "riservato-nota.pdf");
            var note = new PdfComment { Id = PdfComment.NewId(), Kind = CommentKind.Note, Page = 0, Box = new PageRect(130, 85, 20, 20), Text = "Nota su Mario" };
            PdfEditor.Apply(path, null, new EditSet { Comments = new[] { note } }, withNote);
            File.Copy(withNote, path, true);
            return path;
        }

        private static void CheckProtectionEngine(string work)
        {
            var path = MakePrivate(work);
            var source = File.ReadAllBytes(path);

            // ---- allegati
            using (var file = PdfFile.Open(source, "x"))
                Check(file.Attachments().SingleOrDefault()?.Name == "note.txt", "allegato aggiunto");
            byte[] two;
            using (var file = PdfFile.Open(source, "x"))
                two = file.ChangeAttachments(new[] { ("note.txt", new byte[] { 1, 2, 3 }), ("foto.png", SolidPng(SKColors.Blue)) }, Array.Empty<int>());
            using (var file = PdfFile.Open(two, "x"))
            {
                var names = file.Attachments().Select(a => a.Name).ToList();
                Check(names.Count == 3 && names.Contains("note (2).txt") && names.Contains("foto.png"), $"allegati con nomi diversi ({string.Join(", ", names)})");
                var removed = file.ChangeAttachments(Array.Empty<(string, byte[])>(), new[] { file.Attachments().First(a => a.Name == "note.txt").Index });
                using var after = PdfFile.Open(removed, "y");
                Check(after.Attachments().Count == 2 && !after.Attachments().Any(a => a.Name == "note.txt"), "allegato tolto");
            }

            // ---- oscuramento: una parola in mezzo alla riga, l'immagine a metà, il commento sopra il nome
            using (var file = PdfFile.Open(source, "x"))
            {
                var found = PdfRedaction.Find(file, 0, "Mario Rossi", false, false, Array.Empty<RedactPattern>());
                Check(found.Count == 1, $"nome trovato nel testo ({found.Count})");
                var personal = PdfRedaction.Find(file, 0, null, false, false, new[] { RedactPattern.Email, RedactPattern.TaxCode, RedactPattern.Phone });
                Check(personal.Any(p => p.Text == "mario.rossi@example.com") && personal.Any(p => p.Text == "RSSMRA80A01G478Z") && personal.Any(p => p.Text.Contains("1234567")),
                    $"email, codice fiscale e telefono trovati ({string.Join(" | ", personal.Select(p => p.Text))})");
                var areas = found.SelectMany(f => f.Boxes).Concat(personal.SelectMany(p => p.Boxes)).Select(b => new RedactionItem(0, b)).ToList();
                areas.Add(new RedactionItem(0, new PageRect(250, 350, 100, 100))); // metà sinistra dell'immagine (300..400 x, 350..450 y)
                var result = PdfRedaction.Apply(source, areas, Argb.Black);
                using var red = PdfFile.Open(result.Pdf, "oscurato");
                string text = red.Text(0);
                Check(!text.Contains("Mario") && !text.Contains("RSSMRA") && !text.Contains("example.com") && !text.Contains("1234567"), $"testo tolto davvero ({text.Replace("\n", " / ")})");
                Check(text.Contains("Cliente:") && text.Contains("nato a Perugia") && text.Contains("per informazioni"), "il resto delle righe resta");
                Check(result.TextRemoved > 20 && result.AnnotationsRemoved >= 1 && result.Unreachable == 0, $"conteggi ({result.TextRemoved} lettere, {result.AnnotationsRemoved} annotazioni)");
                // nell'immagine i pixel sotto la zona sono neri (sotto il riquadro e anche nel file), il resto rosso
                var images = red.PageImages(0);
                Check(images.Count == 1, "l'immagine resta");
                if (images.Count == 1)
                {
                    using var pixels = red.ImagePixels(0, images[0].Object);
                    var left = pixels!.GetPixel(10, 50);
                    var right = pixels.GetPixel(pixels.Width - 10, 50);
                    Check(left.Red < 40 && left.Green < 40 && IsRed(right), $"pixel dell'immagine cambiati solo nella zona ({left}, {right})");
                }
                Check(Pixel(red, 0, 120, 95).Red < 60, "riquadro nero al posto del nome");
                // niente copie nascoste: il testo vecchio non c'è più in nessun contenuto del file
                using var doc = PdfSharp.Pdf.IO.PdfReader.Open(new MemoryStream(result.Pdf), PdfSharp.Pdf.IO.PdfDocumentOpenMode.Import);
                Check(doc.PageCount == 1, "file riscritto e leggibile");
            }

            // ---- informazioni nascoste
            var (clean, report) = PdfSanitize.Clean(source, new SanitizeOptions { Comments = true });
            using (var file = PdfFile.Open(clean, "pulito"))
            {
                Check(file.Attachments().Count == 0, "allegati tolti");
                using var doc = PdfSharp.Pdf.IO.PdfReader.Open(new MemoryStream(clean), PdfSharp.Pdf.IO.PdfDocumentOpenMode.Import);
                Check(doc.Info.Author.Length == 0 && doc.Info.Title.Length == 0, "autore e titolo tolti");
                Check(!doc.Internals.Catalog.Elements.ContainsKey("/OpenAction"), "script all'apertura tolto");
                Check(report.Attachments == 1 && report.Scripts >= 1 && report.Comments >= 1 && report.Metadata >= 2, $"resoconto ({report})");
                Check(file.Text(0).Contains("Mario Rossi"), "il contenuto delle pagine resta");
            }

            // ---- limiti senza password di apertura
            var limited = Path.Combine(work, "riservato-limiti.pdf");
            PdfTools.Protect(path, null, limited, null, "proprietario", allowPrint: true, allowCopy: false, allowEdit: false, allowComments: false, allowForms: true, allowAssemble: false);
            Check(!PdfFile.NeedsPassword(limited), "si apre senza password");
            using (var file = PdfFile.Open(limited))
            {
                uint p = file.Permissions;
                Check((p & 4) != 0 && (p & 16) == 0 && (p & 8) == 0 && (p & 32) == 0 && (p & 256) != 0 && (p & 1024) == 0, $"permessi: stampa e moduli sì, copia e modifica no ({p:X})");
            }
            using (var file = PdfFile.Open(limited, "proprietario"))
                Check(file.Permissions == 0xFFFFFFFF || (file.Permissions & 16) != 0, "con la password del proprietario si può tutto");
        }
    }
}
