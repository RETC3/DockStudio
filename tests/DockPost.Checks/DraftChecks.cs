using System;
using System.IO;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.VisualTree;
using DockPost.Editor;
using DockPost.Engine;
using DockPost.Views;
using MimeKit;

namespace DockPost.Checks
{
    /// <summary>Le bozze della cartella Bozze si aprono da modificare nel riquadro di lettura, come in Outlook.</summary>
    internal static class DraftChecks
    {
        private static byte[] Logo()
        {
            using var bitmap = new RenderTargetBitmap(new PixelSize(160, 48));
            using (var c = bitmap.CreateDrawingContext())
            {
                c.DrawRectangle(new SolidColorBrush(Color.Parse("#0897A8")), null, new Rect(0, 0, 160, 48), 6, 6);
                c.DrawRectangle(Brushes.White, null, new Rect(14, 14, 132, 20), 3, 3);
            }
            using var png = new MemoryStream();
            bitmap.Save(png, PngBitmapEncoderOptions.Default);
            return png.ToArray();
        }

        /// <summary>Una bozza come la salva Outlook: HTML con un'immagine, un allegato e senza intestazione Date.</summary>
        private static MimeMessage SavedDraft(Account account)
        {
            var message = new MimeMessage();
            message.From.Add(new MailboxAddress(account.DisplayName, account.Email));
            message.To.Add(new MailboxAddress("Marco Rossi", "marco@example.com"));
            message.To.Add(new MailboxAddress("Anna Verdi", "anna@example.com"));
            message.Cc.Add(new MailboxAddress("Ufficio acquisti", "acquisti@example.com"));
            message.Subject = "R: Preventivo arredi";
            message.MessageId = "bozza-1@example.com";
            message.InReplyTo = "originale@example.com";
            var body = new BodyBuilder
            {
                TextBody = "Buongiorno Marco,\n\necco il preventivo aggiornato.",
                HtmlBody = "<html><head><style>p{margin:0}</style></head><body><p>Buongiorno Marco,</p><p>ecco il <b>preventivo</b> aggiornato.</p>" +
                           "<p><img src=\"cid:logo@example.com\" width=\"160\" height=\"48\"></p><p>Giulia Bianchi</p></body></html>",
            };
            body.LinkedResources.Add("logo.png", Logo(), new ContentType("image", "png")).ContentId = "logo@example.com";
            body.Attachments.Add("listino.pdf", new byte[2048], new ContentType("application", "pdf"));
            message.Body = body.ToMessageBody();
            message.Headers.Remove(HeaderId.Date);
            return message;
        }

