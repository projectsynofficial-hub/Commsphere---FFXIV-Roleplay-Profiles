/**
 * Battles between players: asking someone (and seeing who's with them), Battle or Flee, and passing the moves round.
 * The server keeps the order of moves and who's in; each plugin works out the rest from the same list.
 */
import { Env, HOUR, HttpError, auth, body, isOn, json, limit, nameKey, now, ownCharacter, randomToken, throttle } from "./core";
import { foe } from "./extended";
import { playedBy } from "./roles";

type Obj = Record<string, unknown>;
const obj = (v: unknown): Obj => (v && typeof v === "object" ? (v as Obj) : {});
const int = (v: unknown, lo: number, hi: number) => Math.max(lo, Math.min(hi, Math.floor(Number(v) || 0)));

export const MAX_SIDE = 8;
const ANSWER_MS = 45_000;      // to pick Battle or Flee
const GONE_MS = 120_000;       // not heard from in this long: they've left
const KNOCK_MS = 45_000;       // to let someone in
const MAX_MOVES = 600;

type Person = { battle_id: string; character_id: number; side: number; spot: number; state: string; sheet: string; seen: number; name: string; world: string; face: string; first: string | null; last: string | null; via: number; late: number };
type Battle = { id: string; status: string; from_char: number; to_char: number; mine: number; theirs: number; created: number; started: number; place: string; open: number; npcs: string; wild: number; posts: number };

const shownName = (r: { first?: unknown; last?: unknown; name?: unknown }) => `${r.first ?? ""} ${r.last ?? ""}`.trim() || String(r.name ?? "");

/** Six numbers of 1 to 10 sharing 30 points, and the name they fight under. */
function cleanSheet(v: unknown): string {
  const s = (v ?? {}) as Obj;
  const p = Array.isArray(s.p) ? s.p.slice(0, 6).map((x) => int(x, 1, 10)) : [];
  while (p.length < 6) p.push(5);
  while (p.reduce((a, b) => a + b, 0) > 30) p[p.indexOf(Math.max(...p))]--;
  // how they come into it: HP, MP and overdrive in thousandths, then how many turns of poison, silence, darkness and slow are left
  const c = Array.isArray(s.c) && s.c.length === 7 ? s.c.map((x, i) => int(x, i === 0 ? 1 : 0, i < 3 ? 1000 : 9)) : [];
  // how they've spent their points on their eight stats: 1 to 10 each, 40 in all
  const m = Array.isArray(s.q) && s.q.length === 8 ? s.q.map(Number) : [];
  const q = m.every((x) => Number.isInteger(x) && x >= 1 && x <= 10) && m.reduce((a, b) => a + b, 0) <= 40 ? m : [];
  return JSON.stringify({ n: String(s.n ?? "").trim().slice(0, 40), p, r: int(s.r, 0, 9999), w: int(s.w, 0, 4000000), v: int(s.v, 0, 65535), c, ...(q.length ? { z: [0, 0, 0, 0, 0, 0, 0, 0, 0, 0, ...q] } : {}) });
}

/** The same, with whatever a moderator has added to their stats. That's ours to say, not theirs, and it's fixed for the length of a battle. */
async function sheetOf(env: Env, who: unknown, v: unknown): Promise<string> {
  const b = await env.DB.prepare("SELECT plus FROM boons WHERE character_id = ?").bind(who).first<{ plus: string }>();
  if (!b) return cleanSheet(v);
  const s = JSON.parse(cleanSheet(v)) as Obj;
  return JSON.stringify({ ...s, z: [...JSON.parse(b.plus), ...(Array.isArray(s.z) ? s.z.slice(10) : [])] });
}

/** A move, cut down to what the others need to play it. */
function cleanMove(v: unknown): string {
  const m = (v ?? {}) as Obj;
  const n = (k: string, hi: number) => int(m[k], 0, hi);
  const b = (k: string) => (m[k] === true ? 1 : 0);
  return JSON.stringify({
    b: n("b", 31), t: n("t", 31), k: n("k", 8), m: String(m.m ?? "").replace(/[\u0000-\u001f]/g, " ").trim().slice(0, 40), c: n("c", 999), w: n("w", 2), h: b("h"), f: b("f"), s: b("s"), bo: b("bo"), x: n("x", 8), a: n("a", 2000000), v: n("v", 2000000), bs: n("bs", 200000),
    o: n("o", 5), d: n("d", 9999), g: n("g", 999), ra: n("ra", 20), rb: n("rb", 20), ok: b("ok"), dn: b("dn"), hp: n("hp", 999), mp: n("mp", 999), wk: n("wk", 100), hu: n("hu", 999),
    ar: b("ar"), al: (Array.isArray(m.al) ? m.al : []).slice(0, 11).map((v) => {
      const x = (v ?? {}) as Obj;
      return { t: int(x.t, 0, 31), o: int(x.o, 0, 5), d: int(x.d, 0, 9999), ra: int(x.ra, 0, 20), rb: int(x.rb, 0, 20), ok: x.ok === true ? 1 : 0, dn: x.dn === true ? 1 : 0 };
    }),
  });
}

/** The NPCs in a battle, as everyone there needs to find and play them. */
const cleanNpcs = (v: unknown) => (Array.isArray(v) ? v : []).slice(0, 11).map((x: Obj) => ({
  id: /^[0-9A-Fa-f]{1,16}$/.test(String(x.id)) ? String(x.id) : "0", name: String(x.name ?? "").replace(/[\u0000-\u001f]/g, " ").trim().slice(0, 40), side: x.side === 0 ? 0 : 1, boss: x.boss === true, kind: int(x.kind, 0, 99),
  points: Array.isArray(x.points) && x.points.length === 6 ? x.points.map((p: unknown) => int(p, 1, 30)) : [5, 5, 5, 5, 5, 5],
  // one a quest brought: nobody else can see it until they've been told what it looks like and where it's standing
  ...(x.look && typeof x.look === "object" ? { look: foe(x.look), scene: /^IT-[A-Za-z0-9]{6,20}(:-?\d{1,3}){6}$/.test(String(x.scene)) ? String(x.scene) : "" } : {}),
}));

