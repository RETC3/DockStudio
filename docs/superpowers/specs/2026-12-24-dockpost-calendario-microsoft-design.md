# DockPost: calendario, seconda tappa (Microsoft)

**Scopo.** Vedere e cambiare in DockPost gli appuntamenti del calendario Microsoft, gli stessi di Outlook, del web e del telefono.

**Deciso dall'utente (24/12/2026).** Lettura e modifica insieme, come consigliato.

## Approcci

- **Lettura e modifica, con una copia sul computer. Scelto.** Funziona anche senza rete; richiede la gestione dei conflitti.
- **Prima sola lettura.** Più semplice, ma per ogni modifica serve ancora Outlook.
- **Sempre online, senza copia.** Niente conflitti, ma il calendario sparisce senza rete e ogni vista aspetta il server.

## Che cosa fa

- **Collegamento** dal modulo Calendario, account per account, con un permesso a parte (`Calendars.ReadWrite`) chiesto nel browser. Senza, la posta funziona come prima. Scollegare toglie i calendari dal computer e non tocca quelli online.
- **Calendari** dell'account accanto a quelli locali; esclusi quelli condivisi da altri. Quelli non modificabili (festività) si vedono soltanto. Nome dal server; colore e visibilità si cambiano qui.
- **Periodo:** da un anno fa a due anni avanti, spostato ogni settimana.
- **Aggiornamento:** principale ogni minuto con le differenze (`calendarView/delta`, documentato solo per il principale); gli altri ogni 5 minuti, rileggendoli. Sincronizza li aggiorna tutti subito.
- **Modifiche:** si salvano sul computer e partono subito, o quando torna la rete. Se lo stesso appuntamento è cambiato anche online vale la versione online, con un avviso che dice quale.
- **Inviti:** con l'account collegato, Accetta, Forse e Rifiuta passano dal calendario online (la risposta la manda Microsoft). Se l'invito lì non c'è, si usa la strada della prima tappa. Un invito accettato nella prima tappa e presente anche online si vede una volta sola.
- **Riunioni proprie con invitati:** prima di spostare, cambiare o eliminare si avvisa che Microsoft scriverà agli invitati.
- **Note:** si salvano come testo semplice, e la finestra lo dice. Nelle riunioni online e in quelle ricevute non si cambiano, per non perdere il collegamento.

Fuori: invitare persone, creare riunioni Teams, calendari condivisi, creare o eliminare calendari online, importare file `.ics` in un calendario online.

## Che cosa lo farebbe fallire

- Una modifica o un'eliminazione online che l'utente non ha chiesto.
- Un appuntamento doppio dopo una rete instabile (`transactionId`), o perso senza avviso.
- Una raffica di promemoria vecchi al primo collegamento.
- La posta che smette di funzionare perché il permesso del calendario è negato.

## Come

- **Archivio:** nello stesso `calendar.db`; `pending` conserva com'era la serie prima della modifica locale, `remote_items` lega gli identificativi Microsoft agli UID. L'invio confronta prima e dopo, così annullamenti e trascinamenti passano dalla stessa strada.
- **Serie:** la regola Microsoft diventa RRULE. Le volte mancanti nel periodo sono volte tolte. Se la regola non dà le stesse volte del server si scrivono una per una: vale quello che mostra il server.
- **Errori:** permesso negato o scaduto si spiega nel calendario con "Accedi di nuovo"; 429 e 503 rispettano l'attesa chiesta. Un appuntamento nuovo rifiutato da Microsoft si conserva in un calendario sul computer.
- **Sicurezza:** il token va solo a `graph.microsoft.com`, anche quando l'indirizzo arriva dal server.

## Controlli

Server Graph finto in memoria: primo scarico, differenze, serie con eccezioni e volte tolte, creazione, modifica, eliminazione, conflitti, rete assente, risposta persa, permesso negato, inviti. Prima dell'uscita, a mano, un account vero su un calendario creato apposta: l'accesso lo fa l'utente.
