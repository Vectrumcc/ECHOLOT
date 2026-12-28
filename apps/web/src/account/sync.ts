/** Abgleich der Spielstände mit dem Konto (Schnittstelle: server/login/README.md). Jeder Stand gilt zuerst hier und liegt sofort im Speicher des Browsers, ein Eintrag je Konto und Platz; daneben steht, welche Fassung der Dienst zuletzt hatte. Hochgeladen wird nebenher.
 *  Nur ein Spiel je Konto ist am Zug; ein zweiter Tab zählt wie ein zweiter Rechner. Ohne Browser und ohne Seiten: Die Prüfungen laufen in Node (tests/sync.mjs) */
export type Slot = 'journey' | 'crew' | 'crews'; const SLOTS: Slot[] = ['journey', 'crew', 'crews'], KEY: Record<Slot, string> = { journey: 'echolot.save.v1', crew: 'echolot.coop.v1', crews: 'echolot.coop.v1.alt' };
/** Warum das Spiel hier zu Ende ist: woanders weitergespielt, Sitzung beendet */ export type End = 'taken' | 'out';
export type Start = 'on' | 'offline' | 'old' /* Stand aus einer neueren Fassung des Spiels */ | End;
/** null = nicht erreichbar */ export type Reply = { code: number; body: any; /** Sekunden */ later?: number } | null;
interface Box { getItem(k: string): string | null; setItem(k: string, v: string): void; removeItem(k: string): void }
/** Fristen in ms: Hochladen je Platz, Frage nach dem Zug, längste Pause ohne Verbindung, neuer Versuch beim Start, Warten auf den Zug */ const PACE = { every: 5000, ask: 3000, most: 30000, again: 1000, wait: 500 };
export interface Options { storage: Box | null; send(method: string, path: string, body?: unknown, last?: boolean): Promise<Reply>; /** jetzt sichern, was sonst erst beim nächsten Speicherpunkt käme */ save(): void; end(why: End): void; /** Zug, den die Seite vor dem Neuladen hatte */ turn?: string | null; clock?: () => number; pace?: typeof PACE }
/** Stand eines Platzes. Geändert ist er, solange `version` nicht `base` ist */ interface Note { /** hatte der Dienst zuletzt */ base: string | null; version: string | null; /** zuletzt gespielt, nach der Uhr des Dienstes */ at: number; /** nach der eigenen Uhr, der Unterschied war unbekannt */ raw?: 1; keep?: 'new' | 'aside'; /** hinausgegangen, Antwort noch offen */ sent?: string[]; data: any }
/** kommt zu den früheren Ständen */ interface Lost { slot: Slot; version: string; at: number; data: any }
interface Save { version: string; played_at: number; data: any }
const uuid = () => { const b = crypto.getRandomValues(new Uint8Array(16)); b[6] = (b[6] & 15) | 64; b[8] = (b[8] & 63) | 128; const s = [...b].map((x) => x.toString(16).padStart(2, '0')).join(''); return `${s.slice(0, 8)}-${s.slice(8, 12)}-${s.slice(12, 16)}-${s.slice(16, 20)}-${s.slice(20)}`; };
const same = (a: unknown, b: unknown) => JSON.stringify(a ?? null) === JSON.stringify(b ?? null), sleep = (ms: number) => new Promise<void>((r) => setTimeout(r, ms)), late = (d: any) => d?.v > 1 || d?.save?.v > 1, newer = (d: any) => (Array.isArray(d) ? d.some(late) : late(d));

export class Sync {
  readonly turn: string; private state: 'start' | 'on' | 'offline' | 'over' = 'start'; private diff: number | null = null; private pace: typeof PACE; private clock: () => number; private memory: Partial<Record<Slot, Note>> = {}; private lostMemory: Lost[] | null = null;
  private busy: Partial<Record<Slot, Promise<void>>> = {}; private sentAt: Partial<Record<Slot, number>> = {}; private timers: Partial<Record<Slot, ReturnType<typeof setTimeout>>> = {}; /** Fassung, die der Dienst nicht nimmt */ private refused: Partial<Record<Slot, string | null>> = {}; /** seit dem letzten Hochladen begann eine neue Reise */ private renewed: Partial<Record<Slot, boolean>> = {}; private asking: ReturnType<typeof setTimeout> | undefined; private fails = 0; private ending = false; private clearing: Promise<void> | null = null;
  constructor(readonly account: string, private o: Options) { this.turn = o.turn ?? uuid(); this.pace = o.pace ?? PACE; this.clock = o.clock ?? Date.now; }

