import type { UI } from '../ui/ui'; import { h } from '../ui/dom'; import { L, LANG } from '../core/i18n'; import { useVault } from '../core/settings'; import { MISSIONS } from '../story/missions'; import { type End, type Reply, type Start, Sync } from './sync';
const TURN = 'echolot.turn', /** steht auch in start.mjs */ INVITE = 'echolot.invite', /** Konto, mit dem hier zuletzt gespielt wurde */ OWNER = 'echolot.account', LIMIT = 60000 /* so viel nimmt der Browser einer Seite beim Schließen noch ab */;
const tab = { get: (k: string) => { try { return sessionStorage.getItem(k); } catch { return null; } }, set: (k: string, v: string | null) => { try { if (v === null) sessionStorage.removeItem(k); else sessionStorage.setItem(k, v); } catch { /* privat */ } } };
/** Das Konto, mit dem gespielt wird. start.mjs schreibt es in die Startseite; ohne (npm run dev, Prüfstände) bleibt alles in diesem Browser. Die Sitzung selbst kennt nur start.mjs */
export class Account {
  readonly sync: Sync; private started: Promise<void>; private playing = false;
  static here(ui: UI): Account | null { let a: any; try { a = JSON.parse(document.querySelector<HTMLMetaElement>('meta[name="echolot-account"]')?.content ?? 'null'); } catch { a = null; } return a && typeof a.account === 'string' ? (ui.account = new Account(ui, a.account, String(a.email ?? ''))) : null; }
  private constructor(private ui: UI, private id: string, readonly email: string) {
    // Die Einladung wartete auf die Rückkehr von der Anmeldung
    const invite = tab.get(INVITE), turn = tab.get(TURN); tab.set(INVITE, null); tab.set(TURN, null); /* ein verdoppelter Tab hat ihn damit nicht */ if (invite && !location.hash) history.replaceState(null, '', location.pathname + location.search + invite);
    let storage: Storage | null = null; try { storage = localStorage; } catch { /* gesperrt */ }
    this.sync = new Sync(id, { storage, turn, missions: MISSIONS.map((m) => m.id), send: (m, p, b, last) => this.send(m, p, b, last), save: () => ui.g.get('story')?.autosave?.(), end: (why) => this.over(why) }); useVault(this.sync);
    addEventListener('storage', (e) => this.sync.stored((e as StorageEvent).key)); addEventListener('online', () => this.sync.wake()); document.addEventListener('visibilitychange', () => { if (document.hidden) this.sync.hide(); }); addEventListener('pagehide', () => { if (!this.playing) this.leave(); }); addEventListener('pageshow', (e) => { if ((e as PageTransitionEvent).persisted) location.reload(); /* der Zug ist vergeben */ });
    this.started = this.start();
  }
  /** Erst danach darf das Menü nach Spielständen sehen */ async begin() { await this.started; this.playing = true; addEventListener('pagehide', () => this.leave()); /* nach dem Speichern der Handlung, die sich in init() anmeldet */ }
  private leave() { const t = this.sync.leave(); if (t) tab.set(TURN, t); }
  /** Ein anderes Programm auf diesem Rechner könnte dem Browser eine fremde Anmeldung unterschieben (Kekse gelten für alle Ports). Darum sagt die Seite, wenn es plötzlich ein anderes Konto ist */
  private async who() { let was: string | null = null; try { was = localStorage.getItem(OWNER); } catch { /* gesperrt */ } if (was && was !== this.id) { await new Promise<void>((res) => this.ui.menus.notice(this.page('other', () => void this.signOut(true), res))); this.ui.menus.notice(null); } try { localStorage.setItem(OWNER, this.id); } catch { /* voll */ } }
  private async start() {
    await this.who();
    for (; ;) {
      const r = await this.sync.claim(); if (r === 'on') return; if (r === 'offline' && (await new Promise<boolean>((res) => this.ui.menus.notice(this.page('offline', () => res(false), () => res(true)))))) { this.sync.offline(); this.ui.menus.notice(null); return; }
      if (r !== 'offline') await new Promise<void>((res) => this.ui.menus.notice(this.page(r, res))); this.ui.menus.notice(null);
    }
  }
  /** Das Spiel hier ist zu Ende */
  private over(why: End) {
    const again = () => location.reload(); if (this.ui.menus.booting) { this.ui.menus.notice(this.page(why, again)); this.started = new Promise(() => { }); return; }
    this.ui.g.crew?.bow(); const q = this.page(why, again), b = q.querySelector<HTMLElement>('.btn'); this.ui.finish({ el: h('div', { class: 'screen choose', role: 'alertdialog', 'aria-label': q.querySelector('h2')!.textContent, tabindex: -1 }, q), focus: b, back: () => false }); q.classList.add('q');
  }
  private page(why: Exclude<Start, 'on'> | 'other', go: () => void, first?: () => void): HTMLElement {
    const signIn = () => { if (/^#crew=\w{5}$/.test(location.hash)) tab.set(INVITE, location.hash); location.href = '/auth/login?lang=' + LANG; };
    const [title, text, button, f] = ({
      offline: [L('Du bist offline', 'You are offline'), L('Dein Fortschritt wird auf diesem Computer gespeichert und beim nächsten Start mit Verbindung abgeglichen.', 'Your progress is saved on this computer and synced the next time you start the game online.'), L('Noch einmal versuchen', 'Try again'), go],
      taken: [L('Du spielst jetzt auf einem anderen Computer', 'You are playing on another computer now'), L('Oder in einem anderen Fenster. Hier geht es mit dem neuesten Stand weiter, sobald du willst. Sonst schließ diese Seite einfach.', 'Or in another window. Whenever you like, you can go on here from the newest save. Otherwise simply close this page.'), L('Hier weiterspielen', 'Continue here'), go],
      out: [L('Du bist abgemeldet', 'You are signed out'), L('Melde dich wieder an, dann geht es weiter. Dein Fortschritt ist auf diesem Computer gespeichert.', 'Sign in again to go on. Your progress is saved on this computer.'), L('Anmelden', 'Sign in'), signIn],
      old: [L('Bitte aktualisiere ECHOLOT', 'Please update ECHOLOT'), L('Dein Spielstand stammt aus einer neueren Fassung des Spiels. Lade die Seite neu, oder hol dir die neue Fassung, wenn du eine heruntergeladene Kopie spielst.', 'Your save comes from a newer version of the game. Reload the page, or get the new version if you play a downloaded copy.'), L('Neu laden', 'Reload'), () => location.reload()],
      other: [L('Du spielst jetzt mit einem anderen Konto', 'You are playing with another account now'), L(`Angemeldet ist ${this.email}. Zuletzt wurde hier mit einem anderen Konto gespielt.`, `Signed in as ${this.email}. Somebody last played here with another account.`), L('Abmelden', 'Sign out'), go],
    } as Record<string, [string, string, string, () => void]>)[why];
    const b = h('button', { class: first ? 'btn' : 'btn go', onclick: f }, button);
    return h('div', null, h('h2', { style: 'font:300 2.7rem/1.1 var(--cond)' }, title), h('p', { style: 'margin:1rem 0' }, text), h('div', { class: 'btns' }, first ? h('button', { class: 'btn go', onclick: first }, why === 'other' ? L('Weiterspielen', 'Keep playing') : L('Offline spielen', 'Play offline')) : null, b));
  }
  /** early: noch vor dem Abgleich. Was von diesem Konto hier offen ist, bleibt dann liegen */ async signOut(early = false) { const clean = !early || (await this.sync.finish()); await this.send('POST', '/api/sign-out'); if (clean) this.sync.clear(); if (!early) try { localStorage.removeItem(OWNER); } catch { /* gesperrt */ } location.href = '/'; }
  private async send(method: string, path: string, body?: unknown, last = false): Promise<Reply> {
    const text = body === undefined ? undefined : JSON.stringify(body), stop = new AbortController(), timer = setTimeout(() => stop.abort(), 12000);
    try { const r = await fetch(path, { method, body: text, headers: { 'X-Echolot-Account': this.id, ...(text !== undefined && { 'Content-Type': 'application/json' }) }, cache: 'no-store', credentials: 'same-origin', signal: stop.signal, keepalive: last && new Blob([text ?? '']).size < LIMIT }); if (r.status >= 500) return null; const t = await r.text(); return { code: r.status, body: t ? JSON.parse(t) : null, later: Number(r.headers.get('Retry-After')) || undefined }; } catch { return null; } finally { clearTimeout(timer); }
  }
}
