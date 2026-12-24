# DockPost calendario, tappa 1: piano di lavoro

> **Per chi esegue:** superpowers:executing-plans, nella sessione corrente. I passi usano le caselle `- [ ]`.

**Obiettivo:** calendario sul computer, inviti dalle mail, promemoria e file `.ics` dentro DockPost.

**Architettura:** il motore (`DockPost.Engine/Calendar`) tiene una riga SQLite per serie (UID) con il suo testo iCalendar; Ical.Net calcola le ripetizioni. L'interfaccia (`DockPost/Calendar`) è un modulo accanto alla Posta e parla solo con `CalendarStore`.

**Tecnologie:** .NET 10, Avalonia 12.1.5, Ical.Net 5.2.4, Microsoft.Data.Sqlite, MimeKit.

**Spec:** `docs/superpowers/specs/2026-12-23-dockpost-calendario-design.md`

## Vincoli generali

- Nessun commit e nessuna pubblicazione finché l'utente non lo chiede (vale più dei passi "commit" della skill).
- File `.ics` oltre 5 MB o 20.000 eventi rifiutati. Una settimana con 5.000 appuntamenti in meno di 200 ms.
- Niente cambia nel calendario e nessuna risposta parte senza un clic.
- Ora locale e fuso dell'evento conservati; giornata intera senza fuso.
- Testi in `Lang/it.json` e `Lang/en.json`, stesse chiavi. Solo dati inventati nei controlli.

## Casi da non dimenticare

1. UID ripetuto in due calendari: ogni calendario ha il suo, l'annullamento agisce su quello dell'invito (Task 1, 6).
2. Serie spostata di giorno: giorni della settimana, eccezioni e date escluse si spostano insieme (Task 1).
3. Ripetizione impossibile o ogni secondo: l'evento si vede una volta, DockPost non si blocca (Task 1).
4. Evento a cavallo della mezzanotte: si vede in entrambi i giorni (Task 2).
5. Invito inoltrato a chi non è tra gli invitati: niente pulsanti di risposta, solo Aggiungi (Task 6).

Comandi: `bash $S/build-checks.sh` ("Errori: 0"), poi `bash $S/fast.sh [parti]` ("Tutti i controlli superati.").

### Task 1: motore

**File:** `src/DockPost.Engine/Calendar/{CalendarModel,IcsText,EventCodec,CalendarStore}.cs`; controlli `tests/DockPost.Checks/CalendarChecks.cs`.

**Interfacce prodotte:**
- `CalendarInfo(string Id, string Name, string Color, bool Visible)`
- `EventItem`: `CalendarId, Uid, Key (DateTime originale), Title, Location, Start, End (DateTime nel fuso mostrato), AllDay, Recurring, ShowAs, Response, ReminderMinutes, Organizer`
- `EventEdit`: campi modificabili, `Repeat Rule`; `RepeatRule(RepeatKind Kind, DayOfWeek[] Days, DateTime? Until, int? Count)`
- `IcsText.Normalize(string ics, TimeZoneInfo local) -> (string Text, bool UnknownZone)`; `CalendarFileException`
- `CalendarStore(string folder, TimeZoneInfo? zone)`: `Calendars, AddCalendar, UpdateCalendar, DeleteCalendar, CountEvents, Occurrences(from, to), Load(item, wholeSeries) -> EventEdit, Save(edit, item?, wholeSeries), Move(item, start, end, wholeSeries), Delete(item, wholeSeries), Undo() -> bool, Read(ics) -> ImportPreview, Import(ics, calendarId), Export(calendarId), Changed`

- [ ] Controlli che falliscono: 9:00 resta 9:00 al cambio d'ora; 31 del mese; 29 febbraio; giornata intera; solo questo e tutta la serie; serie spostata di giorno; annulla; import ripetuto; fuso Windows, Outlook, sconosciuto; file rovinato, 5 MB, 20.000 eventi; ripetizioni impossibili; esporta e reimporta uguale con proprietà sconosciute; 5.000 eventi sotto 200 ms.
- [ ] Implementare; far passare `motore`.

### Task 2: modulo e viste

**File:** `src/DockPost/Calendar/{CalendarPage,TimeGrid,MonthGrid,MiniMonth}.cs`, `Views/MainWindow.Calendar.cs`; `EventLayout.cs` nel motore; modifiche a `MainWindow*.cs`.

**Interfacce prodotte:** `EventLayout.Arrange(IReadOnlyList<(DateTime Start, DateTime End)>) -> (int Column, int Columns)[]`; `MainWindow.ShowModule(string)`; `CalendarPage.Show(CalendarView, DateTime)`.

- [ ] Controlli: colonne degli eventi sovrapposti; cambio modulo con Ctrl+1 e Ctrl+2; eventi nel giorno e all'altezza giusta; mezzanotte; calendario nascosto; senza account.
- [ ] Implementare; guardare le immagini.

### Task 3: creare e modificare

**File:** `src/DockPost/Calendar/{EventWindow,CalendarDialogs,CalendarPage.Edit}.cs`.

- [ ] Controlli: doppio clic apre la finestra con quell'ora; trascinare sposta a passi di 15 minuti; bordo in basso allunga; Esc annulla; serie chiede solo questo o tutta; Canc elimina e Ctrl+Z riporta; fine prima dell'inizio rifiutata.
- [ ] Implementare.

### Task 4: promemoria

**File:** `Engine/Calendar/Reminders.cs`, `DockPost/Calendar/ReminderAlert.cs`, `Program.cs`, `Backstage.cs`.

**Interfacce prodotte:** `CalendarStore.DueReminders(DateTimeOffset now)`, `Dismiss(item)`, `Snooze(item, until)`.

- [ ] Controlli: scatta all'ora giusta; posticipa; ignora; persi solo entro 24 ore; spostando l'evento torna.
- [ ] Implementare.

### Task 5: file .ics

- [ ] Finestra di importazione con riepilogo e calendario scelto o nuovo; Esporta; allegato `.ics` con "Aggiungi al calendario".

### Task 6: inviti

**File:** `Engine/Calendar/{Invitation,InvitationReply}.cs`, `DockPost/Calendar/InviteCard.cs`, `Mail/MailSession.Calendar.cs`.

**Interfacce prodotte:** `Invitation.Find(MimeMessage, TimeZoneInfo)`, `CalendarStore.StateOf(invitation)`, `Answer(invitation, response, calendarId, account)`, `InvitationReply.Build(...) -> MimeMessage`, `MailSession.SendReplyAsync(Account, MimeMessage)`.

- [ ] Controlli con formati Outlook, Google, Apple: richiesta, aggiornamento, annullamento anche di una sola data, organizzatore diverso, non invitato, risposta con stesso UID e SEQUENCE, offline in Posta in uscita.
- [ ] Implementare; immagini.

### Task 7: chiusura

- [ ] Licenze di terze parti (Ical.Net, NodaTime), tutti i controlli nelle 9 parti, immagini nei due temi, resoconto all'utente.