/** Where it is: world, zone, ward and plot. */
const cleanPlace = (v: unknown) => { const s = String(v ?? "").slice(0, 60); return /^[A-Za-z]{3,20}\|\d{1,6}\|\d{1,3}\|\d{1,3}$/.test(s) ? s : ""; };

const prefsOf = (env: Env, id: unknown) => env.DB.prepare("SELECT * FROM battle_prefs WHERE character_id = ?").bind(id).first<Obj>();

/** Can this account ask that character? Being blocked and turning everyone away read the same, on purpose. */
async function refuses(env: Env, prefs: Obj | null, target: Obj, me: Obj): Promise<string> {
  if (!prefs || !prefs.on_) return "doesn't have battles turned on.";
  if (!isOn(target.seen)) return "isn't online.";
  if (prefs.invites === "nobody") return "isn't taking battle requests.";
  const blocked = await env.DB.prepare("SELECT 1 AS x FROM battle_blocks b JOIN characters c ON c.account_id = ?1 WHERE b.account_id = ?2 AND b.name_key = c.name_key LIMIT 1")
    .bind(me.account_id, target.account_id).first();
  if (blocked) return "isn't taking battle requests.";
  if (prefs.invites === "bonds") {
    const bond = await env.DB.prepare("SELECT 1 AS x FROM bonds WHERE status = 'accepted' AND ((from_char = ?1 AND to_char = ?2) OR (from_char = ?2 AND to_char = ?1)) LIMIT 1").bind(me.id, target.id).first();
    if (!bond) return "only takes battle requests from their bonds.";
  }
  return "";
}

/** The people in someone's party who are near them, on Commsphere and up for battles. */
async function company(env: Env, prefs: Obj | null, leader: unknown, asker: unknown): Promise<{ ready: Obj[]; size: number; near: number }> {
  let list: { k: string; near: boolean }[] = [];
  let size = 1;
  try { const p = JSON.parse(String(prefs?.party ?? "{}")); list = p.list ?? []; size = int(p.size, 1, 48) || 1; } catch { /* none */ }
  const near = list.filter((x) => x.near).map((x) => x.k);
  if (!near.length) return { ready: [], size, near: 0 };
  const r = await env.DB.prepare(
    `SELECT ch.id, ch.account_id, ch.name, ch.world, ch.face, ch.seen, json_extract(cd.data_c, '$.first') AS first, json_extract(cd.data_c, '$.last') AS last
     FROM characters ch JOIN battle_prefs p ON p.character_id = ch.id AND p.on_ = 1 AND p.invites <> 'nobody' JOIN accounts acc ON acc.id = ch.account_id AND acc.banned = 0
     LEFT JOIN cards cd ON cd.id = ch.active_card AND cd.hidden = 0
     WHERE ch.name_key IN (${near.map(() => "?").join(",")}) AND ch.id <> ?
       AND NOT EXISTS (SELECT 1 FROM battle_blocks bb JOIN characters a ON a.account_id = ? AND a.name_key = bb.name_key WHERE bb.account_id = ch.account_id)`).bind(...near, leader, asker).all<Obj>();
  return { ready: r.results.filter((c) => isOn(c.seen)), size, near: near.length };
}

/** Each of my party, and whether they could join me in a battle: if not, what would have to change. */
async function mates(env: Env, account: string, me: Obj, list: unknown): Promise<{ id: number; name: string; world: string; display: string; ready: boolean; why: string }[]> {
  const asked = (Array.isArray(list) ? list : []).slice(0, 7).map((o: Obj) => ({ name: String(o.name ?? "").slice(0, 32), world: String(o.world ?? "").slice(0, 20), near: o.near === true }));
  if (!asked.length) return [];
  const keys = asked.map((a) => nameKey(a.name, a.world));
  const rows = (await env.DB.prepare(
    `SELECT ch.id, ch.account_id, ch.name_key, ch.name, ch.seen, p.on_, p.invites, json_extract(p.party, '$.v') AS v, json_extract(cd.data_c, '$.first') AS first, json_extract(cd.data_c, '$.last') AS last,
       EXISTS (SELECT 1 FROM battle_blocks bb JOIN characters a ON a.account_id = ?1 AND a.name_key = bb.name_key WHERE bb.account_id = ch.account_id) AS blocked,
       EXISTS (SELECT 1 FROM battle_people bp JOIN battles x ON x.id = bp.battle_id WHERE bp.character_id = ch.id AND bp.state IN ('asked','in') AND ((x.status = 'open' AND x.created > ?2) OR (x.status = 'on' AND bp.seen > ?3))) AS busy
     FROM characters ch JOIN accounts acc ON acc.id = ch.account_id AND acc.banned = 0 LEFT JOIN battle_prefs p ON p.character_id = ch.id
     LEFT JOIN cards cd ON cd.id = ch.active_card AND cd.hidden = 0
     WHERE ch.name_key IN (${keys.map((_, i) => `?${i + 4}`).join(",")})`).bind(account, now() - ANSWER_MS, now() - GONE_MS, ...keys).all<Obj>()).results;
  return asked.map((a, i) => {
    const c = rows.find((r) => r.name_key === keys[i]);
    const why = !c || c.id === me.id ? "Isn't on Commsphere" : !isOn(c.seen) ? "Isn't online on Commsphere" : !a.near ? "Too far away" : !c.on_ ? "Has battles turned off in Settings"
      : c.blocked || c.invites === "nobody" ? "Isn't taking battle requests" : Number(c.v ?? 0) < 2 ? "Needs to update Commsphere" : c.busy ? "Already in a battle" : "";
    return { id: Number(c?.id ?? 0), name: a.name, world: a.world, display: c ? shownName(c) : a.name, ready: why === "", why };
  });
}

