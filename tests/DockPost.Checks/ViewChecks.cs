using System;
using System.IO;
using System.Linq;
using DockPost.Engine;
using DockPost.Mail;
using DockPost.Views;

namespace DockPost.Checks
{
    /// <summary>Visualizza: conversazioni, ordini nuovi, Barra Da fare e promemoria (senza finestre).</summary>
    internal static class ViewChecks
    {
        public static void Run(Action<bool, string> check, Func<string, string> tempFolder)
        {
            var folder = tempFolder("view");
            try
            {
                var session = new MailSession(folder, new MemorySecretStore(), null, offline: true);
                var account = SampleMailbox.Fill(session.Store);
                session.Accounts.Add(account);
                var store = session.Store;
                var inbox = store.Folders(account.Id).First(f => f.Kind == FolderKind.Inbox).Id;
                var rows = store.Messages(inbox);
                var sent = store.MessagesOfKind(account.Id, FolderKind.Sent);
                check(sent.Count == 1, "Posta inviata della casella di prova");

                // conversazioni: la risposta in Posta inviata entra nella conversazione "Cena di sabato"
                var threads = Conversations.Threads(rows.Concat(sent).ToList());
                var dinner = threads.FirstOrDefault(t => t.Count == 2);
                check(threads.Count == rows.Count && dinner != null && dinner.Any(r => r.FolderId != inbox), $"conversazioni: {threads.Count} con una di 2 messaggi");
                check(dinner != null && dinner[0].Date > dinner[1].Date, "conversazione: dal più recente");
                // due messaggi nuovi con lo stesso oggetto restano separati, una risposta li unisce al primo
                DateTimeOffset now = DateTimeOffset.Now;
                MessageRow Row(long id, string subject, string? mid = null, string? irt = null) =>
                    new(id, 1, (uint)id, mid, subject, "A", "a@x.it", "", "", now.AddMinutes(id), true, false, false, false, "", true, InReplyTo: irt);
                var sameSubject = Conversations.Threads(new[] { Row(1, "Ciao"), Row(2, "Ciao"), Row(3, "R: Ciao") });
                check(sameSubject.Count == 2 && sameSubject[0].Count == 2, $"stesso oggetto senza risposta: conversazioni separate ({sameSubject.Count})");
                var linked = Conversations.Threads(new[] { Row(1, "Domanda", "<a@x>"), Row(2, "Altro oggetto", "<b@x>", "<a@x>"), Row(3, "Terzo", "<c@x>", "<b@x>") });
                check(linked.Count == 1 && linked[0].Count == 3, "collegati da In-Reply-To a catena: una conversazione");

                // ordini nuovi
                var byCategory = store.Messages(new[] { inbox }, null, MessageSort.Categories, false);
                check(byCategory[0].Tags.Length > 0 && byCategory[^1].Tags.Length == 0, "ordine per categorie: senza categoria in fondo");
                var byFlag = store.Messages(new[] { inbox }, null, MessageSort.Flag, true);
                check(byFlag[0].Flagged && !byFlag[^1].Flagged, "ordine per contrassegno");
                check(store.Messages(new[] { inbox }, null, MessageSort.To, true).Count == rows.Count
                      && store.Messages(new[] { inbox }, null, MessageSort.Attachments, true)[0].HasAttachments, "ordine per destinatario e per allegati");

                // Contrassegno: Data inizio e Data di scadenza, i contrassegnati prima e gli altri in fondo
                var open = store.ToDo().Select(r => r.Id).ToHashSet();
                var byStart = store.Messages(new[] { inbox }, null, MessageSort.FlagStart, false);
                check(byStart.Take(open.Count).All(r => open.Contains(r.Id)) && !open.Contains(byStart[^1].Id), "ordine Contrassegno: Data inizio");
                var byDue = store.Messages(new[] { inbox }, null, MessageSort.FlagDue, false);
                check(byDue[0].Due != null && !open.Contains(byDue[^1].Id), "ordine Contrassegno: Data di scadenza");

                // Posta in arrivo evidenziata: newsletter e notifiche in Altro, le persone in Evidenziata
                check(FocusedInbox.IsAutomatic("news@example.com") && FocusedInbox.IsAutomatic("notifiche@banca.it") && FocusedInbox.IsAutomatic("no-reply@x.it")
                      && FocusedInbox.IsAutomatic("info@negozio.it") && !FocusedInbox.IsAutomatic("marco@example.com") && !FocusedInbox.IsAutomatic("newsome@x.it"),
                    "Evidenziata: indirizzi automatici");
                var people = store.Correspondents();
                check(people.Count >= 1, $"Evidenziata: persone a cui hai scritto ({people.Count})");
                var other = rows.Where(r => !FocusedInbox.IsFocused(r, people)).Select(r => r.FromAddress).ToList();
                check(other.Count == 2 && other.All(FocusedInbox.IsAutomatic), $"Evidenziata: in Altro {string.Join(", ", other)}");
                var news = rows.First(r => r.FromAddress == "news@example.com");
                check(FocusedInbox.IsFocused(news, people, alwaysFocused: new[] { "NEWS@example.com" })
                      && !FocusedInbox.IsFocused(rows.First(r => r.FromAddress == "marco@example.com"), people, alwaysOther: new[] { "marco@example.com" })
                      && FocusedInbox.IsFocused(news, new System.Collections.Generic.HashSet<string> { "news@example.com" })
                      && FocusedInbox.IsFocused(news with { Flagged = true }, people), "Evidenziata: scelte a mano, persone a cui scrivi, contrassegnati");

                // Barra Da fare: contrassegnati e con scadenza, non completati, fuori dal Cestino
                var todo = store.ToDo();
                check(todo.Count == 2 && todo.Any(r => r.Due != null), $"Da fare: due messaggi ({todo.Count})");
                var withDue = todo.First(r => r.Due != null);
                session.SetFollowUpAsync(withDue, FollowUp.Complete).GetAwaiter().GetResult();
                check(store.ToDo().Count == 1, "Da fare: completato, non c'è più");
                var last = store.ToDo()[0];
                session.MoveAsync(last, store.Folders(account.Id).First(f => f.Kind == FolderKind.Trash).Id).GetAwaiter().GetResult();
                check(store.ToDo().Count == 0, "Da fare: nel Cestino non conta");

                var today = new DateTime(2026, 12, 3); // giovedì
                DateTimeOffset On(int m, int d) => new(new DateTime(2026, m, d));
                check(MainWindow.ToDoBucket(null, today) == "noDate" && MainWindow.ToDoBucket(On(12, 2), today) == "overdue"
                      && MainWindow.ToDoBucket(On(12, 3), today) == "today" && MainWindow.ToDoBucket(On(12, 4), today) == "tomorrow"
                      && MainWindow.ToDoBucket(On(12, 6), today) == "thisWeek" && MainWindow.ToDoBucket(On(12, 7), today) == "nextWeek"
                      && MainWindow.ToDoBucket(On(12, 14), today) == "later", "Da fare: gruppi per scadenza");
            }
            finally
            {
                Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
                try { Directory.Delete(folder, true); } catch { }
            }
        }
    }
}
