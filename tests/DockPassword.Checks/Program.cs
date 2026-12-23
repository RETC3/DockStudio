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
                Section("Profili", CheckProfiles);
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
        private static Vault Open(string name) => new(Path.Combine(_folder, name), Protector());
        private static IProtector Protector() => new WindowsProtector();
#pragma warning restore CA1416

        private static VaultEntry Entry(string title, string user = "anna", string password = "Segreta-123", string notes = "") =>
            new() { Title = title, User = user, Password = password, Notes = notes };

        /// <summary>File occupato: Windows risponde con IOException o UnauthorizedAccessException.</summary>
        private static bool FileError(Action run)
        {
            try { run(); return false; }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return true; }
        }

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

        private static void CheckProfiles()
        {
            var folder = Path.Combine(_folder, "profili");
            var p = new Profiles(folder, "Personale");
            Check(p.All.Count == 1 && p.All[0].Name == "Personale" && p.All[0].FileName == "password.dat", "all'inizio un profilo, Personale, sul file di sempre");
            var work = p.Create("  Lavoro ");
            Check(work.Name == "Lavoro" && System.Text.RegularExpressions.Regex.IsMatch(work.FileName, "^profilo-[0-9a-f]{8}\\.dat$"), "profilo nuovo con il suo file");
            Check(new Profiles(folder, "Personale").All.Select(x => x.Name).SequenceEqual(new[] { "Personale", "Lavoro" }), "i profili si rileggono");
            Check(Profiles.Problem("  ", p.All) == "empty" && Profiles.Problem(new string('a', 41), p.All) == "long"
                  && Profiles.Problem("lavoro", p.All) == "taken" && Profiles.Problem(new string('a', 40), p.All) == null, "nomi vuoti, lunghi o già usati non vanno");
            Check(Throws<ArgumentException>(() => p.Create("LAVORO")), "non si crea un doppione");
            p.Rename(work, "Ufficio");
            Check(new Profiles(folder, "Personale").Find(work.Id).Name == "Ufficio", "il nuovo nome resta");
            Check(p.Find("inesistente").Id == p.All[0].Id && p.Find(null).Id == p.All[0].Id, "profilo sconosciuto: si apre il primo");

            var v = new Vault(p.PathOf(p.Find(work.Id)), Protector());
            v.Add(Entry("Intranet"));
            v.Save();
            v.Save(); // crea anche la copia .bak
            int index = p.Remove(p.Find(work.Id));
            Check(index == 1 && p.All.Count == 1 && !File.Exists(v.FilePath), "profilo eliminato: sparisce dall'elenco e dal disco");
            p.Restore(work with { Name = "Ufficio" }, index);
            Check(p.All.Count == 2 && new Vault(v.FilePath, Protector()).Entries.Single().Title == "Intranet", "Annulla rimette profilo e password");
            Check(Throws<InvalidOperationException>(() => { var only = new Profiles(Path.Combine(_folder, "solo"), "Personale"); only.Remove(only.All[0]); }), "l'ultimo profilo non si elimina");

            p.Remove(p.Find(work.Id));
            var after = new Profiles(folder, "Personale");
            after.PurgeRemoved();
            Check(Directory.GetFiles(folder, "profilo-*").Length == 0 && after.All.Count == 1, "al riavvio i profili eliminati si cancellano davvero");

            var kept = after.Create("Casa");
            File.WriteAllText(Path.Combine(folder, "password.dat"), "non toccare");
            File.WriteAllText(Path.Combine(folder, "profiles.json"), "{rovinato");
            var broken = new Profiles(folder, "Personale");
            broken.PurgeRemoved();
            Check(broken.All.Count == 1 && broken.All[0].FileName == "password.dat" && File.Exists(Path.Combine(folder, "password.dat")),
                "elenco dei profili rovinato: si riparte da Personale senza toccare i file");

            CheckProfileFailures();

            var clear = Open("svuota.dat");
            clear.Add(Entry("Uno"));
            clear.Add(Entry("Due"));
            var removed = clear.Clear();
            Check(removed.Count == 2 && clear.Entries.Count == 0, "Elimina tutto svuota l'elenco");
            clear.Restore(removed);
            Check(clear.Entries.Select(e => e.Title).SequenceEqual(new[] { "Uno", "Due" }), "Annulla rimette tutto, nello stesso ordine");
        }

        private static void CheckProfileFailures()
        {
            var folder = Path.Combine(_folder, "profili-guasti");
            var p = new Profiles(folder, "Personale", "Profilo ritrovato");
            var work = p.Create("Lavoro");
            var file = p.PathOf(work);
            File.WriteAllText(file, "dati");
            var list = Path.Combine(folder, "profiles.json");
            using (File.Open(list, FileMode.Open, FileAccess.Read, FileShare.None))
                Check(FileError(() => p.Remove(work)) && File.Exists(file) && p.All.Count == 2, "elenco non salvabile: il profilo non si elimina e i file restano");
            Check(new Profiles(folder, "Personale").All.Count == 2, "e su disco è ancora elencato");

            File.Move(file, file + ".eliminato"); // come dopo un'interruzione a metà
            File.WriteAllText(Path.Combine(folder, "altro.txt.eliminato"), "non mio");
            new Profiles(folder, "Personale").PurgeRemoved();
            Check(File.Exists(file) && File.ReadAllText(file) == "dati", "file messo da parte di un profilo ancora elencato: si rimette, non si cancella");
            Check(File.Exists(Path.Combine(folder, "altro.txt.eliminato")), "si cancellano solo i file dei profili");

            int index = p.Remove(work);
            using (File.Open(list, FileMode.Open, FileAccess.Read, FileShare.None))
                Check(FileError(() => p.Restore(work, index)) && p.All.Count == 1 && File.Exists(file + ".eliminato"), "Annulla non salvabile: tutto resta com'era");
            p.Restore(work, index);
            Check(new Profiles(folder, "Personale").All.Count == 2 && File.Exists(file), "Annulla riuscito");

            File.WriteAllText(list, "{rovinato");
            var found = new Profiles(folder, "Personale", "Profilo ritrovato");
            Check(found.All.Count == 2 && found.All[1].FileName == work.FileName && found.All[1].Name == "Profilo ritrovato",
                "elenco rovinato: i profili rimasti su disco si ritrovano");
            Check(Directory.GetFiles(folder, "profiles.json.illeggibile-*").Length == 1, "l'elenco rovinato si mette da parte");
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
            string Order(SortBy by, bool down = false) => string.Join(",", v.Search("", by, down).Select(e => e.Title));
            Check(Order(SortBy.User) == "banca,Posta,Wi-Fi ufficio" && Order(SortBy.User, true) == "Wi-Fi ufficio,Posta,banca", "ordine per utente, anche al contrario");
            Check(Order(SortBy.Notes) == "banca,Wi-Fi ufficio,Posta" && Order(SortBy.Notes, true) == "Wi-Fi ufficio,banca,Posta", "per note: le celle vuote restano in fondo");
            Check(Order(SortBy.Title, true) == "Wi-Fi ufficio,Posta,banca", "titolo al contrario");
        }

        private static void CheckGenerator()
        {
            var all = Enumerable.Range(0, 500).Select(_ => PasswordGenerator.Create()).ToList();
            Check(all.All(p => p.Length == 16 && p.Any(char.IsUpper) && p.Any(char.IsLower) && p.Any(char.IsDigit) && p.Any(c => !char.IsLetterOrDigit(c))),
                "16 caratteri con maiuscole, minuscole, cifre e simboli");
            Check(all.Distinct().Count() == all.Count, "tutte diverse");
            Check(!all.Any(p => p.IndexOfAny("O0lI1".ToCharArray()) >= 0), "senza caratteri ambigui");

            var plain = Enumerable.Range(0, 300).Select(_ => PasswordGenerator.Create(7, CharSets.Upper | CharSets.Lower | CharSets.Digits)).ToList();
            Check(plain.All(p => p.Length == 7 && p.All(char.IsLetterOrDigit) && p.Any(char.IsUpper) && p.Any(char.IsLower) && p.Any(char.IsDigit)),
                "senza simboli: 7 caratteri, almeno uno per tipo scelto");
            Check(Enumerable.Range(0, 100).Select(_ => PasswordGenerator.Create(4, CharSets.Digits)).All(p => p.Length == 4 && p.All(char.IsDigit)), "solo numeri");
            Check(PasswordGenerator.Create(64, CharSets.Symbols).Length == 64, "fino a 64 caratteri");
            Check(Throws<ArgumentOutOfRangeException>(() => PasswordGenerator.Create(16, CharSets.None)), "almeno un tipo di carattere");
            Check(PasswordGenerator.Rate(7, CharSets.Upper | CharSets.Lower | CharSets.Digits) == Strength.Medium, "7 lettere e numeri: Media, come nella foto");
            Check(PasswordGenerator.Rate(4, CharSets.Digits) == Strength.Weak && PasswordGenerator.Rate(12, CharSets.All) == Strength.Good
                  && PasswordGenerator.Rate(16, CharSets.All) == Strength.Strong, "Debole, Buona, Forte");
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
            CheckProfileWindow();
            CheckGeneratorWindow();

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

            Click(Buttons(w).First(b => b.Content is "Genera password"));
            Pump();
            Check(w.OwnedWindows.OfType<GeneratorWindow>().Count() == 1, "Genera password apre la sua finestra");
            foreach (var open in w.OwnedWindows.ToList()) open.Close();
            Pump();
            w.Search.Text = "";
            Pump();
            Click(Buttons(w).First(x => Avalonia.Automation.AutomationProperties.GetName(x) == "Ordina per Utente"));
            Check(string.Join(",", w.Shown.Select(e => e.User)) == string.Join(",", w.Shown.Select(e => e.User).OrderBy(u => u, StringComparer.CurrentCultureIgnoreCase)),
                "clic su Utente: in ordine alfabetico di utente");
            Check(Buttons(w).Any(x => x.Content is TextBlock { Text: "Utente ▲" }), "la freccia indica la colonna ordinata");
            Click(Buttons(w).First(x => Avalonia.Automation.AutomationProperties.GetName(x) == "Ordina per Utente"));
            Check(w.Shown.First().User == w.Shown.Select(e => e.User).Max(StringComparer.CurrentCultureIgnoreCase) && Buttons(w).Any(x => x.Content is TextBlock { Text: "Utente ▼" }),
                "secondo clic: al contrario");
            Check(!Buttons(w).Any(x => Avalonia.Automation.AutomationProperties.GetName(x) == "Ordina per Password"), "le password nascoste non si ordinano");
            Save(w, "ordine");
            Click(Buttons(w).First(x => Avalonia.Automation.AutomationProperties.GetName(x) == "Ordina per Titolo"));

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

        private static void CheckGeneratorWindow()
        {
            foreach (var (language, look) in new[] { ("it", Appearance.Light), ("en", Appearance.Dark) })
            {
                Languages.Set(language);
                DockTheme.SetAppearance(Application.Current!, look);
                var shot = new GeneratorWindow((_, _) => true);
                shot.Show();
                Save(shot, "generatore-" + language);
                shot.Close();
            }
            Languages.Set("it");
            DockTheme.SetAppearance(Application.Current!, Appearance.Light);

            string? copied = null;
            bool secret = false;
            var g = new GeneratorWindow((t, s) => { copied = t; secret = s; return true; });
            g.Show();
            Pump();
            Check(g.Password.Length == 16 && g.Strength == Strength.Strong, "all'apertura: 16 caratteri, Forte");
            var first = g.Password;
            Click(Buttons(g).First(b => Avalonia.Automation.AutomationProperties.GetName(b) == "Un'altra password"));
            Check(g.Password != first && g.Password.Length == 16, "↻ crea un'altra password");
            g.Length = 7;
            Pump();
            var boxes = g.GetVisualDescendants().OfType<CheckBox>().ToList();
            Check(boxes.Select(c => c.Content as string).SequenceEqual(new[] { "Lettere maiuscole", "Lettere minuscole", "Numeri", "Simboli" }), "le quattro caselle");
            boxes[3].IsChecked = false;
            Pump();
            Check(g.Password.Length == 7 && g.Password.All(char.IsLetterOrDigit) && g.Strength == Strength.Medium
                  && g.GetVisualDescendants().OfType<TextBlock>().Any(t => t.Text == "Media"), "7 caratteri senza simboli: Media, come nella foto");
            boxes[0].IsChecked = false;
            boxes[1].IsChecked = false;
            Pump();
            Check(g.Password.All(char.IsDigit) && !boxes[2].IsEnabled, "l'ultima casella accesa non si spegne");
            boxes[1].IsChecked = true;
            Pump();
            Check(boxes[2].IsEnabled, "con due caselle accese si possono spegnere tutte e due");
            Click(Buttons(g).First(b => b.Content is "Copia password"));
            Check(copied == g.Password && secret && g.Status.Contains("30 secondi"), "Copia password: copiata come segreto, con l'avviso");
            g.Close();
            g.Length = 16;
            boxes.ForEach(c => c.IsChecked = true);
        }

        private static void CheckProfileWindow()
        {
            var folder = Path.Combine(_folder, "profili-tabella");
            var profiles = new Profiles(folder, "Personale");
            var home = profiles.All[0];
            var work = profiles.Create("Lavoro");
            Vault OpenProfile(Profile p) => new(profiles.PathOf(p), Protector());
            var homeVault = OpenProfile(home);
            homeVault.Add(Entry("Posta"));
            homeVault.Add(Entry("Banca"));
            homeVault.Save();
            var workVault = OpenProfile(work);
            workVault.Add(Entry("Intranet"));
            workVault.Save();

            Profile? chosen = null;
            var w = new VaultWindow(OpenProfile(home), (_, _) => true, profiles: new ProfileChoice(profiles, home, OpenProfile));
            w.ProfileChanged += (p, _) => chosen = p;
            w.Show();
            Save(w, "profili");
            Check(w.ProfileMenu.SequenceEqual(new[] { "Personale", "Lavoro", "Nuovo profilo…", "Rinomina il profilo…", "Elimina il profilo…" }), "menu dei profili");
            w.SwitchTo(work);
            Pump();
            Check(w.Active.Id == work.Id && chosen?.Id == work.Id && w.Shown.Single().Title == "Intranet", "cambiando profilo si vedono le sue password");

            w.BeginEdit(w.Shown[0]);
            w.SwitchTo(home);
            Pump();
            Check(OpenProfile(work).Entries.Single().Title == "Intranet" && OpenProfile(home).Entries.Count == 2, "una riga in modifica resta nel suo profilo");

            w.ClearAll();
            Pump();
            Check(w.Shown.Count == 0 && OpenProfile(home).Entries.Count == 0 && w.Status.Contains('2') && w.Status.Contains("Personale"), "Elimina tutto svuota il profilo attivo e lo dice");
            Check(OpenProfile(work).Entries.Count == 1, "gli altri profili non si toccano");
            w.Undo();
            Pump();
            Check(w.Shown.Count == 2 && OpenProfile(home).Entries.Count == 2, "Annulla rimette le password");

            w.AddEntry();
            w.KeyTextInput("Non salvata");
            using (File.Open(profiles.PathOf(home), FileMode.Open, FileAccess.Read, FileShare.None))
            {
                w.SwitchTo(work);
                Pump();
                Check(w.Active.Id == home.Id && w.Status.Length > 0, "salvataggio non riuscito: non si cambia profilo");
            }
            w.SwitchTo(work);
            Pump();
            Check(w.Active.Id == work.Id && OpenProfile(home).Entries.Any(e => e.Title == "Non salvata"), "al secondo tentativo si salva e si cambia");

            File.WriteAllText(profiles.PathOf(work), "rovinato");
            w.SwitchTo(home);
            w.SwitchTo(work);
            Pump();
            w.DeleteProfile(work);
            Check(profiles.All.Count == 2 && File.ReadAllText(profiles.PathOf(work)) == "rovinato", "un profilo illeggibile non si elimina");
            w.Close();

            DockTheme.SetAppearance(Application.Current!, Appearance.Light);
            var ask = new NameWindow(Text.T("profile.new.title"), Text.T("profile.new.body"), Text.T("profile.create"), "Lavoro",
                n => Profiles.Problem(n, profiles.All) is { } problem ? Text.T("profile.name." + problem) : null);
            ask.Show();
            ask.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
            Save(ask, "profilo-nuovo");
            Check(ask.IsVisible, "un nome già usato non chiude la finestra");
            ask.Close();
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
