using System;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.VisualTree;
using DockPost.Engine;
using DockPost.Views;

namespace DockPost.Checks
{
    /// <summary>I destinatari come blocchetti nella scrittura: si scelgono, si trascinano tra A, Cc e Ccn, si modificano.</summary>
    internal static class RecipientFieldChecks
    {
        public static void Run(Action<bool, string> check)
        {
            string Read(string text) => string.Join(" | ", Recipient.Read(text).Select(r => r.Person?.Display ?? "?" + r.Piece));
            check(Read("anna@example.com <anna@example.com>, Ufficio <ufficio@example.com>") == "anna@example.com | Ufficio <ufficio@example.com>", "nome uguale all'indirizzo: si legge una volta sola");
            check(Read("Rossi, Mario <mario@example.com>; Anna <anna@example.com>") == "Rossi, Mario <mario@example.com> | Anna <anna@example.com>", $"nome con la virgola: un destinatario solo ({Read("Rossi, Mario <mario@example.com>")})");
            check(Read("anna@example.com, mar") == "anna@example.com | ?mar" && Read("mar; Anna <anna@example.com>") == "?mar | Anna <anna@example.com>", "quello che non è un indirizzo resta com'è");
            foreach (var name in new[] { "Rossi, Mario", "Mario \"Mimmo\" Rossi", "anna@example.com (casa)", "Nicolò D'Angelo", "Vendite: Italia" })
            {
                var person = new Recipient(name, "prova@example.com");
                var parsed = Composer.ParseAddresses(person.Text + ", altro@example.com");
                check(parsed.Count == 2 && parsed[0].Address == "prova@example.com" && parsed[0].Name == name.Replace('"', '\''), $"nome scritto e riletto: {name} ({parsed[0].Name})");
            }
        }

