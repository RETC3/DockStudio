using System;
using System.Collections.Generic;
using System.Linq;
using DockPost.Engine;

namespace DockPost.Mail
{
    /// <summary>Una riga dell'albero delle cartelle di un account.</summary>
    /// <param name="HasChildren">Ha sottocartelle: si mostra la freccetta.</param>
    /// <param name="HiddenUnread">Messaggi da leggere nelle sottocartelle quando è chiusa.</param>
    internal sealed record FolderRow(FolderInfo Folder, int Depth, bool HasChildren, bool Expanded, int HiddenUnread);

    /// <summary>
    /// Le cartelle di un account come albero, con le sottocartelle sotto la loro cartella: si vedono solo quelle
    /// dentro cartelle aperte.
    /// </summary>
    internal static class FolderTree
    {
        /// <summary>Come si ricorda una cartella aperta: account e percorso (l'identificativo nell'archivio può cambiare).</summary>
        internal static string Key(FolderInfo f) => f.AccountId + "|" + f.Path;

        internal static IReadOnlyList<FolderRow> Rows(IReadOnlyList<FolderInfo> folders, ICollection<string> expanded)
        {
            var parents = Parents(folders);
            var children = folders.Where(f => parents.ContainsKey(f.Id)).ToLookup(f => parents[f.Id].Id);
            var rows = new List<FolderRow>();

            int Unread(FolderInfo f) => children[f.Id].Sum(c => c.Unread + Unread(c));

            void Add(FolderInfo f, int depth)
            {
                bool any = children[f.Id].Any();
                bool open = any && expanded.Contains(Key(f));
                rows.Add(new FolderRow(f, depth, any, open, any && !open ? Unread(f) : 0));
                if (!open) return;
                foreach (var c in children[f.Id]) Add(c, depth + 1);
            }

            foreach (var f in folders.Where(f => !parents.ContainsKey(f.Id))) Add(f, 0);
            return rows;
        }

        /// <summary>True se <paramref name="folder"/> sta dentro <paramref name="ancestor"/>, a qualsiasi livello.</summary>
        internal static bool IsInside(IReadOnlyList<FolderInfo> folders, long folder, long ancestor)
        {
            var parents = Parents(folders);
            while (parents.TryGetValue(folder, out var parent))
            {
                if (parent.Id == ancestor) return true;
                folder = parent.Id;
            }
            return false;
        }

        private static Dictionary<long, FolderInfo> Parents(IReadOnlyList<FolderInfo> folders)
        {
            var byPath = new Dictionary<string, FolderInfo>(StringComparer.Ordinal);
            foreach (var f in folders) byPath[f.Path] = f;

            // Alcuni server mettono tutto sotto INBOX (INBOX.Sent, INBOX.Lavoro): lì la Posta in arrivo è solo un
            // prefisso, e chiuderla non deve nascondere la Posta inviata.
            var inbox = folders.FirstOrDefault(f => f.Kind == FolderKind.Inbox);
            bool prefix = inbox != null && inbox.Separator != '\0' && folders.Any(f =>
                f.Kind is FolderKind.Sent or FolderKind.Drafts or FolderKind.Trash
                && f.Path.StartsWith(inbox.Path + inbox.Separator, StringComparison.OrdinalIgnoreCase));

            var parents = new Dictionary<long, FolderInfo>();
            foreach (var f in folders)
            {
                if (f.Separator == '\0') continue;
                // la cartella più vicina che c'è davvero: [Gmail], per esempio, non è una cartella
                for (int i = f.Path.LastIndexOf(f.Separator); i > 0; i = f.Path.LastIndexOf(f.Separator, i - 1))
                {
                    var path = f.Path[..i];
                    if (!byPath.TryGetValue(path, out var parent) && inbox != null && path.Equals(inbox.Path, StringComparison.OrdinalIgnoreCase)) parent = inbox;
                    if (parent == null) continue;
                    if (!(prefix && parent == inbox)) parents[f.Id] = parent;
                    break;
                }
            }
            return parents;
        }
    }
}
