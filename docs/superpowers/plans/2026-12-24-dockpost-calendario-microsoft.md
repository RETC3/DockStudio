# DockPost calendario, tappa 2 (Microsoft): piano di lavoro

> **Per chi esegue:** superpowers:executing-plans, nella sessione corrente.

**Obiettivo:** calendari Microsoft in DockPost, in lettura e modifica. **Spec:** `docs/superpowers/specs/2026-12-24-dockpost-calendario-microsoft-design.md`.

**Vincoli:** nessun commit o uscita senza richiesta; solo dati inventati; testi in italiano e inglese; nessuna prova sull'account vero dell'utente.

- [x] **1. Archivio** `CalendarStore.Remote.cs`: `CalendarInfo.AccountId/RemoteId/ReadOnly/IsDefault`, `SetRemoteCalendars`, `Pending(accountId)`, `FinishPush`, `ApplyRemote`, `Disconnect`. Prova: una modifica annullata prima dell'invio non lascia niente in sospeso.
- [x] **2. Traduzione** `GraphEvents.cs`: JSON → testo iCalendar e ritorno (orari, fusi, giornata intera, regole). Prova: andata e ritorno di ogni regola.
- [x] **3. Rete** `GraphCalendar.cs` e `CalendarAccountSync.cs`: `SyncAsync(full)`, `RespondAsync(invito, risposta, invia)`. Prove con `FakeGraph`.
- [x] **4. Interfaccia** `OnlineCalendars.cs` (stato, timer), menu Collega/Scollega, avvisi, finestra dell'appuntamento, riquadro dell'invito.
- [x] **5. Tutti i controlli**, immagini nelle due lingue e nei due temi.

## Casi da non dimenticare

1. POST riuscita ma risposta persa: un appuntamento solo.
2. Modifica fatta mentre parte la precedente: arriva anche la seconda.
3. Differenze che arrivano per un appuntamento con una modifica in sospeso: si rileggono dopo.
4. Permesso negato: la posta non se ne accorge.
5. Serie spostata: le volte cambiate a mano restano.
