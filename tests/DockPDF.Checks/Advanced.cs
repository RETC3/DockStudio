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
        private static byte[] SolidPng(SKColor color, int w = 64, int h = 48)
        {
            using var bmp = new SKBitmap(w, h);
            using (var c = new SKCanvas(bmp)) c.Clear(color);
            return bmp.Encode(SKEncodedImageFormat.Png, 100).ToArray();
        }

        /// <summary>Due pagine con un'immagine rossa (la seconda girata di 90°) e un indirizzo web scritto nel testo.</summary>
        internal static string MakeWithImage(string folder)
        {
            var path = Path.Combine(folder, "con-immagine.pdf");
            using var doc = new PdfDocument();
            var png = SolidPng(SKColors.Red);
            foreach (int rotation in new[] { 0, 90 })
            {
                var page = doc.AddPage();
                page.Width = XUnit.FromPoint(595);
                page.Height = XUnit.FromPoint(842);
                using (var gfx = XGraphics.FromPdfPage(page))
                {
                    using var img = XImage.FromStream(new MemoryStream(png));
                    gfx.DrawImage(img, 100, 100, 200, 150);
                    gfx.DrawString("Titolo da spostare", new XFont("Arial", 20), XBrushes.Black, new XPoint(60, 400));
                    gfx.DrawString("Visita www.getdockstudio.it per sapere di più.", new XFont("Arial", 14), XBrushes.Black, new XPoint(60, 450));
                }
                page.Elements.SetInteger("/Rotate", rotation);
            }
            doc.Save(path);
            return path;
        }

        private static SKColor Pixel(PdfFile file, int page, double x, double y)
        {
            var g = file.Geometry(page);
            using var bmp = file.Render(page, (int)Math.Round(g.ViewWidth));
            return bmp.GetPixel((int)Math.Clamp(x, 0, bmp.Width - 1), (int)Math.Clamp(y, 0, bmp.Height - 1));
        }

        private static bool IsRed(SKColor c) => c.Red > 200 && c.Green < 70 && c.Blue < 70;
        private static bool IsBlue(SKColor c) => c.Blue > 200 && c.Red < 70 && c.Green < 70;
        private static bool IsWhite(SKColor c) => c.Red > 245 && c.Green > 245 && c.Blue > 245;

        private static void CheckAdvancedEngine(string work)
        {
            var path = MakeWithImage(work);

            // ---- immagini già nella pagina
            using (var file = PdfFile.Open(path))
            {
                for (int p = 0; p < 2; p++)
                {
                    var images = file.PageImages(p);
                    Check(images.Count == 1, $"pagina {p + 1}: un'immagine trovata ({images.Count})");
                    if (images.Count == 0) continue;
                    var box = images[0].Box;
                    // sulla pagina girata il riquadro come si vede è girato anche lui
                    double w = p == 0 ? 200 : 150, h = p == 0 ? 150 : 200;
                    Check(Math.Abs(box.Width - w) < 1 && Math.Abs(box.Height - h) < 1 && images[0].PixelWidth == 64,
                        $"pagina {p + 1}: riquadro e pixel dell'immagine ({box}, {images[0].PixelWidth}×{images[0].PixelHeight})");
                    using var pixels = file.ImagePixels(p, images[0].Object);
                    Check(pixels is { Width: 64, Height: 48 } && IsRed(pixels.GetPixel(10, 10)), $"pagina {p + 1}: pixel dell'immagine letti");
                }
            }

            string Run(string name, Action<EditSet, PdfFile> fill)
            {
                using var file = PdfFile.Open(path);
                var edits = new EditSet();
                fill(edits, file);
                var output = Path.Combine(work, name);
                PdfEditor.Apply(path, null, edits, output);
                return output;
            }

            var moved = Run("immagine-spostata.pdf", (e, f) =>
            {
                for (int p = 0; p < 2; p++)
                {
                    var img = f.PageImages(p)[0];
                    e.Items.Add(new ImageChange(p, img, new PageRect(300, 500, 100, 75)));
                }
            });
            using (var file = PdfFile.Open(moved))
                for (int p = 0; p < 2; p++)
                {
                    Check(IsRed(Pixel(file, p, 350, 537)) && IsWhite(Pixel(file, p, 200, 175)), $"pagina {p + 1}: immagine spostata e rimpicciolita");
                    var now = file.PageImages(p);
                    Check(now.Count == 1 && Math.Abs(now[0].Box.X - 300) < 1 && Math.Abs(now[0].Box.Width - 100) < 1, $"pagina {p + 1}: nuovo riquadro ({(now.Count > 0 ? now[0].Box : default)})");
                }

            var replaced = Run("immagine-sostituita.pdf", (e, f) =>
            {
                for (int p = 0; p < 2; p++)
                {
                    var img = f.PageImages(p)[0];
                    e.Items.Add(new ImageChange(p, img, img.Box, Replacement: SolidPng(SKColors.Blue, 40, 40)));
                }
            });
            using (var file = PdfFile.Open(replaced))
            using (var original = PdfFile.Open(path))
                for (int p = 0; p < 2; p++)
                {
                    // un quadrato dentro un riquadro rettangolare: centrato, con i lati lunghi liberi
                    var b = original.PageImages(p)[0].Box;
                    double cx = b.X + b.Width / 2, cy = b.Y + b.Height / 2;
                    var edge = b.Width > b.Height ? Pixel(file, p, b.X + 10, cy) : Pixel(file, p, cx, b.Y + 10);
                    Check(IsBlue(Pixel(file, p, cx, cy)) && IsWhite(edge), $"pagina {p + 1}: immagine sostituita, senza deformarla");
                }

            var deleted = Run("immagine-tolta.pdf", (e, f) =>
            {
                for (int p = 0; p < 2; p++)
                {
                    var img = f.PageImages(p)[0];
                    e.Items.Add(new ImageChange(p, img, img.Box, Deleted: true));
                }
            });
            using (var file = PdfFile.Open(deleted))
            using (var original = PdfFile.Open(path))
                for (int p = 0; p < 2; p++)
                {
                    var b = original.PageImages(p)[0].Box;
                    Check(IsWhite(Pixel(file, p, b.X + b.Width / 2, b.Y + b.Height / 2)) && file.PageImages(p).Count == 0 && file.Text(p).Contains("Titolo"), $"pagina {p + 1}: immagine tolta, il testo resta");
                }

            // ---- testo esistente spostato
            var shifted = Run("testo-spostato.pdf", (e, f) =>
            {
                var block = f.TextBlocks(0).First(b => b.Text.StartsWith("Titolo"));
                e.Items.Add(new TextReplacement(0, block, block.Text) { Dx = 100, Dy = 200 });
            });
            using (var file = PdfFile.Open(shifted))
            {
                var found = file.Find("Titolo da spostare").Where(m => m.Page == 0).ToList();
                var box = found.Count == 1 ? found[0].Boxes[0] : default;
                Check(found.Count == 1 && Math.Abs(box.X - 160) < 3 && box.Y > 560 && box.Y < 600, $"testo spostato ({box})");
            }

            // ---- link
            var readable = MakeReadable(work);
            using (var file = PdfFile.Open(readable))
            {
                var links = PdfLinks.Read(readable, null, file);
                Check(links.Count == 2 && links.Count(l => l.Url == "https://getdockstudio.it") == 1 && links.Count(l => l.TargetPage == 3) == 1,
                    $"link letti con le destinazioni ({string.Join("; ", links.Select(l => l.Url ?? "p" + l.TargetPage))})");
                var edits = new EditSet { OriginalLinks = links };
                var web = links.First(l => l.Url != null);
                var inner = links.First(l => l.Url == null);
                edits.Links = new[]
                {
                    inner with { Box = inner.Box with { Y = inner.Box.Y + 100 }, TargetPage = 2 },
                    new EditableLink(EditableLink.NewId(), 1, new PageRect(60, 60, 150, 20), "https://example.com/nuovo", -1),
                };
                // anche i commenti cambiano l'elenco delle annotazioni: i link devono restare giusti
                edits.Comments = SampleComments(0).Take(2).ToList();
                var output = Path.Combine(work, "link-modificati.pdf");
                PdfEditor.Apply(readable, null, edits, output);
                using var saved = PdfFile.Open(output);
                var again = PdfLinks.Read(output, null, saved);
                Check(again.Count == 2, $"2 link dopo le modifiche ({again.Count})");
                Check(again.Any(l => l.Page == 0 && l.TargetPage == 2 && Math.Abs(l.Box.Y - (inner.Box.Y + 100)) < 0.6), "link interno spostato e verso un'altra pagina");
                Check(again.Any(l => l.Page == 1 && l.Url == "https://example.com/nuovo"), "link nuovo verso un indirizzo");
                Check(!again.Any(l => l.Url == "https://getdockstudio.it"), "link tolto");
                Check(PdfComments.Read(output, null, saved).Count == 2, "i commenti restano accanto ai link");
            }
            using (var file = PdfFile.Open(path))
            {
                var urls = PdfLinks.FindUrls(file, 0);
                Check(urls.Count == 1 && urls[0].Url == "https://www.getdockstudio.it" && urls[0].Boxes.Count > 0 && urls[0].Boxes[0].Y > 430,
                    $"indirizzo web trovato nel testo ({string.Join(", ", urls.Select(u => u.Url))})");
            }

            // ---- intestazione, filigrana, sfondo, ritaglio
            var sample = MakeRotated(work);
            var bytes = File.ReadAllBytes(sample);
            var header = new HeaderFooterSpec { HeaderLeft = "Riservato", FooterCenter = "Pagina {n} di {N}", Size = 12 };
            bytes = PdfMarks.Add(bytes, header);
            using (var file = PdfFile.Open(bytes, "marcato"))
            {
                Check(file.Text(0).Contains("Pagina 1 di 4") && file.Text(3).Contains("Pagina 4 di 4") && file.Text(1).Contains("Riservato"), "intestazione e piè di pagina con i numeri");
                var marks = file.Marks();
                Check(marks.ContainsKey(MarkKind.HeaderFooter) && PdfMarks.Deserialize(MarkKind.HeaderFooter, marks[MarkKind.HeaderFooter]) is HeaderFooterSpec { FooterCenter: "Pagina {n} di {N}" },
                    "le impostazioni dell'intestazione si rileggono (per Aggiorna)");
                for (int p = 0; p < 4; p++)
                {
                    var box = file.Find("Riservato").FirstOrDefault(m => m.Page == p)?.Boxes.FirstOrDefault();
                    Check(box is { } b && b.X < 120 && b.Y < 60 && b.Width > b.Height, $"pagina {p + 1}: intestazione in alto a sinistra e dritta ({box})");
                }
            }
            bytes = PdfMarks.Add(bytes, new WatermarkSpec { Text = "BOZZA", Behind = true, Opacity = 0.5, Color = 0xFF0000FF });
            bytes = PdfMarks.Add(bytes, new BackgroundSpec { Color = 0xFFFFF0C0 });
            using (var file = PdfFile.Open(bytes, "marcato"))
            {
                var marks = file.Marks();
                Check(marks.Count == 3, $"tre aggiunte nel documento ({string.Join(", ", marks.Keys)})");
                var corner = Pixel(file, 0, 30, 400);
                Check(corner.Red > 245 && corner.Green > 230 && corner.Blue < 210, $"sfondo colorato ({corner})");
                Check(file.Text(2).Contains("BOZZA"), "filigrana sulle pagine");
            }
            bytes = PdfMarks.Add(bytes, new WatermarkSpec { Text = "COPIA", First = 1, Last = 1 });
            using (var file = PdfFile.Open(bytes, "marcato"))
                Check(!file.Text(0).Contains("BOZZA") && !file.Text(0).Contains("COPIA") && file.Text(1).Contains("COPIA"), "la filigrana nuova sostituisce la vecchia, solo sulla pagina scelta");
            bytes = PdfMarks.Remove(bytes, MarkKind.Background);
            bytes = PdfMarks.Remove(bytes, MarkKind.Watermark);
            using (var file = PdfFile.Open(bytes, "marcato"))
            {
                Check(file.Marks().Keys.SequenceEqual(new[] { MarkKind.HeaderFooter }) && IsWhite(Pixel(file, 0, 30, 400)), "filigrana e sfondo tolti, l'intestazione resta");
                Check(file.Text(0).Contains("Rotazione 0"), "il contenuto resta");
            }
            bytes = PdfMarks.Remove(bytes, MarkKind.HeaderFooter);
            using (var file = PdfFile.Open(bytes, "marcato"))
                Check(file.Marks().Count == 0 && !file.Text(0).Contains("Riservato"), "intestazione tolta");

            bytes = PdfMarks.Crop(bytes, new[] { 0, 1 }, 50, 40, 30, 20);
            using (var file = PdfFile.Open(bytes, "ritagliato"))
            {
                for (int p = 0; p < 2; p++)
                {
                    var g = file.Geometry(p);
                    bool portrait = g.Rotation % 180 == 0;
                    Check(Math.Abs(g.ViewWidth - ((portrait ? 595 : 842) - 80)) < 0.5 && Math.Abs(g.ViewHeight - ((portrait ? 842 : 595) - 60)) < 0.5,
                        $"pagina {p + 1} ritagliata ({g.ViewWidth:0}×{g.ViewHeight:0})");
                }
                var box = file.Find("Rotazione 0").FirstOrDefault()?.Boxes.FirstOrDefault();
                Check(box is { } b && Math.Abs(b.X - 10) < 3 && Math.Abs(b.Y - 45) < 3, $"il contenuto si sposta col ritaglio ({box})");
                Check(file.Geometry(2).ViewWidth == 595, "le altre pagine restano intere");
            }
        }
    }
}
