using System;
using System.IO;
using System.Linq;
using System.Threading;
using Avalonia;
using Avalonia.Headless;
using Avalonia.Threading;
using DockPost;
using DockPost.Engine;
using DockPost.Mail;
using DockPost.Views;
using DockStudio.Core.Localization;
using DockStudio.UI;
using MimeKit;

namespace DockPost.Checks
{
    public sealed class TestApp : Application
    {
        public override void Initialize() => DockTheme.Apply(this, AppInfo.Accent);
    }

    internal static class Program
    {
        private static int _failures;
        private static string _images = "";

        private static int Main(string[] args)
        {
            // impostazioni della casella di prova (cartella temporanea): i controlli non toccano quelle vere dell'utente
            App.Start = new StartOptions(true, Automatic: false);
            _images = Path.GetFullPath(args.Length > 0 ? args[0] : Path.Combine(Path.GetTempPath(), "dockpost-checks"));
            Directory.CreateDirectory(_images);
            Section("Testi", CheckTexts);
            Section("Riconoscimento del provider", CheckProviders);
            Section("Lettura sicura dell'HTML", CheckHtml);
            Section("Testo semplice", CheckPlainText);
            Section("Messaggio con allegati", CheckContent);
            Section("Risposte e inoltri", CheckCompose);
            Section("Archivio locale", CheckStore);
            Section("Ricerca", CheckSearch);
            Section("Tipi di cartella", CheckFolderKinds);
            Section("Editor di testo ricco", CheckEditorDocument);
            Section("Gruppi per data e avatar", CheckGroups);
            Section("Stampa e allegati", CheckExport);
            Section("Suggerimenti dei destinatari", CheckAddressBook);
            Section("Link mailto", CheckMailto);
            Section("Tipi di account", CheckAccountKinds);
            Section("Invio con Microsoft Graph", CheckGraphSend);
            Section("Aggiornamenti di prova", CheckLocalFeed);
            if (OperatingSystem.IsWindows()) Section("Gestore credenziali di Windows", CheckCredentials);
            Section("Finestre", CheckWindows);
            // Copertina del sito (site/public/apps/dockpost/copertina.png): DOCKPOST_COVER=<file png>.
            if (Environment.GetEnvironmentVariable("DOCKPOST_COVER") is { Length: > 0 } cover)
                Section("Copertina del sito", () => MakeCover(cover));

            Console.WriteLine();
            Console.WriteLine($"Immagini: {_images}");
            Console.WriteLine(_failures == 0 ? "Tutti i controlli superati." : $"{_failures} controlli NON superati.");
            return _failures == 0 ? 0 : 1;
        }

        private static void Section(string name, Action body)
        {
            Console.WriteLine();
            Console.WriteLine($"== {name}");
            try { body(); }
            catch (Exception ex)
            {
                Console.WriteLine($"  ERRORE  eccezione: {ex.GetType().Name}: {ex.Message}");
                Console.WriteLine(ex.StackTrace);
                _failures++;
            }
        }

        private static void Check(bool ok, string what)
        {
            Console.WriteLine($"  {(ok ? "OK    " : "ERRORE")}  {what}");
            if (!ok) _failures++;
        }

        private static string TempFolder(string name)
        {
            var path = Path.Combine(Path.GetTempPath(), $"dockpost-{name}-{Guid.NewGuid():N}"[..40]);
            Directory.CreateDirectory(path);
            return path;
        }

        // ---- Motore --------------------------------------------------------------------------------------

        private static void CheckTexts()
        {
            var problems = Text.Strings.Problems();
            Check(problems.Count == 0, "italiano e inglese hanno le stesse chiavi e gli stessi segnaposto"
                                       + (problems.Count > 0 ? ": " + string.Join("; ", problems) : ""));
            foreach (var key in new[] { "provider.note.gmail", "provider.note.appPassword", "provider.note.guess" })
                Check(Text.Strings.Get(key, "en") != key, $"testo {key}");
        }

        private static void CheckProviders()
        {
            var gmail = Providers.FromKnown("Mario.Rossi@Gmail.com");
            Check(gmail is { ProviderId: "gmail", Imap.Host: "imap.gmail.com", Imap.Port: 993, ServerSavesSent: true, NoteKey: "provider.note.gmail" },
                "Gmail riconosciuto (con l'avvertenza della password per le app)");
            var outlook = Providers.FromKnown("anna@hotmail.it");
            Check(outlook is { Auth: AuthKind.Microsoft, Smtp.Security: Security.StartTls }, "Hotmail → accesso Microsoft, SMTP con STARTTLS");
            Check(Providers.FromKnown("x@libero.it")?.Imap.Host == "imapmail.libero.it", "Libero");
            Check(Providers.FromKnown("x@azienda-sconosciuta.it") == null, "dominio sconosciuto: niente dall'elenco interno");
            Check(Providers.DomainOf("senza-chiocciola") == null && Providers.DomainOf("a@b") == null && Providers.DomainOf("a b@c.it") == null,
                "indirizzi non validi rifiutati");
            Check(Providers.BaseDomain("mx1.mail.aruba.it") == "aruba.it", "dominio base di un server MX");

            const string xml = """
                <clientConfig version="1.1"><emailProvider id="esempio.it">
                  <displayName>Posta Esempio</displayName><displayShortName>Esempio</displayShortName>
                  <incomingServer type="pop3"><hostname>pop.esempio.it</hostname><port>995</port><socketType>SSL</socketType></incomingServer>
                  <incomingServer type="imap"><hostname>imap.esempio.it</hostname><port>993</port><socketType>SSL</socketType><username>%EMAILLOCALPART%</username></incomingServer>
                  <outgoingServer type="smtp"><hostname>smtp.%EMAILDOMAIN%</hostname><port>587</port><socketType>STARTTLS</socketType><username>%EMAILADDRESS%</username></outgoingServer>
                </emailProvider></clientConfig>
                """;
            var parsed = Providers.ParseAutoconfig(xml, "luca@esempio.it", "autoconfig");
            Check(parsed is { Name: "Esempio", Imap.Host: "imap.esempio.it", Smtp.Host: "smtp.esempio.it", Smtp.Port: 587, UserName: "luca" },
                "configurazione automatica letta (IMAP al posto di POP, segnaposto sostituiti)");
            var plain = xml.Replace("<socketType>SSL</socketType><username>%EMAILLOCALPART%", "<socketType>plain</socketType><username>%EMAILLOCALPART%");
            Check(Providers.ParseAutoconfig(plain, "luca@esempio.it", "autoconfig") == null, "server senza protezione rifiutato");
            Check(Providers.ParseAutoconfig("<non-xml", "a@b.it", "x") == null, "XML rovinato: nessun errore, nessun risultato");
        }

