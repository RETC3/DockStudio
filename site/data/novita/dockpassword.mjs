// Novità di DockPassword: la pagina https://getdockstudio.it/dockpassword/novita/ e il riquadro "Novità" della pagina dell'app.
// Stesso formato di web/lib/novita.js (ScreenLove).
//
// Prima di pubblicare una versione (tag dockpassword-vX.Y.Z), aggiungila IN CIMA a `versioni`. Tipi delle voci:
//   nuovo · migliorato · corretto
// `inArrivo`: quello che stiamo preparando. Stato: sviluppo · programma.
// Quando una novità esce, toglila da qui e mettila nella versione.

export const versioni = [
  {
    versione: '0.3.0',
    data: '2026-12-23',
    titolo: 'Genera password',
    voci: [
      ['nuovo', "**Genera password**, in alto nella tabella (o `Ctrl+G`): scegli la lunghezza da 4 a 64 caratteri e quali caratteri usare (maiuscole, minuscole, numeri, simboli), poi copi la password con un clic."],
      ['nuovo', "Una barra ti dice quanto è sicura la password: Debole, Media, Buona o Forte."],
      ['migliorato', "Il campo Cerca è più stretto, per fare posto al nuovo pulsante."],
    ],
  },
  {
    versione: '0.2.1',
    data: '2026-12-22',
    titolo: 'Ordina le colonne',
    voci: [
      ['nuovo', "**Ordina con un clic**: clicca su Titolo, Utente o Note e la tabella si mette in ordine alfabetico. Un secondo clic la ordina al contrario; la freccia ti dice come."],
      ['migliorato', "Le celle vuote restano in fondo, così le voci con le note le trovi subito."],
    ],
  },
  {
    versione: '0.2.0',
    data: '2026-12-22',
    titolo: 'Profili',
    voci: [
      ['nuovo', "**Profili**: elenchi di password separati, per esempio Lavoro e Personale. Li scegli dal pulsante in alto, accanto alla mascotte, dove li crei, rinomini ed elimini. Servono a tenere in ordine, non a nascondere: chi usa il tuo account di Windows li vede tutti."],
      ['nuovo', "**Elimina tutto l'elenco**, nel menu Altro: svuota il profilo aperto dopo una conferma, e **Annulla** lo rimette com'era."],
      ['migliorato', "Le password che avevi sono nel profilo **Personale**, senza fare nulla."],
      ['migliorato', "Se un salvataggio non riesce, DockPassword non cambia profilo e non elimina nulla, così non perdi le modifiche."],
    ],
  },
  {
    versione: '0.1.0',
    data: '2026-12-20',
    titolo: 'Prima versione',
    voci: [
      ['nuovo', "**La mascotte**: resta sul desktop e la metti dove vuoi. Un clic apre le tue password, un altro le chiude. Si fa da parte quando un'app è a schermo intero."],
      ['nuovo', "**Una tabella sola**: titolo, utente, password e note. Modifichi nella riga e si salva da sola."],
      ['nuovo', "**Cerca** in titolo, utente e note, mentre scrivi. Le password restano fuori dalla ricerca."],
      ['nuovo', "**Copia con un clic**: la password sparisce dagli appunti dopo 30 secondi e non entra nella cronologia di Windows."],
      ['nuovo', "**Genera** crea una password di 16 caratteri, diversa ogni volta."],
      ['nuovo', "**Importa** le password esportate dal browser in un file CSV, ed esporta le tue quando vuoi."],
      ['nuovo', "**Archivio cifrato** sul tuo computer, legato al tuo account di Windows, con una copia di riserva automatica."],
      ['nuovo', "Installer per x64 e ARM64, aggiornamenti con il controllo dell'impronta SHA-256. Statistiche ed errori si inviano solo se lo scegli."],
    ],
  },
];

export const inArrivo = [
  { stato: 'programma', titolo: 'Sblocco', testo: "Windows Hello o una password prima di mostrare l'archivio, per chi divide il computer con altri." },
  { stato: 'programma', titolo: "Niente più avviso di Windows", testo: "Installer con firma digitale: al primo avvio SmartScreen non mostrerà più \"App non riconosciuta\"." },
  { stato: 'programma', titolo: 'DockPassword per Mac', testo: 'La stessa app anche su macOS.' },
];