const people = async (env: Env, id: string) =>
  (await env.DB.prepare(
    `SELECT p.*, ch.name, ch.world, ch.face, json_extract(cd.data_c, '$.first') AS first, json_extract(cd.data_c, '$.last') AS last
     FROM battle_people p JOIN characters ch ON ch.id = p.character_id LEFT JOIN cards cd ON cd.id = ch.active_card AND cd.hidden = 0
     WHERE p.battle_id = ? ORDER BY p.spot`).bind(id).all<Person>()).results;

/** Adds "this one has left" to the list of moves; whoever's number is taken tries the next. */
async function addLeft(env: Env, id: string, who: number) {
  for (let i = 0; i < 4; i++) {
    const r = await env.DB.prepare("INSERT OR IGNORE INTO battle_moves (battle_id, n, character_id, data, created) SELECT ?1, coalesce(MAX(n), 0) + 1, ?2, '{\"left\":1}', ?3 FROM battle_moves WHERE battle_id = ?1")
      .bind(id, who, now()).run();
    if (r.meta.changes) return;
  }
}

/**
 * Adds "this one's come in" to the list of moves, with how they are and how many turns had been taken when they did. Everyone
 * brings them in the same number of turns after that, so it doesn't matter who hears of it when.
 */
async function addCome(env: Env, id: string, who: number, sheet: string) {
  const s = JSON.parse(sheet) as Obj;
  for (let i = 0; i < 6; i++) {
    const r = await env.DB.prepare(
      `INSERT OR IGNORE INTO battle_moves (battle_id, n, character_id, data, created)
       SELECT ?1, coalesce(MAX(n), 0) + 1, ?2, json_object('left', 2, 'cnt', coalesce(SUM(CASE WHEN json_extract(data, '$.left') IS NULL AND json_extract(data, '$.k') <> 8 THEN 1 ELSE 0 END), 0), 'car', json(?3), 'plu', json(?8), 'rul', ?4, 'vic', ?5, 'sng', ?7), ?6 FROM battle_moves WHERE battle_id = ?1`)
      .bind(id, who, JSON.stringify(s.c ?? []), Number(s.r ?? 0), Number(s.w ?? 0), now(), Number(s.v ?? 0), JSON.stringify(s.z ?? [])).run();
    if (r.meta.changes) return;
  }
  throw new HttpError(409, "Everyone's moving at once. Try again.");
}

/** Moves a battle along: everyone's answered (or time's up), or someone's stopped checking in. */
async function settle(env: Env, b: Battle, list: Person[]): Promise<boolean> {
  const t = now();
  if (b.status === "open") {
    // a no is only that person's: it goes ahead with whoever's in, as long as there's somebody on each side
    const from = list.find((p) => p.character_id === b.from_char);
    const late = t - b.created > ANSWER_MS;
    const others = b.npcs === "" ? list.filter((p) => p.side === 1) : list;
    if (from?.state !== "in" || !others.some((p) => p.state === "in" || (p.state === "asked" && !late))) {
      await env.DB.prepare("UPDATE battles SET status = 'off' WHERE id = ? AND status = 'open'").bind(b.id).run();
      return true;
    }
    if (late || list.every((p) => p.state !== "asked")) {
      await env.DB.batch([
        env.DB.prepare("UPDATE battle_people SET state = 'out' WHERE battle_id = ? AND state = 'asked'").bind(b.id),
        env.DB.prepare("UPDATE battles SET status = 'on', started = ? WHERE id = ? AND status = 'open'").bind(t, b.id),
      ]);
      return true;
    }
  } else if (b.status === "on") {
    for (const p of list.filter((x) => x.state === "in" && t - x.seen > GONE_MS)) {
      const c = await env.DB.prepare("UPDATE battle_people SET state = 'gone' WHERE battle_id = ? AND character_id = ? AND state = 'in'").bind(b.id, p.character_id).run();
      if (c.meta.changes) await addLeft(env, b.id, p.character_id);
    }
  }
  return false;
}

async function state(env: Env, id: string, me: number, after: number, watch = false): Promise<Obj> {
  let b = await env.DB.prepare("SELECT * FROM battles WHERE id = ?").bind(id).first<Battle>();
  let list = b ? await people(env, id) : [];
  const mine = list.find((p) => p.character_id === me);
  if (!b || (!mine && !(watch && b.open))) throw new HttpError(404, "That battle isn't there any more.");
  if (mine && mine.state === "in" && now() - mine.seen > 20_000) {
    mine.seen = now();
    await env.DB.prepare("UPDATE battle_people SET seen = ? WHERE battle_id = ? AND character_id = ?").bind(mine.seen, id, me).run();
  }
  if (await settle(env, b, list)) {
    b = (await env.DB.prepare("SELECT * FROM battles WHERE id = ?").bind(id).first<Battle>())!;
    list = await people(env, id);
  }
  const moves = b.status === "open" || b.status === "off" ? [] : (await env.DB.prepare("SELECT n, character_id, data FROM battle_moves WHERE battle_id = ? AND n > ? ORDER BY n LIMIT 100").bind(id, after).all<Obj>()).results;
  return {
    id, status: b.status, mine: b.mine, theirs: b.theirs, left: Math.max(0, Math.round((ANSWER_MS - (now() - b.created)) / 1000)),
    wild: b.wild === 1,
    posts: b.posts ?? 1,                     // 0 nobody writes, 1 welcome, 2 every move needs one
    people: list.filter((p) => p.state !== "knock" || now() - p.seen < KNOCK_MS).map((p) => {
      let s: Obj = {};
      try { s = JSON.parse(p.sheet || "{}"); } catch { /* none */ }
      return { id: p.character_id, name: p.name, world: p.world, display: shownName(p), face: p.face ?? "", side: p.side, state: p.state, lead: p.character_id === b!.from_char || p.character_id === b!.to_char, you: p.character_id === me, points: s.p ?? [], rules: s.r ?? 0, win: s.w ?? 0, song: s.v ?? 0, carried: s.c ?? [], plus: s.z ?? [], via: p.via ?? 0, late: p.late === 1 };
    }),
    npcs: JSON.parse(b.npcs || "[]"),
    wide: true,                              // moves for a whole side get through whole
    party: b.npcs !== "" && b.mine > 1,      // a party against NPCs, rather than one person's being shown
    moves: moves.map((m) => ({ n: m.n, by: m.character_id, ...JSON.parse(String(m.data)) })),
  };
}

