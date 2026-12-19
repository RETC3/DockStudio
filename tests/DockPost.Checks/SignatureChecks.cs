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
            }
            finally { try { Directory.Delete(folder, true); } catch { } }
        }

        /// <summary>Finestra Firme e scrittura, sulla casella di prova.</summary>
        public static void Windows(Action<bool, string> check, MailSession session, Action pump, Action<Window, string> save, string suffix)
        {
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
    }
}
