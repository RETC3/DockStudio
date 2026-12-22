using Avalonia.Input.Platform;
using System;
using System.IO;
using System.Linq;
using Avalonia.Controls;
using Avalonia.Media;
using DockPost.Editor;
using DockPost.Engine;
using DockPost.Mail;
using DockPost.Views;

namespace DockPost.Checks
{
    /// <summary>Firme: salvataggio, passaggio dalla vecchia firma di testo, firma nel messaggio e finestra Firme.</summary>
    internal static class SignatureChecks
    {
        private static Signature Formatted(string name)
        {
            var doc = new RichDocument();
            doc.Insert(new Pos(0, 0), "Giulia Bianchi\nEsempio S.p.A.\nResponsabile acquisti\nTel. 06 0000000", default);
            doc.ApplyStyle(new Pos(0, 0), new Pos(0, 14), s => s with { Bold = true, Font = "Tahoma", Size = 10, Color = Color.Parse("#404040") });
            doc.ApplyStyle(new Pos(1, 0), new Pos(1, 14), s => s with { Bold = true, Font = "Tahoma", Size = 10, Color = Color.Parse("#404040") });
            doc.ApplyStyle(new Pos(2, 0), new Pos(2, 21), s => s with { Italic = true });
            return new Signature { Name = name, Paras = Signature.FromParas(doc.Paras) };
        }

        /// <summary>PNG di 1×1 pixel, per le prove senza finestre.</summary>
        private static readonly byte[] Pixel = Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mNk+M9QDwADhgGAWjR9awAAAABJRU5ErkJggg==");

        /// <summary>Una firma come quelle copiate da Gmail o Outlook: logo a sinistra, riga verticale, testo e link a destra.</summary>
        internal static string PastedSignature(string logoSrc) => $@"<html><body><!--StartFragment--><div dir=""ltr"">
<table cellpadding=""0"" cellspacing=""0"" style=""font-family:'Times New Roman',serif""><tbody><tr>
<td style=""padding-right:10px""><img src=""{logoSrc}"" width=""180"" alt=""Logo""></td>
<td style=""border-left:1px solid #d0d0d0;padding-left:10px;vertical-align:top"">
<p style=""margin:0""><span style=""font-size:12pt;color:#222222"">Giulia Bianchi</span></p>
<p style=""margin:0;font-size:10pt"">Acquisti</p>
<p style=""margin:0"">&nbsp;</p>
<p style=""margin:0""><b>+39 06 0000000</b></p>
<p style=""margin:0""><a href=""mailto:giulia@example.com"" style=""color:#1155CC"">giulia@example.com</a></p>
<p style=""margin:0""><a href=""https://esempio.it"">esempio.it</a></p>
</td></tr></tbody></table><hr></div><!--EndFragment--></body></html>";

        /// <summary>Lo stesso HTML com'è negli appunti di Windows: intestazione con le posizioni in byte UTF-8.</summary>
        internal static byte[] ClipboardHtml(string html)
        {
            const string header = "Version:0.9\r\nStartHTML:{0:D10}\r\nEndHTML:{1:D10}\r\nStartFragment:{2:D10}\r\nEndFragment:{3:D10}\r\nSourceURL:https://mail.example.com/\r\n";
            int headerLength = System.Text.Encoding.UTF8.GetByteCount(string.Format(header, 0, 0, 0, 0));
            int length = System.Text.Encoding.UTF8.GetByteCount(html);
            return System.Text.Encoding.UTF8.GetBytes(string.Format(header, headerLength, headerLength + length, headerLength, headerLength + length) + html);
        }

