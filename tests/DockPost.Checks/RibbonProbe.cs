using System;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.VisualTree;
using DockPost.Views;

namespace DockPost.Checks
{
    /// <summary>Clic veri (mouse simulato) sui pulsanti del nastro Home.</summary>
    internal static class RibbonProbe
    {
        private static string Label(Button b) => string.Concat(b.GetVisualDescendants().OfType<TextBlock>()
            .Select(t => t.Text ?? string.Concat(t.Inlines?.OfType<Avalonia.Controls.Documents.Run>().Select(r => r.Text) ?? Array.Empty<string>())))
            .Trim();

        public static Button? Find(Window window, string text) => window.GetVisualDescendants().OfType<Button>()
            .FirstOrDefault(b => b.IsEffectivelyVisible && Label(b).Contains(text, StringComparison.Ordinal) && b.TranslatePoint(default, window) is { Y: > 30 and < 150 });

        /// <summary>Larghezza della finestrella del menu aperto (il Popup del flyout non è pubblico).</summary>
        private static double MenuWidth(Avalonia.Controls.Primitives.FlyoutBase? flyout)
        {
            var popup = typeof(Avalonia.Controls.Primitives.PopupFlyoutBase)
                .GetProperty("Popup", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public)
                ?.GetValue(flyout) as Avalonia.Controls.Primitives.Popup;
            return popup?.Child?.Bounds.Width ?? 0;
        }

        public static bool Click(Window window, Button b, Action pump)
        {
            var c = b.TranslatePoint(new Point(b.Bounds.Width / 2, b.Bounds.Height / 2), window)!.Value;
            window.MouseMove(c);
            window.MouseDown(c, MouseButton.Left);
            window.MouseUp(c, MouseButton.Left);
            pump();
            return true;
        }

        public static void Run(MainWindow window, DockPost.Mail.MailSession session, Action<bool, string> check, Action pump)
        {
            window.SelectMessage(0);
            pump();
            var before = window.SelectedForChecks;
            check(before is { Seen: true }, "messaggio aperto: letto");

            var read = Find(window, "Da leggere/Letto");
            check(read != null, "pulsante Da leggere/Letto");
            if (read != null)
            {
                Click(window, read, pump);
                check(window.SelectedForChecks is { Seen: false }, $"clic su Da leggere/Letto: da leggere ({window.SelectedForChecks?.Seen})");
                Click(window, read, pump);
                check(window.SelectedForChecks is { Seen: true }, $"di nuovo: letto ({window.SelectedForChecks?.Seen})");
            }

            // tutto il nastro dentro la finestra
            var filter = Find(window, "Filtra posta");
            check(filter != null && filter.TranslatePoint(new Point(filter.Bounds.Width, 0), window)!.Value.X <= window.Bounds.Width - 20,
                "Filtra posta dentro la finestra");

            // Archivia ed Elimina senza server: nella cartella giusta dell'archivio
            var account = session.Accounts.Items[0];
            int Total(DockPost.Engine.FolderKind kind) => session.Store.Folders(account.Id).First(f => f.Kind == kind).Total;
            int archived = Total(DockPost.Engine.FolderKind.Archive), trashed = Total(DockPost.Engine.FolderKind.Trash), count = window.MessageCount;
            if (Find(window, "Archivia") is { } archive) Click(window, archive, pump);
            check(window.MessageCount == count - 1 && Total(DockPost.Engine.FolderKind.Archive) == archived + 1, "Archivia: il messaggio va in Archivio");
            window.SelectMessage(0);
            pump();
            if (Find(window, "Elimina") is { } delete) Click(window, delete, pump);
            check(window.MessageCount == count - 2 && Total(DockPost.Engine.FolderKind.Trash) == trashed + 1, "Elimina: il messaggio va nel Cestino");
            window.SelectMessage(0);
            pump();

            // Sposta: scelta di una cartella dal menu
            if (Find(window, "Sposta") is { } moveButton)
            {
                Click(window, moveButton, pump);
                var target = (moveButton.Flyout as MenuFlyout)?.Items.OfType<MenuItem>()
                    .FirstOrDefault(i => (i.Header as string)?.Trim() == "Archivio");
                check(target != null, "Sposta: c'è la cartella Archivio nel menu");
                if (target != null)
                {
                    int inArchive = Total(DockPost.Engine.FolderKind.Archive), listed = window.MessageCount;
                    target.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(MenuItem.ClickEvent));
                    moveButton.Flyout?.Hide();
                    pump();
                    check(window.MessageCount == listed - 1 && Total(DockPost.Engine.FolderKind.Archive) == inArchive + 1,
                        $"Sposta → Archivio: il messaggio si sposta ({window.MessageCount}/{listed}, archivio {Total(DockPost.Engine.FolderKind.Archive)})");
                }
                window.SelectMessage(0);
                pump();
            }

