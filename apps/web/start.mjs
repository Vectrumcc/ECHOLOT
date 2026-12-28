#!/usr/bin/env node
// ECHOLOT starten: node start.mjs  (braucht nur Node ≥ 18, keine Installation). Gespielt wird mit einem Konto; das Internet braucht nur das Anmelden und das Abgleichen der Spielstände
// Auf einem Server hinter einem Proxy mit https: PUBLIC_URL=https://echolot.example.com (nur unter dieser Adresse gibt es dort die Vermittlung), im Container dazu LISTEN=0.0.0.0. Ein eigener Anmeldedienst (server/login): LOGIN_URL. Siehe Dockerfile und README
import http from 'node:http'; import https from 'node:https'; import fs from 'node:fs'; import os from 'node:os'; import path from 'node:path'; import crypto from 'node:crypto'; import { fileURLToPath } from 'node:url'; import { spawn } from 'node:child_process';
const root = path.join(path.dirname(fileURLToPath(import.meta.url)), 'dist'), index = path.join(root, 'index.html');
if (!fs.existsSync(path.join(root, 'index.html'))) { console.error('Ordner "dist" fehlt. Einmalig bauen mit: npm install && npm run build\nFolder "dist" is missing. Build it once with: npm install && npm run build'); process.exit(1); }
const T = { '.html': 'text/html; charset=utf-8', '.js': 'text/javascript', '.mjs': 'text/javascript', '.css': 'text/css', '.json': 'application/json', '.wasm': 'application/wasm', '.webp': 'image/webp', '.png': 'image/png', '.jpg': 'image/jpeg', '.svg': 'image/svg+xml', '.webm': 'audio/webm', '.woff2': 'font/woff2', '.glb': 'model/gltf-binary', '.ktx2': 'image/ktx2', '.bin': 'application/octet-stream' };

// ---------- Wer fragt? (docs/CREW.md 3.7) ----------
// Host muss die Adresse sein, auf der die Anfrage ankam (sonst könnte eine fremde Seite ihren Namen auf diesen Rechner zeigen lassen), Origin dieselbe Seite
const ip = (a) => String(a ?? '').replace(/^::ffff:/, ''), loop = (a) => ip(a).startsWith('127.');
// Mit PUBLIC_URL zählt auch die öffentliche Adresse. Den Rechner des Mitspielers nennt dann der Proxy (letzter Eintrag in X-Forwarded-For)
const PUB = (() => { const t = process.env.PUBLIC_URL; if (!t) return null; try { const u = new URL(t); if (/^https?:$/.test(u.protocol)) return u; } catch { /* Meldung unten */ } console.error(`PUBLIC_URL muss eine ganze Adresse sein, zum Beispiel https://echolot.example.com, nicht: ${t}\nPUBLIC_URL must be a full address, for example https://echolot.example.com, not: ${t}`); process.exit(1); })(), viaPub = (q) => !!PUB && q.headers.host === PUB.host;
const LISTEN = process.env.LISTEN || '127.0.0.1';
const hostOk = (q) => { if (viaPub(q)) return true; const a = ip(q.socket.localAddress), m = /^([a-z0-9.]{1,64})(?::(\d{1,5}))?$/i.exec(q.headers.host ?? ''); return !!m && +(m[2] ?? 80) === q.socket.localPort && (m[1] === a || (loop(a) && m[1].toLowerCase() === 'localhost')); };
const sameSite = (q) => hostOk(q) && q.headers.origin === (viaPub(q) ? PUB.origin : 'http://' + q.headers.host);