        /// <summary>Senza finestre: file, migrazione e documento.</summary>
        public static void Run(Action<bool, string> check, Func<string, string> tempFolder)
        {
            var folder = tempFolder("firme");
            try
            {
                // la firma di testo della 1.4 diventa una firma dell'elenco, usata solo nei nuovi messaggi
                var accounts = new AccountList(Path.Combine(folder, "accounts.json"));
                accounts.Add(new Account { Id = "a", DisplayName = "Mario Rossi", Email = "mario@example.com", Signature = "Mario Rossi\nTel. 1" });
                accounts.Add(new Account { Id = "b", DisplayName = "Mario Rossi", Email = "mario@example.org", Signature = "M." });
                accounts.Add(new Account { Id = "c", Email = "senza@example.org" });
                var path = Path.Combine(folder, "signatures.json");
                new SignatureList(path).Migrate(accounts);
                var list = new SignatureList(path);
                accounts = new AccountList(Path.Combine(folder, "accounts.json"));
                check(list.Items.Count == 2 && list.Items[0].Name == "Mario Rossi" && list.Items[1].Name == "Mario Rossi (2)", "vecchie firme di testo nell'elenco, con nomi diversi");
                check(list.For(accounts.Find("a"), false)?.ToDocument().ToPlainText().Replace("\r", "") == "Mario Rossi\nTel. 1" && list.For(accounts.Find("a"), true) == null
                      && accounts.Find("a")!.Signature == "" && accounts.Find("c")!.NewSignatureId == null, "firma di prima: nei nuovi messaggi sì, nelle risposte no");
                list.Migrate(accounts);
                check(list.Items.Count == 2, "passaggio fatto una volta sola");

                // formattazione e immagine salvate e rilette uguali
                var signature = Formatted("Ufficio");
                var doc = signature.ToDocument();
                doc.InsertImage(doc.End, new byte[] { 1, 2, 3 }, "logo.png", "image/png");
                doc.Paras.First(p => p.Image != null).ImageWidth = 200;
                doc.Paras[0].Align = TextAlignment.Center;
                signature.Paras = Signature.FromParas(doc.Paras);
                list.Replace(new[] { signature });
                var read = new SignatureList(path).Items.Single().ToDocument();
                check(SignatureList.Fingerprint(read.Paras) == SignatureList.Fingerprint(doc.Paras) && read.Paras[0].Runs[0].Style == doc.Paras[0].Runs[0].Style
                      && read.Paras[0].Align == TextAlignment.Center, "firma formattata salvata e riletta uguale");
                var images = new System.Collections.Generic.List<(string, string, byte[], string)>();
                var html = read.ToHtml("Segoe UI", 11, images);
                check(html.Contains("font-family:Tahoma") && html.Contains("color:#404040") && html.Contains("width=\"200\"") && images.Count == 1, "HTML della firma: carattere, colore, immagine con la sua larghezza");

                File.WriteAllText(path, "{ rotto");
                check(new SignatureList(path).Items.Count == 0 && Directory.GetFiles(folder, "signatures.json.damaged-*").Length == 1, "file delle firme illeggibile tenuto da parte");

                // la firma nel messaggio: si mette, si cambia, si toglie, senza toccare il testo
                var one = RichDocument.FromPlainText("UNO\nuno");
                var two = RichDocument.FromPlainText("DUE");
                string Plain(RichDocument d) => d.ToPlainText().Replace("\r", "");
                var message = new RichDocument();
                message.SetSignature(one);
                check(Plain(message) == "\n\nUNO\nuno" && !message.Paras[0].Signature, "messaggio vuoto: righe libere sopra la firma");
                message.Insert(new Pos(0, 0), "Ciao", default);
                message.SetSignature(two);
                check(Plain(message) == "Ciao\n\nDUE", "cambio di firma: il testo resta");
                // Invio davanti alla firma e in fondo: le righe nuove sono testo del messaggio
                message.Insert(new Pos(2, 0), "\n", default);
                message.Insert(new Pos(2, 0), "sopra", default);
                message.Insert(message.End, "\nsotto", default);
                message.SetSignature(null);
                check(Plain(message) == "Ciao\n\nsopra\nsotto", $"righe scritte attorno alla firma: restano ({Plain(message).Replace("\n", "/")})");
                var body = RichDocument.FromPlainText("Testo del link");
                body.SetSignature(one);
                check(Plain(body) == "Testo del link\n\nUNO\nuno", "testo già scritto: firma in fondo");

                var target = RichDocument.FromPlainText("ab");
                var end = target.InsertDocument(new Pos(0, 1), one);
                check(Plain(target) == "a\nUNO\nuno\nb" && end == new Pos(2, 3), "biglietto inserito a metà di una riga");
                var card = new BusinessCard { Name = "Anna Verdi", Company = "Esempio", Email = "anna@example.com" };
                var classic = card.ToDocument(CardLayout.Classic);
                check(Plain(classic) == "Anna Verdi\nEsempio\n\nanna@example.com" && classic.Paras[3].Runs[0].Style.Link == "mailto:anna@example.com", "biglietto da visita: solo i campi pieni, indirizzo cliccabile");
                check(Plain(card.ToDocument(CardLayout.Compact)) == "Anna Verdi – Esempio\nanna@example.com", "modello compatto");

                // firma incollata da una mail: formattazione, immagini e logo accanto al testo
                var logoFile = Path.Combine(folder, "logo copiato.png");
                File.WriteAllBytes(logoFile, Pixel);
                var copied = PastedSignature(new Uri(logoFile).AbsoluteUri) + "<p>àèìòù €</p>";
                var back = HtmlPaste.FromClipboard(ClipboardHtml(copied), out var source);
                check(back == copied && source == "https://mail.example.com/", "appunti di Windows: l'HTML intero con le lettere accentate, e la pagina d'origine");
                var pasted = HtmlPaste.ToDocumentAsync(PastedSignature(new Uri(logoFile).AbsoluteUri), null, default).GetAwaiter().GetResult();
                var ps = pasted.Paras;
                check(ps.Count == 7 && ps[0] is { Image: not null, ImageBeside: true, BesideRule: true, ImageWidth: 180 } && ps.Skip(1).All(p => p.Beside),
                      $"incolla: logo largo 180 con il testo accanto e la riga verticale ({ps.Count} paragrafi: {Plain(pasted).Replace("\n", "/")})");
                check(Plain(pasted) == "[logo copiato.png]\nGiulia Bianchi\nAcquisti\n\n+39 06 0000000\ngiulia@example.com\nesempio.it", $"incolla: righe come nella mail, compresa quella vuota ({Plain(pasted).Replace("\n", "/")})");
                var nameStyle = ps[1].Runs[0].Style;
                check(nameStyle.Font == "Times New Roman" && nameStyle.Size == 12 && nameStyle.Color == Color.Parse("#222222"), $"incolla: carattere, dimensione e colore ({nameStyle.Font} {nameStyle.Size} {nameStyle.Color})");
                check(ps[2].Runs[0].Style.Size == 10 && ps[4].Runs[0].Style.Bold, "incolla: dimensione dal paragrafo, grassetto");
                check(ps[5].Runs[0].Style is { Link: "mailto:giulia@example.com", Underline: true } && ps[5].Runs[0].Style.Color == Color.Parse("#1155CC")
                      && ps[6].Runs[0].Style.Link == "https://esempio.it/", "incolla: link con il loro colore");
                var sentImages = new System.Collections.Generic.List<(string ContentId, string Name, byte[] Data, string ContentType)>();
                var sent = pasted.ToHtml("Segoe UI", 11, sentImages);
                check(sent.Contains("<table") && sent.Contains("border-right:1px solid") && sentImages.Count == 1 && sent.Contains("width=\"180\"")
                      && sent.IndexOf("<img", StringComparison.Ordinal) < sent.IndexOf("Giulia Bianchi", StringComparison.Ordinal), "firma inviata: tabella con il logo a sinistra, la riga e il testo a destra");
                var saved = new Signature { Name = "Incollata", Paras = Signature.FromParas(ps) }.ToDocument();
                check(saved.Paras[0].ImageBeside && saved.Paras[0].BesideRule && saved.Paras.Skip(1).All(p => p.Beside), "firma salvata e riletta: il testo resta accanto al logo");
                var split = saved.SplitParagraph(new Pos(saved.Paras.Count - 1, saved.Paras[^1].Length));
                check(saved.Paras[split.Para].Beside && saved.BesideCount(0) == 7, "Invio nel testo accanto al logo: la riga nuova resta accanto");
                saved.SetBeside(saved.Paras[0], false, false);
                check(!saved.Paras[0].ImageBeside && saved.Paras.All(p => !p.Beside) && !saved.ToHtml("Segoe UI", 11, new()).Contains("<table"), "testo sotto l'immagine: niente più tabella");
                saved.SetBeside(saved.Paras[0], true, false);
                check(saved.BesideCount(0) == 2 && saved.Paras[1].Beside && !saved.Paras[3].Beside, $"testo accanto di nuovo: fino alla prima riga vuota ({saved.BesideCount(0)})");
                var noImage = HtmlPaste.ToDocument("<p style='color:rgb(200, 0, 0)'>Solo <i>testo</i></p><p><img src='cid:non-trovata' alt='logo'></p>", new System.Collections.Generic.Dictionary<string, (byte[], string, string)>());
                check(Plain(noImage) == "Solo testo\nlogo" && noImage.Paras[0].Runs[0].Style.Color == Color.FromRgb(200, 0, 0) && noImage.Paras[0].Runs[1].Style.Italic,
                      $"incolla: colore rgb(), corsivo; immagine introvabile: resta il testo alternativo ({Plain(noImage).Replace("\n", "/")})");
            }
            finally { try { Directory.Delete(folder, true); } catch { } }
        }