            // azione rapida "Fatto": letto, completato e in Archivio
            // (con il nastro stretto le azioni rapide sono nella tendina "Azioni rapide")
            Action? runDone = Find(window, "Fatto") is { } doneButton ? () => Click(window, doneButton, pump)
                : Find(window, "Azioni rapide") is { } stepsButton ? () =>
                {
                    Click(window, stepsButton, pump);
                    (stepsButton.Flyout as MenuFlyout)?.Items.OfType<MenuItem>().FirstOrDefault(i => i.Header as string == "Fatto")
                        ?.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(MenuItem.ClickEvent));
                    stepsButton.Flyout?.Hide();
                    pump();
                } : null;
            if (runDone != null)
            {
                int inArchive = Total(DockPost.Engine.FolderKind.Archive), listed = window.MessageCount;
                runDone();
                check(window.MessageCount == listed - 1 && Total(DockPost.Engine.FolderKind.Archive) == inArchive + 1,
                    $"azione rapida Fatto: il messaggio va in Archivio ({window.MessageCount}/{listed})");
                window.SelectMessage(0);
                pump();
            }
            else check(false, "pulsante dell'azione rapida Fatto");

            // Ignora: chiede conferma in una finestra
            if (Find(window, "Ignora") is { } ignore)
            {
                Click(window, ignore, pump);
                var confirm = window.OwnedWindows.FirstOrDefault();
                check(confirm != null, "Ignora: si apre la conferma");
                confirm?.Close();
                pump();
            }
            else check(false, "pulsante Ignora");

            foreach (var name in new[] { "Sposta", "Regole", "Categorizza", "Completa", "Pulisci", "Posta indesiderata", "Nuovi elementi", "Altro", "Filtra posta" })
            {
                var b = Find(window, name);
                if (b == null) { check(false, $"pulsante {name}"); continue; }
                Click(window, b, pump);
                bool open = b.Flyout is { IsOpen: true } f && f is MenuFlyout m && m.Items.Count > 0;
                // il menu deve anche avere una larghezza vera: riempito troppo tardi restava largo 2 pixel, cioè invisibile
                double width = MenuWidth(b.Flyout);
                check(open && width > 60, $"clic su {name}: menu aperto ({(b.Flyout as MenuFlyout)?.Items.Count} voci, aperto {b.Flyout?.IsOpen}, largo {width:0})");
                b.Flyout?.Hide();
                pump();
            }

