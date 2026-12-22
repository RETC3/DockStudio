# DockPassword: profili ed Elimina tutto

**Scopo.** Tenere elenchi di password separati (per esempio Lavoro e Personale) e poter svuotare un elenco in un colpo.

**Deciso dall'utente (22/12/2026)**
- Profili = elenchi separati della stessa persona, per ordine e non per protezione: chi usa l'account di Windows li vede tutti, finché non c'è uno sblocco.
- Approvato il disegno proposto qui sotto.

**Approcci**
- A. Profili come elenchi separati, un file cifrato per profilo. **Scelto.**
- B. Profili per persone diverse sullo stesso account: senza uno sblocco per profilo non proteggerebbe nulla. Scartato per ora; richiede prima lo sblocco.
- (Alternativa interna scartata: un solo file con una colonna "profilo". Un file per profilo tiene separati salvataggio, copia .bak e recupero, che già funzionano per file.)

**Come si usa**
- In alto nella tabella, accanto alla mascotte, un pulsante con il nome del profilo attivo. Il suo menu elenca i profili (spunta su quello attivo), poi "Nuovo profilo…", "Rinomina…", "Elimina profilo…".
- La mascotte apre sempre l'ultimo profilo usato; Cerca, Importa ed Esporta valgono solo per il profilo attivo.
- "Elimina tutto l'elenco" in Altro: chiede conferma con numero di password e nome del profilo, suggerisce di esportare prima; dopo, Annulla nella riga in basso finché non si fa altro o si chiude la tabella.
- "Elimina profilo…": conferma, poi Annulla come sopra. L'ultimo profilo non si elimina, si può solo svuotare.
- Le password esistenti diventano il profilo "Personale", senza spostare file.

**Regole**
- Nome del profilo: non vuoto, al massimo 40 caratteri, unico senza badare alle maiuscole.
- I nomi dei profili stanno in chiaro (profiles.json nella cartella dei dati), come le impostazioni: sono etichette, non segreti. Le password restano cifrate.
- Un profilo eliminato si mette da parte rinominando i suoi file; si cancella davvero al prossimo avvio dell'app. Annulla lo rimette.
- Un profilo illeggibile si comporta come oggi l'archivio illeggibile, senza toccare gli altri.

**Scelte di chi costruisce**
- File: il primo profilo resta password.dat; i nuovi sono profilo-&lt;id&gt;.dat.
- Il nome del file proposto da Esporta contiene il nome del profilo.
- Profili in DockPassword.Engine (Profiles.cs), con controlli in DockPassword.Checks.
