using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using Avalonia;
using Avalonia.Controls;
using Avalonia.VisualTree;
using DockPost.Engine;
using DockPost.Views;
using MimeKit;

namespace DockPost.Checks
{
    /// <summary>I messaggi con tabelle e colori (report, avvisi dei backup, newsletter) si leggono come li ha scritti il mittente.</summary>
    internal static class TableChecks
    {
        // come li mandano i programmi di backup: tabelle dentro tabelle, percentuali, colori di riga
        private const string Backup = """
            <html><head><style>.d td{border:1px solid #a7a9ac;padding:2px 3px 2px 3px;font-size:12px} body{font-family:Tahoma}</style></head><body>
            <table cellspacing="0" cellpadding="0" width="100%" border="0" style="border-collapse:collapse">
             <tr><td style="background-color:#00B050;color:white;font-weight:bold;font-size:16px;height:70px;padding:0 0 0 15px" width="80%">Configuration Backup for SRV-PROVA<div style="font-size:12px;margin-top:5px">To: NAS_PROVA</div></td>
                 <td style="background-color:#00B050;color:white;font-weight:bold;font-size:16px;padding:0 15px 0 0" width="20%">Success<div style="font-size:12px">4 catalogs processed</div></td></tr>
             <tr><td colspan="2" style="background:#f3f4f4;color:#626365;font-size:16px;padding:5px;border:1px solid #a7a9ac">lunedì 7 dicembre 2026 10:30:38</td></tr>
             <tr><td colspan="2"><table class="d" cellspacing="0" cellpadding="0" width="100%" style="border-collapse:collapse">
               <tr><td><b>Start time</b></td><td>10:30:15</td><td><b>Data size</b></td><td>238,5 MB</td><td width="40%" rowspan="3">&nbsp;</td></tr>
               <tr><td><b>End time</b></td><td>10:30:38</td><td><b>Backup size</b></td><td>20,9 MB</td></tr>
               <tr><td><b>Duration</b></td><td>0:00:22</td><td><b>Compression</b></td><td>11,41x</td></tr></table></td></tr>
            </table><p style="color:#626365">Prova 1.0</p></body></html>
            """;

        private static string Report(int rows, int columns)
        {
            var sb = new StringBuilder("<style>td,th{border:1px solid black;font:7pt Arial} .neg{color:red}</style><table style='border-collapse:collapse'><tr><th colspan='" + columns + "'>Incassi di prova</th></tr>");
            for (int r = 0; r < rows; r++)
            {
                sb.Append("<tr><td>Negozio ").Append(r).Append("</td>");
                for (int c = 1; c < columns; c++) sb.Append(c % 4 == 0 ? "<td align=right class=neg>-" : "<td align=right>").Append(1000 + r * c).Append(",5</td>");
                sb.Append("</tr>");
            }
            return sb.Append("</table>").ToString();
        }

        private static MimeMessage Mail(string html, bool file)
        {
            var message = new MimeMessage();
            message.From.Add(new MailboxAddress("Report", "report@example.com"));
            message.To.Add(new MailboxAddress("Giulia Bianchi", "giulia@example.com"));
            message.Subject = "Incassi di prova";
            var text = new TextPart("html") { Text = html };
            if (!file) { message.Body = text; return message; }
            // un file con il nome ma senza "Content-Disposition: attachment", come fanno alcuni programmi
            var xls = new MimePart("application", "vnd.ms-excel") { Content = new MimeContent(new MemoryStream(new byte[2048])), ContentTransferEncoding = ContentEncoding.Base64 };
            xls.ContentType.Name = "incassi.xls";
            message.Body = new Multipart("mixed") { text, xls };
            return message;
        }