        private static void CheckHtml()
        {
            const string html = """
                <html><head><title>T</title><style>body{color:red}</style><script>alert('x')</script></head>
                <body onload="steal()">
                  <h1>Benvenuto</h1>
                  <p>Ciao <b>Anna</b>, <i>ecco</i> il <a href="https://example.com/doc">documento</a>
                     e un <a href="javascript:alert(1)">link cattivo</a>.</p>
                  <div style="display:none">nascosto</div>
                  <ul><li>uno</li><li>due<ol><li>a</li></ol></li></ul>
                  <blockquote><p>citato</p><blockquote>citato due volte</blockquote></blockquote>
                  <img src="https://tracker.example.com/p.gif" width="1" height="1">
                  <img src="https://example.com/foto.jpg" alt="Foto">
                  <img src="cid:logo@x" alt="Logo">
                  <form><input value="password"><button>Invia</button></form>
                  <iframe src="https://example.com"></iframe>
                  <hr><pre>  codice   spazi</pre>
                </body></html>
                """;
            var embedded = new byte[] { 1, 2, 3 };
            var blocks = Blocks.FromHtml(html, cid => cid == "logo@x" ? embedded : null);
            var text = Blocks.ToPlainText(blocks);
            Check(!text.Contains("alert") && !text.Contains("color:red") && !text.Contains("nascosto"), "script, stili e testo nascosto esclusi");
            Check(!text.Contains("password") && !text.Contains("Invia"), "moduli esclusi");
            var paragraphs = blocks.OfType<Paragraph>().ToList();
            Check(paragraphs.FirstOrDefault()?.Style == BlockStyle.Heading1, "titolo riconosciuto");
            var greeting = paragraphs.First(p => p.PlainText.StartsWith("Ciao"));
            Check(greeting.Runs.Any(r => r.Bold && r.Text == "Anna") && greeting.Runs.Any(r => r.Italic && r.Text == "ecco"), "grassetto e corsivo");
            Check(greeting.Runs.Any(r => r.Link == "https://example.com/doc"), "link https mantenuto");
            Check(greeting.Runs.All(r => r.Link == null || !r.Link.StartsWith("javascript")), "link javascript: tolto");
            Check(paragraphs.Any(p => p.Bullet == "•" && p.PlainText == "uno") && paragraphs.Any(p => p.Bullet == "1." && p.ListLevel == 2),
                "elenchi puntati e numerati annidati");
            Check(paragraphs.Any(p => p.QuoteLevel == 1 && p.PlainText == "citato") && paragraphs.Any(p => p.QuoteLevel == 2),
                "citazioni su due livelli");
            var images = blocks.OfType<ImageBlock>().ToList();
            Check(images.Count(i => i.RemoteUrl != null) == 1, "immagine remota segnata (il pixel spia 1×1 no)");
            Check(images.Any(i => i.Data == embedded), "immagine interna (cid:) presa dal messaggio");
            Check(blocks.OfType<RuleBlock>().Any(), "linea orizzontale");
            Check(paragraphs.Any(p => p.Style == BlockStyle.Preformatted && p.PlainText.Contains("  codice   spazi")), "testo preformattato con gli spazi");
            Check(Blocks.SafeLink("file:///C:/Windows") == null && Blocks.SafeLink("mailto:a@b.it") != null, "solo http, https e mailto");

            // HTML enorme o annidato all'eccesso: nessun errore
            var deep = string.Concat(Enumerable.Repeat("<div>", 5000)) + "fondo" + string.Concat(Enumerable.Repeat("</div>", 5000));
            Blocks.FromHtml(deep);
            Check(true, "HTML annidato 5000 volte letto senza errori");
        }

        private static void CheckPlainText()
        {
            var blocks = Blocks.FromText("Ciao,\nriga due\n\n> citato\n>> due volte\n\nvedi https://example.com/a.");
            var p = blocks.OfType<Paragraph>().ToList();
            Check(p.Count == 4, $"quattro paragrafi ({p.Count})");
            Check(p[0].PlainText == "Ciao,\nriga due", "a capo dentro il paragrafo");
            Check(p[1].QuoteLevel == 1 && p[2].QuoteLevel == 2, "livelli di citazione");
            Check(p[3].Runs.Any(r => r.Link == "https://example.com/a"), "indirizzo web riconosciuto (senza il punto finale)");
            Check(Blocks.Preview("  uno\n\n due   tre ", 7) == "uno due…", "anteprima compressa e tagliata");
        }

        private static MimeMessage SampleMessage()
        {
            var m = new MimeMessage();
            m.From.Add(new MailboxAddress("Anna Verdi", "anna@example.com"));
            m.To.Add(new MailboxAddress("Giulia", "giulia@example.com"));
            m.To.Add(new MailboxAddress("Marco", "marco@example.com"));
            m.Cc.Add(new MailboxAddress("Sara", "sara@example.com"));
            m.Subject = "RE: R: Preventivo";
            m.MessageId = "abc@example.com";
            m.Date = new DateTimeOffset(2026, 11, 20, 9, 0, 0, TimeSpan.FromHours(1));
            var body = new BodyBuilder { TextBody = "Testo del messaggio.\nSeconda riga.", HtmlBody = "<p>Testo del messaggio.</p>" };
            body.Attachments.Add("../../etc/con:fig?.txt", new byte[] { 65, 66, 67 }, new ContentType("text", "plain"));
            body.Attachments.Add("programma.exe", new byte[10], new ContentType("application", "octet-stream"));
            m.Body = body.ToMessageBody();
            return m;
        }