  // ---------- Speicher dieses Browsers ----------
  private key(k: string) { return `${k}@${this.account}`; }
  private load(k: string): any { try { return JSON.parse(this.o.storage?.getItem(this.key(k)) ?? 'null'); } catch { return null; } }
  /** false = nur im Speicher dieser Seite */ private store(k: string, v: unknown): boolean { try { if (!this.o.storage) return false; if (v === null) this.o.storage.removeItem(this.key(k)); else this.o.storage.setItem(this.key(k), JSON.stringify(v)); return true; } catch { return false; } }
  private read(slot: Slot): Note { const n = this.memory[slot] ?? this.load(KEY[slot]); return n && typeof n === 'object' && 'version' in n ? { ...n } : { base: null, version: null, at: 0, data: null }; }
  private write(slot: Slot, n: Note): boolean { if (!this.mine()) { this.end('taken'); return false; } if (this.store(KEY[slot], n)) { delete this.memory[slot]; return true; } this.memory[slot] = n; return false; }
  /** Der Browser teilt den Speicher unter seinen Tabs: Es schreibt nur der, der zuletzt am Zug war */ private mine(): boolean { try { const t = this.o.storage?.getItem(this.key('echolot.turn')); return !t || t === JSON.stringify(this.turn); } catch { return true; } }
  /** ein anderer Tab hat etwas gespeichert */ stored(k: string | null) { if (k === this.key('echolot.turn') && !this.mine() && (this.state === 'on' || this.state === 'offline')) this.end('taken'); }
  /** Merkt sich dieser Browser etwas? */ get lasting(): boolean { return this.state === 'on' || (this.lasts ??= this.store('echolot.test', 1) && this.store('echolot.test', null)); } private lasts: boolean | undefined;
  private now() { return Math.round(this.clock() + (this.diff ?? 0)); }
  private lost(): Lost[] { const l = this.lostMemory ?? this.load('echolot.earlier'); return Array.isArray(l) ? l : []; }
  private setLost(l: Lost[]) { this.lostMemory = this.store('echolot.earlier', l.length ? l.slice(-20) : null) ? null : l; }
  private aside(slot: Slot, version: string | null, at: number, data: any) { if (data && slot !== 'crews') this.setLost([...this.lost(), { slot, version: version ?? uuid(), at, data }]); }

  // ---------- für das Spiel ----------
  get(slot: Slot): any { return structuredClone(this.read(slot).data); }
  /** null = es gibt keinen Stand mehr. false = der Browser konnte ihn nicht speichern */
  put(slot: Slot, data: unknown): boolean {
    if (this.state === 'start' || this.state === 'over') return true; const n = this.read(slot); let d: any = data; if (slot === 'crew' && d) d = { ...d, key: '' /* geht niemanden etwas an */, at: this.now() }; if (same(slot === 'crew' && d && n.data ? { ...n.data, at: d.at } : n.data, d)) return true;
    if (d === null && slot !== 'crews') { /* eine neue Reise: Was der Dienst hat, legt er zu den früheren; was er noch nicht hat, geht eigens hin */ if (n.version !== n.base) this.aside(slot, n.version, n.at, n.data); n.keep = 'new'; this.renewed[slot] = true; }
    n.version = uuid(); n.at = this.now(); if (this.diff === null) n.raw = 1; else delete n.raw; n.data = d; const ok = this.write(slot, n); this.plan(slot); return ok;
  }

