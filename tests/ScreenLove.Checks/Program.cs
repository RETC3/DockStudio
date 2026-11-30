using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Validation;
using ScreenLove;
using DockStudio.Documents;
using ScreenLove.Editor;
using ScreenLove.Recording;
using UpdateInfo = DockStudio.Core.Updates.UpdateInfo;
using DockStudio.Core.Licensing;
using DockStudio.Core.Localization;
using DockStudio.Core.Suite;
using M = DockStudio.Imaging.Annotations;
using ScreenLove.Services;
using ScreenLove.Video;

namespace ScreenLove.Checks
{
    /// <summary>Esegue i controlli e stampa OK / ERRORE per ciascuno. Codice di uscita = numero di errori.</summary>
    internal static class Program
    {
        private static int _failures;
        private static string _dir = "";

        [STAThread]
        private static int Main(string[] args)
        {
            _dir = args.FirstOrDefault(a => !a.StartsWith("-")) ?? Path.Combine(Path.GetTempPath(), "ScreenLove.Checks");
            Directory.CreateDirectory(_dir);
            Console.OutputEncoding = System.Text.Encoding.UTF8;
            Console.WriteLine($"Cartella di lavoro: {_dir}\n");

            Section("Tasti rapidi", CheckHotkeys);
            Section("Impostazioni", CheckSettings);
            Section("Aggiornamenti", CheckUpdater);
            Section("Statistiche anonime", CheckUsageStats);
            Section("Segnalazioni degli errori", CheckErrorReports);
            Section("Scelta dell'installer su statistiche ed errori", CheckInstallerPrivacyChoice);
            Section("Suite: licenza", CheckLicense);
            Section("Lingue", CheckLanguages);
            Section("Suite: registro delle app", CheckSuiteRegistry);
            if (args.Contains("--online"))
                Section("Aggiornamenti: release vera su GitHub", () => RunOnDispatcher(CheckUpdaterOnlineAsync));
            var sample = SampleImage(900, 520);
            Section("Editor: maniglie delle annotazioni", CheckHandles);
            Section("Annotazioni nel modulo immagini (Skia)", CheckModelAnnotations);
            Section("Annotazioni: disegno Skia uguale a quello a schermo (WPF)", () => CheckAnnotationRendering(sample));
            Section("Effetti immagine", () => CheckEffects(sample));
            Section("Cattura a scorrimento: cucitura", CheckStitching);
            Section("Generatore di documenti", CheckDocuments);
            Section("Memoria dopo le catture", () => RunOnDispatcher(CheckMemoryAsync));
            bool skipVideo = args.Contains("--no-video");
            if (!skipVideo)
                Section("Video: registrazione, taglio, unione", () => RunOnDispatcher(CheckVideoAsync));
            if (!skipVideo)
                Section("Video: estrazione dell'audio", () => RunOnDispatcher(CheckAudioExtractionAsync));
            // Scarica il modello Whisper più piccolo (~60 MB) la prima volta.
            if (args.Contains("--speech"))
                Section("Video: trascrizione del parlato (Whisper)", () => RunOnDispatcher(CheckTranscriptionAsync));

            Console.WriteLine(_failures == 0 ? "\nTutti i controlli superati." : $"\n{_failures} controlli NON superati.");
            return _failures;
        }

        // ------------------------------------------------------------------ utilità

        private static void Section(string name, Action body)
        {
            Console.WriteLine($"== {name}");
            try { body(); }
            catch (Exception ex) { Check(false, "eccezione: " + ex.GetType().Name + ": " + ex.Message); }
            Console.WriteLine();
        }

        /// <summary>
        /// Esegue codice asincrono sul thread STA con un dispatcher WPF, come fa l'app
        /// (le API di montaggio video di Windows lo richiedono).
        /// </summary>
        private static void RunOnDispatcher(Func<Task> body)
        {
            Exception? error = null;
            var frame = new System.Windows.Threading.DispatcherFrame();
            System.Windows.Threading.Dispatcher.CurrentDispatcher.InvokeAsync(async () =>
            {
                try { await body(); }
                catch (Exception ex) { error = ex; }
                finally { frame.Continue = false; }
            });
            System.Windows.Threading.Dispatcher.PushFrame(frame);
            if (error != null)
            {
                Check(false, $"eccezione: {error.GetType().Name} 0x{error.HResult:X8}: {error.Message}");
                foreach (var line in (error.StackTrace ?? "").Split('\n').Where(l => l.Contains("ScreenLove")).Take(4))
                    Console.WriteLine("          " + line.Trim());
            }
        }

        private static void CheckHandles()
        {
            var box = new RectangleAnnotation { Rect = new Rect(10, 10, 100, 50) };
            Check(box.Handles.Length == 8, "rettangolo: 8 maniglie (angoli e lati)");

            var original = box.Clone();
            box.DragHandle(4, new Point(150, 90), false, original); // angolo in basso a destra
            Check(box.Rect == new Rect(10, 10, 140, 80), $"angolo: ridimensiona tenendo fermo l'angolo opposto ({box.Rect})");

            box = new RectangleAnnotation { Rect = new Rect(10, 10, 100, 50) };
            box.DragHandle(3, new Point(60, 999), false, box.Clone()); // lato destro
            Check(box.Rect == new Rect(10, 10, 50, 50), $"lato: cambia solo la larghezza ({box.Rect})");

            box = new RectangleAnnotation { Rect = new Rect(10, 10, 100, 50) };
            box.DragHandle(3, new Point(0, 30), false, box.Clone()); // oltre il lato opposto
            Check(box.Rect == new Rect(0, 10, 10, 50), $"lato oltre l'opposto: la forma si ribalta senza rompersi ({box.Rect})");

            box = new RectangleAnnotation { Rect = new Rect(0, 0, 100, 50) };
            box.DragHandle(4, new Point(300, 60), true, box.Clone()); // Maiusc: proporzioni
            Check(Math.Abs(box.Rect.Width / box.Rect.Height - 2) < 0.001, $"Maiusc sull'angolo: proporzioni mantenute ({box.Rect})");

            var blur = new BlurAnnotation { Rect = new Rect(0, 0, 40, 40) };
            blur.DragHandle(4, new Point(80, 60), false, blur.Clone());
            Check(blur.Rect == new Rect(0, 0, 80, 60), "sfocatura: si ridimensiona come il rettangolo");

            var arrow = new ArrowAnnotation { Start = new Point(0, 0), End = new Point(100, 0) };
            Check(arrow.Handles.Length == 2, "freccia: 2 maniglie (coda e punta)");
            arrow.DragHandle(1, new Point(50, 80), false, arrow.Clone());
            Check(arrow.Start == new Point(0, 0) && arrow.End == new Point(50, 80), "freccia: la punta si sposta, la coda resta");
            arrow.DragHandle(0, new Point(10, 82), true, arrow.Clone());
            Check(Math.Abs(arrow.Start.Y - 80) < 0.001, $"freccia con Maiusc: direzione a 45° ({arrow.Start})");

            Check(new TextAnnotation { Text = "x" }.Handles.Length == 0, "testo: nessuna maniglia (si sposta soltanto)");

            // Più spotlight: un'unica ombra, non una per spotlight.
            var white = BitmapSource.Create(120, 40, 96, 96, PixelFormats.Bgra32, null,
                Enumerable.Repeat((byte)255, 120 * 40 * 4).ToArray(), 120 * 4);
            var one = new EditorDocument(white);
            one.Items.Add(new SpotlightAnnotation { Rect = new Rect(5, 5, 20, 20) });
            var three = new EditorDocument(white);
            three.Items.Add(new SpotlightAnnotation { Rect = new Rect(5, 5, 20, 20) });
            three.Items.Add(new SpotlightAnnotation { Rect = new Rect(40, 5, 20, 20) });
            three.Items.Add(new SpotlightAnnotation { Rect = new Rect(75, 5, 20, 20) });
            var outOne = Pixel(one.Flatten(), 110, 35);
            var outThree = Pixel(three.Flatten(), 110, 35);
            var hole = Pixel(three.Flatten(), 50, 15);
            Check(outOne.r < 200 && outOne.r == outThree.r,
                $"3 spotlight scuriscono il resto come uno solo (fuori: {outOne.r} con uno, {outThree.r} con tre)");
            Check(hole.r == 255, $"dentro ogni spotlight l'immagine resta chiara ({hole.r})");
        }

        private static void Check(bool ok, string what)
        {
            Console.WriteLine($"  {(ok ? "OK    " : "ERRORE")}  {what}");
            if (!ok) _failures++;
        }

        private static (byte b, byte g, byte r, byte a) Pixel(BitmapSource img, int x, int y)
        {
            var px = new byte[4];
            ImageIO.Normalize(img).CopyPixels(new Int32Rect(x, y, 1, 1), px, 4, 0);
            return (px[0], px[1], px[2], px[3]);
        }

        /// <summary>Immagine di prova opaca con testo e forme, simile a una cattura.</summary>
        private static BitmapSource SampleImage(int w, int h)
        {
            var v = new DrawingVisual();
            using (var dc = v.RenderOpen())
            {
                dc.DrawRectangle(new SolidColorBrush(Color.FromRgb(0xF4, 0xF6, 0xF9)), null, new Rect(0, 0, w, h));
                dc.DrawRectangle(new SolidColorBrush(Color.FromRgb(0x1E, 0x88, 0xE5)), null, new Rect(0, 0, w, 60));
                dc.DrawRectangle(new SolidColorBrush(Color.FromRgb(0xFF, 0x3D, 0x7F)), null, new Rect(60, 120, 260, 160));
                var ft = new FormattedText("Finestra di prova ScreenLove", CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
                    new Typeface("Segoe UI"), 28, Brushes.Black, 1.0);
                dc.DrawText(ft, new Point(360, 160));
            }
            var rtb = new RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32);
            rtb.Render(v);
            return ImageIO.Normalize(rtb);
        }