        private static void CheckContent()
        {
            var content = MessageContent.From(SampleMessage());
            Check(content.Attachments.Count == 2, "due allegati");
            var name = content.Attachments[0].FileName;
            Check(!name.Contains('/') && !name.Contains('\\') && !name.Contains(':') && !name.Contains('?'), $"nome dell'allegato reso sicuro: {name}");
            using var ms = new MemoryStream();
            content.WriteAttachment(0, ms);
            Check(ms.ToArray().SequenceEqual(new byte[] { 65, 66, 67 }), "contenuto dell'allegato decodificato");
            Check(Shell.IsDangerous("programma.exe") && Shell.IsDangerous("x.JS") && !Shell.IsDangerous("foto.jpg"), "file eseguibili riconosciuti");
            Check(content.PlainText.StartsWith("Testo del messaggio."), "testo semplice per ricerca e risposte");
        }

        private static void CheckCompose()
        {
            var me = new Account { Id = "me", DisplayName = "Giulia", Email = "giulia@example.com" };
            var content = MessageContent.From(SampleMessage());
            var reply = Composer.Respond(DraftKind.Reply, content, me);
            Check(reply.Subject == "Re: Preventivo", $"oggetto della risposta: {reply.Subject}");
            Check(reply.To == "Anna Verdi <anna@example.com>" && reply.Cc == "", "risposta al solo mittente");
            Check(reply.InReplyTo == "abc@example.com" && reply.References.Contains("abc@example.com"), "risposta collegata alla conversazione");
            Check(reply.Body == "" && reply.QuotedText!.Contains("> Testo del messaggio.") && reply.QuotedText.Contains("> Seconda riga."), "originale citato sotto il testo");
            Check(reply.QuotedText.StartsWith("Da: Anna Verdi") && reply.QuotedHtml!.Contains("<b>Inviato:</b>") && reply.QuotedHtml.Contains("Testo del messaggio."),
                "intestazione Da/Inviato/A/Oggetto e HTML dell'originale");
            var all = Composer.Respond(DraftKind.ReplyAll, content, me);
            Check(all.Cc.Contains("marco@example.com") && all.Cc.Contains("sara@example.com") && !all.Cc.Contains("giulia@example.com"),
                "rispondi a tutti: gli altri in Cc, senza sé stessi");
            var forward = Composer.Respond(DraftKind.Forward, content, me);
            Check(forward.Subject == "I: Preventivo" && forward.To == "" && forward.CarriedAttachments.Count == 2, "inoltro con gli allegati");

            var draft = new Draft { AccountId = "me", To = "anna@example.com; \"Rossi, Marco\" <marco@example.com>", Subject = "Prova", Body = "Ciao <script>\n> citato\nhttps://example.com" };
            var message = Composer.Build(draft, me);
            var withQuote = Composer.Build(reply, me);
            Check(withQuote.TextBody!.Contains("> Seconda riga.") && withQuote.HtmlBody!.Contains("Testo del messaggio."), "risposta inviata con l'originale citato");
            reply.Importance = MessageImportance.High;
            reply.RequestReadReceipt = true;
            var flagged = Composer.Build(reply, me);
            Check(flagged.Importance == MessageImportance.High && flagged.Headers.Contains(HeaderId.DispositionNotificationTo), "priorità alta e conferma di lettura");
            reply.PlainTextOnly = true;
            Check(Composer.Build(reply, me).HtmlBody == null, "solo testo normale");
            var unfinished = new Draft { AccountId = "me", To = "anna@exam", Subject = "a metà" };
            Check(Composer.Build(unfinished, me, forDraft: true).To.Count == 0, "bozza con un indirizzo incompleto salvata comunque");
            Check(message.To.Mailboxes.Count() == 2, "due destinatari (anche con la virgola nel nome)");
            Check(message.HtmlBody!.Contains("&lt;script&gt;") && !message.HtmlBody.Contains("<script>"), "testo protetto nell'HTML");
            Check(message.HtmlBody.Contains("<blockquote") && message.HtmlBody.Contains("href=\"https://example.com/\""), "citazione e link nell'HTML");
            Check(message.TextBody?.Replace("\r\n", "\n").TrimEnd() == draft.Body, "parte di testo semplice");
            bool threw = false;
            try { Composer.ParseAddresses("anna@example.com, non-un-indirizzo"); }
            catch (AddressException ex) { threw = ex.Address == "non-un-indirizzo"; }
            Check(threw, "indirizzo non valido segnalato");
        }

