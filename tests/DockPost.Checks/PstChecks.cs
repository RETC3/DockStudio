using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Threading;
using DockPost.Engine;
using DockPost.Mail;
using DockPost.Views;
using MimeKit;

namespace DockPost.Checks
{
    /// <summary>File PST: scritti e riletti con due librerie diverse, eliminazione solo di ciò che si è ritrovato, archivi locali.</summary>
    internal static class PstChecks
    {
        private static MimeMessage Mail(string subject, MimeEntity? body)
        {
            var m = new MimeMessage { Subject = subject, Date = new DateTimeOffset(2024, 3, 5, 10, 20, 30, TimeSpan.FromHours(1)) };
            m.From.Add(new MailboxAddress("Anna Però", "anna@example.com"));
            m.To.Add(new MailboxAddress("Giulia", "giulia@example.com"));
            m.Body = body;
            return m;
        }

        private static MimePart Bytes(string type, string? name, int size, string? cid = null, bool declared = false)
        {
            var data = new byte[size];
            new Random(size).NextBytes(data);
            var part = new MimePart(ContentType.Parse(type)) { Content = new MimeContent(new MemoryStream(data)), ContentTransferEncoding = ContentEncoding.Base64 };
            if (declared) part.ContentDisposition = new ContentDisposition(ContentDisposition.Attachment);
            if (name != null) { if (declared) part.FileName = name; else part.ContentType.Name = name; }
            if (cid != null) part.ContentId = cid;
            return part;
        }

        /// <summary>Le mail che possono andare perse: tutte le forme strane insieme.</summary>
        private static List<(string Folder, MimeMessage Mail)> Difficult()
        {
            var full = Mail("Re: Più 😀 righe", new Multipart("mixed")
            {
                new MultipartRelated { new TextPart("html") { Text = "<p>Ciao è <img src=\"cid:logo@x\"></p>" }, Bytes("image/png", "logo.png", 5000, "logo@x") },
                Bytes("application/pdf", "relazione è.pdf", 300000, declared: true), Bytes("application/octet-stream", "vuoto.bin", 0, declared: true),
                Bytes("application/vnd.ms-excel", "non dichiarato.xls", 9000),
            });
            full.Cc.Add(new MailboxAddress("Carla", "carla@example.com"));
            full.Bcc.Add(new MailboxAddress("", "nascosta@example.com"));
            full.InReplyTo = "prima@example.com";
            full.References.Add("prima@example.com");
            var latin = new TextPart("plain");
            latin.SetText(Encoding.Latin1, "perché così");
            var same = Mail("due volte uguale", new TextPart("plain") { Text = "u" });
            return new()
            {
                ("Posta in arrivo", full),
                ("Posta in arrivo", Mail("con un messaggio allegato", new Multipart("mixed") { new TextPart("plain") { Text = "sotto" }, new MessagePart("rfc822", full), new TextPart("plain") { Text = "-- in fondo" } })),
                ("Posta in arrivo/Clienti/2024", Mail("", new TextPart("plain") { Text = "Solo testo\nsu due righe\n" })),
                ("Posta inviata", Mail("invito", new MultipartAlternative { new TextPart("plain") { Text = "invito" }, new TextPart("html") { Text = "<b>invito</b>" }, new TextPart("calendar") { Text = "BEGIN:VCALENDAR\r\nEND:VCALENDAR" } })),
                ("Posta inviata", Mail("html lungo", new TextPart("html") { Text = "<p>" + string.Concat(Enumerable.Repeat("àèì testo ", 40000)) + "</p>" })),
                ("Posta inviata", Mail("senza corpo", null)),
                ("Posta inviata", Mail(new string('x', 900), latin)),
                ("Posta inviata", Mail("grande", new Multipart("mixed") { new TextPart("plain") { Text = "x" }, Bytes("application/zip", "grande.zip", 6_000_000, declared: true) })),
                ("Posta inviata", same), ("Posta inviata", same),
            };
        }

