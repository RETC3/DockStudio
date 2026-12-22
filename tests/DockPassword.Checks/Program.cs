using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using DockPassword.Engine;
using DockPassword.Views;
using DockStudio.Core;
using DockStudio.Core.Localization;
using DockStudio.UI;

namespace DockPassword.Checks
{
    public sealed class TestApp : Application
    {
        public override void Initialize() => DockTheme.Apply(this, AppInfo.Accent);
    }

    internal static class Program
    {
        private const string Dots = "••••••••";
        private static int _failures;
        private static string _images = "", _folder = "";

        private static int Main(string[] args)
        {
            if (args is ["--appunti"]) return ClipboardChecks.Run();
            if (args is ["--copertina", var cover]) return MakeCover(Path.GetFullPath(cover));
            _images = Path.GetFullPath(args.Length > 0 ? args[0] : Path.Combine(Path.GetTempPath(), "dockpassword-checks"));
            Directory.CreateDirectory(_images);
            _folder = Path.Combine(Path.GetTempPath(), "dockpassword-" + Guid.NewGuid().ToString("N")[..8]);
            try
            {
                Section("Testi", () => Check(Text.Strings.Problems().Count == 0, "italiano e inglese combaciano " + string.Join("; ", Text.Strings.Problems())));
                Section("Archivio", CheckVault);
                Section("Archivio rovinato", CheckDamage);
                Section("Ricerca", CheckSearch);
                Section("Generatore", CheckGenerator);
                Section("CSV", CheckCsv);
                Section("Posizioni", CheckPlaces);
                Section("Appunti", () =>
                {
                    using var run = System.Diagnostics.Process.Start(Environment.ProcessPath!, "--appunti");
                    run.WaitForExit();
                    Check(run.ExitCode == 0, "password copiata, fuori dalla cronologia e tolta solo se non si è copiato altro");
                });
                Section("Tabella", CheckWindow);
                Section("Aggiornamenti e privacy", CheckOnline);
            }
            finally
            {
                try { Directory.Delete(_folder, recursive: true); } catch { /* resti nella cartella temporanea */ }
            }
            Console.WriteLine($"\nImmagini: {_images}");
            Console.WriteLine(_failures == 0 ? "Tutti i controlli superati." : $"{_failures} controlli NON superati.");
            return _failures == 0 ? 0 : 1;
        }

        private static void Section(string name, Action body)
        {
            Console.WriteLine($"\n== {name}");
            try { body(); }
            catch (Exception ex)
            {
                Console.WriteLine($"  ERRORE  eccezione: {ex}");
                _failures++;
            }
        }

        private static void Check(bool ok, string what)
        {
            Console.WriteLine($"  {(ok ? "OK    " : "ERRORE")}  {what}");
            if (!ok) _failures++;
        }

#pragma warning disable CA1416 // l'app e i suoi controlli girano solo su Windows
        private static Vault Open(string name) => new(Path.Combine(_folder, name), new WindowsProtector());
#pragma warning restore CA1416

        private static VaultEntry Entry(string title, string user = "anna", string password = "Segreta-123", string notes = "") =>
            new() { Title = title, User = user, Password = password, Notes = notes };

        private static bool Throws<T>(Action run) where T : Exception
        {
            try { run(); return false; }
            catch (T) { return true; }
        }

        private static void CheckVault()
        {
            var v = Open("a.dat");
            Check(v.State == VaultState.Ready && v.Entries.Count == 0, "archivio nuovo vuoto");
            v.Add(Entry("Posta", notes: "nota-riservata"));
            v.Add(new VaultEntry());
            v.Save();
            var raw = File.ReadAllBytes(v.FilePath);
            foreach (var secret in new[] { "Segreta-123", "nota-riservata", "Posta", "anna" })
                Check(raw.AsSpan().IndexOf(Encoding.UTF8.GetBytes(secret)) < 0, $"nel file non si legge \"{secret}\"");
            var again = Open("a.dat");
            Check(again.Entries.Count == 1 && again.Entries[0].Password == "Segreta-123", "riletto, senza la riga vuota");
            Check(again.Remove(again.Entries[0]) == 0 && again.Entries.Count == 0, "eliminazione");
        }

