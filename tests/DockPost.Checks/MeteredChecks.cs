using System;
using System.IO;
using System.Linq;
using System.Threading;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Media;
using DockPost.Editor;
using DockPost.Engine;
using DockPost.Mail;
using DockPost.Platform;
using DockPost.Views;

namespace DockPost.Checks
{
    /// <summary>Rete a consumo (non si scarica da soli senza averlo chiesto), Copia formato e Incolla valori.</summary>
    internal static class MeteredChecks
    {
        private static bool WaitFor(Func<bool> condition, int ms = 5000)
        {
            var until = DateTime.UtcNow.AddMilliseconds(ms);
            while (DateTime.UtcNow < until) { if (condition()) return true; Thread.Sleep(20); }
            return condition();
        }

        public static void Run(Action<bool, string> check, Func<string, string> tempFolder)
        {
            if (OperatingSystem.IsWindows())
            {
                check(!NetworkCost.Metered(0x1) && !NetworkCost.Metered(0), "costo della rete: senza limiti o sconosciuto, non è a consumo");
                check(NetworkCost.Metered(0x2) && NetworkCost.Metered(0x4) && NetworkCost.Metered(0x40002), "costo della rete: a pacchetto, a consumo e in roaming sono a consumo");
                if (Environment.GetEnvironmentVariable("CI") == null) check(NetworkCost.Read() != null, $"costo della rete: Windows risponde (0x{NetworkCost.Read():X})");
            }
            var folder = tempFolder("consumo");
            try
            {
                using var server = new InstantMailChecks.FakeImap(idle: true) { Mailbox = true, Count = 3 };
                var session = new MailSession(folder, new MemorySecretStore(), null);
                bool metered = true;
                var choice = MeteredChoice.Ask;
                var network = new MeteredNetwork(() => metered, () => choice);
                session.FollowNetwork(network);
                session.AddAccount(InstantMailChecks.AccountFor(server, "consumo"), "segreta");
                session.InstantMail = true;
                check(session.AutomaticHeld && network.NeedsAnswer && session.WatchedAccounts == 0, "rete a consumo senza una scelta: niente parte da solo, e c'è da chiedere");
                session.SyncAllAsync(CancellationToken.None).Wait(8000);
                Thread.Sleep(400);
                var inbox = session.Store.Folders("consumo").First(f => f.Kind == FolderKind.Inbox).Id;
                check(session.Store.Messages(inbox).Count == 3, "rete a consumo: Invia/Ricevi fatto a mano scarica l'elenco");
                check(!server.Saw(c => c.Contains("BODY.PEEK[]") || c.Contains("BODY[]")), "rete a consumo: i messaggi completi non si scaricano in sottofondo");
                choice = MeteredChoice.Hold;
                network.Refresh();
                check(session.AutomaticHeld && !network.NeedsAnswer && session.WatchedAccounts == 0, "scelto di non scaricare: resta fermo e non si chiede più");
                int changed = 0;
                network.Changed += () => changed++;
                choice = MeteredChoice.Download;
                network.Refresh();
                check(!session.AutomaticHeld && changed == 1 && session.WatchedAccounts == 1, "scelto di scaricare: la posta torna ad arrivare da sola");
                session.SyncAllAsync(CancellationToken.None).Wait(8000);
                check(WaitFor(() => server.Saw(c => c.Contains("BODY.PEEK[]") || c.Contains("BODY[]"))), "scelto di scaricare: anche i messaggi completi");
                choice = MeteredChoice.Hold;
                network.Refresh();
                check(session.AutomaticHeld && session.WatchedAccounts == 0, "scelta cambiata nelle Opzioni: vale subito");
                metered = false;
                network.Refresh();
                check(!session.AutomaticHeld && session.WatchedAccounts == 1, "rete normale: si scarica come sempre");
                session.DisposeAsync().AsTask().Wait(3000);
            }
            finally { try { Directory.Delete(folder, true); } catch { } }
        }

        public static void Windows(Action<bool, string> check, Action pump, Action<Window, string> save, string suffix)
        {
            Question(check, pump, save, suffix);
            Format(check, pump, save, suffix);
        }