// ---------- Anmelden ----------
// Ohne geprüfte Sitzung gibt es nur /healthz, die Anmeldeseite auf / und den Weg /auth/… Die Sitzung liegt in einem Keks, den kein Skript lesen kann, und geht nur an den Anmeldedienst (Schnittstelle: server/login/README.md)
const LOGIN = (() => { const t = process.env.LOGIN_URL || 'https://echolot-login.vectrum.cc'; try { const u = new URL(t); if ((u.protocol === 'https:' || (u.protocol === 'http:' && /^(127\.\d+\.\d+\.\d+|localhost)$/.test(u.hostname))) && u.pathname === '/' && !u.search && !u.username) return u; } catch { /* Meldung unten */ } console.error(`LOGIN_URL muss eine ganze Adresse mit https sein, zum Beispiel https://login.example.com, nicht: ${t}\nLOGIN_URL must be a full address with https, for example https://login.example.com, not: ${t}`); process.exit(1); })();
/** Fragt den Anmeldedienst. null = nicht erreichbar oder keine Antwort von ihm, etwa die Seite eines Hotelnetzes */
const service = (method, p, { token, body, ms = 10000 } = {}, again = true) => new Promise((res) => {
  let t = '', size = 0; const q = (LOGIN.protocol === 'https:' ? https : http).request(LOGIN.origin + p, { method, headers: { ...(token && { Authorization: 'Bearer ' + token }), ...(body !== undefined && { 'Content-Type': 'application/json', 'Content-Length': Buffer.byteLength(body) }) } }, (a) => {
    a.setEncoding('utf8'); a.on('data', (d) => { t += d; if ((size += d.length) > 1e6) q.destroy(); }); a.on('error', () => done(null)); a.on('close', () => done(null)); a.on('end', () => { let o = null; try { o = t ? JSON.parse(t) : null; } catch { return done(null); } if (![200, 202, 204, 400, 401, 404, 409, 410, 413, 429].includes(a.statusCode) || (a.statusCode !== 204 && (!o || typeof o !== 'object'))) return done(null); done({ code: a.statusCode, text: t, o, later: a.headers['retry-after'] }); });
  }), timer = setTimeout(() => { again = false; q.destroy(); done(null); }, ms), done = (x) => { clearTimeout(timer); res(x); };
  /* eine alte Verbindung, die der Dienst gerade schloss */ q.on('error', () => { if (again && q.reusedSocket) { clearTimeout(timer); res(service(method, p, { token, body, ms }, false)); } else done(null); }); q.end(body);
});
/** Auf dem eigenen Rechner überdauern die letzten geprüften Spieler einen Neustart, damit die Kopie auch ohne Internet startet: ~/.echolot/known.json, nur für den Benutzer lesbar. Darin steht der Hash der Sitzung, nie die Sitzung selbst; herein kommt nur der Browser, der sie im Keks hat. Auf einem Server nie. Was mit der Datei nicht stimmt, zählt als nicht gemerkt */
const KEPT = (() => { if (PUB || !/^(127(\.\d+){3}|localhost|::1)$/i.test(LISTEN)) return null; try { const d = os.homedir(); return path.isAbsolute(d) ? path.join(d, '.echolot', 'known.json') : null; } catch { return null; } })(), DAYS = 90 * 864e5;
const kept = () => { try { if (!KEPT || fs.statSync(KEPT).size > 65536) return []; const l = JSON.parse(fs.readFileSync(KEPT, 'utf8')).players, t = Date.now(); return l.filter((x) => x && /^[\w-]{43}$/.test(x.session) && typeof x.account === 'string' && /^[\w-]{1,64}$/.test(x.account) && typeof x.email === 'string' && x.email.length < 320 && typeof x.login === 'string' && Number.isFinite(x.at) && t - x.at < DAYS).map((x) => ({ session: x.session, login: x.login, account: x.account, email: x.email, at: Math.min(x.at, t) })); } catch { return []; } };
/** Merkt sich einen Spieler (oder vergisst ihn: k = null). Andere Fenster dieses Programms schreiben in dieselbe Datei */
const keep = (session, k) => {
  if (!KEPT) return; const l = kept(), was = l.find((x) => x.session === session); if (k ? was && was.account === k.account && was.email === k.email && was.login === LOGIN.origin && Date.now() - was.at < 3600000 : !was) return;
  const tmp = `${KEPT}.${process.pid}`; try { fs.mkdirSync(path.dirname(KEPT), { recursive: true, mode: 0o700 }); fs.chmodSync(path.dirname(KEPT), 0o700); fs.rmSync(tmp, { force: true }); fs.writeFileSync(tmp, JSON.stringify({ players: [...l.filter((x) => x !== was), ...(k ? [{ session, login: LOGIN.origin, account: k.account, email: k.email, at: Date.now() }] : [])].slice(-8) }), { mode: 0o600, flag: 'wx' }); fs.renameSync(tmp, KEPT); }
  catch { for (const f of k ? [tmp] : [tmp, KEPT] /* lieber alle vergessen als einen Abgemeldeten behalten */) try { fs.rmSync(f, { force: true }); } catch { /* dann eben nicht */ } }
};
/** Geprüfte Spieler bleiben bekannt, solange dieses Programm läuft: Sie spielen auch, wenn der Dienst gerade fort ist */ const known = new Map(kept().filter((x) => x.login === LOGIN.origin).map((x) => [x.session, { account: x.account, email: x.email, until: 0 }])), /** Kekse, die der Dienst nicht kennt */ strange = new Map(), asking = new Map(), MINUTE = 60000, hash = (t) => crypto.createHash('sha256').update(t).digest('base64url'), put = (m, k, v, most) => { m.delete(k); m.set(k, v); if (m.size > most) m.delete(m.keys().next().value); };
const forget = (token) => { const id = hash(token); known.delete(id); keep(id, null); put(strange, id, Date.now(), 5000); for (const c of socks) if (c.token === token) c.s.destroy(); };
/** { account, email }, 'out' = keine Sitzung, 'down' = der Dienst antwortet nicht und der Spieler ist hier unbekannt */
const check = (token) => {
  if (!token) return 'out'; const id = hash(token), k = known.get(id), t = Date.now(); if (k && t < k.until) return k; if (t - (strange.get(id) ?? 0) < MINUTE) return 'out'; const a = asking.get(id); if (a) return a; if (!k && asking.size > 200) return 'down';
  const p = service('GET', '/api/me', { token, ms: 5000 }).then((x) => {
    asking.delete(id); if (strange.has(id) && Date.now() - strange.get(id) < MINUTE) return 'out'; /* inzwischen abgemeldet */ if (x?.code === 401) { forget(token); return 'out'; } if (x?.code === 200 && typeof x.o.account === 'string') return knows(token, x.o);
    const old = known.get(id); if (!old) return 'down'; old.until = Date.now() + MINUTE; return old; });
  asking.set(id, p); return p;
};
const knows = (token, o) => { const k = { account: o.account, email: String(o.email ?? ''), until: Date.now() + MINUTE }; strange.delete(hash(token)); put(known, hash(token), k, 20000); keep(hash(token), k); return k; };
// Kekse gelten für alle Ports eines Rechners, darum steht er im Namen. Mit https sorgt __Host- dafür, dass keine Nachbarseite sie setzen kann
const cookieName = (q, what) => (viaPub(q) && PUB.protocol === 'https:' ? `__Host-echolot-${what}` : `echolot-${what}-${q.socket.localPort}`), cookie = (q, what, form) => { if (!hostOk(q)) return ''; const n = cookieName(q, what) + '='; for (const c of String(q.headers.cookie ?? '').split(';')) { const t = c.trim(); if (t.startsWith(n) && form.test(t.slice(n.length))) return t.slice(n.length); } return ''; };
const bake = (q, what, value, seconds) => `${cookieName(q, what)}=${value}; Path=/; HttpOnly; SameSite=Lax; Max-Age=${seconds}${cookieName(q, what).startsWith('__Host-') ? '; Secure' : ''}`, sessionOf = (q) => cookie(q, 'session', /^[\w-]{20,200}$/);
const home = (q) => (viaPub(q) ? PUB.origin : `http://127.0.0.1:${q.socket.localPort}`), langOf = (q) => { const l = /[?&]lang=(de|en)(&|$)/.exec(q.url)?.[1]; return l ?? (/^\s*de\b/i.test(q.headers['accept-language'] ?? '') ? 'de' : 'en'); };

