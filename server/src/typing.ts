// "Alex is typing...": who among the people around you is writing something right now. One short-lived row a person; nothing about
// what's written is ever sent, and it's gone seconds after they stop.
import { Env, auth, body, json, nameKey, now, ownCharacter, throttle } from "./core";

type Obj = Record<string, unknown>;
const LASTS_MS = 10_000;
const KINDS = ["near", "party", "tell"];

export async function typing(req: Request, env: Env): Promise<Response> {
  const account = await auth(req, env);
  throttle("typing:" + account, 90, 60_000);
  const b = await body<Obj>(req);
  const me = await ownCharacter(env, account, Math.max(0, Math.floor(Number(b.characterId) || 0)));
  const key = (o: unknown) => { const x = (o ?? {}) as Obj; return nameKey(String(x.name ?? "").slice(0, 32), String(x.world ?? "").slice(0, 20)); };
  const keys = (v: unknown, max: number) => new Set((Array.isArray(v) ? v : []).slice(0, max).map(key));
  const t = now();
  const kind = String(b.kind ?? "");
  if (KINDS.includes(kind)) {
    await env.DB.prepare("INSERT INTO typing (character_id, kind, to_key, until) VALUES (?,?,?,?) ON CONFLICT(character_id) DO UPDATE SET kind = excluded.kind, to_key = excluded.to_key, until = excluded.until")
      .bind(me.id, kind, kind === "tell" ? key(b.to) : "", t + LASTS_MS).run();
  } else if (b.stopped === true) await env.DB.prepare("DELETE FROM typing WHERE character_id = ?").bind(me.id).run();

  // only people you can already see are asked about, and only for what you'd be able to read
  const near = keys(b.near, 24), party = keys(b.party, 8), mine = nameKey(String(me.name), String(me.world));
  const rows = (await env.DB.prepare(
    `SELECT ch.name, ch.world, ch.name_key, ty.kind, ty.to_key FROM typing ty JOIN characters ch ON ch.id = ty.character_id
     JOIN accounts acc ON acc.id = ch.account_id AND acc.banned = 0 WHERE ty.until > ? AND ty.character_id <> ? LIMIT 300`).bind(t, me.id).all<Obj>()).results;
  const who = rows.filter((r) => {
    const k = String(r.name_key);
    return r.kind === "tell" ? r.to_key === mine : r.kind === "party" ? party.has(k) : near.has(k);
  }).slice(0, 8).map((r) => ({ name: r.name, world: r.world, kind: r.kind }));
  return json({ who });
}
