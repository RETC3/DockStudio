using System;
using System.IO;
using System.Linq;
using Avalonia.Input;
using Avalonia.Headless;
using DockPDF.Engine;
using DockPDF.Views;

namespace DockPDF.Checks
{
    internal static partial class Program
    {
        /// <summary>
        /// La modifica avanzata nella finestra: immagini e testo già nel PDF col mouse, link, intestazione,
        /// filigrana, ritaglio (copia di lavoro e annulla), trova e sostituisci, salvataggio.
        /// </summary>
        private static void CheckAdvancedUi(MainWindow window, string work, string suffix)
        {
            var path = Path.Combine(work, $"avanzata-{suffix}.pdf");
            File.Copy(MakeWithImage(work), path, true);
            window.OpenFiles(new[] { path });
            WaitFor(() => window.Current is EditorWorkspace { HasDocument: true } e && e.FilePath == path && e.Pages.FirstOrDefault()?.HasImage == true);
            var editor = (EditorWorkspace)window.Current!;
            window.SetMode(ToolMode.Edit);
            editor.FitWidth();
            editor.GoToPage(0);
            Pump(20);
            var page0 = editor.Pages.First();
            Avalonia.Point At(double x, double y) => Avalonia.VisualExtensions.TranslatePoint(page0, new Avalonia.Point(x * editor.Zoom, y * editor.Zoom), window)!.Value;
            void Drag(params (double X, double Y)[] points)
            {
                window.MouseDown(At(points[0].X, points[0].Y), MouseButton.Left, RawInputModifiers.None);
                foreach (var p in points.Skip(1)) window.MouseMove(At(p.X, p.Y), RawInputModifiers.LeftMouseButton);
                var last = points[^1];
                window.MouseUp(At(last.X, last.Y), MouseButton.Left, RawInputModifiers.None);
                Pump(3);
            }
            void Key(Avalonia.Input.Key key, PhysicalKey physical)
            {
                window.KeyPress(key, RawInputModifiers.None, physical, null);
                window.KeyRelease(key, RawInputModifiers.None, physical, null);
                Pump(3);
            }

            // ---- immagini e testo già nella pagina, con il mouse
            editor.SetTool(EditTool.EditText);
            Check(editor.ImagesOf(0).Count == 1, "l'immagine della pagina si può scegliere");
            Drag((200, 175), (220, 300), (250, 525));
            var change = editor.Items.OfType<ImageChange>().SingleOrDefault();
            Check(change != null && Math.Abs(change.Box.X - 150) < 2 && Math.Abs(change.Box.Y - 450) < 2 && editor.HasChanges, $"immagine trascinata ({change?.Box})");
            Pump(10);
            Save(window, "avanzata-immagine-" + suffix);
            Key(Avalonia.Input.Key.Delete, PhysicalKey.Delete);
            Check(editor.Items.OfType<ImageChange>().SingleOrDefault() is { Deleted: true }, "Canc toglie l'immagine dalla pagina");
            editor.Undo();
            Check(editor.Items.OfType<ImageChange>().SingleOrDefault() is { Deleted: false } back && Math.Abs(back.Box.X - 150) < 2, "annullato: l'immagine torna spostata");
            editor.Undo();
            Check(!editor.Items.Any() && !editor.HasChanges, "annullato anche lo spostamento");
            Drag((200, 175), (250, 525));

            var title = editor.BlocksOf(0).First(b => b.Text.StartsWith("Titolo"));
            Drag((title.Box.X + 10, title.Box.Y + title.Box.Height / 2), (title.Box.X + 10, title.Box.Y + 60), (title.Box.X + 10, title.Box.Y + 100 + title.Box.Height / 2));
            var moved = editor.Items.OfType<TextReplacement>().SingleOrDefault();
            Check(moved != null && Math.Abs(moved.Dy - (100)) < 2 && moved.NewText == title.Text, $"riga di testo trascinata ({moved?.Dy:0})");
            editor.Undo();
            Check(!editor.Items.OfType<TextReplacement>().Any(), "un passo di annullamento toglie lo spostamento del testo");
            var visit = editor.BlocksOf(0).First(b => b.Text.StartsWith("Visita"));
            Drag((visit.Box.X + 10, visit.Box.Y + visit.Box.Height / 2));
            Check(editor.IsTyping, "un clic su una riga la apre per riscriverla");
            Key(Avalonia.Input.Key.Escape, PhysicalKey.Escape);
            Check(!editor.IsTyping && !editor.Items.OfType<TextReplacement>().Any(), "riga lasciata com'era: nessuna modifica");

            // ---- link
            editor.SetTool(EditTool.Link);
            Drag((60, 600), (200, 630));
            Pump(5);
            var linkWindow = window.OwnedWindows.OfType<LinkWindow>().FirstOrDefault();
            Check(linkWindow != null, "riquadro disegnato: si chiede la destinazione del link");
            if (linkWindow != null)
            {
                Pump(5);
                Save(linkWindow, "avanzata-link-" + suffix);
                linkWindow.Close(null);
                Pump(5);
            }
            Check(LinkWindow.NormalizeUrl("www.esempio.it") == "https://www.esempio.it" && LinkWindow.NormalizeUrl("nome@esempio.it") == "mailto:nome@esempio.it"
                  && LinkWindow.NormalizeUrl("parola") == null, "indirizzi scritti a mano");
            int created = 0;
            Wait(editor.CreateLinksFromUrlsAsync().ContinueWith(t => created = t.Result));
            Check(created == 2 && editor.LinksOf(0).Any(l => l.Url == "https://www.getdockstudio.it"), $"link creati dagli indirizzi nel testo ({created})");
            var link = editor.EditLinks.First(l => l.Page == 0);
            Drag((link.Box.X + 5, link.Box.Y + 3), (link.Box.X + 5, link.Box.Y + 53));
            Check(editor.SelectedLinkId == link.Id && Math.Abs(editor.EditLinks.First(l => l.Id == link.Id).Box.Y - (link.Box.Y + 50)) < 2, "link scelto e trascinato");
            Pump(10);
            Save(window, "avanzata-link-pagina-" + suffix);
            editor.Undo();
            Check(editor.EditLinks.First(l => l.Id == link.Id).Box == link.Box, "annullato lo spostamento del link");
            editor.SetTool(EditTool.Select);

            // ---- intestazione, filigrana, ritaglio: copia di lavoro
            int version = editor.DocumentVersion;
            Wait(editor.AddMarkAsync(new HeaderFooterSpec { HeaderRight = "{file}", FooterCenter = "Pagina {n} di {N}" }));
            WaitFor(() => editor.DocumentVersion != version && editor.Pages.FirstOrDefault()?.HasImage == true);
            WaitFor(() => editor.Marks.ContainsKey(MarkKind.HeaderFooter));
            Check(editor.IsWorkingCopy && editor.HasChanges && editor.Marks.ContainsKey(MarkKind.HeaderFooter), "intestazione: il documento diventa una copia di lavoro da salvare");
            Check(editor.Document.Text(1).Contains("Pagina 2 di 2") && editor.Document.Text(0).Contains(Path.GetFileName(path)), "numeri di pagina e nome del file");
            Check(!editor.Items.Any() && editor.Document.PageImages(0) is { Count: 1 } imgs && Math.Abs(imgs[0].Box.X - 150) < 2, "le modifiche in sospeso entrano nella copia di lavoro");
            Check(editor.LinksOf(0).Any(l => l.Url == "https://www.getdockstudio.it"), "anche i link nuovi");
            Pump(10);
            Save(window, "avanzata-intestazione-" + suffix);
            editor.Undo();
            WaitFor(() => !editor.IsWorkingCopy);
            Pump(5);
            Check(!editor.IsWorkingCopy && editor.Items.OfType<ImageChange>().Count() == 1 && editor.EditLinks.Count == 2 && !editor.Marks.ContainsKey(MarkKind.HeaderFooter),
                "annulla: torna il documento di prima, con le modifiche in sospeso");
            Wait(editor.AddMarkAsync(new HeaderFooterSpec { FooterCenter = "Pagina {n} di {N}" }));
            WaitFor(() => editor.IsWorkingCopy);
            Wait(editor.AddMarkAsync(new WatermarkSpec { Text = "RISERVATO", Behind = false }));
            WaitFor(() => editor.Marks.ContainsKey(MarkKind.Watermark));
            // la seconda pagina è girata: come si vede è larga 842
            Wait(editor.CropPagesAsync(new[] { 1 }, 20, 20, 20, 20));
            WaitFor(() => editor.Document.Geometry(1).ViewWidth < 842 - 30);
            Check(Math.Abs(editor.Document.Geometry(1).ViewWidth - 802) < 0.5 && Math.Abs(editor.Document.Geometry(1).ViewHeight - 555) < 0.5
                  && editor.Document.Geometry(0).ViewWidth == 595, "seconda pagina ritagliata");
            window.ToolsPanelChanged(window.ActiveDocument!);
            Pump(10);
            Save(window, "avanzata-strumenti-" + suffix);

            // ---- trova e sostituisci (il testo delle pagine girate non si riscrive: solo la prima)
            int replaced = 0;
            Wait(editor.ReplaceAllAsync("Visita", "Vedi", false, true).ContinueWith(t => replaced = t.Result));
            Check(replaced == 1 && editor.Items.OfType<TextReplacement>().Single().Page == 0, $"sostituito ({replaced})");

            // ---- salvataggio
            Wait(editor.SaveAsync());
            WaitFor(() => editor.HasDocument && !editor.IsWorkingCopy && editor.Pages.FirstOrDefault()?.HasImage == true);
            WaitFor(() => editor.Marks.Count == 2);
            Check(!editor.HasChanges && editor.Marks.ContainsKey(MarkKind.HeaderFooter) && editor.Marks.ContainsKey(MarkKind.Watermark), "salvato: intestazione e filigrana nel file");
            Check(editor.Document.Text(0).Contains("Vedi") && !editor.Document.Text(0).Contains("Visita") && Math.Abs(editor.Document.Geometry(1).ViewWidth - 802) < 0.5, "testo sostituito e ritaglio nel file");
            Check(editor.EditLinks.Count == 2 && editor.Document.PageImages(0).Count == 1, "link e immagine nel file");

            // ---- finestre
            foreach (var kind in new[] { MarkKind.HeaderFooter, MarkKind.Watermark, MarkKind.Background })
            {
                var dialog = new MarkWindow(kind, kind == MarkKind.HeaderFooter ? editor.MarkSettings(kind) : null, 2, 0);
                dialog.Show(window);
                Pump(10);
                Check(dialog.Current?.Kind == kind, $"finestra {kind}: impostazioni lette");
                Save(dialog, $"avanzata-finestra-{EditorWorkspace.MarkKey(kind)}-{suffix}");
                dialog.Close();
            }
            Check(editor.MarkSettings(MarkKind.HeaderFooter) is HeaderFooterSpec { FooterCenter: "Pagina {n} di {N}" }, "Aggiorna riparte dalle impostazioni salvate");
            var replace = new ReplaceWindow(editor) { FindText = "titolo", ReplaceText = "Capitolo" };
            replace.Show(window);
            Pump(5);
            Wait(replace.RunAsync());
            Pump(5);
            Check(replace.Result.Contains('1') && editor.Items.OfType<TextReplacement>().Single().NewText == "Capitolo da spostare", $"finestra Trova e sostituisci ({replace.Result})");
            Save(replace, "avanzata-sostituisci-" + suffix);
            replace.Close();
            editor.Undo();
            Wait(editor.LoadAsync(path, confirm: false));

            window.SetMode(ToolMode.AllTools);
            window.ShowHome();
        }
    }
}