        public static void Run(Action<bool, string> check)
        {
            var blocks = Blocks.FromHtml(Backup);
            var table = blocks.OfType<TableBlock>().SingleOrDefault();
            check(table is { Columns: 2, Rows: 3, WidthPercent: 1 } && table.Cells[0].Background == 0x00B050 && table.Cells[2].ColumnSpan == 2, "tabella: colonne, sfondo e celle unite");
            var inner = table!.Cells[3].Blocks.OfType<TableBlock>().SingleOrDefault();
            check(inner is { Columns: 5 } && inner.Cells[0].Borders.All(b => b is { Width: 1, Color: 0xA7A9AC }) && inner.Cells[4].RowSpan == 3, "tabella interna: bordi dal foglio di stile");
            var title = (Paragraph)table.Cells[0].Blocks[0];
            check(title.Runs[0] is { Color: 0xFFFFFF, Size: 16, Bold: true }, "testo della cella: colore, dimensione e grassetto");
            check(Blocks.ToPlainText(blocks).Contains("Start time\t10:30:15\tData size\t238,5 MB"), "testo semplice: una riga per riga");
            check(Blocks.FromHtml("<table><tr><td>uno</td></tr><tr><td>due</td></tr></table>").All(b => b is Paragraph), "tabella che impila solo testo: paragrafi normali");
            check(Blocks.FromHtml("<table><tr><td style='background:url(https://example.com/x.png)'>a</td><td><img src='https://example.com/a.png'></td></tr></table>") is [TableBlock], "immagini di sfondo: ignorate");
            check(Blocks.FromHtml(string.Concat(Enumerable.Repeat("<table border=1><tr><td>", 300)) + "fondo").Count > 0, "300 tabelle una dentro l'altra: nessun errore");
            check(Blocks.FromHtml("<table border=1><tr><td colspan=99999 rowspan=99999>a</td><td>b</td></tr></table>") is [TableBlock { Columns: <= 200, Rows: 1 }], "celle unite esagerate: ridotte");

            var content = MessageContent.From(Mail(Report(60, 26), file: true));
            check(content.Attachments is [{ FileName: "incassi.xls" }], "file senza la dichiarazione di allegato: è un allegato");
            check(Blocks.FromHtml("<p style='font:bold 7pt/9pt Arial'>x</p>") is [Paragraph { Runs: [{ Bold: true, Size: > 9 and < 10 }] }], "carattere in forma abbreviata");
            // la graffetta nell'elenco, dalla struttura che manda il server
            bool Clip(string type, string name, string? contentId)
            {
                var file = new MailKit.BodyPartBasic(ContentType.Parse(type), "2") { ContentId = contentId };
                file.ContentType.Name = name;
                var body = new MailKit.BodyPartMultipart(new ContentType("multipart", "mixed"), "");
                body.BodyParts.Add(new MailKit.BodyPartText(new ContentType("text", "html"), "1"));
                body.BodyParts.Add(file);
                return MailClient.HasAttachments(new MailKit.MessageSummary(0) { Body = body });
            }
            check(Clip("application/vnd.ms-excel", "incassi.xls", null), "graffetta: file senza la dichiarazione di allegato");
            check(!Clip("image/png", "logo.png", "<logo@x>"), "graffetta: non per le immagini nel testo");
            var archive = App.CreateSession(new StartOptions(true, Automatic: false)).Store;
            var inbox = archive.FolderIdsOfKind(FolderKind.Inbox)[0];
            var without = archive.UidsWithoutAttachments(inbox);
            archive.SetHasAttachments(inbox, without.Take(1));
            check(!archive.AttachmentsChecked(inbox) && archive.UidsWithoutAttachments(inbox).Count == without.Count - 1, "graffetta aggiunta ai messaggi già in archivio");
            archive.SetAttachmentsChecked(inbox);
            check(archive.AttachmentsChecked(inbox), "archivio ricontrollato una volta sola");
            check(MessageContent.From(Mail(Backup, file: false)).Attachments.Count == 0, "messaggio senza file: nessun allegato");

        }

        public static void Windows(Action<bool, string> check, Action pump, Action<Window, string> save, string suffix)
        {
            var content = MessageContent.From(Mail(Report(60, 26), file: true));
            var pane = new ReadingPane();
            var window = new Window { Width = 1180, Height = 760, Content = pane, Classes = { "dock" } };
            window.Show();
            var row = new MessageRow(9300, 1, 1, null, "Prova", "Report", "report@example.com", "Giulia Bianchi <giulia@example.com>", "", DateTimeOffset.Now, true, false, false, true, "", true);
            pane.Show(row, MessageContent.From(Mail(Backup, file: false)), false);
            for (int i = 0; i < 4; i++) pump();
            var outer = pane.GetVisualDescendants().OfType<MailTable>().First();
            check(Math.Abs(outer.Bounds.Width - 1140) < 30, $"tabella al 100%: larga quanto il riquadro ({outer.Bounds.Width:0})");
            check(outer.ColumnsForChecks[0] > outer.ColumnsForChecks[1] * 3, "colonne in percentuale");
            save(window, "tabella-backup" + suffix);

            var watch = Stopwatch.StartNew();
            pane.Show(row, content, false);
            for (int i = 0; i < 4; i++) pump();
            check(watch.ElapsedMilliseconds < 4000, $"report di 1500 celle disegnato in {watch.ElapsedMilliseconds} ms");
            var report = pane.GetVisualDescendants().OfType<MailTable>().First();
            save(window, "tabella-report" + suffix);
            window.Width = 520;
            for (int i = 0; i < 4; i++) pump();
            var scroll = report.FindAncestorOfType<TableScroll>()!;
            check(scroll.Extent.Width > scroll.Viewport.Width, "tabella più larga del riquadro: scorre in orizzontale");
            window.Close();
        }
    }
}
