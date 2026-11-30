// Novità di ScreenLove: unica fonte per la pagina https://screenlove.it/novita e per le note delle
// release su GitHub (scripts/novita-notes.mjs, usato dal workflow Release).
//
// Prima di pubblicare una versione, aggiungila IN CIMA a `versioni`. Ogni voce ha un tipo:
//   nuovo · migliorato · corretto
// Nel testo si possono usare **grassetto** e `tasti` (per esempio `Ctrl+Stamp`).
//
// `inArrivo` è l'elenco di quello che stiamo preparando. Stato:
//   sviluppo (ci stiamo lavorando) · programma (in programma per le prossime versioni)
// Quando una novità esce, toglila da qui e mettila nella versione.

export const versioni = [
  {
    versione: '0.7.0',
    data: '2026-11-30',
    titolo: 'Audio e trascrizione dei video',
    voci: [
      ['nuovo', "**Trascrivi audio**: dal video registrato ScreenLove ricava il testo di quello che si dice, frase per frase con il minuto. Clic su una frase per copiarla, **Copia tutto** o **Salva TXT**. Clic destro sul video nella finestra delle catture, oppure **Altro ▾**."],
      ['nuovo', "La trascrizione avviene sul tuo computer: l'audio non viene inviato a nessuno. La prima volta si scarica il modello di riconoscimento (Small, 190 MB; anche Base, più veloce, o Large v3 Turbo, più preciso), poi funziona senza internet. Lingua automatica o scelta da te."],
      ['nuovo', "**Estrai audio**: salva solo l'audio di un video in MP3, M4A o WAV."],
    ],
  },
  {
    versione: '0.6.0',
    data: '2026-11-21',
    titolo: 'Scegli tu cosa condividere',
    voci: [
      ['nuovo', "**Aiutaci a migliorare ScreenLove**: all'installazione, o al primo avvio dopo l'aggiornamento, scegli se inviare **statistiche d'uso anonime** e **segnalazioni degli errori**. Le caselle partono vuote: senza la tua scelta non si invia nulla. Le tue catture e i tuoi file restano sempre sul computer."],
      ['nuovo', "Segnalazioni degli errori, se le scegli: quando qualcosa va storto arriva solo il tipo di errore e il punto del codice, senza nomi di file né dati personali, così possiamo correggerlo."],
      ['migliorato', "Statistiche anonime solo se le scegli: fino alla 0.5.0 erano attive finché non si spegnevano. Ora comprendono anche il tempo di utilizzo. Si cambiano in **Impostazioni → Aggiornamenti**."],
      ['migliorato', "Motore rinnovato: ScreenLove passa a .NET 10 e salva le immagini modificate con il nuovo motore grafico che useranno tutte le app DockStudio, anche su Mac."],
    ],
  },
  {
    versione: '0.5.0',
    data: '2026-11-19',
    titolo: 'Copia e salva al volo',
    voci: [
      ['nuovo', 'Tasti **Copia** e **Salva con nome** su ogni cattura della finestra delle catture: copi negli appunti con un clic, oppure salvi una copia dove vuoi, anche in un altro formato (PNG, JPG o BMP).'],
      ['nuovo', "Anteprima grande: un pannello a destra mostra la cattura selezionata, con dimensioni e data. Doppio clic per aprirla. Si attiva in **Impostazioni → Finestra delle catture**."],
    ],
  },
  {
    versione: '0.4.0',
    data: '2026-11-18',
    titolo: 'Editor con le maniglie',
    voci: [
      ['nuovo', "Ritaglio con le maniglie: premi **Ritaglia** e trascina angoli e lati della cornice, come nelle foto dello smartphone. Conferma con `Invio` o con **Applica ritaglio**, annulla con `Esc`."],
      ['nuovo', 'Annotazioni modificabili: rettangoli, ellissi, evidenziatori, sfocature, spotlight e frecce si ridimensionano con le maniglie. Con `Maiusc` le forme mantengono le proporzioni e le frecce si allineano ogni 45°.'],
      ['migliorato', "Più spotlight nella stessa immagine: il resto si scurisce una volta sola, non di più a ogni spotlight."],
      ['nuovo', 'Scegli lo schermo: con più monitor, la cattura dello schermo intero chiede quale prendere, oppure **Tutti gli schermi**. Si può disattivare in **Impostazioni → Cattura**.'],
      ['migliorato', "Doppio clic sull'icona con ScreenLove già attivo nell'area di notifica: si apre la finestra delle catture."],
    ],
  },
  {
    versione: '0.3.0',
    data: '2026-11-14',
    titolo: 'Più leggero',
    voci: [
      ['corretto', "Memoria: dopo catture e finestre chiuse ScreenLove restituisce la RAM a Windows. Prima poteva restare a centinaia di MB, o superare 1 GB, anche ferma nell'area di notifica."],
      ['migliorato', 'Selezione della zona più fluida e leggera sulla scheda grafica, anche con più monitor ad alta risoluzione.'],
      ['migliorato', 'Miniature dello storico più leggere, soprattutto per le catture a scorrimento molto lunghe.'],
    ],
  },
  {
    versione: '0.2.0',
    data: '2026-11-13',
    titolo: 'Un sito tutto nuovo',
    voci: [
      ['nuovo', 'Sito ufficiale **screenlove.it**: download e aggiornamenti passano da lì (GitHub resta come riserva).'],
      ['migliorato', "Aggiornamenti più sicuri: prima di avviarlo, l'installer scaricato viene controllato con la sua impronta SHA-256."],
      ['nuovo', "Statistiche anonime d'uso: una volta al giorno l'app comunica solo un codice casuale, la versione e il tipo di Windows, per contare le copie in uso. Si disattivano in **Impostazioni → Aggiornamenti**."],
    ],
  },
  {
    versione: '0.1.0',
    data: '2026-11-13',
    titolo: 'La prima versione',
    voci: [
      ['nuovo', 'Cattura di finestre, zone e schermo intero con `Stamp`, lente di ingrandimento e selettore di colore.'],
      ['nuovo', 'Cattura a scorrimento (`Ctrl+Maiusc+Stamp`): pagine intere cucite in una sola immagine, fino a 40.000 pixel.'],
      ['nuovo', 'Testo (OCR) e QR code (`Ctrl+Alt+Stamp`): il testo di una zona copiato negli appunti, senza internet.'],
      ['nuovo', 'Registrazione video MP4 (`Ctrl+Alt+R`) con audio di sistema, microfono e webcam; taglio e unione dei video.'],
      ['nuovo', 'Editor con frecce, forme, testo, passaggi numerati, sfocatura, spotlight ed effetti (ombra, bordi, watermark).'],
      ['nuovo', 'Documenti PDF, Word e HTML da una o più catture, con titoli e commenti.'],
      ['nuovo', 'Storico delle catture, tasti rapidi personalizzabili, installer e versione portatile per x64 e ARM64.'],
    ],
  },
];