        /// <summary>Finestra Firme e scrittura, sulla casella di prova.</summary>
        public static void Windows(Action<bool, string> check, MailSession session, Action pump, Action<Window, string> save, string suffix)
        {
            Paste(check, pump);
            var first = session.Accounts.Items[0];
            var second = new Account { Id = "altro", DisplayName = first.DisplayName, Email = "giulia@example.org" };
            session.Accounts.Add(second);

            // prima di creare firme: una finestra di scrittura appena aperta non ha niente da perdere
            var blank = new ComposeWindow(session, new Draft { AccountId = first.Id });
            blank.Show();
            pump();
            check(!blank.Composer.HasWork, "messaggio nuovo senza firma: niente da salvare");
            blank.Close();

            var empty = new SignatureWindow(session, first.Id);
            empty.Show();
            pump();
            save(empty, "firme-vuota-" + suffix);
            empty.AddForChecks("Ufficio");
            empty.Editor.InsertDocument(Formatted("").ToDocument());
            check(empty.DefaultsForChecks == (1, 0), "la prima firma è quella dei nuovi messaggi");
            empty.AddForChecks("Breve");
            empty.Editor.InsertText("G. Bianchi");
            empty.RepliesForChecks(2);
            empty.SelectForChecks(0);
            pump();
            check(empty.Editor.Document.Paras.Count == 4 && empty.Editor.Document.Paras[0].Runs[0].Style.Bold, "cambiando firma nell'elenco le modifiche restano");
            check(session.Signatures.Items.Count == 0, "niente di scritto prima di Salva");
            check(empty.SaveForChecks() && session.Signatures.Items.Count == 2 && empty.Saved, "Salva scrive le firme");
            save(empty, "firme-" + suffix);
            empty.TemplateForChecks(CardLayout.Accent);
            pump();
            save(empty, "firme-modello-" + suffix);
            empty.Editor.Undo();
            check(empty.Editor.Document.Paras[0].Text == "Giulia Bianchi" && empty.Editor.Document.Paras.Count == 4, "Ctrl+Z dopo un modello torna alla firma di prima");
            empty.SaveForChecks();

            // firma incollata da una mail: logo con il testo accanto e la riga verticale
            var logo = new Border
            {
                Width = 240, Height = 90, Background = Brushes.White,
                Child = new TextBlock { Text = "ESEMPIO", FontSize = 44, FontWeight = FontWeight.Black, Foreground = Brushes.Black, HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Center, VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center },
            };
            logo.Measure(new Avalonia.Size(240, 90));
            logo.Arrange(new Avalonia.Rect(0, 0, 240, 90));
            using var bitmap = new Avalonia.Media.Imaging.RenderTargetBitmap(new Avalonia.PixelSize(240, 90));
            bitmap.Render(logo);
            using var png = new MemoryStream();
            bitmap.Save(png, Avalonia.Media.Imaging.PngBitmapEncoderOptions.Default);
            var images = new System.Collections.Generic.Dictionary<string, (byte[], string, string)> { ["logo.png"] = (png.ToArray(), "image/png", "logo.png") };
            empty.AddForChecks("Incollata");
            empty.Editor.PasteDocument(HtmlPaste.ToDocument(PastedSignature("logo.png"), images));
            pump();
            check(empty.Editor.Document.BesideCount(0) == 6, $"finestra Firme: firma incollata con il testo accanto al logo ({empty.Editor.Document.BesideCount(0)})");
            save(empty, "firme-incollata-" + suffix);
            empty.Close();

            var card = new BusinessCardWindow(new BusinessCard { Name = "Giulia Bianchi", Email = first.Email });
            card.Show();
            pump();
            save(card, "biglietto-" + suffix);
            card.Close();

            // nuovo messaggio: firma dei nuovi messaggi; cambiando account cambia, se non è stata ritoccata
            var compose = new ComposeWindow(session, new Draft { AccountId = first.Id });
            compose.Show();
            pump();
            var c = compose.Composer;
            string Signed() => string.Join("/", c.Editor.Document.SignatureParas.Select(p => p.Text));
            check(Signed().StartsWith("Giulia Bianchi/Esempio S.p.A.") && !c.HasWork, $"nuovo messaggio con la sua firma ({Signed()}, da salvare: {c.HasWork})");
            save(compose, "scrittura-firma-" + suffix);
            c.CollectForChecks();
            check(c.Draft.HtmlBody!.Contains("font-family:Tahoma") && c.Draft.Body.Contains("Esempio S.p.A."), "la firma formattata parte con il messaggio");
            c.ChooseAccountForChecks(1);
            check(Signed() == "", "account senza firma: la firma si toglie");
            c.ChooseAccountForChecks(0);
            check(Signed().StartsWith("Giulia Bianchi"), "tornando al primo account la firma torna");
            c.Editor.SetCaret(c.Editor.Document.End);
            c.Editor.InsertText(" (interno 5)");
            c.ChooseAccountForChecks(1);
            check(Signed().EndsWith("(interno 5)"), "firma ritoccata nel messaggio: non si tocca");
            var menu = new MenuFlyout();
            c.FillSignatureMenuForChecks(menu);
            check(menu.Items.Count == 5, $"menu Firma: due firme, nessuna, separatore e Firme… ({menu.Items.Count})");
            ((MenuItem)menu.Items[1]!).RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(MenuItem.ClickEvent));
            check(Signed() == "G. Bianchi", "menu Firma: la firma scelta prende il posto dell'altra");
            c.Editor.Undo();
            check(Signed().EndsWith("(interno 5)"), "Ctrl+Z annulla il cambio di firma");
            compose.Composer.Editor.Document = new RichDocument();

