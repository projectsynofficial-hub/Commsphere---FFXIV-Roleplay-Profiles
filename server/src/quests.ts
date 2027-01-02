/**
 * Who may play a quest somebody's made, and the list people pick one from. The quest itself is an item (extended.ts): its scroll
 * goes in the player's bag when they start it, so one that's taken back can still be finished by whoever was already playing.
 */
import { Env, HttpError, json, now, randomToken, body, str, auth, limit, HOUR, ownCharacter, optionalAuth, throttle } from "./core";
import { addToBag, dropsOf, itemOut, ITEM_COLS, MAX_BLUEPRINTS } from "./extended";

type Drop = { item: string; itemName: string; n: number; chance: number };
type Obj = Record<string, unknown>;
const obj = (v: unknown): Obj => (v && typeof v === "object" && !Array.isArray(v) ? (v as Obj) : {});
const arr = (v: unknown, max: number): unknown[] => (Array.isArray(v) ? v.slice(0, max) : []);
const flag = (v: unknown) => (v === true || v === 1 ? 1 : 0);
export const WHO = ["me", "party", "people", "bonds", "fc", "code", "all"];
export const SORTS = ["Story", "Battles", "Mystery", "Slice of life", "Comedy", "Romance", "Horror", "Good alone", "Good for groups"];
const MAX_PUBLIC = 30;          // up for everyone at once, per account
const MAX_PEOPLE = 100;
const PAGE = 30;

/** What a quest's list entry says about it, worked out from the quest itself so nobody has to fill it in. */
export function questCard(data: unknown): Obj {
  const d = obj(data), steps = arr(d.steps, 30).map(obj);
  let fights = 0, bosses = 0, posts = 0, hardest = -1, far = 0;
  const zones: string[] = [];
  const zone = (z: unknown) => { const s = String(z ?? "").trim(); if (s && !zones.includes(s) && zones.length < 6) zones.push(s); };
  for (const st of steps) {
    const f = obj(st.fight), foes = arr(f.foes, 5).map(obj).filter((x) => !x.ally);
    if (obj(st.goal).kind === "battle" && foes.length) {
      fights++;
      if (f.posts === 2) posts++;
      for (const x of foes) hardest = Math.max(hardest, Number(x.level) || 0);
      if (foes.some((x) => Number(x.level) === 3)) bosses++;
    }
    fights += arr(st.spots, 8).filter((s) => obj(s).kind === "ambush").length + (st.walk === "mine" ? arr(st.groups, 10).filter((g) => !obj(g).again).length : 0);
    zone(obj(st.goal).zone);
    const t = arr(st.trail, 200).map(obj);
    for (let i = 1; i < t.length; i++) if (t[i].t === t[i - 1].t) far += Math.hypot(Number(t[i].x) - Number(t[i - 1].x), Number(t[i].z) - Number(t[i - 1].z));
    for (const p of t) if (p.zone) zone(p.zone);
  }
  const minutes = Math.max(5, Math.round((steps.length * 1.5 + far / 360 + fights * 3) / 5) * 5);
  const first = steps.find((s) => arr(s.trail, 200).length > 1);
  return {
    about: String(d.summary ?? ""), steps: steps.length, fights, bosses, posts, hardest, minutes, zones,
    rewards: arr(d.rewards, 6).map((g) => String(obj(g).itemName ?? "")).filter(Boolean), reward: String(d.reward ?? ""),
    trail: first ? arr(first.trail, 200).map(obj).map((p) => ({ t: p.t, x: p.x, z: p.z })) : [],
  };
}

export async function refreshCard(env: Env, id: string, data: string) {
  let d: unknown = {};
  try { d = JSON.parse(data); } catch { /* it was just written, so it's fine */ }
  const c = questCard(d);
  await env.DB.prepare("UPDATE quests SET card = ?, minutes = ?, updated = ? WHERE item_id = ?").bind(JSON.stringify(c), c.minutes, now(), id).run();
}

