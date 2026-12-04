using System;
using System.IO;
using System.Linq;
using System.Threading;
using DockPost.Engine;
using DockPost.Mail;

namespace DockPost.Checks
{
    /// <summary>Invia/Ricevi: Offline, Posta in uscita, modifiche in attesa del server, messaggi segnati per il download.</summary>
    internal static class SendReceiveChecks
    {
        public static void Run(Action<bool, string> check, Func<string, string> tempFolder)
        {
            OfflineAccount(check, tempFolder("offline"));
            SampleOutbox(check, tempFolder("outbox"));
            Marks(check, tempFolder("marks"));
        }

        private static Draft Draft(Account account, string subject) => new()
        {
            AccountId = account.Id, To = "marco@example.com", Subject = subject, Body = "Testo di prova.",
        };

        /// <summary>Un account vero (non la casella di prova) con Offline acceso: niente rete, tutto in attesa.</summary>
        private static void OfflineAccount(Action<bool, string> check, string folder)
        {
            try
            {
                var session = new MailSession(folder, new MemorySecretStore(), null) { WorkOffline = true };
                var account = SampleMailbox.Fill(session.Store);
                session.Accounts.Add(account);
                var store = session.Store;
                var folders = store.Folders(account.Id);
                long Id(FolderKind kind) => folders.First(f => f.Kind == kind).Id;
                var inbox = Id(FolderKind.Inbox);
                var archive = Id(FolderKind.Archive);
                var trash = Id(FolderKind.Trash);
                var work = folders.First(f => f.Path == "Lavoro").Id;
                check(session.LocalOnly, "Offline: senza server");

                // Invia/Ricevi offline: non parte (nessuna connessione, nessun errore)
                session.SyncAllAsync(CancellationToken.None).GetAwaiter().GetResult();
                check(!session.IsSyncing && session.States.All(s => s.Error == null), "Offline: Invia/Ricevi non si collega");

                // letto
                var rows = store.Messages(inbox);
                var first = rows[0];
                session.SetFlagsAsync(first, !first.Seen, null).GetAwaiter().GetResult();
                check(store.Message(first.Id)!.Seen == !first.Seen, "Offline: letto/da leggere nell'archivio");
                var ops = store.PendingOps();
                check(ops.Count == 1 && ops[0].Kind == PendingOp.Flags && ops[0].Folder == inbox && ops[0].Uid == first.Uid,
                    "Offline: il cambio di letto aspetta il server");

                // spostato due volte: sul server basta uno spostamento, dalla posizione originale
                var second = rows[1];
                session.MoveAsync(second, archive).GetAwaiter().GetResult();
                var inArchive = store.Messages(archive).First(r => r.Id == second.Id);
                session.MoveAsync(inArchive, work).GetAwaiter().GetResult();
                var inWork = store.Messages(work).First(r => r.Id == second.Id);
                var moves = store.PendingOps().Where(o => o.Kind == PendingOp.Move).ToList();
                check(moves.Count == 1 && moves[0].Folder == inbox && moves[0].Uid == second.Uid && moves[0].Target == work && moves[0].LocalUid == inWork.Uid,
                    $"Offline: spostato due volte, un solo spostamento in attesa ({moves.Count})");
                check(inWork.Uid > folders.First(f => f.Id == work).LastUid, "Offline: UID locale oltre quelli del server");

                // contrassegnato dopo lo spostamento: vale per il messaggio dov'è sul server
                session.SetFlagsAsync(inWork, null, true).GetAwaiter().GetResult();
                var flag = store.PendingOps().Last();
                check(flag.Kind == PendingOp.Flags && flag.Folder == inbox && flag.Uid == second.Uid && flag.Flagged == true,
                    "Offline: contrassegno sul messaggio nella sua cartella del server");

                // eliminato: nel Cestino dell'archivio, in attesa
                var third = rows[2];
                bool gone = session.DeleteAsync(third).GetAwaiter().GetResult();
                check(!gone && store.Messages(trash).Any(r => r.Id == third.Id), "Offline: eliminato nel Cestino dell'archivio");
                check(store.PendingOps().Count(o => o.Kind == PendingOp.Move && o.Target == trash) == 1, "Offline: eliminazione in attesa");

                // dal Cestino per sempre il messaggio spostato offline: resta una sola eliminazione dalla posizione originale
                var inTrash = store.Messages(trash).First(r => r.Id == third.Id);
                session.DeleteAsync(inTrash).GetAwaiter().GetResult();
                var expunge = store.PendingOps().Where(o => o.Folder == inbox && o.Uid == third.Uid).ToList();
                check(expunge.Count == 1 && expunge[0].Kind == PendingOp.Expunge, "Offline: eliminato per sempre, una sola azione in attesa");

                // invio: in Posta in uscita
                Draft? queued = null;
                session.Queued += d => queued = d;
                bool sent = session.SendAsync(Draft(account, "In uscita"), CancellationToken.None).GetAwaiter().GetResult();
                var outbox = store.Folders(account.Id).FirstOrDefault(f => f.Kind == FolderKind.Outbox);
                check(!sent && queued != null && outbox is { Total: 1 }, "Offline: il messaggio resta in Posta in uscita");
                check(session.OutboxCount == 1, "Posta in uscita: un messaggio in attesa");
                var outRow = store.Messages(outbox!.Id).Single();
                check(outRow.Subject == "In uscita" && store.BodyPath(outRow.Id) != null, "Posta in uscita: oggetto e contenuto salvati");
                int pending = session.PendingCount;

                // un secondo messaggio eliminato dalla Posta in uscita non parte più (e non va al server)
                session.SendAsync(Draft(account, "Ci ripenso"), CancellationToken.None).GetAwaiter().GetResult();
                var second2 = store.Messages(outbox.Id).First(r => r.Subject == "Ci ripenso");
                session.DeleteAsync(second2).GetAwaiter().GetResult();
                check(session.OutboxCount == 1 && session.PendingCount == pending, "Posta in uscita: eliminato, non parte e non va al server");

                // la Posta in uscita è solo locale: la sincronizzazione delle cartelle non la toglie
                store.RemoveFoldersExcept(account.Id, folders.Select(f => f.Path).ToList());
                check(store.Folders(account.Id).Any(f => f.Kind == FolderKind.Outbox), "Posta in uscita: resta dopo l'aggiornamento delle cartelle");

                // Annulla tutto non toglie nulla in attesa
                session.CancelAll();
                check(session.OutboxCount == 1 && session.PendingCount == pending, "Annulla tutto: Posta in uscita e modifiche restano");
            }
            finally { Clean(folder); }
        }

