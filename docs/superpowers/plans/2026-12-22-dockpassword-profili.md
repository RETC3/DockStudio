# DockPassword: profili ed Elimina tutto, piano

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** elenchi di password separati (profili) e un comando per svuotare l'elenco del profilo attivo.

**Architecture:** un file cifrato per profilo, gestito dal `Vault` che c'è già; un nuovo `Profiles` nel motore tiene l'elenco dei profili in `profiles.json` (in chiaro, solo nomi e file). La tabella riceve `Profiles` e cambia `Vault` quando si sceglie un altro profilo.

**Tech Stack:** C#/.NET 10, Avalonia 12, controlli in `tests/DockPassword.Checks` (programma console con `Check(bool, string)`, finestre headless).

**Spec:** `docs/superpowers/specs/2026-12-22-dockpassword-profili-design.md`

## Global Constraints

- Nome profilo: `Trim()`, non vuoto, al massimo 40 caratteri, unico senza badare alle maiuscole.
- Il primo profilo è "Personale" (in inglese "Personal") e usa `password.dat`: nessun file spostato.
- Nuovi profili: `profilo-<id>.dat`, con `id` = 8 caratteri esadecimali casuali.
- Mai password in `profiles.json` né in `settings.json`.
- Testi in `Lang/it.json` e `Lang/en.json`, con le stesse chiavi (il controllo "Testi" lo verifica).
- L'ultimo profilo non si elimina.

## Review Focus

- `profiles.json` rovinato o illeggibile: si riparte con "Personale" su `password.dat`, senza perdere i file `.dat` già presenti (i profili non elencati restano su disco, intatti).
- Profilo attivo salvato nelle impostazioni ma non più esistente: si apre il primo profilo.
- Cambio di profilo con una riga in modifica: la riga si chiude e si salva nel profilo giusto, non nel nuovo.
- Eliminare un profilo e chiudere l'app prima di Annulla: al riavvio i file messi da parte si cancellano e il profilo non ricompare.
- Elimina tutto su un profilo illeggibile: voce disabilitata, il file non si tocca.

---

### Task 1: `Profiles` nel motore

**Files:**
- Create: `src/DockPassword.Engine/Profiles.cs`
- Modify: `src/DockPassword.Engine/Vault.cs` (aggiunge `Clear` e `Restore`)
- Test: `tests/DockPassword.Checks/Program.cs` (nuova sezione "Profili")

**Interfaces:**
- Produces:
  - `public sealed record Profile(string Id, string Name, string FileName)`
  - `public sealed class Profiles` con `Profiles(string folder, string firstName)`, `IReadOnlyList<Profile> All`, `Profile Find(string? id)` (primo se non trovato), `string PathOf(Profile p)`, `Profile Create(string name)`, `void Rename(Profile p, string name)`, `int Remove(Profile p)` (mette da parte i file e restituisce la posizione), `void Restore(Profile p, int index)`, `static string? Problem(string name, IEnumerable<Profile> others)` (null se va bene, altrimenti `"empty"`, `"long"` o `"taken"`), `void PurgeRemoved()`.
  - `Vault.Clear()` restituisce `List<VaultEntry>` con le voci tolte; `Vault.Restore(List<VaultEntry>)` le rimette.

- [ ] **Step 1: scrivere i controlli** nella sezione "Profili": cartella nuova → un profilo "Personale" su `password.dat`; `Create("Lavoro")` → file `profilo-xxxxxxxx.dat`, riletto da un nuovo `Profiles`; `Problem("  ", …) == "empty"`, nome di 41 caratteri → `"long"`, `"lavoro"` → `"taken"`; `Rename` persiste; `Remove` dell'ultimo lancia `InvalidOperationException`; `Remove` + `Restore` ripristina file e posizione; `Remove` + nuovo `Profiles` + `PurgeRemoved()` → file spariti; `profiles.json` rovinato → solo "Personale", `.dat` intatti; `Find("inesistente")` → primo; `Clear` + `Restore` sul `Vault`.
- [ ] **Step 2: eseguire** `dotnet run --project tests/DockPassword.Checks` → non compila (tipi mancanti).
- [ ] **Step 3: implementare** `Profiles.cs`. `profiles.json` si scrive con file temporaneo e `File.Move(overwrite)`. I file rimossi diventano `<file>.eliminato` (anche `.bak`); `PurgeRemoved` cancella `*.eliminato` non elencati.
- [ ] **Step 4: eseguire i controlli** → "Tutti i controlli superati."

### Task 2: interfaccia

**Files:**
- Create: `src/DockPassword/Views/NameWindow.cs` (come `ConfirmWindow`, con una casella di testo e l'errore sotto; `ShowDialog<string?>`)
- Modify: `src/DockPassword/Views/VaultWindow.cs`, `src/DockPassword/Program.cs`, `src/DockPassword/AppInfo.cs` (`Settings.ActiveProfile`), `Lang/it.json`, `Lang/en.json`
- Test: `tests/DockPassword.Checks/Program.cs` (sezione "Tabella")

**Interfaces:**
- Consumes: Task 1.
- Produces: `VaultWindow(Profiles profiles, Profile active, Func<string,bool,bool> copy, Online? online = null)`, evento `ProfileChanged(Profile)`, metodi pubblici per i controlli `SwitchTo(Profile)`, `ClearAll()` (senza conferma; la conferma sta nel comando del menu), `Profile Active`.

- [ ] **Step 1: controlli** nella sezione "Tabella": con due profili, `SwitchTo` mostra le voci dell'altro; riga in modifica + `SwitchTo` → la riga resta nel primo profilo; `ClearAll()` → `Shown` vuoto, `Status` con il numero, `Undo()` le rimette; immagini `profili-it/en` con il menu dei profili aperto.
- [ ] **Step 2: eseguire** → non compila.
- [ ] **Step 3: implementare.** Pulsante del profilo dopo la mascotte nella riga in alto (`ColumnDefinitions` con una colonna in più), con `MenuFlyout`: profili (spunta sull'attivo), separatore, Nuovo, Rinomina, Elimina. In Altro, prima del separatore: "Elimina tutto l'elenco…", disabilitata se l'elenco è vuoto o illeggibile; conferma con `ConfirmWindow` ("Eliminare tutte le {0} password di {1}? Se vuoi una copia, prima usa Esporta."). Esporta propone `DockPassword-<profilo>.csv`. `Program.cs`: crea `Profiles` all'avvio, chiama `PurgeRemoved()`, apre `Find(settings.ActiveProfile)`, su `ProfileChanged` salva l'impostazione.
- [ ] **Step 4: eseguire i controlli e guardare le immagini** → tutto superato; immagini leggibili in chiaro e scuro, italiano e inglese.

### Task 3: sito e note

- [ ] Pagina e novità di DockPassword: profili ed Elimina tutto tra le funzioni (`site/data/apps.mjs`, `site/data/novita/dockpassword.mjs`); `node site/build.mjs` senza errori. Rilascio solo quando l'utente lo chiede.
