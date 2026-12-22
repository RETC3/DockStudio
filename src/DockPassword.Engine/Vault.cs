using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text.Json;

namespace DockPassword.Engine
{
    /// <summary>Una riga della tabella.</summary>
    public sealed class VaultEntry
    {
        public string Title { get; set; } = "";
        public string User { get; set; } = "";
        public string Password { get; set; } = "";
        public string Notes { get; set; } = "";

        public bool IsEmpty => Title.Length + User.Length + Password.Length + Notes.Length == 0;
    }

    /// <summary>La colonna con cui si ordina la tabella. La password no: è nascosta.</summary>
    public enum SortBy
    {
        Title,
        User,
        Notes,
    }

    public enum VaultState
    {
        /// <summary>Letto, oppure nuovo e vuoto.</summary>
        Ready,

        /// <summary>L'archivio era rovinato: si è ripartiti dalla copia del salvataggio precedente.</summary>
        Recovered,

        /// <summary>Né l'archivio né la copia si leggono: non si salva nulla finché l'utente non decide.</summary>
        Unreadable,
    }

    /// <summary>
    /// L'archivio delle password: un solo file cifrato, più la copia del salvataggio precedente (.bak).
    /// </summary>
    public sealed class Vault
    {
        private sealed record Content(int Version, List<VaultEntry> Entries);

        private readonly IProtector _protector;
        private List<VaultEntry> _entries = new();

        public Vault(string path, IProtector protector)
        {
            FilePath = path;
            _protector = protector;
            Load();
        }

        public string FilePath { get; }
        public string BackupPath => FilePath + ".bak";
        public VaultState State { get; private set; }
        public IReadOnlyList<VaultEntry> Entries => _entries;

        private void Load()
        {
            bool main = File.Exists(FilePath), backup = File.Exists(BackupPath);
            if (!main && !backup) return;
            try
            {
                if (main && TryRead(FilePath)) return;
                State = backup && TryRead(BackupPath) ? VaultState.Recovered : VaultState.Unreadable;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Il file c'è ma un altro programma lo tiene occupato: non è rovinato, quindi niente copia vecchia.
                State = VaultState.Unreadable;
            }
        }

        private bool TryRead(string path)
        {
            var data = File.ReadAllBytes(path);
            try
            {
                var plain = _protector.Unprotect(data);
                try
                {
                    var content = JsonSerializer.Deserialize<Content>(plain);
                    if (content?.Entries == null) return false;
                    _entries = content.Entries;
                    return true;
                }
                finally { CryptographicOperations.ZeroMemory(plain); }
            }
            catch (Exception ex) when (ex is CryptographicException or JsonException)
            {
                return false;
            }
        }

        public void Add(VaultEntry entry) => _entries.Add(entry);

        public void Insert(int index, VaultEntry entry) => _entries.Insert(Math.Clamp(index, 0, _entries.Count), entry);

        /// <summary>Toglie tutte le voci e le restituisce, nell'ordine, per poter annullare con <see cref="Restore"/>.</summary>
        public List<VaultEntry> Clear()
        {
            var removed = _entries;
            _entries = new List<VaultEntry>();
            return removed;
        }

        /// <summary>Annulla <see cref="Clear"/>: rimette le voci prima di quelle aggiunte nel frattempo.</summary>
        public void Restore(List<VaultEntry> entries) => _entries.InsertRange(0, entries);

        /// <summary>Toglie la voce e restituisce la posizione che aveva, per poter annullare (-1 se non c'era).</summary>
        public int Remove(VaultEntry entry)
        {
            int index = _entries.IndexOf(entry);
            if (index >= 0) _entries.RemoveAt(index);
            return index;
        }

        /// <summary>
        /// Salva tutto: prima un file nuovo completo, poi lo scambio con quello vecchio, che resta come copia.
        /// Un'interruzione a metà non rovina l'archivio. Lancia un'eccezione se non riesce.
        /// </summary>
        public void Save()
        {
            if (State == VaultState.Unreadable) throw new InvalidOperationException("Archivio illeggibile: non si sovrascrive.");
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
            var plain = JsonSerializer.SerializeToUtf8Bytes(new Content(1, _entries.Where(e => !e.IsEmpty).ToList()));
            byte[] data;
            try { data = _protector.Protect(plain); }
            finally { CryptographicOperations.ZeroMemory(plain); }

            var temp = FilePath + ".tmp";
            using (var file = new FileStream(temp, FileMode.Create, FileAccess.Write))
            {
                file.Write(data);
                file.Flush(flushToDisk: true);
            }
            // Dopo un recupero il file principale è quello rovinato: non deve prendere il posto della copia buona.
            if (File.Exists(FilePath) && State != VaultState.Recovered) File.Replace(temp, FilePath, BackupPath);
            else File.Move(temp, FilePath, overwrite: true);
            State = VaultState.Ready;
        }

        /// <summary>Mette da parte i file illeggibili, senza cancellarli, e riparte da un archivio vuoto.</summary>
        public void StartOver()
        {
            var suffix = DateTime.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);
            foreach (var path in new[] { FilePath, BackupPath })
                if (File.Exists(path)) File.Move(path, $"{path}.illeggibile-{suffix}");
            _entries = new List<VaultEntry>();
            State = VaultState.Ready;
        }

        /// <summary>
        /// Voci che contengono tutte le parole cercate in titolo, utente o note, senza badare a maiuscole e
        /// accenti, in ordine di titolo. La password non si cerca.
        /// </summary>
        public List<VaultEntry> Search(string? query, SortBy by = SortBy.Title, bool descending = false)
        {
            var words = (query ?? "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            Func<VaultEntry, string> key = by switch
            {
                SortBy.User => e => e.User,
                SortBy.Notes => e => e.Notes,
                _ => e => e.Title,
            };
            var text = StringComparer.CurrentCultureIgnoreCase;
            var found = _entries.Where(e => words.All(w => Has(e.Title, w) || Has(e.User, w) || Has(e.Notes, w)));
            // Le celle vuote restano in fondo in tutti e due i versi; a parità si va per titolo e utente.
            var sorted = found.OrderBy(e => key(e).Length == 0);
            sorted = descending ? sorted.ThenByDescending(key, text) : sorted.ThenBy(key, text);
            return sorted.ThenBy(e => e.Title, text).ThenBy(e => e.User, text).ToList();
        }

        private static bool Has(string text, string word) => CultureInfo.CurrentCulture.CompareInfo
            .IndexOf(text, word, CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace) >= 0;

        /// <summary>Aggiunge le voci che non ci sono già (stesso titolo, utente e password). Restituisce quante.</summary>
        public int Merge(IEnumerable<VaultEntry> entries)
        {
            var known = _entries.Select(Key).ToHashSet();
            int added = 0;
            foreach (var entry in entries)
            {
                if (entry.IsEmpty || !known.Add(Key(entry))) continue;
                _entries.Add(entry);
                added++;
            }
            return added;
        }

        private static (string, string, string) Key(VaultEntry e) => (e.Title, e.User, e.Password);
    }
}
