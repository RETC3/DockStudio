# DockPassword Implementation Plan

**Goal:** prima versione utilizzabile di DockPassword su Windows.
**Architecture:** motore senza interfaccia (DockPassword.Engine), app Avalonia (DockPassword), mascotte condivisa in DockStudio.UI.
**Tech Stack:** .NET 10, Avalonia 12.1.5.
**Spec:** docs/superpowers/specs/2026-12-20-dockpassword-design.md
**Esecuzione:** in questa sessione. Nessun commit senza l'ok dell'utente.

## Review Focus
- Archivio rovinato: si usa la copia precedente; se è illeggibile anche quella, i file restano dove sono.
- CSV con virgole, virgolette e a capo nei campi; intestazioni di Chrome, Edge, Firefox, Bitwarden.
- Importare due volte lo stesso file non crea doppioni.
- Copiare altro entro 30 secondi: gli appunti non si svuotano.
- Monitor scollegato: la mascotte torna in un punto visibile.

## Task
- [x] 1. `Vault`, `IProtector`, `PasswordGenerator`, `Csv` in src/DockPassword.Engine; prove in tests/DockPassword.Checks.
- [x] 2. `DockMascot` in src/DockStudio.UI; `MascotWindow` (clic, trascinamento, menu, schermo intero).
- [x] 3. `VaultWindow` (cerca, copia, modifica, elimina e annulla, importa, esporta); prove senza schermo.
- [x] 4. Icona, pubblicazione, prova dell'app vera con un archivio di prova.