        private static void CheckStore()
        {
            var folder = TempFolder("store");
            try
            {
                var store = new MailStore(folder);
                var account = SampleMailbox.Fill(store);
                var folders = store.Folders(account.Id);
                Check(folders.Count == 7 && folders[0].Kind == FolderKind.Inbox, "cartelle con la Posta in arrivo per prima");
                Check(folders.Single(f => f.Path == "Lavoro/Clienti").Depth == 1, "sottocartella");
                var inbox = folders[0];
                Check(inbox.Unread == 2 && inbox.Total == 7, $"7 messaggi, 2 da leggere ({inbox.Total}, {inbox.Unread})");
                var rows = store.Messages(inbox.Id);
                Check(rows.Count == 7 && rows[0].Date > rows[^1].Date, "dal più recente");
                Check(rows.All(r => r.HasBody), "contenuti salvati");
                var missing = store.MissingBodies(account.Id, 50, MailClient.PrefetchMaxSize);
                Check(missing.Count > 0 && missing.All(m => !m.HasBody && m.FolderId != inbox.Id), $"in sottofondo solo i messaggi senza contenuto ({missing.Count})");
                Check(store.MissingBodies(account.Id, 50, 0).Count == 0, "in sottofondo niente messaggi troppo grandi");
                var first = rows[0];
                store.SetFlags(inbox.Id, first.Uid, seen: true, flagged: true);
                var again = store.Message(first.Id)!;
                Check(again.Seen && again.Flagged, "letto e contrassegnato");
                store.ApplyFlags(inbox.Id, new[] { (first.Uid, false, false, true) });
                again = store.Message(first.Id)!;
                Check(!again.Seen && !again.Flagged && again.Answered, "stati dal server applicati");
                var before = Directory.GetFiles(store.BodiesFolder).Length;
                store.RemoveUids(inbox.Id, new[] { first.Uid });
                Check(store.Message(first.Id) == null, "messaggio sparito dal server tolto");
                Check(store.SweepBodies() == 1 && Directory.GetFiles(store.BodiesFolder).Length == before - 1, "contenuto non più usato cancellato");
                store.ResetFolder(inbox.Id, 999);
                Check(store.Messages(inbox.Id).Count == 0 && store.FolderById(inbox.Id)!.UidValidity == 999, "UIDVALIDITY cambiato: cartella svuotata");
                Check(store.KnownAddresses("ann").Any(a => a.Address == "anna@example.com"), "indirizzi conosciuti per i suggerimenti");
                store.RemoveFoldersExcept(account.Id, new[] { "INBOX", "Sent" });
                Check(store.Folders(account.Id).Count == 2, "cartelle sparite dal server tolte");
                store.RemoveAccount(account.Id);
                Check(store.Folders(account.Id).Count == 0, "account rimosso con la sua posta");

                // un secondo archivio sulla stessa cartella legge quello che c'è
                var reopened = new MailStore(folder);
                Check(reopened.Folders(account.Id).Count == 0, "archivio riaperto");
            }
            finally
            {
                Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
                try { Directory.Delete(folder, true); } catch { }
            }
        }

        private static void CheckSearch()
        {
            var q = SearchQuery.Parse("budget da:anna ha:allegato -bozza dopo:2026-10-01 è:nonletto \"due parole\" is:flagged");
            Check(q.Words.SequenceEqual(new[] { "budget", "due parole" }), "parole libere (anche tra virgolette)");
            Check(q.From.Single() == "anna" && q.HasAttachment == true && q.Unread == true && q.Flagged == true, "filtri");
            Check(q.ExcludedWords.Single() == "bozza" && q.After == new DateTime(2026, 10, 1), "esclusione e data");
            Check(SearchQuery.Parse("  ").IsEmpty, "ricerca vuota");

            var folder = TempFolder("search");
            try
            {
                var store = new MailStore(folder);
                var account = SampleMailbox.Fill(store);
                int Count(string text) => store.Messages(null, SearchQuery.Parse(text), account: account.Id).Count;
                Check(Count("preventivo") == 1, "parola nell'oggetto");
                Check(Count("dolomiti") == 1, "parola nel testo, senza badare alle maiuscole");
                Check(Count("lapponia viaggi") == 1, "più parole insieme");
                Check(Count("da:anna") == 2, "da: (Posta in arrivo e Lavoro)");
                Check(Count("ha:allegato") == 2, "ha:allegato");
                Check(Count("è:nonletto") == 2 && Count("is:unread") == 2, "da leggere (italiano e inglese)");
                Check(Count("è:contrassegnato") == 2, "contrassegnati");
                Check(Count("preven") == 1, "inizio di parola");
                Check(Count("riunione -giovedì") == 0 && Count("riunione") == 1, "parola esclusa");
                Check(Count("\" OR 1=1 --") >= 0, "caratteri strani senza errori");
                Check(Count("prima:2026-11-23") == 3, "prima di una data");
            }
            finally
            {
                Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
                try { Directory.Delete(folder, true); } catch { }
            }
        }

        private static void CheckFolderKinds()
        {
            Check(MailClient.KindFromName("Posta inviata") == FolderKind.Sent && MailClient.KindFromName("Sent Items") == FolderKind.Sent, "Inviata");
            Check(MailClient.KindFromName("Cestino") == FolderKind.Trash && MailClient.KindFromName("Deleted Items") == FolderKind.Trash, "Cestino");
            Check(MailClient.KindFromName("Spam") == FolderKind.Junk && MailClient.KindFromName("Bozze") == FolderKind.Drafts, "Spam e Bozze");
            Check(MailClient.KindFromName("Fatture") == FolderKind.Other, "cartella dell'utente");
        }