        private static void CheckDamage()
        {
            var v = Open("b.dat");
            v.Add(Entry("Uno"));
            v.Save();
            v.Add(Entry("Due"));
            v.Save();
            using (File.Open(v.FilePath, FileMode.Open, FileAccess.Read, FileShare.None))
                Check(Open("b.dat").State == VaultState.Unreadable, "file occupato: non si usa la copia vecchia");

            File.WriteAllText(v.FilePath, "rovinato");
            var back = Open("b.dat");
            Check(back.State == VaultState.Recovered && back.Entries.Single().Title == "Uno", "si riparte dalla copia precedente");
            back.Save();
            File.WriteAllText(v.FilePath, "rovinato");
            Check(Open("b.dat").State == VaultState.Recovered, "la copia buona non viene sostituita da quella rovinata");

            File.WriteAllText(v.BackupPath, "rovinata");
            var lost = Open("b.dat");
            Check(lost.State == VaultState.Unreadable, "entrambi rovinati: illeggibile");
            Check(Throws<InvalidOperationException>(lost.Save) && File.ReadAllText(v.FilePath) == "rovinato", "non si sovrascrive");
            lost.StartOver();
            lost.Add(Entry("Nuova"));
            lost.Save();
            Check(Directory.GetFiles(_folder, "b.dat*illeggibile*").Length == 2 && Open("b.dat").Entries.Count == 1, "ricominciare conserva i vecchi file");
        }

        private static void CheckSearch()
        {
            var v = Open("c.dat");
            v.Add(Entry("Wi-Fi ufficio", "ospiti", "x1", "Secondo piano"));
            v.Add(Entry("banca", "001", "segretissima", "Città di Torino"));
            v.Add(Entry("Posta", "anna@esempio.it"));
            Check(string.Join(",", v.Search("").Select(e => e.Title)) == "banca,Posta,Wi-Fi ufficio", "ordine per titolo");
            Check(v.Search("CITTA").Single().Title == "banca", "accenti e maiuscole");
            Check(v.Search("piano  uff").Single().Title == "Wi-Fi ufficio", "più parole, in campi diversi");
            Check(v.Search("ESEMPIO").Count == 1, "per utente");
            Check(v.Search("segretissima").Count == 0, "la password non si cerca");
        }

        private static void CheckGenerator()
        {
            var all = Enumerable.Range(0, 500).Select(_ => PasswordGenerator.Create()).ToList();
            Check(all.All(p => p.Length == 16 && p.Any(char.IsUpper) && p.Any(char.IsLower) && p.Any(char.IsDigit) && p.Any(c => !char.IsLetterOrDigit(c))),
                "16 caratteri con maiuscole, minuscole, cifre e simboli");
            Check(all.Distinct().Count() == all.Count, "tutte diverse");
            Check(!all.Any(p => p.IndexOfAny("O0lI1".ToCharArray()) >= 0), "senza caratteri ambigui");
        }

        private static void CheckCsv()
        {
            const string chromeText = "name,url,username,password,note\r\nesempio.it,https://esempio.it/login,anna,\"a,\"\"b\"\"\",\"riga 1\nriga 2\"\r\n";
            Check(Csv.Import(chromeText).Single() is { Title: "esempio.it", User: "anna", Password: "a,\"b\"", Notes: "riga 1\nriga 2" },
                "Chrome ed Edge, con virgole, virgolette e a capo");
            Check(Csv.Import("\"url\",\"username\",\"password\",\"httpRealm\"\n\"https://www.negozio.it\",\"anna\",\"p\",\"\"").Single()
                is { Title: "negozio.it", Password: "p", Notes: "" }, "Firefox: titolo dall'indirizzo");
            Check(Csv.Import("folder,type,name,notes,login_uri,login_username,login_password\n,login,Banca,nota,https://b.it,anna,p\n").Single()
                is { Title: "Banca", User: "anna", Password: "p", Notes: "nota\nhttps://b.it" }, "Bitwarden: l'indirizzo va nelle note");
            Check(Csv.Import("Titolo;Utente;Password;Note\nA;b;c;d").Single().Notes == "d", "punto e virgola");
            Check(Throws<FormatException>(() => Csv.Import("a,b\n1,2")) && Throws<FormatException>(() => Csv.Import("")), "file senza password rifiutato");

            var odd = Entry("a;b,c", "=1+1", "\"x\",\r\ny ", " spazi ");
            var back = Csv.Import("\uFEFF" + Csv.Export(new[] { odd })).Single();
            Check((back.Title, back.User, back.Password, back.Notes) == (odd.Title, odd.User, odd.Password, odd.Notes), "esporta e reimporta senza perdere nulla");
            var v = Open("d.dat");
            Check(v.Merge(Csv.Import(chromeText)) == 1 && v.Merge(Csv.Import(chromeText)) == 0, "importare due volte non crea doppioni");
        }

