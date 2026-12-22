# DockPassword: prima versione

**Scopo.** Un archivio di password per chi trova complicati gli altri: una mascotte sul desktop, un clic, la tabella.

**Deciso dall'utente**
- Mascotte B: la "D" di DockStudio con occhi, piedi e chiave gialla; vale per tutta la suite, blu #2447F5.
- Clic sulla mascotte: tabella Titolo, Utente, Password, Note, con il campo Cerca.
- Per ora nessuno sblocco, né password principale né Windows Hello.
- Mascotte in basso a destra sopra le altre finestre, trascinabile, nascondibile dal tasto destro, invisibile con le app a schermo intero.
- Tabella accanto alla mascotte, cursore in Cerca (titolo, utente, note), clic su utente o password per copiare.
- Modifica nelle celle, Aggiungi, salvataggio automatico, eliminazione annullabile.
- Archivio cifrato sul PC; la tabella si chiude dopo 5 minuti senza uso; la password copiata si toglie dagli appunti dopo 30 secondi.
- Solo Windows, generatore, importazione dal browser. Niente cloud, niente compilazione automatica.

**Approcci per la cifratura**
- DPAPI, legata all'utente di Windows: nessuna domanda all'utente. **Scelto**, perché non serve uno sblocco.
- Windows Hello più password principale: più sicuro, rimandato dall'utente.
- File in chiaro: scartato.

**Limiti da dichiarare**
- Chi usa il PC con la sessione aperta vede le password.
- L'archivio non si apre su un altro PC o dopo una reinstallazione di Windows: serve Esporta.

**Scelte di chi costruisce**
- Esporta in CSV, con avviso che il file non è cifrato.
- Clic = copia; Modifica o doppio clic = la riga diventa scrivibile.
- Icona nell'area di notifica per ritrovare la mascotte nascosta; "Avvia con Windows" nel menu, spento all'inizio.
- La password copiata resta fuori dalla cronologia degli appunti di Windows.
- Un archivio illeggibile non viene mai sovrascritto: si prova la copia precedente, poi si chiede.
- L'archivio non esce mai dal computer. L'app va su internet solo per cercare aggiornamenti e, se l'utente lo sceglie, per statistiche anonime e segnalazioni degli errori (`Online.cs`).