export async function battleRoutes(req: Request, env: Env, m: string, path: string, url: URL): Promise<Response | null> {
  // what I allow, who I've blocked and who's with me: sent when any of it changes
  if (m === "PUT" && path === "/battles/me") {
    const account = await auth(req, env);
    throttle(`battleme:${account}`, 20, 60_000);
    const b = await body<Obj>(req);
    const c = await ownCharacter(env, account, int(b.characterId, 0, 1e12));
    const invites = ["anyone", "bonds", "nobody"].includes(String(b.invites)) ? String(b.invites) : "anyone";
    const key = (o: Obj) => nameKey(String(o.name ?? "").slice(0, 32), String(o.world ?? "").slice(0, 20));
    const party = (Array.isArray(b.party) ? b.party : []).slice(0, 7).map((o: Obj) => ({ k: key(o), near: o.near === true }));
    // only people who are on Commsphere are kept by name; the rest are just a number
    let known = new Set<string>();
    if (party.length) known = new Set((await env.DB.prepare(`SELECT name_key FROM characters WHERE name_key IN (${party.map(() => "?").join(",")})`).bind(...party.map((p) => p.k)).all<{ name_key: string }>()).results.map((r) => r.name_key));
    const kept = JSON.stringify({ v: int(b.v, 0, 99), size: party.length + 1, list: party.filter((p) => known.has(p.k)) });
    const blocked = [...new Set((Array.isArray(b.blocked) ? b.blocked : []).slice(0, 200).map((x) => String(x).trim().toLowerCase().slice(0, 54)).filter((x) => /^[^@]+@[^@]+$/.test(x)))];
    const had = (await env.DB.prepare("SELECT name_key FROM battle_blocks WHERE account_id = ?").bind(account).all<{ name_key: string }>()).results.map((r) => r.name_key);
    const vit = Array.isArray(b.vit) && b.vit.length === 3 ? JSON.stringify(b.vit.map((x) => int(x, 0, 1000))) : "";
    const posts = b.posts == null ? 1 : int(b.posts, 0, 2);
    const work = [env.DB.prepare("INSERT INTO battle_prefs (character_id, on_, invites, party, updated, vit, posts) VALUES (?,?,?,?,?,?,?) ON CONFLICT(character_id) DO UPDATE SET on_ = excluded.on_, invites = excluded.invites, party = excluded.party, updated = excluded.updated, vit = excluded.vit, posts = excluded.posts")
      .bind(c.id, b.on === true ? 1 : 0, invites, kept, now(), vit, posts),
      // what they like goes on their profile, where whoever's reading it can see
      env.DB.prepare("UPDATE characters SET battle_posts = ?1, v_status = v_status + 1 WHERE id = ?2 AND battle_posts <> ?1").bind(b.on === true ? posts : -1, c.id)];
    for (const k of blocked.filter((k) => !had.includes(k))) work.push(env.DB.prepare("INSERT OR IGNORE INTO battle_blocks (account_id, name_key) VALUES (?,?)").bind(account, k));
    for (const k of had.filter((k) => !blocked.includes(k))) work.push(env.DB.prepare("DELETE FROM battle_blocks WHERE account_id = ? AND name_key = ?").bind(account, k));
    await env.DB.batch(work);
    return json({ ok: true });
  }

  // healing someone between battles. It only goes to people it would do something for, and says who they were, so nobody pays for nothing
  if (m === "POST" && path === "/battles/aid") {
    const account = await auth(req, env);
    throttle(`battleaid:${account}`, 40, 60_000);
    const b = await body<Obj>(req);
    const me = await ownCharacter(env, account, int(b.characterId, 0, 1e12));
    const hp = int(b.hp, 0, 400), mp = int(b.mp, 0, 100), cure = b.cure === true;
    const label = String(b.label ?? "").replace(/[\u0000-\u001f]/g, " ").trim().slice(0, 40);
    if ((!hp && !mp && !cure) || !label) throw new HttpError(400, "That wouldn't do anything.");
    const keys = [...new Set((Array.isArray(b.to) ? b.to : []).slice(0, 8).map((o: Obj) => nameKey(String(o.name ?? "").slice(0, 32), String(o.world ?? "").slice(0, 20))))];
    const took: Obj[] = [], work = [];
    for (const k of keys) {
      const t = await env.DB.prepare("SELECT ch.* FROM characters ch JOIN accounts acc ON acc.id = ch.account_id AND acc.banned = 0 WHERE ch.name_key = ?").bind(k).first<Obj>();
      if (!t || t.account_id === account) continue;
      const prefs = await prefsOf(env, t.id);
      if (!prefs?.vit) continue;
      // who may ask you to battle has nothing to do with who may heal you, but blocking and being offline still count
      if (await refuses(env, { ...prefs, invites: "anyone" }, t, me)) continue;
      const v = JSON.parse(String(prefs.vit)) as number[];
      if (!((hp > 0 && v[0] < 1000) || (mp > 0 && v[1] < 1000) || (cure && v[2] > 0))) continue;
      if (((await env.DB.prepare("SELECT COUNT(*) AS n FROM battle_aid WHERE to_char = ?").bind(t.id).first<{ n: number }>())?.n ?? 0) >= 20) continue;
      took.push({ name: t.name, world: t.world });
      work.push(env.DB.prepare("INSERT INTO battle_aid (to_char, from_char, label, hp, mp, cure, created) VALUES (?,?,?,?,?,?,?)").bind(t.id, me.id, label, hp, mp, cure ? 1 : 0, now()));
    }
    if (work.length) await env.DB.batch(work);
    return json({ took });
  }

  // before asking: will they take it, and who's with them?
  if (m === "GET" && path === "/battles/look") {
    const account = await auth(req, env);
    throttle(`battlelook:${account}`, 30, 60_000);
    const me = await ownCharacter(env, account, int(url.searchParams.get("characterId"), 0, 1e12));
    const t = await env.DB.prepare("SELECT ch.* FROM characters ch JOIN accounts acc ON acc.id = ch.account_id AND acc.banned = 0 WHERE ch.name_key = ?")
      .bind(nameKey(url.searchParams.get("name") ?? "", url.searchParams.get("world") ?? "")).first<Obj>();
    if (!t) return json({ can: false, why: "isn't on Commsphere.", party: [], size: 1, near: 0, ours: [] });
    if (t.account_id === account) return json({ can: false, why: "is one of your own characters.", party: [], size: 1, near: 0, ours: [] });
    const prefs = await prefsOf(env, t.id);
    const why = await refuses(env, prefs, t, me);
    const mineP = await company(env, await prefsOf(env, me.id), me.id, account);
    const out = (c: Obj) => ({ name: c.name, world: c.world, display: shownName(c), face: c.face ?? "" });
    if (why) return json({ can: false, why, party: [], size: 1, near: 0, ours: mineP.ready.map(out) });
    const theirs = await company(env, prefs, t.id, account);
    return json({ can: true, why: "", posts: Number(prefs?.posts ?? 1), party: theirs.ready.map(out), size: theirs.size, near: theirs.near, ours: mineP.ready.map(out) });
  }

  // my party, and who of them could come
  if (m === "POST" && path === "/battles/party") {
    const account = await auth(req, env);
    throttle(`battleparty:${account}`, 20, 60_000);
    const b = await body<Obj>(req);
    const me = await ownCharacter(env, account, int(b.characterId, 0, 1e12));
    return json({ mates: (await mates(env, account, me, b.party)).map(({ id: _, ...x }) => x) });
  }

  if (m === "POST" && path === "/battles") {
    const account = await auth(req, env);
    const b = await body<Obj>(req);
    // random battles come round by themselves, and only to the party of whoever's leading it
    const wild = b.wild === true && Array.isArray(b.npcs);
    const rule = b.posts == null ? 1 : int(b.posts, 0, 2);
    await limit(env, `${wild ? "battlewild" : "battle"}:${account}`, wild ? 240 : 40, HOUR, "That's a lot of battle requests. Try again later.");
    const me = await ownCharacter(env, account, int(b.characterId, 0, 1e12));
    // me and my party against NPCs. Everyone says for themselves whether they're in; whoever does fights beside me
    if (Array.isArray(b.npcs)) {
      const npcs = cleanNpcs(b.npcs);
      if (!npcs.some((n) => n.side === 1)) throw new HttpError(400, "There's nobody to fight.");
      const mine = await env.DB.prepare("SELECT 1 AS x FROM battle_people p JOIN battles x ON x.id = p.battle_id WHERE p.character_id = ? AND p.state IN ('asked','in') AND ((x.status = 'open' AND x.created > ?) OR (x.status = 'on' AND p.seen > ? AND x.mine > 1)) LIMIT 1")
        .bind(me.id, now() - ANSWER_MS, now() - GONE_MS).first();
      if (mine) throw new HttpError(409, "You're already in a battle, or being asked to one.");
      const come = (await mates(env, account, me, b.party)).filter((x) => x.ready);
      if (!come.length) throw new HttpError(409, "Nobody in your party can join right now.");
      // somebody who's in the quest as one of these, and is here to play it: they're on the other side
      const parts = await playedBy(env, npcs.map((n) => String((n as { look?: Obj }).look?.role ?? "")), come.map((c) => c.id));
      const others = new Set<number>();
      for (const n of npcs as Obj[]) { const by = n.side === 1 ? parts.get(String(obj(n.look).role ?? "")) : undefined; if (by && !others.has(by)) { n.by = by; others.add(by); } }
      const id = "B-" + randomToken(9).replace(/[-_]/g, "x");
      await env.DB.batch([
        env.DB.prepare("INSERT INTO battles (id, status, from_char, to_char, mine, theirs, created, started, place, open, npcs, wild, posts) VALUES (?, 'open', ?,?,?,1,?,0,?,?,?,?,?)")
          .bind(id, me.id, me.id, 1 + come.length, now(), cleanPlace(b.place), b.open === true && cleanPlace(b.place) !== "" ? 1 : 0, JSON.stringify(npcs), wild ? 1 : 0, rule),
        env.DB.prepare("INSERT INTO battle_people (battle_id, character_id, side, spot, state, sheet, seen) VALUES (?,?,0,0,'in',?,?)").bind(id, me.id, await sheetOf(env, me.id, b.sheet), now()),
        ...come.map((c, i) => env.DB.prepare("INSERT INTO battle_people (battle_id, character_id, side, spot, state, sheet, seen) VALUES (?,?,?,?,'asked','',?)").bind(id, c.id, others.has(c.id) ? 1 : 0, 1 + i, now())),
      ]);
      return json(await state(env, id, Number(me.id), 0));
    }
    const key = nameKey(String(b.name ?? ""), String(b.world ?? ""));
    const t = await env.DB.prepare("SELECT ch.* FROM characters ch JOIN accounts acc ON acc.id = ch.account_id AND acc.banned = 0 WHERE ch.name_key = ?").bind(key).first<Obj>();
    if (!t || t.account_id === account) throw new HttpError(404, "They aren't on Commsphere.");
    const prefs = await prefsOf(env, t.id);
    const why = await refuses(env, prefs, t, me);
    if (why) throw new HttpError(403, `${t.name} ${why}`);
    // the same person can't be asked over and over
    await limit(env, `battleask:${account}:${t.id}`, 4, 10 * 60_000, `You've asked ${t.name} a few times already. Give it ten minutes.`);
    const busy = await env.DB.prepare("SELECT p.character_id FROM battle_people p JOIN battles x ON x.id = p.battle_id WHERE p.character_id IN (?,?) AND p.state IN ('asked','in') AND ((x.status = 'open' AND x.created > ?) OR (x.status = 'on' AND p.seen > ?)) LIMIT 1")
      .bind(me.id, t.id, now() - ANSWER_MS, now() - GONE_MS).first<{ character_id: number }>();
    if (busy) throw new HttpError(409, Number(busy.character_id) === Number(me.id) ? "You're already in a battle, or being asked to one." : `${t.name} is already in a battle, or being asked to one.`);
    const mine = int(b.mine, 1, MAX_SIDE), theirs = int(b.theirs, 1, MAX_SIDE);
    const sideA = (await company(env, await prefsOf(env, me.id), me.id, account)).ready.filter((c) => c.id !== t.id).slice(0, mine - 1);
    const sideB = (await company(env, prefs, t.id, account)).ready.filter((c) => c.id !== me.id && !sideA.some((a) => a.id === c.id)).slice(0, theirs - 1);
    const id = "B-" + randomToken(9).replace(/[-_]/g, "x");
    const add = (c: unknown, side: number, spot: number, st: string, sheet = "") =>
      env.DB.prepare("INSERT INTO battle_people (battle_id, character_id, side, spot, state, sheet, seen) VALUES (?,?,?,?,?,?,?)").bind(id, c, side, spot, st, sheet, now());
    await env.DB.batch([
      env.DB.prepare("INSERT INTO battles (id, status, from_char, to_char, mine, theirs, created, started, place, open, posts) VALUES (?, 'open', ?,?,?,?,?,0,?,?,?)").bind(id, me.id, t.id, mine, theirs, now(), cleanPlace(b.place), b.open === true ? 1 : 0, rule),
      add(me.id, 0, 0, "in", await sheetOf(env, me.id, b.sheet)), add(t.id, 1, 1, "asked"),
      ...sideA.map((c, i) => add(c.id, 0, 2 + i, "asked")), ...sideB.map((c, i) => add(c.id, 1, 20 + i, "asked")),
    ]);
    return json(await state(env, id, Number(me.id), 0));
  }

  // a battle against NPCs, shown to whoever's standing around: one player plays everybody in it
  if (m === "POST" && path === "/battles/show") {
    const account = await auth(req, env);
    await limit(env, `battleshow:${account}`, 240, HOUR);
    const b = await body<Obj>(req);
    const me = await ownCharacter(env, account, int(b.characterId, 0, 1e12));
    const npcs = cleanNpcs(b.npcs);
    if (!npcs.length || !cleanPlace(b.place)) throw new HttpError(400, "Nothing to show.");
    const id = "B-" + randomToken(9).replace(/[-_]/g, "x");
    await env.DB.batch([
      env.DB.prepare("INSERT INTO battles (id, status, from_char, to_char, mine, theirs, created, started, place, open, npcs, wild) VALUES (?, 'on', ?, ?, 1, 1, ?, ?, ?, 1, ?, ?)").bind(id, me.id, me.id, now(), now(), cleanPlace(b.place), JSON.stringify(npcs), b.wild === true ? 1 : 0),
      env.DB.prepare("INSERT INTO battle_people (battle_id, character_id, side, spot, state, sheet, seen) VALUES (?,?,0,0,'in',?,?)").bind(id, me.id, await sheetOf(env, me.id, b.sheet), now()),
    ]);
    return json(await state(env, id, Number(me.id), 0));
  }

  // asking somebody to let me into the battle they're in. It's theirs to say
  if (m === "POST" && path === "/battles/join") {
    const account = await auth(req, env);
    throttle(`battlejoin:${account}`, 12, 60_000);
    const b = await body<Obj>(req);
    const me = await ownCharacter(env, account, int(b.characterId, 0, 1e12));
    const t = await env.DB.prepare("SELECT ch.* FROM characters ch JOIN accounts acc ON acc.id = ch.account_id AND acc.banned = 0 WHERE ch.name_key = ?").bind(nameKey(String(b.name ?? ""), String(b.world ?? ""))).first<Obj>();
    if (!t || t.account_id === account) throw new HttpError(404, "They aren't on Commsphere.");
    const x = await env.DB.prepare("SELECT x.* FROM battle_people p JOIN battles x ON x.id = p.battle_id WHERE p.character_id = ? AND p.state = 'in' AND x.status = 'on' AND p.seen > ? ORDER BY x.started DESC LIMIT 1").bind(t.id, now() - GONE_MS).first<Battle>();
    if (!x) throw new HttpError(404, `${t.name} isn't in a battle you can join.`);
    if (x.npcs === "") throw new HttpError(409, "That battle's between players, so nobody else can join it.");
    if (x.place && x.place !== cleanPlace(b.place)) throw new HttpError(409, "You're too far away.");
    const why = await refuses(env, await prefsOf(env, t.id), t, me);
    if (why) throw new HttpError(403, `${t.name} ${why}`);
    await limit(env, `battleknock:${account}:${t.id}`, 5, 10 * 60_000, `You've asked ${t.name} a few times already. Give it ten minutes.`);
    const list = await people(env, x.id);
    const side = list.find((p) => p.character_id === t.id)!.side;
    if (list.filter((p) => p.side === side && p.state === "in").length >= MAX_SIDE) throw new HttpError(409, "Their side's full.");
    const sheet = await sheetOf(env, me.id, b.sheet);
    const rules = (s: string) => { try { return Number(JSON.parse(s).r ?? 0) % 100; } catch { return 0; } };
    if (rules(sheet) !== rules(list.find((p) => p.character_id === t.id)!.sheet)) throw new HttpError(409, "You and they need the same version of Commsphere.");
    const was = list.find((p) => p.character_id === me.id);
    if (was?.state === "in") throw new HttpError(409, "You're already in it.");
    // someone who was in it keeps the way they started: everybody's copy of the battle begins from that
    if (was && (was.state === "gone" || was.late === 1)) await env.DB.prepare("UPDATE battle_people SET state = 'knock', via = ?, seen = ? WHERE battle_id = ? AND character_id = ?").bind(t.id, now(), x.id, me.id).run();
    else await env.DB.prepare("INSERT OR REPLACE INTO battle_people (battle_id, character_id, side, spot, state, sheet, seen, via, late) VALUES (?1, ?2, ?3, (SELECT coalesce(MAX(spot), 0) + 1 FROM battle_people WHERE battle_id = ?1), 'knock', ?4, ?5, ?6, 1)").bind(x.id, me.id, side, sheet, now(), t.id).run();
    return json(await state(env, x.id, Number(me.id), 0));
  }

  // battles going on in this very place, for people who aren't in them
  if (m === "GET" && path === "/battles/near") {
    const account = await auth(req, env);
    throttle(`battlenear:${account}`, 20, 60_000);
    const me = await ownCharacter(env, account, int(url.searchParams.get("characterId"), 0, 1e12));
    const r = await env.DB.prepare(
      `SELECT x.id FROM battles x WHERE x.status = 'on' AND x.open = 1 AND x.place = ?1 AND x.created > ?2
         AND EXISTS (SELECT 1 FROM battle_people p WHERE p.battle_id = x.id AND p.state = 'in' AND p.seen > ?3)
         AND NOT EXISTS (SELECT 1 FROM battle_people p WHERE p.battle_id = x.id AND p.character_id = ?4 AND p.state <> 'out') ORDER BY x.created DESC LIMIT 5`)
      .bind(cleanPlace(url.searchParams.get("place")), now() - 4 * HOUR, now() - GONE_MS, me.id).all<{ id: string }>();
    return json({ ids: r.results.map((x) => x.id) });
  }

  // anything waiting for me?
  if (m === "GET" && path === "/battles/waiting") {
    const account = await auth(req, env);
    throttle(`battlewait:${account}`, 40, 60_000);
    const me = await ownCharacter(env, account, int(url.searchParams.get("characterId"), 0, 1e12));
    const r = await env.DB.prepare("SELECT x.id FROM battle_people p JOIN battles x ON x.id = p.battle_id WHERE p.character_id = ? AND p.state = 'asked' AND x.status = 'open' AND x.created > ? AND (x.npcs = '' OR ? >= 2) ORDER BY x.created DESC LIMIT 1")
      .bind(me.id, now() - ANSWER_MS, int(url.searchParams.get("v"), 0, 99)).first<{ id: string }>();
    // what others have done for me since I last looked. It's handed over once
    const aid = (await env.DB.prepare(
      `SELECT a.id, a.label, a.hp, a.mp, a.cure, ch.name, json_extract(k.data_c, '$.first') AS first, json_extract(k.data_c, '$.last') AS last
         FROM battle_aid a JOIN characters ch ON ch.id = a.from_char LEFT JOIN cards k ON k.id = ch.active_card AND k.hidden = 0 WHERE a.to_char = ? ORDER BY a.id LIMIT 20`).bind(me.id).all<Obj>()).results;
    if (aid.length) await env.DB.prepare(`DELETE FROM battle_aid WHERE id IN (${aid.map(() => "?").join(",")})`).bind(...aid.map((a) => a.id)).run();
    return json({ ...(r ? await state(env, r.id, Number(me.id), 0) : { id: "" }), aid: aid.map((a) => ({ from: shownName(a), label: a.label, hp: a.hp, mp: a.mp, cure: a.cure === 1 })) });
  }

  const at = path.match(/^\/battles\/(B-[A-Za-z0-9]+)(?:\/(answer|moves|leave|start|admit|back))?$/);
  if (!at) return null;
  const [, id, what] = at;
  const account = await auth(req, env);
  throttle(`battle:${account}`, 120, 60_000);
  if (m === "GET" && !what) {
    const me = await ownCharacter(env, account, int(url.searchParams.get("characterId"), 0, 1e12));
    return json(await state(env, id, Number(me.id), int(url.searchParams.get("after"), 0, MAX_MOVES), url.searchParams.get("watch") === "1"));
  }
  if (m !== "POST" || !what) return null;
  const b = await body<Obj>(req);
  const me = await ownCharacter(env, account, int(b.characterId, 0, 1e12));
  if (what === "answer") {
    await env.DB.prepare("UPDATE battle_people SET state = ?, sheet = ?, seen = ? WHERE battle_id = ? AND character_id = ? AND state = 'asked' AND EXISTS (SELECT 1 FROM battles WHERE id = ? AND status = 'open')")
      .bind(b.yes === true ? "in" : "out", b.yes === true ? await sheetOf(env, me.id, b.sheet) : "", now(), id, me.id, id).run();
    return json(await state(env, id, Number(me.id), 0));
  }
  // whoever asked their party can go without the ones still deciding
  if (what === "start") {
    const go = await env.DB.prepare("UPDATE battles SET status = 'on', started = ? WHERE id = ? AND from_char = ? AND status = 'open' AND npcs <> ''").bind(now(), id, me.id).run();
    if (go.meta.changes) await env.DB.prepare("UPDATE battle_people SET state = 'out' WHERE battle_id = ? AND state = 'asked'").bind(id).run();
    return json(await state(env, id, Number(me.id), 0));
  }
  // letting in someone who's asked me, or not
  if (what === "admit") {
    const who = int(b.who, 0, 1e12);
    const p = await env.DB.prepare("SELECT p.sheet FROM battle_people p JOIN battles x ON x.id = p.battle_id AND x.status = 'on' WHERE p.battle_id = ?1 AND p.character_id = ?2 AND p.state = 'knock' AND p.via = ?3 AND p.seen > ?4 AND EXISTS (SELECT 1 FROM battle_people m WHERE m.battle_id = ?1 AND m.character_id = ?3 AND m.state = 'in')")
      .bind(id, who, me.id, now() - KNOCK_MS).first<{ sheet: string }>();
    if (!p) throw new HttpError(409, "They aren't asking any more.");
    const c = await env.DB.prepare("UPDATE battle_people SET state = CASE WHEN ? = 1 THEN 'in' WHEN late = 1 THEN 'out' ELSE 'gone' END, seen = ? WHERE battle_id = ? AND character_id = ? AND state = 'knock'").bind(b.yes === true ? 1 : 0, now(), id, who).run();
    if (c.meta.changes && b.yes === true) {
      await env.DB.prepare("UPDATE battles SET mine = mine + 1 WHERE id = ?").bind(id).run();
      await addCome(env, id, who, p.sheet);
    }
    return json(await state(env, id, Number(me.id), MAX_MOVES * 2));
  }
  // back into one I left, while it's still going on
  if (what === "back") {
    const sheet = await sheetOf(env, me.id, b.sheet);
    const c = await env.DB.prepare("UPDATE battle_people SET state = 'in', seen = ? WHERE battle_id = ? AND character_id = ? AND state = 'gone' AND EXISTS (SELECT 1 FROM battles WHERE id = ? AND status = 'on' AND npcs <> '')").bind(now(), id, me.id, id).run();
    if (!c.meta.changes) throw new HttpError(409, "That battle's over.");
    await addCome(env, id, Number(me.id), sheet);
    return json(await state(env, id, Number(me.id), 0));
  }
  if (what === "moves") {
    const n = int(b.n, 1, MAX_MOVES);
    const r = await env.DB.prepare(
      `INSERT OR IGNORE INTO battle_moves (battle_id, n, character_id, data, created)
       SELECT ?1, ?2, ?3, ?4, ?5 WHERE EXISTS (SELECT 1 FROM battles x JOIN battle_people p ON p.battle_id = x.id AND p.character_id = ?3 AND p.state = 'in' WHERE x.id = ?1 AND x.status = 'on')
         AND (SELECT coalesce(MAX(n), 0) FROM battle_moves WHERE battle_id = ?1) = ?2 - 1`).bind(id, n, me.id, cleanMove(b.move), now()).run();
    if (!r.meta.changes) throw new HttpError(409, "Something else happened first.");
    return json({ ok: true });
  }
  // leave: calls a request off, turns it down, or walks out of the battle. Someone who's finished just stops being counted.
  const bt = await env.DB.prepare("SELECT * FROM battles WHERE id = ?").bind(id).first<Battle>();
  if (!bt) return json({ ok: true });
  // still at the door: nobody has to be told
  if ((await env.DB.prepare("UPDATE battle_people SET state = CASE WHEN late = 1 THEN 'out' ELSE 'gone' END WHERE battle_id = ? AND character_id = ? AND state = 'knock'").bind(id, me.id).run()).meta.changes) return json({ ok: true });
  const c = await env.DB.prepare("UPDATE battle_people SET state = ? WHERE battle_id = ? AND character_id = ? AND state IN ('in','asked')").bind(b.done === true ? "done" : bt.status === "on" ? "gone" : "out", id, me.id).run();
  if (c.meta.changes && bt.status === "on" && b.done !== true) await addLeft(env, id, Number(me.id));
  if (bt.status === "open" && Number(me.id) === bt.from_char) await env.DB.prepare("UPDATE battles SET status = 'off' WHERE id = ? AND status = 'open'").bind(id).run();
  if (bt.status === "on") await env.DB.prepare("UPDATE battles SET status = 'done' WHERE id = ?1 AND NOT EXISTS (SELECT 1 FROM battle_people WHERE battle_id = ?1 AND state = 'in')").bind(id).run();
  return json({ ok: true });
}

