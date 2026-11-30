using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using DockPDF.Engine;
using Avalonia.Headless;
using DockPDF.Views;
using PdfSharp.Pdf;
using PdfSharp.Pdf.IO;
using SkiaSharp;

namespace DockPDF.Checks
{
    internal static partial class Program
    {
        private static readonly Argb Red = Argb.FromRgb(220, 30, 30);
        private static readonly Argb Blue = Argb.FromRgb(20, 40, 210);
        private static readonly Argb Green = Argb.FromRgb(30, 150, 60);

        /// <summary>Un commento di ogni tipo sulla pagina (coordinate come si vede la pagina).</summary>
        private static List<PdfComment> SampleComments(int page)
        {
            var date = new DateTime(2026, 11, 27, 10, 30, 0);
            PdfComment C(CommentKind kind, PageRect box, Argb color) => new()
            {
                Id = PdfComment.NewId(), Page = page, Kind = kind, Box = box, Color = color, Author = "Prova", Date = date, Width = 3,
            };
            return new List<PdfComment>
            {
                C(CommentKind.Square, new PageRect(50, 60, 40, 30), Red) with { Text = "Rettangolo" },
                C(CommentKind.Highlight, new PageRect(200, 300, 100, 20), new Argb(0x80FFE14D)) with { Quads = new[] { new PageRect(200, 300, 100, 20) } },
                C(CommentKind.Arrow, PdfComment.BoundsOf(new[] { new PagePoint(100, 400), new PagePoint(200, 400) }, 3), Blue) with { From = new PagePoint(100, 400), To = new PagePoint(200, 400) },
                C(CommentKind.Note, new PageRect(400, 100, 20, 20), new Argb(0xFFFFD54F)) with
                {
                    Text = "Da rivedere: città, perché",
                    Replies = new[] { new CommentReply(PdfComment.NewId(), "Altro", date, "D'accordo") },
                    Status = CommentStatus.Accepted,
                },
                C(CommentKind.FreeText, new PageRect(60, 440, 300, 40), Blue) with { Text = "Città àè € casella di testo", FontSize = 14 },
                C(CommentKind.Stamp, new PageRect(300, 500, 180, 50), Green) with { StampName = "Approved", StampLabel = "Approvato" },
                C(CommentKind.Ink, PdfComment.BoundsOf(new[] { new PagePoint(60, 520), new PagePoint(160, 580) }, 3), Red) with
                {
                    Ink = new[] { (IReadOnlyList<PagePoint>)new[] { new PagePoint(60, 520), new PagePoint(110, 580), new PagePoint(160, 520) } },
                },
                C(CommentKind.Underline, new PageRect(60, 80, 200, 26), Green) with { Quads = new[] { new PageRect(60, 80, 200, 26) } },
            };
        }