        public static void Run(Action<bool, string> check, Func<string, string> tempFolder)
        {
            var folder = tempFolder("pst");
            Directory.CreateDirectory(folder);
            var path = Path.Combine(folder, "prova.pst");
            File.WriteAllText(path, "vecchio contenuto");
            var mails = Difficult();
            using (var export = new PstExport(path, "Prova"))
            {
                for (int i = 0; i < mails.Count; i++) export.AddAsync(mails[i].Folder, mails[i].Mail, i % 2 == 0, i == 0, i == 1, mails[i].Mail.Date, i, CancellationToken.None).Wait();
                check(File.ReadAllText(path) == "vecchio contenuto", "durante l'esportazione il file che c'era non si tocca");
                export.FinishAsync(CancellationToken.None).Wait();
                check(Directory.GetFiles(folder).Length == 1, "alla fine resta solo il PST, senza file provvisori");
                var ok = export.Verify(null, CancellationToken.None);
                check(ok.Count == mails.Count, $"riletto con l'altra libreria: tutte identiche ({ok.Count} di {mails.Count})");

                // un file rovinato: le mail danneggiate non devono risultare ritrovate
                var good = File.ReadAllBytes(path);
                var bad = (byte[])good.Clone();
                for (int i = 400_000; i < bad.Length; i += 500_000) bad[i] ^= 0x55;
                File.WriteAllBytes(path, bad);
                int left = 0;
                try { left = export.Verify(null, CancellationToken.None).Count; } catch (PstException) { }
                check(left < mails.Count, $"file rovinato: le mail danneggiate non risultano ritrovate ({left} di {mails.Count})");
                File.WriteAllBytes(path, good);
            }

            using (var reader = new PstReader(path))
            {
                var folders = reader.Folders();
                check(folders.Any(f => f.Path == "Posta in arrivo/Clienti/2024" && f.Count == 1), "cartelle una dentro l'altra");
                var first = reader.Read(folders.Single(f => f.Path == "Posta in arrivo"), 0)!;
                var m = first.Message;
                check(m.Subject == "Re: Più 😀 righe" && m.From.ToString().Contains("anna@example.com") && m.Cc.Count == 1 && m.Bcc.Count == 1 && m.InReplyTo == "prima@example.com"
                      && m.Date == mails[0].Mail.Date && m.MessageId == mails[0].Mail.MessageId, "mittente, destinatari (anche nascosti), data e risposta");
                check(first is { Seen: true, Flagged: true, Answered: false }, "letta e contrassegnata");
                var content = MessageContent.From(m);
                check(content.Attachments.Count == 3 && content.EmbeddedImages().Count() == 1, $"tre allegati (anche quello non dichiarato) e l'immagine nel testo ({content.Attachments.Count})");
                var second = MessageContent.From(reader.Read(folders.Single(f => f.Path == "Posta in arrivo"), 1)!.Message);
                check(second.Attachments.Count == 1 && second.Message.Attachments.First() is MessagePart { Message: { } inner } && inner.Attachments.Any() && second.PlainText.Contains("in fondo"), "messaggio dentro il messaggio, con i suoi allegati");
            }

            // un'esportazione annullata non lascia niente
            using (var export = new PstExport(Path.Combine(folder, "annullata.pst"), "Prova")) export.AddAsync("A", mails[2].Mail, true, false, false, DateTimeOffset.Now, 0, CancellationToken.None).Wait();
            check(Directory.GetFiles(folder).Length == 1, "esportazione annullata: nessun file rimasto");

            var not = Path.Combine(folder, "non.pst");
            File.WriteAllText(not, "questo non è un PST, è un testo");
            check(Throws(() => new PstReader(not)) is { TooOld: false }, "un file che non è un PST: errore chiaro");
            var old = new byte[600];
            "!BDN"u8.CopyTo(old);
            old[10] = 14;
            File.WriteAllBytes(not, old);
            check(Throws(() => new PstReader(not)) is { TooOld: true }, "PST di Outlook 2002: riconosciuto come troppo vecchio");

            var rtf = @"{\rtf1\ansi\ansicpg1252\fromhtml1 \deff0{\fonttbl{\f0\fswiss Arial;}{\f1\fnil\fcharset161 Greco;}}{\*\generator Prova;}{\*\htmltag19 <html>}{\*\htmltag64 <p>}\htmlrtf {\htmlrtf0 Perch\'e9 \u8364?5 {\f1 \'e1}\{x\}{\*\htmltag84 <b>}\htmlrtf {\b \htmlrtf0 forte\htmlrtf }\htmlrtf0{\*\htmltag92 </b>}{\*\htmltag72 </p>}\htmlrtf \par}\htmlrtf0{\*\htmltag27 </html>}}";
            var html = Rtf.Convert(Encoding.Latin1.GetBytes(rtf), out bool isHtml);
            check(isHtml && html == "<html><p>Perché €5 α{x}<b>forte</b></p></html>", "HTML nascosto nell'RTF di Outlook: " + html);
            var plain = Rtf.Convert(Encoding.Latin1.GetBytes(@"{\rtf1\ansi{\fonttbl{\f0 Arial;}}{\*\pn x}\f0 Ciao\par a\tab b\'e0}"), out isHtml);
            check(!isHtml && plain == "Ciao\r\na\tbà", "RTF semplice: il testo");

            Server(check, tempFolder);
        }

