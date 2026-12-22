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

        /// <summary>Un pulsante visibile con esattamente questo testo, in qualsiasi punto della finestra.</summary>
        public static Button? Exact(Window window, string text) => window.GetVisualDescendants().OfType<Button>()
            .FirstOrDefault(b => b.IsEffectivelyVisible && Plain(Label(b)) == text);

        /// <summary>L'etichetta senza i caratteri delle icone (area privata Unicode di Segoe Fluent/MDL2).</summary>
        private static string Plain(string label) => new string(label.Where(c => c < '\uE000' || c > '\uF8FF').ToArray()).Trim();

        /// <summary>La finestra del messaggio: nastro Messaggio, pulsanti accanto al mittente, Rispondi che apre la scrittura.</summary>
        private static void MessageWindowProbe(MainWindow window, Action<bool, string> check, Action pump)
        {
            var msg = window.OwnedWindows.OfType<MessageWindow>().FirstOrDefault();
            check(msg != null, "Apri in un'altra finestra: la finestra del messaggio");
            if (msg == null) return;
            for (int i = 0; i < 4; i++) pump();
            foreach (var name in new[] { "File", "Messaggio", "Ignora", "Posta indesiderata", "Elimina", "Archivia", "Rispondi", "Rispondi a tutti", "Inoltra",
                         "Azioni rapide", "Sposta", "Regole", "Categorizza", "Completa" })
                check(Exact(msg, name) != null, $"finestra del messaggio: pulsante {name}");
            check(Exact(msg, "Segna come da leggere") != null || Exact(msg, "Segna come letto") != null, "finestra del messaggio: Segna come da leggere");
            var respond = msg.Pane.RespondButtonsForChecks;
            check(respond != null && respond.GetVisualDescendants().OfType<Button>().Count() == 4, "accanto al mittente: Rispondi, Rispondi a tutti, Inoltra e ⋯");
            check(window.ReadingForChecks.RespondButtonsForChecks is { IsEffectivelyVisible: true }, "riquadro di lettura: i pulsanti di risposta accanto al mittente");

            // il nastro sta nella finestra
            var tags = Exact(msg, "Completa");
            check(tags != null && tags.TranslatePoint(new Point(tags.Bounds.Width, 0), msg)!.Value.X <= msg.Bounds.Width, "nastro Messaggio: tutto dentro la finestra");

            // Rispondi accanto al mittente: la risposta in una finestra a parte
            int before = window.OwnedWindows.OfType<ComposeWindow>().Count();
            if (respond?.GetVisualDescendants().OfType<Button>().FirstOrDefault() is { } reply) Click(msg, reply, pump);
            for (int i = 0; i < 10 && window.OwnedWindows.OfType<ComposeWindow>().Count() == before; i++) pump();
            var compose = window.OwnedWindows.OfType<ComposeWindow>().FirstOrDefault();
            check(compose != null && compose.Composer.Draft.Subject.StartsWith("R", StringComparison.Ordinal), $"Rispondi dalla finestra del messaggio: finestra di risposta ({compose?.Composer.Draft.Subject})");
            compose?.Close();
            pump();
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
            // a 1280 pixel il nastro sta tutto nella finestra, con un livello più compatto
            var closeAllButton = Named(window, "Chiudi tutti gli elementi");
            double right = closeAllButton?.TranslatePoint(new Point(closeAllButton.Bounds.Width, 0), window)?.X ?? double.MaxValue;
            check(right < window.Bounds.Width - 20, $"Visualizza a 1280: tutto il nastro si vede (livello {window.ViewLevelForChecks}, fine a {right:0})");
            check(Named(window, "Comprimi il nastro") != null, "Visualizza: freccia per comprimere il nastro");
            check(Named(window, "Impostazioni conversazioni") is { IsEnabled: false }, "Impostazioni conversazioni: spento senza conversazioni");
            foreach (var name in new[] { "Cambia visualizzazione", "Anteprima messaggio", "Disposizione", "Espandi/comprimi",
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
                         "Aggiungi colonne", "Riduci spaziatura", "Finestra promemoria", "Apri in un'altra finestra", "Chiudi tutti gli elementi",
                         "Mostra Posta in arrivo evidenziata" })
                check(Named(window, name) != null, $"Visualizza: pulsante {name}");

            // finestra larga: pulsanti grandi e tutte le otto tessere della Disposizione
            double oldWidth = window.Width;
            window.Width = 2400;
            for (int i = 0; i < 6; i++) pump();
            check(window.ViewLevelForChecks == 0, $"Visualizza larga: livello 0 ({window.ViewLevelForChecks})");
            foreach (var name in new[] { "Data", "Da", "A", "Categorie", "Stato contrassegno", "Contrassegno: Data inizio", "Contrassegno: Data di scadenza", "Dimensioni" })
                check(Named(window, name) != null, $"Disposizione: tessera {name}");
            if (Named(window, "Contrassegno: Data di scadenza") is { } dueTile) Click(window, dueTile, pump);
            check(App.Settings.Sort == "FlagDue", $"Disposizione: Contrassegno: Data di scadenza ({App.Settings.Sort})");
            window.Width = oldWidth;
            for (int i = 0; i < 6; i++) pump();
            check(window.ViewLevelForChecks > 0, $"Visualizza di nuovo stretta: livello {window.ViewLevelForChecks}");

            // Apri in un'altra finestra: il messaggio scelto in una finestra sua
            window.SelectFirstForChecks();
            pump();
            if (Named(window, "Apri in un'altra finestra") is { IsEnabled: true } openWindow) Click(window, openWindow, pump);
            check(window.OwnedWindows.Count == 1, $"Apri in un'altra finestra: si apre ({window.OwnedWindows.Count})");
            MessageWindowProbe(window, check, pump);
            foreach (var w in window.OwnedWindows.ToList()) w.Close();
            pump();

            // Posta in arrivo evidenziata: schede Evidenziata e Altro, newsletter e notifiche in Altro
            int all = window.EntriesForChecks.Count;
            if (Named(window, "Mostra Posta in arrivo evidenziata") is { } focused) Click(window, focused, pump);
            int inFocused = window.EntriesForChecks.Count;
            check(App.Settings.FocusedInbox && Named(window, "Evidenziata", ribbon: false) != null && inFocused < all, $"Evidenziata: {inFocused} di {all}");
            if (Named(window, "Altro", ribbon: false) is { } otherTab) Click(window, otherTab, pump);
            int inOther = window.EntriesForChecks.Count;
            check(window.OtherTabForChecks && inOther + inFocused == all, $"Altro: {inOther} messaggi");
            if (Named(window, "Evidenziata", ribbon: false) is { } focusTab) Click(window, focusTab, pump);
            if (Named(window, "Mostra Posta in arrivo evidenziata ✓") is { } focusedOff) Click(window, focusedOff, pump);
            check(!App.Settings.FocusedInbox && window.EntriesForChecks.Count == all && Named(window, "Evidenziata", ribbon: false) == null, "Evidenziata: spenta, di nuovo tutti");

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
            ChooseFromMenu(window, "Disposizione", "Data", pump);
            check(App.Settings.Sort == "Date", $"Disposizione: Data ({App.Settings.Sort})");

            // conversazioni: Cena di sabato con la risposta in Posta inviata
            if (Named(window, "Mostra come conversazioni") is { } conversations) Click(window, conversations, pump);
            if (Named(window, "Impostazioni conversazioni") is { IsEnabled: true } convSettings)
            {
                Click(window, convSettings, pump);
                double width = MenuWidth(convSettings.Flyout);
                check(convSettings.Flyout is { IsOpen: true } && width > 60, $"Impostazioni conversazioni: menu aperto (largo {width:0})");
                convSettings.Flyout?.Hide();
                pump();
            }
            else check(false, "Impostazioni conversazioni: acceso con le conversazioni");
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
