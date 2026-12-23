using System;
using System.Linq;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using DockPost.Engine;
using DockPost.Views;
using MimeKit;

namespace DockPost.Checks
{
    /// <summary>I destinatari su una riga con "più altri N", e la data di arrivo in alto a destra.</summary>
    internal static class RecipientChecks
    {
        public static void Windows(Action<bool, string> check, Action pump, Action<Window, string> save, string suffix)
        {
            MimeMessage Mail(int to, int cc)
            {
                var m = new MimeMessage { Subject = "Comunicazione di prova", Date = new DateTimeOffset(2026, 12, 7, 9, 0, 0, TimeSpan.Zero), Body = new TextPart("plain") { Text = "Buongiorno,\n\nin allegato la comunicazione." } };
                m.From.Add(new MailboxAddress("Risorse Umane", "risorse@example.com"));
                for (int i = 1; i <= to; i++) m.To.Add(new MailboxAddress("'Persona Prova " + i + "'", $"persona{i}@example.com"));
                for (int i = 1; i <= cc; i++) m.Cc.Add(new MailboxAddress("Copia Prova " + i, $"copia{i}@example.com"));
                return m;
            }

            var pane = new ReadingPane();
            pane.Respond += _ => { };
            var window = new Window { Width = 1060, Height = 420, Content = pane, Classes = { "dock" } };
            window.Show();
            void Wait() { for (int i = 0; i < 4; i++) pump(); }
            RecipientList List() => pane.GetVisualDescendants().OfType<RecipientList>().Single();
            var row = new MessageRow(9400, 1, 1, null, "Prova", "Risorse Umane", "risorse@example.com", "", "", DateTimeOffset.Now, true, false, false, true, "", true);

            var mail = Mail(4, 36);
            // il primo "Received" è quello del server di chi riceve
            mail.Headers.Insert(0, "Received", "from a.example.com by b.example.com; Mon, 7 Dec 2026 09:05:00 +0000");
            check(ReadingPane.ArrivalOf(mail) == new DateTimeOffset(2026, 12, 7, 9, 5, 0, TimeSpan.Zero), "ora di arrivo dal server che riceve");
            check(ReadingPane.ArrivalOf(Mail(1, 0)) == null, "senza Received: nessuna ora di arrivo");
            pane.Show(row, MessageContent.From(mail), false);
            Wait();
            int wide = List().HiddenForChecks;
            check(!List().Expanded && wide is > 20 and < 40 && List().LineForChecks.StartsWith(Text.T("message.to") + " Persona Prova 1; Persona Prova 2", StringComparison.Ordinal), $"40 destinatari su una riga ({wide} nascosti)");
            check(List().Bounds.Height < 30, $"una riga sola ({List().Bounds.Height:0})");
            check(pane.ArrivalTextForChecks!.Contains("2026"), $"data e ora di arrivo ({pane.ArrivalTextForChecks})");
            save(window, "destinatari-chiusi-" + suffix);

            window.Width = 560;
            Wait();
            check(List().HiddenForChecks > wide, "riquadro stretto: meno nomi");
            window.Width = 1060;
            Wait();
            check(List().HiddenForChecks == wide, "riquadro largo di nuovo: come prima");

            List().MoreForChecks.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Wait();
            check(List().Expanded && List().GetVisualDescendants().OfType<SelectableTextBlock>().Any(t => t.IsEffectivelyVisible && t.Text!.Contains("copia36@example.com")), "aperto: tutti i destinatari con l'indirizzo");
            save(window, "destinatari-aperti-" + suffix);
            pane.Show(row, MessageContent.From(mail), true);
            Wait();
            check(List().Expanded, "stesso messaggio ridisegnato: resta aperto");
            pane.Show(row with { Id = 9401 }, MessageContent.From(Mail(1, 1)), false);
            Wait();
            check(!List().Expanded && List().HiddenForChecks == 0 && List().LineForChecks == $"{Text.T("message.to")} Persona Prova 1; {Text.T("message.cc")} Copia Prova 1", "altro messaggio: chiuso, due nomi");
            pane.Show(row with { Id = 9402 }, MessageContent.From(Mail(0, 0)), false);
            Wait();
            check(!List().IsVisible, "nessun destinatario: nessuna riga");
            window.Close();
        }
    }
}