        private static void CheckPlaces()
        {
            var area = new PixelRect(0, 0, 1920, 1040);
            Check(MascotWindow.Fit(null, 104, area, 16) == new PixelPoint(1800, 920), "mascotte in basso a destra");
            Check(MascotWindow.Fit(new PixelPoint(5000, -300), 104, area, 16) == new PixelPoint(1816, 0), "punto fuori dallo schermo riportato dentro");
            var size = new PixelSize(860, 480);
            Check(VaultWindow.Beside(new PixelRect(1800, 920, 104, 104), size, area, 8) == new PixelPoint(1044, 432), "tabella sopra la mascotte");
            Check(VaultWindow.Beside(new PixelRect(0, 0, 104, 104), size, area, 8) == new PixelPoint(0, 112), "in alto a sinistra: tabella sotto");
        }

        private static void CheckWindow()
        {
            AppBuilder.Configure<TestApp>().UseSkia()
                .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false }).SetupWithoutStarting();
            foreach (var (language, look) in new[] { ("it", Appearance.Light), ("en", Appearance.Dark) })
            {
                Languages.Set(language);
                DockTheme.SetAppearance(Application.Current!, look);
                var empty = new VaultWindow(Open($"vuoto-{language}.dat"), (_, _) => true);
                empty.Show();
                Save(empty, "vuota-" + language);
                empty.Close();
                var full = new VaultWindow(Sample($"pieno-{language}.dat"), (_, _) => true);
                full.Show();
                Save(full, "tabella-" + language);
                full.BeginEdit(full.Shown[0]);
                Save(full, "modifica-" + language);
                full.Close();
            }
            Languages.Set("it");

            var mascots = new Window
            {
                Width = 480, Height = 160, Background = Avalonia.Media.Brushes.DimGray,
                Content = new StackPanel
                {
                    Orientation = Avalonia.Layout.Orientation.Horizontal, Spacing = 16, Margin = new Thickness(16),
                    Children = { new DockMascot { Animated = false }, new DockMascot { Animated = false, IsOpen = true }, new DockMascot { Animated = false, Width = 48, Height = 48 } },
                },
            };
            mascots.Show();
            Save(mascots, "mascotte");
            mascots.Close();

            string? copied = null;
            bool secret = false;
            var vault = Sample("uso.dat");
            var w = new VaultWindow(vault, (t, s) => { copied = t; secret = s; return true; });
            w.Show();
            Pump();
            Check(w.Search.IsFocused, "all'apertura si scrive subito in Cerca");
            w.KeyTextInput("posta");
            Pump();
            Check(w.Shown.Single().Title == "Posta", "la ricerca filtra mentre si scrive");
            Click(Buttons(w).First(b => b.Content is TextBlock { Text: Dots }));
            Check(copied == "Mela-42-prova" && secret, "clic sulla password: copiata come segreto");
            Click(Buttons(w).First(b => b.Content is TextBlock { Text: "anna@esempio.it" }));
            Check(copied == "anna@esempio.it" && !secret, "clic sull'utente: copiato");

            w.AddEntry();
            Pump();
            var boxes = Boxes(w);
            Check(boxes.Count == 4 && boxes[0].IsFocused, "Aggiungi: riga scrivibile con il cursore nel titolo");
            w.KeyTextInput("Palestra");
            Click(Buttons(w).First(b => b.Content is "Genera"));
            Check(boxes[2].Text?.Length == 16, "Genera riempie la password");
            boxes[0].Focus();
            w.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
            Pump();
            Check(Boxes(w).Count == 0, "Invio chiude la modifica");
            Check(Open("uso.dat").Entries.Any(e => e is { Title: "Palestra", Password.Length: 16 }), "salvata da sola");