  // ---------- Beginn ----------
  /** Den Zug holen und angleichen. Wer gerade noch spielt, hat ein paar Sekunden zum Sichern */
  async claim(): Promise<Start> {
    if (SLOTS.some((s) => newer(this.read(s).data))) return 'old'; const t0 = this.clock(); let tries = 0;
    for (; ;) {
      const r = await this.o.send('POST', '/api/play', { turn: this.turn });
      if (r?.code === 200) { const s = r.body?.saves ?? {}; if (typeof r.body?.now === 'number') this.diff = r.body.now - this.clock(); if (SLOTS.some((k) => newer(s[k]?.data))) { void this.o.send('DELETE', `/api/play/${this.turn}`); return 'old'; } this.take(); this.settle(s); this.state = 'on'; this.asking = setTimeout(() => void this.ask(), this.pace.ask); for (const k of SLOTS) this.plan(k); void this.clearLost(); return 'on'; }
      if (r?.code === 202 && this.clock() - t0 < 30000 /* so lange lässt der Dienst niemanden warten */) { tries = 0; await sleep(this.pace.wait); continue; } if (r?.code === 410) return 'taken'; if (r?.code === 401) return 'out';
      if (++tries >= 3 || this.clock() - t0 > 12000) return 'offline'; await sleep(this.pace.again);
    }
  }
  /** Ohne Verbindung spielen, bis zum nächsten Start */ offline() { this.take(); this.state = 'offline'; }
  private take() { if (!this.store('echolot.turn', this.turn)) this.store('echolot.turn', null); }
  /** Die Regeln am Anfang: wer hat was, und was gilt */
  private settle(s: Partial<Record<Slot, Save | null>>) {
    const N = {} as Record<Slot, Note>, open: Slot[] = []; for (const k of SLOTS) {
      const n = (N[k] = this.read(k)), S = s[k] ?? null, v = S?.version ?? null; if (n.raw) { n.at += this.diff ?? 0; if (k === 'crew' && n.data) n.data.at = n.at; delete n.raw; } n.at = Math.min(n.at, this.now()); for (const f of k === 'journey' ? [] : [n.data].flat()) if (f?.at > this.now()) f.at = this.now(); if (v && (v === n.version || n.sent?.includes(v))) n.base = v; delete n.sent;
      if (v === n.base) continue; if (n.version !== n.base) open.push(k); else if (S && S.played_at >= n.at) N[k] = this.taken(S); else if (n.version) { n.base = v; n.version = uuid(); /* der Dienst weiß weniger: Seine Datenbank wurde zurückgespielt */ }
    }
    if (open.includes('journey')) { const n = N.journey, S = s.journey; if (S && S.played_at >= n.at) { this.aside('journey', n.version, n.at, n.data); N.journey = this.taken(S); } else { n.base = S?.version ?? null; if (S?.data) n.keep ??= 'aside'; } }
    if (open.includes('crew') || open.includes('crews')) this.merge(N, s); for (const k of SLOTS) this.write(k, N[k]);
  }
  private taken(S: Save): Note { return { base: S.version, version: S.version, at: S.played_at, data: S.data }; }
  /** Reisen mit Mannschaften: von jeder die spätere Fassung, die neueste vorn, drei weitere dahinter, der Rest zu den früheren Ständen */
  private merge(N: Record<Slot, Note>, s: Partial<Record<Slot, Save | null>>) {
    const [best, rest] = this.sort([[N.crew.data, N.crew.version], [s.crew?.data, s.crew?.version ?? null], ...[N.crews.data, s.crews?.data].flatMap((l) => (Array.isArray(l) ? l : [])).map((f): [any, null] => [f, null])], 4); for (const [f, v] of rest) this.aside('crew', v, Number(f.at) || 0, f);
    const put = (k: Slot, d: any) => { const S = s[k] ?? null, n = N[k]; N[k] = S && same(S.data, d) ? this.taken(S) : { base: S?.version ?? null, version: uuid(), at: Math.max(n.at, S?.played_at ?? 0), data: d }; }; put('crew', best[0] ?? null); put('crews', best.length > 1 ? best.slice(1) : null);
  }

