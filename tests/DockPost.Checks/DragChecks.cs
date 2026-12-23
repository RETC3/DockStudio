using System;
using System.Linq;
using System.Threading;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Threading;
using DockPost.Engine;
using DockPost.Mail;
using DockPost.Views;

namespace DockPost.Checks
{
    /// <summary>Trascinare i messaggi sulle cartelle, con il mouse vero.</summary>
    internal static class DragChecks
    {
        public static void Windows(Action<bool, string> check, Action pump, Action<Window, string> save, string suffix)
        {
            var before = App.Settings.ExpandedFolders.ToList();
            App.Settings.ExpandedFolders.Clear();
            var session = App.CreateSession(new StartOptions(true, Automatic: false));
            var account = session.Accounts.Items[0];
            // un secondo account, con una cartella sua
            var other = new Account { Id = "altro", DisplayName = "Giulia", Email = "giulia@example.com", UserName = "giulia" };
            session.Accounts.Add(other);
            long foreign = session.Store.UpsertFolder(other.Id, "Progetti", "Progetti", FolderKind.Other, '/');
            var folders = session.Store.Folders(account.Id);
            var inbox = folders.First(f => f.Kind == FolderKind.Inbox);
            var archive = folders.First(f => f.Kind == FolderKind.Archive);
            var work = folders.Single(f => f.Path == "Lavoro");
            var clients = folders.Single(f => f.Path == "Lavoro/Clienti");
            var window = new MainWindow(session, new StartOptions(true, Automatic: false)) { Width = 1280, Height = 900 };
            window.Show();
            void Wait() { for (int i = 0; i < 6; i++) pump(); }
            window.OpenFolderForChecks(inbox);
            Wait();
            var list = window.MessagesForChecks;
            long[] All() => list.Items.OfType<MessageEntry>().Select(e => e.Row.Id).ToArray();
            int In(long folder) => session.Store.Messages(folder).Count;
            Point Message(long id)
            {
                int index = list.Items.ToList().FindIndex(e => e is MessageEntry m && m.Row.Id == id);
                list.ScrollIntoView(index);
                Wait();
                var item = list.ContainerFromIndex(index)!;
                return item.TranslatePoint(new Point(item.Bounds.Width / 2, 14), window)!.Value;
            }
            Point Folder(long id)
            {
                var item = window.FoldersForChecks.Items.OfType<ListBoxItem>().First(i => i.Tag?.ToString()?.Contains("folder:" + id + ",") == true);
                return item.TranslatePoint(new Point(item.Bounds.Width / 2, item.Bounds.Height / 2), window)!.Value;
            }
            void Click(long id, RawInputModifiers keys = RawInputModifiers.None)
            {
                var at = Message(id);
                window.MouseDown(at, MouseButton.Left, keys);
                window.MouseUp(at, MouseButton.Left, keys);
                Wait();
            }
            void Pick(long id, Point to)
            {
                var from = Message(id);
                window.MouseDown(from, MouseButton.Left);
                window.MouseMove(from + new Point(-10, 4), RawInputModifiers.LeftMouseButton);
                window.MouseMove(to, RawInputModifiers.LeftMouseButton);
                Wait();
            }
            void Drop(Point at) { window.MouseUp(at, MouseButton.Left); Wait(); }

            // un messaggio da leggere, non scelto: si sposta senza aprirlo
            var unread = session.Store.Messages(inbox.Id).Where(r => !r.Seen).Select(r => r.Id).ToHashSet();
            var all = All();
            long moving = all.First(unread.Contains);
            long reading = all.First(i => !unread.Contains(i));
            Click(reading);
            var subject = session.Store.Messages(inbox.Id).First(r => r.Id == moving).Subject;
            int had = In(archive.Id);
            Pick(moving, Folder(archive.Id));
            check(window.DraggingForChecks && window.DragTextForChecks!.EndsWith(T(suffix, "Archivio", "Archive")), $"sopra Archivio: dice dove finisce ({window.DragTextForChecks})");
            save(window, "trascina-" + suffix);
            Drop(Folder(archive.Id));
            var there = session.Store.Messages(archive.Id).FirstOrDefault(r => r.Subject == subject);
            check(In(archive.Id) == had + 1 && !All().Contains(moving), "lasciato: è in Archivio e non più in arrivo");
            check(there is { Seen: false }, "trascinato: resta da leggere");
            check(window.SelectedForChecks?.Id == reading, "il messaggio che si leggeva resta scelto");

            // dove non si può
            all = All();
            Pick(all[0], Folder(foreign));
            var refused = window.DragTextForChecks;
            Drop(Folder(foreign));
            check(In(foreign) == 0 && All().Contains(all[0]) && refused!.Contains("account"), $"cartella di un altro account: niente ({refused})");
            Pick(all[0], Folder(inbox.Id));
            Drop(Folder(inbox.Id));
            check(All().Contains(all[0]) && !window.DraggingForChecks, "stessa cartella: niente");
            Pick(all[0], Folder(archive.Id));
            window.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null);
            Wait();
            bool stopped = !window.DraggingForChecks;
            Drop(Folder(archive.Id));
            check(stopped && In(archive.Id) == had + 1, "Esc: annullato");

            // più messaggi insieme, dentro una cartella chiusa che si apre fermandosi sopra
            Click(all[0]);
            Click(all[2], RawInputModifiers.Shift);
            check(window.SelectedRows.Count == 3, $"tre messaggi scelti ({window.SelectedRows.Count})");
            had = In(clients.Id);
            Pick(all[1], Folder(work.Id));
            check(window.SelectedRows.Count == 3, "trascinarne uno: restano scelti tutti");
            // il ciclo degli eventi vero: senza, i timer non scattano
            using (var stop = new CancellationTokenSource(1300)) Dispatcher.UIThread.MainLoop(stop.Token);
            check(App.Settings.ExpandedFolders.Contains(FolderTree.Key(work)), "fermi su una cartella chiusa: si apre");
            Wait();
            window.MouseMove(Folder(clients.Id), RawInputModifiers.LeftMouseButton);
            Wait();
            save(window, "trascina-molti-" + suffix);
            Drop(Folder(clients.Id));
            check(In(clients.Id) == had + 3 && !All().Intersect(all.Take(3)).Any(), $"spostati tutti e tre ({window.StatusText})");
            check(window.SelectedRows.Count == 1, "poi il messaggio che segue");

            // il clic semplice su uno di più scelti lascia solo quello
            all = All();
            Click(all[0]);
            Click(all[1], RawInputModifiers.Shift);
            Click(all[1]);
            check(window.SelectedRows.Count == 1 && window.SelectedForChecks?.Id == all[1], "clic su uno dei messaggi scelti: resta solo quello");
            // doppio clic: si apre nella sua finestra, come prima
            int opened = 0;
            list.DoubleTapped += (_, _) => opened++;
            var twice = Message(all[1]);
            for (int i = 0; i < 2; i++) { window.MouseDown(twice, MouseButton.Left); window.MouseUp(twice, MouseButton.Left); }
            Wait();
            check(opened == 1, $"doppio clic: funziona ancora ({opened})");
            foreach (var w in window.OwnedWindows.ToList()) w.Close();

            window.Close();
            pump();
            session.Accounts.Remove(other.Id);
            App.Settings.ExpandedFolders.Clear();
            App.Settings.ExpandedFolders.AddRange(before);
            session.DisposeAsync().AsTask().Wait(3000);
        }

        private static string T(string suffix, string it, string en) => suffix.StartsWith("it") ? it : en;
    }
}