        private static void CheckEditorDocument()
        {
            var doc = new DockPost.Editor.RichDocument();
            var end = doc.Insert(new DockPost.Editor.Pos(0, 0), "Ciao Anna,\ncome stai?", default);
            Check(doc.Paras.Count == 2 && end == new DockPost.Editor.Pos(1, 10), "a capo divide i paragrafi");
            doc.ApplyStyle(new DockPost.Editor.Pos(0, 5), new DockPost.Editor.Pos(0, 9), st => st with { Bold = true });
            Check(doc.Paras[0].Runs.Count == 3 && doc.Paras[0].Runs[1].Text == "Anna" && doc.Paras[0].Runs[1].Style.Bold, "grassetto su una parte");
            Check(doc.All(new DockPost.Editor.Pos(0, 5), new DockPost.Editor.Pos(0, 9), st => st.Bold) && !doc.All(new DockPost.Editor.Pos(0, 0), new DockPost.Editor.Pos(0, 9), st => st.Bold),
                "stato del pulsante Grassetto");
            var after = doc.Delete(new DockPost.Editor.Pos(0, 9), new DockPost.Editor.Pos(1, 4));
            Check(doc.Paras.Count == 1 && doc.Paras[0].Text == "Ciao Anna stai?" && after == new DockPost.Editor.Pos(0, 9), "cancellazione tra due paragrafi");
            doc.Insert(doc.End, "\nuno\ndue", default);
            doc.Paras[1].List = DockPost.Editor.ListKind.Bullet;
            doc.Paras[2].List = DockPost.Editor.ListKind.Bullet;
            doc.Paras[0].Align = Avalonia.Media.TextAlignment.Center;
            doc.ApplyStyle(new DockPost.Editor.Pos(1, 0), new DockPost.Editor.Pos(1, 3), st => st with { Color = Avalonia.Media.Color.Parse("#C00000"), Link = "https://example.com/" });
            var images = new System.Collections.Generic.List<(string, string, byte[], string)>();
            doc.InsertImage(doc.End, new byte[] { 1, 2, 3 }, "foto.png", "image/png");
            var html = doc.ToHtml("Segoe UI", 11, images);
            Check(html.Contains("<b>Anna</b>") && html.Contains("text-align:center") && html.Contains("<ul") && html.Contains("<li"), "HTML: grassetto, allineamento, elenco");
            Check(html.Contains("color:#C00000") && html.Contains("href=\"https://example.com/\""), "HTML: colore e link");
            Check(images.Count == 1 && html.Contains("cid:" + images[0].Item1), "HTML: immagine allegata con cid");
            var tricky = DockPost.Editor.RichDocument.FromPlainText("<script>alert(1)</script> & \"x\"");
            Check(tricky.ToHtml("Segoe UI", 11, images).Contains("&lt;script&gt;"), "HTML: testo protetto");
            var plain = doc.ToPlainText();
            Check(plain.Contains("• uno") && plain.Contains("• due") && plain.Contains("[foto.png]"), "testo semplice con elenco e immagine");
            Check(doc.WordCount == 5, $"conteggio parole ({doc.WordCount})");
            var fromHtml = DockPost.Editor.RichDocument.FromBlocks(Blocks.FromHtml("<p>uno <b>due</b></p><ul><li>tre</li></ul>"));
            Check(fromHtml.Paras.Count == 2 && fromHtml.Paras[0].Runs.Any(r => r.Style.Bold && r.Text == "due") && fromHtml.Paras[1].List == DockPost.Editor.ListKind.Bullet,
                "HTML incollato diventa testo ricco");
            var split = DockPost.Editor.RichDocument.FromPlainText("abc");
            split.Paras[0].List = DockPost.Editor.ListKind.Number;
            split.SplitParagraph(new DockPost.Editor.Pos(0, 1));
            Check(split.Paras.Count == 2 && split.Paras[1].List == DockPost.Editor.ListKind.Number && split.Paras[1].Text == "bc", "Invio in un elenco continua l'elenco");
        }

        private static void CheckExport()
        {
            var m = SampleMessage();
            var builder = new BodyBuilder { HtmlBody = "<p onclick=\"x()\">Ciao<script>alert(1)</script></p><img src=\"cid:logo\"><img src=\"https://tracker.example.com/a.gif\"><a href=\"javascript:alert(1)\">link</a>" };
            var logo = builder.LinkedResources.Add("logo.png", new byte[] { 137, 80, 78, 71 }, new ContentType("image", "png"));
            logo.ContentId = "logo";
            m.Body = builder.ToMessageBody();
            var content = MessageContent.From(m);
            var html = MessageExport.PrintableHtml(content, QuoteLabels.Italian, System.Globalization.CultureInfo.GetCultureInfo("it"), allowRemoteImages: false);
            Check(!html.Contains("alert(1)") && !html.Contains("onclick") && !html.Contains("javascript:"), "stampa: niente script, eventi e link javascript");
            Check(html.Contains("data:image/png;base64,") && !html.Contains("tracker.example.com"), "stampa: immagini interne incluse, remote tolte");
            Check(html.Contains("Anna Verdi") && html.Contains("window.print()"), "stampa: intestazione e finestra di stampa");
            var folder = TempFolder("allegati");
            try
            {
                var plain = MessageContent.From(SampleMessage());
                Check(MessageExport.SaveAttachments(plain, folder) == 2 && MessageExport.SaveAttachments(plain, folder) == 2 && Directory.GetFiles(folder).Length == 4,
                    "allegati salvati senza sovrascrivere");
            }
            finally { try { Directory.Delete(folder, true); } catch { } }
        }