  /** die besten n Reisen, die neueste zuerst, und was davon übrig bleibt */
  private sort(l: [any, string | null][], n: number): [any[], [any, string | null][]] { const all = l.filter(([f]) => f && typeof f.id === 'string').sort(([a], [b]) => (Number(b.at) || 0) - (Number(a.at) || 0)), best = all.map(([f]) => f).filter((f, i, a) => a.findIndex((x) => x.id === f.id) === i).slice(0, n); return [best, all.filter(([f]) => !best.some((x) => same(x, f)))]; }

  // ---------- beim Spielen ----------
  private open(slot: Slot) { const n = this.read(slot); return n.version !== n.base && this.refused[slot] !== n.version; }
  private plan(slot: Slot) { if (this.state !== 'on' || this.fails || this.timers[slot] || !this.open(slot)) return; /* kurz warten: Eine neue Reise löscht erst und speichert dann */ const w = Math.max(Math.min(50, this.pace.every / 4), (this.sentAt[slot] ?? -1e9) + this.pace.every - this.clock()); this.timers[slot] = setTimeout(() => { delete this.timers[slot]; void this.upload(slot).then(() => this.plan(slot)); }, Math.min(w, this.pace.every)); }
  private upload(slot: Slot, last = false): Promise<void> { return (this.busy[slot] ??= this.push(slot, last).finally(() => { delete this.busy[slot]; })); }
  private body(slot: Slot) { const n = this.read(slot); n.sent = [...(n.sent ?? []), n.version!].slice(-50); this.write(slot, n); return { version: n.version, body: { turn: this.turn, base: n.base, version: n.version, played_at: n.at, data: n.data, ...(n.keep && { keep: n.keep }) } }; }
  private async push(slot: Slot, last: boolean): Promise<void> {
    if (this.state !== 'on' || !this.open(slot)) return; this.renewed[slot] = false; this.sentAt[slot] = this.clock(); const { version, body } = this.body(slot), r = await this.o.send('PUT', `/api/saves/${slot}`, body, last); if (this.state !== 'on') return;
    if (r?.code === 200) { const n = this.read(slot); n.base = version; delete n.sent; if (!this.renewed[slot]) delete n.keep; this.write(slot, n); }
    else if (r?.code === 409) { const n = this.read(slot), S: Save | null = r.body?.save ?? null; if (S && newer(S.data)) { this.refused[slot] = n.version; return; } if (!S || !(S.version === n.version || n.sent?.includes(S.version))) { /* jemand hat dazwischen gespeichert: Wer am Zug ist, gewinnt */ if (slot === 'crews') { const mine = this.read('crew').data?.id; n.data = this.sort([n.data, S?.data].flatMap((l) => (Array.isArray(l) ? l : [])).filter((f) => f?.id !== mine).map((f): [any, null] => [f, null]), 3)[0]; n.version = uuid(); } else if (S?.data) n.keep ??= 'aside'; } n.base = S?.version ?? null; delete n.sent; this.write(slot, n); }
    else if (r?.code === 410) this.end('taken'); else if (r?.code === 401) this.end('out'); else if (r && r.code >= 400 && r.code !== 429) this.refused[slot] = version; else this.trouble();
  }
  private trouble() { this.fails = Math.max(1, this.fails); }
  /** Bin ich noch am Zug, möchte jemand anders? */
  private async ask(): Promise<void> {
    if (this.state !== 'on') return; const r = await this.o.send('GET', `/api/play/${this.turn}`); if (this.state !== 'on') return;
    if (r?.code === 200) { const back = this.fails > 0; this.fails = 0; if (typeof r.body?.now === 'number') this.diff = r.body.now - this.clock(); if (r.body?.wanted) { await this.hand(); return; } for (const k of SLOTS) this.plan(k); if (back || this.lost().length) void this.clearLost(); }
    else if (r?.code === 410) { /* Was noch offen ist, legt der Dienst zu den früheren Ständen */ this.keep(); await Promise.all((['journey', 'crew'] as Slot[]).filter((k) => this.open(k)).map((k) => this.o.send('PUT', `/api/saves/${k}`, this.body(k).body))); this.end('taken'); return; } else if (r?.code === 401) { this.end('out'); return; } else this.fails++;
    this.asking = setTimeout(() => void this.ask(), r?.later ? Math.min(this.pace.most, r.later * 1000) : Math.min(this.pace.most, this.pace.ask * 2 ** this.fails));
  }
  /** die Leitung ist wieder da: nicht erst die lange Pause abwarten */ wake() { if (this.state !== 'on' || !this.fails) return; clearTimeout(this.asking); void this.ask(); }
  private async clearLost(last = false) { await (this.clearing ??= (async () => { for (const x of this.lost()) { if (this.state !== 'on' || !this.mine()) return; const r = await this.o.send('POST', `/api/saves/${x.slot}/earlier`, { version: x.version, played_at: Math.max(0, Math.min(Math.round(x.at), this.now())), data: x.data }, last); if (!r || r.code === 429 || r.code === 401) return; this.setLost(this.lost().filter((y) => y.version !== x.version)); } })().finally(() => { this.clearing = null; })); }
  private keep() { try { this.o.save(); } catch (e) { console.error(e); } }
  /** sichern, hochladen, den Zug zurückgeben */ private async hand() { this.keep(); await this.flush(6000); if (this.state !== 'on') return; await this.o.send('DELETE', `/api/play/${this.turn}`); this.end('taken'); }
  /** Alles hinaus, höchstens so lange. true = nichts mehr offen */
  private async flush(ms: number): Promise<boolean> { const clean = () => !SLOTS.some((k) => { const n = this.read(k); return n.version !== n.base; }) && !this.lost().length; let over = false; const stop = sleep(ms).then(() => { over = true; }), all = async () => { for (let i = 0; i < 4 && !over && this.state === 'on' && !clean(); i++) { await Promise.all(SLOTS.map((k) => this.upload(k))); await this.clearLost(); if (this.fails) await sleep(this.pace.again); } }; await Promise.race([all(), stop]); return clean(); }
  private end(why: End) { if (this.state === 'over' || this.ending) return; this.ending = true; if (why === 'out' && this.mine()) this.keep(); this.stop(); this.o.end(why); }

