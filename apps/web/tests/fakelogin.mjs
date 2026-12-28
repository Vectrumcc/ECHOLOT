// Kleiner Ersatz für den Anmeldedienst, streng nach server/login/README.md: Anmelden, Zug, Spielstände. Alles im Speicher. Genutzt von login.mjs, sync.mjs, relay.mjs, net-browser.mjs und crew.mjs
//   const dienst = await fakeLogin(); … LOGIN_URL: dienst.url … await dienst.close()
import http from 'node:http'; import crypto from 'node:crypto'; import fs from 'node:fs'; import os from 'node:os'; import path from 'node:path';
const UUID = /^[0-9a-f]{8}(-[0-9a-f]{4}){3}-[0-9a-f]{12}$/i, SLOTS = ['journey', 'crew', 'crews'], MOST = 65536, sha = (t) => crypto.createHash('sha256').update(t).digest('base64url'), rnd = () => crypto.randomBytes(32).toString('base64url');

/** start.mjs merkt sich Spieler im eigenen Ordner des Benutzers. Jede Prüfung, die es startet, gibt ihm dafür einen leeren, der am Ende verschwindet */
export const scratchHome = () => { const d = fs.mkdtempSync(path.join(os.tmpdir(), 'echolot-')); process.on('exit', () => fs.rmSync(d, { recursive: true, force: true })); return { HOME: d, USERPROFILE: d }; };