        private static void CheckCommentsEngine(string work)
        {
            var path = MakeRotated(work);
            var edits = new EditSet();
            edits.Comments = Enumerable.Range(0, 4).SelectMany(SampleComments).ToList();
            var output = Path.Combine(work, "commentate.pdf");
            PdfEditor.Apply(path, null, edits, output);

            using (var file = PdfFile.Open(output))
            {
                var read = PdfComments.Read(output, null, file);
                Check(read.Count == 32, $"32 commenti riletti ({read.Count})");
                var kinds = read.Where(c => c.Page == 0).Select(c => c.Kind).ToList();
                Check(kinds.SequenceEqual(SampleComments(0).Select(c => c.Kind)), "tipi riletti: " + string.Join(", ", kinds));
                var note = read.First(c => c.Kind == CommentKind.Note);
                Check(note.Text == "Da rivedere: città, perché" && note.Author == "Prova", "testo e autore della nota");
                Check(note.Replies.Count == 1 && note.Replies[0].Text == "D'accordo" && note.Status == CommentStatus.Accepted, "risposta e stato");
                var free = read.First(c => c.Kind == CommentKind.FreeText);
                Check(free.Text.StartsWith("Città") && Math.Abs(free.FontSize - 14) < 0.01 && free.Color == Blue, "casella di testo: testo, grandezza e colore");
                for (int p = 0; p < 4; p++)
                {
                    var sq = read.First(c => c.Page == p && c.Kind == CommentKind.Square);
                    Check(Math.Abs(sq.Box.X - 50) < 0.5 && Math.Abs(sq.Box.Y - 60) < 0.5 && Math.Abs(sq.Box.Width - 40) < 0.5, $"pagina {p + 1}: rettangolo riletto al suo posto ({sq.Box})");
                    var arrow = read.First(c => c.Page == p && c.Kind == CommentKind.Arrow);
                    Check(Math.Abs(arrow.From.X - 100) < 0.5 && Math.Abs(arrow.To.Y - 400) < 0.5, $"pagina {p + 1}: freccia");
                }
                Check(read.First(c => c.Kind == CommentKind.Stamp).StampLabel == "Approvato", "scritta del timbro");

                // l'aspetto disegnato si vede (anche in PDFium) sulle pagine girate
                for (int p = 0; p < 4; p++)
                {
                    var g = file.Geometry(p);
                    using var bmp = file.Render(p, (int)Math.Round(g.ViewWidth));
                    var square = bmp.GetPixel(51, 75);
                    var yellow = bmp.GetPixel(250, 310);
                    var blue = bmp.GetPixel(150, 400);
                    Check(square.Red > 170 && square.Green < 110, $"pagina {g.Rotation}°: bordo del rettangolo ({square})");
                    Check(yellow.Red > 220 && yellow.Blue < 200, $"pagina {g.Rotation}°: evidenziatore ({yellow})");
                    Check(blue.Blue > 150 && blue.Red < 100, $"pagina {g.Rotation}°: freccia ({blue})");
                    Check(Ink(bmp, 62, 442, 300, 470, c => c.Blue > 120 && c.Red < 120) > 30, $"pagina {g.Rotation}°: testo della casella");
                    Check(Ink(bmp, 300, 500, 480, 550, c => c.Green > 100 && c.Red < 100) > 100, $"pagina {g.Rotation}°: timbro");
                    if (p == 1) Save(bmp, "commenti-girata-90");
                }
            }

            // modifiche: spostare, eliminare, cambiare il testo, rispondere
            IReadOnlyList<PdfComment> original;
            using (var file = PdfFile.Open(output)) original = PdfComments.Read(output, null, file);
            var current = original.ToList();
            int sq0 = current.FindIndex(c => c.Page == 0 && c.Kind == CommentKind.Square);
            current[sq0] = current[sq0].Moved(100, 0);
            int note0 = current.FindIndex(c => c.Page == 0 && c.Kind == CommentKind.Note);
            current[note0] = current[note0] with
            {
                Text = "Testo cambiato",
                Replies = current[note0].Replies.Append(new CommentReply(PdfComment.NewId(), "Prova", DateTime.Now, "Seconda risposta")).ToList(),
                Status = CommentStatus.Completed,
            };
            current.RemoveAll(c => c.Page == 1 && c.Kind == CommentKind.Highlight);
            current.RemoveAll(c => c.Page == 2 && c.Kind == CommentKind.Note); // con la sua risposta e il suo stato
            int free0 = current.FindIndex(c => c.Page == 0 && c.Kind == CommentKind.FreeText);
            current[free0] = current[free0] with { Color = Red };
            current.Add(SampleComments(3)[0] with { Box = new PageRect(400, 400, 60, 60), Text = "Nuovo" });

            var changes = new EditSet { OriginalComments = original, Comments = current };
            var edited = Path.Combine(work, "commentate-2.pdf");
            PdfEditor.Apply(output, null, changes, edited);
            using (var file = PdfFile.Open(edited))
            {
                var read = PdfComments.Read(edited, null, file);
                Check(read.Count == 31, $"dopo le modifiche: 31 commenti ({read.Count})");
                var note = read.First(c => c.Page == 0 && c.Kind == CommentKind.Note);
                Check(note.Text == "Testo cambiato" && note.Replies.Count == 2 && note.Status == CommentStatus.Completed, "testo, risposta nuova e stato");
                Check(!read.Any(c => c.Page == 2 && c.Kind == CommentKind.Note), "nota eliminata");
                Check(read.First(c => c.Page == 0 && c.Kind == CommentKind.FreeText).Color == Red, "colore cambiato");
                using var bmp = file.Render(0, (int)Math.Round(file.Geometry(0).ViewWidth));
                Check(bmp.GetPixel(151, 75).Red > 170 && bmp.GetPixel(51, 75).Green > 200, "rettangolo spostato (con il suo aspetto)");
                Check(Ink(bmp, 62, 442, 300, 470, c => c.Red > 150 && c.Blue < 100) > 30, "casella ridisegnata in rosso");
                using var bmp1 = file.Render(1, (int)Math.Round(file.Geometry(1).ViewWidth));
                Check(bmp1.GetPixel(250, 310).Blue > 230, "evidenziatore eliminato");
            }
            using (var doc = PdfReader.Open(edited, PdfDocumentOpenMode.Import))
            {
                int annots = (doc.Pages[2].Elements.GetArray("/Annots")?.Elements.Count) ?? 0;
                Check(annots == 7, $"pagina 3: tolte anche risposta e stato della nota ({annots} annotazioni)");
            }
        }