  // ---------- Ende ----------
  /** hört auf zu fragen und zu schreiben */ stop() { this.state = 'over'; clearTimeout(this.asking); for (const k of SLOTS) clearTimeout(this.timers[k]); }
  /** Vor dem Abmelden oder Schließen: false = es ist nicht alles oben. Der Zug ist danach frei */ async finish(): Promise<boolean> { if (this.state !== 'on') return !SLOTS.some((k) => this.read(k).version !== this.read(k).base) && !this.lost().length; const ok = await this.flush(3000); if (ok && this.state === 'on') { await this.o.send('DELETE', `/api/play/${this.turn}`); this.stop(); } return ok; }
  /** Die Seite ist verdeckt: Offenes gleich hinaus */ hide() { if (this.state === 'on') for (const k of SLOTS) if (this.open(k)) { clearTimeout(this.timers[k]); delete this.timers[k]; void this.upload(k, true); } }
  /** Die Seite schließt: Offenes hinaus, auf Antworten wartet niemand mehr. Gibt den Zug zurück, den die nächste Seite dieses Tabs übernimmt, sonst ist er frei */
  leave(): string | null { if (this.state === 'start') void this.o.send('DELETE', `/api/play/${this.turn}`, undefined, true); /* niemand soll umsonst Platz machen */ if (this.state !== 'on' || !this.mine()) { this.stop(); return null; } const l = SLOTS.filter((k) => this.open(k)); for (const k of l) void this.o.send('PUT', `/api/saves/${k}`, this.body(k).body, true); if (!l.length) void this.o.send('DELETE', `/api/play/${this.turn}`, undefined, true); this.stop(); return l.length ? this.turn : null; }
  /** Nach dem Abmelden: nichts von diesem Konto bleibt in diesem Browser */ clear() { this.stop(); this.memory = {}; this.lostMemory = null; for (const k of [...Object.values(KEY), 'echolot.earlier', 'echolot.turn']) this.store(k, null); }
}
