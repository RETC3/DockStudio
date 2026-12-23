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
    /// <summary>Scegliere più messaggi con Maiusc e Ctrl, con clic veri, e agire su tutti insieme.</summary>
    internal static class SelectionChecks
    {
        public static void Windows(Action<bool, string> check, Action pump, Action<Window, string> save, string suffix)
        {
            var session = App.CreateSession(new StartOptions(true, Automatic: false));
            var account = session.Accounts.Items[0];
            var inbox = session.Store.Folders(account.Id).First(f => f.Kind == FolderKind.Inbox);
            var trash = session.Store.Folders(account.Id).First(f => f.Kind == FolderKind.Trash);
            var window = new MainWindow(session, new StartOptions(true, Automatic: false)) { Width = 1280, Height = 900 };
            window.Show();
            void Wait() { for (int i = 0; i < 6; i++) pump(); }
            window.OpenFolderForChecks(inbox);
            Wait();
            var list = window.MessagesForChecks;
            long[] Ids() => window.SelectedRows.Select(r => r.Id).ToArray();
            long[] All() => list.Items.OfType<MessageEntry>().Select(e => e.Row.Id).ToArray();
            void Click(long id, RawInputModifiers keys = RawInputModifiers.None, MouseButton button = MouseButton.Left)
            {
                int index = list.Items.ToList().FindIndex(e => e is MessageEntry m && m.Row.Id == id);
                list.ScrollIntoView(index);
                Wait();
                var item = list.ContainerFromIndex(index)!;
                var at = item.TranslatePoint(new Point(item.Bounds.Width / 2, 14), window)!.Value;
                window.MouseDown(at, button, keys);
                window.MouseUp(at, button, keys);
                Wait();
            }

            var all = All();
            check(all.Length >= 6, $"messaggi nell'elenco ({all.Length})");
            var unread = session.Store.Messages(inbox.Id).Where(r => !r.Seen).Select(r => r.Id).ToHashSet();
            // il primo clic su uno da leggere lo segna letto e ricarica l'elenco: il punto di partenza deve restare
            long first = all.Take(3).FirstOrDefault(unread.Contains, all[0]);
            int from = Array.IndexOf(all, first);
            Click(first);
            check(Ids().SequenceEqual(new[] { first }), "un clic: un messaggio");
            Click(all[from + 3], RawInputModifiers.Shift);
            check(Ids().SequenceEqual(all.Skip(from).Take(4)), $"Maiusc+clic: tutti dal primo al secondo ({Ids().Length})");
            check(list.Selection.SelectedItems.All(e => e is MessageEntry), "le intestazioni dei gruppi restano fuori");
            save(window, "selezione-piu-messaggi-" + suffix);
            Click(all[from + 2], RawInputModifiers.Shift);
            check(Ids().SequenceEqual(all.Skip(from).Take(3)), "di nuovo Maiusc+clic: riparte dal primo");
            Click(all[from + 1], RawInputModifiers.Control);
            check(Ids().SequenceEqual(new[] { all[from], all[from + 2] }), "Ctrl+clic: ne toglie uno");
            window.RefreshAll();
            Wait();
            check(Ids().SequenceEqual(new[] { all[from], all[from + 2] }), "elenco ricaricato: la scelta resta");
            Click(all[from + 2], button: MouseButton.Right);
            check(Ids().Length == 2, "clic destro su un messaggio scelto: restano tutti");
            list.ContextMenu!.Close();
            Wait();

            window.ToggleReadForChecks().Wait(3000);
            Wait();
            check(window.SelectedRows.Count == 2 && window.SelectedRows.Select(r => r.Seen).Distinct().Count() == 1, "Letto/Da leggere: uguale per tutti");

            window.DeleteSelectedForChecks().Wait(3000);
            Wait();
            var left = All();
            check(left.Length == all.Length - 2 && !left.Contains(all[from]) && !left.Contains(all[from + 2]), "Elimina: spariti tutti e due");
            check(session.Store.Messages(trash.Id).Count >= 2, "Elimina: sono nel Cestino");
            check(window.SelectedRows.Count == 1 && window.StatusText.Contains('2'), $"dopo Elimina: il messaggio che segue ({window.StatusText})");

            Click(left[0]);
            list.Focus();
            Click(left[2], RawInputModifiers.Shift);
            Click(left[1]);
            check(Ids().SequenceEqual(new[] { left[1] }) && window.SelectedForChecks?.Id == left[1], "clic normale: di nuovo uno solo, e si legge");
            window.KeyPress(Key.A, RawInputModifiers.Control, PhysicalKey.A, null);
            Wait();
            check(Ids().Length == left.Length, $"Ctrl+A: tutti ({Ids().Length} di {left.Length})");
            window.Close();
            pump();
            session.DisposeAsync().AsTask().Wait(3000);
        }
    }
}