export async function fakeLogin({ port = 0, webUrl = 'https://echolot.example.com' } = {}) {
  const F = {
    url: '', /** Dienst nicht erreichbar: 'fort' = Verbindung bricht ab, 'krank' = 502 von einem Proxy davor, 'stumm' = keine Antwort */ down: '', /** Zeit des Dienstes geht so viele ms vor */ ahead: 0, /** Fristen in ms: so lange still, dann ist der Zug frei; so lange wartet höchstens der Nächste */ silent: 10000, patience: 8000, /** jede Anfrage: Methode, Pfad, Kopfzeilen, Körper */ log: [], /** darf je Anfrage eingreifen: (method, path) => 'verschlucken' (ausführen, Antwort fehlt) | undefined */ meddle: null,
    accounts: new Map(), sessions: new Map(), codes: new Map(), now: () => Date.now() + F.ahead,
    account(name) { let a = F.accounts.get(name); if (!a) F.accounts.set(name, (a = { id: crypto.randomUUID(), email: name[0] + '…@example.com', turn: null, seen: 0, want: null, wantAt: 0, beaten: [], saves: {}, earlier: [] })); return a; },
    /** Sitzung ohne den Weg über die Seiten */ session(name, client = 'web') { const t = rnd(); F.sessions.set(t, { name, client }); return t; },
    /** überall abmelden */ end(name) { for (const [t, s] of F.sessions) if (s.name === name) F.sessions.delete(t); },
    /** wie die Kontoseite: ein früherer Stand gilt wieder, der Zug ist weg */ bringBack(name, slot, version) { const a = F.account(name), e = a.earlier.find((x) => x.version === version); a.saves[slot] = { version: crypto.randomUUID(), played_at: F.now(), data: e.data, by: e.by }; a.turn = null; },
    close: () => new Promise((r) => { srv.closeAllConnections?.(); srv.close(r); }),
  };
  const aside = (a, slot, s, why) => { if (slot === 'crews' || !s || s.data === null) return; const old = a.earlier.find((e) => e.slot === slot && e.version === s.version); if (old) old.why = why; else a.earlier.push({ slot, ...s, why }); };
  const srv = http.createServer((q, r) => {
    let text = ''; q.setEncoding('utf8'); q.on('data', (d) => (text += d)); q.on('end', () => {
      const u = new URL(q.url, 'http://x'), p = u.pathname; F.log.push({ method: q.method, path: p, query: u.search, headers: q.headers, text });
      if (F.down === 'fort') { q.socket.destroy(); return; } if (F.down === 'krank') { r.writeHead(502, { 'Content-Type': 'text/html' }).end('<h1>Bad gateway</h1>'); return; } if (F.down === 'stumm') return;
      const what = F.meddle?.(q.method, p), json = (code, o, h = {}) => { if (what === 'verschlucken') { q.socket.destroy(); return; } r.writeHead(code, { 'Content-Type': 'application/json', 'Cache-Control': 'no-store', 'Set-Cookie': 'fremd=1' /* darf nie beim Spieler ankommen */, ...h }).end(o === null ? undefined : JSON.stringify(o)); }, no = (code, error, more = {}) => json(code, { error, ...more });
      if (p === '/favicon.ico') { r.writeHead(204).end(); return; } if (p === '/healthz') { r.writeHead(200).end('ok'); return; } if (p === '/authorize') { pages(u, r); return; }
      const body = () => { try { const o = JSON.parse(text); return o && typeof o === 'object' ? o : {}; } catch { return {}; } };
      if (p === '/api/time') return json(200, { now: F.now() });
      if (p === '/api/token' && q.method === 'POST') { const b = body(), c = F.codes.get(b.code); F.codes.delete(b.code); if (!c || c.until < Date.now() || b.client !== 'web' || c.redirect !== b.redirect_uri || typeof b.verifier !== 'string' || sha(b.verifier) !== c.challenge) return no(400, 'bad_request'); const a = F.account(c.name); return json(200, { token: F.session(c.name), account: a.id, email: a.email }); }
      const token = /^Bearer (\S+)$/.exec(q.headers.authorization ?? '')?.[1], s = F.sessions.get(token); if (!s) return no(401, 'signed_out'); const a = F.account(s.name), now = F.now();
      if (p === '/api/me' && q.method === 'GET') return json(200, { account: a.id, email: a.email, now }); if (p === '/api/sign-out' && q.method === 'POST') { F.sessions.delete(token); return json(204, null); }
      if (p === '/api/pass') return json(200, { pass: 'v1.0.x.x', expires: now + 864e5 });
      let m; if (p === '/api/play' && q.method === 'POST') {
        const { turn } = body(); if (!UUID.test(turn)) return no(400, 'bad_request'); const given = () => { a.turn = turn; a.seen = Date.now(); json(200, { now, saves: Object.fromEntries(SLOTS.map((k) => [k, a.saves[k] ?? null])) }); };
        if (a.beaten.includes(turn)) { a.beaten = a.beaten.filter((x) => x !== turn); return no(410, 'gone'); } if (a.turn === turn) return given(); const mine = a.want === turn; if (a.want && !mine) a.beaten.push(a.want);
        if (!a.turn || Date.now() - a.seen > F.silent || (mine && Date.now() - a.wantAt >= F.patience)) { a.want = null; return given(); } if (!mine) { a.want = turn; a.wantAt = Date.now(); } return json(202, { wait: true });
      }
      if ((m = /^\/api\/play\/([^/]+)$/.exec(p))) { if (!UUID.test(m[1])) return no(400, 'bad_request'); if (q.method === 'GET') { if (a.turn !== m[1]) return no(410, 'gone'); a.seen = Date.now(); return json(200, { wanted: !!a.want, now }); } if (q.method === 'DELETE') { if (a.turn === m[1]) a.turn = null; if (a.want === m[1]) a.want = null; return json(204, null); } }
      if ((m = /^\/api\/saves\/(journey|crew|crews)(\/earlier)?$/.exec(p))) {
        const slot = m[1], b = body(), size = b.data === undefined ? 0 : JSON.stringify(b.data).length, fits = b.data === null || (typeof b.data === 'object' && Array.isArray(b.data) === (slot === 'crews')); if (size > MOST) return no(413, 'too_large'); if (!UUID.test(b.version) || !Number.isInteger(b.played_at) || !fits) return no(400, 'bad_request'); const next = { version: b.version, played_at: Math.min(b.played_at, now), data: b.data, by: s.client };
        if (m[2]) { if (q.method !== 'POST' || slot === 'crews') return no(404, 'not_found'); if (b.data === null) return no(400, 'bad_request'); aside(a, slot, next, 'aside'); return json(204, null); }
        if (q.method === 'PUT') { if (!UUID.test(b.turn) || !(b.base === null || UUID.test(b.base)) || ![undefined, null, 'new', 'aside'].includes(b.keep)) return no(400, 'bad_request'); const was = a.saves[slot] ?? null, mine = a.turn === b.turn; if (mine) a.seen = Date.now(); if (was?.version === b.version) return mine ? json(200, { version: b.version }) : no(410, 'gone'); if (!mine) { aside(a, slot, next, 'aside'); return no(410, 'gone'); } if ((was?.version ?? null) !== b.base) return no(409, 'conflict', { save: was }); if (b.keep) aside(a, slot, was, b.keep); a.saves[slot] = next; return json(200, { version: b.version }); }
      }
      no(404, 'not_found');
    });
  });
  /** Statt der echten Seiten: ein Knopf je Konto und einer zum Abbrechen */
  const pages = (u, r) => {
    const g = (k) => u.searchParams.get(k) ?? '', to = g('redirect_uri'), local = /^http:\/\/127\.0\.0\.1:(\d{4,5})\/auth\/callback$/.exec(to), ok = g('client') === 'web' && ((local && +local[1] >= 1024 && +local[1] <= 65535) || to === webUrl + '/auth/callback') && /^[\w-]{16,200}$/.test(g('state')) && /^[\w-]{43}$/.test(g('code_challenge')) && g('code_challenge_method') === 'S256' && ['de', 'en'].includes(g('lang')); if (!ok) { r.writeHead(400, { 'Content-Type': 'text/html' }).end('falscher Aufruf'); return; }
    const back = (q) => `${to}?${new URLSearchParams({ ...q, state: g('state') })}`, name = g('als'); if (g('nein')) { r.writeHead(303, { Location: back({ error: 'access_denied' }) }).end(); return; }
    if (name) { const code = rnd(); F.codes.set(code, { name, redirect: to, challenge: g('code_challenge'), until: Date.now() + 60000 }); r.writeHead(200, { 'Content-Type': 'text/html' }).end(`<!doctype html><meta http-equiv="refresh" content="0;url=${back({ code }).replace(/&/g, '&amp;')}"><a href="${back({ code }).replace(/&/g, '&amp;')}">weiter</a>`); return; }
    r.writeHead(200, { 'Content-Type': 'text/html; charset=utf-8' }).end(`<!doctype html>${['anna', 'bert'].map((n) => `<p><a id="${n}" href="${(u.search + '&als=' + n).replace(/&/g, '&amp;')}">${n}</a>`).join('')}<p><a id="nein" href="${(u.search + '&nein=1').replace(/&/g, '&amp;')}">nein</a>`);
  };
  await new Promise((r) => srv.listen(port, '127.0.0.1', r)); F.url = `http://127.0.0.1:${srv.address().port}`; return F;
}