// Eigene kleine Seite ohne eine Datei des Spiels. Das Skript führt von localhost auf die Adresse, unter der man sich anmelden kann, und hebt die Einladung (#crew=…) für die Rückkehr auf. Die Sprache ist dieselbe wie im Spiel (src/core/i18n.ts): Was hier gewählt wird (?lang=…), gilt dort, und umgekehrt
const SCRIPT = "if(location.hostname==='localhost')location.replace(location.href.replace('//localhost','//127.0.0.1'));else{if(/^#crew=\\w{5}$/.test(location.hash))try{sessionStorage.setItem('echolot.invite',location.hash)}catch(e){}try{var u=new URL(location.href),k='echolot.lang',l=u.searchParams.get('lang'),s=localStorage.getItem(k);if(/^(de|en)$/.test(l))localStorage.setItem(k,l);else if(/^(de|en)$/.test(s)&&s!==document.documentElement.lang){u.searchParams.set('lang',s);location.replace(u.href)}}catch(e){}}", POLICY = `default-src 'none'; style-src 'unsafe-inline'; img-src data:; script-src 'sha256-${crypto.createHash('sha256').update(SCRIPT).digest('base64')}'; base-uri 'none'; form-action 'none'; frame-ancestors 'none'`;
const TEXTS = { in: { de: ['', 'Melde dich an, dann ist deine Reise auf jedem Computer dieselbe.', 'Anmelden'], en: ['', 'Sign in and your journey is the same on every computer.', 'Sign in'] }, down: { de: ['Die Anmeldung ist gerade nicht erreichbar.', 'Prüfe deine Internetverbindung oder warte einen Moment.', 'Noch einmal versuchen'], en: ["Signing in isn't possible right now.", 'Check your internet connection or wait a moment.', 'Try again'] }, failed: { de: ['Das Anmelden hat nicht geklappt.', 'Vielleicht hat es zu lange gedauert. Fang noch einmal von vorn an.', 'Noch einmal versuchen'], en: ["Signing in didn't work.", 'It may have taken too long. Start again from the beginning.', 'Try again'] } };
const page = (q, r, what, code = 200, to = '/auth/login', more = {}) => {
  const l = langOf(q), [title, text, button] = TEXTS[what][l], other = l === 'de' ? ['en', 'English'] : ['de', 'Deutsch'], b = Buffer.from(`<!doctype html><html lang="${l}"><head><meta charset="utf-8"><meta name="viewport" content="width=device-width,initial-scale=1"><title>ECHOLOT</title><link rel="icon" href="data:image/svg+xml,%3Csvg xmlns='http://www.w3.org/2000/svg' viewBox='0 0 32 32'%3E%3Cpath d='M0 0h32v32H0z'/%3E%3Cpath fill='%23FF7A33' d='M15 0h2v9h4l2 6-7 15-7-15 2-6h4z'/%3E%3C/svg%3E"><style>html,body{margin:0;height:100%;background:#000;color:#EDE6D6;font:1.15rem/1.5 Barlow,system-ui,sans-serif}main{min-height:100%;box-sizing:border-box;padding:2rem;display:flex;flex-direction:column;align-items:center;justify-content:center;text-align:center}h1{font-weight:500;font-size:clamp(2.4rem,9vw,5rem);letter-spacing:.3em;margin:0 0 1.5rem .3em}h2{font-weight:500;font-size:1.4rem;margin:0}p{max-width:32rem;margin:.6rem 0 2rem;opacity:.85}.go{color:#000;background:#FF7A33;text-decoration:none;font-weight:600;padding:.8rem 2.4rem}a:focus-visible{outline:.2rem solid #EDE6D6;outline-offset:.25rem}.l{color:inherit;opacity:.7;margin-top:2.5rem;font-size:1rem}</style></head><body><main><h1>ECHOLOT</h1>${title && `<h2>${title}</h2>`}<p>${text}</p><a class="go" autofocus href="${to}?lang=${l}">${button}</a><a class="l" lang="${other[0]}" href="/?lang=${other[0]}">${other[1]}</a></main><script>${SCRIPT}</script></body></html>`);
  r.writeHead(code, { 'X-Echolot': '1', 'Content-Type': 'text/html; charset=utf-8', 'Content-Length': b.length, 'Cache-Control': 'no-store', 'Content-Security-Policy': POLICY, 'Referrer-Policy': 'no-referrer', ...more }); r.end(q.method === 'HEAD' ? undefined : b);
};
const go = (r, to, cookies = []) => r.writeHead(302, { Location: to, 'Cache-Control': 'no-store', 'Referrer-Policy': 'no-referrer', ...(cookies.length && { 'Set-Cookie': cookies }) }).end();
async function auth(q, r, p) {
  if (q.method !== 'GET' || (p !== '/auth/login' && p !== '/auth/callback')) { r.writeHead(404).end(); return; } const u = new URL('http://x' + q.url);
  // Nur von einer Adresse aus, die der Anmeldedienst kennt
  if (!hostOk(q) || q.headers.host !== new URL(home(q)).host) { if (p !== '/auth/login') r.writeHead(400).end(); else if (/^localhost(:\d+)?$/i.test(q.headers.host ?? '') && hostOk(q)) go(r, home(q) + '/auth/login' + u.search); else if (PUB) go(r, PUB.origin + '/auth/login' + u.search); else r.writeHead(403, { 'Content-Type': 'text/plain; charset=utf-8' }).end('Anmelden geht nur unter der Adresse aus PUBLIC_URL oder am eigenen Rechner.\nSigning in only works at the address in PUBLIC_URL or on this computer itself.\n'); return; }
  const who = await check(sessionOf(q)), FORM = /^[\w-]{43}\.[\w-]{43}$/, kept = cookie(q, 'login', FORM), gone = bake(q, 'login', '', 0);
  if (p === '/auth/login') {
    if (typeof who === 'object') return go(r, '/'); if (who === 'down' || !(await service('GET', '/api/time', { ms: 5000 }))) return page(q, r, 'down', 503); const [state, verifier] = (kept /* ein zweiter Tab stört den ersten nicht */ || `${crypto.randomBytes(32).toString('base64url')}.${crypto.randomBytes(32).toString('base64url')}`).split('.');
    return go(r, `${LOGIN.origin}/authorize?${new URLSearchParams({ client: 'web', redirect_uri: home(q) + '/auth/callback', state, code_challenge: hash(verifier), code_challenge_method: 'S256', lang: langOf(q) })}`, [bake(q, 'login', `${state}.${verifier}`, 3600)]);
  }
  // Nur der Browser, der die Anmeldung begann, darf sie beenden: Sonst könnte jemand einem Spieler ein fremdes Konto unterschieben
  const [state, verifier] = kept.split('.'), given = u.searchParams.get('state') ?? '', code = u.searchParams.get('code') ?? ''; if (!kept || given.length !== state.length || !crypto.timingSafeEqual(Buffer.from(hash(given)), Buffer.from(hash(state)))) return typeof who === 'object' ? go(r, '/') : page(q, r, 'failed', 400);
  if (u.searchParams.get('error')) return go(r, '/', [gone]); if (!/^[\w-]{1,200}$/.test(code)) return page(q, r, 'failed', 400, undefined, { 'Set-Cookie': gone });
  const x = await service('POST', '/api/token', { body: JSON.stringify({ client: 'web', code, verifier, redirect_uri: home(q) + '/auth/callback' }) }); if (!x) return page(q, r, 'down', 503); if (x.code !== 200 || typeof x.o.account !== 'string' || !/^[\w-]{20,200}$/.test(x.o.token)) return page(q, r, 'failed', 400, undefined, { 'Set-Cookie': gone });
  knows(x.o.token, x.o); go(r, '/', [bake(q, 'session', x.o.token, 400 * 86400), gone]);
}
// Nur das, was das Spiel braucht. Die Seite nennt ihr Konto: Hat ein anderer Tab inzwischen ein anderes angemeldet, schreibt sie nicht dort hinein
const ID = '[0-9a-f]{8}(?:-[0-9a-f]{4}){3}-[0-9a-f]{12}', PASS = [['POST', '/api/play'], ['GET', '/api/play/' + ID], ['DELETE', '/api/play/' + ID], ['PUT', '/api/saves/(?:journey|crew|crews)'], ['POST', '/api/saves/(?:journey|crew)/earlier'], ['POST', '/api/sign-out']].map(([m, p]) => [m, new RegExp(`^${p}$`)]), MAXBODY = 100000;
async function api(q, r) {
  const say = (code, text, h = {}) => { if (!r.headersSent) r.writeHead(code, { ...(text && { 'Content-Type': 'application/json' }), 'Cache-Control': 'no-store', ...h }).end(text || undefined); }, no = (code, error, h) => say(code, JSON.stringify({ error }), h), out = { 'Set-Cookie': bake(q, 'session', '', 0) };
  if (!PASS.some(([m, p]) => m === q.method && p.test(q.url))) return no(404, 'not_found'); if (q.method === 'GET' ? !hostOk(q) : !sameSite(q)) return no(403, 'forbidden'); const token = sessionOf(q), bye = q.url === '/api/sign-out', who = await check(token);
  if (who === 'out') return no(401, 'signed_out', out); if (typeof who === 'object' && q.headers['x-echolot-account'] !== who.account) return no(401, 'signed_out'); if (who === 'down' && !bye) return no(503, 'unavailable');
  const parts = []; let size = 0; try { for await (const d of q) { if ((size += d.length) > MAXBODY) { no(413, 'too_large', { Connection: 'close' }); return; } parts.push(d); } } catch { return; }
  const x = await service(q.method, q.url, { token, body: size ? Buffer.concat(parts) : undefined }); if (bye || x?.code === 401) forget(token); if (!x) return no(503, 'unavailable', bye ? out : {}); say(x.code, x.code === 204 ? '' : x.text, { ...(x.later && /^\d{1,6}$/.test(x.later) && { 'Retry-After': x.later }), ...((bye || x.code === 401) && out) });
}

