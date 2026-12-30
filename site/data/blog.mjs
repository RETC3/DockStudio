// Blog di DockStudio: https://getdockstudio.it/blog/ — un articolo per ogni pubblicazione, con quello che
// abbiamo fatto, cosa è migliorato e cosa è peggiorato (o non va ancora), detto onestamente.
//
// Per ogni nuova versione aggiungi un articolo IN CIMA a `articoli`:
//   slug       indirizzo dell'articolo: /blog/<slug>/ (minuscole, numeri e trattini)
//   data       AAAA-MM-GG
//   app        slug dell'app (screenlove, dockpdf, dockpost, dockspace...) oppure 'dockstudio' per il launcher
//   versione   la versione uscita (facoltativa: per esempio un articolo su una correzione del sito)
//   tipo       uscita · correzione · annuncio
//   titolo, sommario (una o due frasi: la usano l'elenco, l'anteprima dei link e il feed RSS)
//   fatto, meglio, peggio   elenchi brevi del bilancio; `peggio` può restare vuoto, ma solo se è vero
//   testo      il racconto. Paragrafi separati da una riga vuota, "## " per un titoletto, "- " per un elenco.
// Nei testi si possono usare **grassetto** e `tasti`.

export const articoli = [
  {
    slug: 'dockpost-1-15-0-ordine-finestre-annulla',
    data: '2026-12-30',
    app: 'dockpost',
    versione: '1.15.0',
    tipo: 'uscita',
    titolo: 'DockPost 1.15: i destinatari si riordinano, si copiano tra messaggi e si annullano',
    sommario: "Nell'articolo sulla 1.14 avevamo scritto tre cose che con i destinatari non si potevano fare. Ora si possono fare tutte e tre.",
    fatto: [
      "**Ordine dei destinatari** da cambiare trascinandoli nello stesso campo.",
      "**Copia da un messaggio a un altro**, trascinando tra due finestre di scrittura.",
      "**Ctrl+Z e Ctrl+Y** sulle modifiche ai destinatari.",
    ],
    meglio: [
      "Un destinatario tolto o spostato per sbaglio torna al suo posto con Ctrl+Z.",
      "Un clic seguito subito da un trascinamento non viene più preso per un doppio clic, come succedeva nella 1.14.",
    ],
    peggio: [
      "Tra due messaggi il destinatario si copia soltanto: per spostarlo va tolto a mano dal primo.",
      "Ctrl+Z sui destinatari funziona con il cursore in A, Cc o Ccn. Nel testo del messaggio annulla solo le modifiche al testo.",
    ],
    testo: `Con la 1.14 i destinatari sono diventati blocchetti da trascinare tra A, Cc e Ccn. Restavano fuori tre cose, e le avevamo elencate nell'articolo.

## L'ordine

Trascina un destinatario nello stesso campo: una riga colorata mostra dove finirà. Funziona anche passando da un campo all'altro, così va nel punto in cui lo lasci e non per forza in fondo.

## Da un messaggio all'altro

Con due messaggi aperti in due finestre, puoi trascinare un destinatario dall'una all'altra. Abbiamo scelto di copiarlo, non di spostarlo: così non sparisce per sbaglio da una mail che stai ancora scrivendo. Se nel campo c'è già, non viene aggiunto due volte.

## Annullare

Con il cursore in A, Cc o Ccn, \`Ctrl+Z\` annulla l'ultima modifica ai destinatari e \`Ctrl+Y\` la ripete. Uno spostamento o un elenco incollato si annullano in un colpo solo. Ogni messaggio ha i suoi passi.

## Come aggiornare

DockPost si aggiorna da solo, oppure puoi aprire DockStudio e premere **Aggiorna**.`,
  },
  {
    slug: 'dockpost-1-14-0-destinatari-da-trascinare',
    data: '2026-12-30',
    app: 'dockpost',
    versione: '1.14.0',
    tipo: 'uscita',
    titolo: 'DockPost 1.14: i destinatari si trascinano tra A, Cc e Ccn',
    sommario: "Rispondendo a tutti, spostare qualcuno da Cc ad A voleva dire cancellare l'indirizzo e riscriverlo. Ora lo prendi e lo trascini.",
    fatto: [
      "**Destinatari come blocchetti** in A, Cc e Ccn, da scegliere e trascinare.",
      "**Menu del tasto destro** per spostare, modificare, copiare e rimuovere.",
      "**Elenchi di indirizzi incollati** che diventano subito destinatari.",
    ],
    meglio: [
      "Spostare un destinatario richiede un gesto, e se ne possono spostare più di uno insieme.",
      "I nomi con la virgola, come «Rossi, Mario», non bloccano più l'invio di una risposta.",
    ],
    peggio: [
      "Dentro lo stesso campo l'ordine non si cambia trascinando.",
      "I destinatari non si trascinano da una finestra di scrittura a un'altra: si copiano e si incollano.",
      "Ctrl+Z non rimette un destinatario tolto per sbaglio.",
    ],
    testo: `Fino alla 1.13 i campi A, Cc e Ccn erano semplici righe di testo. Per spostare una persona da un campo all'altro bisognava cancellarne l'indirizzo e riscriverlo.

## Trascinare

Ogni indirizzo ora è un blocchetto. Lo prendi con il mouse e lo lasci sul campo che vuoi, o sul suo pulsante. Mentre trascini compare anche il Ccn, se era nascosto. \`Esc\` annulla.

Per spostare più persone insieme, sceglile con \`Ctrl+clic\` o \`Maiusc+clic\`. Chi preferisce il menu trova le stesse azioni con il tasto destro.

## Scrivere

Si scrive come prima, con i suggerimenti degli indirizzi già usati. Un indirizzo diventa un blocchetto quando scrivi virgola o punto e virgola, premi \`Invio\` o esci dal campo. Con un doppio clic torna testo e lo correggi; \`Canc\` toglie quelli scelti.

Puoi anche incollare un elenco, per esempio una colonna di Excel. Quello che non è un indirizzo resta scritto nel campo, così vedi cosa correggere.

## Come aggiornare

DockPost si aggiorna da solo, oppure puoi aprire DockStudio e premere **Aggiorna**.`,
  },
  {
    slug: 'dockpost-1-13-0-copia-formato-reti-a-consumo',
    data: '2026-12-29',
    app: 'dockpost',
    versione: '1.13.0',
    tipo: 'uscita',
    titolo: 'DockPost 1.13: Copia formato, Incolla valori e reti a consumo',
    sommario: "Due comandi per sistemare in fretta il testo dei messaggi, e una domanda prima di scaricare la posta con l'hotspot del telefono.",
    fatto: [
      "**Incolla valori**: solo il testo, senza la formattazione di partenza.",
      "**Copia formato**, per una selezione o per più selezioni di seguito.",
      "**La domanda sulle reti a consumo**, con la risposta ricordata e modificabile nelle Opzioni.",
    ],
    meglio: [
      "Un testo copiato da Excel o da una pagina web prende subito l'aspetto del tuo messaggio.",
      "Con l'hotspot del telefono decidi tu se la posta si scarica da sola.",
    ],
    peggio: [
      "La scelta vale per tutte le reti a consumo: non si può ancora decidere rete per rete.",
      "DockPost si fida di Windows: se una rete non è segnata come a consumo, la posta si scarica come sempre.",
      "Finché non rispondi alla domanda, su una rete a consumo la posta non arriva da sola.",
    ],
    testo: `Questa versione nasce da due richieste pratiche: scrivere messaggi ordinati senza perdere tempo, e non consumare i dati del telefono senza saperlo.

## Incolla valori

Copi una cella di Excel o una frase da una pagina web e nel messaggio arrivano anche caratteri e colori. Con **Incolla valori** arriva solo il testo, che prende il formato del punto in cui scrivi. È nella barra di scrittura, nel menu del tasto destro e su \`Ctrl+Maiusc+V\`. \`Ctrl+V\` continua a incollare con la formattazione.

## Copia formato

Seleziona il testo che ha già l'aspetto giusto, premi **Copia formato** e seleziona quello da cambiare. Con un doppio clic sul pulsante resta acceso per più selezioni, fino a \`Esc\`. Se selezioni un paragrafo intero passano anche allineamento, elenco e rientro.

## Le reti a consumo

Quando Windows segnala una connessione a consumo, DockPost chiede se scaricare lo stesso la posta. Ricorda la risposta, e puoi cambiarla in **File › Opzioni › Posta**.

Se scegli di non scaricare, in basso compare **Rete a consumo**. Puoi comunque inviare messaggi e premere **Invia/Ricevi** quando ti serve. Tornando su una rete normale, la posta riparte da sola.

## Come aggiornare

DockPost si aggiorna da solo, oppure puoi aprire DockStudio e premere **Aggiorna**.`,
  },
  {
    slug: 'dockpost-1-12-0-calendario-microsoft',
    data: '2026-12-28',
    app: 'dockpost',
    versione: '1.12.0',
    tipo: 'uscita',
    titolo: 'DockPost 1.12: il calendario Microsoft, nei due sensi',
    sommario: "Colleghi l'account e i tuoi appuntamenti online compaiono in DockPost. Quello che cambi qui cambia anche in Outlook, sul web e sul telefono.",
    fatto: [
      "**Collegamento al calendario Microsoft**, con il permesso dato nel browser.",
      "**Sincronizzazione nei due sensi**, circa ogni minuto o subito con Sincronizza.",
      "**Modifiche senza rete**, che partono quando torna la connessione.",
      "**Risposte agli inviti** registrate anche nel calendario online.",
    ],
    meglio: [
      "Accettare un invito aggiorna anche il calendario online: nella 1.11 restava indietro.",
      "Prima di spostare o eliminare una riunione con altre persone, DockPost ricorda che saranno avvisate.",
    ],
    peggio: [
      "Con un account di lavoro o di scuola Microsoft può chiedere l'approvazione dell'amministratore. Finché non arriva, il calendario non si collega; la posta continua a funzionare.",
      "I calendari diversi da quello principale si aggiornano meno spesso: con Sincronizza si leggono subito.",
      "Le note degli appuntamenti online si salvano come testo semplice.",
      "Mancano ancora gli inviti ad altre persone, le riunioni Teams, i calendari condivisi dai colleghi e il calendario delle caselle aziendali non Microsoft.",
    ],
    testo: `Nella 1.11 il calendario di DockPost stava solo sul computer. Ora può mostrare anche quello del tuo account Microsoft, e modificarlo.

## Come si collega

Apri il Calendario con \`Ctrl+2\` e premi **Collega Microsoft**. Si apre il browser per chiederti il permesso. Se rispondi no, la posta funziona come prima. I calendari dell'account compaiono sotto il suo indirizzo; quelli in sola lettura, come le festività, si possono solo guardare.

## Come si aggiorna

DockPost controlla circa ogni minuto, e **Sincronizza** lo fa subito. Gli appuntamenti nuovi nascono nel calendario Microsoft, ma puoi scegliere quello del computer.

Senza connessione puoi lavorare lo stesso: le modifiche aspettano e partono dopo. Se nel frattempo lo stesso appuntamento è cambiato online, resta la versione online e un avviso ti dice quale, così puoi rifare la modifica se serve.

## Le riunioni

Quando rispondi a un invito dalla mail si aggiorna anche il calendario online, senza doppioni. Se sposti o elimini una riunione che hai organizzato tu, Microsoft avvisa gli invitati: DockPost te lo ricorda prima.

## Se cambi idea

Dal menu accanto all'indirizzo scegli **Scollega calendario**: gli appuntamenti spariscono da DockPost e online resta tutto com'è.

## Come aggiornare

DockPost si aggiorna da solo, oppure puoi aprire DockStudio e premere **Aggiorna**.`,
  },
  {
    slug: 'dockpost-1-11-0-calendario',
    data: '2026-12-24',
    app: 'dockpost',
    versione: '1.11.0',
    tipo: 'uscita',
    titolo: 'DockPost 1.11: arriva il calendario',
    sommario: "Appuntamenti, promemoria e inviti da accettare direttamente nella mail. Per ora il calendario sta sul tuo computer: Microsoft e le caselle aziendali arriveranno dopo.",
    fatto: [
      "**Calendario** con viste giorno, settimana lavorativa, settimana e mese.",
      "**Inviti nelle mail** con Accetta, Forse e Rifiuta.",
      "**Promemoria sul desktop**, anche a finestra chiusa.",
      "**Importazione ed esportazione** dei file .ics.",
    ],
    meglio: [
      "Prima un invito era solo un allegato: ora si legge e si risponde dalla mail.",
      "Le sovrapposizioni con altri appuntamenti si vedono prima di accettare.",
    ],
    peggio: [
      "Il calendario non si sincronizza ancora con Microsoft né con il server della casella aziendale. Con una casella Microsoft la risposta arriva all'organizzatore, ma il calendario online non si aggiorna.",
      "Non si possono ancora invitare altre persone.",
      "Nelle serie si modifica un solo appuntamento oppure tutti: manca «questo e i successivi».",
      "Le risposte agli inviti le abbiamo controllate con dati di prova, non ancora con un organizzatore vero su Outlook o Gmail. Se una risposta non arriva, segnalacelo.",
    ],
    testo: `Con questa versione DockPost ha un calendario accanto alla posta. Si apre dall'icona in basso a sinistra o con \`Ctrl+2\`; \`Ctrl+1\` riporta alla posta.

## Gli appuntamenti

Un doppio clic su un'ora crea un appuntamento. Per spostarlo si trascina, per allungarlo si tira il bordo in basso, e \`Ctrl+Z\` annulla l'ultima modifica. Gli appuntamenti possono ripetersi: quando ne cambi uno, DockPost chiede se vale solo per quello o per tutta la serie.

## Gli inviti

Quando arriva un invito, in cima alla mail trovi data e ora, luogo, organizzatore e gli impegni che si sovrappongono. Rispondi con **Accetta**, **Forse** o **Rifiuta**, e puoi scegliere di non mandare la risposta. Se l'organizzatore sposta la riunione vedi com'era prima; se la annulla, decidi tu quando toglierla dal calendario.

## I promemoria

L'avviso compare sul desktop e resta finché non rispondi: puoi aprire l'appuntamento, posticipare o ignorare. Funziona anche a finestra chiusa, finché DockPost è attivo vicino all'orologio.

## Portare qui il calendario di Outlook

In Outlook salva il calendario come file .ics, poi in DockPost scegli **Importa file .ics**. Se ripeti l'importazione, gli appuntamenti si aggiornano senza raddoppiare.

## Come aggiornare

DockPost si aggiorna da solo, oppure puoi aprire DockStudio e premere **Aggiorna**.`,
  },
  {
    slug: 'dockpost-1-10-0-meno-clic',
    data: '2026-12-23',
    app: 'dockpost',
    versione: '1.10.0',
    tipo: 'uscita',
    titolo: 'DockPost 1.10: meno clic per le cose di ogni giorno',
    sommario: "Segnare una mail come letta, spostarla nella cartella solita, modificare un PDF allegato: ora si fa con un clic.",
    fatto: [
      "**Letto e da leggere con un clic** sul simbolo a sinistra della mail, o con `Ctrl+Q`.",
      "**Un'opzione** per non segnare lette le mail quando le selezioni.",
      "**Riquadro delle cartelle frequenti** accanto a Sposta.",
      "**Modifica PDF**: gli allegati PDF si aprono in DockPDF.",
    ],
    meglio: [
      "Dopo aver spostato, archiviato o eliminato una sola mail viene scelta la successiva.",
      "Nelle finestre strette la barra Home si compatta meglio.",
    ],
    peggio: [
      "Il riquadro delle cartelle all'inizio è vuoto: si riempie con i tuoi spostamenti. Nelle finestre molto strette non c'è, e le stesse cartelle stanno in cima al menu Sposta.",
      "Il PDF modificato non torna da solo nella mail: per rispedirlo va allegato a un messaggio nuovo.",
    ],
    testo: `Questa versione nasce dall'uso quotidiano: piccoli gesti che si ripetono decine di volte al giorno e che chiedevano un clic di troppo.

## Letta o da leggere

Il cerchio con le iniziali, a sinistra di ogni mail, ora è un pulsante: un clic la segna letta, un altro la rimette da leggere, senza aprirla. \`Ctrl+Q\` fa lo stesso sulle mail scelte. Se usi «da leggere» come promemoria, in **File › Opzioni › Posta** puoi spegnere **Segna come letto il messaggio selezionato**: decidi sempre tu.

## Le cartelle di sempre

Accanto a **Sposta** c'è un riquadro con le tre cartelle in cui sposti di più, diverse per ogni account. Contano gli spostamenti dal menu, dal riquadro e quelli fatti trascinando. Il conteggio resta sul tuo computer.

## I PDF allegati

Se la mail ha un PDF allegato, in Home compare **Modifica PDF**. Il file si apre in DockPDF su una copia, in Documenti › DockPost, e l'originale nella mail non cambia. Se DockPDF non è installato, DockPost chiede prima di scaricarlo.

## Come aggiornare

DockPost si aggiorna da solo, oppure puoi aprire DockStudio e premere **Aggiorna**.`,
  },
  {
    slug: 'dockpost-1-9-2-errore-di-accesso-spiegato',
    data: '2026-12-23',
    app: 'dockpost',
    versione: '1.9.2',
    tipo: 'uscita',
    titolo: "DockPost 1.9.2: «password sbagliata» non basta",
    sommario: "Se un account non si collega, DockPost dice quale server ha rifiutato l'accesso e che cosa ha risposto.",
    fatto: [
      "**Errore di accesso spiegato**: ricezione o invio, nome utente usato e risposta del server.",
      "**Occhio nel campo password**, per rileggere quello che si è scritto.",
    ],
    meglio: [
      "Se la ricezione funziona e l'invio no, DockPost lo dice: nome utente e password vanno bene per la ricezione.",
      "I nomi dei server si leggono meglio e la finestra scorre da sola fino all'errore.",
    ],
    peggio: [
      "La risposta del server è mostrata così com'è: spesso è in inglese e a volte dice poco.",
    ],
    testo: `Una casella di posta usa due server: uno per ricevere (IMAP) e uno per inviare (SMTP). Quando si aggiunge un account DockPost li prova tutti e due. Finora, se uno dei due rifiutava l'accesso, la frase era sempre la stessa: «Il server non ha accettato nome utente o password». Anche quando la password era giusta.

## Che cosa si legge adesso

DockPost scrive quale server ha rifiutato, con quale nome utente, e riporta la sua risposta. Lì spesso c'è il motivo vero: casella sospesa, accesso dai programmi di posta spento, troppi tentativi.

## Se un account non si collega

- Rileggi la password con l'occhio nel campo.
- Prova la stessa password nella webmail del tuo provider.
- Se lì funziona, chiedi al provider qual è il nome utente e se IMAP e SMTP sono attivi per la tua casella.

## Come aggiornare

DockPost si aggiorna da solo, oppure puoi aprire DockStudio e premere **Aggiorna**.`,
  },
  {
    slug: 'dockpost-1-9-1-icona-area-di-notifica',
    data: '2026-12-23',
    app: 'dockpost',
    versione: '1.9.1',
    tipo: 'uscita',
    titolo: "DockPost 1.9.1: l'icona che mancava",
    sommario: "A finestra chiusa DockPost restava attivo, ma senza icona vicino all'orologio. Ora c'è, con il numero dei messaggi da leggere.",
    fatto: [
      "**L'icona nell'area di notifica** compare quando DockPost è attivo, anche a finestra chiusa.",
      "**Il numero dei messaggi da leggere** è su quell'icona.",
    ],
    meglio: [
      "Con un clic sull'icona si riapre la finestra; con il tasto destro si sincronizza la posta o si esce.",
      "Un controllo automatico in più verifica che l'icona sia registrata, prima di ogni uscita.",
    ],
    peggio: [
      "Windows può mettere l'icona tra quelle nascoste, dietro la freccia accanto all'orologio: per averla sempre in vista va trascinata sulla barra.",
    ],
    testo: `Dalla 1.6.0 DockPost resta attivo quando chiudi la finestra, così la posta continua ad arrivare. Doveva restare anche la sua icona vicino all'orologio, ma non compariva.

## Che cosa era successo

È stato un errore nostro. DockPost preparava l'icona ma non la registrava, quindi Windows non la mostrava. Per lo stesso motivo, a finestra chiusa non si vedeva il numero dei messaggi da leggere.

## Se non la vedi

Windows 10 e 11 mettono spesso le icone nuove dietro la freccia accanto all'orologio. Aprila e trascina l'icona di DockPost sulla barra: da quel momento resta in vista.

## Come aggiornare

DockPost si aggiorna da solo, oppure puoi aprire DockStudio e premere **Aggiorna**.`,
  },
  {
    slug: 'dockpost-1-9-0-importa-esporta-pst',
    data: '2026-12-23',
    app: 'dockpost',
    versione: '1.9.0',
    tipo: 'uscita',
    titolo: 'DockPost 1.9.0: i vecchi PST entrano, la posta vecchia esce',
    sommario: "DockPost importa i file di dati di Outlook ed esporta la posta in un PST, lasciando le mail dove sono oppure eliminandole dal server dopo averle controllate.",
    fatto: [
      "**Esportazione in un file PST**, scegliendo account, cartelle e periodo.",
      "**Esporta ed elimina definitivamente**, per liberare spazio sul server.",
      "**Importazione di un file PST** in un archivio che sta solo sul computer.",
    ],
    meglio: [
      "Prima di proporti di eliminare, DockPost rilegge il file con un programma diverso da quello che l'ha scritto e confronta ogni mail con l'originale.",
      "Se una mail non risulta identica, resta sul server.",
      "Importando due volte lo stesso file non si creano doppioni.",
    ],
    peggio: [
      "Si importa solo la posta: calendario, contatti e attività restano fuori.",
      "I PST di Outlook 2002 e precedenti non si aprono.",
      "Si esportano le mail già sincronizzate: per quelle più vecchie va prima allargato il periodo.",
      "L'eliminazione l'abbiamo provata con un server di prova: comincia con una cartella piccola e poco importante.",
    ],
    testo: `Chi arriva da Outlook ha spesso un file .pst con anni di posta. E chi ha la casella quasi piena vorrebbe togliere le mail vecchie senza perderle. Ora DockPost fa tutte e due le cose, da **File › Apri ed esporta**.

## Esportare

Scegli l'account, le cartelle e il periodo: tutta la posta, o solo quella più vecchia di 6 mesi, 1, 2, 3 o 5 anni. Poi decidi che cosa fare delle mail:

- **Esporta e lascia le mail dove sono**: il PST è una copia.
- **Esporta ed elimina definitivamente**: le mail restano solo nel PST.

## Come si elimina senza perdere niente

Scritto il file, DockPost lo riapre e cerca ogni mail: intestazioni, testo, nome e contenuto di ogni allegato. Poi ti dice quante ne ha ritrovate e chiede conferma con il numero esatto. Al momento di eliminare controlla anche che sul server ci sia ancora la stessa mail.

Le mail eliminate non passano dal Cestino e non si possono recuperare dal server. Conserva il PST e fanne una copia.

## Importare

Scegli il file e le cartelle che ti servono. Le mail vanno in un archivio con il nome che vuoi, in fondo all'elenco delle cartelle, con la scritta «solo sul computer». Il file PST viene solo letto e sul server non viene caricato niente.

Le mail di un archivio si cercano e si leggono come le altre. Se rispondi, parte dal tuo account.

## Come aggiornare

DockPost si aggiorna da solo, oppure puoi aprire DockStudio e premere **Aggiorna**.`,
  },
  {
    slug: 'dockpassword-0-3-0-genera-password',
    data: '2026-12-23',
    app: 'dockpassword',
    versione: '0.3.0',
    tipo: 'uscita',
    titolo: 'DockPassword 0.3: password su misura per ogni sito',
    sommario: "Un sito vuole al massimo 12 caratteri, un altro niente simboli? Con Genera password scegli lunghezza e caratteri e copi la password con un clic.",
    fatto: [
      "Il pulsante **Genera password**, in alto nella tabella, apre una finestra dedicata. Si apre anche con `Ctrl+G`.",
      "**Lunghezza** da 4 a 64 caratteri con un cursore, e quattro caselle: maiuscole, minuscole, numeri e simboli.",
      "Una barra della **sicurezza**: Debole, Media, Buona o Forte.",
      "**Copia password** con un clic: dopo 30 secondi la password sparisce dagli appunti.",
    ],
    meglio: [
      "Ogni modifica crea subito una password nuova, con almeno un carattere per ogni tipo scelto.",
      "Restano esclusi i caratteri che si confondono, come O e 0 o l e 1.",
    ],
    peggio: [
      "La password generata non si salva da sola: incollala nel sito, poi aggiungila alla tabella.",
      "Le scelte di lunghezza e caratteri si azzerano quando riavvii DockPassword.",
    ],
    testo: `Ogni sito ha le sue regole per le password. Ora le rispetti senza pensarci: apri **Genera password**, regoli lunghezza e caratteri e copi.

## Come aggiornare

Premi **Aggiorna** nella tabella quando compare, oppure aggiorna da DockStudio.`,
  },
  {
    slug: 'dockpost-1-8-7-trascinare-mail-periodo',
    data: '2026-12-23',
    app: 'dockpost',
    versione: '1.8.7',
    tipo: 'uscita',
    titolo: 'DockPost 1.8.7: prendi la mail e mettila nella cartella',
    sommario: "Le mail si spostano trascinandole con il mouse, e aggiungendo un account si sceglie quanta posta scaricare: da 30 giorni a tutta.",
    fatto: [
      "**Trascinare le mail nelle cartelle**, una sola o tutte quelle scelte con Maiusc e Ctrl.",
      "**Posta da sincronizzare** quando si aggiunge un account: 30 giorni, 90 giorni, 1, 2 o 3 anni, oppure tutta.",
    ],
    meglio: [
      "Accanto al puntatore si legge dove finirà la mail, prima di lasciarla.",
      "Una mail da leggere resta da leggere anche se la trascini.",
      "Nelle cartelle con più di 5.000 messaggi ora arriva tutta la posta del periodo scelto.",
    ],
    peggio: [
      "Le mail si spostano solo tra cartelle dello stesso account.",
      "Trascinando una conversazione chiusa si sposta solo il messaggio più recente.",
      "Con 2 o 3 anni di posta il primo scaricamento dura di più e occupa più spazio sul disco.",
      "Il trascinamento l'abbiamo provato sulla nostra casella di prova: comincia con una mail poco importante.",
    ],
    testo: `Nell'articolo sulla 1.8.6 avevamo scritto che i messaggi non si potevano ancora trascinare in una cartella. Adesso si può.

## Trascinare

Prendi una mail dall'elenco e portala su una cartella a sinistra. La cartella si colora e accanto al puntatore leggi «Sposta in» con il suo nome. Se ti serve una sottocartella, fermati un attimo su quella chiusa: si apre da sola. Con Esc annulli.

Se hai scelto più messaggi, trascinane uno qualsiasi: si spostano tutti.

Per distinguere il clic dal trascinamento, ora una mail si apre quando rilasci il pulsante del mouse e non quando lo premi.

## Quanta posta scaricare

Finora un account nuovo partiva sempre con gli ultimi 90 giorni. Ora lo scegli mentre lo aggiungi, alla voce **Posta da sincronizzare**. Se non tocchi niente restano 90 giorni.

Per gli account che hai già, la stessa scelta è in **File › Info**. Allungando il periodo DockPost comincia subito a scaricare la posta più vecchia, un po' a ogni sincronizzazione. Accorciandolo, quella già scaricata resta.

## Come aggiornare

DockPost si aggiorna da solo, oppure puoi aprire DockStudio e premere **Aggiorna**.`,
  },
  {
    slug: 'dockpost-1-8-6-piu-messaggi-alla-volta',
    data: '2026-12-23',
    app: 'dockpost',
    versione: '1.8.6',
    tipo: 'uscita',
    titolo: 'DockPost 1.8.6: dieci mail, un clic',
    sommario: "Con Maiusc e Ctrl si scelgono più messaggi insieme, e si eliminano, spostano o segnano come letti in una volta sola.",
    fatto: [
      "**Maiusc+clic** per scegliere tutti i messaggi dal primo al secondo clic.",
      "**Ctrl+clic** per aggiungerne o toglierne uno, **Ctrl+A** per prenderli tutti.",
      "**Comandi su tutti i messaggi scelti**: elimina, archivia, sposta, letto, categorie, scadenze e azioni rapide.",
    ],
    meglio: [
      "Eliminare o spostare tanti messaggi della stessa cartella chiede al server una volta sola, non una per messaggio.",
      "Scegliere più messaggi non li segna come letti: a destra si vede quanti sono.",
      "La scelta resta anche se nel frattempo arriva posta nuova.",
    ],
    peggio: [
      "Messaggi di account diversi non si possono spostare insieme in una cartella.",
      "Nella vista per conversazioni, su una conversazione chiusa i comandi valgono solo per il messaggio più recente.",
      "Non si possono ancora trascinare i messaggi in una cartella.",
      "L'abbiamo provata sulla nostra casella di prova: la prima volta comincia con pochi messaggi poco importanti.",
    ],
    testo: `Fino a ieri in DockPost si sceglieva un messaggio alla volta. Per svuotare una settimana di newsletter bisognava eliminarle una per una.

## Maiusc, Ctrl, Ctrl+A

Clicca il primo messaggio, tieni premuto Maiusc e clicca l'ultimo: DockPost sceglie tutti quelli in mezzo. Se sbagli il punto finale, rifai Maiusc+clic: si riparte sempre dal primo. Con Ctrl+clic aggiungi o togli un messaggio alla volta.

## Un comando per tutti

Elimina, Archivia, Sposta, Letto, Categorizza e gli altri comandi valgono per tutti i messaggi scelti. Rispondi, Inoltra e Apri in una finestra si spengono, perché hanno senso per un messaggio solo.

Se tra quelli scelti ce n'è almeno uno da leggere, il comando Da leggere/Letto li segna tutti come letti.

## Come aggiornare

DockPost si aggiorna da solo, oppure puoi aprire DockStudio e premere **Aggiorna**.`,
  },
  {
    slug: 'dockpost-1-8-5-destinatari-ora-di-arrivo',
    data: '2026-12-23',
    app: 'dockpost',
    versione: '1.8.5',
    tipo: 'uscita',
    titolo: 'DockPost 1.8.5: quaranta destinatari, una riga',
    sommario: "Le mail mandate a molte persone non iniziano più con un muro di indirizzi, e l'ora di arrivo è sempre in vista.",
    fatto: [
      "**Destinatari su una riga**, con «più altri N» per aprire e chiudere l'elenco completo.",
      "**Data e ora di arrivo** in alto a destra, sotto i pulsanti di risposta.",
    ],
    meglio: [
      "I nomi visibili cambiano con la larghezza del riquadro.",
      "Un elenco aperto molto lungo scorre al suo interno, e il messaggio resta sullo schermo.",
      "Passando sulla data si vedono sia l'ora di invio sia quella di arrivo.",
    ],
    peggio: [
      "L'elenco dei messaggi mostra ancora l'ora di invio: può esserci qualche minuto di differenza con quella nel messaggio.",
      "Per vedere gli indirizzi bisogna aprire l'elenco, anche con un destinatario solo.",
    ],
    testo: `Una comunicazione mandata a tutto l'ufficio poteva occupare mezzo riquadro solo con i destinatari: nome e indirizzo di ognuno, uno dopo l'altro, prima di arrivare al testo.

## Una riga sola

Ora DockPost mostra i nomi che stanno su una riga e poi quanti ne restano, per esempio «più altri 34». Un clic apre l'elenco completo, diviso tra A e Cc e con gli indirizzi; **Mostra meno** lo richiude. Ogni nuovo messaggio si apre con l'elenco chiuso.

## Quando è arrivata

La data è passata in alto a destra, dove si trova subito, e indica quando la mail è arrivata al tuo server. Se il server non lo dice, come per i messaggi inviati, resta l'ora in cui è stata scritta.

## Come aggiornare

DockPost si aggiorna da solo, oppure puoi aprire DockStudio e premere **Aggiorna**.`,
  },
  {
    slug: 'dockpost-1-8-4-tabelle-allegati-cartelle',
    data: '2026-12-23',
    app: 'dockpost',
    versione: '1.8.4',
    tipo: 'uscita',
    titolo: 'DockPost 1.8.4: i report si leggono come sono stati scritti',
    sommario: "Le mail con tabelle e colori si vedono come le ha pensate chi le ha mandate, compaiono gli allegati che prima mancavano e le sottocartelle si aprono e si chiudono.",
    fatto: [
      "**Tabelle nei messaggi** con colonne, sfondi, bordi, celle unite, colori e dimensioni del testo.",
      "**Allegati non dichiarati**: i file mandati da alcuni programmi di report ora compaiono, con la graffetta nell'elenco.",
      "**Freccetta sulle cartelle** per aprire e chiudere le sottocartelle.",
    ],
    meglio: [
      "Una tabella più larga del riquadro scorre in orizzontale, e il resto del messaggio resta fermo.",
      "Con il tema scuro gli sfondi chiari si scuriscono e il testo resta leggibile.",
      "Una cartella chiusa è in grassetto se nelle sottocartelle c'è posta da leggere.",
      "L'elenco delle cartelle non torna più in cima quando arriva la posta.",
    ],
    peggio: [
      "Non si può selezionare e copiare una tabella intera: per ora si copia il testo di una cella alla volta.",
      "Il carattere resta quello di DockPost, non quello scelto dal mittente, e le immagini di sfondo non si vedono.",
      "La prima sincronizzazione dopo l'aggiornamento può durare un po' di più, perché ricontrolla gli allegati della posta già scaricata.",
      "Abbiamo provato con messaggi costruiti da noi: se una mail non viene come dovrebbe, scrivici.",
    ],
    testo: `DockPost legge i messaggi con prudenza: non esegue niente di quello che contengono e non scarica immagini senza chiedere. Fino alla 1.8.3, però, questa prudenza buttava via anche le tabelle: ogni cella finiva su una riga a sé, senza colori. Un avviso di backup o un report di vendite diventava un elenco di numeri senza senso.

## Tabelle e colori

Ora DockPost disegna le tabelle con le loro colonne, i bordi, gli sfondi e le celle unite, e rispetta colori e dimensioni del testo. I messaggi restano al sicuro come prima: non si esegue niente e le immagini su internet si scaricano solo se lo chiedi.

Se una tabella è più larga del riquadro, le colonne si stringono fin dove possono e poi la tabella scorre in orizzontale.

## Gli allegati che mancavano

Ogni file in una mail può portare la dichiarazione «sono un allegato». Molti programmi che mandano report in automatico non la mettono, e DockPost ignorava quei file. Ora basta che il file abbia un nome. La graffetta compare anche sui messaggi già scaricati, dopo la prima sincronizzazione.

## Le cartelle

Le cartelle che ne contengono altre hanno una freccetta. All'inizio sono chiuse, e DockPost ricorda quelle che apri. Funzionano anche i tasti freccia destra e sinistra.

## Come aggiornare

DockPost si aggiorna da solo, oppure puoi aprire DockStudio e premere **Aggiorna**. Se una mail non si vede bene, scrivici a info@getdockstudio.it raccontandoci cosa manca.`,
  },
  {
    slug: 'dockpost-1-8-posta-istantanea-bozze-numero-da-leggere',
    data: '2026-12-22',
    app: 'dockpost',
    versione: '1.8.2',
    tipo: 'uscita',
    titolo: 'DockPost 1.8: la posta arriva appena arriva',
    sommario: "Il server avvisa DockPost appena arriva un messaggio, i thread si leggono, le bozze si riprendono come in Outlook e il numero dei messaggi da leggere compare sulle icone. In più un logo nuovo, con la mascotte.",
    fatto: [
      "**Posta istantanea**: DockPost resta collegato alla Posta in arrivo e il server lo avvisa appena arriva un messaggio, anche a finestra chiusa.",
      "**Thread leggibili**: ogni messaggio precedente in una risposta comincia con una riga e un riquadro con Da, Inviato, A e Oggetto.",
      "**Bozze da continuare** direttamente nel riquadro di lettura, con testo, immagini, allegati e destinatari com'erano; passando a un altro messaggio si salvano da sole.",
      "**Numero dei messaggi da leggere** in un cerchio rosso sull'icona vicino all'orologio e sul pulsante nella barra delle applicazioni.",
      "**Incolla** con il tasto destro e con un pulsante nelle Firme; quando scrivi un messaggio, Incolla porta anche formattazione e immagini.",
      "**Logo nuovo**: la mascotte di DockStudio spunta dalla busta.",
    ],
    meglio: [
      "Con i server che non sanno avvisare, DockPost controlla la Posta in arrivo ogni 30 secondi; il controllo completo si può fare ogni minuto.",
      "Se la connessione cade, DockPost si ricollega da solo.",
      "L'avviso della posta nuova resta in basso a destra: a volte compariva a metà schermo.",
      "Le bozze salvate da Outlook non mostrano più la data «lunedì 1 gennaio 0001».",
      "Se gli appunti non rispondono DockPost non resta fermo, e se non c'è niente da incollare lo dice.",
    ],
    peggio: [
      "Restare collegati alla Posta in arrivo tiene aperta una connessione in più per ogni account. Se il tuo provider ne permette poche, spegni «Ricevi la posta appena arriva» in File › Opzioni.",
      "Le immagini di una firma copiata dal nuovo Outlook a volte stanno su server Microsoft che chiedono l'accesso: in quel caso arriva il testo senza il logo.",
      "Mancano ancora calendario, contatti, l'accesso a Gmail con l'account Google e la firma digitale dell'installer.",
    ],
    testo: `La 1.8 è uscita in tre passi nella stessa giornata: 1.8.0, 1.8.1 e 1.8.2. L'obiettivo era uno: usare DockPost come si usa Outlook, senza dover pensare a quando arriva la posta.

## La posta arriva subito

Prima DockPost controllava la posta a intervalli: ogni cinque minuti, per esempio. Ora resta collegato alla Posta in arrivo di ogni account e aspetta che sia il server a dirgli «è arrivato qualcosa». È lo stesso modo in cui Outlook lavora con Exchange, e vale anche quando la finestra è chiusa e DockPost è nell'area di notifica.

Non tutti i server sanno avvisare: con quelli DockPost guarda la Posta in arrivo ogni 30 secondi. Le altre cartelle si controllano con il giro completo, che ora puoi fare anche ogni minuto.

## Dove finisce un messaggio e comincia l'altro

Nei messaggi con tante risposte non si capiva dove finiva uno e cominciava l'altro. Ora ogni messaggio precedente comincia con una riga colorata e un riquadro con mittente, data, destinatari e oggetto. Funziona con le risposte di Outlook, Gmail e Apple Mail e con «Messaggio originale».

## Le bozze

Scegliendo una bozza nella cartella **Bozze** prima la leggevi soltanto. Ora si apre nel riquadro di lettura pronta da continuare, come in Outlook. Se passi a un altro messaggio si salva da sola. Nell'elenco le bozze hanno **[Bozza]** in rosso e i destinatari al posto del mittente.

## Quanti messaggi hai da leggere

Sull'icona vicino all'orologio e sul pulsante di DockPost nella barra delle applicazioni c'è un cerchio rosso con il numero dei messaggi da leggere nella Posta in arrivo. Oltre 99 diventa «99+».

## Incolla

Nelle Firme c'è il pulsante **Incolla**, e in tutti gli editor il tasto destro apre **Taglia, Copia, Incolla e Seleziona tutto**. Quando scrivi un messaggio, Incolla ora porta anche caratteri, colori, link e immagini, come succedeva già nelle Firme.

## Come aggiornare

DockPost si aggiorna da solo; puoi anche aprire DockStudio e premere **Aggiorna**, oppure scaricarlo dalla sua pagina. Se la posta non arriva subito con il tuo provider, scrivici a info@getdockstudio.it dicendoci quale usi.`,
  },
  {
    slug: 'dockpost-1-7-stato-invio-finestra-messaggio-firme',
    data: '2026-12-22',
    app: 'dockpost',
    versione: '1.7.1',
    tipo: 'uscita',
    titolo: 'DockPost 1.7: vedi cosa succede quando premi Invia/Ricevi',
    sommario: "La finestra Stato invio/ricezione mostra cosa fa ogni account, i messaggi aperti a parte hanno il loro nastro e la firma si incolla direttamente da una mail, logo compreso.",
    fatto: [
      '**Stato invio/ricezione**: con Invia/Ricevi si apre una finestra con le attività di ogni account, la barra di avanzamento e la scheda **Errori**.',
      '**Annulla attività** ferma un solo account, **Annulla tutto** li ferma tutti.',
      "**Finestra del messaggio** (Apri in un'altra finestra) con la barra File e Messaggio e il suo nastro: Elimina, Archivia, Rispondi, Azioni rapide, Sposta, Categorie.",
      '**Rispondi, Rispondi a tutti e Inoltra accanto al mittente**, nel riquadro di lettura e nella finestra del messaggio.',
      '**Firme incollate**: copi la firma da una tua mail e la incolli con `Ctrl+V`, con caratteri, colori, link e immagini.',
    ],
    meglio: [
      'A fine giro la finestra di stato si chiude da sola; se qualcosa va storto resta aperta sulla scheda Errori e dice quale account e perché.',
      "Una firma con il logo a sinistra e il testo a destra resta così, con la riga verticale, sia nell'editor sia nella mail che parte.",
      'Eliminato, archiviato o spostato un messaggio, la sua finestra si chiude da sola.',
      'La vecchia finestra «Mostra stato» mostrava dei codici al posto delle scritte: ora è sostituita da quella nuova.',
    ],
    peggio: [
      "Le firme incollate e la finestra di stato hanno superato i nostri controlli automatici, ma non le abbiamo ancora provate con molte caselle e firme vere: se qualcosa non arriva com'era, scrivici.",
      'La linea orizzontale che alcune firme hanno sotto non si incolla: l\'editor non ha ancora le righe.',
      'Incollare con la formattazione funziona solo nelle Firme: quando scrivi un messaggio, Incolla prende ancora il testo semplice.',
      'Mancano ancora calendario, contatti, l\'accesso a Gmail con l\'account Google e la firma digitale dell\'installer.',
    ],
    testo: `Con la 1.7 DockPost fa vedere meglio cosa succede: quando scarica la posta, quando apri un messaggio a parte e quando prepari la firma. Qui raccontiamo insieme la 1.7.0 e la 1.7.1, uscite lo stesso giorno.

## Lo stato di Invia/Ricevi

Prima, premendo **Invia/Ricevi**, la posta arrivava ma non si capiva a che punto fosse. Ora si apre la finestra **Stato invio/ricezione**: in alto quante attività sono finite, sotto una riga per ogni account con cosa sta facendo e quanto manca. Prima si collega, poi manda le modifiche e la Posta in uscita, poi controlla le cartelle e la posta nuova.

Se un account è lento puoi fermare solo quello con **Annulla attività**, e gli altri continuano. Se qualcosa non va, la scheda **Errori** dice quale account e perché. Se non vuoi vederla, spunta **Non visualizzare questa finestra durante l'invio o la ricezione**.

## Un messaggio nella sua finestra

**Apri in un'altra finestra** mostrava solo il testo. Ora la finestra ha la sua barra con **File** (Salva con nome, Salva allegati, Stampa) e **Messaggio**, con il nastro dei comandi che servono su quel messaggio. Accanto al mittente ci sono **Rispondi**, **Rispondi a tutti**, **Inoltra** e «⋯», gli stessi che ora trovi anche nel riquadro di lettura.

Funzionano anche le scorciatoie: \`Ctrl+R\` per rispondere, \`Ctrl+Maiusc+R\` per rispondere a tutti, \`Ctrl+F\` per inoltrare, \`Canc\` per eliminare ed \`Esc\` per chiudere.

## La firma che hai già

Molti hanno già una firma curata, con il logo dell'azienda, e rifarla da capo è noioso. Ora basta aprire una mail che hai mandato, copiare la firma e incollarla in **Firme**. Arrivano caratteri, dimensioni, colori, grassetto, link e immagini; le immagini che stanno su internet si scaricano una volta sola e poi restano dentro la firma.

Se il logo è a sinistra e il testo a destra, resta così. Con il clic destro sull'immagine scegli se il testo va sotto, accanto o accanto con una riga verticale in mezzo.

## Come aggiornare

Apri DockStudio e premi **Aggiorna**, oppure scarica DockPost dalla sua pagina. Se una firma incollata non viene come l'originale, scrivici a info@getdockstudio.it: ci aiuta vedere com'era.`,
  },
  {
    slug: 'dockpost-1-6-sempre-attivo-avviso-posta-nuova',
    data: '2026-12-22',
    app: 'dockpost',
    versione: '1.6.0',
    tipo: 'uscita',
    titolo: 'DockPost 1.6: resta attivo anche a finestra chiusa',
    sommario: "Chiudendo la finestra DockPost si sposta vicino all'orologio e continua a ricevere la posta. Quando arriva un messaggio te lo dice un avviso in basso a destra.",
    fatto: [
      "**Resta attivo a finestra chiusa**: DockPost va nell'area di notifica e continua a controllare la posta.",
      "**Esci** nella pagina File e nel menu dell'icona, per chiuderlo davvero.",
      "**Avviso sul desktop** per la posta nuova, con mittente, oggetto e inizio del testo; un clic apre il messaggio.",
    ],
    meglio: [
      "Se arrivano più messaggi insieme l'avviso è uno solo.",
      "L'avviso non compare per la posta che le regole spostano o segnano come letta, né per i mittenti bloccati.",
      "Passando il mouse sull'icona vicino all'orologio vedi quanti messaggi hai da leggere.",
      "Il nuovo intervallo di controllo scelto nelle Opzioni vale subito, senza riavviare.",
    ],
    peggio: [
      "Chi era abituato a chiudere DockPost con la X ora lo trova ancora acceso: se preferisci il comportamento di prima, lo spegni da File › Opzioni.",
      "In questa versione la posta si controllava ancora a intervalli: è diventata istantanea con la 1.8.",
    ],
    testo: `Fino alla 1.5, chiudere la finestra di DockPost voleva dire chiudere il programma: la posta arrivava solo quando lo riaprivi. Con la 1.6 DockPost si comporta come Outlook e come le app di posta del telefono: resta acceso in silenzio e ti avvisa.

## Vicino all'orologio

Quando chiudi la finestra, DockPost si sposta nell'area di notifica, accanto all'orologio di Windows. Da lì continua a sincronizzare gli account. Un clic sull'icona riapre la finestra; il menu dell'icona ha anche **Invia/Ricevi** ed **Esci**.

Se lo avvii con Windows, parte direttamente lì, senza aprire la finestra.

## L'avviso della posta nuova

Quando arriva un messaggio compare un avviso in basso a destra con mittente, oggetto e le prime parole. Un clic lo apre. Se ne arrivano tanti insieme vedi un avviso solo. L'avviso non compare se la finestra di DockPost è già davanti a te, e lo puoi spegnere da **File › Opzioni › Posta**.

## Come aggiornare

DockPost si aggiorna da solo, oppure puoi aprire DockStudio e premere **Aggiorna**.`,
  },
  {
    slug: 'dockpassword-0-2-1-ordina-le-colonne',
    data: '2026-12-22',
    app: 'dockpassword',
    versione: '0.2.1',
    tipo: 'uscita',
    titolo: 'DockPassword 0.2.1: la tabella in ordine con un clic',
    sommario: "Clicca su Titolo, Utente o Note e le password si mettono in ordine alfabetico. Un secondo clic le ordina al contrario.",
    fatto: [
      "Le intestazioni **Titolo**, **Utente** e **Note** ordinano la tabella in ordine alfabetico.",
      'Un secondo clic ordina **al contrario**; una freccia accanto all\'intestazione indica colonna e verso.',
    ],
    meglio: [
      'Le celle vuote restano in fondo, in tutti e due i versi.',
      "L'ordine scelto resta anche se chiudi e riapri la tabella.",
    ],
    peggio: [
      "La colonna Password non si ordina: le password sono nascoste, e ordinarle non aiuta a trovarle.",
      "Quando riavvii DockPassword si torna all'ordine per titolo.",
    ],
    testo: `Con tante password, a volte serve trovarle per utente, per esempio tutte quelle con la stessa email. Ora basta un clic sull'intestazione della colonna.

## Come aggiornare

Premi **Aggiorna** nella tabella quando compare, oppure aggiorna da DockStudio.`,
  },
  {
    slug: 'dockpassword-0-2-0-profili',
    data: '2026-12-22',
    app: 'dockpassword',
    versione: '0.2.0',
    tipo: 'uscita',
    titolo: 'DockPassword 0.2: le password di lavoro separate da quelle di casa',
    sommario: "Con i profili tieni elenchi di password separati, e con un comando svuoti un elenco in un colpo, con Annulla se cambi idea.",
    fatto: [
      'I **profili**: elenchi separati, ognuno nel suo archivio cifrato. Li scegli dal pulsante accanto alla mascotte.',
      "**Elimina tutto l'elenco**, nel menu Altro, con conferma e **Annulla**.",
      'Le password che avevi sono nel profilo **Personale**, senza spostare nulla.',
    ],
    meglio: [
      'Se un salvataggio non riesce, DockPassword non cambia profilo e non elimina nulla.',
      "Se l'elenco dei profili si rovina, DockPassword ritrova i profili dai loro file.",
    ],
    peggio: [
      'I profili servono a tenere in ordine, non a nascondere: chi usa il tuo account di Windows li vede tutti. Lo sblocco con una password o con Windows Hello è ancora in programma.',
    ],
    testo: `Molti tengono insieme le password di lavoro e quelle di casa, e dopo un po' la tabella diventa lunga. Con DockPassword 0.2 le separi in profili.

## Come si usa

In alto nella tabella, accanto alla mascotte, c'è il nome del profilo aperto. Un clic mostra gli altri profili e i comandi per crearne uno nuovo, rinominarlo o eliminarlo. La mascotte riapre sempre l'ultimo profilo che hai usato.

Per ricominciare da zero c'è **Elimina tutto l'elenco**, nel menu Altro. Prima ti chiede conferma e ti ricorda che puoi esportare una copia. Subito dopo puoi ancora premere **Annulla**.

## Come aggiornare

Premi **Aggiorna** nella tabella quando compare, oppure aggiorna da DockStudio. Le tue password restano dove sono.`,
  },
  {
    slug: 'dockpost-1-5-firme',
    data: '2026-12-20',
    app: 'dockpost',
    versione: '1.5.0',
    tipo: 'uscita',
    titolo: 'DockPost 1.5: le firme, quante ne vuoi',
    sommario: "Una finestra per creare le firme con caratteri, colori, immagini e link, una firma predefinita per ogni account e un biglietto da visita per partire con i tuoi dati in ordine.",
    fatto: [
      "**Firme**: una finestra per crearne quante ne vuoi, con carattere, dimensione, colore, allineamento, immagini e collegamenti.",
      "**Firma predefinita** per ogni account, una per i messaggi nuovi e una per risposte e inoltri.",
      "**Biglietto da visita** e tre **modelli** per partire già con nome, ruolo, telefono e sito.",
      "Il pulsante **Firma** mentre scrivi apre un menu per cambiare o togliere la firma.",
    ],
    meglio: [
      "Cambiando account nel campo Da cambia anche la firma, se non l'hai ritoccata.",
      "La firma che avevi già passa da sola nell'elenco, e sopra la firma non c'è più la riga con i due trattini.",
      "Con il clic destro su un'immagine nel testo ne scegli la larghezza.",
      "Chiudendo un messaggio nuovo ancora vuoto non si chiede più conferma.",
    ],
    peggio: [
      "In questa versione, incollando una firma da Outlook arrivava solo il testo, senza formattazione: lo abbiamo sistemato con la 1.7.1.",
      "Mancano gli elementi decorativi e il biglietto da visita in formato .vcf, che arriverà con i contatti.",
    ],
    testo: `Una mail di lavoro senza firma sembra scritta di fretta. Con la 1.5 DockPost ha le firme come le conosci da Outlook: una finestra dove prepararle e un posto dove scegliere quale usare.

## La finestra Firme

La apri da **File › Informazioni** o dal pulsante **Firma** mentre scrivi. A sinistra l'elenco delle tue firme, a destra l'editor con carattere, dimensione, grassetto, colore, allineamento, immagini e link. Sotto scegli, per ogni account, la firma dei messaggi nuovi e quella delle risposte e degli inoltri.

Se non sai da dove cominciare, **Biglietto da visita** prepara nome, ruolo, azienda, telefono e sito, e i tre modelli li dispongono in modi diversi.

## Mentre scrivi

La firma si mette da sola in fondo al messaggio. Il pulsante **Firma** apre un menu per cambiarla o toglierla. Se cambi account nel campo **Da**, cambia anche la firma, a meno che tu non l'abbia già ritoccata.

## Come aggiornare

DockPost si aggiorna da solo, oppure puoi aprire DockStudio e premere **Aggiorna**.`,
  },
  {
    slug: 'dockstudio-0-2-1-aggiorna-dockpassword',
    data: '2026-12-20',
    app: 'dockstudio',
    versione: '0.2.1',
    tipo: 'uscita',
    titolo: 'DockStudio ora aggiorna DockPassword senza farti chiudere nulla',
    sommario: "DockPassword resta sempre aperta con la sua mascotte. Il launcher ora la chiude, la aggiorna e la riapre da solo.",
    fatto: [
      "DockPassword si chiude da sola quando premi **Aggiorna** in DockStudio.",
      "Alla fine si riapre da sola: la mascotte torna al suo posto.",
      "L'icona di DockPassword nell'elenco delle app.",
    ],
    meglio: [
      "Se l'aggiornamento non riesce, DockPassword torna comunque aperta con la versione che avevi.",
    ],
    peggio: [
      "DockPDF si chiude da solo ma dopo l'aggiornamento va riaperto a mano.",
      'ScreenLove, DockSpace e DockPost non sanno ancora chiudersi da sole: se sono aperte, DockStudio ti chiede di farlo.',
    ],
    testo: `DockPassword è la prima app della suite pensata per restare sempre aperta. Con la versione precedente, per aggiornarla da DockStudio avresti dovuto prima chiuderla dalla mascotte.

Ora ci pensa DockStudio: le chiede di chiudersi, e lei salva quello che stavi scrivendo. Poi la aggiorna e la riapre.

## Come aggiornare

Apri DockStudio e aggiorna il launcher quando te lo propone, oppure scaricalo dalla sua pagina.`,
  },
  {
    slug: 'dockpassword-0-1-0-la-mascotte-delle-password',
    data: '2026-12-20',
    app: 'dockpassword',
    versione: '0.1.0',
    tipo: 'uscita',
    titolo: 'DockPassword: le password a un clic, con una mascotte che le custodisce',
    sommario: "Una mascotte sul desktop, un clic e si apre una tabella con titolo, utente, password e note. È la prima versione di DockPassword, e abbiamo provato a farla semplicissima.",
    fatto: [
      'Una **mascotte** sempre sul desktop: un clic apre le password, un altro le chiude.',
      'Una tabella sola con **titolo, utente, password e note**, e un campo Cerca.',
      'Copia con un clic, password nuove con **Genera**, importazione dal browser.',
      'Archivio **cifrato** sul tuo computer, senza account e senza server.',
    ],
    meglio: [
      'La password copiata sparisce dagli appunti dopo 30 secondi e non entra nella cronologia di Windows.',
      "Se l'archivio si rovina, DockPassword riprende da solo la copia precedente.",
    ],
    peggio: [
      "Non c'è ancora una password principale: chi usa il tuo account di Windows già aperto può vedere l'archivio.",
      "L'archivio si apre solo su questo computer e con questo account. Per cambiare computer, o per una copia di sicurezza, serve l'esportazione in CSV, che non è protetta.",
      'DockPassword non compila da solo i campi nei siti: si copia e si incolla.',
      "L'installer non ha ancora la firma digitale, quindi Windows può mostrare un avviso.",
    ],
    testo: `Chi tiene le password in un foglio o in un file di testo di solito sa che esistono i gestori di password. Li ha provati e li ha trovati complicati. DockPassword parte da lì: deve essere facile quanto quel foglio, ma cifrato.

## Un clic sulla mascotte

Sul desktop c'è la nostra nuova mascotte: la D di DockStudio, con gli occhi e una chiave in mano. La trascini dove vuoi. Se ci fai clic si apre la tabella, con quattro colonne: titolo, utente, password e note. Scrivi due lettere in **Cerca**, fai clic sulla password ed è copiata.

Per cambiare qualcosa scrivi nella riga, e si salva da sola. Se elimini una voce per sbaglio, **Annulla** la rimette al suo posto.

## Portare qui le password del browser

Nelle impostazioni del browser, alla voce Password, scegli Esporta. Poi, in DockPassword, apri **Altro** e importa il file. Alla fine elimina quel file: chiunque lo apra può leggerlo.

## Come sono protette

L'archivio è cifrato con la protezione di Windows legata al tuo account: copiato su un altro computer, il file non si apre. DockPassword va su internet solo per cercare aggiornamenti e, se lo scegli tu, per inviare statistiche anonime e segnalazioni degli errori. Le password non partono mai.

Per ora non chiediamo una password per aprire la tabella. È una scelta di semplicità, e ha un limite: se lasci il computer acceso e sbloccato, chi si siede al tuo posto può aprirla. Quando ti allontani, blocca Windows con \`Win\` + \`L\`. Lo sblocco è tra le prossime cose in programma.

## Provala

Si scarica dalla pagina di DockPassword, oppure si installa da DockStudio. Se qualcosa ti sembra ancora complicato, scrivici a info@getdockstudio.it: è proprio quello che vogliamo sapere.`,
  },
  {
    slug: 'dockpost-1-4-1-server-giusti',
    data: '2026-12-18',
    app: 'dockpost',
    versione: '1.4.1',
    tipo: 'correzione',
    titolo: 'DockPost 1.4.1: i server giusti quando aggiungi un account',
    sommario: "Tornando indietro nella finestra Aggiungi account, i campi dei server restavano quelli della casella scelta prima. Ora si azzerano.",
    fatto: [
      "Nella finestra **Aggiungi account**, cambiando tipo di casella i server messi in automatico per quella di prima non restano più nei campi.",
    ],
    meglio: [
      "I server che hai scritto a mano restano dove li hai messi.",
    ],
    peggio: [],
    testo: `Una correzione piccola, ma di quelle che fanno perdere tempo. Se in **Aggiungi account** sceglievi prima Outlook, poi tornavi indietro e sceglievi una casella IMAP, nei campi dei server restavano quelli di Microsoft. L'account non si collegava e non era chiaro perché.

Ora, quando cambi tipo di casella, i server messi da DockPost si tolgono e si cercano quelli giusti per il nuovo indirizzo. Se invece li hai scritti tu, restano.

DockPost si aggiorna da solo, oppure puoi aprire DockStudio e premere **Aggiorna**.`,
  },
  {
    slug: 'dockpost-1-4-0-posta-in-ordine',
    data: '2026-12-12',
    app: 'dockpost',
    versione: '1.4.0',
    tipo: 'uscita',
    titolo: 'DockPost 1.4: le persone da una parte, le newsletter dall\'altra',
    sommario: "In dieci giorni DockPost è passato dalla 1.0 alla 1.4: Posta in arrivo evidenziata, conversazioni, lavoro offline, regole e una Barra Da fare con le scadenze.",
    fatto: [
      '**Posta in arrivo evidenziata**: le persone in Evidenziata, newsletter e notifiche in Altro.',
      'Conversazioni, elenco a colonne e **Barra Da fare** con i messaggi da completare.',
      '**Offline** e **Posta in uscita**: leggi, sposti e scrivi anche senza rete.',
      'Regole, categorie colorate, azioni rapide, Ignora, Pulisci e Blocca mittente.',
    ],
    meglio: [
      'I nastri Home, Invia/Ricevi e Visualizza hanno i comandi divisi in gruppi, e nelle finestre strette Home e Visualizza si compattano da soli.',
      "L'elenco si ordina anche per destinatario, categoria, allegati e scadenza del contrassegno.",
      'Il numero della porta IMAP e SMTP si vede mentre lo scrivi: prima le frecce coprivano il campo.',
    ],
    peggio: [
      'Nella 1.1.0 i menu del nastro Home si aprivano invisibili. Li abbiamo corretti due giorni dopo, con la 1.1.1.',
      "L'Offline ha superato i nostri controlli automatici, ma non l'abbiamo ancora provato a fondo con caselle vere.",
      "Evidenziata e Altro si basano soprattutto sull'indirizzo: un negozio che ti scrive da `info@` finisce in Altro finché non lo sposti tu.",
      "Mancano ancora calendario, contatti, l'accesso a Gmail con l'account Google e la firma digitale dell'installer.",
    ],
    testo: `La 1.0 di DockPost è uscita il 2 dicembre e sapeva leggere, scrivere e cercare. Da allora abbiamo lavorato su quello che viene dopo: tenere in ordine la posta che arriva. Qui raccontiamo insieme tutte le versioni dalla 1.1 alla 1.4.

## Prima le persone

Con **Mostra Posta in arrivo evidenziata**, nella scheda Visualizza, la Posta in arrivo si divide in due. In **Evidenziata** restano i messaggi delle persone, quelli contrassegnati e quelli a cui hai risposto. In **Altro** vanno newsletter, notifiche e indirizzi automatici come \`noreply\`.

Se hai già scritto a un indirizzo, i suoi messaggi restano in Evidenziata. Quando DockPost sbaglia, con il tasto destro scegli **Sposta sempre in Evidenziata** o **Sposta sempre in Altro**, e per quel mittente vale la tua scelta. La divisione avviene sul tuo computer ed è spenta finché non la accendi.

## Il filo del discorso

**Mostra come conversazioni** riunisce i messaggi dello stesso scambio in una riga sola, con le tue risposte prese da Posta inviata. Se preferisci una tabella, la visualizzazione **Singola** mostra le colonne che scegli tu e si ordina con un clic sull'intestazione.

## Le cose da fare

Un messaggio può avere una scadenza: oggi, domani, questa settimana o la prossima. La **Barra Da fare** li raccoglie a destra, divisi per scadenza, e la **Finestra promemoria** ti mostra quelli scaduti o in scadenza oggi.

Al resto pensano le **regole**, che sistemano la posta appena arriva, e le **azioni rapide**, che fanno più passi con un clic.

## Anche senza rete

Con **Offline** lavori sulla posta già scaricata. I messaggi che scrivi aspettano in **Posta in uscita**; spostamenti ed eliminazioni arrivano al server quando torni online. È la parte più delicata di queste versioni: se usi DockPost in viaggio, raccontaci come si comporta.

## Come aggiornare

Apri DockStudio e premi **Aggiorna**, oppure scarica DockPost dalla sua pagina. Se un mittente finisce dalla parte sbagliata o qualcosa non torna, scrivici a info@getdockstudio.it.`,
  },
  {
    slug: 'dockstudio-0-2-0-aggiornamenti-subito',
    data: '2026-12-02',
    app: 'dockstudio',
    versione: '0.2.0',
    tipo: 'uscita',
    titolo: 'DockStudio ti avvisa appena esce un aggiornamento',
    sommario: "Il launcher cerca le nuove versioni all'avvio e poi ogni ora, e te lo dice con un avviso in basso a destra, come quello delle email.",
    fatto: [
      "Controllo degli aggiornamenti all'avvio, anche quando DockStudio parte con Windows nell'area di notifica.",
      'Poi un controllo ogni ora, finché DockStudio resta aperto.',
      "Un avviso in basso a destra, sopra l'orologio, con **Aggiorna** e **Dopo**.",
    ],
    meglio: [
      "Prima DockStudio controllava al massimo una volta al giorno: una correzione poteva aspettare fino a 20 ore. Ora arriva entro un'ora.",
      "L'avviso compare una volta sola per ogni versione e non ti toglie il primo piano mentre lavori.",
    ],
    peggio: [
      "L'avviso è di DockStudio, non di Windows: non resta nel Centro notifiche. Se lo chiudi, l'aggiornamento resta nella finestra di DockStudio.",
      'Chi ha la 0.1.0 riceve questa versione ancora con il vecchio ritmo, quindi entro un giorno.',
    ],
    testo: `Finora DockStudio cercava le nuove versioni delle app al massimo una volta ogni 20 ore, e lo faceva in silenzio: l'aggiornamento c'era, ma lo scoprivi solo aprendo la finestra.

Con la 0.2.0 il controllo parte appena DockStudio si avvia, anche quando resta solo nell'area di notifica, e poi si ripete ogni ora. Quando trova una versione nuova mostra un piccolo avviso in basso a destra, come quello delle email in arrivo.

## Cosa fa l'avviso

- **Aggiorna** installa subito tutte le nuove versioni, una dopo l'altra.
- **Dopo** lo chiude: l'aggiornamento resta nella finestra di DockStudio.
- Un clic sull'avviso apre DockStudio.

Si chiude da solo dopo qualche secondo e resta aperto se ci passi sopra con il mouse. Non compare se la finestra di DockStudio è già davanti a te, perché lì c'è già il pulsante **Aggiorna**.

Le statistiche d'uso, se le hai scelte, partono ancora al massimo una volta al giorno: controllare più spesso gli aggiornamenti non vuol dire mandare più dati.`,
  },
  {
    slug: 'screenlove-download-incompleto',
    data: '2026-12-02',
    app: 'screenlove',
    tipo: 'correzione',
    titolo: "L'aggiornamento di ScreenLove si fermava: cosa è successo",
    sommario: 'Passando alla 0.7.0 qualcuno ha visto "Download incompleto". Il problema era sul nostro sito, non sul tuo computer: ora è corretto.',
    fatto: [
      'Trovata la causa: un vecchio processo automatico di pubblicazione, rimasto acceso, rimetteva sul sito un installer sbagliato subito dopo quello giusto.',
      "Tolto quel processo e rimessi online i file giusti della 0.7.0, controllati uno per uno con l'impronta.",
    ],
    meglio: [
      "Il controllo dell'impronta ha fatto il suo lavoro: ScreenLove ha rifiutato il file sbagliato e non ha installato niente di diverso da quello che abbiamo pubblicato.",
      'Il problema non può più ripetersi alle prossime versioni.',
    ],
    peggio: [
      "Per due giorni l'aggiornamento dalla 0.6.0 alla 0.7.0 non è andato a buon fine.",
      'Era già successo con la 0.6.0 il 21 novembre: allora avevamo corretto i file ma non trovato la causa.',
    ],
    testo: `Se aggiornando ScreenLove hai visto **Download incompleto**, adesso basta premere **Riprova**: l'aggiornamento va a buon fine.

## Cosa è successo

Quando pubblichiamo una versione, l'installer viene caricato sul sito insieme alla sua impronta, una specie di codice che cambia se cambia anche un solo byte del file. Un vecchio processo automatico, che usavamo prima di spostare tutto su DockStudio, era rimasto acceso: a ogni nuova versione ripartiva da solo e rimetteva sul sito un installer compilato dal codice vecchio, sopra quello giusto.

ScreenLove, prima di installare un aggiornamento, controlla dimensione e impronta del file scaricato. Le due cose non tornavano, quindi si è fermato e ha mostrato l'errore invece di installare il file sbagliato.

## Cosa abbiamo fatto

- Spento per sempre il vecchio processo.
- Rimessi online i file giusti della 0.7.0 e svuotata la cache, così nessuno riceve più la copia sbagliata.
- Riscaricati tutti i file dal sito e confrontate le impronte con quelle pubblicate.

Ci dispiace per il fastidio. Se qualcosa non va ancora, scrivici a info@getdockstudio.it.`,
  },
  {
    slug: 'dockpost-1-0-0',
    data: '2026-12-02',
    app: 'dockpost',
    versione: '1.0.0',
    tipo: 'uscita',
    titolo: 'Esce DockPost 1.0: tutta la tua posta, sul tuo computer',
    sommario: "Il programma di posta della suite: tutte le caselle in un'app sola, con la posta salvata sul computer e la ricerca che funziona anche senza internet.",
    fatto: [
      "Tutte le caselle in un'app: Microsoft 365, Outlook.com, Gmail, Yahoo, iCloud, Aruba, Libero e qualsiasi casella IMAP.",
      'Tre riquadri come Outlook, scrittura con grassetto, colori, elenchi, immagini e firma.',
      "Accesso Microsoft dal browser, senza dare la password a DockPost.",
      'Ricerca veloce anche offline, con ricerche salvate come cartelle.',
    ],
    meglio: [
      'La posta è salvata sul tuo computer e le password stanno nel Gestore credenziali di Windows.',
      "Le immagini dal web si caricano solo se lo chiedi: i pixel che spiano l'apertura restano fuori.",
    ],
    peggio: [
      'Per ora solo posta: calendario e contatti arriveranno più avanti.',
      'Gmail chiede ancora una password per le app; l\'accesso con l\'account Google è in programma.',
      "L'installer non ha ancora la firma digitale: al primo avvio Windows mostra \"App non riconosciuta\".",
    ],
    testo: `DockPost è la quarta app della suite ed è il programma di posta che volevamo: tutte le caselle in un posto solo, veloce, e con la posta che resta sul tuo computer invece che sul server di qualcun altro.

## Come si usa

Scegli il tipo di casella e DockPost trova da solo le impostazioni. Con Microsoft 365 e Outlook.com accedi dal browser, come sul sito di Microsoft, e DockPost non vede mai la tua password. La posta parte anche dove l'invio classico è spento, come in molte aziende.

La finestra è divisa in tre: cartelle con i **Preferiti** di tutte le caselle, l'elenco dei messaggi raggruppato per data e la lettura accanto. Rispondi e scrivi nello stesso riquadro, con l'editor completo.

## La ricerca

DockPost cerca nel testo dei messaggi già salvati, quindi funziona anche senza connessione. Puoi scrivere \`da:\`, \`a:\`, \`oggetto:\`, \`ha:allegato\` o \`dopo:\` per restringere, e salvare una ricerca come cartella.

DockPost è nuovo: se lo provi, raccontaci come va. Stiamo cercando beta tester per un programma di posta libero e open source.`,
  },
  {
    slug: 'dockpdf-0-2-0-lettore',
    data: '2026-12-01',
    app: 'dockpdf',
    versione: '0.2.0',
    tipo: 'uscita',
    titolo: 'DockPDF diventa un vero lettore di PDF',
    sommario: 'Schede, commenti veri del PDF, modifica avanzata, moduli, firma e oscuramento: tutto quello che serve per leggere e lavorare sui PDF, sul tuo computer.',
    fatto: [
      'Lettore con le schede, ricerca, miniature, segnalibri, una o due pagine e stampa.',
      'Commenti veri del PDF: note, evidenziatore, timbri, penna e forme, leggibili in tutti i lettori.',
      'Modifica di testo e immagini già presenti, link, intestazione, filigrana, sfondo e ritaglio.',
      'Moduli da preparare e compilare, firma digitale, oscuramento e pulizia delle informazioni nascoste.',
    ],
    meglio: [
      "La 0.1.0 era una cassetta di strumenti: ora DockPDF si apre come un lettore, con la modifica attorno.",
      "**Oscura** toglie davvero dal file il testo e i pezzi di immagine sotto la zona, non mette solo un riquadro nero sopra.",
    ],
    peggio: [
      'La modifica del testo non funziona ancora sulle pagine ruotate.',
      'In alcuni PDF il testo dentro elementi raggruppati non si toglie con Oscura: resta coperto, ma è ancora nel file.',
      'Niente conversioni verso Word e gli altri formati: arriveranno con DockConvert.',
    ],
    testo: `Con la 0.2.0 abbiamo rifatto DockPDF da capo intorno a un'idea semplice: prima di tutto si legge, poi si lavora sul documento.

## Leggere

Più PDF aperti insieme nelle schede, la ricerca nel testo, le miniature, i segnalibri e gli allegati di lato. Una o due pagine, scorrimento continuo, modalità lettura e schermo intero.

## Commentare e modificare

I commenti sono quelli veri del formato PDF: chi apre il file con un altro programma li vede uguali. Nella modalità **Modifica** sposti e sostituisci il testo e le immagini che ci sono già, aggiungi link, numeri di pagina, filigrana e sfondo.

## Moduli, firma e protezione

**Rileva i campi** trova da solo le righe da riempire di un modulo stampato. Puoi firmare con la firma disegnata o con un ID digitale, anche creato da DockPDF. **Oscura** cerca anche e-mail, telefoni, codici fiscali e IBAN e li toglie tutti insieme.

Le pagine ruotate e i PDF con il testo raggruppato hanno ancora dei limiti, li trovi qui sopra: ci stiamo lavorando.`,
  },
  {
    slug: 'screenlove-0-7-0-trascrizione',
    data: '2026-11-30',
    app: 'screenlove',
    versione: '0.7.0',
    tipo: 'uscita',
    titolo: 'ScreenLove trascrive le tue riunioni, senza mandare l\'audio a nessuno',
    sommario: "Dal video registrato ScreenLove ricava il testo di quello che si dice, frase per frase con il minuto. Tutto sul tuo computer, anche senza internet.",
    fatto: [
      '**Trascrivi audio**: il parlato del video diventa testo, frase per frase con il minuto.',
      "**Estrai audio**: salva solo l'audio di un video in MP3, M4A o WAV.",
      'Tre modelli tra cui scegliere, lingua automatica o scelta da te.',
    ],
    meglio: [
      "La trascrizione avviene sul computer: l'audio della riunione non va a nessun servizio esterno.",
      'Dopo il primo download funziona anche senza internet, senza account e senza minuti contati.',
    ],
    peggio: [
      'La prima trascrizione scarica il modello di riconoscimento: 190 MB con Small, fino a 570 MB con Large.',
      'Sui computer meno potenti il modello più preciso è lento: per questo di base usiamo Small.',
      "Nei primi due giorni l'aggiornamento dalla 0.6.0 si fermava con \"Download incompleto\". Lo spieghiamo in un articolo a parte.",
    ],
    testo: `Registrare una riunione con ScreenLove era già facile: \`Ctrl+Alt+R\`, e insieme allo schermo vengono registrate le voci degli altri e il tuo microfono. Con la 0.7.0 il video diventa anche testo.

## Come funziona

Clic destro sul video nella finestra delle catture, poi **Trascrivi audio**. ScreenLove estrae l'audio e lo passa a un modello di riconoscimento del parlato che gira sul tuo computer. Le frasi compaiono una dopo l'altra, ognuna con il minuto in cui è stata detta.

Un clic su una frase la copia. **Copia tutto** e **Salva TXT** ti danno il testo intero, con o senza i tempi, per il verbale o per gli appunti.

## Perché sul computer

Le parole di una riunione sono spesso le più riservate di un'azienda. Gli strumenti che trascrivono online mandano l'audio su un server, spesso con un bot che entra nella chiamata. Qui no: l'audio non lascia il computer.

Prima di registrare una riunione, avvisa chi partecipa.`,
  },
];
