// What moderators hand out: battle items, HP and MP and the rest, lasting changes to battle stats, and things from their Workshop.
// Most of it lives on the person's own PC, so it waits here until their plugin checks in and says it's got it.
import { Env, HttpError, body, json, limit, nameKey, now } from "./core";
import { addToBag } from "./extended";

type Obj = Record<string, unknown>;
const int = (v: unknown, lo: number, hi: number) => Math.max(lo, Math.min(hi, Math.trunc(Number(v) || 0)));
const DAY = 86_400_000;

// the medicines battles know (BattleItems.Medicine in the plugin)
const ITEMS = ["Potion", "Hi-Potion", "X-Potion", "Mega-Potion", "Ether", "Elixir", "Phoenix Down", "Antidote", "Eye Drops", "Echo Drops", "Max-Potion", "Super-Potion", "Hyper-Potion", "Ultra-Potion",
  "Hi-Ether", "Mega-Ether", "X-Ether", "Max-Ether", "Super-Ether", "Hi-Elixir"];
const AILS = ["Poison", "Silence", "Darkness", "Slow"];

/** HP and MP, then FFX's eight. */
export const cleanPlus = (v: unknown) => (Array.isArray(v) && v.length === 10 ? v : []).map((x, i) => int(x, i === 0 ? -9999 : i === 1 ? -999 : -10, i === 0 ? 9999 : i === 1 ? 999 : 10));

/** Whatever's waiting, less what they've already had. It stays until they say so, in case the answer never reaches them. */
export async function grantsFor(env: Env, who: unknown, got: unknown): Promise<Obj[]> {
  // a plugin from before this doesn't say, and wouldn't know what to do with them
  if (typeof got !== "number") return [];
  const rows = (await env.DB.prepare("SELECT id, data FROM grants WHERE to_char = ? ORDER BY id LIMIT 60").bind(who).all<{ id: number; data: string }>()).results;
  if (rows.some((r) => r.id <= got)) await env.DB.prepare("DELETE FROM grants WHERE to_char = ? AND id <= ?").bind(who, int(got, 0, 1e15)).run();
  return rows.filter((r) => r.id > got).map((r) => ({ id: r.id, ...(JSON.parse(r.data) as Obj) }));
}

export async function grantRoutes(req: Request, env: Env, admin: string, m: string, path: string, url: URL): Promise<Response> {
  const find = async (name: unknown, world: unknown) => {
    const t = await env.DB.prepare("SELECT ch.id, ch.name, ch.world FROM characters ch JOIN accounts a ON a.id = ch.account_id AND a.banned = 0 WHERE ch.name_key = ?")
      .bind(nameKey(String(name ?? "").trim(), String(world ?? "").trim())).first<Obj>();
    if (!t) throw new HttpError(404, `${String(name ?? "").trim() || "They"} isn't on Commsphere. Check the name and home world.`);
    return t;
  };
  const about = async (t: Obj) => {
    const b = await env.DB.prepare("SELECT plus FROM boons WHERE character_id = ?").bind(t.id).first<{ plus: string }>();
    const n = await env.DB.prepare("SELECT COUNT(*) AS n FROM grants WHERE to_char = ?").bind(t.id).first<{ n: number }>();
    return json({ name: t.name, world: t.world, plus: b ? JSON.parse(b.plus) : [], waiting: n?.n ?? 0 });
  };
  if (m === "GET" && path === "/admin/person") return about(await find(url.searchParams.get("name"), url.searchParams.get("world")));
  if (m !== "POST" || path !== "/admin/grant") throw new HttpError(404, "Not found.");

  const b = await body<Obj>(req);
  const t = await find(b.name, b.world);
  await limit(env, `grant:${admin}`, 120, 10 * 60_000, "That's a lot at once. Give it a few minutes.");
  const n = await env.DB.prepare("SELECT COUNT(*) AS n FROM grants WHERE to_char = ?").bind(t.id).first<{ n: number }>();
  if ((n?.n ?? 0) >= 50) throw new HttpError(400, `${t.name} hasn't been on to pick up what's already waiting.`);
  let data: Obj;
  switch (b.kind) {
    case "item": {
      const count = int(b.count, -99, 99);
      if (!ITEMS.includes(String(b.item)) || count === 0) throw new HttpError(400, "Pick an item and how many.");
      data = { item: b.item, count };
      break;
    }
    case "state": {
      data = {};
      for (const k of ["hp", "mp", "od"]) if (typeof b[k] === "number") data[k] = int(b[k], k === "hp" ? 1 : 0, 1000);
      if (b.clear === true) data.clear = true;
      const a = (b.ails ?? {}) as Obj, ails: Obj = {};
      for (const k of AILS) if (typeof a[k] === "number") ails[k] = int(a[k], 1, 9);
      if (Object.keys(ails).length) data.ails = ails;
      if (!Object.keys(data).length) throw new HttpError(400, "That wouldn't change anything.");
      break;
    }
    case "stats": {
      const plus = cleanPlus(b.plus);
      if (plus.length !== 10) throw new HttpError(400, "That isn't a set of stats.");
      const none = plus.every((x) => x === 0);
      if (none) await env.DB.prepare("DELETE FROM boons WHERE character_id = ?").bind(t.id).run();
      else await env.DB.prepare("INSERT INTO boons (character_id, plus, by_account, updated) VALUES (?,?,?,?) ON CONFLICT(character_id) DO UPDATE SET plus = excluded.plus, by_account = excluded.by_account, updated = excluded.updated")
        .bind(t.id, JSON.stringify(plus), admin, now()).run();
      data = { plus: none ? [] : plus };
      break;
    }
    case "bag": {
      const it = await env.DB.prepare("SELECT id, name FROM items WHERE id = ? AND account_id = ?").bind(String(b.item ?? ""), admin).first<Obj>();
      if (!it) throw new HttpError(404, "That isn't one of your Workshop items.");
      const count = int(b.count, 1, 99);
      await addToBag(env, Number(t.id), String(it.id), count);
      data = { bag: it.name, count };
      break;
    }
    default: throw new HttpError(400, "Not something that can be given.");
  }
  await env.DB.batch([
    env.DB.prepare("INSERT INTO grants (to_char, by_account, data, created) VALUES (?,?,?,?)").bind(t.id, admin, JSON.stringify(data), now()),
    env.DB.prepare("DELETE FROM grants WHERE created < ?").bind(now() - 30 * DAY),
  ]);
  return about(t);
}
