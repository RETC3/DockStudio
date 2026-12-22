using System;
using System.Linq;
using Avalonia.Controls;
using DockPost.Engine;
using DockPost.Views;

namespace DockPost.Checks
{
    /// <summary>
    /// La finestra di un messaggio (Apri in un'altra finestra): immagini nei temi e nelle lingue, e Elimina che porta
    /// il messaggio nel Cestino e chiude la finestra. Su una casella di prova sua, per non cambiare le altre prove.
    /// </summary>
    internal static class MessageWindowChecks
    {
        public static void Windows(Action<bool, string> check, Action pump, Action<Window, string> save, string suffix)
        {
            var session = App.CreateSession(new StartOptions(true, Automatic: false));
            var main = new MainWindow(session, new StartOptions(true, Automatic: false)) { Width = 1280, Height = 800 };
            main.Show();
            for (int i = 0; i < 4; i++) pump();
            main.SelectMessage(0);
            for (int i = 0; i < 4; i++) pump();
            save(main, "lettura-pulsanti-" + suffix);
            if (main.SelectedForChecks is not { } row) { check(false, "finestra del messaggio: nessun messaggio scelto"); main.Close(); return; }

            main.OpenInWindowForChecks(row);
            MessageWindow? msg = null;
            for (int i = 0; i < 20 && (msg = main.OwnedWindows.OfType<MessageWindow>().FirstOrDefault()) == null; i++) pump();
            check(msg != null, "finestra del messaggio aperta");
            if (msg == null) { main.Close(); return; }
            for (int i = 0; i < 4; i++) pump();
            check(msg.Title == row.Subject, $"titolo: l'oggetto ({msg.Title})");
            save(msg, "messaggio-finestra-" + suffix);

            // Elimina dal nastro Messaggio: nel Cestino, la finestra si chiude
            var trash = session.Store.Folders(session.Store.FolderById(row.FolderId)!.AccountId).First(f => f.Kind == FolderKind.Trash).Id;
            if (RibbonProbe.Exact(msg, Text.T("action.delete")) is { } delete) RibbonProbe.Click(msg, delete, pump);
            for (int i = 0; i < 20 && msg.IsVisible; i++) pump();
            check(session.Store.Messages(trash).Any(r => r.MessageId == row.MessageId), "Elimina: il messaggio va nel Cestino");
            check(!msg.IsVisible, "Elimina: la finestra si chiude");
            main.Close();
            pump();
            session.DisposeAsync().AsTask().Wait(3000);
        }
    }
}
