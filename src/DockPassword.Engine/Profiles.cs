using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text.Json;

namespace DockPassword.Engine
{
    /// <summary>Un elenco di password con il suo nome e il suo file cifrato.</summary>
    public sealed record Profile(string Id, string Name, string FileName);

    /// <summary>
    /// I profili: elenchi separati della stessa persona, ognuno nel suo file cifrato (un <see cref="Vault"/>).
    /// L'elenco sta in profiles.json, in chiaro: contiene solo nomi e file, mai password.
    /// Il primo profilo usa password.dat, il file di quando i profili non c'erano.
    /// </summary>
    public sealed class Profiles
    {
        public const int MaxName = 40;
        private const string RemovedSuffix = ".eliminato";
        private const string FirstFile = "password.dat";

        private sealed record Content(int Version, List<Profile> Profiles);

        private readonly string _folder;
        private List<Profile> _all;

        /// <param name="foundName">Nome dei profili ritrovati su disco quando l'elenco manca o è rovinato.</param>
        public Profiles(string folder, string firstName, string foundName = "Profilo ritrovato")
        {
            _folder = folder;
            _all = Load() ?? Rebuild(firstName, foundName);
        }

        public IReadOnlyList<Profile> All => _all;

        private string ListPath => Path.Combine(_folder, "profiles.json");

        private List<Profile>? Load()
        {
            try
            {
                if (!File.Exists(ListPath)) return null;
                var content = JsonSerializer.Deserialize<Content>(File.ReadAllText(ListPath));
                var list = content?.Profiles?.Where(p => p is { Id: not null, Name: not null, FileName: not null }).ToList();
                return list is { Count: > 0 } ? list : null;
            }
            catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
            {
                // Elenco rovinato: si mette da parte (non si cancella) e si ricostruisce dai file (vedi Rebuild).
                try { File.Move(ListPath, $"{ListPath}.illeggibile-{DateTime.Now:yyyyMMdd-HHmmss}", overwrite: true); }
                catch (Exception moveError) when (moveError is IOException or UnauthorizedAccessException) { /* resta, si riscrive al prossimo salvataggio */ }
                return null;
            }
        }