        /// <summary>Casella di prova: con Offline il messaggio va in Posta in uscita, tornando online "parte" in Posta inviata.</summary>
        private static void SampleOutbox(Action<bool, string> check, string folder)
        {
            try
            {
                var session = new MailSession(folder, new MemorySecretStore(), null, offline: true) { WorkOffline = true };
                var account = SampleMailbox.Fill(session.Store);
                session.Accounts.Add(account);
                var sentFolder = session.Store.Folders(account.Id).First(f => f.Kind == FolderKind.Sent);
                int before = sentFolder.Total;
                session.SendAsync(Draft(account, "Prova"), CancellationToken.None).GetAwaiter().GetResult();
                check(session.OutboxCount == 1, "casella di prova offline: in Posta in uscita");
                // le modifiche offline della casella di prova non aspettano un server che non c'è
                var row = session.Store.Messages(session.Store.Folders(account.Id).First(f => f.Kind == FolderKind.Inbox).Id)[0];
                session.SetFlagsAsync(row, !row.Seen, null).GetAwaiter().GetResult();
                check(session.PendingCount == 0, "casella di prova: nessuna modifica in attesa del server");
                session.WorkOffline = false;
                int n = session.SendAllAsync().GetAwaiter().GetResult();
                var after = session.Store.Folders(account.Id).First(f => f.Kind == FolderKind.Sent).Total;
                check(n == 1 && session.OutboxCount == 0 && after == before + 1, $"Invia tutti: dalla Posta in uscita a Posta inviata ({n}, {after - before})");
            }
            finally { Clean(folder); }
        }

        private static void Marks(Action<bool, string> check, string folder)
        {
            try
            {
                var session = new MailSession(folder, new MemorySecretStore(), null, offline: true);
                var account = SampleMailbox.Fill(session.Store);
                session.Accounts.Add(account);
                var store = session.Store;
                var inbox = store.Folders(account.Id).First(f => f.Kind == FolderKind.Inbox).Id;
                store.AddMessages(inbox, new[]
                {
                    new MessageHeader(900, "<solo-intestazione@example.com>", null, "Solo intestazione", "Paolo", "paolo@example.com",
                        "giulia@example.com", "", DateTimeOffset.Now, false, false, false, 5000, false, "…"),
                });
                var row = store.Messages(inbox).First(r => r.Uid == 900);
                check(!row.HasBody && !row.MarkedForDownload, "solo intestazione: senza contenuto e senza segno");
                session.MarkForDownload(new[] { row }, true);
                row = store.Message(row.Id)!;
                check(row.MarkedForDownload && store.MarkedForDownload(account.Id).Count == 1, "Segna per il download");
                check(store.MarkedForDownload(account.Id, new[] { store.Folders(account.Id).First(f => f.Kind == FolderKind.Archive).Id }).Count == 0,
                    "segnati: solo nelle cartelle scelte");
                session.MarkForDownload(new[] { row }, false);
                check(!store.Message(row.Id)!.MarkedForDownload && store.MarkedForDownload(account.Id).Count == 0, "Deseleziona per download");

                session.SetHeadersOnly(account, true);
                check(session.Accounts.Find(account.Id)!.HeadersOnly, "Preferenze download: solo intestazioni");
            }
            finally { Clean(folder); }
        }

        private static void Clean(string folder)
        {
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            try { Directory.Delete(folder, true); } catch { }
        }
    }
}
