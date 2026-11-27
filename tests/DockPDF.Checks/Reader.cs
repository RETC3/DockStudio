using System;
using System.IO;
using System.Linq;
using Avalonia.VisualTree;
using DockPDF.Engine;
using DockPDF.Views;
using PdfSharp.Drawing;
using PdfSharp.Pdf;
using PdfSharp.Pdf.Annotations;

namespace DockPDF.Checks
{
    internal static partial class Program
    {
        /// <summary>Un PDF da leggere: testo su 4 pagine, segnalibri annidati, un link interno e uno web, titolo e autore.</summary>
        internal static string MakeReadable(string folder)
        {
            var path = Path.Combine(folder, "da-leggere.pdf");
            using var doc = new PdfDocument();
            doc.Info.Title = "Manuale di prova";
            doc.Info.Author = "DockPDF";
            var font = new XFont("Segoe UI", 18);
            var big = new XFont("Segoe UI", 30, XFontStyleEx.Bold);
            for (int i = 1; i <= 4; i++)
            {
                var page = doc.AddPage();
                page.Width = XUnit.FromPoint(595);
                page.Height = XUnit.FromPoint(842);
                using var gfx = XGraphics.FromPdfPage(page);
                gfx.DrawString($"Capitolo {i}", big, XBrushes.Black, new XPoint(60, 110));
                gfx.DrawString("Il lettore deve trovare la parola ananas.", font, XBrushes.Black, new XPoint(60, 170));
                if (i == 3) gfx.DrawString("Qui c'è un secondo ananas.", font, XBrushes.Black, new XPoint(60, 210));
                if (i == 1)
                {
                    gfx.DrawString("Vai al capitolo 4", font, XBrushes.Blue, new XPoint(60, 260));
                    gfx.DrawString("Sito di DockStudio", font, XBrushes.Blue, new XPoint(60, 300));
                }
            }
            // link: coordinate PDF (origine in basso)
            doc.Pages[0].AddDocumentLink(new PdfRectangle(new XRect(60, 842 - 270, 200, 24)), 4);
            doc.Pages[0].AddWebLink(new PdfRectangle(new XRect(60, 842 - 310, 200, 24)), "https://getdockstudio.it");
            var first = doc.Outlines.Add("Introduzione", doc.Pages[0], true);
            first.Outlines.Add("Dettagli", doc.Pages[1]);
            doc.Outlines.Add("Capitolo 3", doc.Pages[2]);
            doc.Save(path);
            return path;
        }

        /// <summary>Le funzioni del motore che servono al lettore.</summary>
        private static void CheckReaderEngine(string work)
        {
            using var file = PdfFile.Open(MakeReadable(work));
            var matches = file.Find("ananas");
            Check(matches.Count == 5 && matches.Count(m => m.Page == 2) == 2, $"ricerca: 5 risultati, 2 a pagina 3 (trovati {matches.Count})");
            Check(matches.All(m => m.Boxes.Count > 0 && m.Boxes[0].Width > 10 && m.Boxes[0].Y > 100 && m.Boxes[0].Y < 250), "riquadri dei risultati sulla pagina");
            Check(file.Find("ANANAS", matchCase: true).Count == 0 && file.Find("ANANAS").Count == 5, "maiuscole e minuscole");
            Check(file.Find("anana", wholeWords: true).Count == 0, "solo parole intere");

            var box = matches[0].Boxes[0];
            int at = file.CharAt(0, new PagePoint(box.X + 3, box.Y + box.Height / 2));
            Check(at == matches[0].Start, "carattere sotto il mouse");
            var (text, rects) = file.TextRange(0, matches[0].Start, 6);
            Check(text == "ananas" && rects.Count > 0, "testo selezionato: \"" + text + "\"");

            var bookmarks = file.Bookmarks();
            Check(bookmarks.Count == 2 && bookmarks[0].Title == "Introduzione" && bookmarks[0].Children.Count == 1
                  && bookmarks[0].Children[0].Page == 1 && bookmarks[1].Page == 2, "segnalibri annidati con le pagine");

            var links = file.Links(0);
            Check(links.Any(l => l.Page == 3) && links.Any(l => l.Url == "https://getdockstudio.it"), $"link interno e web ({links.Count})");
            var web = links.FirstOrDefault(l => l.Url != null);
            Check(web != null && web.Box.Y > 270 && web.Box.Y < 300, "posizione del link web sulla pagina");

            var props = file.Properties();
            Check(props.Title == "Manuale di prova" && props.Author == "DockPDF" && props.Version.Length > 0, "proprietà: titolo, autore, versione");
            Check(file.Attachments().Count == 0, "nessun allegato");
            Check(PdfFile.ParseDate("D:20261124153000+01'00'") is { Year: 2026, Month: 11, Day: 24 }, "data PDF");

            Check(PrintWindow.ParseRange("1-3, 5", 6) is { Count: 4 } r && r[3] == 4, "pagine da stampare 1-3, 5");
            Check(PrintWindow.ParseRange("4-", 6) is { Count: 3 } && PrintWindow.ParseRange("9", 6) == null, "pagine fino alla fine, pagina fuori");
        }