/** Whether an account's allowed to open and start it. One that has the scroll already always is. */
export async function mayPlay(env: Env, account: string | null, id: string, code = ""): Promise<boolean> {
  const q = await env.DB.prepare("SELECT q.*, i.retired FROM quests q JOIN items i ON i.id = q.item_id WHERE q.item_id = ?").bind(id).first<Obj>();
  if (!q) return true;             // from before quests could be private: its long code is what lets you in
  if (account && q.account_id === account) return true;
  if (account && await env.DB.prepare("SELECT 1 AS x FROM inventory v JOIN characters c ON c.id = v.character_id WHERE c.account_id = ? AND v.item_id = ? LIMIT 1").bind(account, id).first()) return true;
  // somebody in the group they're with has it, and brought them along
  if (account && await env.DB.prepare("SELECT 1 AS x FROM crew_people p JOIN crews k ON k.id = p.crew_id JOIN characters c ON c.id = p.character_id WHERE c.account_id = ? AND p.state = 'in' AND k.item_id = ? LIMIT 1").bind(account, id).first()) return true;
  if (q.retired === 1) return false;
  if (q.who === "all") return true;
  if (q.who === "code") return !!code && code.toUpperCase() === String(q.code);
  if ((q.who === "people" || q.who === "party") && account) return !!await env.DB.prepare(`SELECT 1 AS x ${PICKED} AND p.item_id = ?2 LIMIT 1`).bind(account, id).first();
  if ((q.who === "bonds" || q.who === "fc") && account) return !!await env.DB.prepare(`SELECT 1 AS x FROM quests q JOIN items i ON i.id = q.item_id WHERE q.item_id = ?2 AND ${q.who === "fc" ? FC : BONDS}`).bind(account, id).first();
  return false;
}

// whoever the maker's character has a bond with, and everyone in their Free Company, as it is right now: ?1 is the account looking
const BONDS = `EXISTS (SELECT 1 FROM bonds b JOIN characters c ON c.id = CASE WHEN b.from_char = i.character_id THEN b.to_char ELSE b.from_char END
  WHERE b.status = 'accepted' AND (b.from_char = i.character_id OR b.to_char = i.character_id) AND c.account_id = ?1)`;
const FC = `EXISTS (SELECT 1 FROM teams t WHERE t.kind = 'fc' AND t.hidden = 0
  AND (t.account_id = i.account_id OR EXISTS (SELECT 1 FROM team_members a WHERE a.team_id = t.id AND a.character_id = i.character_id))
  AND (t.account_id = ?1 OR EXISTS (SELECT 1 FROM team_members b JOIN characters c ON c.id = b.character_id WHERE b.team_id = t.id AND c.account_id = ?1)))`;

// everyone somebody's picked, by themselves or by a group they're in: ?1 is the account looking
const PICKED = `FROM quest_people p WHERE ((p.kind = 'char' AND EXISTS (SELECT 1 FROM characters c WHERE c.id = CAST(p.ref AS INTEGER) AND c.account_id = ?1))
  OR (p.kind = 'team' AND EXISTS (SELECT 1 FROM team_members t JOIN characters c ON c.id = t.character_id WHERE t.team_id = p.ref AND c.account_id = ?1)))`;

type Picked = { kind: string; ref: string; name: string; world: string };

/** Those of a party who are on Commsphere. */
async function partyOf(env: Env, account: string, v: unknown): Promise<Picked[]> {
  const who = arr(v, 48).map(obj).map((p) => `${String(p.name ?? "").trim().slice(0, 32)}@${String(p.world ?? "").trim().slice(0, 20)}`.toLowerCase());
  if (!who.length) return [];
  const r = await env.DB.prepare("SELECT id, name, world FROM characters WHERE account_id <> ?1 AND lower(name) || '@' || lower(world) IN (SELECT value FROM json_each(?2)) LIMIT 48").bind(account, JSON.stringify(who)).all<Obj>();
  return r.results.map((c) => ({ kind: "char", ref: String(c.id), name: String(c.name), world: String(c.world) }));
}

// no 0, O, 1, I or L: these get read out and typed in
const newCode = () => { const a = "ABCDEFGHJKMNPQRSTUVWXYZ23456789", r = crypto.getRandomValues(new Uint8Array(8)); return [...r].map((x) => a[x % a.length]).join("").replace(/(.{4})/, "$1-"); };

