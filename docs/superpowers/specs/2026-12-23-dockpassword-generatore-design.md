# DockPassword: finestra Genera password

**Scopo.** Creare una password su misura per le regole di un sito (lunghezza, tipi di carattere) e copiarla.

**Deciso dall'utente (23/12/2026)**
- Solo copia: niente "salva come nuova riga".
- In alto nella tabella il campo Cerca si restringe e arriva un pulsante "Genera password".
- Il pulsante apre una finestra a sé, sul modello della foto: password in grande, rigenera, Copia password, barra della sicurezza, lunghezza con cursore, caselle Maiuscole, Minuscole, Numeri, Simboli.

**Approcci**
- Finestra a comparsa sopra la tabella (come le altre finestre DockStudio). **Scelto**, come chiesto.
- Riquadro dentro la tabella al posto dell'elenco: scartato dall'utente.

**Regole**
- Lunghezza da 4 a 64, all'inizio 16; tutti e quattro i tipi accesi all'inizio.
- Almeno un tipo resta acceso: l'ultima casella accesa non si spegne.
- Ogni modifica crea subito una password nuova; c'è almeno un carattere per ogni tipo acceso.
- Restano esclusi i caratteri che si confondono (O e 0, l, I e 1).
- Sicurezza: bit = lunghezza × log2(caratteri possibili). Sotto 40 Debole, sotto 60 Media, sotto 80 Buona, altrimenti Forte.
- Copia: come nella tabella, la password sparisce dagli appunti dopo 30 secondi e non entra nella cronologia di Windows.

**Scelte di chi costruisce**
- Le scelte (lunghezza, tipi) restano finché l'app è aperta; non si salvano su disco.
- Il pulsante Genera dentro la riga resta com'è (16 caratteri, tutti i tipi).
- Scorciatoia Ctrl+G per aprire la finestra; Esc la chiude.
- Generatore nel motore (PasswordGenerator), finestra in Views/GeneratorWindow.cs, controlli in DockPassword.Checks.