let realRoot; const handle = async (q, r) => {
  let p; try { if (q.url[0] !== '/') throw 0; p = decodeURIComponent(new URL('http://x' + q.url).pathname); if (p.includes('\0')) throw 0; } catch { r.writeHead(400).end(); return; }
  if (p === '/healthz') { r.writeHead(200, { 'Content-Type': 'text/plain', 'Cache-Control': 'no-store' }).end('ok'); return; } if (p.startsWith('/auth/')) return auth(q, r, p); if (p.startsWith('/api/')) return api(q, r);
  const who = await check(sessionOf(q)); if (typeof who !== 'object') { if (p === '/') page(q, r, who === 'down' ? 'down' : 'in', 200, who === 'down' ? '/' : undefined); else r.writeHead(who === 'down' ? 503 : 401, { 'Cache-Control': 'no-store' }).end(); return; }
  if (p === '/__crew') { r.writeHead(426, { Upgrade: 'websocket' }).end(); return; }
  const f = path.join(root, p.endsWith('/') ? p + 'index.html' : p); if (!f.startsWith(root + path.sep)) { r.writeHead(403).end(); return; }
  const answer = (size, send) => { const h = { 'X-Echolot': '1', 'Content-Type': T[path.extname(f)] ?? 'application/octet-stream', 'Cache-Control': f === index ? 'no-store' : p.includes('/assets/') ? 'private, max-age=3600' : 'private, no-cache', 'Cross-Origin-Resource-Policy': 'same-origin', 'X-Frame-Options': 'DENY', 'Accept-Ranges': 'bytes' };
    const m = /bytes=(\d*)-(\d*)/.exec(q.headers.range ?? ''); if (m && (m[1] || m[2])) { const a = m[1] ? +m[1] : Math.max(0, size - +m[2]), b = m[1] && m[2] ? Math.min(+m[2], size - 1) : size - 1; if (a > b) { r.writeHead(416).end(); return; } r.writeHead(206, { ...h, 'Content-Range': `bytes ${a}-${b}/${size}`, 'Content-Length': b - a + 1 }); if (q.method === 'HEAD') r.end(); else send({ start: a, end: b }); }
    else { r.writeHead(200, { ...h, 'Content-Length': size }); if (q.method === 'HEAD') r.end(); else send(); } };
  const file = () => fs.stat(f, (e, s) => { if (e || !s.isFile()) { r.writeHead(404).end(); return; }
    // Die Startseite erfährt, wer spielt und dass es hier eine Vermittlung gibt; das übrige Spiel geht unverändert hinaus
    if (f === index) { fs.readFile(f, 'utf8', (x, t) => { if (x) { r.writeHead(404).end(); return; } const b = Buffer.from(t.replace('</head>', () => `<meta name="echolot-crew" content=""><meta name="echolot-account" content="${JSON.stringify({ account: who.account, email: who.email }).replace(/&/g, '&amp;').replace(/"/g, '&quot;').replace(/</g, '&lt;')}"></head>`)); answer(b.length, (o) => r.end(o ? b.subarray(o.start, o.end + 1) : b)); }); return; }
    answer(s.size, (o) => { const st = fs.createReadStream(f, o); st.on('error', () => r.destroy()); r.on('close', () => st.destroy()); st.pipe(r); }); });
  // Auch keine Verknüpfung, die aus dem Ordner hinausführt
  fs.realpath(f, (e, x) => { if (e || !x.startsWith((realRoot ??= fs.realpathSync(root)) + path.sep)) r.writeHead(404).end(); else file(); });
};

