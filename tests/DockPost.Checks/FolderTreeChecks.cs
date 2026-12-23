using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.VisualTree;
using DockPost.Engine;
using DockPost.Mail;
using DockPost.Views;

namespace DockPost.Checks
{
    /// <summary>Le sottocartelle si aprono e si chiudono con la freccetta.</summary>
    internal static class FolderTreeChecks
    {
        private static FolderInfo F(long id, string path, FolderKind kind = FolderKind.Other, int unread = 0, char separator = '/') =>
            new(id, "a", path, path.Split(separator)[^1], kind, unread, unread, 1, 1, separator);

        public static void Windows(Action<bool, string> check, Action pump, Action<Window, string> save, string suffix)
        {
            // ordine dell'archivio: tipo, poi percorso ("DUBAI 2" viene prima di "DUBAI/CITY")
            var list = new[]
            {
                F(1, "INBOX", FolderKind.Inbox), F(2, "Sent", FolderKind.Sent), F(3, "DUBAI"), F(4, "DUBAI 2"),
                F(5, "DUBAI/CITY"), F(6, "DUBAI/CITY/Ordine", unread: 3), F(7, "INBOX/Fatture"),
            };
            string Ids(IEnumerable<FolderInfo> all, params string[] open) => string.Join(" ", FolderTree.Rows(all.ToList(), open).Select(r => r.Folder.Id + ":" + r.Depth));
            check(Ids(list) == "1:0 2:0 3:0 4:0", "cartelle: all'inizio le sottocartelle sono chiuse");
            check(Ids(list, "a|DUBAI") == "1:0 2:0 3:0 5:1 4:0", "cartelle: le sottocartelle stanno sotto la loro cartella");
            check(Ids(list, "a|DUBAI/CITY") == "1:0 2:0 3:0 4:0", "cartelle: dentro una cartella chiusa non si vede niente");
            check(FolderTree.Rows(list, Array.Empty<string>()).Single(r => r.Folder.Id == 3) is { HasChildren: true, HiddenUnread: 3 }, "cartelle: chiusa, sa dei messaggi da leggere dentro");
            var dots = new[] { F(1, "INBOX", FolderKind.Inbox, 0, '.'), F(2, "INBOX.Sent", FolderKind.Sent, 0, '.'), F(3, "INBOX.Lavoro", separator: '.'), F(4, "INBOX.Lavoro.Clienti", separator: '.') };
            check(Ids(dots) == "1:0 2:0 3:0", "server con tutto sotto INBOX: la Posta inviata resta in vista");
            check(Ids(new[] { F(1, "INBOX", FolderKind.Inbox), F(2, "[Gmail]/Sent", FolderKind.Sent) }) == "1:0 2:0", "Gmail: le cartelle di [Gmail] restano in vista");

            var before = App.Settings.ExpandedFolders.ToList();
            App.Settings.ExpandedFolders.Clear();
            var session = App.CreateSession(new StartOptions(true, Automatic: false));
            var account = session.Accounts.Items[0];
            for (int i = 1; i <= 30; i++) session.Store.UpsertFolder(account.Id, "Lavoro/Ordine " + i.ToString("00"), "Ordine " + i, FolderKind.Other, '/');
            var folders = session.Store.Folders(account.Id);
            var work = folders.Single(f => f.Path == "Lavoro");
            var clients = folders.Single(f => f.Path == "Lavoro/Clienti");
            var window = new MainWindow(session, new StartOptions(true, Automatic: false)) { Width = 1200, Height = 760 };
            window.Show();
            pump();

            ListBoxItem? Item(FolderInfo f) => window.FoldersForChecks.Items.OfType<ListBoxItem>().FirstOrDefault(i => i.Tag?.ToString()?.Contains("folder:" + f.Id + ",") == true);
            void ClickArrow()
            {
                var arrow = Item(work)!.GetVisualDescendants().OfType<Button>().Single();
                var at = arrow.TranslatePoint(new Point(arrow.Bounds.Width / 2, arrow.Bounds.Height / 2), window)!.Value;
                window.MouseDown(at, MouseButton.Left);
                window.MouseUp(at, MouseButton.Left);
                pump();
            }

            check(Item(work) != null && Item(clients) == null, "riquadro: Lavoro chiusa, Clienti non si vede");
            save(window, "cartelle-chiuse" + suffix);
            var source = window.SourceForChecks;
            ClickArrow();
            check(Item(clients) != null && window.SourceForChecks == source, "riquadro: la freccetta apre senza cambiare cartella");
            check(App.Settings.ExpandedFolders.Contains(FolderTree.Key(work)), "riquadro: la cartella aperta si ricorda");
            save(window, "cartelle-aperte" + suffix);

            var scroll = window.FoldersForChecks.Scroll!;
            scroll.Offset = new Vector(0, 200);
            pump();
            window.RebuildFoldersForChecks();
            pump();
            check(Math.Abs(scroll.Offset.Y - 200) < 1, $"riquadro: l'elenco resta dov'era ({scroll.Offset.Y:0})");

            window.OpenFolderForChecks(clients);
            window.RebuildFoldersForChecks();
            scroll.Offset = default;
            pump();
            ClickArrow();
            check(Item(clients) == null && window.SourceForChecks == "folder:" + work.Id, "riquadro: chiudendo si passa alla cartella chiusa");
            Item(work)!.Focus();
            window.KeyPress(Key.Right, RawInputModifiers.None, PhysicalKey.ArrowRight, null);
            pump();
            check(Item(clients) != null, "riquadro: freccia destra apre");
            window.KeyPress(Key.Left, RawInputModifiers.None, PhysicalKey.ArrowLeft, null);
            pump();
            check(Item(clients) == null, "riquadro: freccia sinistra chiude");
            window.Close();
            App.Settings.ExpandedFolders.Clear();
            App.Settings.ExpandedFolders.AddRange(before);
        }
    }
}
