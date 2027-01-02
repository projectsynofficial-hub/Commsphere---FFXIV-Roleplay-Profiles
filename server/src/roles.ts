/**
 * Players as enemies in somebody's quest. Nobody's in one without saying yes to it: the maker asks, and whoever's asked sends how
 * they look, how they fight and what they say. They decide who sees them, and can take it all back whenever they like. Until
 * somebody's allowed to see them, a stranger of the game's own stands there instead.
 */
import { Env, HttpError, json, now, randomToken, nameKey, body, auth, limit, HOUR, ownCharacter, throttle } from "./core";
import { mayPlay } from "./quests";

type Obj = Record<string, unknown>;
const obj = (v: unknown): Obj => (v && typeof v === "object" && !Array.isArray(v) ? (v as Obj) : {});
const arr = (v: unknown, max: number): unknown[] => (Array.isArray(v) ? v.slice(0, max) : []);
const int = (v: unknown, lo: number, hi: number, d = lo) => { const n = Math.floor(Number(v)); return Number.isFinite(n) ? Math.max(lo, Math.min(hi, n)) : d; };
const txt = (v: unknown, max: number) => (typeof v === "string" ? v.replace(/[\u0000-\u0009\u000b-\u001f]/g, " ").slice(0, max) : "");
const flag = (v: unknown) => (v === true || v === 1 ? 1 : 0);
const parse = (s: unknown, d: unknown) => { try { return JSON.parse(String(s)); } catch { return d; } };

export const ROLE = /^RL-[A-Za-z0-9]{6,20}$/;
/** What somebody can agree to: whoever could play it when they said so, their own bonds, their own Free Company, or everyone. */
const SCOPES = ["quest", "bonds", "fc", "all"];
export const ASKS = ["anyone", "fc", "bonds", "nobody"];
const WHEN = ["start", "move", "hit", "half", "ko", "won", "lost"];
const MAX_ROLES = 12;                    // in one quest
export const MAX_PACK = 95 * 1024 * 1024;
const WIDE: Record<string, number> = { me: 0, party: 1, people: 1, bonds: 2, fc: 2, code: 3, all: 4 };
/** Still no wider than it was when they agreed. Bonds and a Free Company are different people, so one doesn't stand for the other. */
const within = (is: string, was: string) => is === was || (WIDE[is] ?? 9) < (WIDE[was] ?? 0);

function cleanLook(v: unknown): Obj | null {
  const l = obj(v), face = arr(l.face, 26).map((x) => int(x, 0, 255)), gear = arr(l.gear, 10).map((x) => String(x)), held = arr(l.held, 2).map((x) => String(x));
  if (face.length !== 26 || gear.length !== 10 || held.length !== 2 || ![...gear, ...held].every((x) => /^\d{1,20}$/.test(x))) return null;
  return { face, gear, held, glasses: arr(l.glasses, 2).map((x) => int(x, 0, 65535)), hat: flag(l.hat) === 1, visor: flag(l.visor) === 1, job: int(l.job, 0, 99) };
}
const cleanMoves = (v: unknown) => arr(v, 24).map(obj).map((m) => ({
  n: txt(m.n, 40).trim(), k: int(m.k, 0, 7), c: int(m.c, 0, 999), w: int(m.w, 0, 2, 1), h: flag(m.h), f: flag(m.f), s: flag(m.s), bo: flag(m.bo), x: int(m.x, 0, 8), a: int(m.a, 0, 2000000), v: int(m.v, 0, 2000000), bs: int(m.bs, 0, 200000), ar: flag(m.ar), so: flag(m.so),
})).filter((m) => m.n && m.k !== 5);
const cleanLines = (v: unknown) => arr(v, 80).map(obj).map((l) => ({ at: WHEN.includes(String(l.at)) ? String(l.at) : "start", move: txt(l.move, 40).trim(), text: txt(l.text, 400).trim() })).filter((l) => l.text);

const bonded = (env: Env, account: string, character: unknown) => env.DB.prepare(`SELECT 1 AS x FROM bonds b JOIN characters c ON c.id = CASE WHEN b.from_char = ?2 THEN b.to_char ELSE b.from_char END
  WHERE b.status = 'accepted' AND (b.from_char = ?2 OR b.to_char = ?2) AND c.account_id = ?1 LIMIT 1`).bind(account, character).first();
const sameFc = (env: Env, account: string, character: unknown) => env.DB.prepare(`SELECT 1 AS x FROM team_members a JOIN teams t ON t.id = a.team_id AND t.kind = 'fc' AND t.hidden = 0 JOIN team_members b ON b.team_id = a.team_id JOIN characters c ON c.id = b.character_id
  WHERE a.character_id = ?2 AND c.account_id = ?1 LIMIT 1`).bind(account, character).first();