        private static void CheckGraphSend()
        {
            // Graph finto in locale: registra le richieste e risponde come Microsoft
            var probe = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, 0);
            probe.Start();
            int port = ((System.Net.IPEndPoint)probe.LocalEndpoint).Port;
            probe.Stop();
            var prefix = $"http://127.0.0.1:{port}/";
            var listener = new System.Net.HttpListener();
            listener.Prefixes.Add(prefix);
            listener.Start();
            var log = new System.Collections.Concurrent.ConcurrentQueue<(string Method, string Path, string Auth, string Range, byte[] Body)>();
            var serving = System.Threading.Tasks.Task.Run(async () =>
            {
                while (listener.IsListening)
                {
                    System.Net.HttpListenerContext ctx;
                    try { ctx = await listener.GetContextAsync(); } catch { return; }
                    using var ms = new MemoryStream();
                    ctx.Request.InputStream.CopyTo(ms);
                    var path = ctx.Request.Url!.AbsolutePath;
                    log.Enqueue((ctx.Request.HttpMethod, path, ctx.Request.Headers["Authorization"] ?? "", ctx.Request.Headers["Content-Range"] ?? "", ms.ToArray()));
                    string reply = "";
                    if (path.EndsWith("/me/messages")) reply = "{\"id\":\"BOZZA1\"}";
                    else if (path.EndsWith("/createUploadSession")) reply = "{\"uploadUrl\":\"" + prefix + "upload/1\"}";
                    ctx.Response.StatusCode = path.EndsWith("/sendMail") || path.EndsWith("/send") ? 202 : 200;
                    var bytes = System.Text.Encoding.UTF8.GetBytes(reply);
                    ctx.Response.OutputStream.Write(bytes);
                    ctx.Response.Close();
                }
            });
            try
            {
                var me = prefix + "v1.0/me";
                MimeMessage Message(int attachmentBytes)
                {
                    var m = new MimeMessage();
                    m.From.Add(new MailboxAddress("Mario", "mario@azienda.it"));
                    m.To.Add(new MailboxAddress("Anna", "anna@example.com"));
                    m.Bcc.Add(new MailboxAddress("", "nascosto@example.com"));
                    m.Subject = "Prova";
                    var body = new BodyBuilder { TextBody = "Ciao" };
                    if (attachmentBytes > 0) body.Attachments.Add("grande.bin", new byte[attachmentBytes], new ContentType("application", "octet-stream"));
                    m.Body = body.ToMessageBody();
                    return m;
                }

                GraphMail.SendAsync(Message(0), _ => System.Threading.Tasks.Task.FromResult("TOKEN"), CancellationToken.None, me).GetAwaiter().GetResult();
                var direct = log.ToArray();
                var mime = System.Text.Encoding.ASCII.GetString(Convert.FromBase64String(System.Text.Encoding.ASCII.GetString(direct.Single().Body)));
                Check(direct.Single() is { Method: "POST", Path: "/v1.0/me/sendMail", Auth: "Bearer TOKEN" }, "messaggio piccolo: una sola richiesta sendMail con il token");
                Check(mime.Contains("Bcc: nascosto@example.com") && mime.Contains("Subject: Prova"), "il MIME porta anche i destinatari nascosti");

                while (log.TryDequeue(out _)) { }
                int size = GraphMail.DirectLimit + 5 * 1024 * 1024;
                GraphMail.SendAsync(Message(size), _ => System.Threading.Tasks.Task.FromResult("TOKEN"), CancellationToken.None, me).GetAwaiter().GetResult();
                var big = log.ToArray();
                var draftMime = System.Text.Encoding.ASCII.GetString(Convert.FromBase64String(System.Text.Encoding.ASCII.GetString(big[0].Body)));
                Check(big[0].Path == "/v1.0/me/messages" && !draftMime.Contains("grande.bin"), "messaggio grande: prima la bozza, senza l'allegato");
                Check(big.Any(r => r.Path.EndsWith("/attachments/createUploadSession")), "allegato grande: sessione di caricamento");
                var pieces = big.Where(r => r.Method == "PUT").ToList();
                Check(pieces.Count > 1 && pieces.All(r => r.Auth == "") && pieces.Sum(r => r.Body.Length) == size
                      && pieces[^1].Range.EndsWith("/" + size), $"allegato caricato a pezzi senza il token ({pieces.Count} pezzi)");
                Check(big[^1] is { Method: "POST", Path: "/v1.0/me/messages/BOZZA1/send" }, "poi la bozza parte");
            }
            finally { listener.Stop(); listener.Close(); }
        }

        private static void CheckAccountKinds()
        {
            Check(Providers.ForKind("microsoft365", "mario@azienda.it") is { Auth: AuthKind.Microsoft, Imap.Host: "outlook.office365.com" }, "Microsoft 365 anche con un dominio proprio");
            Check(Providers.ForKind("outlook", "") is { Auth: AuthKind.Microsoft }, "Outlook.com: accesso Microsoft");
            Check(Providers.ForKind("google", "mario@azienda.it") is { Name: "Google Workspace", Auth: AuthKind.Password }, "Google con un dominio proprio: Workspace");
            Check(Providers.ForKind("google", "mario@gmail.com") is { Name: "Gmail" }, "Google: Gmail");
            Check(Providers.ForKind("imap", "mario@aruba.it") == null, "IMAP: si riconosce dall'indirizzo");
            Check(Providers.Kinds.All(k => Text.T("account.kind." + k) != "account.kind." + k), "nomi dei tipi di account");
            var ms = new Account { Email = "mario@azienda.it", UserName = "mario@azienda.onmicrosoft.com", Auth = AuthKind.Microsoft,
                Imap = new ServerSettings("outlook.office365.com", 993, Security.Tls), Smtp = new ServerSettings("smtp.office365.com", 587, Security.StartTls) };
            var denied = new MailException(MailErrorKind.Authentication, "smtp.office365.com",
                new MailKit.Security.AuthenticationException("5.7.139 Authentication unsuccessful, SmtpClientAuthentication is disabled for the Tenant."));
            var explained = AccountWindow.MicrosoftDenied(denied, ms);
            Check(explained.Contains("SMTP") && explained.Contains("SmtpClientAuthentication") && explained.Contains("onmicrosoft"),
                "accesso Microsoft rifiutato: quale server, la sua risposta e con che utente");
        }

        private static void CheckMailto()
        {
            var m = MailtoLink.Parse("mailto:anna@example.com,marco%40example.com?cc=luca@example.com&subject=Ciao%20a%20tutti&body=Riga%201%0D%0ARiga%202");
            Check(m?.To == "anna@example.com, marco@example.com", $"destinatari ({m?.To})");
            Check(m?.Cc == "luca@example.com", "copia");
            Check(m?.Subject == "Ciao a tutti", "oggetto decodificato");
            Check(m?.Body == "Riga 1\nRiga 2", "testo su più righe");
            var plus = MailtoLink.Parse("MAILTO:nome+filtro@example.com");
            Check(plus?.To == "nome+filtro@example.com", "il + resta un + (e MAILTO in maiuscolo)");
            var evil = MailtoLink.Parse("mailto:a@example.com?subject=x%0D%0ABcc:%20spia@example.com&attach=C:%5CWindows%5Cwin.ini&attachment=x");
            Check(evil?.Subject == "xBcc: spia@example.com" && evil.Bcc == "", "niente a capo nell'oggetto: non diventa un'intestazione");
            Check(evil != null && !evil.Body.Contains("win.ini"), "allegati dal link ignorati");
            Check(MailtoLink.Parse("https://example.com") == null, "non mailto: niente");
            var start = StartOptions.Parse(new[] { "--tray" });
            Check(start.Tray && start.Mailto == null && !start.Sample, "avvio con Windows: --tray");
            var withLink = StartOptions.Parse(new[] { "mailto:anna@example.com" });
            Check(withLink.Mailto == "mailto:anna@example.com" && !withLink.Tray, "avvio da un link mailto:");
            Check(StartOptions.Parse(new[] { "--sample", "--tray" }) is { Sample: true, Tray: false }, "la casella di prova non parte nascosta");
        }