export const inArrivo = [
  { stato: 'programma', titolo: 'ScreenLove per Mac', testo: "Arriva anche su macOS: catture, editor e registrazione video sul Mac, con le stesse funzioni della versione Windows." },
  { stato: 'programma', titolo: 'Niente più avviso di Windows', testo: "Installer con firma digitale: al primo avvio SmartScreen non mostrerà più \"App non riconosciuta\"." },
  { stato: 'programma', titolo: 'Scegli microfono, audio e webcam', testo: 'Nelle impostazioni si sceglie quale microfono, quale uscita audio e quale webcam usare. Di base restano quelli predefiniti di Windows.' },
  { stato: 'programma', titolo: 'Video più leggeri', testo: 'Registrazione con la cattura moderna di Windows: meno lavoro per il processore. Nel taglio, velocità e audio muto.' },
  { stato: 'programma', titolo: 'Scorrimento ancora più pulito', testo: 'Cattura a scorrimento senza la barra laterale e anche in orizzontale.' },
  { stato: 'programma', titolo: 'OCR più preciso', testo: "Meno simboli letti per sbaglio e lettura del testo direttamente da una selezione nell'editor." },
  { stato: 'programma', titolo: 'Condivisione', testo: 'Inviare una cattura con un link, sul cloud o per email, in un clic.' },
  { stato: 'programma', titolo: 'Più lingue', testo: "ScreenLove anche in inglese e in altre lingue." },
];