/** Whether this account gets to see them, or what they're wearing of mods. */
async function sees(env: Env, account: string, r: Obj, scope: unknown): Promise<boolean> {
  if (r.state !== "yes" || !scope) return false;
  if (r.player === account || r.account_id === account) return true;
  if (scope === "all") return true;
  if (scope === "bonds") return !!(await bonded(env, account, r.character_id));
  if (scope === "fc") return !!(await sameFc(env, account, r.character_id));
  return within(String(r.who ?? "me"), String(r.who_then));
}

const ROWS = `SELECT r.*, coalesce(q.who, 'me') AS who, i.name AS quest, i.retired, i.hidden AS away, pc.name AS pname, pc.world AS pworld, mc.name AS mname, mc.world AS mworld
  FROM roles r JOIN items i ON i.id = r.item_id LEFT JOIN quests q ON q.item_id = r.item_id JOIN characters pc ON pc.id = r.character_id LEFT JOIN characters mc ON mc.id = i.character_id`;
const pack = (r: Obj) => (Number(r.pack_bytes) > 0 ? { bytes: r.pack_bytes, stamp: r.pack_stamp, adult: r.adult === 1 } : null);

/** What the one playing the part sees of it. */
const mineOut = (r: Obj) => ({
  id: r.id, item: r.item_id, quest: r.quest, maker: r.mname ?? "", makerWorld: r.mworld ?? "", title: r.title, note: r.note, state: r.state, shown: r.shown, scope: r.scope, modScope: r.mod_scope, adult: r.adult === 1, live: r.live === 1,
  lines: parse(r.lines, []), moves: parse(r.moves, []), ready: r.look !== "", pack: pack(r), who: r.who, wider: r.state === "yes" && (r.scope === "quest" || r.mod_scope === "quest") && !within(String(r.who), String(r.who_then)), gone: r.retired === 1,
});
/** And what its maker does. They can read what'll be said in their quest, but it isn't theirs to change. */
const makerOut = (r: Obj) => ({
  id: r.id, title: r.title, state: r.state, name: r.pname, world: r.pworld, shown: r.shown, scope: r.scope, live: r.live === 1, lines: parse(r.lines, []), pack: pack(r), wider: r.state === "yes" && r.scope === "quest" && !within(String(r.who), String(r.who_then)),
});

async function dropPack(env: Env, r: Obj) { if (r.pack_key && env.IMAGES) await env.IMAGES.delete(String(r.pack_key)); }