// asked for when it is needed: this file and extended.ts load each other
const cols = () => `${ITEM_COLS}, q.who, q.code, q.named, q.adult, q.done, q.notes, q.copies, q.kinds, q.card, q.minutes, q.shared_at, q.from_name,
  (SELECT COUNT(DISTINCT c.account_id) FROM quest_runs r JOIN characters c ON c.id = r.character_id WHERE r.item_id = q.item_id AND r.finished > 0 AND c.account_id <> q.account_id) AS ended`;

function questOut(r: Obj, full: boolean) {
  const p = (s: unknown, d: unknown) => { try { return JSON.parse(String(s)); } catch { return d; } };
  const it = itemOut(r);
  const out: Obj = {
    item: full ? it : { ...it, data: { summary: "" } }, card: p(r.card, {}), adult: r.adult === 1, finished: r.done === 1, notes: r.notes === 1, copies: r.copies === 1,
    kinds: p(r.kinds, []), ended: r.ended ?? 0, sharedAt: r.shared_at ?? 0, from: r.from_name ?? "",
  };
  if (r.mine === 1) Object.assign(out, { who: r.who, code: r.code, named: r.named === 1 });
  return out;
}

export async function questRoutes(req: Request, env: Env, m: string, path: string, url: URL): Promise<Response | null> {
  if (!path.startsWith("/quests")) return null;

  // the list to pick from: what's up for everyone, and what's been shared with you
  if (m === "GET" && path === "/quests") {
    const me = await optionalAuth(req, env);
    throttle(`quests:${me ?? req.headers.get("cf-connecting-ip") ?? ""}`, 60, 60_000);
    const g = (k: string) => (url.searchParams.get(k) ?? "").trim();
    const where = ["i.retired = 0", "i.hidden = 0", "NOT EXISTS (SELECT 1 FROM accounts a WHERE a.id = q.account_id AND a.banned = 1)", `(q.who = 'all' OR (q.account_id = ?1 AND json_extract(q.card, '$.steps') > 0) OR (q.who IN ('people','party') AND q.item_id IN (SELECT p.item_id ${PICKED})) OR (q.who = 'bonds' AND ${BONDS}) OR (q.who = 'fc' AND ${FC})
      OR (q.who = 'code' AND EXISTS (SELECT 1 FROM quest_runs r JOIN characters c ON c.id = r.character_id WHERE r.item_id = q.item_id AND c.account_id = ?1)))`];
    const args: unknown[] = [me ?? ""];
    const add = (sql: string, ...v: unknown[]) => { let n = args.length; where.push(sql.replace(/\?/g, () => `?${++n}`)); args.push(...v); };
    const q = g("q").toLowerCase().slice(0, 40).replace(/[%_\\]/g, "");
    // somebody who's kept their name off it can't be found by it either
    if (q) add("(lower(i.name) LIKE ? OR lower(q.card) LIKE ? OR (q.named = 1 AND lower(mk.name) LIKE ?))", `%${q}%`, `%${q}%`, `%${q}%`);
    if (SORTS.includes(g("kind"))) add("q.kinds LIKE ?", `%"${g("kind")}"%`);
    const len = g("len");
    if (len === "short") where.push("q.minutes <= 15"); else if (len === "medium") where.push("q.minutes > 15 AND q.minutes <= 40"); else if (len === "long") where.push("q.minutes > 40");
    if (g("adult") !== "1") where.push("q.adult = 0");
    if (g("done") === "1") where.push("q.done = 1");
    if (g("fresh") === "1" && me) where.push("NOT EXISTS (SELECT 1 FROM quest_runs r JOIN characters c ON c.id = r.character_id WHERE r.item_id = q.item_id AND r.finished > 0 AND c.account_id = ?1)");
    const order = g("sort") === "played" ? "ended DESC, q.shared_at DESC" : g("sort") === "length" ? "q.minutes, q.shared_at DESC" : "q.shared_at DESC";
    const offset = Math.max(0, Math.min(100_000, Math.floor(Number(g("offset"))) || 0));
    const r = await env.DB.prepare(`SELECT ${cols()}, (i.account_id = ?1) AS mine FROM quests q JOIN items i ON i.id = q.item_id LEFT JOIN characters mk ON mk.id = i.character_id
      WHERE ${where.join(" AND ")} ORDER BY ${order}, q.item_id LIMIT ${PAGE + 1} OFFSET ${offset}`).bind(...args).all<Obj>();
    return json({ results: r.results.slice(0, PAGE).map((x) => questOut(x, false)), more: r.results.length > PAGE });
  }

  if (m === "GET" && path === "/quests/mine") {
    const account = await auth(req, env);
    const r = await env.DB.prepare(`SELECT ${cols()}, 1 AS mine, (SELECT COUNT(*) FROM quest_notes n WHERE n.item_id = q.item_id AND n.seen = 0) AS fresh
      FROM quests q JOIN items i ON i.id = q.item_id LEFT JOIN characters mk ON mk.id = i.character_id WHERE q.account_id = ? AND i.retired = 0 ORDER BY i.updated DESC LIMIT 1000`).bind(account).all<Obj>();
    const people = await env.DB.prepare("SELECT p.* FROM quest_people p JOIN quests q ON q.item_id = p.item_id WHERE q.account_id = ? ORDER BY p.name LIMIT 5000").bind(account).all<Obj>();
    return json({ results: r.results.map((x) => ({ ...questOut(x, false), fresh: x.fresh, people: people.results.filter((p) => p.item_id === x.id).map((p) => ({ kind: p.kind, ref: p.ref, name: p.name, world: p.world })) })) });
  }

  // somebody's typed a code in
  if (m === "GET" && path === "/quests/code") {
    const account = await auth(req, env);
    await limit(env, `questcode:${account}`, 40, HOUR);
    const code = (url.searchParams.get("code") ?? "").toUpperCase().replace(/[^A-Z0-9]/g, "").replace(/^(.{4})/, "$1-");
    const r = await env.DB.prepare(`SELECT ${cols()}, (i.account_id = ?) AS mine FROM quests q JOIN items i ON i.id = q.item_id LEFT JOIN characters mk ON mk.id = i.character_id
      WHERE q.code = ? AND q.code <> '' AND q.who IN ('code','all') AND i.retired = 0 AND i.hidden = 0`).bind(account, code).first<Obj>();
    if (!r) throw new HttpError(404, "No quest with that code. Its maker may have changed it.");
    return json(questOut(r, false));
  }

  // who's in your party now, for every quest of yours that's for your party. Anyone who isn't on Commsphere is left out
  if (m === "POST" && path === "/quests/party") {
    const account = await auth(req, env);
    throttle(`questparty:${account}`, 20, 60_000);
    const people = await partyOf(env, account, (await body<Obj>(req)).with);
    const r = await env.DB.prepare("SELECT item_id FROM quests WHERE account_id = ? AND who = 'party' LIMIT 200").bind(account).all<{ item_id: string }>();
    const ids = JSON.stringify(r.results.map((x) => x.item_id));
    if (r.results.length) await env.DB.batch([
      env.DB.prepare("DELETE FROM quest_people WHERE item_id IN (SELECT value FROM json_each(?))").bind(ids),
      ...people.map((p) => env.DB.prepare("INSERT OR IGNORE INTO quest_people (item_id, kind, ref, name, world) SELECT value, 'char', ?2, ?3, ?4 FROM json_each(?1)").bind(ids, p.ref, p.name, p.world)),
    ]);
    return json({ quests: r.results.length, people });
  }

  const pm = path.match(/^\/quests\/(IT-[A-Za-z0-9]{6,20})(?:\/(start|finish|copy|note|notes|code|drop))?$/);
  if (!pm) return null;
  const [, id, what] = pm;
  const account = await auth(req, env);
  const it = await env.DB.prepare("SELECT * FROM items WHERE id = ? AND kind = 'quest' AND hidden = 0").bind(id).first<Obj>();
  if (!it) throw new HttpError(404, "That quest isn't here any more.");
  const own = it.account_id === account;
  const mineOnly = () => { if (!own) throw new HttpError(404, "That quest isn't here any more."); };

  // who can play it, and everything else its maker decides
  if (m === "PUT" && !what) {
    mineOnly();
    await limit(env, `questset:${account}`, 240, HOUR);
    const b = await body<Obj>(req);
    const who = WHO.includes(String(b.who)) ? String(b.who) : "me";
    const old = await env.DB.prepare("SELECT * FROM quests WHERE item_id = ?").bind(id).first<Obj>();
    if (who === "all" && old?.who !== "all") {
      const n = await env.DB.prepare("SELECT COUNT(*) AS n FROM quests q JOIN items i ON i.id = q.item_id WHERE q.account_id = ? AND q.who = 'all' AND i.retired = 0").bind(account).first<{ n: number }>();
      if ((n?.n ?? 0) >= MAX_PUBLIC) throw new HttpError(400, `You can have ${MAX_PUBLIC} quests up for everyone. Take one back first.`);
    }
    // it goes by who the character who made it knows, so they have to have somebody to share it with
    if (who === "fc" && !await env.DB.prepare("SELECT 1 AS x FROM teams t WHERE t.kind = 'fc' AND (t.account_id = ?1 OR EXISTS (SELECT 1 FROM team_members a WHERE a.team_id = t.id AND a.character_id = ?2)) LIMIT 1").bind(account, it.character_id).first()) throw new HttpError(400, "The character who made this isn't in a Free Company on Commsphere.");
    const people: Picked[] = who === "party" ? await partyOf(env, account, b.people) : [];
    if (who === "people") for (const raw of arr(b.people, MAX_PEOPLE).map(obj)) {
      if (raw.kind === "team") {
        const t = await env.DB.prepare("SELECT t.id, t.name FROM teams t LEFT JOIN team_members k ON k.team_id = t.id LEFT JOIN characters c ON c.id = k.character_id WHERE t.id = ?1 AND (c.account_id = ?2 OR t.account_id = ?2) LIMIT 1").bind(String(raw.ref), account).first<Obj>();
        if (t) people.push({ kind: "team", ref: String(t.id), name: String(t.name), world: "" });
      } else {
        const c = await env.DB.prepare("SELECT id, name, world FROM characters WHERE lower(name) = ? AND lower(world) = ?").bind(String(raw.name ?? "").trim().toLowerCase(), String(raw.world ?? "").trim().toLowerCase()).first<Obj>();
        if (!c) throw new HttpError(404, `${String(raw.name ?? "They").slice(0, 40)} isn't on Commsphere.`);
        people.push({ kind: "char", ref: String(c.id), name: String(c.name), world: String(c.world) });
      }
    }
    const kinds = JSON.stringify([...new Set(arr(b.kinds, 20).map(String).filter((k) => SORTS.includes(k)))].slice(0, 3));
    let data: unknown = {};
    try { data = JSON.parse(String(it.data)); } catch { /* empty */ }
    const card = questCard(data), t = now();
    // their other quests carry the same mark, so a story over several of them still remembers you when their name's kept off
    const anon = String(old?.anon ?? (await env.DB.prepare("SELECT anon FROM quests WHERE account_id = ? LIMIT 1").bind(account).first<{ anon: string }>())?.anon ?? "") || randomToken(9);
    const code = String(old?.code ?? "") || (who === "code" || who === "all" ? newCode() : "");
    const at = who === "me" ? 0 : Number(old?.shared_at ?? 0) || t;
    await env.DB.batch([
      env.DB.prepare(`INSERT INTO quests (item_id, account_id, who, code, named, adult, done, notes, copies, kinds, card, minutes, anon, shared_at, updated) VALUES (?,?,?,?,?,?,?,?,?,?,?,?,?,?,?)
        ON CONFLICT(item_id) DO UPDATE SET who = excluded.who, code = excluded.code, named = excluded.named, adult = excluded.adult, done = excluded.done, notes = excluded.notes, copies = excluded.copies,
        kinds = excluded.kinds, card = excluded.card, minutes = excluded.minutes, shared_at = excluded.shared_at, updated = excluded.updated`)
        .bind(id, account, who, code, flag(b.named), flag(b.adult), flag(b.finished), flag(b.notes), flag(b.copies), kinds, JSON.stringify(card), card.minutes, anon, at, t),
      env.DB.prepare("DELETE FROM quest_people WHERE item_id = ?").bind(id),
      ...people.map((p) => env.DB.prepare("INSERT OR IGNORE INTO quest_people (item_id, kind, ref, name, world) VALUES (?,?,?,?,?)").bind(id, p.kind, p.ref, p.name, p.world)),
    ]);
    return json({ ok: true, code, card, people });
  }

  // a new code: the old one stops working
  if (m === "POST" && what === "code") {
    mineOnly();
    await limit(env, `questset:${account}`, 240, HOUR);
    const code = newCode();
    await env.DB.prepare("UPDATE quests SET code = ? WHERE item_id = ?").bind(code, id).run();
    return json({ ok: true, code });
  }

  if (m === "GET" && what === "notes") {
    mineOnly();
    const r = await env.DB.prepare("SELECT n.id, n.text, n.created, c.name, c.world FROM quest_notes n LEFT JOIN characters c ON c.id = n.character_id WHERE n.item_id = ? ORDER BY n.created DESC LIMIT 100").bind(id).all<Obj>();
    await env.DB.prepare("UPDATE quest_notes SET seen = 1 WHERE item_id = ? AND seen = 0").bind(id).run();
    return json({ results: r.results });
  }

  if (m !== "POST" || !what) return null;
  const b = await body<Obj>(req).catch(() => ({}) as Obj);
  const c = await ownCharacter(env, account, Math.floor(Number(b.characterId)) || 0);
  const code = String(b.code ?? "").trim();

  if (what === "start") {
    throttle(`queststart:${account}`, 60, HOUR);
    if (!await mayPlay(env, account, id, code)) throw new HttpError(404, "That quest isn't here any more.");
    const has = await env.DB.prepare("SELECT 1 AS x FROM inventory WHERE character_id = ? AND item_id = ? LIMIT 1").bind(c.id, id).first();
    if (!has) await addToBag(env, Number(c.id), id, 1);
    await env.DB.prepare("INSERT OR IGNORE INTO quest_runs (item_id, character_id, started, finished) VALUES (?,?,?,0)").bind(id, c.id, now()).run();
    const r = await env.DB.prepare(`SELECT ${ITEM_COLS}, (i.account_id = ?) AS mine FROM items i LEFT JOIN characters mk ON mk.id = i.character_id WHERE i.id = ?`).bind(account, id).first<Obj>();
    return json(itemOut(r!));
  }

  if (what === "finish") {
    const r = await env.DB.prepare("UPDATE quest_runs SET finished = ? WHERE item_id = ? AND character_id = ? AND finished = 0").bind(now(), id, c.id).run();
    const q = await env.DB.prepare("SELECT notes FROM quests WHERE item_id = ?").bind(id).first<{ notes: number }>();
    return json({ ok: true, first: r.meta.changes > 0, notes: q?.notes === 1 && !own });
  }

  // a battle's been won. What it leaves is rolled here, for each of them; things from a Workshop only come once from each battle
  if (what === "drop") {
    await limit(env, `drop:${account}`, 60, 10 * 60_000);
    const it = await env.DB.prepare("SELECT account_id, data FROM items WHERE id = ? AND kind = 'quest'").bind(id).first<{ account_id: string; data: string }>();
    if (!it) throw new HttpError(404, "That quest isn't there any more.");
    if (!own && !await env.DB.prepare("SELECT 1 AS x FROM quest_runs WHERE item_id = ?1 AND character_id = ?2 UNION SELECT 1 FROM crew_people p JOIN crews k ON k.id = p.crew_id WHERE k.item_id = ?1 AND p.character_id = ?2 LIMIT 1").bind(id, c.id).first()) throw new HttpError(400, "Start the quest first.");
    const m = /^(\d{1,2}):(f|[gs]\d{1,2})$/.exec(String(b.slot ?? ""));
    const st = m ? obj(arr(obj(JSON.parse(it.data)).steps, 30)[Number(m[1])]) : {};
    const from = !m ? {} : m[2] === "f" ? obj(st.fight) : obj(arr(m[2][0] === "g" ? st.groups : st.spots, 12)[Number(m[2].slice(1))]);
    const d = dropsOf(from.drops) as { mode: string; items?: Drop[]; wheel?: Drop[]; spins?: number };
    if (d.mode !== "mine") return json({ got: [] });
    const made = (g: Drop) => g.item.startsWith("IT-");
    const first = (await env.DB.prepare("INSERT OR IGNORE INTO claims (character_id, item_id, rule, created) VALUES (?,?,?,?)").bind(c.id, id, `drop:${m![0]}`, now()).run()).meta.changes > 0;
    const roll = (n: number) => crypto.getRandomValues(new Uint32Array(1))[0] % n;
    const won = d.items!.filter((g) => roll(100) < g.chance);
    // the wheel: each has as much of it as its number says
    for (let i = 0, all = d.wheel!.reduce((n, g) => n + g.chance, 0); all > 0 && i < d.spins!; i++) { let n = roll(all); won.push(d.wheel!.find((g) => (n -= g.chance) < 0)!); }
    const got: Record<string, unknown>[] = [];
    for (const g of won) {
      if (!made(g)) { got.push({ item: g.item, name: g.item, n: g.n }); continue; }
      if (!first) continue;
      // only what the same maker made, and still offers
      const x = await env.DB.prepare("SELECT name FROM items WHERE id = ? AND account_id = ? AND retired = 0 AND hidden = 0 AND kind <> 'quest'").bind(g.item, it.account_id).first<{ name: string }>();
      if (!x) continue;
      try { await addToBag(env, Number(c.id), g.item, g.n); got.push({ item: g.item, name: x.name, n: g.n }); } catch { /* no room, or it's the only one they can have */ }
    }
    return json({ got });
  }

  if (what === "note") {
    await limit(env, `questnote:${account}`, 10, HOUR);
    const text = str(b.text, 500, "text").trim();
    if (text.length < 2) throw new HttpError(400, "Write something first.");
    const q = await env.DB.prepare("SELECT notes FROM quests WHERE item_id = ?").bind(id).first<{ notes: number }>();
    if (q?.notes !== 1) throw new HttpError(400, "Its maker isn't taking comments.");
    if (!await env.DB.prepare("SELECT 1 AS x FROM quest_runs WHERE item_id = ? AND character_id = ?").bind(id, c.id).first()) throw new HttpError(400, "Play it first.");
    await env.DB.prepare("INSERT INTO quest_notes (item_id, character_id, text, created, seen) VALUES (?,?,?,?,0)").bind(id, c.id, text, now()).run();
    return json({ ok: true });
  }

  if (what === "copy") {
    await limit(env, `questcopy:${account}`, 20, HOUR);
    const q = await env.DB.prepare("SELECT q.copies, q.named, mk.name FROM quests q JOIN items i ON i.id = q.item_id LEFT JOIN characters mk ON mk.id = i.character_id WHERE q.item_id = ?").bind(id).first<Obj>();
    if (!own && (q?.copies !== 1 || !await mayPlay(env, account, id, code))) throw new HttpError(400, "Its maker hasn't let people copy it.");
    const n = await env.DB.prepare("SELECT COUNT(*) AS n FROM items WHERE account_id = ? AND retired = 0").bind(account).first<{ n: number }>();
    if ((n?.n ?? 0) >= MAX_BLUEPRINTS) throw new HttpError(400, `You can keep up to ${MAX_BLUEPRINTS} creations. Delete some old ones first.`);
    let d: Obj = {};
    try { d = obj(JSON.parse(String(it.data))); } catch { /* empty */ }
    if (!own) d.rewards = [];           // those are the other maker's things, and only they can hand them out
    const fresh = "IT-" + randomToken(9).replace(/[-_]/g, "x"), t = now(), text = JSON.stringify(d), card = questCard(d);
    const anon = (await env.DB.prepare("SELECT anon FROM quests WHERE account_id = ? LIMIT 1").bind(account).first<{ anon: string }>())?.anon ?? randomToken(9);
    await env.DB.batch([
      env.DB.prepare("INSERT INTO items (id, account_id, character_id, kind, name, icon, quality, data, shared, created, updated) VALUES (?,?,?,'quest',?,?,?,?,0,?,?)").bind(fresh, account, c.id, `${String(it.name).slice(0, 53)} (copy)`, it.icon, it.quality, text, t, t),
      env.DB.prepare("INSERT INTO quests (item_id, account_id, who, card, minutes, anon, from_name, updated) VALUES (?,?,'me',?,?,?,?,?)").bind(fresh, account, JSON.stringify(card), card.minutes, anon, own ? "" : `${it.name}${q?.named === 1 && q.name ? ` by ${q.name}` : ""}`, t),
    ]);
    return json({ ok: true, id: fresh });
  }
  return null;
}
