// Genera il sito DockStudio in site/dist: copia site/public e crea la home, /novita/, /blog/, /<app>/ e /<app>/novita/
// dai dati di site/data/apps.mjs (le novità di ScreenLove vengono da web/lib/novita.js).
//   node site/build.mjs
// Nessuna dipendenza: basta Node 22 o successivo.
import { createHash } from 'node:crypto';
import { cpSync, mkdirSync, readdirSync, readFileSync, rmSync, writeFileSync } from 'node:fs';
import { dirname, join } from 'node:path';
import { fileURLToPath } from 'node:url';
import { apps, launcher, suite } from './data/apps.mjs';
import { articoli } from './data/blog.mjs';

const ROOT = dirname(fileURLToPath(import.meta.url));
const DIST = join(ROOT, 'dist');
const SITE = 'https://getdockstudio.it';

// Anteprima dei link (WhatsApp, Telegram, LinkedIn, Facebook, X...): site/public/og-image.png, rifatta con
// scripts/make-dockstudio-og.ps1. Le pagine di un'app con copertina usano la copertina dell'app.
const OG_IMAGE = { src: '/og-image.png', larghezza: 1200, altezza: 630,
  alt: 'DockStudio: tutto il tuo lavoro resta tuo. Una suite di app che funzionano sul tuo computer.' };

function social({ titolo, descrizione, percorso, immagine = OG_IMAGE }) {
  return `<meta property="og:type" content="website">
  <meta property="og:site_name" content="DockStudio">
  <meta property="og:locale" content="it_IT">
  <meta property="og:title" content="${esc(titolo)}">
  <meta property="og:description" content="${esc(descrizione)}">
  <meta property="og:url" content="${SITE}${percorso}">
  <meta property="og:image" content="${SITE}${immagine.src}">
  <meta property="og:image:width" content="${immagine.larghezza}">
  <meta property="og:image:height" content="${immagine.altezza}">
  <meta property="og:image:alt" content="${esc(immagine.alt)}">
  <meta name="twitter:card" content="summary_large_image">`;
}

const MESI = ['gennaio', 'febbraio', 'marzo', 'aprile', 'maggio', 'giugno', 'luglio', 'agosto',
  'settembre', 'ottobre', 'novembre', 'dicembre'];
const TIPI = { nuovo: 'Nuovo', migliorato: 'Migliorato', corretto: 'Corretto' };
const STATI = { sviluppo: 'In sviluppo', programma: 'In programma' };
const STATO_APP = { disponibile: ['ok', 'Disponibile'], sviluppo: ['dev', 'In sviluppo'], arrivo: ['soon', 'In arrivo'] };