export async function roleRoutes(req: Request, env: Env, m: string, path: string, url: URL): Promise<Response | null> {
  if (!path.startsWith("/roles")) return null;
  const account = await auth(req, env);

  // asking somebody to be in it
  if (m === "POST" && path === "/roles") {
    const b = await body<Obj>(req);
    await limit(env, `roleask:${account}`, 30, 24 * HOUR, "That's a lot of people asked in one day. Try again tomorrow.");
    const it = await env.DB.prepare("SELECT * FROM items WHERE id = ? AND kind = 'quest' AND account_id = ? AND retired = 0").bind(String(b.item), account).first<Obj>();
    if (!it) throw new HttpError(404, "Save the quest first.");
    const t = await env.DB.prepare("SELECT ch.* FROM characters ch JOIN accounts a ON a.id = ch.account_id AND a.banned = 0 WHERE ch.name_key = ?").bind(nameKey(String(b.name ?? ""), String(b.world ?? ""))).first<Obj>();
    if (!t) throw new HttpError(404, "They aren't on Commsphere.");
    if (t.account_id !== account) {
      const may = String(t.role_asks ?? "bonds");
      const ok = may === "anyone" || (may === "bonds" && !!(await bonded(env, String(t.account_id), it.character_id))) || (may === "fc" && !!(await sameFc(env, String(t.account_id), it.character_id)));
      const blocked = await env.DB.prepare("SELECT 1 AS x FROM battle_blocks b JOIN characters c ON c.account_id = ?1 WHERE b.account_id = ?2 AND b.name_key = c.name_key LIMIT 1").bind(account, t.account_id).first();
      if (!ok || blocked) throw new HttpError(403, `${t.name} isn't taking requests from you to be in quests.`);
    }
    const n = await env.DB.prepare("SELECT COUNT(*) AS n, SUM(character_id = ?2) AS them FROM roles WHERE item_id = ?1").bind(it.id, t.id).first<{ n: number; them: number }>();
    if ((n?.them ?? 0) > 0) throw new HttpError(409, `${t.name}'s already been asked for this quest.`);
    if ((n?.n ?? 0) >= MAX_ROLES) throw new HttpError(400, `A quest can have up to ${MAX_ROLES} players in it.`);
    const id = "RL-" + randomToken(9).replace(/[-_]/g, "x");
    await env.DB.prepare("INSERT INTO roles (id, item_id, account_id, character_id, player, title, note, state, created, updated) VALUES (?,?,?,?,?,?,?,'asked',?,?)")
      .bind(id, it.id, account, t.id, t.account_id, txt(b.title, 60).trim() || "An enemy", txt(b.note, 400).trim(), now(), now()).run();
    return json(makerOut((await env.DB.prepare(`${ROWS} WHERE r.id = ?`).bind(id).first<Obj>())!));
  }

  // who may ask me
  if (path === "/roles/me") {
    const cid = m === "GET" ? url.searchParams.get("characterId") : null;
    const b = m === "PUT" ? await body<Obj>(req) : {};
    const c = await ownCharacter(env, account, int(cid ?? b.characterId, 0, 1e12));
    if (m === "PUT") {
      await env.DB.prepare("UPDATE characters SET role_asks = ? WHERE id = ?").bind(ASKS.includes(String(b.asks)) ? String(b.asks) : "bonds", c.id).run();
      return json({ ok: true });
    }
    const r = await env.DB.prepare(`${ROWS} WHERE r.character_id = ? AND (i.retired = 0 OR r.state = 'yes') AND r.state <> 'no' ORDER BY r.state, r.created DESC LIMIT 100`).bind(c.id).all<Obj>();
    return json({ asks: c.role_asks ?? "bonds", results: r.results.map(mineOut) });
  }

  // everybody in a quest: for its maker, and for somebody who's playing it
  const im = path.match(/^\/roles\/(quest|play)\/(IT-[A-Za-z0-9]{6,20})$/);
  if (m === "GET" && im) {
    const rows = (await env.DB.prepare(`${ROWS} WHERE r.item_id = ? ORDER BY r.created`).bind(im[2]).all<Obj>()).results;
    if (im[1] === "quest") return json({ results: rows.filter((r) => r.account_id === account).map(makerOut) });
    throttle(`roleplay:${account}`, 40, 60_000);
    if (!rows.length || !(await mayPlay(env, account, im[2]))) return json({ results: [] });
    const out: Obj[] = [];
    for (const r of rows) {
      if (r.look === "" || r.away === 1 || !(await sees(env, account, r, r.scope))) continue;
      const p = pack(r);
      out.push({ id: r.id, character: r.character_id, shown: r.shown, look: parse(r.look, null), moves: parse(r.moves, []), lines: parse(r.lines, []), live: r.live === 1, pack: p && (await sees(env, account, r, r.mod_scope)) ? p : null });
    }
    return json({ results: out });
  }

  const pm = path.match(/^\/roles\/(RL-[A-Za-z0-9]{6,20})(?:\/(pack))?$/);
  if (!pm) return null;
  const r = await env.DB.prepare(`${ROWS} WHERE r.id = ?`).bind(pm[1]).first<Obj>();
  const mine = r?.player === account, makers = r?.account_id === account;
  const none = () => new HttpError(404, "That isn't there any more.");
  if (!r) throw none();

  if (pm[2] === "pack") {
    if (m === "GET") {
      await limit(env, `rolepack:${account}`, 60, HOUR);
      if (!env.IMAGES || Number(r.pack_bytes) <= 0 || !(await sees(env, account, r, r.mod_scope)) || (!mine && !(await mayPlay(env, account, String(r.item_id))))) throw none();
      const f = await env.IMAGES.get(String(r.pack_key));
      if (!f) throw none();
      return new Response(f.body, { headers: { "content-type": "application/zip", "content-length": String(f.size), "cache-control": "private, no-store" } });
    }
    if (!mine || r.state !== "yes") throw none();
    if (m === "DELETE") {
      await dropPack(env, r);
      await env.DB.prepare("UPDATE roles SET pack_key = '', pack_bytes = 0, pack_stamp = 0, updated = ? WHERE id = ?").bind(now(), r.id).run();
      return json({ ok: true });
    }
    if (m === "PUT") {
      if (!env.IMAGES) throw new HttpError(503, "This server has nowhere to keep mods.");
      await limit(env, `rolesend:${account}`, 20, 24 * HOUR, "You've sent a lot of mods today. Try again tomorrow.");
      const size = Number(req.headers.get("content-length") ?? 0);
      if (!size || !req.body) throw new HttpError(400, "There's nothing in it.");
      if (size > MAX_PACK) throw new HttpError(413, "That's more than 95 MB of mods.");
      const stamp = now(), key = `roles/${r.id}-${randomToken(12)}.zip`;
      await env.IMAGES.put(key, req.body, { httpMetadata: { contentType: "application/zip" } });
      await dropPack(env, r);
      await env.DB.prepare("UPDATE roles SET pack_key = ?, pack_bytes = ?, pack_stamp = ?, updated = ? WHERE id = ?").bind(key, size, stamp, stamp, r.id).run();
      return json({ ok: true, bytes: size, stamp });
    }
    return null;
  }

  // yes, no, or something about it has changed
  if (m === "PUT" && mine) {
    await limit(env, `roleset:${account}`, 200, HOUR);
    const b = await body<Obj>(req);
    if (b.yes === false) {
      await dropPack(env, r);
      await env.DB.prepare("UPDATE roles SET state = 'no', look = '', moves = '[]', lines = '[]', pack_key = '', pack_bytes = 0, pack_stamp = 0, scope = '', mod_scope = '', updated = ? WHERE id = ?").bind(now(), r.id).run();
      return json({ ok: true });
    }
    const look = b.look == null ? null : cleanLook(b.look);
    if (b.look != null && !look) throw new HttpError(400, "How you look couldn't be read. Try again.");
    if (!look && r.look === "") throw new HttpError(400, "It needs to know how you look first.");
    const scope = SCOPES.includes(String(b.scope)) ? String(b.scope) : "quest", mods = SCOPES.includes(String(b.modScope)) ? String(b.modScope) : "";
    await env.DB.prepare("UPDATE roles SET state = 'yes', look = ?, moves = ?, lines = ?, shown = ?, scope = ?, mod_scope = ?, adult = ?, live = ?, who_then = ?, updated = ? WHERE id = ?")
      .bind(look ? JSON.stringify(look) : r.look, b.moves == null ? r.moves : JSON.stringify(cleanMoves(b.moves)), b.lines == null ? r.lines : JSON.stringify(cleanLines(b.lines)),
        txt(b.shown, 40).trim(), scope, mods, flag(b.adult), b.live === false ? 0 : 1, r.who, now(), r.id).run();
    return json(mineOut((await env.DB.prepare(`${ROWS} WHERE r.id = ?`).bind(r.id).first<Obj>())!));
  }
  // either of them can call the whole thing off
  if (m === "DELETE" && (mine || makers)) {
    await dropPack(env, r);
    await env.DB.prepare("DELETE FROM roles WHERE id = ?").bind(r.id).run();
    return json({ ok: true });
  }
  throw none();
}