        /// <summary>Il lettore nella finestra: scheda del documento, ricerca, selezione, vista a due pagine, pannelli.</summary>
        private static void CheckReader(MainWindow window, string work, string suffix)
        {
            var path = MakeReadable(work);
            window.OpenFiles(new[] { path });
            WaitFor(() => window.Current is EditorWorkspace { HasDocument: true } e && e.Pages.FirstOrDefault()?.HasImage == true);
            var editor = window.Current as EditorWorkspace;
            Check(editor is { HasDocument: true, PageCount: 4 }, "PDF aperto in una scheda");
            if (editor == null) return;
            var tab = window.ActiveDocument!;
            Check(tab.Panel == SidePanel.Bookmarks, "con i segnalibri il pannello si apre da solo");
            Pump(20);
            Save(window, "lettore-" + suffix);

            // ricerca
            tab.ShowFind();
            Wait(editor.FindAsync("ananas", false, false));
            Check(editor.Matches.Count == 5 && editor.CurrentMatch == 0, "ricerca nella scheda");
            editor.NextMatch();
            editor.NextMatch();
            Pump(20);
            Check(editor.CurrentPage == 2, $"il risultato porta alla sua pagina ({editor.CurrentPage + 1})");
            var hit = editor.Matches[editor.CurrentMatch].Boxes[0];
            var page3 = editor.Pages.ElementAt(2);
            double hitY = Avalonia.VisualExtensions.TranslatePoint(page3, new Avalonia.Point(0, hit.Y * editor.Zoom), editor.Scroller)?.Y ?? -1;
            Check(hitY > 0 && hitY < editor.Scroller.Bounds.Height, $"il risultato è in vista (y = {hitY:0} su {editor.Scroller.Bounds.Height:0})");
            Save(window, "lettore-ricerca-" + suffix);
            tab.HideFind();

            // selezione del testo
            var m = editor.Document.Find("Capitolo 1")[0];
            editor.SelectText(0, m.Start, m.Start + m.Length - 1);
            Check(editor.SelectedText() == "Capitolo 1", "testo selezionato: " + editor.SelectedText());
            editor.ClearSelection();

            // due pagine affiancate, miniature, una pagina alla volta
            editor.SetLayout(PageMode.Two, continuous: true);
            editor.FitPage();
            tab.ShowPanel(SidePanel.Pages);
            Pump(30);
            WaitFor(() => editor.Pages.All(p => p.HasImage));
            var pages = editor.Pages.ToList();
            Check(Math.Abs(pages[0].Bounds.Top - pages[1].Bounds.Top) < 1 && pages[2].Bounds.Top > pages[0].Bounds.Bottom, "due pagine per riga");
            Save(window, "lettore-due-pagine-" + suffix);
            editor.SetLayout(PageMode.Single, continuous: false);
            editor.GoToPage(3);
            Pump(20);
            Check(editor.CurrentPage == 3 && editor.Pages.Count(p => p.IsVisible) == 1, "una pagina alla volta");
            editor.SetLayout(PageMode.Single, continuous: true);
            editor.SetZoomPercent(100);
            Check(Math.Abs(editor.ZoomPercent - 100) < 0.5, "zoom 100% = grandezza reale");

            // modalità Modifica: il pannello a sinistra mostra gli strumenti per il documento
            window.SetMode(ToolMode.Edit);
            editor.SetTool(EditTool.Highlight);
            Pump(10);
            Save(window, "lettore-modifica-" + suffix);
            editor.SetTool(EditTool.Select);
            window.SetMode(ToolMode.AllTools);
            // gli strumenti che seguono partono dalla home (senza il documento attivo già caricato)
            window.ShowHome();
        }
    }
}