// ---------- testo ----------
const esc = (s) => String(s).replace(/[&<>"']/g, (c) => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;' }[c]));
const testo = (s) => esc(s).replace(/\*\*(.+?)\*\*/g, '<b>$1</b>').replace(/`(.+?)`/g, '<kbd>$1</kbd>');
const piano = (s) => String(s).replace(/\*\*(.+?)\*\*/g, '$1').replace(/`(.+?)`/g, '$1');
function data(iso) {
  const [y, m, d] = iso.split('-').map(Number);
  return `${d} ${MESI[m - 1]} ${y}`;
}
const conNovita = (a) => a.novita && (a.novita.versioni?.length || a.novita.inArrivo?.length);

// ---------- pezzi comuni ----------
const SPRITE = `<svg width="0" height="0" style="position:absolute" aria-hidden="true">
  <symbol id="logo" viewBox="0 0 64 64">
    <rect x="6" y="8" width="12" height="48" rx="3" fill="currentColor"/>
    <path d="M22 8h12a22 22 0 0 1 21.2 16H22z" fill="currentColor"/>
    <rect x="22" y="28" width="35" height="8" rx="2" fill="currentColor"/>
    <path d="M22 40h33.2A22 22 0 0 1 34 56H22z" fill="currentColor"/>
  </symbol>
  <symbol id="i-download" viewBox="0 0 24 24"><path d="M12 3v12m0 0-5-5m5 5 5-5M4 19h16" fill="none" stroke="currentColor" stroke-width="2" stroke-linecap="round" stroke-linejoin="round"/></symbol>
  <symbol id="i-grid" viewBox="0 0 24 24"><g fill="none" stroke="currentColor" stroke-width="2"><rect x="4" y="4" width="6" height="6" rx="1.5"/><rect x="14" y="4" width="6" height="6" rx="1.5"/><rect x="4" y="14" width="6" height="6" rx="1.5"/><rect x="14" y="14" width="6" height="6" rx="1.5"/></g></symbol>
  <symbol id="i-moon" viewBox="0 0 24 24"><path d="M20 14.5A8 8 0 0 1 9.5 4a8 8 0 1 0 10.5 10.5z" fill="none" stroke="currentColor" stroke-width="2" stroke-linejoin="round"/></symbol>
  <symbol id="i-sun" viewBox="0 0 24 24"><g fill="none" stroke="currentColor" stroke-width="2" stroke-linecap="round"><circle cx="12" cy="12" r="4"/><path d="M12 2v2M12 20v2M2 12h2M20 12h2M4.9 4.9l1.4 1.4M17.7 17.7l1.4 1.4M4.9 19.1l1.4-1.4M17.7 6.3l1.4-1.4"/></g></symbol>
  <symbol id="i-check" viewBox="0 0 24 24"><path d="m5 12.5 4.5 4.5L19 7.5" fill="none" stroke="currentColor" stroke-width="2.4" stroke-linecap="round" stroke-linejoin="round"/></symbol>
  <symbol id="i-mail" viewBox="0 0 24 24"><g fill="none" stroke="currentColor" stroke-width="2" stroke-linejoin="round"><rect x="3" y="5" width="18" height="14" rx="2"/><path d="m4 7 8 6 8-6"/></g></symbol>
  <symbol id="i-arrow" viewBox="0 0 24 24"><path d="M5 12h14m0 0-6-6m6 6-6 6" fill="none" stroke="currentColor" stroke-width="2" stroke-linecap="round" stroke-linejoin="round"/></symbol>
</svg>`;

function header(attiva) {
  const voce = (href, nome, chiave) => `<a href="${href}"${attiva === chiave ? ' aria-current="page"' : ''}>${nome}</a>`;
  return `<header class="top">
  <div class="wrap">
    <a class="brand" href="/" aria-label="DockStudio, home"><svg><use href="#logo"/></svg>DockStudio</a>
    <nav class="nav" aria-label="Sezioni">
      ${voce('/#app', 'App', 'app')}
      ${voce('/#principi', 'Principi')}
      ${voce('/#aziende', 'Aziende')}
      ${voce('/novita/', 'Novità', 'novita')}
      ${voce('/blog/', 'Blog', 'blog')}
    </nav>
    <div class="top-actions">
      <button class="icon-btn" id="theme" type="button" aria-label="Tema chiaro o scuro">
        <svg class="moon"><use href="#i-moon"/></svg><svg class="sun" hidden><use href="#i-sun"/></svg>
      </button>
      <a class="btn btn-dark" href="/dockstudio/#scarica"><svg><use href="#i-download"/></svg><span>Scarica</span></a>
    </div>
  </div>
</header>`;
}

const FOOTER = `<footer>
  <div class="wrap">
    <a class="brand" href="/"><svg><use href="#logo"/></svg>DockStudio</a>
    <nav class="mono">
      <a href="/dockstudio/">Scarica DockStudio</a>
      <a href="/screenlove/">ScreenLove</a>
      <a href="/novita/">Novità</a>
      <a href="/blog/">Blog</a>
      <a href="/privacy">Privacy</a>
      <a href="mailto:info@getdockstudio.it">info@getdockstudio.it</a>
    </nav>
    <span class="mono">© 2026 DockStudio</span>
  </div>
</footer>`;

function pagina({ titolo, descrizione, percorso, attiva, corpo, immagine }) {
  return `<!doctype html>
<html lang="it">
<head>
  <meta charset="utf-8">
  <meta name="viewport" content="width=device-width, initial-scale=1">
  <title>${esc(titolo)}</title>
  <meta name="description" content="${esc(descrizione)}">
  <link rel="canonical" href="${SITE}${percorso}">
  ${social({ titolo, descrizione, percorso, immagine })}
  <link rel="icon" href="/favicon.svg" type="image/svg+xml">
  <link rel="alternate" type="application/rss+xml" title="Blog di DockStudio" href="/blog/feed.xml">
  <link rel="stylesheet" href="/style.css">
  <script>
    // Tema scelto dall'utente (chiaro/scuro), altrimenti quello del sistema.
    try { const t = localStorage.getItem("theme"); if (t) document.documentElement.dataset.theme = t; } catch (e) {}
  </script>
</head>
<body>

${SPRITE}

${header(attiva)}

<main>
${corpo}
</main>

${FOOTER}

<script src="/site.js" defer></script>
</body>
</html>
`;
}

const icona = (a, cls = 'app-icon') => (a.logo
  ? `<span class="${cls} has-logo"><img src="${a.logo}" alt="" style="width:100%;height:100%"></span>`
  : `<span class="${cls}" style="--c:${a.colore}">${esc(a.icona)}</span>`);
const tagStato = (a) => { const [c, t] = STATO_APP[a.stato]; return `<span class="tag ${c}">${t}</span>`; };
const briciole = (...voci) => `<nav class="crumbs mono" aria-label="Percorso">${voci
  .map(([href, nome]) => (href ? `<a href="${href}">${esc(nome)}</a>` : `<span aria-current="page">${esc(nome)}</span>`))
  .join('<i>/</i>')}</nav>`;

function vociInArrivo(lista) {
  return `<ul class="todo">${lista.map((n) => `
        <li class="${esc(n.stato)}">
          <span class="state mono">${esc(STATI[n.stato] ?? n.stato)}</span>
          <div><h4>${testo(n.titolo)}</h4><p>${testo(n.testo)}</p></div>
        </li>`).join('')}
      </ul>`;
}

function versione(v, { voci = v.voci, app, slug = app?.slug } = {}) {
  const post = slug && articoloDi(slug, v.versione);
  return `<article class="ver" id="v${esc(v.versione)}">
          <div class="ver-head">
            ${app ? `<a class="ver-app" href="/${app.slug}/novita/">${icona(app, 'app-icon sm')}${esc(app.nome)}</a>` : ''}
            <span class="ver-num mono">Versione ${esc(v.versione)}</span>
            <time class="mono" datetime="${esc(v.data)}">${data(v.data)}</time>
            ${post ? `<a class="ver-post mono" href="/blog/${post.slug}/">Il racconto nel blog →</a>` : ''}
          </div>
          <h3>${testo(v.titolo)}</h3>
          <ul class="changes">${voci.map(([tipo, t]) => `
            <li><span class="kind ${esc(tipo)} mono">${esc(TIPI[tipo] ?? tipo)}</span><span>${testo(t)}</span></li>`).join('')}
          </ul>
        </article>`;
}

// ---------- home ----------
function cardApp(a) {
  const tags = [tagStato(a), ...a.piattaforme.map((p) => `<span class="tag">${esc(p.replace(' 10 e 11', ''))}</span>`)].join('');
  return `
        <a class="app" href="/${a.slug}/" style="--c:${a.colore}">
          ${a.copertina ? `<span class="app-shot"><img src="${a.copertina.src}" alt="" width="${a.copertina.larghezza}" height="${a.copertina.altezza}" loading="lazy" decoding="async"></span>` : ''}
          <div class="app-head">${icona(a)}<span class="app-num mono">${a.num}</span></div>
          <span class="app-cat mono">${esc(a.categoria)}</span>
          <h3>${esc(a.nome)}</h3>
          <p>${testo(a.breve)}</p>
          <div class="app-foot">${tags}</div>
          <span class="go" aria-hidden="true">Vai a ${esc(a.nome)} →</span>
        </a>`;
}

function home() {
  const tpl = readFileSync(join(ROOT, 'src', 'index.html'), 'utf8');
  for (const s of ['<!--APPS-->', '<!--RIUNIONI-->'])
    if (!tpl.includes(s)) throw new Error(`site/src/index.html: manca il segnaposto ${s}`);
  return tpl
    .replace('<!--APPS-->', apps.map(cardApp).join('\n'))
    .replace('<!--RIUNIONI-->', sezioneRiunioni({
      kicker: '<div class="kicker mono"><b>01</b> In primo piano · ScreenLove</div>',
      azioni: `<a class="btn btn-primary" href="/dockstudio/#scarica"><svg><use href="#i-download"/></svg>Scarica DockStudio</a>
          <a class="btn btn-ghost" href="/screenlove/#riunioni">Come funziona</a>`,
    }));
}

// ---------- riunioni registrate e trascritte sul PC (home e pagina di ScreenLove) ----------
// Esempio di trascrizione mostrato nella finestra disegnata accanto al testo.
const RIUNIONE = [
  ['0:00', 'Buongiorno a tutti, partiamo dall\'avanzamento del progetto.'],
  ['0:07', 'Il rilascio resta fissato per giovedì: mancano solo i controlli finali.'],
  ['0:15', 'Giulia, riesci a mandarci il riepilogo dei costi entro venerdì?'],
  ['0:21', 'Sì, lo preparo e lo metto nella cartella condivisa del team.'],
  ['0:28', 'Perfetto. Allora ci rivediamo lunedì alle dieci.'],
];

function sezioneRiunioni({ kicker, azioni }) {
  const passi = [
    ['Registra', 'Con `Ctrl+Alt+R` registri lo schermo, le voci degli altri (audio di sistema) e il tuo microfono. Teams, Zoom, Meet o qualsiasi chiamata.'],
    ['Trascrivi', 'Clic destro sul video → **Trascrivi audio**. Il parlato diventa testo frase per frase, con il minuto. Lingua automatica o scelta da te.'],
    ['Usa il testo', 'Un clic su una frase la copia. Oppure **Copia tutto** o salvi un file di testo per il verbale.'],
  ];
  const promesse = [
    ["L'audio non lascia il computer", 'Nessun server, nessun caricamento, nessun bot che entra nella chiamata.'],
    ['Funziona senza internet', 'Il modello di riconoscimento si scarica una volta sola, poi la trascrizione lavora offline.'],
    ['Gratis, senza account', 'Niente abbonamento e niente minuti contati: trascrivi quanto vuoi.'],
  ];
  return `
  <section class="block meet" id="riunioni" style="--c:#FF3D7F">
    <div class="wrap">
      ${kicker}
      <div class="meet-grid">
        <div>
          <h2>Registra la riunione. La trascrive il tuo computer.</h2>
          <p class="intro">ScreenLove registra la chiamata e trasforma quello che si dice in testo, tutto in locale.
            Le parole della riunione restano dove devono stare: sul tuo PC.</p>
          <ol class="meet-steps">${passi.map(([t, d], k) => `
            <li><span class="n mono">${String(k + 1).padStart(2, '0')}</span><div><h3>${t}</h3><p>${testo(d)}</p></div></li>`).join('')}
          </ol>
        </div>
        <figure class="meet-shot" role="img" aria-label="Esempio: la finestra Trascrizione di ScreenLove con le frasi di una riunione e il minuto di ognuna.">
          <div class="meet-bar"><i></i><i></i><i></i><span>Trascrizione — Riunione_settimanale.mp4</span></div>
          <div class="meet-opts mono"><span>Modello · Small</span><span>Lingua · Italiano</span><b>Fatto</b></div>
          <ul>${RIUNIONE.map(([t, f]) => `
            <li><time class="mono">${t}</time><span>${esc(f)}</span></li>`).join('')}
          </ul>
          <div class="meet-foot"><span class="mono">5 frasi · sul tuo PC · offline</span><b class="mono">Copia tutto</b></div>
        </figure>
      </div>
      <ul class="meet-promises">${promesse.map(([t, d]) => `
        <li><svg><use href="#i-check"/></svg><div><b>${t}</b><span>${d}</span></div></li>`).join('')}
      </ul>
      <div class="cta left meet-cta">
        ${azioni}
      </div>
      <p class="meet-note">Prima di registrare una riunione, avvisa chi partecipa.</p>
    </div>
  </section>`;
}

// Sezione "Scarica" di un'app o del launcher. Versione, dimensione e link li mette site.js leggendo
// /<app>/latest.json: la pagina non va rigenerata a ogni uscita.
function sezioneScarica(a, kicker, nota = 'Per Windows 10 e 11, computer x64 e ARM64. Si installa senza permessi di amministratore e si aggiorna da solo.') {
  return `
  <section class="block" id="scarica">
    <div class="wrap">
      ${kicker}
      <h2>Scarica ${esc(a.nome)}.</h2>
      <div class="download card-soft" data-latest="/${a.slug}/latest.json" data-app="${esc(a.nome)}">
        <p class="download-wait">La prima versione di ${esc(a.nome)} è quasi pronta: questa sezione si riempie da sola quando esce.</p>
        <div class="download-ready" hidden>
          <span class="mono label download-version"></span>
          <div class="cta left">
            <a class="btn btn-primary download-setup" href="/${a.slug}/download/latest"><svg><use href="#i-download"/></svg>Installer per Windows</a>
          </div>
          <p class="download-note">${nota}</p>
          <ul class="download-files mono"></ul>
        </div>
        <noscript><p><a href="/${a.slug}/download/latest">Scarica l'ultima versione dell'installer</a></p></noscript>
        <p class="download-sign">Free code signing provided by <a href="https://about.signpath.io">SignPath.io</a>, certificate by <a href="https://signpath.org">SignPath Foundation</a>. Codice sorgente con licenza GPL-3.0 su <a href="https://github.com/RETC3/DockStudio">GitHub</a> · <a href="https://github.com/RETC3/DockStudio/blob/main/CODE_SIGNING_POLICY.md">politica di firma</a>.</p>
      </div>
    </div>
  </section>`;
}

// ---------- /dockstudio/ (il launcher) ----------
function paginaLauncher() {
  const a = launcher;
  let n = 1;
  const kicker = (t) => `<div class="kicker mono"><b>${String(n++).padStart(2, '0')}</b> ${t}</div>`;
  const disponibili = apps.filter((x) => x.stato === 'disponibile');
  const cop = a.copertina;
  const corpo = `
  <section class="phero has-cover" style="--c:${a.colore}">
    <div class="wrap">
      ${briciole(['/', 'DockStudio'], [null, 'App DockStudio'])}
      <div class="phero-grid"><div>
      <div class="phero-id">${icona(a, 'app-icon xl')}<span class="mono">Facoltativa · Tutte le app</span></div>
      <h1>${esc(a.nome)}</h1>
      <p class="lead">${testo(a.lead)}</p>
      <div class="app-foot"><span class="tag ok">Disponibile</span><span class="tag">Windows 10 e 11</span><span class="tag">Mac in arrivo</span></div>
      <div class="cta left">
        <a class="btn btn-primary" href="#scarica"><svg><use href="#i-download"/></svg>Scarica DockStudio</a>
        <a class="btn btn-ghost" href="/#app"><svg><use href="#i-grid"/></svg>Tutte le app</a>
      </div>
      </div>
      <figure class="cover"><img src="${cop.src}" alt="${esc(cop.alt)}" width="${cop.larghezza}" height="${cop.altezza}"></figure>
      </div>
    </div>
  </section>

  <section class="block">
    <div class="wrap">
      ${kicker('Cosa fa')}
      <h2>Le tue app, in un posto solo.</h2>
      <div class="features">${a.funzioni.map(([t, d], k) => `
        <div class="feature"><span class="n mono">${String(k + 1).padStart(2, '0')}</span><h3>${testo(t)}</h3><p>${testo(d)}</p></div>`).join('')}
      </div>
    </div>
  </section>
${sezioneScarica(a, kicker('Scarica'), 'Per Windows 10 e 11, computer x64 e ARM64. Si installa senza permessi di amministratore e si aggiorna da solo. Poi, da DockStudio, installi le app che vuoi.')}

  <section class="block">
    <div class="wrap">
      ${kicker('Una sola app')}
      <h2>Ogni app si scarica anche da sola.</h2>
      <p class="intro">DockStudio è facoltativa: se ti serve solo un'app, scaricala dalla sua pagina. Funziona allo stesso modo e si aggiorna da sola.</p>
      <div class="apps">${disponibili.map(cardApp).join('\n')}
      </div>
    </div>
  </section>`;

  return pagina({
    titolo: 'DockStudio — tutte le app in un posto solo',
    descrizione: piano(a.lead),
    percorso: '/dockstudio/',
    attiva: 'scarica',
    immagine: a.copertina,
    corpo,
  });
}

// ---------- /<app>/ ----------
function paginaApp(a, i) {
  const prima = apps[(i - 1 + apps.length) % apps.length];
  const dopo = apps[(i + 1) % apps.length];
  const uscita = a.stato === 'disponibile';
  const nov = conNovita(a);
  const ultima = nov && a.novita.versioni?.[0];

  // App che si scaricano da getdockstudio.it: il pulsante porta alla sezione "Scarica" della pagina.
  const scarica = a.scaricabile ? '#scarica' : a.scarica;
  const azioni = uscita || a.scaricabile
    ? `<a class="btn btn-primary" href="${scarica}"><svg><use href="#i-download"/></svg>Scarica ${esc(a.nome)}</a>
        ${nov ? `<a class="btn btn-ghost" href="/${a.slug}/novita/">Novità</a>` : ''}
        ${a.sito ? `<a class="btn btn-ghost" href="${a.sito}">${esc(a.sito.replace('https://', ''))}</a>` : ''}`
    : `<a class="btn btn-primary" href="mailto:info@getdockstudio.it?subject=${encodeURIComponent(`Avvisatemi quando esce ${a.nome}`)}"><svg><use href="#i-mail"/></svg>Avvisami quando esce</a>
        ${nov ? `<a class="btn btn-ghost" href="/${a.slug}/novita/">Novità</a>` : ''}
        <a class="btn btn-ghost" href="/#app"><svg><use href="#i-grid"/></svg>Tutte le app</a>`;

  let n = 1;
  const kicker = (t) => `<div class="kicker mono"><b>${String(n++).padStart(2, '0')}</b> ${t}</div>`;

  // ScreenLove: le riunioni trascritte sul PC vengono prima dell'elenco delle funzioni.
  const sezRiunioni = a.riunioni ? sezioneRiunioni({
    kicker: kicker('In primo piano'),
    azioni: `<a class="btn btn-primary" href="${scarica}"><svg><use href="#i-download"/></svg>Scarica ${esc(a.nome)}</a>
        ${nov ? `<a class="btn btn-ghost" href="/${a.slug}/novita/">Novità della ${esc(ultima?.versione ?? '')}</a>` : ''}`,
  }) : '';

  const sezFunzioni = `
  <section class="block">
    <div class="wrap">
      ${kicker(uscita || a.stato === 'sviluppo' ? 'Cosa fa' : 'Cosa farà')}
      <h2>${uscita ? 'Tutto quello che serve, niente di più.' : a.stato === 'sviluppo' ? 'Quello che c\'è già.' : 'Le funzioni previste.'}</h2>
      ${uscita ? '' : a.stato === 'sviluppo'
        ? `<p class="intro">${esc(a.nome)} è in sviluppo: queste funzioni ci sono già nella prima versione.</p>`
        : `<p class="intro">${esc(a.nome)} non è ancora in sviluppo: questo è il progetto di partenza e può cambiare strada facendo.</p>`}
      <div class="features">${a.funzioni.map(([t, d], k) => `
        <div class="feature"><span class="n mono">${String(k + 1).padStart(2, '0')}</span><h3>${testo(t)}</h3><p>${testo(d)}</p></div>`).join('')}
      </div>
    </div>
  </section>`;

  const sezScarica = a.scaricabile ? sezioneScarica(a, kicker('Scarica')) : '';


  const sezNovita = nov ? `
  <section class="block">
    <div class="wrap">
      ${kicker('Novità')}
      <h2>${ultima ? `Ultima versione: ${esc(ultima.versione)}.` : 'A cosa stiamo lavorando.'}</h2>
      <div class="split">
        ${ultima ? `<div>${versione(ultima)}</div>` : ''}
        ${a.novita.inArrivo?.length ? `<div class="card-soft">
          <span class="mono label">In arrivo</span>
          ${vociInArrivo(a.novita.inArrivo.slice(0, 4))}
        </div>` : ''}
      </div>
      <p class="more"><a class="btn btn-ghost" href="/${a.slug}/novita/">Tutte le novità di ${esc(a.nome)} <svg><use href="#i-arrow"/></svg></a></p>
    </div>
  </section>` : '';

  const cop = a.copertina;
  const corpo = `
  <section class="phero${cop ? ' has-cover' : ''}" style="--c:${a.colore}">
    <div class="wrap">
      ${briciole(['/', 'DockStudio'], ['/#app', 'App'], [null, a.nome])}
      ${cop ? '<div class="phero-grid"><div>' : ''}
      <div class="phero-id">${icona(a, 'app-icon xl')}<span class="mono">${a.num} · ${esc(a.categoria)}</span></div>
      <h1>${esc(a.nome)}</h1>
      <p class="lead">${testo(a.lead)}</p>
      ${a.avviso ? `<p class="phero-note">${testo(a.avviso)}</p>` : ''}
      <div class="app-foot">${tagStato(a)}${a.piattaforme.map((p) => `<span class="tag">${esc(p)}</span>`).join('')}</div>
      <div class="cta left">
        ${azioni}
      </div>
      ${cop ? `</div>
      <figure class="cover"><img src="${cop.src}" alt="${esc(cop.alt)}" width="${cop.larghezza}" height="${cop.altezza}"></figure>
      </div>` : ''}
    </div>
  </section>
${sezRiunioni}
${sezFunzioni}
${sezScarica}
${sezNovita}
  <nav class="pager wrap" aria-label="Altre app">
    <a href="/${prima.slug}/"><span class="mono">← Precedente</span>${icona(prima, 'app-icon sm')}<b>${esc(prima.nome)}</b></a>
    <a href="/${dopo.slug}/"><span class="mono">Successiva →</span>${icona(dopo, 'app-icon sm')}<b>${esc(dopo.nome)}</b></a>
  </nav>`;

  return pagina({
    titolo: `${a.nome} — ${a.categoria} · DockStudio`,
    descrizione: piano(a.lead),
    percorso: `/${a.slug}/`,
    attiva: 'app',
    immagine: a.copertina,
    corpo,
  });
}

// ---------- /<app>/novita/ ----------
function paginaNovitaApp(a) {
  const { versioni = [], inArrivo = [] } = a.novita;
  const corpo = `
  <section class="phero" style="--c:${a.colore}">
    <div class="wrap">
      ${briciole(['/', 'DockStudio'], [`/${a.slug}/`, a.nome], [null, 'Novità'])}
      <div class="phero-id">${icona(a, 'app-icon xl')}<span class="mono">${esc(a.nome)} · Novità</span></div>
      <h1>Novità di ${esc(a.nome)}.</h1>
      <p class="lead">Cosa stiamo preparando e cosa è cambiato in ogni versione.</p>
      <div class="cta left">
        ${a.scarica || a.scaricabile ? `<a class="btn btn-primary" href="${a.scaricabile ? `/${a.slug}/#scarica` : a.scarica}"><svg><use href="#i-download"/></svg>Scarica ${esc(a.nome)}</a>` : ''}
        <a class="btn btn-ghost" href="/${a.slug}/">Pagina di ${esc(a.nome)}</a>
      </div>
    </div>
  </section>
${inArrivo.length ? `
  <section class="block">
    <div class="wrap">
      <div class="kicker mono"><b>01</b> In arrivo</div>
      <h2>A cosa stiamo lavorando.</h2>
      ${vociInArrivo(inArrivo)}
    </div>
  </section>` : ''}
${versioni.length ? `
  <section class="block">
    <div class="wrap">
      <div class="kicker mono"><b>${inArrivo.length ? '02' : '01'}</b> Versioni</div>
      <h2>Cosa è cambiato.</h2>
      <div class="timeline">${versioni.map((v) => `
        ${versione(v, { slug: a.slug })}`).join('')}
      </div>
    </div>
  </section>` : ''}`;

  return pagina({
    titolo: `Novità di ${a.nome} · DockStudio`,
    descrizione: `Le novità di ${a.nome}: le versioni uscite e quelle in arrivo.`,
    percorso: `/${a.slug}/novita/`,
    attiva: 'novita',
    immagine: a.copertina,
    corpo,
  });
}

// ---------- /novita/ ----------
function paginaNovita() {
  const inCorso = apps.filter((a) => a.novita?.inArrivo?.length);
  const ferme = apps.filter((a) => !conNovita(a));
  const uscite = apps
    .flatMap((a) => (a.novita?.versioni ?? []).map((v) => ({ a, v })))
    .sort((x, y) => y.v.data.localeCompare(x.v.data) || y.v.versione.localeCompare(x.v.versione, undefined, { numeric: true }))
    .slice(0, 4);

  const gruppo = (intest, lista, link) => `
        <div class="group">
          <div class="group-head">${intest}${link ?? ''}</div>
          ${vociInArrivo(lista)}
        </div>`;

  const corpo = `
  <section class="phero">
    <div class="wrap">
      ${briciole(['/', 'DockStudio'], [null, 'Novità'])}
      <h1>A cosa stiamo lavorando.</h1>
      <p class="lead">Le novità di tutte le app DockStudio in un posto solo: quello che è in sviluppo, quello che è in programma
        e le ultime versioni uscite.</p>
    </div>
  </section>

  <section class="block">
    <div class="wrap">
      <div class="kicker mono"><b>01</b> In corso</div>
      <h2>In sviluppo e in programma.</h2>
      <div class="groups">
        ${gruppo(`<span class="app-icon sm suite"><svg><use href="#logo"/></svg></span><b>Tutta la suite</b>`, suite.inArrivo)}
        ${inCorso.map((a) => gruppo(`${icona(a, 'app-icon sm')}<b>${esc(a.nome)}</b>`, a.novita.inArrivo,
          `<a class="mono" href="/${a.slug}/novita/">Tutte le novità →</a>`)).join('')}
      </div>
      ${ferme.length ? `<div class="later">
        <p><b>Le altre app sono in programma.</b> Le loro novità compariranno qui quando inizia lo sviluppo.</p>
        <div class="chips">${ferme.map((a) => `<a href="/${a.slug}/">${icona(a, 'app-icon xs')}${esc(a.nome)}</a>`).join('')}</div>
      </div>` : ''}
    </div>
  </section>
${uscite.length ? `
  <section class="block">
    <div class="wrap">
      <div class="kicker mono"><b>02</b> Ultime uscite</div>
      <h2>Le ultime versioni.</h2>
      <div class="timeline">${uscite.map(({ a, v }) => `
        ${versione(v, { app: a })}`).join('')}
      </div>
    </div>
  </section>` : ''}`;

  return pagina({
    titolo: 'Novità · DockStudio',
    descrizione: 'A cosa stiamo lavorando: le novità in sviluppo e in programma di tutte le app DockStudio e le ultime versioni uscite.',
    percorso: '/novita/',
    attiva: 'novita',
    corpo,
  });
}

// ---------- /blog/ ----------
const TIPI_ARTICOLO = { uscita: 'Nuova versione', correzione: 'Correzione', annuncio: 'Annuncio' };
const appArticolo = (art) => (art.app === launcher.slug ? launcher : apps.find((a) => a.slug === art.app));
function articoloDi(slug, versione) {
  return articoli.find((art) => art.app === slug && art.versione === versione);
}

// Il racconto: paragrafi separati da una riga vuota, "## " titoletto, "- " elenco.
function racconto(t) {
  return t.trim().split(/\n\s*\n/).map((blocco) => {
    const righe = blocco.split('\n').map((r) => r.trim());
    if (righe[0].startsWith('## ')) return `<h2>${testo(righe[0].slice(3))}</h2>`;
    if (righe.every((r) => r.startsWith('- '))) return `<ul>${righe.map((r) => `<li>${testo(r.slice(2))}</li>`).join('')}</ul>`;
    return `<p>${testo(righe.join(' '))}</p>`;
  }).join('\n          ');
}

const metaArticolo = (art, a) => `<div class="post-meta">
        <a class="ver-app" href="/${a.slug}/">${icona(a, 'app-icon sm')}${esc(a.nome)}</a>
        ${art.versione ? `<span class="ver-num mono">Versione ${esc(art.versione)}</span>` : ''}
        <span class="post-kind mono ${esc(art.tipo)}">${esc(TIPI_ARTICOLO[art.tipo] ?? art.tipo)}</span>
        <time class="mono" datetime="${esc(art.data)}">${data(art.data)}</time>
      </div>`;

function bilancio(art) {
  const colonna = (cls, titolo, voci, vuoto) => `
        <div class="bal ${cls}">
          <h3 class="mono">${titolo}</h3>
          ${voci.length ? `<ul>${voci.map((v) => `<li>${testo(v)}</li>`).join('')}</ul>` : `<p>${vuoto}</p>`}
        </div>`;
  return `<div class="balance">${colonna('done', 'Cosa abbiamo fatto', art.fatto ?? [], '')}${colonna('better', 'Cosa è migliorato', art.meglio ?? [], 'Niente da segnalare.')}${colonna('worse', 'Cosa è peggiorato o non va ancora', art.peggio ?? [], 'Niente che sappiamo. Se trovi qualcosa, scrivici.')}
      </div>`;
}

function paginaBlog() {
  const corpo = `
  <section class="phero">
    <div class="wrap">
      ${briciole(['/', 'DockStudio'], [null, 'Blog'])}
      <h1>Com'è andata, versione per versione.</h1>
      <p class="lead">Un articolo per ogni pubblicazione: cosa abbiamo fatto, cosa è migliorato e cosa è peggiorato o non funziona
        ancora. Detto come sta, anche quando qualcosa va storto.</p>
      <div class="cta left">
        <a class="btn btn-ghost" href="/blog/feed.xml">Feed RSS</a>
        <a class="btn btn-ghost" href="/novita/">Tutte le novità</a>
      </div>
    </div>
  </section>

  <section class="block">
    <div class="wrap">
      <div class="posts">${articoli.map((art) => {
        const a = appArticolo(art);
        return `
        <article class="post-card" style="--c:${a.colore}">
          ${metaArticolo(art, a)}
          <h2><a href="/blog/${art.slug}/">${testo(art.titolo)}</a></h2>
          <p>${testo(art.sommario)}</p>
          <div class="post-count mono">
            <span class="done">${(art.fatto ?? []).length} fatte</span>
            <span class="better">${(art.meglio ?? []).length} migliorate</span>
            <span class="worse">${(art.peggio ?? []).length} da sapere</span>
            <a href="/blog/${art.slug}/">Leggi <svg><use href="#i-arrow"/></svg></a>
          </div>
        </article>`;
      }).join('')}
      </div>
    </div>
  </section>`;

  return pagina({
    titolo: 'Blog · DockStudio',
    descrizione: 'Il blog di DockStudio: per ogni pubblicazione cosa abbiamo fatto, cosa è migliorato e cosa è peggiorato.',
    percorso: '/blog/',
    attiva: 'blog',
    corpo,
  });
}

function paginaArticolo(art, i) {
  const a = appArticolo(art);
  const dopo = articoli[i - 1], prima = articoli[i + 1];
  const scarica = a.scaricabile || a === launcher ? `/${a.slug}/#scarica` : a.scarica;
  const corpo = `
  <section class="phero" style="--c:${a.colore}">
    <div class="wrap">
      ${briciole(['/', 'DockStudio'], ['/blog/', 'Blog'], [null, a.nome + (art.versione ? ' ' + art.versione : '')])}
      ${metaArticolo(art, a)}
      <h1 class="post-title">${testo(art.titolo)}</h1>
      <p class="lead">${testo(art.sommario)}</p>
    </div>
  </section>

  <section class="block post">
    <div class="wrap">
      <div class="kicker mono"><b>01</b> Il bilancio</div>
      ${bilancio(art)}
      <div class="kicker mono"><b>02</b> Il racconto</div>
      <div class="post-body">
        <div class="prose">
          ${racconto(art.testo)}
        </div>
        <aside class="post-side">
          ${icona(a, 'app-icon xl')}
          <b>${esc(a.nome)}</b>
          <p>${testo(a.breve ?? a.lead ?? '')}</p>
          ${scarica ? `<a class="btn btn-primary" href="${scarica}"><svg><use href="#i-download"/></svg>Scarica ${esc(a.nome)}</a>` : ''}
          ${conNovita(a) ? `<a class="btn btn-ghost" href="/${a.slug}/novita/">Tutte le novità</a>` : `<a class="btn btn-ghost" href="/${a.slug}/">Pagina di ${esc(a.nome)}</a>`}
        </aside>
      </div>
    </div>
  </section>

  <nav class="wrap pager" aria-label="Altri articoli">
    ${prima ? `<a href="/blog/${prima.slug}/"><span class="mono">← Articolo precedente</span><b>${testo(prima.titolo)}</b></a>` : '<span></span>'}
    ${dopo ? `<a href="/blog/${dopo.slug}/"><span class="mono">Articolo successivo →</span><b>${testo(dopo.titolo)}</b></a>` : '<span></span>'}
  </nav>`;

  return pagina({
    titolo: `${piano(art.titolo)} · Blog di DockStudio`,
    descrizione: piano(art.sommario),
    percorso: `/blog/${art.slug}/`,
    attiva: 'blog',
    immagine: a.copertina,
    corpo,
  });
}

function feedBlog() {
  const rfc = (iso) => new Date(iso + 'T09:00:00Z').toUTCString();
  return `<?xml version="1.0" encoding="UTF-8"?>
<rss version="2.0" xmlns:atom="http://www.w3.org/2005/Atom">
<channel>
  <title>Blog di DockStudio</title>
  <link>${SITE}/blog/</link>
  <atom:link href="${SITE}/blog/feed.xml" rel="self" type="application/rss+xml"/>
  <description>Per ogni pubblicazione delle app DockStudio: cosa abbiamo fatto, cosa è migliorato e cosa è peggiorato.</description>
  <language>it</language>
${articoli.map((art) => `  <item>
    <title>${esc(piano(art.titolo))}</title>
    <link>${SITE}/blog/${art.slug}/</link>
    <guid>${SITE}/blog/${art.slug}/</guid>
    <pubDate>${rfc(art.data)}</pubDate>
    <description>${esc(piano(art.sommario))}</description>
  </item>`).join('\n')}
</channel>
</rss>
`;
}

// ---------- scrittura ----------
function scrivi(percorso, html) {
  const file = join(DIST, percorso, percorso.endsWith('.html') || percorso.endsWith('.xml') || percorso.endsWith('.txt') ? '' : 'index.html');
  mkdirSync(dirname(file), { recursive: true });
  writeFileSync(file, html);
}

rmSync(DIST, { recursive: true, force: true });
cpSync(join(ROOT, 'public'), DIST, { recursive: true });

const slugs = new Set();
for (const a of apps) {
  if (slugs.has(a.slug)) throw new Error(`slug ripetuto: ${a.slug}`);
  slugs.add(a.slug);
  if (!STATO_APP[a.stato]) throw new Error(`${a.slug}: stato sconosciuto "${a.stato}"`);
}

const pagine = ['/', '/novita/'];
scrivi('index.html', home());
scrivi('novita', paginaNovita());
scrivi('dockstudio', paginaLauncher());
pagine.push('/dockstudio/');
apps.forEach((a, i) => {
  scrivi(a.slug, paginaApp(a, i));
  pagine.push(`/${a.slug}/`);
  if (conNovita(a)) {
    scrivi(`${a.slug}/novita`, paginaNovitaApp(a));
    pagine.push(`/${a.slug}/novita/`);
  }
});
// Blog: elenco, un articolo per pubblicazione e feed RSS.
const slugArticoli = new Set();
articoli.forEach((art, i) => {
  if (!/^[a-z0-9-]+$/.test(art.slug) || slugArticoli.has(art.slug)) throw new Error(`blog: slug non valido o ripetuto "${art.slug}"`);
  slugArticoli.add(art.slug);
  if (!appArticolo(art)) throw new Error(`blog ${art.slug}: app sconosciuta "${art.app}"`);
  if (!TIPI_ARTICOLO[art.tipo]) throw new Error(`blog ${art.slug}: tipo sconosciuto "${art.tipo}"`);
  if (i > 0 && art.data > articoli[i - 1].data) throw new Error(`blog ${art.slug}: gli articoli vanno dal più recente`);
  scrivi(`blog/${art.slug}`, paginaArticolo(art, i));
  pagine.push(`/blog/${art.slug}/`);
});
scrivi('blog', paginaBlog());
scrivi('blog/feed.xml', feedBlog());
pagine.push('/blog/');
pagine.push('/privacy');

scrivi('sitemap.xml', `<?xml version="1.0" encoding="UTF-8"?>
<urlset xmlns="http://www.sitemaps.org/schemas/sitemap/0.9">
${pagine.map((p) => `  <url><loc>${SITE}${p}</loc></url>`).join('\n')}
</urlset>
`);
scrivi('robots.txt', `User-agent: *\nAllow: /\n\nSitemap: ${SITE}/sitemap.xml\n`);

// CSS e JS con la versione nell'indirizzo: Cloudflare li fa tenere in cache al browser per ore, e senza
// versione una pagina nuova potrebbe arrivare con il foglio di stile vecchio.
const impronta = (f) => createHash('sha256').update(readFileSync(join(DIST, f))).digest('hex').slice(0, 10);
const asset = { "/style.css": impronta("style.css"), "/site.js": impronta("site.js") };
(function versiona(dir) {
  for (const e of readdirSync(dir, { withFileTypes: true })) {
    const p = join(dir, e.name);
    if (e.isDirectory()) versiona(p);
    else if (e.name.endsWith('.html')) {
      let html = readFileSync(p, 'utf8');
      for (const [url, v] of Object.entries(asset)) html = html.replaceAll(`"${url}"`, `"${url}?v=${v}"`);
      writeFileSync(p, html);
    }
  }
})(DIST);

// Il launcher mostra il testo così com'è: niente **grassetto** né `tasti`.
const semplice = (t) => String(t || '').replace(/\*\*(.+?)\*\*/g, '$1').replace(/`([^`]+)`/g, '$1');

// Elenco delle app per il launcher DockStudio (src/DockStudio.Launcher): legge /apps.json per sapere quali app
// esistono, quali si installano già e come presentarle. Una copia di riserva sta nel launcher
// (src/DockStudio.Launcher/Catalog/apps.json): dopo aver cambiato nomi, colori o stati, ricopiarla da site/dist.
writeFileSync(join(DIST, 'apps.json'), JSON.stringify({
  versione: 1,
  app: apps.map(a => ({
    slug: a.slug, nome: a.nome, colore: a.colore, icona: a.icona, breve: semplice(a.breve), stato: a.stato,
    pagina: `${SITE}/${a.slug}/`,
  })),
}, null, 2) + '\n');

// Quali indirizzi passano dalle funzioni (site/functions): solo statistiche, API e versioni/download delle app.
// Senza questo file Cloudflare manderebbe ogni richiesta alla funzione /[app]/..., anche le pagine statiche.
const funzioni = ['/api/*', '/statistiche', '/statistiche/*'];
for (const a of apps) if (a.slug !== 'screenlove') funzioni.push(`/${a.slug}/latest.json`, `/${a.slug}/download/*`);
// il launcher DockStudio si aggiorna e si scarica come le app
funzioni.push('/dockstudio/latest.json', '/dockstudio/download/*');
writeFileSync(join(DIST, '_routes.json'), JSON.stringify({ version: 1, include: funzioni, exclude: [] }, null, 2) + '\n');

console.log(`Sito generato in ${DIST}: ${pagine.length} pagine.`);