        /// <summary>Senza elenco: il primo profilo, più un profilo per ogni file profilo-*.dat rimasto nella cartella.</summary>
        private List<Profile> Rebuild(string firstName, string foundName)
        {
            var list = new List<Profile> { new("personale", firstName, FirstFile) };
            try
            {
                if (!Directory.Exists(_folder)) return list;
                foreach (var path in Directory.GetFiles(_folder, "profilo-*.dat").OrderBy(p => p, StringComparer.Ordinal))
                {
                    var file = Path.GetFileName(path);
                    var id = file["profilo-".Length..^".dat".Length];
                    int n = list.Count;
                    list.Add(new Profile(id, n == 1 ? foundName : $"{foundName} {n}", file));
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { /* almeno il primo */ }
            return list;
        }

        private void Save()
        {
            Directory.CreateDirectory(_folder);
            var temp = ListPath + ".tmp";
            File.WriteAllText(temp, JsonSerializer.Serialize(new Content(1, _all)));
            File.Move(temp, ListPath, overwrite: true);
        }

        /// <summary>Il profilo con questo id, oppure il primo.</summary>
        public Profile Find(string? id) => _all.FirstOrDefault(p => p.Id == id) ?? _all[0];

        public string PathOf(Profile profile) => Path.Combine(_folder, profile.FileName);

        /// <summary>null se il nome va bene, altrimenti "empty", "long" o "taken" (chiavi dei testi: profile.name.*).</summary>
        public static string? Problem(string name, IEnumerable<Profile> others)
        {
            name = (name ?? "").Trim();
            if (name.Length == 0) return "empty";
            if (name.Length > MaxName) return "long";
            return others.Any(p => string.Equals(p.Name, name, StringComparison.CurrentCultureIgnoreCase)) ? "taken" : null;
        }

        public Profile Create(string name)
        {
            if (Problem(name, _all) is { } problem) throw new ArgumentException(problem, nameof(name));
            string id;
            do id = Convert.ToHexString(RandomNumberGenerator.GetBytes(4)).ToLowerInvariant();
            while (_all.Any(p => p.Id == id) || File.Exists(Path.Combine(_folder, $"profilo-{id}.dat")));
            var profile = new Profile(id, name.Trim(), $"profilo-{id}.dat");
            _all.Add(profile);
            Save();
            return profile;
        }

        public void Rename(Profile profile, string name)
        {
            int index = IndexOf(profile);
            if (Problem(name, _all.Where(p => p.Id != profile.Id)) is { } problem) throw new ArgumentException(problem, nameof(name));
            _all[index] = _all[index] with { Name = name.Trim() };
            Save();
        }

        /// <summary>
        /// Toglie il profilo e mette da parte i suoi file (si cancellano al prossimo avvio, con <see cref="PurgeRemoved"/>).
        /// Restituisce la posizione che aveva, per Annulla. L'ultimo profilo non si toglie.
        /// </summary>
        public int Remove(Profile profile)
        {
            if (_all.Count == 1) throw new InvalidOperationException("L'ultimo profilo non si elimina.");
            int index = IndexOf(profile);
            var gone = _all[index];
            // Prima l'elenco, poi i file: se ci si ferma a metà, un profilo elencato non perde mai i suoi file
            // (e PurgeRemoved rimette quelli messi da parte di un profilo ancora elencato).
            _all.RemoveAt(index);
            try { Save(); }
            catch
            {
                _all.Insert(index, gone);
                throw;
            }
            var moved = new List<string>();
            try
            {
                foreach (var path in FilesOf(gone))
                {
                    if (!File.Exists(path)) continue;
                    File.Move(path, path + RemovedSuffix, overwrite: true);
                    moved.Add(path);
                }
            }
            catch
            {
                foreach (var path in moved) TryMove(path + RemovedSuffix, path);
                _all.Insert(index, gone);
                try { Save(); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { /* PurgeRemoved non tocca i file di un profilo elencato */ }
                throw;
            }
            return index;
        }

        /// <summary>Annulla <see cref="Remove"/>: rimette i file e il profilo dov'era.</summary>
        public void Restore(Profile profile, int index)
        {
            // Prima i file, poi l'elenco: se l'elenco non si salva, i file tornano da parte e non resta nulla a metà.
            var moved = new List<string>();
            try
            {
                foreach (var path in FilesOf(profile))
                {
                    if (!File.Exists(path + RemovedSuffix)) continue;
                    File.Move(path + RemovedSuffix, path, overwrite: true);
                    moved.Add(path);
                }
                _all.Insert(Math.Clamp(index, 0, _all.Count), profile);
                try { Save(); }
                catch
                {
                    _all.RemoveAll(p => p.Id == profile.Id);
                    throw;
                }
            }
            catch
            {
                foreach (var path in moved) TryMove(path, path + RemovedSuffix);
                throw;
            }
        }

        /// <summary>
        /// Cancella i file dei profili eliminati in una sessione precedente. Solo file di profili (password.dat*,
        /// profilo-*); quelli di un profilo ancora elencato (interruzione a metà) si rimettono al loro posto.
        /// Non lancia eccezioni: all'avvio un errore qui non deve fermare l'app.
        /// </summary>
        public void PurgeRemoved()
        {
            try
            {
                if (!Directory.Exists(_folder)) return;
                var listed = _all.SelectMany(FilesOf).Select(Path.GetFileName).ToHashSet(StringComparer.OrdinalIgnoreCase);
                foreach (var path in Directory.GetFiles(_folder, "*" + RemovedSuffix))
                {
                    var original = path[..^RemovedSuffix.Length];
                    var name = Path.GetFileName(original);
                    if (listed.Contains(name))
                    {
                        if (!File.Exists(original)) TryMove(path, original);
                        continue;
                    }
                    if (!name.StartsWith("profilo-", StringComparison.OrdinalIgnoreCase) && !name.StartsWith(FirstFile, StringComparison.OrdinalIgnoreCase)) continue;
                    try { File.Delete(path); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { /* al prossimo avvio */ }
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { /* al prossimo avvio */ }
        }

        private static void TryMove(string from, string to)
        {
            try { File.Move(from, to, overwrite: true); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { /* resta dov'è: non si cancella */ }
        }

        private int IndexOf(Profile profile)
        {
            int index = _all.FindIndex(p => p.Id == profile.Id);
            return index >= 0 ? index : throw new ArgumentException("Profilo sconosciuto.", nameof(profile));
        }

        private IEnumerable<string> FilesOf(Profile profile)
        {
            var path = PathOf(profile);
            return new[] { path, path + ".bak" };
        }
    }
}
