// Mounts people have got off and left standing. One short-lived row a person: it goes when they mount up again, leave the zone,
// log out or put it away, and it isn't handed out once they've stopped checking in. Whose it is is never said outright: there's only a fingerprint.
import { Env, HttpError, ONLINE_MS, auth, body, json, now, ownCharacter, throttle } from "./core";

type Obj = Record<string, unknown>;
const int = (v: unknown, max: number) => { const n = Math.floor(Number(v)); return Number.isFinite(n) && n > 0 ? Math.min(n, max) : 0; };
const place = (b: Obj) => ({ world: String(b.world ?? "").trim().slice(0, 20), territory: int(b.territory, 65535), ward: int(b.ward, 99), instance: int(b.instance, 20) });
const spot = (v: unknown, max: number, round = 100) => { const n = Number(v); if (v === null || v === undefined || !Number.isFinite(n) || Math.abs(n) > max) throw new HttpError(400, "That isn't a place."); return Math.round(n * round) / round; };

async function mark(key: string): Promise<string> {
  const h = await crypto.subtle.digest("SHA-256", new TextEncoder().encode(key));
  return [...new Uint8Array(h)].slice(0, 8).map((x) => x.toString(16).padStart(2, "0")).join("");
}

/** Everybody else's in the same place, newest first. */
export async function parkedAt(env: Env, me: number, b: Obj): Promise<Obj[]> {
  const p = place(b);
  if (!p.world || !p.territory) return [];
  const rows = (await env.DB.prepare(
    `SELECT k.id, k.mount, k.gear, k.size, k.x, k.y, k.z, k.yaw, ch.name_key FROM parked k JOIN characters ch ON ch.id = k.character_id AND ch.seen > ?
     JOIN accounts acc ON acc.id = ch.account_id AND acc.banned = 0
     WHERE k.territory = ? AND k.world = ? AND k.ward = ? AND k.instance = ? AND k.character_id <> ? ORDER BY k.created DESC LIMIT 60`)
    .bind(now() - ONLINE_MS, p.territory, p.world, p.ward, p.instance, me).all<Obj>()).results;
  // a fingerprint of who left it: somebody who's just watched them ride it can match the two, and it can keep the look it had
  return Promise.all(rows.map(async ({ name_key, ...r }) => ({ ...r, gear: JSON.parse(String(r.gear)), who: await mark(String(name_key)) })));
}

/** A check-in from somewhere else means they've left it behind for good. */
export async function leftParked(env: Env, me: number, b: Obj): Promise<void> {
  const p = place(b);
  if (p.world && p.territory) await env.DB.prepare("DELETE FROM parked WHERE character_id = ? AND NOT (territory = ? AND world = ? AND ward = ?)").bind(me, p.territory, p.world, p.ward).run();
}

export const forgetParked = (env: Env) => env.DB.prepare("DELETE FROM parked WHERE character_id IN (SELECT id FROM characters WHERE seen < ?)").bind(now() - ONLINE_MS).run();

/** Leave one, take it away, or just look around. The answer's always what's standing about. */
export async function parked(req: Request, env: Env): Promise<Response> {
  const account = await auth(req, env);
  throttle("parked:" + account, 40, 60_000);
  const b = await body<Obj>(req);
  const me = Number((await ownCharacter(env, account, int(b.characterId, 2 ** 52))).id);
  if (b.put && typeof b.put === "object") {
    const o = b.put as Obj, p = place(b), mount = int(o.mount, 65535);
    if (!p.world || !p.territory || !mount) throw new HttpError(400, "That isn't a place.");
    const gear = (Array.isArray(o.gear) ? o.gear : []).slice(0, 5).map((g) => int(g, 2 ** 40));
    const size = Math.max(0.3, Math.min(3, Number(o.size) || 1));
    await env.DB.prepare(`INSERT OR REPLACE INTO parked (character_id, id, world, territory, ward, instance, mount, gear, size, x, y, z, yaw, created) VALUES (?,?,?,?,?,?,?,?,?,?,?,?,?,?)`)
      .bind(me, crypto.randomUUID().slice(0, 13), p.world, p.territory, p.ward, p.instance, mount, JSON.stringify(gear), size, spot(o.x, 5000), spot(o.y, 5000), spot(o.z, 5000), spot(o.yaw, 7, 1000), now()).run();
  } else if (b.gone === true) await env.DB.prepare("DELETE FROM parked WHERE character_id = ?").bind(me).run();
  return json({ parked: b.look === true ? await parkedAt(env, me, b) : [] });
}