        public static void Windows(Action<bool, string> check, Action pump, Action<Window, string> save, string suffix)
        {
            var session = App.CreateSession(new StartOptions(true, Automatic: false));
            var account = session.Accounts.Items[0];
            var folders = session.Store.Folders(account.Id);
            var drafts = folders.First(f => f.Kind == FolderKind.Drafts);
            var inbox = folders.First(f => f.Kind == FolderKind.Inbox);
            var message = SavedDraft(account);

            // dalla bozza salvata alla bozza da continuare
            var draft = Composer.FromSaved(message, account, 7);
            check(draft.Reopened && draft.DraftUid == 7 && draft.To.Contains("Marco Rossi") && draft.To.Contains("Anna Verdi") && draft.Cc.Contains("acquisti@example.com")
                  && draft.Subject == "R: Preventivo arredi" && draft.InReplyTo == "originale@example.com",
                  "bozza salvata: destinatari, oggetto e risposta a cui appartiene");
            check(draft.HtmlBody != null && draft.HtmlBody.Contains("<b>preventivo</b>") && !draft.HtmlBody.Contains("<head>"),
                  "bozza salvata: il testo HTML, senza l'intestazione della pagina");
            check(draft.InlineImages.Count == 1 && draft.InlineImages[0].ContentId == "logo@example.com"
                  && draft.CarriedAttachments.Count == 1 && draft.CarriedAttachments[0].Name == "listino.pdf",
                  "bozza salvata: l'immagine nel testo e l'allegato");
            var again = Composer.Build(draft, account, forDraft: true);
            check(again.MessageId == "bozza-1@example.com" && Composer.Build(draft, account, forDraft: true).MessageId == again.MessageId,
                  "salvandola di nuovo: stesso Message-ID, l'elenco la ritrova");
            var names = MainWindow.DraftRecipients("Marco Rossi <marco@example.com>, anna@example.com");
            check(names.Text == "Marco Rossi; anna@example.com" && names.Address == "marco@example.com", $"elenco: i destinatari della bozza ({names.Text})");

            // nella finestra: la bozza scelta si apre da modificare
            using var raw = new MemoryStream();
            message.WriteTo(raw);
            session.Store.AddMessages(drafts.Id, new[]
            {
                new MessageHeader(1, "<bozza-1@example.com>", null, message.Subject!, account.DisplayName, account.Email,
                    "Marco Rossi <marco@example.com>, Anna Verdi <anna@example.com>", "", DateTimeOffset.Now.AddMinutes(-5), true, false, false, raw.Length, true,
                    "Buongiorno Marco, ecco il preventivo aggiornato."),
            });
            var row = session.Store.Messages(drafts.Id).First();
            session.Store.SaveBody(row.Id, raw.ToArray(), message.TextBody ?? "");

            var window = new MainWindow(session, new StartOptions(true, Automatic: false)) { Width = 1280, Height = 800 };
            window.Show();
            pump();
            window.OpenFolderForChecks(drafts);
            pump();
            check(window.EntriesForChecks.Count == 1, $"cartella Bozze: la bozza nell'elenco ({window.EntriesForChecks.Count})");
            window.SelectForChecks(row);
            for (int i = 0; i < 6; i++) pump();
            var composer = window.ComposerForChecks;
            check(composer is { Draft.Reopened: true } && composer.Draft.DraftUid == 1 && composer.Draft.Subject == "R: Preventivo arredi",
                  "bozza scelta: si apre da modificare nel riquadro di lettura");
            var text = composer?.DocumentForChecks.ToPlainText() ?? "";
            check(text.Contains("Buongiorno Marco") && text.Contains("Giulia Bianchi") && composer?.DocumentForChecks.Paras.Any(p => p.Image != null) == true,
                  "bozza aperta: il testo com'era, con l'immagine");
            check(text.Split("Giulia Bianchi").Length == 2, "bozza aperta: la firma non si aggiunge una seconda volta");
            check(composer?.HasWork == false, "bozza aperta e non toccata: niente da salvare");
            check(composer?.PastesFormattedForChecks == true, "scrittura: Incolla porta formattazione e immagini, come nelle firme");
            check(composer?.DocumentForChecks.Paras.All(p => !p.Signature) == true && composer.DocumentForChecks.WordCount >= 6,
                  $"bozza aperta: è testo del messaggio, non firma (il menu Firma non lo sostituisce; {composer?.DocumentForChecks.WordCount} parole)");
            save(window, "bozza-aperta-" + suffix);

            // un altro messaggio: la bozza si chiude da sola, senza domande, e il messaggio si legge
            window.OpenFolderForChecks(inbox);
            pump();
            var other = window.EntriesForChecks.First().Row;
            window.SelectForChecks(other);
            for (int i = 0; i < 6; i++) pump();
            check(window.ComposerForChecks == null && window.SelectedForChecks?.Id == other.Id, "altro messaggio: la bozza si chiude da sola e si legge il messaggio");

            // la bozza letta senza intestazione Date: niente «1 gennaio 0001»
            var pane = window.ReadingForChecks;
            pane.Show(row, MessageContent.From(message), false);
            pump();
            var texts = pane.GetVisualDescendants().OfType<TextBlock>().Select(t => t.Text ?? "").ToList();
            check(!texts.Any(t => t.Contains("0001")), "messaggio senza data: la data dell'elenco, non l'anno 1");
            window.Close();
        }
    }
}