        private static void CheckAddressBook()
        {
            var book = AddressBook.Build(
                new[]
                {
                    ("Anna Verdi", "anna@example.com", 3),
                    ("Nicolò Bianchi", "nicolo@example.com", 1),
                    ("Notifiche", "noreply@example.com", 40),
                    ("", "giulia@example.com", 5),
                },
                new[] { "Marco Rossi <marco@example.com>, anna@example.com", "\"Rossi, Marco\" <marco@example.com>" },
                new[] { "giulia@example.com" });
            Check(book.Suggest("a").FirstOrDefault()?.Address == "anna@example.com", "trovato per l'inizio dell'indirizzo");
            Check(book.Suggest("ro").Any(c => c.Name == "Marco Rossi"), "trovato per una parola del nome");
            Check(book.Suggest("nicolo").Any(c => c.Address == "nicolo@example.com"), "senza badare agli accenti");
            Check(!book.Suggest("no").Any(c => c.Address.StartsWith("noreply")), "niente indirizzi noreply");
            Check(!book.Suggest("giu").Any(), "niente indirizzi propri");
            var m = book.Suggest("m").First();
            Check(m.Score == 2 * AddressBook.SentWeight, $"chi si scrive pesa di più ({m.Score})");
            Check(!book.Suggest("an", new[] { "ANNA@example.com" }).Any(), "indirizzi già nel campo esclusi");
            Check(AddressBook.LastToken("anna@example.com; mar") == "mar", "pezzo che si sta scrivendo");
            Check(AddressBook.Complete("anna@example.com, mar", m) == "anna@example.com, Marco Rossi <marco@example.com>, ", "indirizzo completato");
            Check(AddressBook.Complete("mar", m) == "Marco Rossi <marco@example.com>, ", "primo indirizzo completato");
            Check(AddressBook.AddressesIn("Anna <anna@example.com>, marco@example.com, ma").Count() == 2, "indirizzi già scritti");
        }