        private static PstException? Throws(Func<PstReader> open)
        {
            try { open().Dispose(); return null; }
            catch (PstException ex) { return ex; }
        }

        /// <summary>Esporta ed elimina con un server: scarica quello che manca, elimina solo ciò che è ancora lo stesso.</summary>
        private static void Server(Action<bool, string> check, Func<string, string> tempFolder)
        {
            foreach (bool uidPlus in new[] { true, false })
            {
                var name = uidPlus ? "pst-server" : "pst-server-semplice";
                using var server = new InstantMailChecks.FakeImap(idle: false) { Mailbox = true, Count = 12, UidPlus = uidPlus };
                var data = tempFolder(name);
                var account = InstantMailChecks.AccountFor(server, name);
                account.DaysToKeep = 0;
                var secrets = new MemorySecretStore();
                secrets.Write(account.SecretKey, "prova");
                var session = new MailSession(data, secrets, null);
                session.Accounts.Add(account);
                session.Client(account).SyncAsync(null, CancellationToken.None).Wait(20000);
                var inbox = session.Store.Folders(account.Id).Single(f => f.Kind == FolderKind.Inbox);
                var path = Path.Combine(data, "server.pst");
                var result = session.ExportPstAsync(account, new[] { inbox.Id }, null, path, f => "Posta in arrivo", null, CancellationToken.None).GetAwaiter().GetResult();
                check(result is { Written: 12, Missing: 0, Verified.Count: 12 }, $"server: 12 mail scaricate, scritte e ricontrollate ({result.Written}, {result.Verified.Count})");
                check(!server.Saw(c => c.Contains("STORE") || c.Contains("EXPUNGE")) && session.Store.Uids(inbox.Id).Count == 12, "esportare non elimina niente");

                server.Changed = 5;       // al numero 5 ora c'è un'altra mail
                server.MarkedByOthers = 7; // la 7 l'ha segnata per l'eliminazione un altro programma, e non è tra le scelte
                var chosen = result with { Verified = result.Verified.Where(r => r.Uid != 7).ToList() };
                int gone = session.DeleteExportedAsync(chosen, null, CancellationToken.None).GetAwaiter().GetResult();
                check(gone == 10 && server.Gone.SetEquals(new[] { 1, 2, 3, 4, 6, 8, 9, 10, 11, 12 }), $"eliminate dal server solo le mail ritrovate e rimaste uguali ({(uidPlus ? "con" : "senza")} UIDPLUS): {string.Join(",", server.Gone.Order())}");
                check(session.Store.Uids(inbox.Id).SetEquals(new uint[] { 5, 7 }), "in DockPost restano le altre");

                File.Delete(path);
                bool refused = false;
                try { session.DeleteExportedAsync(result, null, CancellationToken.None).GetAwaiter().GetResult(); } catch (FileNotFoundException) { refused = true; }
                check(refused, "se il PST non c'è più non si elimina niente");
                session.DisposeAsync().AsTask().Wait(3000);
            }
        }

        private static bool Wait(Func<bool> done, int ms = 20000)
        {
            var until = DateTime.UtcNow.AddMilliseconds(ms);
            while (!done() && DateTime.UtcNow < until)
            {
                using var turn = new CancellationTokenSource(40);
                Dispatcher.UIThread.MainLoop(turn.Token);
            }
            return done();
        }

        private static string Words(Window window) => string.Join("\n", Avalonia.VisualTree.VisualExtensions.GetVisualDescendants(window).OfType<TextBlock>().Where(t => t.IsEffectivelyVisible).Select(t => t.Text));