        private static void Question(Action<bool, string> check, Action pump, Action<Window, string> save, string suffix)
        {
            var before = App.Settings.MeteredNetwork;
            var session = App.CreateSession(new StartOptions(true, Automatic: false));
            bool metered = false;
            App.Settings.MeteredNetwork = "Ask";
            var network = new MeteredNetwork(() => metered, () => App.Metered);
            session.FollowNetwork(network);
            var window = new MainWindow(session, new StartOptions(true, Automatic: false)) { Width = 1280, Height = 800 };
            try
            {
                void Network(bool on) { metered = on; network.Refresh(); for (int i = 0; i < 4; i++) pump(); }
                void Click(Button b) { b.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent)); network.Refresh(); for (int i = 0; i < 4; i++) pump(); }
                window.Show();
                pump();
                check(window.MeteredWindowForChecks == null && !window.MeteredBadgeForChecks, "rete normale: nessuna domanda");
                Network(true);
                check(window.MeteredWindowForChecks != null && window.MeteredBadgeForChecks, "rete a consumo: DockPost chiede, e in basso lo dice");
                save(window.MeteredWindowForChecks!, "rete-a-consumo-" + suffix);
                save(window, "rete-a-consumo-finestra-" + suffix);
                window.MeteredWindowForChecks!.Close();
                pump();
                network.Refresh();
                pump();
                check(App.Metered == MeteredChoice.Ask && window.MeteredWindowForChecks == null && session.AutomaticHeld, "chiusa senza scegliere: non insiste, e resta fermo");
                Network(false);
                Network(true);
                check(window.MeteredWindowForChecks != null, "collegandosi di nuovo a una rete a consumo: lo richiede");
                Click(window.MeteredWindowForChecks!.Hold);
                check(App.Settings.MeteredNetwork == "Hold" && window.MeteredWindowForChecks == null && window.MeteredBadgeForChecks, "Non scaricare: ricordato");
                Network(false);
                Network(true);
                check(window.MeteredWindowForChecks == null && window.MeteredBadgeForChecks, "la volta dopo non chiede più");
                App.Metered = MeteredChoice.Download;
                network.Refresh();
                for (int i = 0; i < 4; i++) pump();
                check(!window.MeteredBadgeForChecks && !session.AutomaticHeld, "Scarica sempre: riprende e il segno sparisce");
                window.ShowBackstage("options");
                pump();
                foreach (var scroll in Avalonia.VisualTree.VisualExtensions.GetVisualDescendants(window).OfType<ScrollViewer>().Where(s => s.Extent.Height > s.Viewport.Height + 200)) scroll.Offset = new Vector(0, 760);
                pump();
                save(window, "opzioni-consumo-" + suffix);
            }
            finally
            {
                window.Close();
                App.Settings.MeteredNetwork = before;
            }
        }

        private static void Until(System.Threading.Tasks.Task task, Action pump)
        {
            var end = DateTime.Now.AddSeconds(6);
            while (!task.IsCompleted && DateTime.Now < end) { pump(); Thread.Sleep(5); }
        }

        private static void Format(Action<bool, string> check, Action pump, Action<Window, string> save, string suffix)
        {
            var session = App.CreateSession(new StartOptions(true, Automatic: false));
            var window = new ComposeWindow(session, new Draft { AccountId = session.Accounts.Items[0].Id, Subject = "Offerta", Body = "Titolo importante\nTesto normale da cambiare\nUltima riga" }) { Width = 1000, Height = 700 };
            window.Show();
            pump();
            var composer = Avalonia.VisualTree.VisualExtensions.GetVisualDescendants(window).OfType<InlineComposer>().First();
            var editor = composer.EditorForChecks;
            void Press() { composer.CopyFormatForChecks.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent)); pump(); }
            void Select(int para, int from, int to) { editor.SetCaret(new Pos(para, from)); editor.SetCaret(new Pos(para, to), extend: true); }
            RunStyle Style(int para, int offset) => editor.Document.Paras[para].StyleAt(offset);

            var red = Color.Parse("#C00000");
            Select(0, 0, 17);
            editor.ApplyStyle(s => s with { Bold = true, Color = red, Size = 18 });
            editor.SetAlign(TextAlignment.Center);
            Press();
            check(editor.CopyingFormat && composer.CopyFormatForChecks.IsChecked == true, "Copia formato: acceso, in attesa della selezione");
            save(window, "copia-formato-" + suffix);

            // con il mouse, come lo usa una persona: si trascina su "normale"
            Point At(int para, int offset)
            {
                Select(para, offset, offset);
                for (double y = 2; y < editor.Bounds.Height; y += 4)
                    for (double x = 1; x < editor.Bounds.Width; x += 3)
                        if (editor.HitTest(new Point(x, y)) == new Pos(para, offset)) return editor.TranslatePoint(new Point(x, y), window)!.Value;
                return default;
            }
            var (a, b) = (At(1, 6), At(1, 13));
            window.MouseDown(a, MouseButton.Left);
            window.MouseMove(b, RawInputModifiers.LeftMouseButton);
            window.MouseUp(b, MouseButton.Left);
            pump();
            check(Style(1, 8) is { Bold: true, Size: 18 } s1 && s1.Color == red, $"Copia formato: la parola scelta con il mouse prende grassetto, colore e dimensione ({Style(1, 8)})");
            check(!Style(1, 3).Bold && !Style(1, 18).Bold && editor.Document.Paras[1].Align == TextAlignment.Left, "Copia formato: il resto della riga resta com'era");
            check(!editor.CopyingFormat && composer.CopyFormatForChecks.IsChecked != true, "Copia formato: vale una volta sola");
            editor.Undo();
            check(!Style(1, 8).Bold, "Copia formato: Ctrl+Z lo annulla");

            // doppio clic: più volte, fino a Esc; un paragrafo intero prende anche l'allineamento
            Select(0, 0, 17);
            Press(); Press();
            Select(1, 0, 25);
            editor.PasteFormat();
            Select(2, 0, 6);
            editor.PasteFormat();
            check(editor.CopyingFormat && Style(1, 5).Bold && Style(2, 3).Bold && !Style(2, 9).Bold, "Copia formato con il doppio clic: vale per più selezioni");
            check(editor.Document.Paras[1].Align == TextAlignment.Center && editor.Document.Paras[2].Align == TextAlignment.Left, "Copia formato: l'allineamento passa solo a un paragrafo intero");
            editor.Focus();
            window.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null);
            pump();
            check(!editor.CopyingFormat && window.IsVisible, "Copia formato: Esc lo spegne, e la finestra resta aperta");

            // Incolla valori: negli appunti c'è anche la versione formattata
            var data = new DataTransfer();
            var item = new DataTransferItem();
            item.Set(DataFormat.Text, "da Excel\r\n12,50");
            item.Set(DataFormat.CreateBytesPlatformFormat("HTML Format"), SignatureChecks.ClipboardHtml("<html><body><!--StartFragment--><b style='color:#00ff00'>da Excel</b><!--EndFragment--></body></html>"));
            data.Add(item);
            Until(window.Clipboard!.SetDataAsync(data), pump);
            editor.SetCaret(new Pos(2, 11));
            editor.Focus();
            window.KeyPress(Key.V, RawInputModifiers.Control | RawInputModifiers.Shift, PhysicalKey.V, null);
            for (int i = 0; i < 6; i++) { pump(); Thread.Sleep(5); }
            var text = editor.Document.ToPlainText();
            check(text.Contains("Ultima rigada Excel") && text.Contains("12,50"), $"Incolla valori (Ctrl+Maiusc+V): il testo arriva, con le sue righe ({text.Replace("\n", "/")})");
            check(Style(2, 15) == Style(2, 9), "Incolla valori: prende il formato del punto in cui si scrive");
            Until(editor.PasteAsync(), pump);
            check(editor.Document.Paras.Any(p => p.Runs.Any(r => r.Style.Color == Color.Parse("#00ff00"))), "Incolla normale: la formattazione arriva ancora");
            window.Close();
        }
    }
}
