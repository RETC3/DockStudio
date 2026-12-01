using System;
using System.IO;
using System.Linq;
using Avalonia.Headless;
using Avalonia.Input;
using DockPDF.Engine;
using DockPDF.Views;

namespace DockPDF.Checks
{
    internal static partial class Program
    {
        /// <summary>Proteggere nella finestra: oscurare col mouse e cercando, applicare, informazioni nascoste, allegati, Proteggi.</summary>
        private static void CheckProtectionUi(MainWindow window, string work, string suffix)
        {
            var path = Path.Combine(work, $"riservato-{suffix}.pdf");
            File.Copy(MakePrivate(work), path, true);
            window.OpenFiles(new[] { path });
            WaitFor(() => window.Current is EditorWorkspace { HasDocument: true } e && e.FilePath == path && e.Pages.FirstOrDefault()?.HasImage == true);
            var editor = (EditorWorkspace)window.Current!;
            window.SetMode(ToolMode.Sign);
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

            // ---- oscurare col mouse
            editor.SetTool(EditTool.Redact);
            Drag((300, 300), (350, 400), (400, 500));
            Check(editor.PendingRedactions == 1 && editor.Items.OfType<RedactionItem>().Single().Box.Width > 90, "zona da oscurare disegnata");

            // ---- oscurare cercando
            var search = new RedactSearchWindow(editor);
            search.Show(window);
            search.Set("Mario Rossi", RedactPattern.Email, RedactPattern.TaxCode);
            Wait(search.RunAsync());
            Pump(5);
            Check(editor.PendingRedactions >= 4 && search.Result.Length > 0, $"nome, e-mail e codice fiscale segnati ({editor.PendingRedactions})");
            Save(search, "proteggi-cerca-" + suffix);
            search.Close();
            editor.SetTool(EditTool.Select);
            window.ToolsPanelChanged(window.ActiveDocument!);
            Pump(10);
            Save(window, "proteggi-segnati-" + suffix);

            // ---- applicare (copia di lavoro) e annullare
            Wait(editor.ApplyRedactionsAsync());
            WaitFor(() => editor.IsWorkingCopy && editor.Pages.FirstOrDefault()?.HasImage == true);
            Check(!editor.Document.Text(0).Contains("Mario") && !editor.Document.Text(0).Contains("example.com") && editor.Document.Text(0).Contains("Cliente:"),
                "oscurato: il testo non c'è più, il resto sì");
            Check(editor.PendingRedactions == 0, "nessuna zona in sospeso dopo l'applicazione");
            Pump(10);
            Save(window, "proteggi-oscurato-" + suffix);
            editor.Undo();
            WaitFor(() => !editor.IsWorkingCopy && editor.PendingRedactions > 0);
            Check(editor.Document.Text(0).Contains("Mario") && editor.PendingRedactions >= 4, "annullato: torna il testo con le zone segnate");

            // ---- informazioni nascoste e allegati
            var sanitize = new SanitizeWindow();
            sanitize.Show(window);
            Pump(5);
            Save(sanitize, "proteggi-informazioni-" + suffix);
            sanitize.Close();
            SanitizeReport? report = null;
            Wait(editor.SanitizeAsync(new SanitizeOptions()).ContinueWith(t => report = t.Result));
            WaitFor(() => editor.IsWorkingCopy);
            Check(report is { Attachments: 1, Scripts: >= 1 } && editor.Document.Attachments().Count == 0, $"informazioni nascoste tolte ({report})");
            var extra = Path.Combine(work, "allegato.txt");
            File.WriteAllText(extra, "da allegare");
            Wait(editor.AddAttachmentsAsync(new[] { extra }));
            WaitFor(() => editor.Document.Attachments().Count == 1);
            Check(editor.Document.Attachments().Single().Name == "allegato.txt", "file allegato");
            window.ActiveDocument!.ShowPanel(SidePanel.Attachments, toggle: false);
            Pump(10);
            Save(window, "proteggi-allegati-" + suffix);

            // ---- salvare: gli oscuramenti in sospeso si applicano
            Wait(editor.SaveToAsync(path));
            WaitFor(() => editor.HasDocument && !editor.IsWorkingCopy && editor.Pages.FirstOrDefault()?.HasImage == true);
            Check(!editor.Document.Text(0).Contains("Mario") && editor.Document.Attachments().Count == 1, "salvato: oscurato e con l'allegato");

            // ---- Proteggi con i limiti
            window.OpenTool(PdfTool.Protect, new[] { path });
            Pump(20);
            Save(window, "proteggi-limiti-" + suffix);

            window.SetMode(ToolMode.AllTools);
            window.ShowHome();
        }
    }
}
