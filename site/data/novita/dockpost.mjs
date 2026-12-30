// Novità di DockPost: la pagina https://getdockstudio.it/dockpost/novita/ e il riquadro "Novità" della pagina dell'app.
// Stesso formato di web/lib/novita.js (ScreenLove).
//
// Prima di pubblicare una versione (tag dockpost-vX.Y.Z), aggiungila IN CIMA a `versioni`. Tipi delle voci:
//   nuovo · migliorato · corretto
// `inArrivo`: quello che stiamo preparando. Stato: sviluppo · programma.
// Quando una novità esce, toglila da qui e mettila nella versione.

export const versioni = [
  {
    versione: '1.15.0',
    data: '2026-12-30',
    titolo: 'Destinatari: ordine, altre finestre e Ctrl+Z',
    voci: [
      ['nuovo', "**Cambia l'ordine dei destinatari** trascinandoli nello stesso campo: una riga colorata mostra dove finiranno."],
      ['nuovo', "**Da un messaggio a un altro**: trascina un destinatario sulla finestra di un altro messaggio che stai scrivendo. Lì viene copiato, e resta anche nel primo."],
      ['nuovo', "**Ctrl+Z nei campi A, Cc e Ccn** annulla l'ultima modifica ai destinatari: tolti, spostati, riordinati o incollati. Ctrl+Y la ripete."],
      ['corretto', "Un clic su un destinatario seguito subito da un trascinamento non apre più la modifica."],
    ],
  },
  {
    versione: '1.14.0',
    data: '2026-12-30',
    titolo: 'I destinatari si trascinano tra A, Cc e Ccn',
    voci: [
      ['nuovo', "**Ogni destinatario è un blocchetto**: lo prendi intero e lo trascini tra A, Cc e Ccn, senza riscriverlo. Con Ctrl+clic o Maiusc+clic ne sposti più di uno."],
      ['nuovo', "**Tasto destro su un destinatario**: Sposta in un altro campo, Modifica, Copia e Rimuovi. Con un doppio clic lo correggi."],
      ['nuovo', "**Incolla un elenco di indirizzi**, anche una colonna di Excel: diventano subito destinatari, senza doppioni nello stesso campo."],
      ['migliorato', "Quando il nome è uguale all'indirizzo si legge una volta sola."],
      ['corretto', "Un nome con la virgola, come «Rossi, Mario», resta un solo destinatario: prima rispondendo l'invio si fermava con un errore."],
    ],
  },
  {
    versione: '1.13.0',
    data: '2026-12-29',
    titolo: 'Copia formato, Incolla valori e reti a consumo',
    voci: [
      ['nuovo', "**Incolla valori** nella scrittura dei messaggi, anche con Ctrl+Maiusc+V o con il tasto destro: arriva solo il testo, senza caratteri, colori e link di dove l'hai copiato."],
      ['nuovo', "**Copia formato**: prende il formato del testo selezionato e lo dà a quello che selezioni dopo. Doppio clic per usarlo più volte, Esc per finire."],
      ['nuovo', "**Reti a consumo**, come l'hotspot del telefono: DockPost chiede se scaricare lo stesso la posta e ricorda la risposta. Si cambia in File › Opzioni › Posta."],
      ['nuovo', "**Rete a consumo** scritto in basso quando la posta non si scarica da sola: un clic per cambiare scelta. Invia/Ricevi fatto a mano e l'invio funzionano sempre."],
    ],
  },
  {
    versione: '1.12.0',
    data: '2026-12-28',
    titolo: 'Il calendario Microsoft, nei due sensi',
    voci: [
      ['nuovo', "**Collega Microsoft** nel Calendario: i calendari del tuo account compaiono accanto a quello del computer, da un anno fa a due anni avanti. Il permesso si dà nel browser, e la posta funziona anche senza."],
      ['nuovo', "**Modifiche nei due sensi**: quello che crei, sposti o elimini in DockPost cambia anche online, e viceversa. L'aggiornamento avviene circa ogni minuto, o subito con Sincronizza."],
      ['nuovo', "**Anche senza rete**: le modifiche partono quando torna la connessione. Se intanto l'appuntamento è cambiato online, vale quella versione e DockPost te lo dice."],
      ['migliorato', "**Inviti**: con il calendario collegato, Accetta, Forse e Rifiuta aggiornano anche quello online."],
      ['nuovo', "**Riunioni con altre persone**: prima di spostarle o eliminarle DockPost ricorda che gli invitati saranno avvisati."],
      ['migliorato', "Salvare un appuntamento senza aver cambiato niente non lo riscrive."],
    ],
  },
  {
    versione: '1.11.0',
    data: '2026-12-24',
    titolo: 'Il calendario, con gli inviti dalle mail',
    voci: [
      ['nuovo', "**Calendario** accanto alla posta: l'icona in basso a sinistra o Ctrl+2. Viste Giorno, Settimana lavorativa, Settimana e Mese, e più calendari con nome e colore. Gli appuntamenti restano sul tuo computer."],
      ['nuovo', "**Appuntamenti** con ripetizione, luogo e note: doppio clic per crearli, si spostano trascinandoli e si allungano dal bordo in basso. Ctrl+Z annulla l'ultima modifica."],
      ['nuovo', "**Inviti nelle mail**: data, luogo, organizzatore e sovrapposizioni in cima al messaggio, con Accetta, Forse e Rifiuta. Se un invito cambia vedi com'era prima, e nulla entra nel calendario senza un tuo clic."],
      ['nuovo', "**Promemoria sul desktop**, anche a finestra chiusa: Apri, Posticipa o Ignora. Quello predefinito si sceglie in File › Opzioni."],
      ['nuovo', "**File .ics**: importa un calendario salvato da Outlook o da un'altra app, ed esporta il tuo. Ripetere l'importazione aggiorna gli appuntamenti, senza doppioni."],
    ],
  },
  {
    versione: '1.10.0',
    data: '2026-12-23',
    titolo: 'Letto con un clic, cartelle frequenti e PDF da modificare',
    voci: [
      ['nuovo', "**Clic sul simbolo a sinistra** di una mail, il cerchio o la barra colorata: la segna letta o da leggere senza aprirla."],
      ['migliorato', "**Ctrl+Q** passa da letta a da leggere e viceversa, anche su più mail e nella finestra del messaggio."],
      ['nuovo', "**Letto alla selezione, a scelta**: in File › Opzioni › Posta puoi decidere che una mail resti da leggere finché non la segni tu."],
      ['nuovo', "**Le 3 cartelle in cui sposti di più** in un riquadro accanto a Sposta: un clic e le mail scelte sono lì."],
      ['nuovo', "**Modifica PDF** in Home quando la mail ha un PDF allegato: si apre in DockPDF, su una copia in Documenti › DockPost. Se DockPDF manca, DockPost ti chiede se installarlo."],
      ['corretto', "Dopo aver spostato, archiviato o eliminato una sola mail viene scelta la successiva."],
    ],
  },
  {
    versione: '1.9.2',
    data: '2026-12-23',
    titolo: "Se l'accesso è rifiutato, si capisce perché",
    voci: [
      ['migliorato', "**Errore di accesso spiegato**: aggiungendo un account DockPost dice se ha rifiutato il server di ricezione (IMAP) o quello di invio (SMTP), con quale nome utente e che cosa ha risposto."],
      ['nuovo', "**Occhio nel campo password**, per rileggere quello che hai scritto."],
      ['migliorato', "La finestra per aggiungere un account è più larga e scorre da sola fino all'errore."],
    ],
  },
  {
    versione: '1.9.1',
    data: '2026-12-23',
    titolo: "L'icona vicino all'orologio",
    voci: [
      ['corretto', "**L'icona di DockPost vicino all'orologio** ora c'è: chiusa la finestra, un clic la riapre e con il tasto destro si sincronizza o si esce. Prima DockPost restava attivo ma l'icona non compariva."],
      ['corretto', "**Il numero dei messaggi da leggere** si vede su quell'icona anche a finestra chiusa."],
    ],
  },
  {
    versione: '1.9.0',
    data: '2026-12-23',
    titolo: 'Importa ed esporta i file PST',
    voci: [
      ['nuovo', "**Esporta in un file PST**, che si apre anche con Outlook: scegli account, cartelle e periodo, per esempio solo le mail più vecchie di 2 anni."],
      ['nuovo', "**Due modi di esportare**: lasciare le mail dove sono, oppure eliminarle definitivamente per liberare spazio. Prima di eliminare, DockPost rilegge il file, controlla ogni mail con i suoi allegati e ti chiede conferma."],
      ['nuovo', "**Importa un file PST** in un archivio a parte, solo sul tuo computer: niente viene caricato sul server. Ripetendo l'importazione non si creano doppioni."],
      ['nuovo', "**Archivi sul computer** nell'elenco delle cartelle: con il tasto destro si esportano, si rinominano e si rimuovono."],
    ],
  },
  {
    versione: '1.8.7',
    data: '2026-12-23',
    titolo: 'Trascina le mail nelle cartelle, e scegli quanta posta tenere',
    voci: [
      ['nuovo', "**Trascinare le mail nelle cartelle** con il mouse, una o tutte quelle scelte. Fermandosi su una cartella chiusa si apre, e con Esc si annulla."],
      ['nuovo', "**Posta da sincronizzare**: aggiungendo un account si sceglie tra 30 giorni, 90 giorni, 1, 2 o 3 anni e tutta la posta. Per gli account già aggiunti si cambia in File › Info."],
      ['migliorato', "Una mail si apre quando si rilascia il pulsante del mouse: così trascinarla non la segna come letta."],
      ['corretto', "Nelle cartelle con più di 5.000 messaggi arriva tutta la posta del periodo scelto, e l'elenco ne mostra fino a 50.000."],
    ],
  },
  {
    versione: '1.8.6',
    data: '2026-12-23',
    titolo: 'Più messaggi alla volta',
    voci: [
      ['nuovo', "**Selezione di più messaggi**: Maiusc+clic prende tutti quelli dal primo al secondo clic, Ctrl+clic ne aggiunge o toglie uno, Ctrl+A li prende tutti."],
      ['nuovo', "**Azioni su tutti i messaggi scelti**: elimina, archivia, sposta, letto o da leggere, categorie, scadenze, posta indesiderata e azioni rapide."],
    ],
  },
  {
    versione: '1.8.5',
    data: '2026-12-23',
    titolo: 'Destinatari su una riga e ora di arrivo in vista',
    voci: [
      ['nuovo', "**Destinatari accorciati**: una riga con i nomi che ci stanno e «più altri N». Un clic apre l'elenco completo con gli indirizzi, un altro lo richiude."],
      ['nuovo', "**Data e ora di arrivo** in alto a destra nel messaggio. Passandoci sopra con il mouse si vedono sia l'invio sia l'arrivo."],
    ],
  },
  {
    versione: '1.8.4',
    data: '2026-12-23',
    titolo: 'Le tabelle si vedono, gli allegati pure, e le cartelle si chiudono',
    voci: [
      ['nuovo', "**Tabelle nei messaggi**: report, avvisi e newsletter si vedono con colonne, sfondi, bordi, celle unite, colori e dimensioni del testo. Una tabella più larga del riquadro scorre in orizzontale; con il tema scuro i colori si adattano."],
      ['nuovo', "**Sottocartelle che si aprono e si chiudono** con una freccetta, o con i tasti freccia destra e sinistra. All'inizio sono chiuse e DockPost ricorda quelle che apri. Una cartella chiusa è in grassetto se dentro c'è posta da leggere."],
      ['corretto', "**Allegati che non comparivano**: alcuni programmi mandano i file senza dichiararli come allegati. Ora si vedono nel messaggio e con la graffetta nell'elenco, anche nella posta già scaricata."],
      ['corretto', "Le sottocartelle stanno sempre sotto la loro cartella, e l'elenco delle cartelle resta dov'era quando si aggiorna."],
    ],
  },
  {
    versione: '1.8.3',
    data: '2026-12-22',
    titolo: 'Incolla con la formattazione anche quando scrivi',
    voci: [
      ['migliorato', "**Incolla con la formattazione anche nei messaggi**: copiando da una mail o da una pagina arrivano caratteri, colori, link e immagini, come già nelle Firme. Con il tasto destro trovi Taglia, Copia, Incolla e Seleziona tutto."],
      ['corretto', "Se negli appunti non c'è niente da incollare, DockPost lo dice invece di non fare niente."],
    ],
  },
  {
    versione: '1.8.2',
    data: '2026-12-22',
    titolo: 'Il numero dei messaggi da leggere sulle icone, e Incolla anche con il tasto destro',
    voci: [
      ['nuovo', "Nell'editor della firma c'è il pulsante **Incolla**, e con il tasto destro trovi **Taglia, Copia, Incolla e Seleziona tutto**, come in Outlook."],
      ['nuovo', "**Numero dei messaggi da leggere sulle icone**, come in Outlook: un cerchio rosso con il numero sull'icona vicino all'orologio, anche a finestra chiusa, e sul pulsante di DockPost nella barra delle applicazioni."],
      ['corretto', "Incollando una firma a volte non succedeva niente: se gli appunti non rispondono DockPost non resta più fermo, e se non c'è niente da incollare lo dice."],
    ],
  },
  {
    versione: '1.8.1',
    data: '2026-12-22',
    titolo: 'Le bozze si modificano come in Outlook, e un logo nuovo',
    voci: [
      ['nuovo', "**Bozze da modificare subito**: scegliendo una bozza nella cartella Bozze si apre nel riquadro di lettura pronta da continuare, con il testo, le immagini, gli allegati e i destinatari com'erano. Passando a un altro messaggio la bozza si salva da sola."],
      ['migliorato', "Nell'elenco le bozze mostrano **[Bozza]** in rosso e i destinatari al posto del mittente."],
      ['migliorato', "**Logo nuovo**: la mascotte di DockStudio spunta dalla busta di DockPost."],
      ['corretto', "Le bozze salvate da Outlook mostravano la data «lunedì 1 gennaio 0001»."],
    ],
  },
  {
    versione: '1.8.0',
    data: '2026-12-22',
    titolo: 'La posta arriva appena arriva, e i thread si leggono',
    voci: [
      ['nuovo', "**Posta in arrivo istantanea**, come Outlook con Exchange: DockPost resta collegato alla Posta in arrivo di ogni account e il server lo avvisa appena arriva un messaggio, anche a finestra chiusa. Con i server che non sanno avvisare controlla ogni 30 secondi. Se la connessione cade si ricollega da solo. L'opzione «Ricevi la posta appena arriva» è in File › Opzioni ed è accesa."],
      ['migliorato', "**Thread leggibili**: nei messaggi con le risposte precedenti, ogni messaggio di prima comincia con una riga e un riquadro con Da, Inviato, A e Oggetto, così si vede dove finisce uno e comincia l'altro. Vale per le risposte di Outlook, Gmail e Apple Mail e per «Messaggio originale»."],
      ['migliorato', "Il controllo completo della posta ora si può fare anche **ogni minuto**."],
      ['corretto', "L'avviso della posta nuova a volte compariva a metà schermo invece che in basso a destra."],
    ],
  },
  {
    versione: '1.7.1',
    data: '2026-12-22',
    titolo: 'Firme incollate dalla posta, con il logo accanto al testo',
    voci: [
      ['nuovo', "Nelle **Firme** puoi copiare la firma da una tua mail e incollarla con Ctrl+V: arrivano caratteri, dimensioni, colori, grassetto, link e immagini (anche quelle che stanno su internet, scaricate una volta sola)."],
      ['nuovo', "**Logo accanto al testo**: una firma con il logo a sinistra e il testo a destra resta così, con la riga verticale se c'era, nell'editor e nella mail inviata. Con il clic destro sull'immagine scegli testo sotto, accanto o accanto con la riga."],
    ],
  },
  {
    versione: '1.7.0',
    data: '2026-12-22',
    titolo: 'Stato invio/ricezione e finestra del messaggio con il nastro',
    voci: [
      ['nuovo', "**Stato invio/ricezione**: premendo Invia/Ricevi si apre la finestra con le attività completate, la barra di avanzamento e, nei Dettagli, una riga per account con quanto resta e la scheda Errori. In basso vedi cosa sta facendo l'account scelto e con **Annulla attività** fermi solo quello. A fine giro si chiude da sola; con un errore resta aperta sugli Errori."],
      ['nuovo', "**Finestra del messaggio** (Apri in un'altra finestra) con la barra File e Messaggio e il suo nastro: Ignora, Posta indesiderata, Elimina, Archivia, Rispondi, Azioni rapide, Sposta, Regole, Categorie e Completa. Eliminato o spostato il messaggio, la finestra si chiude."],
      ['nuovo', "**Rispondi, Rispondi a tutti e Inoltra accanto al mittente**, sia nel riquadro di lettura sia nella finestra del messaggio, con «⋯» per inoltrare come allegato e stampare."],
      ['corretto', "La finestra «Mostra stato» mostrava dei codici al posto delle scritte."],
    ],
  },
  {
    versione: '1.6.0',
    data: '2026-12-22',
    titolo: 'Sempre attivo, con l\'avviso per la posta nuova',
    voci: [
      ['nuovo', "**Resta attivo a finestra chiusa**: DockPost si sposta nell'area di notifica, vicino all'orologio, e continua a controllare la posta. Per chiuderlo davvero c'è «Esci» nella pagina File o nel menu della sua icona. Se preferisci il comportamento di prima, lo spegni da File › Opzioni."],
      ['nuovo', "**Avviso sul desktop per la posta nuova**: in basso a destra, con mittente, oggetto e inizio del testo; un clic apre il messaggio. Se arrivano più messaggi l'avviso è uno solo. Non compare per la posta che le regole spostano o segnano come letta, né per i mittenti bloccati. Lo spegni da File › Opzioni › Posta."],
      ['migliorato', "Passando con il mouse sull'icona vicino all'orologio vedi quanti messaggi hai da leggere."],
      ['corretto', "Cambiando ogni quanto controllare la posta dalle Opzioni, il nuovo intervallo vale subito e non solo dal riavvio."],
    ],
  },
  {
    versione: '1.5.0',
    data: '2026-12-20',
    titolo: 'Firme con formattazione, quante ne vuoi',
    voci: [
      ['nuovo', "**Firme**: una finestra per crearne quante ne vuoi, con carattere, dimensione, colore, allineamento, immagini e collegamenti. La apri da File › Informazioni o dal pulsante Firma mentre scrivi."],
      ['nuovo', "**Firma predefinita** per ogni account: una per i nuovi messaggi e una per risposte e inoltri."],
      ['nuovo', "**Biglietto da visita** e tre **modelli di firma** per partire già con i tuoi dati in ordine."],
      ['migliorato', "Il pulsante **Firma** apre un menu per cambiare o togliere la firma nel messaggio. Cambiando account nel campo Da cambia anche la firma, se non l'hai ritoccata."],
      ['migliorato', "La firma che avevi già passa da sola nell'elenco. Sopra la firma non c'è più la riga con i due trattini."],
      ['migliorato', "**Immagini nel testo**: con il clic destro ne scegli la larghezza."],
      ['corretto', "Chiudendo un messaggio nuovo ancora vuoto non si chiede più conferma."],
      ['corretto', "Modificando i server di un account resta la preferenza di scaricare solo le intestazioni."],
    ],
  },
  {
    versione: '1.4.1',
    data: '2026-12-18',
    titolo: 'Server giusti nella finestra account',
    voci: [
      ['corretto', "**Aggiungi account**: tornando indietro e scegliendo un altro tipo di casella, nei campi dei server non restano più quelli della casella di prima (per esempio i server Microsoft su una casella IMAP). I server scritti a mano restano."],
    ],
  },
  {
    versione: '1.4.0',
    data: '2026-12-11',
    titolo: 'Posta in arrivo evidenziata e nastro Visualizza completo',
    voci: [
      ['nuovo', "**Posta in arrivo evidenziata**: la Posta in arrivo si divide in Evidenziata (le persone) e Altro (newsletter e notifiche). Con il tasto destro sposti sempre un mittente in una delle due."],
      ['nuovo', "**Disposizione** con otto tessere: anche Stato contrassegno, Contrassegno: Data inizio, Contrassegno: Data di scadenza e Dimensioni."],
      ['nuovo', "**Apri in un'altra finestra** nel gruppo Finestra e la freccia per comprimere il nastro."],
      ['migliorato', "Nastro **Visualizza** con pulsanti grandi e testi interi; nelle finestre strette si compatta da solo un passo alla volta."],
      ['migliorato', "**Impostazioni conversazioni** è spento finché le conversazioni non sono attive."],
    ],
  },
  {
    versione: '1.3.1',
    data: '2026-12-04',
    titolo: 'Porta dei server leggibile',
    voci: [
      ['corretto', "**Impostazioni dei server**: il numero della porta IMAP e SMTP si vede mentre lo scrivi (le frecce coprivano il campo)."],
    ],
  },
  {
    versione: '1.3.0',
    data: '2026-12-04',
    titolo: 'Nastro Visualizza, conversazioni e Barra Da fare',
    voci: [
      ['nuovo', "**Nastro Visualizza a gruppi**: Visualizzazione corrente, Messaggi, Disposizione, Layout e Finestra, come nei programmi di posta classici."],
      ['nuovo', "**Mostra come conversazioni**: una riga per conversazione con il numero dei messaggi; aperta, mostra anche le tue risposte in Posta inviata."],
      ['nuovo', "**Visualizzazione Singola a colonne**: un clic sull'intestazione ordina, **Aggiungi colonne** sceglie quali colonne vedere e in che ordine."],
      ['nuovo', "**Barra Da fare**: a destra i messaggi da completare, divisi per scadenza. **Finestra promemoria** con le scadenze arrivate, da completare o posticipare."],
      ['nuovo', "**Anteprima messaggio** da 0 a 3 righe, **Riduci spaziatura**, nuovi ordini (A, Categorie, Contrassegno, Allegati), **Espandi/comprimi** i gruppi e **Chiudi tutti gli elementi**."],
      ['corretto', "Nel riquadro di lettura stretto l'avviso delle immagini bloccate non va più a capo lettera per lettera."],
    ],
  },
  {
    versione: '1.2.0',
    data: '2026-12-04',
    titolo: 'Invia/Ricevi, Posta in uscita e Offline',
    voci: [
      ['nuovo', "**Nastro Invia/Ricevi a gruppi**: Invia e ricevi, Download, Server e Preferenze, come nei programmi di posta classici."],
      ['nuovo', "**Offline**: si lavora sulla posta già scaricata. Letto, spostamenti ed eliminazioni arrivano al server quando torni online."],
      ['nuovo', "**Posta in uscita**: i messaggi scritti offline, o quando manca la rete, aspettano lì e partono con Invia tutti o con il prossimo Invia/Ricevi."],
      ['nuovo', "**Solo intestazioni**: per ogni account si può scaricare solo l'elenco dei messaggi; quelli segnati si scaricano con Elabora intestazioni contrassegnate."],
      ['nuovo', "**Aggiorna cartella**, **Mostra stato** con l'avanzamento di ogni account e **Annulla tutto**."],
    ],
  },
  {
    versione: '1.1.1',
    data: '2026-12-04',
    titolo: 'Menu del nastro Home',
    voci: [
      ['corretto', "**Le tendine del nastro Home si aprono di nuovo**: Nuovi elementi, Pulisci, Posta indesiderata, Altro, Sposta, Regole, Categorizza, Completa, Filtra posta e il menu delle azioni rapide si aprivano vuoti e invisibili."],
      ['migliorato', "**I pulsanti del nastro hanno un nome** anche per i lettori di schermo."],
    ],
  },
  {
    versione: '1.1.0',
    data: '2026-12-02',
    titolo: 'Nastro Home e posta organizzata',
    voci: [
      ['nuovo', "**Nastro Home a gruppi**, come nei programmi di posta classici: Nuovo, Elimina, Rispondi, Azioni rapide, Sposta, Categorie e Trova. Con la finestra stretta si compatta da solo."],
      ['nuovo', "**Ignora e Pulisci**: una conversazione ignorata finisce nel Cestino, anche con le risposte che arrivano dopo. Pulisci toglie i messaggi già citati per intero in una risposta."],
      ['nuovo', "**Blocca mittente**: la posta di un indirizzo o di un dominio va da sola in Posta indesiderata."],
      ['nuovo', "**Categorie colorate** sui messaggi e **Completa** con le scadenze: oggi, domani, questa settimana, settimana prossima."],
      ['nuovo', "**Regole** sulla posta in arrivo (sposta, categoria, letto, contrassegno…) e **azioni rapide** per fare più passi con un clic."],
      ['nuovo', "**Inoltra come allegato**: il messaggio originale intero allegato a un messaggio nuovo."],
      ['corretto', "**Da leggere/Letto** ora resta come lo scegli: il messaggio aperto non torna subito letto."],
    ],
  },
  {
    versione: '1.0.0',
    data: '2026-12-02',
    titolo: 'Prima versione',
    voci: [
      ['nuovo', "**Tutte le caselle in un'app**: Microsoft 365, Outlook.com, Gmail, Yahoo, iCloud, Aruba, Libero e qualsiasi casella IMAP. Si sceglie il tipo e DockPost trova da solo le impostazioni."],
      ['nuovo', "**Accesso Microsoft nel browser**, senza dare la password a DockPost. La posta parte anche dove l'SMTP è spento, come in molte aziende con Microsoft 365."],
      ['nuovo', "**Tre riquadri** come Outlook: cartelle con i Preferiti di tutte le caselle, elenco raggruppato per data e lettura accanto. Le immagini dal web si caricano solo se lo chiedi."],
      ['nuovo', "**Scrittura con l'editor completo**: grassetto, colori, elenchi, link, immagini, firma, priorità e conferma di lettura. Risposte e inoltri con il messaggio originale sotto."],
      ['nuovo', "**Ricerca veloce anche senza connessione**, nel testo dei messaggi: `da:`, `a:`, `oggetto:`, `ha:allegato`, `dopo:`. Le ricerche si salvano come cartelle."],
      ['nuovo', "**Suggerimenti dei destinatari** dalle persone a cui scrivi e che ti scrivono."],
      ['nuovo', "**Programma di posta di Windows**: i link per scrivere un'email dai siti e dagli altri programmi aprono DockPost. Se vuoi, parte con Windows nell'area di notifica."],
      ['nuovo', "**Salva, stampa ed esporta**: messaggi in .eml, tutti gli allegati in una cartella, stampa dal browser. Tema chiaro e scuro e un colore principale a scelta."],
      ['nuovo', "**La posta resta tua**: è salvata sul tuo computer e le password stanno nel Gestore credenziali di Windows. Statistiche anonime e segnalazioni degli errori solo se le scegli."],
    ],
  },
];

export const inArrivo = [
  { stato: 'programma', titolo: 'Calendario della casella aziendale', testo: 'Collegamento ai server che offrono il calendario con CalDAV.' },
  { stato: 'programma', titolo: 'Contatti', testo: 'Una rubrica unica per tutte le caselle, accanto alla posta.' },
  { stato: 'programma', titolo: 'Gmail senza password per le app', testo: "Accesso a Gmail con l'account Google nel browser, come per Microsoft." },
  { stato: 'programma', titolo: 'DockPost per Mac', testo: 'La stessa app anche su macOS.' },
  { stato: 'programma', titolo: 'Niente più avviso di Windows', testo: "Installer con firma digitale: al primo avvio SmartScreen non mostrerà più \"App non riconosciuta\"." },
];
