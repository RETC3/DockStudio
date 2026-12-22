using System;
using System.Linq;
using Avalonia.Controls;
using Avalonia.VisualTree;
using DockPost.Engine;
using DockPost.Views;
using MimeKit;

namespace DockPost.Checks
{
    /// <summary>I messaggi precedenti di un thread: dove finisce uno e comincia l'altro, come in Outlook.</summary>
    internal static class ThreadChecks
    {
        /// <summary>Una risposta come le scrive Outlook: testo, firma, poi riga sopra "Da: … Oggetto:" e il messaggio di prima.</summary>
        internal const string OutlookReply = @"<html><body>
<p>Perfetto, grazie mille.</p><p>Saluti</p>
<p><b>Giulia</b><br>Ufficio acquisti<br>+39 06 0000000</p>
<div style=""border:none;border-top:solid #E1E1E1 1.0pt;padding:3.0pt 0cm 0cm 0cm"">
<p class=""MsoNormal""><b>Da:</b> Marco Rossi &lt;marco@example.com&gt;<br><b>Inviato:</b> martedì 22 dicembre 2026 15:50<br><b>A:</b> Giulia Bianchi &lt;giulia@example.com&gt;<br><b>Cc:</b> Anna Verdi &lt;anna@example.com&gt;<br><b>Oggetto:</b> R: causale fornitore</p>
</div>
<p>Scusa, avevo capito male: ho verificato il DDT e sistemato gli scarichi di magazzino.</p><p>Ciao.</p>
<div style=""border:none;border-top:solid #E1E1E1 1.0pt;padding:3.0pt 0cm 0cm 0cm"">
<p><b>Da:</b> Giulia Bianchi &lt;giulia@example.com&gt;<br><b>Inviato:</b> martedì 22 dicembre 2026 12:10<br><b>A:</b> Marco Rossi &lt;marco@example.com&gt;<br><b>Oggetto:</b> causale fornitore</p>
</div>
<p>Ciao Marco, la causale del fornitore Esempio non torna con il DDT. Puoi controllare?</p>
</body></html>";

        public static void Run(Action<bool, string> check)
        {
            var blocks = Blocks.FromHtml(OutlookReply);
            var headers = blocks.OfType<Paragraph>().Where(p => p.Style == BlockStyle.ReplyHeader).ToList();
            check(headers.Count == 2 && headers[0].PlainText.StartsWith("Da: Marco Rossi") && headers[0].PlainText.Contains("Oggetto: R: causale fornitore"),
                  $"Outlook: due messaggi precedenti, con la loro intestazione ({headers.Count})");
            int first = blocks.IndexOf(headers[0]), second = blocks.IndexOf(headers[1]);
            check(blocks[first - 1] is RuleBlock && blocks[second - 1] is RuleBlock && blocks.OfType<RuleBlock>().Count() == 2,
                  "Outlook: una riga sopra ogni intestazione, senza doppioni");
            check(blocks.OfType<Paragraph>().First().PlainText == "Perfetto, grazie mille." && blocks.OfType<Paragraph>().Last().Style == BlockStyle.Paragraph,
                  "il testo dei messaggi resta testo normale");

            // intestazione su più paragrafi (Outlook per Mac, OWA) e in inglese
            var split = Blocks.FromHtml("<p>Thanks</p><hr><p><b>From:</b> Mark</p><p><b>Sent:</b> Monday</p><p><b>To:</b> Julia</p><p><b>Subject:</b> Quote</p><p>Hello</p>");
            check(split.OfType<Paragraph>().Count(p => p.Style == BlockStyle.ReplyHeader) == 4 && split.OfType<RuleBlock>().Count() == 1,
                  "intestazione su più paragrafi, in inglese, dopo un <hr>: una riga sola");

            // Gmail e Apple Mail: "Il giorno … ha scritto:" e la citazione
            var gmail = Blocks.FromHtml("<div>Va bene!</div><div class=\"gmail_quote\"><div class=\"gmail_attr\">Il giorno mar 22 dic 2026 alle ore 15:50 Marco Rossi &lt;marco@example.com&gt; ha scritto:<br></div><blockquote>Ci vediamo domani?</blockquote></div>");
            check(gmail.OfType<Paragraph>().Any(p => p.Style == BlockStyle.ReplyHeader && p.PlainText.StartsWith("Il giorno")) && gmail.OfType<RuleBlock>().Count() == 1,
                  "Gmail: «Il giorno … ha scritto:» con la riga sopra");

            // testo semplice: "-----Messaggio originale-----" e le righe sotto
            var plain = Blocks.FromText("Ok, grazie.\n\n-----Messaggio originale-----\nDa: Marco Rossi\nInviato: martedì 22 dicembre 2026\nOggetto: prova\n\nTesto di prima.");
            check(plain.OfType<RuleBlock>().Count() == 1 && plain.OfType<Paragraph>().Count(p => p.Style == BlockStyle.ReplyHeader) == 1
                  && !plain.OfType<Paragraph>().Any(p => p.PlainText.Contains("Messaggio originale")),
                  "testo semplice: «Messaggio originale» diventa la riga, sotto l'intestazione");

            // niente falsi allarmi: "Da:" in mezzo al testo, senza data
            var normal = Blocks.FromText("Da: domani si cambia orario.\n\nA: tutti gli uffici.");
            check(!normal.OfType<Paragraph>().Any(p => p.Style == BlockStyle.ReplyHeader) && !normal.OfType<RuleBlock>().Any(),
                  "«Da:» senza «Inviato:»: resta testo normale");
            check(Blocks.ToPlainText(blocks).Contains("Da: Marco Rossi"), "testo semplice del messaggio (ricerca, risposte): l'intestazione c'è");
        }

        public static void Windows(Action<bool, string> check, Action pump, Action<Window, string> save, string suffix)
        {
            var message = new MimeMessage();
            message.From.Add(new MailboxAddress("Giulia Bianchi", "giulia@example.com"));
            message.To.Add(new MailboxAddress("Marco Rossi", "marco@example.com"));
            message.Subject = "R: R: causale fornitore";
            message.Body = new TextPart("html") { Text = OutlookReply };
            var content = MessageContent.From(message);
            var row = new MessageRow(9100, 1, 1, null, message.Subject, "Giulia Bianchi", "giulia@example.com", "Marco Rossi <marco@example.com>", "",
                DateTimeOffset.Now, true, false, false, false, "Perfetto, grazie mille.", true);
            var pane = new ReadingPane();
            var window = new Window { Width = 900, Height = 900, Content = pane, Classes = { "dock" } };
            window.Show();
            pane.Show(row, content, false);
            for (int i = 0; i < 4; i++) pump();
            var boxes = pane.GetVisualDescendants().OfType<Border>().Where(b => (b.Tag as string) == "reply-header").ToList();
            check(boxes.Count == 2 && boxes.All(b => b.IsEffectivelyVisible), $"riquadro di lettura: le intestazioni dei messaggi precedenti nel loro riquadro ({boxes.Count})");
            save(window, "thread-" + suffix);
            window.Close();
        }
    }
}