        // ------------------------------------------------------------------ controlli

        /// <summary>
        /// Cinque catture come quelle vere (schermo intero, overlay aperto e chiuso, ritaglio, salvataggio):
        /// la memoria occupata deve tornare vicina a quella di partenza.
        /// </summary>
        private static async Task CheckMemoryAsync()
        {
            static (long priv, long ws) Mem()
            {
                using var p = System.Diagnostics.Process.GetCurrentProcess();
                return (p.PrivateMemorySize64 / (1024 * 1024), p.WorkingSet64 / (1024 * 1024));
            }
            static string Show((long priv, long ws) m) => $"{m.priv} MB privati, {m.ws} MB in uso";

            string folder = Path.Combine(_dir, "memoria");
            if (Directory.Exists(folder)) Directory.Delete(folder, true);
            var store = new CaptureStore(folder);

            GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect();
            await Task.Delay(300);
            var start = Mem();
            int screenMb = 0;

            for (int i = 0; i < 5; i++)
            {
                var shot = ScreenCapture.CaptureVirtualScreen(includeCursor: false);
                screenMb = shot.Width * shot.Height * 4 / (1024 * 1024);
                var overlay = new ScreenLove.Capture.CaptureOverlayWindow(shot,
                    WindowFinder.GetWindowRects(shot.Bounds), WindowFinder.GetMonitorRects(shot.Bounds));
                overlay.Show();
                await Task.Delay(350);
                overlay.Close();
                var crop = shot.Crop(new Int32Rect(0, 0, Math.Min(800, shot.Width), Math.Min(600, shot.Height)));
                store.SaveNew(crop);
                await Task.Delay(150);
            }
            await Task.Delay(500);
            var busy = Mem();

            MemoryRelief.Now();
            await Task.Delay(500);
            var after = Mem();

            Console.WriteLine($"          schermo: {screenMb} MB per istantanea");
            Console.WriteLine($"          prima:  {Show(start)}");
            Console.WriteLine($"          subito dopo 5 catture: {Show(busy)}");
            Console.WriteLine($"          dopo il riordino:      {Show(after)}");
            Check(after.priv - start.priv < Math.Max(60, screenMb * 2),
                $"dopo 5 catture la memoria privata torna vicina all'inizio (+{after.priv - start.priv} MB)");
            Check(store.Items.Count == 5 && store.Items.All(it => File.Exists(it.Path)), "le 5 catture sono salvate");
        }

        private static void CheckHotkeys()
        {
            foreach (var (action, text) in HotkeyBinding.Defaults)
            {
                var b = HotkeyBinding.Parse(text);
                Check(!b.IsEmpty && b.ToString() == text && b.VirtualKey != 0, $"{action}: \"{text}\" → {b.Display}");
            }
            var r = HotkeyBinding.Parse("Ctrl+Alt+R");
            Check(r.Modifiers == (ModifierKeys.Control | ModifierKeys.Alt) && r.Key == Key.R && r.VirtualKey == 0x52, "Ctrl+Alt+R: modificatori e codice tasto corretti");
            Check(HotkeyBinding.Parse("Shift+Snapshot").Display == "Maiusc+Stamp", "nomi italiani (Maiusc, Stamp)");
            Check(HotkeyBinding.Parse("").IsEmpty && HotkeyBinding.Parse(null).IsEmpty, "combinazione vuota = nessun tasto");
        }

        /// <summary>Con --online: legge l'ultima release pubblicata e ne scarica l'installer.</summary>
        private static async Task CheckUpdaterOnlineAsync()
        {
            using var http = new System.Net.Http.HttpClient();
            http.DefaultRequestHeaders.UserAgent.ParseAdd("ScreenLove-Checks");
            var json = await http.GetStringAsync("https://api.github.com/repos/RETC3/ScreenLove/releases/latest");

            // una copia "vecchia" (0.0.1) deve vedere la release come aggiornamento
            var u = Updater.Parse(json, new Version(0, 0, 1));
            Check(u != null, $"una versione 0.0.1 trova l'aggiornamento ({u?.Version})");
            Check(u?.SetupUrl != null, $"la release contiene l'installer ({u?.SetupName}, {u?.SetupSize / 1048576.0:N1} MB)");
            Check(Updater.Parse(json, Updater.CurrentVersion) == null || Updater.CurrentVersion < u!.Version,
                $"la versione in uso ({Updater.CurrentVersion}) non si aggiorna a sé stessa");
            if (u?.SetupUrl == null) return;

            var path = await Updater.DownloadSetupAsync(u, null);
            var info = new FileInfo(path);
            Check(info.Length == u.SetupSize, $"installer scaricato per intero ({info.Length:N0} byte)");
            var ver = System.Diagnostics.FileVersionInfo.GetVersionInfo(path);
            // Inno Setup riempie i campi della versione con spazi
            Check(ver.ProductName?.Trim() == "ScreenLove" && ver.ProductVersion?.Trim() == u.Version.ToString(),
                $"il file scaricato è l'installer di ScreenLove {ver.ProductVersion?.Trim()}");
            File.Delete(path);
        }