            var reply = new InlineComposer(session, new Draft { AccountId = first.Id, IsResponse = true });
            check(string.Concat(reply.Editor.Document.SignatureParas.Select(p => p.Text)) == "G. Bianchi", "risposta con la firma delle risposte");

            var again = new SignatureWindow(session, first.Id);
            again.SelectForChecks(1);
            again.DeleteForChecks();
            check(again.DefaultsForChecks == (1, 0), "firma eliminata: tolta anche dalle predefinite");
            again.SaveForChecks();
            check(session.Signatures.Items.Count == 1 && first.ReplySignatureId == null, "eliminazione salvata");
            session.Signatures.Replace(Array.Empty<Signature>());
            session.Accounts.Remove(second.Id);
            first.NewSignatureId = first.ReplySignatureId = null;
        }
        /// <summary>Aspetta un lavoro asincrono facendo girare la coda dell'interfaccia (al massimo 10 secondi).</summary>
        private static void Until(System.Threading.Tasks.Task task, Action pump)
        {
            var end = DateTime.Now.AddSeconds(10);
            while (!task.IsCompleted && DateTime.Now < end) { pump(); System.Threading.Thread.Sleep(20); }
        }

        /// <summary>Incolla dagli appunti: il testo arriva; con gli appunti vuoti l'editor lo dice invece di non fare niente.</summary>
        private static void Paste(Action<bool, string> check, Action pump)
        {
            var editor = new RichTextEditor { PasteFormatted = true, MinHeight = 100 };
            var window = new Window { Width = 400, Height = 200, Content = editor };
            window.Show();
            pump();
            bool nothing = false;
            editor.PasteFoundNothing += () => nothing = true;
            var cb = window.Clipboard!;
            Until(cb.SetTextAsync("Giulia Bianchi"), pump);
            Until(editor.PasteAsync(), pump);
            pump();
            check(editor.Document.ToPlainText().Contains("Giulia Bianchi") && !nothing, "Incolla: il testo degli appunti arriva");
            Until(cb.ClearAsync(), pump);
            Until(editor.PasteAsync(), pump);
            pump();
            check(nothing, "Incolla con gli appunti vuoti: lo dice, invece di non fare niente");
            window.Close();
        }
    }
}