        public static void Windows(Action<bool, string> check, Action pump, Action<Window, string> save, string suffix)
        {
            var session = App.CreateSession(new StartOptions(true, Automatic: false));
            var account = session.Accounts.Items[0];
            var file = Path.Combine(session.DataFolder, "esportata.pst");
            var before = session.Store.FolderSizes(account.Id);

            var export = new ExportPstWindow(session, account);
            export.Show();
            pump();
            int chosen = export.FoldersForChecks.Count(f => f.Box.IsChecked == true);
            check(chosen > 0 && chosen < export.FoldersForChecks.Count, "esporta: Cestino e posta indesiderata non sono scelti");
            check(export.DeleteForChecks.IsChecked != true, "esporta: all'inizio le mail restano dove sono");
            save(export, "pst-esporta-" + suffix);
            export.DeleteForChecks.IsChecked = true;
            var run = export.Export(file);
            check(Wait(() => run.IsCompleted) && File.Exists(file), "esporta: file scritto");
            pump();
            check(export.DeleteButton != null && session.Store.FolderSizes(account.Id).Values.Sum(v => v.Count) == before.Values.Sum(v => v.Count), "prima della conferma non si elimina niente");
            save(export, "pst-conferma-" + suffix);
            export.DeleteButton!.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
            Wait(() => !export.IsWorking && Words(export).Contains(DockPost.Text.T("pst.deleted")));
            pump();
            var after = session.Store.FolderSizes(account.Id);
            int exported = before.Values.Sum(v => v.Count) - after.Values.Sum(v => v.Count);
            check(exported > 0, $"dopo la conferma: {exported} mail eliminate");
            save(export, "pst-eliminate-" + suffix);
            export.Close();

            var main = new MainWindow(session, new StartOptions(true, Automatic: false)) { Width = 1280, Height = 800 };
            main.Show();
            pump();
            int unread = session.Store.Counts(session.Store.FolderIdsOfKind(FolderKind.Inbox)).Unread;
            for (int round = 0; round < 2; round++)
            {
                var import = new ImportPstWindow(session, file);
                import.Show();
                check(Wait(() => import.Ready), "importa: cartelle lette");
                pump();
                if (round == 0) save(import, "pst-importa-" + suffix);
                var importing = import.Import();
                check(Wait(() => importing.IsCompleted), "importa: finito");
                pump();
                if (round == 0) save(import, "pst-importate-" + suffix);
                import.Close();
                var archive = session.Accounts.Archives.Single();
                int there = session.Store.FolderSizes(archive.Id).Values.Sum(v => v.Count);
                check(there == exported, round == 0 ? $"importate tutte ({there} di {exported})" : "importate di nuovo: nessun doppione");
            }

            var local = session.Accounts.Archives.Single();
            check(session.Accounts.Items.Count(a => a.Local) == 0 && new AccountList(Path.Combine(session.DataFolder, "accounts.json")).Archives.Single().Local, "l'archivio sta a parte dagli account, anche dopo il riavvio");
            check(session.Store.Counts(session.Store.FolderIdsOfKind(FolderKind.Inbox)).Unread == unread, "le mail dell'archivio non contano tra quelle da leggere");
            var folder = session.Store.Folders(local.Id).Where(f => f.Kind == FolderKind.Other).OrderByDescending(f => f.Total).First();
            main.RefreshAll();
            main.OpenFolderForChecks(folder);
            pump();
            check(main.MessageCount > 0, "l'archivio si apre dall'elenco delle cartelle");
            save(main, "pst-archivio-" + suffix);
            var row = session.Store.Messages(folder.Id)[0];
            var open = session.OpenAsync(row, CancellationToken.None);
            check(Wait(() => open.IsCompleted) && open.Result != null && session.SenderFor(folder.Id)?.Id == account.Id, "le mail si aprono e si risponde con l'account vero");

            var deleting = session.DeleteAsync(row);
            Wait(() => deleting.IsCompleted);
            var bin = session.Store.Folders(local.Id).Single(f => f.Kind == FolderKind.Trash);
            check(bin.Total == 1 && session.Store.PendingOps().Count == 0, "eliminare da un archivio: nel suo Cestino, niente in attesa per il server");
            var export2 = new ExportPstWindow(session, local);
            export2.Show();
            pump();
            check(!Words(export2).Contains(DockPost.Text.T("pst.onlySynced")), "anche un archivio si esporta");
            export2.Close();
            var missing = new ImportPstWindow(session, Path.Combine(session.DataFolder, "accounts.json"));
            missing.Show();
            Wait(() => missing.Ready);
            pump();
            check(Words(missing).Contains(DockPost.Text.T("pst.notPst")), "un file sbagliato: lo dice");
            missing.Close();
            var removing = session.RemoveAccountAsync(local);
            Wait(() => removing.IsCompleted);
            check(session.Accounts.Archives.Count == 0 && File.Exists(file), "archivio rimosso, il PST resta");
            pump();

            var back = new Backstage(main, "open");
            var host = new Window { Content = back, Width = 1100, Height = 800, Classes = { "dock" } };
            host.Show();
            pump();
            save(host, "pst-apri-esporta-" + suffix);
            host.Close();
            main.Close();
            pump();
            session.DisposeAsync().AsTask().Wait(3000);
        }
    }
}