        private static void CheckUpdater()
        {
            var current = new Version(0, 1, 0);
            string Release(string tag, bool pre = false) =>
                "{\"tag_name\":\"" + tag + "\",\"prerelease\":" + (pre ? "true" : "false") + ",\"html_url\":\"https://github.com/RETC3/ScreenLove/releases/tag/" + tag + "\",\"body\":\"Novità\"," +
                "\"assets\":[{\"name\":\"ScreenLove-0.2.0-win-x64.zip\",\"browser_download_url\":\"https://github.com/RETC3/ScreenLove/releases/download/v0.2.0/z.zip\",\"size\":5}," +
                "{\"name\":\"ScreenLove-Setup-0.2.0.exe\",\"browser_download_url\":\"https://github.com/RETC3/ScreenLove/releases/download/v0.2.0/ScreenLove-Setup-0.2.0.exe\",\"size\":1234}]}";

            var u = Updater.Parse(Release("v0.2.0"), current);
            Check(u != null && u.Version == new Version(0, 2, 0), "v0.2.0 è più recente di 0.1.0");
            Check(u?.SetupName == "ScreenLove-Setup-0.2.0.exe" && u.SetupSize == 1234, "trova l'installer tra gli allegati (non lo zip)");
            Check(u?.Notes == "Novità", "legge le note della release");
            Check(Updater.Parse(Release("v0.1.0"), current) == null, "stessa versione: nessun aggiornamento");
            Check(Updater.Parse(Release("v0.0.9"), current) == null, "versione più vecchia: nessun aggiornamento");
            Check(Updater.Parse(Release("v0.3.0", pre: true), current) == null, "le pre-release vengono ignorate");
            Check(Updater.Parse(Release("nightly"), current) == null, "tag non numerico ignorato");
            Check(Updater.CurrentVersion.Major >= 0 && Updater.CurrentVersion.Revision == -1, $"versione corrente leggibile ({Updater.CurrentVersion})");

            // indirizzi da cui si accetta di scaricare ed eseguire l'installer
            Check(Updater.IsTrustedDownload(Updater.SiteUrl + "/download/ScreenLove-Setup-0.2.0.exe"), "download dal sito ammesso");
            Check(Updater.IsTrustedDownload(Updater.PagesUrl + "/download/ScreenLove-Setup-0.2.0.exe"), "download da screenlove.pages.dev ammesso");
            Check(Updater.IsTrustedDownload("https://github.com/RETC3/ScreenLove/releases/download/v0.2.0/ScreenLove-Setup-0.2.0.exe"), "download dalla release GitHub ammesso");
            Check(!Updater.IsTrustedDownload("https://example.com/ScreenLove-Setup-0.2.0.exe"), "download da altri siti rifiutato");
            Check(!Updater.IsTrustedDownload("https://screenlove.it.example.com/download/x.exe"), "dominio che imita il sito rifiutato");

            // impronta SHA-256: un file locale scaricato con l'impronta giusta e con una sbagliata
            var fake = Path.Combine(_dir, "ScreenLove-Setup-0.2.0.exe");
            File.WriteAllBytes(fake, System.Text.Encoding.ASCII.GetBytes("installer di prova"));
            var good = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(fake))).ToLowerInvariant();
            Environment.SetEnvironmentVariable("SCREENLOVE_UPDATE_FEED", Path.Combine(_dir, "feed.json"));
            try
            {
                UpdateInfo Info(string sha) => new(new Version(0, 2, 0), Updater.ReleasesPage, "", new Uri(fake).AbsoluteUri,
                    "ScreenLove-Setup-0.2.0.exe", new FileInfo(fake).Length, sha);
                var ok = Updater.DownloadSetupAsync(Info(good), null).GetAwaiter().GetResult();
                Check(File.Exists(ok), "impronta SHA-256 corretta: installer accettato");
                bool rejected = false;
                try { Updater.DownloadSetupAsync(Info(new string('0', 64)), null).GetAwaiter().GetResult(); }
                catch (IOException) { rejected = true; }
                Check(rejected && !Directory.GetFiles(Path.GetDirectoryName(ok)!, "*.part").Any(),
                    "impronta SHA-256 sbagliata: installer rifiutato e file parziale eliminato");
            }
            finally
            {
                Environment.SetEnvironmentVariable("SCREENLOVE_UPDATE_FEED", null);
            }
        }

        private static void CheckUsageStats()
        {
            var s = new AppSettings();
            Check(!s.PrivacyChoiceMade && !s.SendUsageStats && !s.SendErrorReports && s.InstallId == null,
                "predefinito: nessuna scelta, statistiche ed errori spenti, nessun codice");
            var id = UsageStats.EnsureInstallId(s);
            Check(UsageStats.IsValidId(id) && s.InstallId == id, $"codice casuale di 32 cifre esadecimali ({id})");
            Check(UsageStats.EnsureInstallId(s) == id, "il codice resta lo stesso");
            Check(UsageStats.EnsureInstallId(new AppSettings()) != id, "ogni installazione ha un codice diverso");
            s.InstallId = "non-valido";
            Check(UsageStats.IsValidId(UsageStats.EnsureInstallId(s)), "codice non valido sostituito");

            using (var doc = System.Text.Json.JsonDocument.Parse(UsageStats.BuildPing(id, new Version(0, 6, 0), "arm64", installed: false, minutes: 42)))
            {
                var names = doc.RootElement.EnumerateObject().Select(p => p.Name).OrderBy(n => n).ToArray();
                Check(string.Join(",", names) == "app,arch,id,kind,minutes,version", "il ping contiene solo app, id, versione, architettura, tipo e minuti");
                Check(doc.RootElement.GetProperty("version").GetString() == "0.6.0"
                      && doc.RootElement.GetProperty("kind").GetString() == "portable"
                      && doc.RootElement.GetProperty("arch").GetString() == "arm64"
                      && doc.RootElement.GetProperty("minutes").GetInt32() == 42
                      && doc.RootElement.GetProperty("app").GetString() == "screenlove", "valori del ping corretti");
            }

            // tempo di utilizzo: si conta solo con le statistiche scelte, fino a un tetto
            var undecided = new AppSettings { SendUsageStats = true };
            Check(!UsageStats.AddUsageMinute(undecided) && undecided.UsageMinutes == 0, "minuti: nessun conteggio finché l'utente non ha scelto");
            var counting = new AppSettings { PrivacyChoiceMade = true, SendUsageStats = true };
            UsageStats.AddUsageMinute(counting);
            UsageStats.AddUsageMinute(counting);
            Check(counting.UsageMinutes == 2, "minuti: contati con le statistiche scelte");
            counting.UsageMinutes = DockStudio.Core.Updates.UsageStats.MaxPendingMinutes;
            Check(!UsageStats.AddUsageMinute(counting), "minuti: si fermano al tetto di una settimana");

            WithLocalServer("SCREENLOVE_STATS_URL", "/api/ping", receive =>
            {
                var undecidedOn = new AppSettings { SendUsageStats = true };
                Check(receive(() => UsageStats.SendAsync(undecidedOn)) == null && undecidedOn.InstallId == null,
                    "scelta non fatta: nessun invio anche con l'opzione attiva (come chi aggiorna dalla 0.5.0)");
                var off = new AppSettings { PrivacyChoiceMade = true, SendUsageStats = false };
                Check(receive(() => UsageStats.SendAsync(off)) == null && off.InstallId == null, "statistiche non scelte: nessun invio e nessun codice");
                var noUpdates = new AppSettings { PrivacyChoiceMade = true, SendUsageStats = true, CheckForUpdates = false };
                Check(receive(() => UsageStats.SendAsync(noUpdates)) == null, "aggiornamenti disattivati: nessun invio");

                var on = new AppSettings { PrivacyChoiceMade = true, SendUsageStats = true, UsageMinutes = 37 };
                var request = receive(() => UsageStats.SendAsync(on)) ?? "";
                Check(request.StartsWith("POST /api/ping ", StringComparison.Ordinal) && on.InstallId != null
                      && request.Contains("\"id\":\"" + on.InstallId + "\"") && request.Contains("\"version\":\"" + Updater.CurrentVersion.ToString(3) + "\"")
                      && request.Contains("\"minutes\":37"),
                    "statistiche scelte: un POST con codice, versione e minuti");
                Check(on.UsageMinutes == 0, "minuti azzerati dopo l'invio riuscito");
            });

            var nobody = new AppSettings { PrivacyChoiceMade = true, SendUsageStats = true, UsageMinutes = 5 };
            Environment.SetEnvironmentVariable("SCREENLOVE_STATS_URL", "http://127.0.0.1:9/api/ping");
            try { Check(!UsageStats.SendAsync(nobody).GetAwaiter().GetResult() && nobody.UsageMinutes == 5, "sito irraggiungibile: nessun errore e i minuti restano per il prossimo invio"); }
            finally { Environment.SetEnvironmentVariable("SCREENLOVE_STATS_URL", null); }
        }

        private static void CheckErrorReports()
        {
            Exception sample;
            try
            {
                try { throw new IOException(@"Impossibile aprire C:\Users\mario\Desktop\segreto.png"); }
                catch (Exception inner) { throw new InvalidOperationException("Salvataggio non riuscito per mario", inner); }
            }
            catch (Exception ex) { sample = ex; }

            var dirty = "   at ScreenLove.App.Save(String path) in C:\\dev\\ScreenLove\\src\\App.cs:line 42\n"
                        + "   at ScreenLove.Store.Load() in /Users/mario/src/Store.cs:line 7\n"
                        + "   at X.Y(C:\\Users\\mario\\foto.png)";
            var clean = DockStudio.Core.Updates.ErrorReports.CleanStack(dirty);
            Check(!clean.Contains("mario") && !clean.Contains(":line") && !clean.Contains("dev\\ScreenLove")
                  && clean.Contains("at ScreenLove.App.Save(String path)") && clean.Contains("<percorso>"),
                "punti del codice ripuliti: niente percorsi, file sorgente e numeri di riga");

            var json = DockStudio.Core.Updates.ErrorReports.BuildReport("screenlove", sample, new Version(0, 6, 0), "x64", "windows 10.0.19045", fatal: true);
            using (var doc = System.Text.Json.JsonDocument.Parse(json))
            {
                var names = doc.RootElement.EnumerateObject().Select(p => p.Name).OrderBy(n => n).ToArray();
                Check(string.Join(",", names) == "app,arch,fatal,os,stack,type,version", "la segnalazione contiene solo app, versione, architettura, sistema, tipo, punti del codice e chiusura");
                Check(doc.RootElement.GetProperty("type").GetString() == "System.InvalidOperationException ← System.IO.IOException"
                      && doc.RootElement.GetProperty("fatal").GetBoolean(), "tipo dell'errore e degli errori interni");
                Check(!json.Contains("mario") && !json.Contains("segreto") && !json.Contains("Salvataggio"),
                    "nessun messaggio dell'errore, nome utente o nome di file");
                Check(!json.Contains("\"id\""), "nessun codice dell'installazione");
            }
            Check(System.Text.RegularExpressions.Regex.IsMatch(DockStudio.Core.Updates.ErrorReports.OperatingSystem, @"^windows \d+\.\d+\.\d+$"),
                $"sistema: {DockStudio.Core.Updates.ErrorReports.OperatingSystem}");

            WithLocalServer("SCREENLOVE_ERRORS_URL", "/api/errore", receive =>
            {
                Check(receive(() => ErrorReports.SendAsync(new AppSettings { SendErrorReports = true }, sample)) == null,
                    "scelta non fatta: nessuna segnalazione");
                Check(receive(() => ErrorReports.SendAsync(new AppSettings { PrivacyChoiceMade = true, SendUsageStats = true }, sample)) == null,
                    "segnalazioni non scelte: nessun invio (anche con le statistiche scelte)");
                var on = new AppSettings { PrivacyChoiceMade = true, SendErrorReports = true };
                var request = receive(() => ErrorReports.SendAsync(on, sample)) ?? "";
                Check(request.StartsWith("POST /api/errore ", StringComparison.Ordinal) && request.Contains("InvalidOperationException")
                      && !request.Contains("mario"), "segnalazioni scelte: un POST con l'errore ripulito");
                Check(receive(() => ErrorReports.SendAsync(on, sample)) == null, "lo stesso errore si segnala una volta sola per avvio");
            });
        }

        private static void CheckInstallerPrivacyChoice()
        {
            var identity = Updater.Identity with { Name = "ScreenLoveChecks" };
            DockStudio.Core.Windows.InstallerPrivacyChoice.Take(identity); // pulizia di prove precedenti
            Check(DockStudio.Core.Windows.InstallerPrivacyChoice.Take(identity) == null, "senza installer: nessuna scelta");
            DockStudio.Core.Windows.InstallerPrivacyChoice.Write(identity, new(UsageStats: false, ErrorReports: true));
            var choice = DockStudio.Core.Windows.InstallerPrivacyChoice.Take(identity);
            Check(choice is { UsageStats: false, ErrorReports: true }, "scelta dell'installer letta dal registro");
            Check(DockStudio.Core.Windows.InstallerPrivacyChoice.Take(identity) == null
                  && Microsoft.Win32.Registry.CurrentUser.OpenSubKey(DockStudio.Core.Windows.InstallerPrivacyChoice.KeyPath(identity)) == null,
                "dopo la lettura la chiave viene cancellata");
            Microsoft.Win32.Registry.CurrentUser.DeleteSubKeyTree(@"Software\ScreenLoveChecks", throwOnMissingSubKey: false);
        }

        /// <summary>
        /// Piccolo server HTTP locale per le prove di invio: la variabile d'ambiente indica all'app dove mandare
        /// la richiesta; receive esegue l'invio e restituisce la richiesta ricevuta (o null se non arriva nulla).
        /// </summary>
        private static void WithLocalServer(string envVar, string path, Action<Func<Func<Task<bool>>, string?>> body)
        {
            var listener = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, 0);
            listener.Start();
            int port = ((System.Net.IPEndPoint)listener.LocalEndpoint).Port;
            Environment.SetEnvironmentVariable(envVar, $"http://127.0.0.1:{port}{path}");
            try
            {
                // un'attesa di connessione rimasta aperta (nessun invio) serve alla prova successiva
                Task<System.Net.Sockets.TcpClient>? pending = null;
                string? Receive(Func<Task<bool>> send)
                {
                    var accept = pending ??= listener.AcceptTcpClientAsync();
                    var sending = send();
                    if (!accept.Wait(TimeSpan.FromSeconds(1)))
                    {
                        sending.GetAwaiter().GetResult();
                        return null;
                    }
                    pending = null;
                    using var client = accept.Result;
                    var stream = client.GetStream();
                    var buf = new byte[8192];
                    var text = new System.Text.StringBuilder();
                    stream.ReadTimeout = 3000;
                    while (true)
                    {
                        int n = stream.Read(buf, 0, buf.Length);
                        if (n <= 0) break;
                        text.Append(System.Text.Encoding.UTF8.GetString(buf, 0, n));
                        var raw = text.ToString();
                        int head = raw.IndexOf("\r\n\r\n", StringComparison.Ordinal);
                        var len = System.Text.RegularExpressions.Regex.Match(raw, @"Content-Length:\s*(\d+)", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
                        if (head >= 0 && len.Success && System.Text.Encoding.UTF8.GetByteCount(raw[(head + 4)..]) >= int.Parse(len.Groups[1].Value)) break;
                    }
                    var reply = System.Text.Encoding.ASCII.GetBytes("HTTP/1.1 204 No Content\r\nConnection: close\r\n\r\n");
                    stream.Write(reply, 0, reply.Length);
                    sending.GetAwaiter().GetResult();
                    return text.ToString();
                }

                body(Receive);
            }
            finally
            {
                Environment.SetEnvironmentVariable(envVar, null);
                try { listener.Stop(); } catch { }
            }
        }

        private static void CheckLicense()
        {
            var (priv, pub) = LicenseFile.CreateKeyPair();
            var today = new DateTime(2027, 6, 1);
            var mgr = new LicenseManager("ScreenLove", pub, () => today);
            var info = new LicenseInfo
            {
                Id = LicenseFile.NewId(), Licensee = "Prova Srl", Seats = 5,
                Issued = new DateTime(2027, 1, 1), Expires = new DateTime(2027, 12, 31),
            };
            var text = LicenseFile.Sign(info, priv);

            var ok = mgr.Evaluate(text);
            Check(ok.Status == LicenseStatus.Valid && ok.Edition == Edition.Business && ok.Info!.Licensee == "Prova Srl" && ok.Info.Seats == 5,
                $"licenza firmata valida ({ok.Info?.Id})");
            Check(System.Text.RegularExpressions.Regex.IsMatch(info.Id, "^DS(-[A-HJ-NP-Z2-9]{4}){3}$"), "codice della licenza leggibile");

            // Cambiare l'intestatario dentro il file rompe la firma.
            var tampered = text.Replace(text.Split('"')[5], Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes(
                System.Text.Encoding.UTF8.GetString(Convert.FromBase64String(text.Split('"')[5])).Replace("\"seats\":5", "\"seats\":500"))));
            Check(tampered != text && mgr.Evaluate(tampered).Status == LicenseStatus.Invalid, "licenza modificata a mano: rifiutata");

            var (otherPriv, _) = LicenseFile.CreateKeyPair();
            Check(mgr.Evaluate(LicenseFile.Sign(info, otherPriv)).Status == LicenseStatus.Invalid, "licenza firmata con un'altra chiave: rifiutata");
            Check(mgr.Evaluate("non è una licenza").Status == LicenseStatus.Invalid, "file rovinato: rifiutato senza errori");

            var late = new LicenseManager("ScreenLove", pub, () => new DateTime(2028, 1, 1)).Evaluate(text);
            Check(late.Status == LicenseStatus.Expired && late.Edition == Edition.Free, "licenza scaduta: si torna alla versione gratuita");
            Check(new LicenseManager("ScreenLove", pub, () => new DateTime(2027, 12, 31)).Evaluate(text).Status == LicenseStatus.Valid,
                "l'ultimo giorno la licenza vale ancora");
            Check(mgr.Evaluate(LicenseFile.Sign(info with { Expires = null }, priv)).Status == LicenseStatus.Valid, "licenza senza scadenza valida");
            Check(mgr.Evaluate(LicenseFile.Sign(info with { Apps = new[] { "DockPDF" } }, priv)).Status == LicenseStatus.OtherApp,
                "licenza per un'altra app: non vale per ScreenLove");
            Check(mgr.Evaluate(LicenseFile.Sign(info with { Apps = new[] { "dockpdf", "screenlove" } }, priv)).Status == LicenseStatus.Valid,
                "licenza per più app, ScreenLove compresa");

            // Installazione nella cartella della suite (cartella di prova).
            var folder = Path.Combine(Path.GetTempPath(), "dockstudio-checks-" + Guid.NewGuid().ToString("N"));
            Environment.SetEnvironmentVariable("DOCKSTUDIO_SUITE_FOLDER", folder);
            try
            {
                Check(mgr.Check().Status == LicenseStatus.None && mgr.Check().Edition == Edition.Free, "senza file: versione gratuita");
                Check(mgr.Install("falsa").Status == LicenseStatus.Invalid && !Directory.Exists(folder), "licenza non valida: non viene installata");
                Check(mgr.Install(text).Status == LicenseStatus.Valid && mgr.Check().Status == LicenseStatus.Valid, "licenza installata e ritrovata");
            }
            finally
            {
                Environment.SetEnvironmentVariable("DOCKSTUDIO_SUITE_FOLDER", null);
                try { Directory.Delete(folder, true); } catch { }
            }

            Check(LicenseKeys.PublicKeyPem.StartsWith("-----BEGIN PUBLIC KEY-----")
                  && LicenseFile.Verify(text, LicenseKeys.PublicKeyPem) == null, "chiave pubblica vera presente (e diversa da quella di prova)");
        }

        private static void CheckLanguages()
        {
            var core = CoreText.Strings;
            var problems = core.Problems();
            Check(problems.Count == 0, "testi del nucleo: italiano e inglese hanno le stesse chiavi e gli stessi segnaposto"
                                       + (problems.Count > 0 ? " — " + string.Join("; ", problems) : ""));
            Check(core.Catalog("it").Count >= 10, $"testi del nucleo in italiano ({core.Catalog("it").Count})");

            Check(Languages.Detect(new CultureInfo("it-IT")) == "it" && Languages.Detect(new CultureInfo("it-CH")) == "it", "sistema in italiano: italiano");
            Check(Languages.Detect(new CultureInfo("en-GB")) == "en" && Languages.Detect(new CultureInfo("de-DE")) == "en", "altre lingue di sistema: inglese");

            var before = Languages.Current;
            try
            {
                Languages.Set("en");
                Check(core.Format("updates.noReleases", "ScreenLove") == "No versions of ScreenLove have been published yet.", "testo in inglese con segnaposto");
                Check(core.Format("updates.incomplete", 1234567L, 2000000L) == "Incomplete download (1,234,567 of 2,000,000 bytes).", "numeri nel formato inglese");
                Languages.Set("it");
                Check(core.Format("updates.incomplete", 1234567L, 2000000L) == "Download incompleto (1.234.567 di 2.000.000 byte).", "numeri nel formato italiano");
                Languages.Set("xx");
                Check(Languages.Supported.ContainsKey(Languages.Current), "lingua sconosciuta: si usa quella di sistema");

                var test = new DockStudio.Core.Localization.Localizer(new Dictionary<string, Dictionary<string, string>>
                {
                    ["it"] = new() { ["a"] = "Ciao {0}", ["b"] = "Solo italiano", ["c"] = "{0} e {1}" },
                    ["en"] = new() { ["a"] = "Hello {0}", ["c"] = "{0} only", ["z"] = "extra" },
                });
                Check(test.Get("b", "en") == "Solo italiano", "traduzione mancante: si mostra l'italiano");
                Check(test.Get("nessuna", "en") == "nessuna", "testo inesistente: si mostra la chiave, senza errori");
                var p = test.Problems();
                Check(p.Any(x => x.Contains("manca \"b\"")) && p.Any(x => x.Contains("\"z\"")) && p.Any(x => x.Contains("segnaposto diversi in \"c\"")),
                    "il controllo trova chiavi mancanti, chiavi in più e segnaposto diversi");
            }
            finally
            {
                Languages.Set(before);
            }
        }

        private static void CheckSuiteRegistry()
        {
            var folder = Path.Combine(Path.GetTempPath(), "dockstudio-checks-" + Guid.NewGuid().ToString("N"));
            try
            {
                var exe = Path.Combine(folder, "ScreenLove.exe");
                var other = Path.Combine(folder, "DockPDF.exe");
                Directory.CreateDirectory(folder);
                File.WriteAllText(exe, "");
                File.WriteAllText(other, "");
                var reg = new SuiteRegistry(folder);

                Check(reg.Installed().Count == 0, "registro vuoto all'inizio");
                Check(reg.Register("ScreenLove", new Version(0, 5, 0), exe) && reg.Register("DockPDF", new Version(1, 0, 0), other), "due app iscritte");
                reg.Register("ScreenLove", new Version(0, 6, 0), exe);
                var apps = reg.Installed();
                Check(apps.Count == 2 && reg.Find("screenlove")?.Version == "0.6.0", "nuova iscrizione: la voce si aggiorna, non si duplica");
                Check(reg.Find("ScreenLove")!.Platform == "windows", "piattaforma registrata");

                File.Delete(other);
                Check(reg.Installed().Count == 1 && reg.Find("DockPDF") == null, "app il cui eseguibile non c'è più: ignorata");
                Check(reg.Unregister("ScreenLove") && reg.Installed().Count == 0, "disiscrizione");

                File.WriteAllText(reg.FilePath, "{ rovinato");
                Check(reg.Installed().Count == 0 && reg.Register("ScreenLove", new Version(0, 5, 0), exe) && reg.Installed().Count == 1,
                    "registro rovinato: si riparte senza errori");

                // Più app che si iscrivono insieme non si cancellano a vicenda.
                var names = Enumerable.Range(0, 8).Select(i => "App" + i).ToArray();
                foreach (var n in names) File.WriteAllText(Path.Combine(folder, n + ".exe"), "");
                System.Threading.Tasks.Parallel.ForEach(names, n => new SuiteRegistry(folder).Register(n, new Version(1, 0, 0), Path.Combine(folder, n + ".exe")));
                Check(reg.Installed().Count == 9, $"8 iscrizioni contemporanee: nessuna persa ({reg.Installed().Count - 1}/8)");
            }
            finally
            {
                try { Directory.Delete(folder, true); } catch { }
            }
        }

        /// <summary>Le stesse prove delle maniglie, sul modello del modulo immagini (quello che userà Avalonia).</summary>
        private static void CheckModelAnnotations()
        {
            static SkiaSharp.SKRect R(float x, float y, float w, float h) => SkiaSharp.SKRect.Create(x, y, w, h);
            static SkiaSharp.SKPoint P(float x, float y) => new(x, y);

            var box = new M.RectangleAnnotation { Rect = R(10, 10, 100, 50) };
            Check(box.Handles.Length == 8, "rettangolo: 8 maniglie");
            box.DragHandle(4, P(150, 90), false, box.Clone());
            Check(box.Rect == R(10, 10, 140, 80), $"angolo: ridimensiona tenendo fermo l'angolo opposto ({box.Rect})");
            box = new M.RectangleAnnotation { Rect = R(10, 10, 100, 50) };
            box.DragHandle(3, P(0, 30), false, box.Clone());
            Check(box.Rect == R(0, 10, 10, 50), $"lato oltre l'opposto: la forma si ribalta senza rompersi ({box.Rect})");
            box = new M.RectangleAnnotation { Rect = R(0, 0, 100, 50) };
            box.DragHandle(4, P(300, 60), true, box.Clone());
            Check(Math.Abs(box.Rect.Width / box.Rect.Height - 2) < 0.001, $"Maiusc sull'angolo: proporzioni mantenute ({box.Rect})");

            var arrow = new M.ArrowAnnotation { Start = P(0, 0), End = P(100, 0) };
            arrow.DragHandle(1, P(50, 80), false, arrow.Clone());
            Check(arrow.Start == P(0, 0) && arrow.End == P(50, 80), "freccia: la punta si sposta, la coda resta");
            arrow.DragHandle(0, P(10, 82), true, arrow.Clone());
            Check(Math.Abs(arrow.Start.Y - 80) < 0.01, $"freccia con Maiusc: direzione a 45° ({arrow.Start})");
            var line = new M.ArrowAnnotation { Start = P(0, 0), End = P(100, 0), Thickness = 4 };
            Check(line.HitTest(P(50, 3)) && !line.HitTest(P(50, 40)), "freccia: si seleziona cliccando sulla linea");

            var drawn = new M.EllipseAnnotation();
            drawn.Drag(P(50, 50), P(10, 30), constrain: false);
            Check(drawn.Rect == R(10, 30, 40, 20), $"disegno all'indietro: rettangolo corretto ({drawn.Rect})");
            drawn.Drag(P(0, 0), P(30, 10), constrain: true);
            Check(drawn.Rect == R(0, 0, 30, 30), "Maiusc mentre si disegna: quadrato");
            var frame = new M.RectangleAnnotation { Rect = R(0, 0, 100, 100), Thickness = 4 };
            Check(frame.HitTest(P(1, 50)) && !frame.HitTest(P(50, 50)), "rettangolo: si seleziona dal bordo, non dal centro");

            var text = new M.TextAnnotation { Text = "Prova", FontSize = 24, Position = P(10, 10) };
            var one = text.Bounds;
            text.Text = "Prova\nsu due righe";
            Check(one.Width > 30 && one.Height > 24 && text.Bounds.Height > one.Height * 1.9,
                $"testo: misure ({one.Width:0}×{one.Height:0}) e testo su più righe");

            // Documento: ritaglio, spotlight, pixelatura.
            using var white = DockStudio.Imaging.Pixels.Render(120, 40, c => c.Clear(SkiaSharp.SKColors.White));
            using var doc = new M.AnnotatedImage(white.Copy());
            using (var cut = doc.Crop(new SkiaSharp.SKRectI(-10, -10, 30, 20)))
                Check(cut.Width == 30 && cut.Height == 20, "ritaglio: la zona fuori dall'immagine viene tagliata");
            doc.Items.Add(new M.SpotlightAnnotation { Rect = R(5, 5, 20, 20) });
            doc.Items.Add(new M.SpotlightAnnotation { Rect = R(40, 5, 20, 20) });
            using (var flat = doc.Flatten())
            {
                var outside = flat.GetPixel(110, 35);
                var hole = flat.GetPixel(50, 15);
                Check(outside.Red < 200 && hole.Red == 255, $"2 spotlight: un'unica ombra ({outside.Red}), dentro resta chiaro ({hole.Red})");
            }

            using var striped = DockStudio.Imaging.Pixels.Render(40, 40, c =>
            {
                c.Clear(SkiaSharp.SKColors.White);
                using var black = new SkiaSharp.SKPaint { Color = SkiaSharp.SKColors.Black };
                for (int x = 0; x < 40; x += 2) c.DrawRect(x, 0, 1, 40, black);
            });
            using var stripes = new M.AnnotatedImage(striped.Copy());
            using (var px = stripes.Pixelate(new SkiaSharp.SKRectI(0, 0, 40, 40), 10, out var placed))
            {
                var a = px!.GetPixel(0, 0);
                var b = px.GetPixel(1, 0);
                Check(placed.Width == 40 && a == b && a.Red > 100 && a.Red < 155, $"pixelatura: a blocchi, colore medio ({a.Red})");
            }
        }

        /// <summary>
        /// Lo stesso documento con tutti i tipi di annotazione, disegnato da WPF (come a schermo nell'editor) e da
        /// Skia (come viene salvato): le differenze devono restare sui bordi sfumati, mai su intere forme.
        /// </summary>
        private static void CheckAnnotationRendering(BitmapSource sample)
        {
            var doc = new EditorDocument(sample);
            var red = Color.FromRgb(0xE5, 0x39, 0x35);
            var blue = Color.FromRgb(0x1E, 0x88, 0xE5);
            doc.Items.Add(new BlurAnnotation { Rect = new Rect(380, 150, 260, 50), Thickness = 4 });
            doc.Items.Add(new HighlightAnnotation { Rect = new Rect(60, 320, 300, 40), Color = Color.FromRgb(0xFF, 0xEB, 0x3B) });
            doc.Items.Add(new SpotlightAnnotation { Rect = new Rect(40, 100, 300, 200) });
            doc.Items.Add(new RectangleAnnotation { Rect = new Rect(50, 110, 280, 180), Color = red, Thickness = 4 });
            doc.Items.Add(new EllipseAnnotation { Rect = new Rect(600, 300, 180, 120), Color = blue, Thickness = 6 });
            doc.Items.Add(new ArrowAnnotation { Start = new Point(700, 120), End = new Point(520, 260), Color = red, Thickness = 5 });
            doc.Items.Add(new TextAnnotation { Position = new Point(420, 420), Text = "Clicca qui", FontSize = 32, Color = red });
            doc.Items.Add(new StepAnnotation { Center = new Point(90, 440), Number = 3, Color = blue, Thickness = 4 });
            doc.Items.Add(new StepAnnotation { Center = new Point(160, 440), Number = 12, Color = Color.FromRgb(0xFF, 0xEB, 0x3B), Thickness = 4 });

            var wpf = ImageIO.Normalize(doc.FlattenWithWpf());
            var skia = ImageIO.Normalize(doc.Flatten());
            int w = wpf.PixelWidth, h = wpf.PixelHeight, stride = w * 4;
            var a = new byte[stride * h];
            var b = new byte[stride * h];
            wpf.CopyPixels(a, stride, 0);
            skia.CopyPixels(b, stride, 0);

            int strong = 0, any = 0;
            var diff = new byte[stride * h];
            for (int i = 0; i < a.Length; i += 4)
            {
                int d = Math.Max(Math.Abs(a[i] - b[i]), Math.Max(Math.Abs(a[i + 1] - b[i + 1]), Math.Abs(a[i + 2] - b[i + 2])));
                if (d > 8) any++;
                if (d > 96) strong++;
                byte v = (byte)Math.Min(255, d * 3);
                diff[i] = diff[i + 1] = (byte)(255 - v);
                diff[i + 2] = 255;
                diff[i + 3] = 255;
            }
            ImageIO.Save(wpf, Path.Combine(_dir, "annotazioni-wpf.png"));
            ImageIO.Save(skia, Path.Combine(_dir, "annotazioni-skia.png"));
            ImageIO.Save(BitmapSource.Create(w, h, 96, 96, PixelFormats.Bgra32, null, diff, stride), Path.Combine(_dir, "annotazioni-differenze.png"));

            double total = (double)w * h;
            Check(skia.PixelWidth == w && skia.PixelHeight == h, "stessa dimensione");
            Check(any / total < 0.03, $"pixel diversi (oltre 8/255): {any / total:P2}, solo bordi sfumati");
            Check(strong / total < 0.004, $"pixel molto diversi (oltre 96/255): {strong / total:P2}");

            // Zone piene: identiche (o quasi) nei due disegni.
            foreach (var (x, y, what) in new[] { (200, 200, "dentro lo spotlight"), (800, 60, "ombra dello spotlight"), (100, 340, "evidenziatore"), (80, 450, "centro del passaggio") })
            {
                var pa = Pixel(wpf, x, y);
                var pb = Pixel(skia, x, y);
                int d = Math.Max(Math.Abs(pa.r - pb.r), Math.Max(Math.Abs(pa.g - pb.g), Math.Abs(pa.b - pb.b)));
                Check(d <= 3, $"{what}: stesso colore (scarto {d})");
            }
        }

        private static void CheckSettings()
        {
            var s = new AppSettings { WatermarkText = "Prova", RecordFps = 60 };
            s.SetHotkey(HotkeyAction.Video, HotkeyBinding.Parse("Ctrl+Shift+V"));
            var c = s.Clone();
            Check(c.WatermarkText == "Prova" && c.RecordFps == 60, "Clone copia i valori");
            Check(!new AppSettings().WorkspacePreview, "anteprima nella finestra delle catture: spenta di base");
            Check(new AppSettings { WorkspacePreview = true }.Clone().WorkspacePreview, "anteprima: l'impostazione si conserva");
            Check(c.GetHotkey(HotkeyAction.Video).ToString() == "Ctrl+Shift+V", "Clone copia i tasti rapidi");
            Check(c.GetHotkey(HotkeyAction.Region).ToString() == "Snapshot", "tasto non personalizzato = predefinito");
            c.WatermarkText = "Altro";
            Check(s.WatermarkText == "Prova", "la copia è indipendente dall'originale");
            var t = new AppSettings();
            t.CopyFrom(c);
            Check(t.WatermarkText == "Altro" && t.GetHotkey(HotkeyAction.Video).ToString() == "Ctrl+Shift+V", "CopyFrom applica i valori salvati");
        }

        private static void CheckEffects(BitmapSource img)
        {
            int w = img.PixelWidth, h = img.PixelHeight;

            var round = ImageEffects.RoundCorners(img, 12);
            Check(round.PixelWidth == w && Pixel(round, 0, 0).a == 0 && Pixel(round, w / 2, h / 2).a == 255,
                "Angoli arrotondati: angolo trasparente, centro opaco, stessa dimensione");

            var border = ImageEffects.AddBorder(img, 5, Color.FromRgb(0xE5, 0x39, 0x35));
            var bp = Pixel(border, 2, 2);
            Check(border.PixelWidth == w + 10 && border.PixelHeight == h + 10 && bp.r == 0xE5 && bp.g == 0x39 && bp.b == 0x35,
                "Bordo: +5 px per lato nel colore scelto");

            var shadow = ImageEffects.AddShadow(img);
            var sp = Pixel(shadow, shadow.PixelWidth - 20, shadow.PixelHeight - 20);
            Check(shadow.PixelWidth > w + 20 && Pixel(shadow, 0, 0).a == 0 && sp.a > 0,
                $"Ombra: immagine allargata ({shadow.PixelWidth}×{shadow.PixelHeight}), angolo trasparente, ombra in basso a destra (alfa {sp.a})");

            var torn = ImageEffects.TornBottomEdge(img);
            int transparentBottom = Enumerable.Range(0, w).Count(x => Pixel(torn, x, h - 1).a == 0);
            Check(transparentBottom > w / 3 && Pixel(torn, w / 2, 10).a == 255,
                $"Bordo strappato: fondo frastagliato ({transparentBottom}/{w} px trasparenti), resto intatto");

            var mark = ImageEffects.AddWatermark(img, "ScreenLove");
            int changed = 0;
            for (int x = w - 260; x < w - 10; x += 3)
                for (int y = h - 70; y < h - 10; y += 3)
                    if (!Pixel(mark, x, y).Equals(Pixel(img, x, y))) changed++;
            Check(changed > 30 && Pixel(mark, 20, 20).Equals(Pixel(img, 20, 20)), $"Watermark: testo in basso a destra ({changed} punti modificati), resto invariato");

            // watermark dopo l'ombra: deve stare dentro l'immagine, non nel margine trasparente
            var shadowed = ImageEffects.AddShadow(img);
            var marked = ImageEffects.AddWatermark(shadowed, "ScreenLove");
            int outside = 0;
            for (int x = 0; x < marked.PixelWidth; x += 2)
                for (int y = marked.PixelHeight - 24; y < marked.PixelHeight; y++)
                    if (!Pixel(marked, x, y).Equals(Pixel(shadowed, x, y))) outside++;
            Check(outside == 0, $"Watermark dopo l'ombra: niente testo nel margine dell'ombra ({outside} punti fuori)");
            ImageIO.Save(marked, Path.Combine(_dir, "watermark.png")); // da guardare a occhio

            string jpg = Path.Combine(_dir, "effetto.jpg");
            ImageIO.Save(round, jpg);
            var back = ImageIO.LoadNormalized(jpg);
            var corner = Pixel(back, 0, 0);
            Check(corner.r > 240 && corner.g > 240 && corner.b > 240, "JPEG: le zone trasparenti diventano bianche (non nere)");
            string png = Path.Combine(_dir, "effetto.png");
            ImageIO.Save(ImageEffects.AddShadow(ImageEffects.RoundCorners(img, 10)), png);
            Check(Pixel(ImageIO.LoadNormalized(png), 0, 0).a == 0, "PNG: la trasparenza viene conservata");

            string bmp = Path.Combine(_dir, "effetto.bmp");
            ImageIO.Save(round, bmp);
            var bmpBack = ImageIO.LoadNormalized(bmp);
            var bmpCorner = Pixel(bmpBack, 0, 0);
            var bmpMid = Pixel(bmpBack, 70, 130);
            Check(bmpBack.PixelWidth == w && bmpBack.PixelHeight == h && bmpCorner.r == 255 && bmpCorner.a == 255
                  && bmpMid.Equals(Pixel(img, 70, 130)), "BMP: si salva e si riapre uguale, trasparenza su bianco");

            // Passaggio WPF → Skia → WPF: i pixel non cambiano (opachi e semitrasparenti).
            var mixed = new byte[64 * 4];
            for (int i = 0; i < 64; i++)
            {
                byte a = (byte)(i < 16 ? 255 : i * 4);
                mixed[i * 4] = (byte)(i * 3); mixed[i * 4 + 1] = (byte)(255 - i); mixed[i * 4 + 2] = (byte)(i * 2); mixed[i * 4 + 3] = a;
                if (a == 0) { mixed[i * 4] = mixed[i * 4 + 1] = mixed[i * 4 + 2] = 0; }
            }
            var strip = BitmapSource.Create(64, 1, 96, 96, PixelFormats.Bgra32, null, mixed, 64 * 4);
            using (var sk = SkiaBridge.ToSkia(strip))
            {
                var again = new byte[64 * 4];
                SkiaBridge.ToWpf(sk).CopyPixels(again, 64 * 4, 0);
                int opaqueDiff = 0, maxDiff = 0;
                for (int i = 0; i < 64 * 4; i++)
                {
                    int d = Math.Abs(again[i] - mixed[i]);
                    if (i / 4 < 16 && d > 0) opaqueDiff++;
                    maxDiff = Math.Max(maxDiff, d);
                }
                Check(opaqueDiff == 0 && maxDiff <= 2, $"WPF ↔ Skia: pixel opachi identici, semitrasparenti quasi (scarto massimo {maxDiff})");
            }
        }

        /// <summary>
        /// Pagina finta con intestazione e piè di pagina fissi, "scorsa" a scatti come in un browser:
        /// la cucitura deve ricomporla identica.
        /// </summary>
        private static void CheckStitching()
        {
            const int w = 320, header = 40, footer = 20, view = 400, body = 1500, step = 150;
            uint Color(int y, int x, int salt)
            {
                uint h = (uint)((y / 3) * 73856093 ^ (x / 16) * 19349663 ^ salt * 83492791);
                h ^= h >> 13; h *= 0x5bd1e995; h ^= h >> 15;
                return 0xFF000000 | (h & 0x00FFFFFF);
            }
            uint[] Rows(int count, int salt, int from = 0)
            {
                var px = new uint[count * w];
                for (int y = 0; y < count; y++)
                    for (int x = 0; x < w; x++)
                        px[y * w + x] = Color(from + y, x, salt);
                return px;
            }
            var head = Rows(header, 1);
            var foot = Rows(footer, 2);
            var page = Rows(body, 3);
            int bodyView = view - header - footer;

            DockStudio.Imaging.Scrolling.ScrollFrame Frame(int offset)
            {
                var px = new uint[view * w];
                Array.Copy(head, 0, px, 0, head.Length);
                Array.Copy(page, offset * w, px, header * w, bodyView * w);
                Array.Copy(foot, 0, px, (view - footer) * w, foot.Length);
                var bytes = new byte[px.Length * 4];
                Buffer.BlockCopy(px, 0, bytes, 0, bytes.Length);
                return new DockStudio.Imaging.Scrolling.ScrollFrame(bytes, w, view);
            }

            var stitcher = new DockStudio.Imaging.Scrolling.ScrollStitcher();
            var prev = Frame(0);
            stitcher.AddFirst(prev);
            int offsetNow = 0, frames = 1;
            bool aligned = true;
            while (offsetNow < body - bodyView)
            {
                int next = Math.Min(offsetNow + step, body - bodyView);
                var cur = Frame(next);
                var match = DockStudio.Imaging.Scrolling.ScrollStitcher.FindOffset(prev, cur, step);
                if (match == null || match.Value.Offset != next - offsetNow) { aligned = false; break; }
                stitcher.Append(cur, match.Value);
                prev = cur;
                offsetNow = next;
                frames++;
            }
            Check(aligned, $"spostamento trovato a ogni scatto ({frames} fotogrammi, anche l'ultimo più corto)");

            var result = stitcher.Build();
            var expected = new uint[(header + body + footer) * w];
            Array.Copy(head, expected, head.Length);
            Array.Copy(page, 0, expected, header * w, page.Length);
            Array.Copy(foot, 0, expected, (header + body) * w, foot.Length);
            var got = new uint[result.Pixels.Length / 4];
            Buffer.BlockCopy(result.Pixels, 0, got, 0, result.Pixels.Length);
            Check(result.Width == w && result.Height == header + body + footer && got.AsSpan().SequenceEqual(expected),
                $"pagina ricomposta identica: {result.Width}×{result.Height}, intestazione e piè di pagina una volta sola");

            var still = DockStudio.Imaging.Scrolling.ScrollStitcher.FindOffset(Frame(300), Frame(300), step);
            Check(still?.Offset == 0, "contenuto fermo: spostamento zero (fine della pagina)");
        }

        private static void CheckDocuments()
        {
            // come l'app (App.OnStartup): ScreenLove è in italiano anche su un Windows in inglese, per esempio
            // le macchine di GitHub Actions
            Languages.Set(Languages.Base);
            var paths = new List<string>();
            for (int i = 0; i < 3; i++)
            {
                string p = Path.Combine(_dir, $"passo{i + 1}.png");
                ImageIO.Save(SampleImage(900 - i * 150, 520 + i * 40), p);
                paths.Add(p);
            }
            var model = new DocumentModel { Title = "Guida di prova àèìòù", NumberSteps = true };
            for (int i = 0; i < paths.Count; i++)
                model.Steps.Add(new DocumentStep
                {
                    ImagePath = paths[i],
                    Title = $"Titolo del passaggio {i + 1}",
                    Comment = string.Join(" ", Enumerable.Repeat("Commento lungo per verificare l'a capo automatico del testo.", 6)) + "\nSeconda riga.",
                });

            string pdf = Path.Combine(_dir, "guida.pdf");
            DocumentBuilder.Build(model, pdf);
            var pdfBytes = File.ReadAllBytes(pdf);
            using (var read = PdfSharp.Pdf.IO.PdfReader.Open(pdf, PdfSharp.Pdf.IO.PdfDocumentOpenMode.Import))
                Check(pdfBytes.Length > 10_000 && System.Text.Encoding.ASCII.GetString(pdfBytes, 0, 5) == "%PDF-" && read.PageCount >= 1,
                    $"PDF valido: {read.PageCount} pagine, {pdfBytes.Length / 1024} KB");

            string docx = Path.Combine(_dir, "guida.docx");
            DocumentBuilder.Build(model, docx);
            using (var wd = WordprocessingDocument.Open(docx, false))
            {
                var errors = new OpenXmlValidator().Validate(wd).ToList();
                foreach (var e in errors.Take(3)) Console.WriteLine("          " + e.Description);
                int images = wd.MainDocumentPart!.ImageParts.Count();
                Check(errors.Count == 0, $"Word: documento conforme allo standard Open XML ({errors.Count} errori)");
                Check(images == 3 && wd.MainDocumentPart.Document!.Body!.InnerText.Contains("Titolo del passaggio 2"), $"Word: {images} immagini e testi presenti");
            }

            string html = Path.Combine(_dir, "guida.html");
            DocumentBuilder.Build(model, html);
            string text = File.ReadAllText(html);
            int imgs = text.Split("data:image/png;base64,").Length - 1;
            Check(imgs == 3 && text.Contains("àèìòù") && text.Contains("Titolo del passaggio 3"), $"HTML autonomo: {imgs} immagini incorporate, accenti corretti");
            Check(text.Contains("lang=\"it\"") && text.Contains("--accent:#FF3D7F"), "HTML: lingua italiana e colore dei numeri");

            var untitled = new DocumentModel { Date = new DateTime(2026, 11, 20) };
            var step = new DocumentStep();
            var before = Languages.Current;
            try
            {
                Languages.Set("it");
                Check(untitled.StepHeading(0, step) == "Passo 1" && untitled.DateText == "20/11/2026", "passaggio senza titolo e data in italiano");
                Languages.Set("en");
                Check(untitled.StepHeading(1, step) == "Step 2" && untitled.DateText == "11/20/2026", "passaggio senza titolo e data in inglese");
            }
            finally
            {
                Languages.Set(before);
            }
        }

        private static async Task CheckVideoAsync()
        {
            // 1) registrazione di 3 s di una zona dello schermo (senza audio)
            string rec = Path.Combine(_dir, "registrazione.mp4");
            var recorder = new ScreenRecorder(new RecordingOptions { Region = new Int32Rect(0, 0, 640, 360), OutputPath = rec, Fps = 30, SystemAudio = true });
            await recorder.StartAsync();
            Console.WriteLine($"          audio nella registrazione: {recorder.HasAudio}{(recorder.Warning != null ? " · " + recorder.Warning : "")}");
            await Task.Delay(3000);
            await recorder.StopAsync();
            var d0 = await VideoEditing.GetDurationAsync(rec);
            Check(Math.Abs(d0.TotalSeconds - 3) < 0.4, $"Registrazione: {d0.TotalSeconds:F2} s (attesi ~3)");

            // 2) taglio da 0,5 s a 2,0 s
            string cut = Path.Combine(_dir, "tagliato.mp4");
            await VideoEditing.TrimAsync(rec, TimeSpan.FromSeconds(0.5), TimeSpan.FromSeconds(2.0), cut);
            var d1 = await VideoEditing.GetDurationAsync(cut);
            Check(Math.Abs(d1.TotalSeconds - 1.5) < 0.25, $"Taglio: {d1.TotalSeconds:F2} s (attesi ~1,5)");

            // 3) unione registrazione + tagliato
            string merged = Path.Combine(_dir, "unito.mp4");
            await VideoEditing.MergeAsync(new[] { rec, cut }, merged);
            var d2 = await VideoEditing.GetDurationAsync(merged);
            Check(Math.Abs(d2.TotalSeconds - (d0 + d1).TotalSeconds) < 0.4, $"Unione: {d2.TotalSeconds:F2} s (attesi ~{(d0 + d1).TotalSeconds:F2})");

            async Task<bool> HasAudio(string p) =>
                (await Windows.Media.MediaProperties.MediaEncodingProfile.CreateFromFileAsync(
                    await Windows.Storage.StorageFile.GetFileFromPathAsync(p))).Audio != null;
            bool a0 = await HasAudio(rec), a1 = await HasAudio(cut), a2 = await HasAudio(merged);
            if (!a0)
                Console.WriteLine("          (nessun dispositivo audio sul PC: registrazione senza audio, come previsto)");

            // 4) unione di clip sintetiche con e senza audio: il pezzo muto va riempito di silenzio
            string s1 = Path.Combine(_dir, "sintetica_tono.mp4"), s2 = Path.Combine(_dir, "sintetica_muta.mp4"), s3 = Path.Combine(_dir, "sintetica_tono2.mp4");
            await SyntheticClipAsync(s1, 2.0, true, Colors.Crimson);
            await SyntheticClipAsync(s2, 1.0, false, Colors.SeaGreen);
            await SyntheticClipAsync(s3, 1.5, true, Colors.RoyalBlue);
            string cutAudio = Path.Combine(_dir, "taglio_audio.mp4");
            await VideoEditing.TrimAsync(s1, TimeSpan.FromSeconds(0.4), TimeSpan.FromSeconds(1.5), cutAudio);
            var d4 = await VideoEditing.GetDurationAsync(cutAudio);
            Check(Math.Abs(d4.TotalSeconds - 1.1) < 0.25 && await HasAudio(cutAudio), $"Taglio di un video con audio: {d4.TotalSeconds:F2} s (attesi ~1,1), audio presente");

            // stesso taglio con il file tenuto aperto da un'altra lettura (come fa il lettore)
            string cutOpen = Path.Combine(_dir, "taglio_file_aperto.mp4");
            using (var reader = new FileStream(s1, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
            {
                try
                {
                    await VideoEditing.TrimAsync(s1, TimeSpan.FromSeconds(0.4), TimeSpan.FromSeconds(1.5), cutOpen);
                    Console.WriteLine("          (taglio riuscito anche con il file aperto in lettura)");
                }
                catch (Exception ex)
                {
                    Console.WriteLine($"          (con il file aperto il taglio fallisce: 0x{ex.HResult:X8} → il lettore va chiuso prima)");
                }
            }

            string mix = Path.Combine(_dir, "unione_audio.mp4");
            await VideoEditing.MergeAsync(new[] { s1, s2, s3 }, mix);
            var d3 = await VideoEditing.GetDurationAsync(mix);
            Check(Math.Abs(d3.TotalSeconds - 4.5) < 0.3 && await HasAudio(mix), $"Unione con audio (tono + muto + tono): {d3.TotalSeconds:F2} s, traccia audio presente");
        }

        private const string SpeechText =
            "Buongiorno a tutti. Oggi registriamo un breve video di prova con ScreenLove. " +
            "Alla fine estraiamo l'audio e facciamo la trascrizione.";

        /// <summary>Video di prova con una voce sintetica italiana (o la voce predefinita di Windows).</summary>
        private static async Task<string> SpeechClipAsync()
        {
            string path = Path.Combine(_dir, "parlato.mp4");
            if (File.Exists(path)) return path;
            using var synth = new Windows.Media.SpeechSynthesis.SpeechSynthesizer();
            var voice = Windows.Media.SpeechSynthesis.SpeechSynthesizer.AllVoices.FirstOrDefault(v => v.Language.StartsWith("it", StringComparison.OrdinalIgnoreCase));
            if (voice != null) synth.Voice = voice;
            Console.WriteLine($"          voce: {synth.Voice.DisplayName} ({synth.Voice.Language})");
            using var speech = await synth.SynthesizeTextToStreamAsync(SpeechText);
            string wav = Path.Combine(_dir, "parlato_tts.wav");
            using (var fs = File.Create(wav))
                await System.IO.WindowsRuntimeStreamExtensions.AsStreamForRead(speech).CopyToAsync(fs);
            var samples = AudioExtraction.ReadPcm16(wav, out int rate);
            await SyntheticClipAsync(path, samples.Length / (double)rate + 0.5, true, Colors.SlateGray, samples, rate);
            return path;
        }

        private static async Task CheckAudioExtractionAsync()
        {
            string video = await SpeechClipAsync();
            var duration = await VideoEditing.GetDurationAsync(video);
            Check(await AudioExtraction.HasAudioAsync(video), $"il video di prova ha l'audio ({duration.TotalSeconds:F1} s)");

            foreach (var format in new[] { AudioFormat.Mp3, AudioFormat.M4a, AudioFormat.Wav })
            {
                string output = Path.Combine(_dir, "audio" + AudioExtraction.Extension(format));
                await AudioExtraction.ExtractAsync(video, output, format);
                var file = await Windows.Storage.StorageFile.GetFileFromPathAsync(output);
                var props = await file.Properties.GetMusicPropertiesAsync();
                Check(new FileInfo(output).Length > 10_000 && Math.Abs((props.Duration - duration).TotalSeconds) < 0.6,
                    $"{format}: {new FileInfo(output).Length / 1024} KB, {props.Duration.TotalSeconds:F1} s");
            }

            string speechWav = Path.Combine(_dir, "audio_16k.wav");
            await AudioExtraction.ExtractForSpeechAsync(video, speechWav);
            var pcm = AudioExtraction.ReadPcm16(speechWav, out int rate);
            Check(rate == 16000 && Math.Abs(pcm.Length / 16000.0 - duration.TotalSeconds) < 0.6 && pcm.Any(s => Math.Abs(s) > 0.05),
                $"WAV per la trascrizione: {rate} Hz mono, {pcm.Length / 16000.0:F1} s, con suono");

            string muted = Path.Combine(_dir, "sintetica_muta.mp4");
            if (!File.Exists(muted)) await SyntheticClipAsync(muted, 1.0, false, Colors.SeaGreen);
            bool refused = false;
            try { await AudioExtraction.ExtractAsync(muted, Path.Combine(_dir, "muto.mp3"), AudioFormat.Mp3); }
            catch (InvalidOperationException ex) { refused = ex.Message.Contains("senza audio"); }
            Check(refused && !await AudioExtraction.HasAudioAsync(muted), "video senza audio: errore chiaro, nessun file");
        }

        private static async Task CheckTranscriptionAsync()
        {
            var model = Transcriber.Models.First(m => m.Id == "base");
            if (!Transcriber.IsDownloaded(model))
            {
                await Transcriber.DownloadAsync(model, null, default);
                Console.WriteLine("          modello scaricato in " + Transcriber.ModelPath(model));
            }
            Check(Transcriber.IsDownloaded(model), $"modello {model.Name} presente e integro");

            string video = await SpeechClipAsync();
            string wav = Path.Combine(_dir, "audio_16k.wav");
            await AudioExtraction.ExtractForSpeechAsync(video, wav);
            var watch = System.Diagnostics.Stopwatch.StartNew();
            int live = 0;
            var segments = await Transcriber.TranscribeAsync(wav, model, "it", _ => live++, null, default);
            string text = Transcriber.ToText(segments, withTimes: false);
            Console.WriteLine($"          ({watch.Elapsed.TotalSeconds:F1} s) " + text.Replace(Environment.NewLine, " "));
            string lower = text.ToLowerInvariant();
            Check(segments.Count > 0 && live == segments.Count, $"{segments.Count} frasi, arrivate una alla volta");
            Check(lower.Contains("giorno") && lower.Contains("registriamo") && lower.Contains("video") && lower.Contains("audio"), "il testo riconosciuto contiene le parole dette");
            Check(segments.Zip(segments.Skip(1)).All(p => p.First.Start <= p.Second.Start), "frasi in ordine di tempo");
            Check(Transcriber.ToText(segments, true).StartsWith("[0:0"), "testo con i tempi: [m:ss] davanti a ogni frase");

            // modello rovinato: non viene considerato scaricato
            var broken = model with { Id = "rotto", FileName = "rotto.bin" };
            File.WriteAllText(Transcriber.ModelPath(broken), "x");
            Check(!Transcriber.IsDownloaded(broken), "un file del modello incompleto non conta come scaricato");
            File.Delete(Transcriber.ModelPath(broken));
        }

        /// <summary>Clip MP4 di prova: tinta unita e, se richiesto, un tono continuo a 440 Hz (o l'audio dato, mono).</summary>
        private static async Task SyntheticClipAsync(string path, double seconds, bool tone, Color color, float[]? voice = null, int voiceRate = 0)
        {
            const int w = 320, h = 240, fps = 30;
            int rate = voice != null ? voiceRate : 48000;
            var vdesc = new Windows.Media.Core.VideoStreamDescriptor(
                Windows.Media.MediaProperties.VideoEncodingProperties.CreateUncompressed(Windows.Media.MediaProperties.MediaEncodingSubtypes.Bgra8, w, h));
            var adesc = new Windows.Media.Core.AudioStreamDescriptor(Windows.Media.MediaProperties.AudioEncodingProperties.CreatePcm((uint)rate, 2, 16));
            var mss = tone ? new Windows.Media.Core.MediaStreamSource(vdesc, adesc) : new Windows.Media.Core.MediaStreamSource(vdesc);
            mss.BufferTime = TimeSpan.Zero;
            var frame = new byte[w * h * 4];
            for (int i = 0; i < frame.Length; i += 4) { frame[i] = color.B; frame[i + 1] = color.G; frame[i + 2] = color.R; frame[i + 3] = 255; }
            int totalFrames = (int)(seconds * fps), videoIndex = 0;
            long audioDone = 0, audioTotal = (long)(seconds * rate);
            mss.SampleRequested += (_, e) =>
            {
                if (e.Request.StreamDescriptor is Windows.Media.Core.VideoStreamDescriptor)
                {
                    if (videoIndex >= totalFrames) { e.Request.Sample = null; return; }
                    var s = Windows.Media.Core.MediaStreamSample.CreateFromBuffer(
                        System.Runtime.InteropServices.WindowsRuntime.WindowsRuntimeBufferExtensions.AsBuffer(frame), TimeSpan.FromSeconds((double)videoIndex / fps));
                    s.Duration = TimeSpan.FromSeconds(1.0 / fps);
                    e.Request.Sample = s;
                    videoIndex++;
                }
                else
                {
                    if (audioDone >= audioTotal) { e.Request.Sample = null; return; }
                    int n = (int)Math.Min(rate / 10, audioTotal - audioDone);
                    var pcm = new byte[n * 4];
                    for (int i = 0; i < n; i++)
                    {
                        short v = voice != null
                            ? (short)(audioDone + i < voice.Length ? voice[audioDone + i] * 32767 : 0)
                            : (short)(Math.Sin(2 * Math.PI * 440 * (audioDone + i) / rate) * 8000);
                        pcm[i * 4] = pcm[i * 4 + 2] = (byte)v;
                        pcm[i * 4 + 1] = pcm[i * 4 + 3] = (byte)(v >> 8);
                    }
                    var s = Windows.Media.Core.MediaStreamSample.CreateFromBuffer(
                        System.Runtime.InteropServices.WindowsRuntime.WindowsRuntimeBufferExtensions.AsBuffer(pcm), TimeSpan.FromTicks(audioDone * TimeSpan.TicksPerSecond / rate));
                    s.Duration = TimeSpan.FromTicks((long)n * TimeSpan.TicksPerSecond / rate);
                    e.Request.Sample = s;
                    audioDone += n;
                }
            };
            var profile = Windows.Media.MediaProperties.MediaEncodingProfile.CreateMp4(Windows.Media.MediaProperties.VideoEncodingQuality.Vga);
            profile.Video.Width = w; profile.Video.Height = h;
            profile.Video.FrameRate.Numerator = fps; profile.Video.FrameRate.Denominator = 1;
            profile.Audio = tone ? Windows.Media.MediaProperties.AudioEncodingProperties.CreateAac(voice != null ? 48000u : (uint)rate, 2, 128_000) : null;
            using var fs = new FileStream(path, FileMode.Create, FileAccess.ReadWrite);
            var prepared = await new Windows.Media.Transcoding.MediaTranscoder().PrepareMediaStreamSourceTranscodeAsync(
                mss, System.IO.WindowsRuntimeStreamExtensions.AsRandomAccessStream(fs), profile);
            if (!prepared.CanTranscode) throw new InvalidOperationException("clip sintetica: " + prepared.FailureReason);
            await prepared.TranscodeAsync();
        }
    }
}
