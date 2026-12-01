// Novità di DockPDF: la pagina https://getdockstudio.it/dockpdf/novita/ e il riquadro "Novità" della pagina dell'app.
// Stesso formato di web/lib/novita.js (ScreenLove).
//
// Prima di pubblicare una versione (tag dockpdf-vX.Y.Z), aggiungila IN CIMA a `versioni`. Tipi delle voci:
//   nuovo · migliorato · corretto
// `inArrivo`: quello che stiamo preparando. Stato: sviluppo · programma.
// Quando una novità esce, toglila da qui e mettila nella versione.

export const versioni = [
  {
    versione: '0.2.0',
    data: '2026-12-01',
    titolo: 'Un vero lettore di PDF',
    voci: [
      ['nuovo', "**Lettore con le schede**: più PDF aperti insieme, menu, ricerca nel documento, miniature, segnalibri, allegati, una o due pagine, modalità lettura e schermo intero, stampa."],
      ['nuovo', "**Commenti veri del PDF**: note, evidenziatore, sottolineato, barrato, caselle di testo, timbri, penna e forme, con risposte e stato. Si leggono in tutti i lettori, e c'è il pannello Commenti."],
      ['nuovo', "**Modifica avanzata**: sposta e sostituisci le immagini e il testo che ci sono già, link verso pagine e siti, trova e sostituisci, intestazione e piè di pagina con i numeri, filigrana, sfondo e ritaglio delle pagine."],
      ['nuovo', "**Prepara un modulo**: campi di testo, date, caselle, pulsanti d'opzione, elenchi, pulsanti e campi firma, con le loro proprietà. **Rileva i campi** trova da solo le righe da riempire di un modulo stampato."],
      ['nuovo', "**Dati dei moduli**: esporta e importa i valori (XFDF, FDF), raccogli più moduli compilati in un CSV, **appiattisci** campi e commenti nella pagina."],
      ['nuovo', "**Compila e firma**: sigla, data di oggi, spunta, croce, punto e linea. **Crea un ID digitale** tuo e firma anche dentro un campo firma; il pannello **Firme** verifica le firme del documento."],
      ['nuovo', "**Oscura davvero**: il testo, i pezzi di immagine e i commenti sotto la zona si tolgono dal file. Si cercano anche e-mail, telefoni, codici fiscali e IBAN da oscurare tutti insieme."],
      ['nuovo', "**Togli le informazioni nascoste** (autore, metadati, allegati, script), **allega file** al PDF e **Proteggi** anche solo con dei limiti: stampa, copia, modifica, commenti, moduli e pagine."],
      ['corretto', "Un campo firma ancora vuoto non viene più scambiato per una firma digitale."],
    ],
  },
  {
    versione: '0.1.0',
    data: '2026-11-24',
    titolo: 'Prima versione',
    voci: [
      ['nuovo', "**Modifica il PDF**: scrivi dove vuoi, **correggi il testo che c'è già**, evidenzia, copri, disegna frecce e forme, aggiungi immagini. Ogni modifica si annulla."],
      ['nuovo', "**Firma** disegnata, scritta o da immagine, salvata per la volta dopo, oppure **firma digitale** con il tuo certificato (anche da file .pfx)."],
      ['nuovo', "**Moduli compilabili**: caselle, elenchi e campi di testo riempiti a schermo e salvati nel file."],
      ['nuovo', "**Unisci, organizza, dividi ed estrai**: pagine riordinate, girate ed eliminate trascinando le miniature; divisione per pagine, ogni N pagine o per intervalli."],
      ['nuovo', "**Comprimi** con tre livelli di qualità: si ricomprimono solo le immagini troppo grandi, testo e disegni restano identici."],
      ['nuovo', "**Riconosci il testo (OCR)**: le scansioni diventano cercabili e copiabili, senza internet, con l'OCR di Windows."],
      ['nuovo', "**Da immagini a PDF** e **da PDF a immagini**, **password** per proteggere un PDF o toglierla se la conosci."],
      ['nuovo', "**Cerchio degli strumenti** dall'icona nell'area di notifica, \"Apri con\" per i PDF e avvio con Windows. Installer per x64 e ARM64, aggiornamenti con l'impronta SHA-256."],
      ['nuovo', "**Aiutaci a migliorare**: statistiche anonime e segnalazioni degli errori solo se le scegli. I tuoi PDF restano sul tuo computer."],
    ],
  },
];

export const inArrivo = [
  { stato: 'programma', titolo: 'Scanner', testo: 'Documenti di carta acquisiti dallo scanner o dalla foto del telefono, raddrizzati e trasformati in PDF.' },
  { stato: 'programma', titolo: 'Firma con marca temporale', testo: 'Firma digitale con data certa (marca temporale) e nel formato PAdES richiesto dagli uffici pubblici.' },
  { stato: 'programma', titolo: 'DockPDF per Mac', testo: 'La stessa app anche su macOS.' },
  { stato: 'programma', titolo: 'Niente più avviso di Windows', testo: "Installer con firma digitale: al primo avvio SmartScreen non mostrerà più \"App non riconosciuta\"." },
];