// ---------- Vermittlung für die Mannschaft: WebSocket auf /__crew ----------
// Hinein: {"j": Raum, "k": eigener Schlüssel}, {"p": ganzes Objekt}, {"l": 1}. Hinaus: {"w": Kennung, "s": alle}, {"s": {Kennung: Objekt | null}}, alle 5 s {} als Lebenszeichen.
// Behalten wird je Spieler nur das neueste Objekt; wer langsam liest, bekommt weniger Zwischenstände, nie einen Rückstau. Die Kennung ist der Hash des Schlüssels: Nach einem Abriss ist man wieder derselbe, auch nach einem Neustart dieses Programms, und niemand kann sich für einen anderen ausgeben
const MAXFRAME = 6144, MAXROOM = 8, MAXSOCK = 32, /** je fremdem Rechner, damit einer allein nicht alles belegt */ MAXADDR = 8, /** bleiben für diesen Rechner frei */ OWN = 4, RATE = 60, /* nach einem Stocken im Funknetz kommt alles auf einmal */ BURST = 300, SLOW = 65536, rooms = new Map(), socks = new Set(); let beat = null, beats = 0;
const frame = (op, b) => { const n = b.length, h = n < 126 ? Buffer.from([0x80 | op, n]) : n < 65536 ? Buffer.from([0x80 | op, 126, n >> 8, n & 255]) : Buffer.from([0x80 | op, 127, 0, 0, 0, 0, n >>> 24, (n >> 16) & 255, (n >> 8) & 255, n & 255]); return Buffer.concat([h, b]); };
const out = (c, op, b) => { if (!c.shut && c.s.writable) c.s.write(frame(op, Buffer.from(b))); };
const flush = (c) => { c.timer = null; if (c.shut || !c.dirty.size || c.s.writableLength > SLOW) return; /* „drain“ holt es nach */ const r = rooms.get(c.room); c.sent = Date.now(); out(c, 1, `{"s":{${[...c.dirty].map((id) => `"${id}":${r?.get(id)?.data ?? 'null'}`).join()}}}`); c.dirty.clear(); };
const tell = (id, room, not) => { for (const c of rooms.get(room)?.values() ?? []) if (c !== not) { c.dirty.add(id); if (c.dirty.size > 64) c.s.destroy(); else c.timer ??= setTimeout(flush, Math.max(0, 33 - (Date.now() - c.sent)), c); } };
const gone = (c) => { const r = rooms.get(c.room); clearTimeout(c.timer); if (r?.get(c.id) !== c) return; r.delete(c.id); if (r.size) tell(c.id, c.room); else rooms.delete(c.room); };
const shut = (c, code) => { if (c.shut) return; const b = Buffer.alloc(2); b.writeUInt16BE(code); if (c.s.writable) c.s.end(frame(8, b)); c.shut = true; c.buf = Buffer.alloc(0); gone(c); setTimeout(() => c.s.destroy(), 1000).unref(); };
const message = (c, text) => {
  const m = JSON.parse(text); if (!m || typeof m !== 'object' || Array.isArray(m)) return shut(c, 1008);
  if (typeof m.j === 'string' && !c.room) {
    if (!/^crew-[a-z0-9]{5}$/.test(m.j) || (m.k !== undefined && !(typeof m.k === 'string' && /^[\w-]{16,64}$/.test(m.k)))) return shut(c, 1008); const id = crypto.createHash('sha256').update(`${m.j}|${m.k ?? crypto.randomUUID()}`).digest('base64url').slice(0, 12), r = rooms.get(m.j) ?? new Map(), old = r.get(id); if (!old && r.size >= MAXROOM) return shut(c, 4001);
    c.id = id; c.room = m.j; if (old) c.data = old.data; r.set(id, c); rooms.set(m.j, r); if (old) shut(old, 4002); out(c, 1, `{"w":"${id}","s":{${[...r.values()].filter((o) => o !== c).map((o) => `"${o.id}":${o.data}`).join()}}}`); tell(id, m.j, c);
  } else if (c.room && m.p && typeof m.p === 'object' && !Array.isArray(m.p)) { const t = JSON.stringify(m.p); /* 1e20 wird beim Schreiben länger */ if (Buffer.byteLength(t) > MAXFRAME) return shut(c, 1009); c.data = t; tell(c.id, c.room, c); } else shut(c, c.room && m.l === 1 ? 1000 : 1008);
};
const receive = (c, d) => {
  if (c.shut) return; c.seen = Date.now(); let b = c.buf.length ? Buffer.concat([c.buf, d]) : d;
  while (b.length >= 2) {
    const op = b[0] & 15, n7 = b[1] & 127; let n = n7, o = 2; if (b[0] & 0x70 || !(b[1] & 0x80) || (op > 7 && n > 125) || ![0, 1, 2, 8, 9, 10].includes(op)) return shut(c, 1002); if (!(b[0] & 0x80) || op === 0 || op === 2) return shut(c, 1003);
    if (n7 === 127) return shut(c, 1009); if (n7 === 126) { if (b.length < 4) break; n = b.readUInt16BE(2); o = 4; } if (n > MAXFRAME) return shut(c, 1009); if (b.length < o + 4 + n) break;
    c.left = Math.min(BURST, c.left + ((c.seen - c.last) / 1000) * RATE); c.last = c.seen; if (--c.left < 0) return shut(c, 1008);
    const k = b.subarray(o, o + 4), p = Buffer.from(b.subarray(o + 4, o + 4 + n)); for (let i = 0; i < n; i++) p[i] ^= k[i & 3]; b = b.subarray(o + 4 + n);
    if (op === 8) return shut(c, 1000); if (op === 9 && c.s.writableLength < SLOW) out(c, 10, p); if (op === 1) { let t; try { t = new TextDecoder('utf-8', { fatal: true }).decode(p); message(c, t); } catch { return shut(c, 1007); } if (c.shut) return; }
  }
  c.buf = Buffer.from(b); /* Kopie, damit kein großer Block hängen bleibt */
};
const pulse = () => { const t = Date.now(), ping = ++beats % 3 === 0; for (const token of new Set([...socks].map((c) => c.token))) void check(token); /* wirft beendete Sitzungen hinaus */ for (const c of socks) { if (t - c.seen > 40000) c.s.destroy(); else if (!c.room && t - c.born > 10000) shut(c, 1008); else if (c.s.writableLength === 0) { out(c, 1, '{}'); if (ping) out(c, 9, ''); } } };
async function upgrade(q, s, head) {
  s.on('error', () => s.destroy()); const no = (code, text) => { s.end(`HTTP/1.1 ${code} ${text}\r\nConnection: close\r\nContent-Length: 0\r\n\r\n`); setTimeout(() => s.destroy(), 1000).unref(); }, key = q.headers['sec-websocket-key'] ?? ''; s.on('end', () => s.destroy());
  if (q.url !== '/__crew') return no(404, 'Not Found'); if (!sameSite(q)) return no(403, 'Forbidden'); if (q.method !== 'GET' || String(q.headers.upgrade).toLowerCase() !== 'websocket' || q.headers['sec-websocket-version'] !== '13' || !/^[A-Za-z0-9+/]{22}==$/.test(key)) return no(400, 'Bad Request'); const token = sessionOf(q), who = await check(token); if (s.destroyed) return; if (typeof who !== 'object') return no(...(who === 'down' ? [503, 'Service Unavailable'] : [401, 'Unauthorized'])); const from = viaPub(q) ? String(q.headers['x-forwarded-for'] ?? '').split(',').pop().trim() || ip(s.remoteAddress) : ip(s.remoteAddress); if (socks.size >= MAXSOCK || (!loop(from) && ([...socks].filter((c) => !loop(c.from)).length >= MAXSOCK - OWN || [...socks].filter((c) => c.from === from).length >= MAXADDR))) return no(503, 'Service Unavailable');
  const t = Date.now(), c = { s, from, token, id: '', room: '', data: '{}', dirty: new Set(), timer: null, sent: 0, buf: Buffer.alloc(0), seen: t, born: t, last: t, left: BURST, shut: false }; s.setTimeout(0); s.setNoDelay(true); s.write(`HTTP/1.1 101 Switching Protocols\r\nUpgrade: websocket\r\nConnection: Upgrade\r\nSec-WebSocket-Accept: ${crypto.createHash('sha1').update(key + '258EAFA5-E914-47DA-95CA-C5AB0DC85B11').digest('base64')}\r\n\r\n`);
  socks.add(c); beat ??= setInterval(pulse, 5000); s.on('close', () => { c.shut = true; gone(c); socks.delete(c); if (!socks.size) { clearInterval(beat); beat = null; } }); s.on('drain', () => flush(c)); s.on('data', (d) => receive(c, d)); if (head.length) receive(c, head);
}