        public static void Windows(Action<bool, string> check, Action pump, Action<Window, string> save, string suffix)
        {
            var session = App.CreateSession(new StartOptions(true, Automatic: false));
            InlineComposer composer = null!;
            RecipientField to = null!, cc = null!, bcc = null!;
            Window window = null!;
            void Wait() { for (int i = 0; i < 6; i++) pump(); }
            void Open(Draft draft)
            {
                window?.Close();
                draft.AccountId = session.Accounts.Items[0].Id;
                composer = new InlineComposer(session, draft);
                window = new Window { Width = 1100, Height = 640, Content = composer, Classes = { "dock" } };
                window.Show();
                Wait();
                (to, cc, bcc) = (composer.RecipientFieldsForChecks[0], composer.RecipientFieldsForChecks[1], composer.RecipientFieldsForChecks[2]);
            }
            string In(RecipientField f) => string.Join(",", f.People.Select(p => p.Address.Split('@')[0]));
            Point At(RecipientField f, string who)
            {
                var chip = f.Chips.First(c => c.Person.Address.StartsWith(who + "@", StringComparison.Ordinal));
                return chip.TranslatePoint(new Point(chip.Bounds.Width / 2, chip.Bounds.Height / 2), window)!.Value;
            }
            Point Middle(Control f) => f.TranslatePoint(new Point(f.Bounds.Width - 30, f.Bounds.Height / 2), window)!.Value;
            void Click(Point at, RawInputModifiers keys = RawInputModifiers.None)
            {
                window.MouseDown(at, MouseButton.Left, keys);
                window.MouseUp(at, MouseButton.Left, keys);
                Wait();
            }
            void Pick(Point from, Func<Point> target)
            {
                window.MouseDown(from, MouseButton.Left);
                window.MouseMove(from + new Point(8, 8), RawInputModifiers.LeftMouseButton);
                Wait();
                window.MouseMove(target(), RawInputModifiers.LeftMouseButton);
                Wait();
            }
            void Drop(Point at) { window.MouseUp(at, MouseButton.Left); Wait(); }
            void Key(PhysicalKey key, RawInputModifiers keys = RawInputModifiers.None) { window.KeyPressQwerty(key, keys); window.KeyReleaseQwerty(key, keys); Wait(); }
            Draft Reply() => new()
            {
                Subject = "Re: Ordine di prova", IsResponse = true, To = "anna@example.com <anna@example.com>",
                Cc = "Produzione <produzione@example.com>, Magazzino Nord <magazzino@example.com>, Rossi, Mario <mario@example.com>",
            };

            Open(Reply());
            check(In(to) == "anna" && In(cc) == "produzione,magazzino,mario" && !composer.HasWork, $"risposta: ogni indirizzo è un blocchetto ({In(to)} / {In(cc)})");
            check(cc.Box.Text is null or "" && cc.Bounds.Height < 36, $"tre indirizzi su una riga ({cc.Bounds.Height:0})");
            Click(At(cc, "magazzino"));
            check(cc.Selected.Count == 1, "clic: il blocchetto è scelto intero");
            check(cc.BorderBrush is Avalonia.Media.ISolidColorBrush { Color: var line } && line == AppInfo.Accent && to.BorderBrush is Avalonia.Media.ISolidColorBrush { Color: var other } && other != AppInfo.Accent, "si vede in quale campo si scrive");
            save(window, "destinatari-blocchetti-" + suffix);

            Pick(At(cc, "magazzino"), () => Middle(to));
            check(bcc.IsEffectivelyVisible, "trascinando si vede anche il Ccn");
            save(window, "destinatari-trascina-" + suffix);
            Drop(Middle(to));
            check(In(to) == "anna,magazzino" && In(cc) == "produzione,mario" && !bcc.IsEffectivelyVisible, $"trascinato da Cc ad A ({In(to)} / {In(cc)})");
            check(composer.HasWork, "lo spostamento è una modifica da salvare");
            composer.CollectForChecks();
            check(composer.Draft.To == "anna@example.com, Magazzino Nord <magazzino@example.com>" && Composer.ParseAddresses(composer.Draft.Cc).Select(a => a.Name).SequenceEqual(new[] { "Produzione", "Rossi, Mario" }), $"si spedisce ai destinatari giusti ({composer.Draft.To} / {composer.Draft.Cc})");

            // più blocchetti insieme, sul pulsante del campo
            Click(At(cc, "produzione"));
            Click(At(cc, "mario"), RawInputModifiers.Control);
            check(cc.Selected.Count == 2, "Ctrl+clic ne sceglie un altro");
            Pick(At(cc, "mario"), () => to.TranslatePoint(new Point(-40, 12), window)!.Value);
            Drop(to.TranslatePoint(new Point(-40, 12), window)!.Value);
            check(In(to) == "anna,magazzino,produzione,mario" && In(cc) == "", $"due insieme, lasciati sul pulsante A ({In(to)})");
            Pick(At(to, "anna"), () => Middle(bcc));
            Drop(Middle(bcc));
            check(In(bcc) == "anna" && bcc.IsEffectivelyVisible, "in Ccn: la riga resta aperta");

            Pick(At(to, "mario"), () => Middle(cc));
            Key(PhysicalKey.Escape);
            Drop(Middle(cc));
            check(In(cc) == "" && In(to).EndsWith("mario"), "Esc mentre si trascina: non si sposta niente");
            Pick(At(to, "mario"), () => new Point(500, 560));
            Drop(new Point(500, 560));
            check(In(to).EndsWith("mario"), "lasciato fuori dai campi: resta dov'era");

            // tastiera
            Click(At(to, "magazzino"));
            Key(PhysicalKey.Delete);
            check(In(to) == "produzione,mario", "Canc toglie il blocchetto scelto");
            Key(PhysicalKey.Backspace);
            check(In(to) == "produzione,mario" && to.Selected.Count == 1, "Backspace a casella vuota: prima sceglie l'ultimo");
            Key(PhysicalKey.Backspace);
            check(In(to) == "produzione", "e poi lo toglie");
            window.KeyTextInput("lucia@example.com;");
            Wait();
            check(In(to) == "produzione,lucia" && to.Box.Text is null or "", $"scrivendo il punto e virgola diventa un blocchetto ({In(to)}, \"{to.Box.Text}\")");
            window.KeyTextInput("paolo@example.com");
            Wait();
            check(composer.ToText.EndsWith("lucia@example.com, paolo@example.com", StringComparison.Ordinal), "anche quello ancora da finire viene spedito");
            Key(PhysicalKey.Enter);
            check(In(to) == "produzione,lucia,paolo", "Invio lo chiude");
            window.KeyTextInput("non un indirizzo,");
            Wait();
            check(to.Box.Text!.StartsWith("non un indirizzo") && In(to) == "produzione,lucia,paolo", "quello che non è un indirizzo resta testo");
            to.Box.Text = "";
            Wait();

            // modifica con doppio clic
            var paolo = At(to, "paolo");
            window.MouseDown(paolo, MouseButton.Left); window.MouseUp(paolo, MouseButton.Left);
            window.MouseDown(paolo, MouseButton.Left); window.MouseUp(paolo, MouseButton.Left);
            Wait();
            check(to.Box.Text == "paolo@example.com" && In(to) == "produzione,lucia" && to.Box.IsFocused, $"doppio clic: si modifica ({to.Box.Text})");
            composer.EditorForChecks.Focus();
            Wait();
            check(In(to) == "produzione,lucia,paolo", "uscendo dal campo torna un blocchetto");

            to.Box.Focus();
            to.Paste("uno@example.com\r\nDue <due@example.com>\r\nLUCIA@example.com\r\n");
            Wait();
            check(In(to) == "produzione,lucia,paolo,uno,due", $"incollata una colonna: blocchetti, senza doppioni ({In(to)})");

            // menu del tasto destro
            var menu = (MainWindow.FilledMenuFlyout)to.Chips[0].ContextFlyout!;
            menu.ShowAt(to.Chips[0]);
            Wait();
            var items = menu.Items.OfType<MenuItem>().ToList();
            check(items.Count == 5 && Equals(items[0].Header, string.Format(Text.T("recipient.moveTo"), "Cc")), $"tasto destro: Sposta in Cc e in Ccn, Modifica, Copia, Rimuovi ({items.Count})");
            items[0].RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(MenuItem.ClickEvent));
            menu.Hide();
            Wait();
            check(In(cc) == "produzione", "Sposta in Cc dal menu");

            // tanti destinatari: più righe, poi si scorre
            Open(new Draft { Subject = "Prova", To = string.Join(", ", Enumerable.Range(1, 40).Select(i => $"Persona Prova {i} <persona{i}@example.com>")) });
            check(to.Chips.Count == 40 && to.Bounds.Height is > 60 and < 135, $"40 destinatari: il campo si ferma a qualche riga ({to.Bounds.Height:0})");
            save(window, "destinatari-tanti-" + suffix);
            window.Close();
        }
    }
}
