# DockPost: calendario, prima tappa

**Scopo.** Gestire gli appuntamenti e gli inviti dentro DockPost, senza tenere aperto Outlook accanto. Questo scopo è una lettura nostra, detta all'utente e non corretta.

**Deciso dall'utente (23/12/2026)**
- Serviranno sia Microsoft sia il server della casella aziendale.
- Si procede a tappe: 1) calendario sul computer e inviti, 2) Microsoft, 3) casella aziendale con CalDAV.

Questo documento riguarda solo la tappa 1.

## Approcci

- **A tappe, dal calendario sul computer. Scelto.** Si usa prima e ogni pezzo si prova da solo; gli appuntamenti Microsoft arrivano dopo.
- **Prima Microsoft.** Si vedono subito gli appuntamenti veri, ma la casella aziendale aspetta di più.
- **Tutto insieme.** Attesa più lunga e difetti più difficili da isolare.

## Che cosa c'è nella tappa 1

**Modulo Calendario.** Un'icona accanto a quella della Posta, in basso a sinistra; Ctrl+1 Posta, Ctrl+2 Calendario. Il nastro Home cambia con il modulo. Alla riapertura DockPost parte sempre dalla Posta.

**Viste.** Giorno, Settimana lavorativa (all'inizio), Settimana, Mese. Oggi, avanti, indietro, piccolo mese a sinistra. Linea rossa sull'ora attuale. Gli eventi sovrapposti si affiancano. Quelli di una giornata intera o di più giorni stanno in una fascia in alto. La settimana comincia di lunedì in italiano, secondo la lingua altrove; la vista si apre alle 8:00 e scorre sulle 24 ore.

**Calendari sul computer.** All'inizio uno, "Calendario". Se ne possono creare altri, con nome e colore, mostrare, nascondere, rinominare ed eliminare. L'eliminazione chiede conferma e dice quanti appuntamenti contiene. L'ultimo calendario non si elimina.

**Appuntamenti.**
- Un clic su un'ora libera la seleziona; doppio clic, o iniziare a scrivere il titolo, crea l'appuntamento. Ctrl+N fa lo stesso.
- Campi: titolo, luogo, inizio, fine, giornata intera, calendario, ripetizione, promemoria, mostra come (libero, occupato, provvisorio, fuori sede), note.
- Trascinare sposta, tirare il bordo in basso allunga, a passi di 15 minuti. Esc annulla. Ctrl+Z annulla l'ultima modifica o eliminazione.
- Ripetizione: ogni giorno, giorno lavorativo, settimana (con i giorni), mese, anno; fine mai, a una data o dopo N volte. Modificando o eliminando si sceglie "solo questo" o "tutta la serie".

**Inviti nelle mail.**
- Una mail con un invito mostra in cima un riquadro: data e ora nel fuso del computer, luogo, organizzatore, numero di invitati, sovrapposizioni.
- Accetta, Forse, Rifiuta. La casella "Invia la risposta" è accesa all'inizio. La risposta parte dall'account che ha ricevuto l'invito e passa da Posta in uscita, quindi funziona anche offline.
- Accetta e Forse mettono l'appuntamento nel calendario scelto; Rifiuta non lo mette e, se c'era, lo toglie.
- Un invito aggiornato mostra che cosa è cambiato e chiede di nuovo la risposta. Un annullamento mostra "Annullato" con "Togli dal calendario". Niente cambia nel calendario senza un clic.

**Promemoria.** Un avviso sul desktop come quello della posta nuova, con Apri, Posticipa (5, 15 minuti, 1 ora) e Ignora; resta finché non si risponde. Funziona a finestra chiusa, finché DockPost è attivo vicino all'orologio. All'avvio si mostrano insieme quelli persi, solo per appuntamenti non ancora finiti o finiti da meno di 24 ore. Predefinito 15 minuti prima; per la giornata intera nessuno. Si cambia in Opzioni › Calendario.

**File .ics.** Importa in un calendario scelto o nuovo, con riepilogo prima di confermare; ripetere l'importazione aggiorna, non crea doppioni. Esporta un calendario intero. Un allegato `.ics` senza invito offre "Aggiungi al calendario". È anche la strada per portare qui il calendario di Outlook ("Salva calendario").

## Che cosa resta fuori

- Tappa 2: Microsoft. Tappa 3: CalDAV. Google non è in programma.
- Contatti, invitare altre persone, disponibilità dei colleghi, sale, calendari condivisi, stampa, riunioni Teams.
- "Questo e i successivi" nelle serie. Appuntamenti nei file PST.
- DockPost non si associa ai file `.ics` in Windows.

**Limite da dire all'utente.** Con una casella Microsoft la risposta parte per mail e arriva all'organizzatore, ma il calendario online di Microsoft non si aggiorna fino alla tappa 2.

## Che cosa lo farebbe fallire

- Un'ora sbagliata, per fuso orario o ora legale.
- Un appuntamento perso o cambiato senza che l'utente lo sappia.
- Una risposta partita senza un clic.
- La posta più lenta di oggi.

## Vincoli e architettura

- **Dati.** Un database a parte, `calendar/calendar.db`, nella cartella dati di DockPost: quello della posta non cambia. Tabelle: calendari; eventi (UID, eccezione, sequenza, testo iCalendar originale, campi per la ricerca, stato della risposta, account); promemoria mostrati o posticipati. Si conserva il testo iCalendar per non perdere le proprietà che DockPost non conosce e per avere pronte le tappe 2 e 3.
- **Origine.** Ogni calendario ha un tipo di origine (`local`) e un identificativo remoto vuoto. L'abbinamento futuro usa l'UID, così un invito accettato ora non raddoppia quando arriva Microsoft.
- **Orari.** Si salvano ora locale e fuso dell'evento, non solo UTC: un appuntamento settimanale delle 9:00 resta alle 9:00 con l'ora legale. La giornata intera è una data, senza fuso. Si riconoscono i nomi dei fusi di Windows e IANA. Un fuso sconosciuto usa le regole nel file; se mancano, quello del computer, con un avviso visibile.
- **Libreria.** Ical.Net 5.2.x (MIT, compatibile con la GPL-3), con NodaTime. Va aggiunta alle licenze di terze parti.
- **Motore.** In `DockPost.Engine/Calendar`: archivio, ripetizioni, lettura e scrittura `.ics`, inviti e risposte, scelta dei promemoria. Nessuna dipendenza dall'interfaccia.
- **Interfaccia.** In `DockPost/Calendar`: modulo, viste, finestra dell'appuntamento, riquadro dell'invito, avviso. Le viste chiedono solo gli eventi del periodo mostrato, fuori dal filo dell'interfaccia.
- **Risposte.** Messaggio con parte `text/calendar; method=REPLY`, stesso UID e SEQUENCE, solo l'invitato che risponde. Se nessun indirizzo dell'account è tra gli invitati (lista, inoltro), si dice e si propone solo di aggiungere l'appuntamento, senza risposta.

**Sicurezza.** Un invito è contenuto di sconosciuti:
- file oltre 5 MB o 20.000 eventi rifiutati; ripetizioni calcolate solo nel periodo mostrato, con un tetto;
- testo mostrato senza HTML; collegamenti aperti solo con un clic; allegati remoti mai scaricati;
- aggiornamenti e annullamenti proposti solo se l'organizzatore coincide con quello dell'appuntamento salvato. Se il mittente della mail è diverso dall'organizzatore, lo si scrive; la risposta va all'organizzatore, con l'indirizzo in vista;
- allarmi contenuti nell'invito ignorati: vale il promemoria dell'utente.

**Lingue e aspetto.** Italiano e inglese, chiaro e scuro, colori DockStudio. Tutto raggiungibile da tastiera.

## Controlli

- Motore: ora legale nei due sensi, fusi Windows e IANA, giornata intera, serie con eccezioni, 31 del mese, 29 febbraio, import ripetuto, file rovinati, limiti.
- Inviti con dati di prova nel formato di Outlook, Google e Apple: richiesta, aggiornamento, annullamento, risposta rifiutata per organizzatore diverso.
- Interfaccia: viste, trascinamento, sovrapposizioni, scelta della serie, riquadro dell'invito, promemoria, nelle due lingue e nei due temi.
- 5.000 appuntamenti: una settimana pronta in meno di 200 ms.
- Prima dell'uscita, a mano: un invito vero da Outlook o Gmail, con la risposta vista dall'organizzatore.

## Ordine di costruzione

1. Motore: archivio, orari, ripetizioni, `.ics`.
2. Modulo e viste in sola lettura, con Importa.
3. Creare, modificare, trascinare, annullare.
4. Promemoria.
5. Inviti e risposte.

Esce come una versione sola, a tappa finita. I dettagli non scritti qui sono di chi costruisce.
