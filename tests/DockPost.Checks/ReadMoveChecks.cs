using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.VisualTree;
using DockPost.Engine;
using DockPost.Views;

namespace DockPost.Checks
{
    /// <summary>Letto e da leggere (opzione, clic sul simbolo, Ctrl+Q), riquadro Sposta e Modifica PDF.</summary>
    internal static class ReadMoveChecks
    {
        public static void Windows(Action<bool, string> check, Action pump, Action<Window, string> save, string suffix, Func<string, string> temp)
        {
            var settings = App.Settings;
            var (markBefore, targetsBefore, conversationsBefore) = (settings.MarkReadOnSelect, settings.MoveTargets, settings.Conversations);
            var (find, launch, install, folder) = (DockPdf.Find, DockPdf.Launch, DockPdf.Install, DockPdf.Folder);
            settings.MoveTargets = new();
            settings.Conversations = false;
            var session = App.CreateSession(new StartOptions(true, Automatic: false));
            var account = session.Accounts.Items[0];
            var folders = session.Store.Folders(account.Id);
            var inbox = folders.First(f => f.Kind == FolderKind.Inbox);
            var window = new MainWindow(session, new StartOptions(true, Automatic: false)) { Width = 1600, Height = 900 };
            window.Show();
            void Wait() { for (int i = 0; i < 8; i++) pump(); }
            try
            {
                window.OpenFolderForChecks(inbox);
                Wait();
                var list = window.MessagesForChecks;
                MessageRow Row(long id) => session.Store.Messages(inbox.Id).First(r => r.Id == id);
                long[] All() => list.Items.OfType<MessageEntry>().Select(e => e.Row.Id).ToArray();
                Control Container(long id)
                {
                    int index = list.Items.ToList().FindIndex(e => e is MessageEntry m && m.Row.Id == id);
                    list.ScrollIntoView(index);
                    Wait();
                    return list.ContainerFromIndex(index)!;
                }
                void ClickAt(Control c, Point p)
                {
                    var at = c.TranslatePoint(p, window)!.Value;
                    window.MouseMove(at);
                    window.MouseDown(at, MouseButton.Left);
                    window.MouseUp(at, MouseButton.Left);
                    Wait();
                }
                void Click(long id) { var c = Container(id); ClickAt(c, new Point(c.Bounds.Width / 2, 14)); }
                Border Avatar(long id) => Container(id).GetVisualDescendants().OfType<Border>().First(b => b.Classes.Contains("readmark") && b.Child != null);
                void CtrlQ() { window.KeyPress(Key.Q, RawInputModifiers.Control, PhysicalKey.Q, null); Wait(); }

                // 1. opzione spenta: scegliere non segna letto
                session.SetFlagsAsync(All().Select(Row).ToList(), false, null).Wait(3000);
                Wait();
                var ids = All();
                settings.MarkReadOnSelect = false;
                Click(ids[0]);
                check(window.SelectedForChecks?.Id == ids[0] && window.ReadingForChecks.Content != null && !Row(ids[0]).Seen, "opzione spenta: si legge e resta da leggere");
                settings.MarkReadOnSelect = true;
                Click(ids[1]);
                check(Row(ids[1]).Seen, "opzione accesa: scelto = letto");

                // 2. clic sul cerchio e sul bordo sinistro
                var avatar = Avatar(ids[2]);
                ClickAt(avatar, new Point(avatar.Bounds.Width / 2, avatar.Bounds.Height / 2));
                check(Row(ids[2]).Seen && window.SelectedForChecks?.Id == ids[1], "clic sul cerchio: letto, senza sceglierlo");
                ClickAt(Container(ids[2]), new Point(5, 25));
                check(!Row(ids[2]).Seen && window.SelectedForChecks?.Id == ids[1], "clic sul bordo sinistro: di nuovo da leggere");
                avatar = Avatar(ids[1]);
                ClickAt(avatar, new Point(avatar.Bounds.Width / 2, avatar.Bounds.Height / 2));
                check(!Row(ids[1]).Seen, "clic sul cerchio del messaggio scelto: da leggere, e resta così");
                save(window, "letto-simbolo-" + suffix);

                // 3. Ctrl+Q avanti e indietro
                list.Focus();
                CtrlQ();
                check(Row(ids[1]).Seen, "Ctrl+Q: letto");
                CtrlQ();
                check(!Row(ids[1]).Seen, "Ctrl+Q di nuovo: da leggere");

                // 5. riquadro Sposta
                check(window.MoveBoxForChecks.Count == 0, "riquadro Sposta: vuoto finché non si sposta niente");
                var targets = folders.Where(f => f.Kind is FolderKind.Archive or FolderKind.Junk or FolderKind.Other or FolderKind.Trash).Take(4).ToList();
                string KeyOf(FolderInfo f) => f.AccountId + "|" + f.Path;
                for (int i = 0; i < targets.Count; i++) settings.MoveTargets.Add(new MoveTarget { Folder = KeyOf(targets[i]), Count = i + 1 });
                settings.MoveTargets.Add(new MoveTarget { Folder = account.Id + "|sparita", Count = 99 });
                Click(ids[2]);
                var names = window.MoveBoxForChecks.Select(b => ToolTip.GetTip(b)?.ToString()).ToList();
                check(targets.Count == 4 && names.Count == 3 && window.MoveBoxForChecks.All(b => b.IsEnabled), $"riquadro Sposta: le tre più usate ({string.Join(", ", names)})");
                save(window, "riquadro-sposta-" + suffix);
                var best = targets[^1];
                int there = session.Store.Messages(best.Id).Count;
                Click(ids[2]);
                ClickAt(window.MoveBoxForChecks[0], new Point(20, 10));
                check(session.Store.Messages(best.Id).Count == there + 1 && !All().Contains(ids[2]), "un clic: spostato nella cartella più usata");
                check(settings.MoveTargets.First(t => t.Folder == KeyOf(best)).Count == 5, "lo spostamento si conta");
                check(window.SelectedForChecks != null, "dopo lo spostamento si passa al messaggio che segue");
                window.OpenFolderForChecks(best);
                Wait();
                window.SelectMessage(0);
                Wait();
                check(!window.MoveBoxForChecks[0].IsEnabled && window.MoveBoxForChecks[1].IsEnabled, "già in quella cartella: il suo pulsante è spento");
                window.OpenFolderForChecks(inbox);
                Wait();

                // 4. Modifica PDF
                bool Shown() => window.PdfGroupForChecks is { Opacity: 1, IsEnabled: true };
                Click(All().First(id => !Row(id).HasAttachments));
                check(!Shown(), "senza PDF allegato: Modifica PDF non si vede");
                Click(All().First(id => Row(id).HasAttachments));
                check(Shown(), "con un PDF allegato: Modifica PDF compare");
                save(window, "modifica-pdf-" + suffix);
                var group = window.PdfGroupForChecks!;
                var right = group.TranslatePoint(new Point(group.Bounds.Width, 0), window)!.Value.X;
                check(right <= window.Bounds.Width - 20, $"a 1600 punti ci sta nel nastro ({right:0})");

                var pdfFolder = temp("pdf");
                DockPdf.Folder = () => pdfFolder;
                var opened = new List<string>();
                DockPdf.Launch = (_, file) => opened.Add(file);
                DockPdf.Find = () => "DockPDF.exe";
                var button = group.GetSelfAndVisualDescendants().OfType<Button>().First();
                void Press() => ClickAt(button, new Point(20, 10));
                Press();
                check(opened.Count == 1 && File.Exists(opened[0]) && new FileInfo(opened[0]).Length > 0, "installato: la copia si apre in DockPDF");
                Press();
                check(opened.Count == 2 && opened[1] == opened[0], "copia non toccata: si riusa");
                File.AppendAllText(opened[0], "modificata");
                Press();
                check(opened.Count == 3 && opened[2] != opened[0] && File.ReadAllText(opened[0]).EndsWith("modificata"), "copia modificata: resta, e se ne fa un'altra");

                bool installed = false;
                DockPdf.Find = () => installed ? "DockPDF.exe" : null;
                DockPdf.Install = (progress, _) => { progress.Report(0.5); installed = true; return Task.CompletedTask; };
                Press();
                var ask = window.OwnedWindows.OfType<ConfirmWindow>().FirstOrDefault();
                check(ask != null && !installed, "non installato: prima lo chiede");
                if (ask != null)
                {
                    save(ask, "installa-dockpdf-" + suffix);
                    ask.Close(false);
                    Wait();
                    check(!installed && opened.Count == 3, "Annulla: non installa niente");
                    Press();
                    window.OwnedWindows.OfType<ConfirmWindow>().First().Close(true);
                    Wait();
                    check(installed && opened.Count == 4, "conferma: lo installa e apre il PDF");
                }
                installed = false;
                DockPdf.Install = (_, _) => throw new IOException("rete assente");
                Press();
                window.OwnedWindows.OfType<ConfirmWindow>().First().Close(true);
                Wait();
                check(opened.Count == 4 && window.StatusText.Contains("rete assente"), "installazione non riuscita: il motivo in basso");

                // finestra stretta: il riquadro lascia il posto alle stesse cartelle in cima al menu
                window.Width = 1000;
                Wait(); Wait();
                double PdfRight() => window.PdfGroupForChecks!.TranslatePoint(new Point(window.PdfGroupForChecks!.Bounds.Width, 0), window)!.Value.X;
                check(Shown() && PdfRight() < 960, $"finestra stretta: Modifica PDF si vede intero ({PdfRight():0})");
                save(window, "nastro-stretto-" + suffix);
                window.Width = 1366;
                Wait(); Wait();
                check(Shown() && PdfRight() < 1326 && window.MoveBoxForChecks.Count == 3 && window.MoveBoxForChecks[0].FindAncestorOfType<ScrollViewer>() is { } bar && bar.Extent.Width <= bar.Viewport.Width + 1,
                    $"a 1366 punti: riquadro Sposta e Modifica PDF ({PdfRight():0})");
                save(window, "nastro-1366-" + suffix);
            }
            finally
            {
                (settings.MarkReadOnSelect, settings.MoveTargets, settings.Conversations) = (markBefore, targetsBefore, conversationsBefore);
                (DockPdf.Find, DockPdf.Launch, DockPdf.Install, DockPdf.Folder) = (find, launch, install, folder);
                window.Close();
                pump();
                session.DisposeAsync().AsTask().Wait(3000);
            }
        }
    }
}