const srv = http.createServer((q, r) => void handle(q, r).catch(() => r.destroy())).on('upgrade', (q, s, head) => void upgrade(q, s, head).catch(() => s.destroy()));
const say = (u) => console.log(`\n  ECHOLOT läuft:       ${u}\n  ECHOLOT is running:  ${u}\n\n  Dieses Fenster offen lassen, solange du spielst. Beenden mit Strg+C\n  Keep this window open while you play. Press Ctrl+C to quit\n`);
const open = (u) => { if (process.argv.includes('--no-open')) return; const c = process.platform === 'darwin' ? ['open', [u]] : process.platform === 'win32' ? ['cmd', ['/c', 'start', '', u]] : ['xdg-open', [u]]; try { spawn(c[0], c[1], { stdio: 'ignore', detached: true }).on('error', () => {}).unref(); } catch { /* Browser bitte selbst öffnen */ } };
let port = +(process.env.PORT || 4280); const first = port, addr = (n) => `http://127.0.0.1:${n}/`;
// Läuft ECHOLOT schon, wird dieselbe Adresse benutzt: Spielstand und Einstellungen hängen im Browser an ihr
const mine = (n) => new Promise((res) => { const q = http.request(addr(n), { method: 'HEAD', timeout: 1500 }, (a) => { a.resume(); res(a.headers['x-echolot'] === '1'); }); q.on('error', () => res(false)); q.on('timeout', () => { q.destroy(); res(false); }); q.end(); });
srv.on('error', async (e) => {
  if (e.code !== 'EADDRINUSE' || port >= first + 20) { console.error(e.message); process.exit(1); }
  if (await mine(port)) { console.log(`\n  ECHOLOT läuft schon:         ${addr(port)}\n  ECHOLOT is already running:  ${addr(port)}\n`); open(addr(port)); setTimeout(() => process.exit(0), 600); return; } srv.listen(++port, LISTEN);
});
srv.on('listening', () => { say(addr(port)); open(addr(port)); }); srv.listen(port, LISTEN);