        /// <summary>I commenti nella finestra: segni sul testo, note, pannello, risposte, stato, salvataggio e riapertura.</summary>
        private static void CheckCommentsUi(MainWindow window, string work, string suffix)
        {
            var path = Path.Combine(work, $"da-commentare-{suffix}.pdf");
            File.Copy(MakeReadable(work), path, true);
            window.OpenFiles(new[] { path });
            WaitFor(() => window.Current is EditorWorkspace { HasDocument: true } e && e.FilePath == path && e.Pages.FirstOrDefault()?.HasImage == true);
            var editor = (EditorWorkspace)window.Current!;
            var tab = window.ActiveDocument!;
            Check(editor.Comments.Count == 0, "nessun commento nel PDF nuovo");

            // testo selezionato + Evidenzia = commento sul testo
            var m = editor.Document.Find("ananas")[0];
            editor.SelectText(0, m.Start, m.Start + m.Length - 1);
            editor.SetTool(EditTool.Highlight);
            Check(editor.Comments.Count == 1 && editor.Comments[0] is { Kind: CommentKind.Highlight, Quads.Count: 1 }, "evidenziato il testo selezionato");
            editor.SetTool(EditTool.Select);
            var m2 = editor.Document.Find("Capitolo 1")[0];
            editor.SelectText(0, m2.Start, m2.Start + m2.Length - 1);
            editor.SetTool(EditTool.Underline);
            editor.SetTool(EditTool.Select);
            editor.AddPageComment("Prima nota della revisione");
            var note = editor.Comments.Last();
            Check(note is { Kind: CommentKind.Note, Text: "Prima nota della revisione" } && note.Author.Length > 0, "nota dalla casella del pannello");
            editor.AddReply(note.Id, "Risposta di prova");
            editor.SetCommentStatus(note.Id, CommentStatus.Accepted);
            editor.SetTool(EditTool.Stamp);
            editor.PlaceComment(1, new PagePoint(300, 400), new PagePoint(300, 400), null, editor.Pages.ElementAt(1));
            Check(editor.Comments.Count == 4 && editor.Comments.Last().Kind == CommentKind.Stamp && editor.ActiveTool == EditTool.Select, "timbro sulla pagina 2");
            Check(editor.HasChanges && tab.Title.StartsWith("●"), "i commenti sono modifiche da salvare");

            window.OpenTool(PdfTool.Comment);
            Check(window.Mode == ToolMode.Comment && tab.Panel == SidePanel.Comments, "Aggiungi commenti: strumenti a sinistra e pannello a destra");
            editor.SelectComment(note.Id, reveal: true);
            Pump(20);
            Save(window, "commenti-" + suffix);

            Wait(editor.SaveAsync());
            WaitFor(() => editor.HasDocument && editor.Pages.FirstOrDefault()?.HasImage == true);
            Check(!editor.HasChanges && editor.Comments.Count == 4, $"salvati e riletti dal file ({editor.Comments.Count})");
            var saved = editor.Comments.First(c => c.Kind == CommentKind.Note);
            Check(saved.Replies.Count == 1 && saved.Status == CommentStatus.Accepted, "risposta e stato riletti");

            // cambiare un commento del file: lo disegna l'editor, annullando torna quello del file
            var stamp = editor.Comments.First(c => c.Kind == CommentKind.Stamp);
            editor.UpdateComment(stamp.Moved(0, 80));
            Check(editor.HasChanges && editor.DrawsComment(editor.Comments.First(c => c.Id == stamp.Id)), "commento spostato: ora lo disegna l'editor");
            editor.Undo();
            Check(!editor.HasChanges && !editor.DrawsComment(stamp), "annullato: torna quello del file");
            editor.DeleteComment(saved.Id);
            Wait(editor.SaveAsync());
            WaitFor(() => editor.HasDocument && editor.Pages.FirstOrDefault()?.HasImage == true);
            Check(editor.Comments.Count == 3 && editor.Comments.All(c => c.Kind != CommentKind.Note), "nota eliminata e salvata");

            // con il mouse (simulato): disegno, spostamento, casella di testo, testo barrato
            editor.FitWidth();
            editor.GoToPage(0);
            Pump(20);
            var page0 = editor.Pages.First();
            Avalonia.Point At(double x, double y) => Avalonia.VisualExtensions.TranslatePoint(page0, new Avalonia.Point(x * editor.Zoom, y * editor.Zoom), window)!.Value;
            void Drag(params (double X, double Y)[] points)
            {
                window.MouseDown(At(points[0].X, points[0].Y), Avalonia.Input.MouseButton.Left, Avalonia.Input.RawInputModifiers.None);
                foreach (var p in points.Skip(1)) window.MouseMove(At(p.X, p.Y), Avalonia.Input.RawInputModifiers.LeftMouseButton);
                var last = points[^1];
                window.MouseUp(At(last.X, last.Y), Avalonia.Input.MouseButton.Left, Avalonia.Input.RawInputModifiers.None);
                Pump(3);
            }
            int before = editor.Comments.Count;
            editor.SetTool(EditTool.Pen);
            Drag((100, 330), (130, 350), (160, 330), (200, 360));
            var ink = editor.Comments.LastOrDefault();
            Check(editor.Comments.Count == before + 1 && ink?.Kind == CommentKind.Ink && ink.Ink[0].Count >= 3, "penna: disegno con il mouse");
            editor.SetTool(EditTool.Select);
            Drag((130, 350), (150, 350), (170, 350));
            var moved = editor.Comments.First(c => c.Id == ink!.Id);
            Check(Math.Abs(moved.Ink[0][0].X - 140) < 2 && editor.SelectedCommentId == ink!.Id, $"commento selezionato e trascinato ({moved.Ink[0][0].X:0})");
            editor.SetTool(EditTool.TextBox);
            Drag((300, 330));
            Check(editor.EditingCommentId != null, "casella di testo: si scrive sulla pagina");
            window.KeyTextInput("Ciao dalla casella");
            window.KeyPress(Avalonia.Input.Key.Escape, Avalonia.Input.RawInputModifiers.None, Avalonia.Input.PhysicalKey.Escape, null);
            Pump(3);
            Check(editor.EditingCommentId == null && editor.Comments.Any(c => c is { Kind: CommentKind.FreeText, Text: "Ciao dalla casella" }), "casella di testo scritta");
            var word = editor.Document.Find("lettore")[0].Boxes;
            var first = word[0];
            var lastBox = word[^1];
            editor.SetTool(EditTool.StrikeOut);
            Drag((first.X + 1, first.Y + first.Height / 2), (lastBox.Right - 1, lastBox.Y + lastBox.Height / 2));
            Check(editor.Comments.Last() is { Kind: CommentKind.StrikeOut } strike && strike.Quads.Count == 1, "testo barrato trascinando sul testo");
            editor.SetTool(EditTool.Select);
            Pump(10);
            Save(window, "commenti-mouse-" + suffix);
            Wait(editor.LoadAsync(path, confirm: false));

            window.SetMode(ToolMode.AllTools);
            window.ShowHome();
        }

        private static int Ink(SKBitmap bmp, int x0, int y0, int x1, int y1, Func<SKColor, bool> test)
        {
            int n = 0;
            for (int y = Math.Max(0, y0); y < Math.Min(bmp.Height, y1); y++)
                for (int x = Math.Max(0, x0); x < Math.Min(bmp.Width, x1); x++)
                    if (test(bmp.GetPixel(x, y))) n++;
            return n;
        }
    }
}