        private static void CheckLocalFeed()
        {
            // Feed di prova come lo scrive scripts/publish-dockpost.ps1 -LocalFeed: installer con link file:///.
            var folder = Path.Combine(Path.GetTempPath(), "dockpost-feed-check");
            Directory.CreateDirectory(folder);
            var setup = Path.Combine(folder, "DockPost-Setup-9.9.1.exe");
            File.WriteAllBytes(setup, new byte[] { 1, 2, 3, 4 });
            var hash = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(setup))).ToLowerInvariant();
            var feed = Path.Combine(folder, "latest.json");
            File.WriteAllText(feed, System.Text.Json.JsonSerializer.Serialize(new
            {
                tag_name = "v9.9.1", html_url = "https://getdockstudio.it/dockpost/", body = "prova",
                assets = new[] { new { name = "DockPost-Setup-9.9.1.exe", size = 4, browser_download_url = new Uri(setup).AbsoluteUri, sha256 = hash } },
            }));

            var updates = AppInfo.Updates;
            var before = Environment.GetEnvironmentVariable("DOCKPOST_UPDATE_FEED");
            try
            {
                Environment.SetEnvironmentVariable("DOCKPOST_UPDATE_FEED", null);
                Check(!updates.IsTrustedDownload(new Uri(setup).AbsoluteUri), "senza feed di prova un installer sul disco non è accettato");
                Environment.SetEnvironmentVariable("DOCKPOST_UPDATE_FEED", feed);
                var update = updates.CheckAsync().GetAwaiter().GetResult();
                Check(update?.Version == new Version(9, 9, 1), "il feed di prova propone la versione nuova");
                var downloaded = updates.DownloadSetupAsync(update!, null).GetAwaiter().GetResult();
                Check(File.ReadAllBytes(downloaded).Length == 4, "installer copiato dal feed di prova con l'impronta giusta");
                Check(updates.CheckAsync(new Version(9, 9, 1)).GetAwaiter().GetResult() == null, "nessun aggiornamento se la versione è la stessa");
            }
            finally { Environment.SetEnvironmentVariable("DOCKPOST_UPDATE_FEED", before); }
        }

        private static void CheckGroups()
        {
            var today = new DateTime(2026, 11, 26); // giovedì
            DateTimeOffset At(int y, int m, int d) => new(new DateTime(y, m, d, 10, 0, 0));
            Check(MainWindow.DateGroupKey(At(2026, 11, 26), today) == "today", "oggi");
            Check(MainWindow.DateGroupKey(At(2026, 11, 25), today) == "yesterday", "ieri");
            Check(MainWindow.DateGroupKey(At(2026, 11, 23), today) == "day:1", "lunedì di questa settimana");
            Check(MainWindow.DateGroupKey(At(2026, 11, 22), today) == "week1", "domenica: la settimana scorsa");
            Check(MainWindow.DateGroupKey(At(2026, 11, 9), today) == "week2", "due settimane fa");
            Check(MainWindow.DateGroupKey(At(2026, 10, 30), today) == "month", "il mese scorso");
            Check(MainWindow.DateGroupKey(At(2026, 9, 1), today) == "older", "meno recenti");
            Check(MainWindow.Initials("Anna Verdi", "a@x.it") == "AV" && MainWindow.Initials("", "zerouno.news@x.it") == "ZN" && MainWindow.Initials("", "@") == "?", "iniziali dell'avatar");
        }

        private static void CheckCredentials()
        {
            if (!OperatingSystem.IsWindows()) return;
            var store = new DockPost.Platform.WindowsCredentialStore();
            const string key = "DockPost/controlli-automatici";
            store.Write(key, "pàssword con spazi ✓");
            Check(store.Read(key) == "pàssword con spazi ✓", "password scritta e riletta");
            store.Delete(key);
            Check(store.Read(key) == null, "password cancellata");
        }

        // ---- Finestre ------------------------------------------------------------------------------------

        private static void CheckWindows()
        {
            AppBuilder.Configure<TestApp>()
                .UseSkia()
                .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false })
                .SetupWithoutStarting();

            foreach (var language in new[] { "it", "en" })
                foreach (var dark in new[] { false, true })
                {
                    Languages.Set(language);
                    DockTheme.SetAppearance(Application.Current!, dark ? Appearance.Dark : Appearance.Light);
                    var suffix = $"{language}-{(dark ? "scuro" : "chiaro")}";

                    // senza account: benvenuto
                    var emptyFolder = TempFolder("empty");
                    var empty = new MailSession(emptyFolder, new MemorySecretStore(), null, offline: true);
                    var welcome = new MainWindow(empty, new StartOptions(false, Automatic: false)) { Width = 1280, Height = 800 };
                    welcome.Show();
                    Pump();
                    Save(welcome, "benvenuto-" + suffix);
                    welcome.Close();

                    // casella di prova: il messaggio HTML più recente aperto
                    var session = App.CreateSession(new StartOptions(true, Automatic: false));
                    var window = new MainWindow(session, new StartOptions(true, Automatic: false)) { Width = 1280, Height = 800 };
                    window.Show();
                    Pump();
                    Check(window.MessageCount == 7, $"7 messaggi nell'elenco ({window.MessageCount})");
                    window.SelectMessage(0);
                    Pump(40);
                    Save(window, "posta-" + suffix);

                    foreach (var page in new[] { "info", "open", "options", "about" })
                    {
                        window.ShowBackstage(page);
                        Pump();
                        Save(window, $"file-{page}-" + suffix);
                    }
                    window.HideBackstage();
                    Pump();
                    window.SelectMessage(0);
                    Pump(20);
                    window.ReplyForChecks(DraftKind.Reply);
                    Pump(40);
                    Check(window.ComposerForChecks != null, "risposta nel riquadro di lettura");
                    Save(window, "scrittura-" + suffix);
                    var composer = window.ComposerForChecks!;
                    composer.SuggestToForChecks("lu");
                    Pump();
                    var proposed = composer.ToSuggestionsForChecks;
                    Check(proposed.Count > 0 && proposed[0].Name.StartsWith("Lu"), $"suggerimento mentre si scrive il destinatario ({proposed.Count})");
                    composer.AcceptToSuggestionForChecks();
                    Check(proposed.Count > 0 && composer.ToText == proposed[0].Display + ", ", $"suggerimento inserito nel campo A ({composer.ToText})");

                    window.Search(language == "it" ? "da:anna" : "from:anna");
                    Pump();
                    Check(window.MessageCount == 2, $"ricerca da:anna → 2 ({window.MessageCount})");
                    Save(window, "ricerca-" + suffix);
                    window.ClickCurrentFolderForChecks();
                    Pump();
                    Check(window.MessageCount == 7 && window.SearchText == "", $"clic sulla cartella: ricerca chiusa ({window.MessageCount})");
                    window.Close();

                    var account = new AccountWindow(session);
                    account.Show();
                    Pump();
                    Save(account, "account-" + suffix);
                    account.ShowFormForChecks("microsoft365", "mario@azienda.it");
                    Pump();
                    Check(!account.PasswordVisibleForChecks, "Microsoft 365 con il dominio dell'azienda: accesso nel browser, niente password");
                    Save(account, "account-microsoft-" + suffix);
                    account.ShowFormForChecks("imap", "mario@aruba.it");
                    Pump();
                    Check(account.PasswordVisibleForChecks, "IMAP: con la password");
                    account.Close();

                    var original = MessageContent.From(SampleMessage());
                    var draft = Composer.Respond(DraftKind.Reply, original, session.Accounts.Items[0], new QuoteLabels(Text.T("compose.replyPrefix"),
                        Text.T("compose.forwardPrefix"), Text.T("quote.from"), Text.T("quote.sent"), Text.T("quote.to"), Text.T("quote.cc"), Text.T("quote.subject")), Languages.Culture);
                    var compose = new ComposeWindow(session, draft);
                    compose.Show();
                    Pump();
                    Check(compose.Composer.Draft.QuotedText?.Contains("> Testo del messaggio.") == true, "risposta con l'originale citato");
                    Save(compose, "risposta-" + suffix);
                    compose.Close();
                }

            // righe riciclate: il modello delle righe riceve per un attimo l'elemento null (errore del 2026-11-25 in DockSpace)
            var s = App.CreateSession(new StartOptions(true, Automatic: false));
            var main = new MainWindow(s, new StartOptions(true, Automatic: false));
            bool ok;
            try { ok = main.MessageTemplate?.Build(null) != null; }
            catch (Exception) { ok = false; }
            Check(ok, "modello delle righe dei messaggi con elemento null");
        }

        private static void MakeCover(string file)
        {
            Languages.Set("it");
            DockTheme.SetAppearance(Application.Current!, Appearance.Light);
            var session = App.CreateSession(new StartOptions(true, Automatic: false));
            var window = new MainWindow(session, new StartOptions(true, Automatic: false)) { Width = 1200, Height = 760 };
            window.Show();
            Pump();
            window.SelectMessage(0);
            Pump(40);
            window.CaptureRenderedFrame()?.Save(Path.GetFullPath(file), Avalonia.Media.Imaging.PngBitmapEncoderOptions.Default);
            Check(File.Exists(file), "copertina " + file);
            window.Close();
        }

        private static void Pump(int rounds = 10)
        {
            for (int i = 0; i < rounds; i++)
            {
                Dispatcher.UIThread.RunJobs();
                Thread.Sleep(15);
            }
            Dispatcher.UIThread.RunJobs();
        }

        private static void Save(Avalonia.Controls.Window window, string name)
        {
            var frame = window.CaptureRenderedFrame();
            var file = Path.Combine(_images, name + ".png");
            frame?.Save(file, Avalonia.Media.Imaging.PngBitmapEncoderOptions.Default);
            Check(frame != null && File.Exists(file), $"immagine {name}.png");
        }
    }
}