/** Which of these are played by somebody who's coming along: they said they'd play it themselves when they're there. */
export async function playedBy(env: Env, roles: string[], coming: number[]): Promise<Map<string, number>> {
  const ids = [...new Set(roles.filter((x) => ROLE.test(x)))].slice(0, 11), got = new Map<string, number>();
  if (!ids.length || !coming.length) return got;
  const r = await env.DB.prepare(`SELECT id, character_id FROM roles WHERE state = 'yes' AND live = 1 AND id IN (${ids.map(() => "?").join(",")})`).bind(...ids).all<{ id: string; character_id: number }>();
  for (const x of r.results) if (coming.includes(Number(x.character_id))) got.set(x.id, Number(x.character_id));
  return got;
}

/** A quest that's been deleted doesn't keep anybody's mods. */
export async function forgetRoles(env: Env) {
  const r = await env.DB.prepare("SELECT r.id, r.pack_key FROM roles r LEFT JOIN items i ON i.id = r.item_id WHERE r.pack_key <> '' AND (i.id IS NULL OR i.retired = 1) LIMIT 20").all<Obj>();
  for (const x of r.results) {
    await dropPack(env, x);
    await env.DB.prepare("UPDATE roles SET pack_key = '', pack_bytes = 0, pack_stamp = 0 WHERE id = ?").bind(x.id).run();
  }
}

/** Everything an account or a character had in other people's quests, and everybody in theirs. */
export async function dropRoles(env: Env, where: string, ...args: unknown[]) {
  const r = await env.DB.prepare(`SELECT id, pack_key FROM roles WHERE ${where} LIMIT 1000`).bind(...args).all<Obj>();
  for (const x of r.results) await dropPack(env, x);
  await env.DB.prepare(`DELETE FROM roles WHERE ${where}`).bind(...args).run();
}