            int before = vault.Entries.Count;
            w.AddEntry();
            w.EndEdit();
            Check(vault.Entries.Count == before, "una riga lasciata vuota sparisce");

            var posta = vault.Entries.First(e => e.Title == "Posta");
            w.Delete(posta);
            Check(Open("uso.dat").Entries.All(e => e.Title != "Posta"), "Elimina toglie la voce dal file");
            w.Undo();
            Check(Open("uso.dat").Entries.Any(e => e.Title == "Posta"), "Annulla la rimette");

            w.BeginEdit(posta);
            Pump();
            Click(Buttons(w).First(b => b.Content is "Genera"));
            Check(posta.Password != "Mela-42-prova", "Genera su una voce esistente la cambia");
            w.Undo();
            Pump();
            Check(posta.Password == "Mela-42-prova" && Boxes(w)[2].Text == "Mela-42-prova", "e Annulla riprende quella vecchia");

            w.Import("niente");
            Check(w.Status == Text.T("import.unknown"), "file sbagliato: messaggio chiaro");
            Boxes(w)[0].Text = "Posta casa";
            Pump();
            w.Close();
            Check(Open("uso.dat").Entries.Any(e => e.Title == "Posta casa"), "chiudendo a metà modifica non si perde nulla");

            var many = Open("tante.dat");
            for (int i = 0; i < 2000; i++) many.Add(Entry($"Sito {i:0000}"));
            var big = new VaultWindow(many, (_, _) => true);
            big.Show();
            Pump();
            Check(Buttons(big).Count() < 200, $"2000 voci: si disegnano solo le righe visibili ({Buttons(big).Count()} pulsanti)");
            big.Close();
        }

        private static void CheckOnline()
        {
            var settings = new Settings();
            var store = new JsonSettingsStore<Settings>(Path.Combine(_folder, "impostazioni.json"));
            var online = new Online(settings, store, () => { });
            var w = new VaultWindow(Sample("online.dat"), (_, _) => true, online);
            w.Show();
            Pump();
            Button? Update() => Buttons(w).FirstOrDefault(b => b.Content is string s && s.StartsWith("Aggiorna a", StringComparison.Ordinal));
            Check(Update() == null, "senza novità non c'è il pulsante Aggiorna");

            var feed = Path.Combine(_folder, "latest.json");
            Environment.SetEnvironmentVariable("DOCKPASSWORD_UPDATE_FEED", feed);
            try
            {
                foreach (var (version, found) in new[] { (AppInfo.Version.ToString(3), false), ("99.1.0", true) })
                {
                    File.WriteAllText(feed, $$"""
                        {"tag_name":"v{{version}}","html_url":"https://getdockstudio.it/dockpassword/","body":"Novità di prova","assets":[
                        {"name":"DockPassword-Setup-{{version}}.exe","size":1,"sha256":"{{new string('0', 64)}}","browser_download_url":"https://getdockstudio.it/dockpassword/download/DockPassword-Setup-{{version}}.exe"}]}
                        """);
                    var check = online.CheckAsync();
                    while (!check.IsCompleted) { Pump(); System.Threading.Thread.Sleep(5); }
                    Check(check.IsCompletedSuccessfully && online.Available != null == found, $"versione {version}: {(found ? "si propone" : "già aggiornato")}");
                }
                Pump();
                Check(Update() is { Content: "Aggiorna a 99.1.0" }, "compare il pulsante Aggiorna");
                Check(online.Available!.SetupUrl != null, "con l'installer dal sito ufficiale");
                Save(w, "aggiornamento");
                Check(online.Launch == null, "versione portatile: non avvia installer");
            }
            finally { Environment.SetEnvironmentVariable("DOCKPASSWORD_UPDATE_FEED", null); }

            online.CountMinute();
            Check(!online.PrivacyChosen && !online.UsageChosen && settings.UsageMinutes == 0, "finché non si sceglie non si conta nulla");
            w.AskPrivacy();
            Pump();
            var ask = w.OwnedWindows.Single();
            Save(ask, "privacy");
            ask.Close();
            Pump();
            Check(online.PrivacyChosen && !online.UsageChosen && !online.ErrorsChosen, "chiudere la domanda vale come no");
            online.ApplyPrivacy(true, false);
            online.CountMinute();
            Check(store.Load() is { SendUsageStats: true, SendErrorReports: false, UsageMinutes: 1 }, "la scelta resta salvata");
            Check(!File.ReadAllText(Path.Combine(_folder, "impostazioni.json")).Contains("Mela-42"), "nessuna password nelle impostazioni");
            w.Close();
        }

        /// <summary>L'immagine della pagina del sito: site/public/apps/dockpassword/copertina.png.</summary>
        private static int MakeCover(string file)
        {
            _folder = Path.Combine(Path.GetTempPath(), "dockpassword-" + Guid.NewGuid().ToString("N")[..8]);
            AppBuilder.Configure<TestApp>().UseSkia()
                .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false }).SetupWithoutStarting();
            Languages.Set("it");
            DockTheme.SetAppearance(Application.Current!, Appearance.Light);
            var vault = Sample("copertina.dat");
            vault.Add(Entry("Bolletta della luce", "anna@esempio.it", "Faro-31-prova", "Scade a giugno"));
            vault.Add(Entry("Palestra", "anna.r", "Remo-84-prova", "Tessera 2201"));
            vault.Add(Entry("Scuola", "famiglia.rossi", "Nido-65-prova", "Registro elettronico"));
            var table = new VaultWindow(vault, (_, _) => true) { Width = 980, Height = 500 };
            table.Show();
            Pump();
            var shot = table.CaptureRenderedFrame()!;
            table.Close();
            var canvas = new Canvas();
            var card = new Border
            {
                Width = 980, Height = 500, CornerRadius = new CornerRadius(12), ClipToBounds = false,
                BoxShadow = Avalonia.Media.BoxShadows.Parse("0 18 48 0 #332447F5"),
                Background = new Avalonia.Media.ImageBrush(shot),
            };
            Canvas.SetLeft(card, 110);
            Canvas.SetTop(card, 50);
            var mascot = new DockMascot { Width = 170, Height = 170, Animated = false, IsOpen = true };
            Canvas.SetLeft(mascot, 940);
            Canvas.SetTop(mascot, 568);
            canvas.Children.AddRange(new Control[] { card, mascot });
            var page = new Window { Width = 1200, Height = 760, Background = Avalonia.Media.Brush.Parse("#DDE3FF"), Content = canvas };
            page.Show();
            Pump();
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            page.CaptureRenderedFrame()!.Save(file, Avalonia.Media.Imaging.PngBitmapEncoderOptions.Default);
            page.Close();
            Directory.Delete(_folder, recursive: true);
            Console.WriteLine(file);
            return 0;
        }

        private static Vault Sample(string name)
        {
            var v = Open(name);
            v.Add(Entry("Posta", "anna@esempio.it", "Mela-42-prova", "Casella di casa"));
            v.Add(Entry("Banca", "00123456", "Vento-77-prova", "Serve anche l'app sul telefono, con il codice che arriva ogni volta"));
            v.Add(Entry("Wi-Fi ufficio", "ospiti", "Molo-19-prova", "Secondo piano"));
            v.Add(Entry("Negozio online", "anna.dal.nome.molto.lungo@esempio.it", "Barca-58-prova"));
            v.Save();
            return v;
        }

        private static IEnumerable<Button> Buttons(Window w) => w.GetVisualDescendants().OfType<Button>().Where(b => b.IsEffectivelyVisible);

        private static List<TextBox> Boxes(VaultWindow w) => w.GetVisualDescendants().OfType<TextBox>().Where(b => b != w.Search).ToList();

        private static void Click(Button b)
        {
            b.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Pump();
        }

        private static void Pump()
        {
            for (int i = 0; i < 4; i++) Dispatcher.UIThread.RunJobs();
        }

        private static void Save(Window window, string name)
        {
            Pump();
            var frame = window.CaptureRenderedFrame();
            var file = Path.Combine(_images, name + ".png");
            frame?.Save(file, Avalonia.Media.Imaging.PngBitmapEncoderOptions.Default);
            Check(frame != null && File.Exists(file), $"immagine {name}.png");
        }
    }
}