/**
 * Battles aren't kept. The moves only pass through here so everyone sees the same fight: they go a couple of minutes after it's
 * over, or half an hour after the last anyone was heard from.
 */
export async function forgetBattles(env: Env) {
  const t = now();
  await env.DB.prepare("DELETE FROM battle_aid WHERE created < ?").bind(t - 15 * 60_000).run();
  const r = await env.DB.prepare(
    `SELECT x.id FROM battles x WHERE x.created < ?3
     OR (x.status IN ('done','off') AND x.created < ?1 AND NOT EXISTS (SELECT 1 FROM battle_people p WHERE p.battle_id = x.id AND p.seen > ?1))
     OR (x.created < ?2 AND NOT EXISTS (SELECT 1 FROM battle_people p WHERE p.battle_id = x.id AND p.seen > ?2)) LIMIT 50`,
  ).bind(t - 2 * 60_000, t - 30 * 60_000, t - 24 * HOUR).all<{ id: string }>();
  if (r.results.length === 0) return;
  const ids = r.results.map((x) => x.id);
  const q = ids.map(() => "?").join(",");
  await env.DB.batch([
    env.DB.prepare(`DELETE FROM battle_moves WHERE battle_id IN (${q})`).bind(...ids),
    env.DB.prepare(`DELETE FROM battle_people WHERE battle_id IN (${q})`).bind(...ids),
    env.DB.prepare(`DELETE FROM battles WHERE id IN (${q})`).bind(...ids),
  ]);
}