            SendReceive(window, session, check, pump);
        }

        /// <summary>Scheda Invia/Ricevi: le tendine si aprono e Offline si accende e si spegne.</summary>
        private static void SendReceive(MainWindow window, DockPost.Mail.MailSession session, Action<bool, string> check, Action pump)
        {
            window.ShowTabForChecks("sendReceive");
            pump();
            window.SelectMessage(0);
            pump();
            foreach (var name in new[] { "Gruppi di invio/ricezione", "Segna per il download", "Deseleziona per download", "Elabora intestazioni contrassegnate", "Preferenze download" })
            {
                var b = Find(window, name);
                if (b == null) { check(false, $"Invia/Ricevi: pulsante {name}"); continue; }
                Click(window, b, pump);
                double width = MenuWidth(b.Flyout);
                check(b.Flyout is { IsOpen: true } && width > 60, $"Invia/Ricevi: clic su {name}, menu aperto (largo {width:0})");
                b.Flyout?.Hide();
                pump();
            }
            foreach (var name in new[] { "Invia/Ricevi in tutte le cartelle", "Aggiorna cartella", "Invia tutti", "Mostra stato", "Annulla tutto", "Scarica intestazioni" })
                check(Find(window, name) != null, $"Invia/Ricevi: pulsante {name}");

            // Mostra stato: una finestra per account
            if (Find(window, "Mostra stato") is { } status)
            {
                Click(window, status, pump);
                var dialog = window.OwnedWindows.OfType<SyncStatusWindow>().FirstOrDefault();
                check(dialog != null, "Mostra stato: si apre la finestra dello stato");
                dialog?.Close();
                pump();
            }

            // Offline acceso e spento
            if (Find(window, "Offline") is { } offline)
            {
                Click(window, offline, pump);
                check(session.WorkOffline && App.Settings.WorkOffline, "Offline: acceso con un clic");
                if (Find(window, "Offline") is { } again) Click(window, again, pump);
                check(!session.WorkOffline && !App.Settings.WorkOffline, "Offline: spento con un altro clic");
            }
            else check(false, "Invia/Ricevi: pulsante Offline");
            window.ShowTabForChecks("home");
            pump();
            View(window, check, pump);
        }

        /// <summary>Pulsante col nome per l'accessibilità uguale a <paramref name="name"/> (nel nastro, se <paramref name="ribbon"/>).</summary>
        private static Button? Named(Window window, string name, bool ribbon = true) => window.GetVisualDescendants().OfType<Button>()
            .FirstOrDefault(b => b.IsEffectivelyVisible && Avalonia.Automation.AutomationProperties.GetName(b) == name
                                 && (!ribbon || b.TranslatePoint(default, window) is { Y: > 30 and < 150 }));

        private static void ChooseFromMenu(Window window, string button, string item, Action pump)
        {
            if (Named(window, button) is not { } b) return;
            Click(window, b, pump);
            (b.Flyout as MenuFlyout)?.Items.OfType<MenuItem>().FirstOrDefault(i => i.Header as string == item)
                ?.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(MenuItem.ClickEvent));
            b.Flyout?.Hide();
            pump();
        }

        /// <summary>Scheda Visualizza: tendine, visualizzazione a colonne, conversazioni, Barra Da fare, promemoria.</summary>
        private static void View(MainWindow window, Action<bool, string> check, Action pump)
        {
            window.ShowTabForChecks("view");
            pump();
            foreach (var name in new[] { "Cambia visualizzazione", "Impostazioni conversazioni", "Anteprima messaggio", "Disposizione", "Espandi/comprimi",
                         "Riquadro delle cartelle", "Riquadro di lettura", "Barra Da fare" })
            {
                var b = Named(window, name);
                if (b == null) { check(false, $"Visualizza: pulsante {name}"); continue; }
                Click(window, b, pump);
                double width = MenuWidth(b.Flyout);
                check(b.Flyout is { IsOpen: true } && width > 60, $"Visualizza: clic su {name}, menu aperto (largo {width:0})");
                b.Flyout?.Hide();
                pump();
            }
            foreach (var name in new[] { "Impostazioni visualizzazione", "Ripristina visualizzazione corrente", "Mostra come conversazioni", "Cambia ordine",
                         "Aggiungi colonne", "Riduci spaziatura", "Finestra promemoria", "Chiudi tutti gli elementi", "Data", "Da", "A", "Categorie" })
                check(Named(window, name) != null, $"Visualizza: pulsante {name}");

            // Singola: tabella a colonne, un clic sull'intestazione ordina
            ChooseFromMenu(window, "Cambia visualizzazione", "Singola", pump);
            check(App.Settings.ListView == "Single" && window.ColumnHeaderVisible, "Singola: elenco a colonne con le intestazioni");
            if (Named(window, "Colonna Da", ribbon: false) is { } from)
            {
                Click(window, from, pump);
                check(App.Settings.Sort == "Sender", $"intestazione Da: ordina per mittente ({App.Settings.Sort})");
                bool descending = App.Settings.SortDescending;
                if (Named(window, "Colonna Da", ribbon: false) is { } again) Click(window, again, pump);
                check(App.Settings.SortDescending != descending, "di nuovo Da: ordine invertito");
            }
            else check(false, "intestazione della colonna Da");
            if (Named(window, "Data") is { } date) Click(window, date, pump);
            check(App.Settings.Sort == "Date", "Disposizione: Data");

            // conversazioni: Cena di sabato con la risposta in Posta inviata
            if (Named(window, "Mostra come conversazioni") is { } conversations) Click(window, conversations, pump);
            var thread = window.EntriesForChecks.FirstOrDefault(e => e.IsThread);
            check(App.Settings.Conversations && thread is { Count: 2 }, $"conversazioni: una riga con 2 messaggi ({thread?.Count})");
            if (Named(window, "Espandi la conversazione", ribbon: false) is { } chevron)
            {
                Click(window, chevron, pump);
                var children = window.EntriesForChecks.Where(e => e.Depth == 1).ToList();
                check(children.Count == 2 && children.Any(c => c.Folder == "Posta inviata"), $"conversazione aperta: anche il messaggio di Posta inviata ({children.Count})");
            }
            else check(false, "freccia della conversazione");

            // Barra Da fare
            ChooseFromMenu(window, "Barra Da fare", "Attività", pump);
            check(App.Settings.ToDoBar && window.ToDoCountForChecks >= 1, $"Barra Da fare: messaggi da completare ({window.ToDoCountForChecks})");

            // Finestra promemoria e Chiudi tutti gli elementi
            if (Named(window, "Finestra promemoria") is { } reminders) Click(window, reminders, pump);
            check(window.OwnedWindows.OfType<RemindersWindow>().Any(), "Finestra promemoria: si apre");
            if (Named(window, "Chiudi tutti gli elementi") is { } closeAll) Click(window, closeAll, pump);
            check(window.OwnedWindows.Count == 0, "Chiudi tutti gli elementi: finestre chiuse");

            // Riduci spaziatura acceso e spento
            if (Named(window, "Riduci spaziatura") is { } spacing) Click(window, spacing, pump);
            check(App.Settings.CompactSpacing, "Riduci spaziatura: acceso");
            if (Named(window, "Riduci spaziatura ✓") is { } spacing2) Click(window, spacing2, pump);
            check(!App.Settings.CompactSpacing, "Riduci spaziatura: spento");

            // Ripristina visualizzazione corrente
            if (Named(window, "Ripristina visualizzazione corrente") is { } reset) Click(window, reset, pump);
            check(App.Settings is { ListView: "Compact", Conversations: false, Sort: "Date", SortDescending: true, PreviewLines: 1 } && !window.ColumnHeaderVisible,
                "Ripristina visualizzazione corrente");
            ChooseFromMenu(window, "Barra Da fare", "Disattivato", pump);
            check(!App.Settings.ToDoBar, "Barra Da fare: spenta");
            window.ShowTabForChecks("home");
            pump();
        }
    }
}
