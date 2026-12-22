/**
 * Community features: scenes (with server-rolled dice), thank-you notes, team banks, event pins on the
 * map, crafting, and the public web page for a profile (with a preview card for Discord).
 */
import { ONLINE_MS, isOn,
  Env, HttpError, json, now, randomToken, nameKey, body, str, auth, limit, HOUR, ownCharacter, optionalAuth, throttle, liveAuras,
} from "./core";
import { SCENE_IDLE_MS, SCENE_MAX_MS, bondsWaiting, closeScene } from "./story";
import { addToBag, ownStack, takeFromStack, itemOut, ITEM_COLS, rollDice } from "./extended";

type Obj = Record<string, unknown>;
const obj = (v: unknown): Obj => (v && typeof v === "object" && !Array.isArray(v) ? (v as Obj) : {});
const int = (v: unknown, lo: number, hi: number, d = lo) => {
  const n = Math.floor(Number(v));
  return Number.isFinite(n) ? Math.max(lo, Math.min(hi, n)) : d;
};
const MAX_SCENE_MEMBERS = 150;
const DICE = /^\s*(\d{1,2})d(\d{1,3})\s*([+-]\s*\d{1,3})?\s*$/i;

async function memberDisplay(env: Env, sceneId: string) {
  const r = await env.DB.prepare(
    `SELECT ch.id, ch.name, ch.world, ch.ic, json_extract(cd.data_c, '$.first') AS first, json_extract(cd.data_c, '$.last') AS last,
            json_extract(cd.data_c, '$.nameColor') AS color
     FROM scene_members m JOIN characters ch ON ch.id = m.character_id
     LEFT JOIN cards cd ON cd.id = ch.active_card AND cd.hidden = 0
     WHERE m.scene_id = ? ORDER BY m.joined`).bind(sceneId).all<Obj>();
  return r.results.map((x) => ({
    id: x.id, name: x.name, world: x.world, ic: x.ic === 1,
    display: `${x.first ?? ""} ${x.last ?? ""}`.trim() || x.name, color: x.color ?? "",
  }));
}

async function sceneOut(env: Env, s: Obj, since = 0) {
  const rolls = await env.DB.prepare(
    `SELECT r.*, ch.name FROM scene_rolls r JOIN characters ch ON ch.id = r.character_id
     WHERE r.scene_id = ? AND r.id > ? AND r.posted = 0 ORDER BY r.id DESC LIMIT 60`).bind(s.id, since).all<Obj>();
  return {
    id: s.id, title: s.title, world: s.world, territory: s.territory, ward: s.ward, zone: s.zone, open: s.open === 1,
    owner: s.owner_name ?? "", ownerWorld: s.owner_world ?? "", created: s.created, updated: s.updated,
    members: await memberDisplay(env, String(s.id)),
    rolls: rolls.results.reverse().map((r) => {
      let dice: number[] = [];
      try { dice = JSON.parse(String(r.rolls)); } catch { dice = []; }
      return { id: r.id, name: r.name, label: r.label, spec: r.spec, rolls: dice, total: r.total, created: r.created };
    }),
  };
}

async function teamAccess(env: Env, account: string, teamId: string) {
  const t = await env.DB.prepare("SELECT id, name, account_id FROM teams WHERE id = ? AND hidden = 0").bind(teamId).first<Obj>();
  if (!t) throw new HttpError(404, "That team is gone.");
  if (t.account_id === account) return t;
  const m = await env.DB.prepare(
    "SELECT 1 AS x FROM team_members m JOIN characters ch ON ch.id = m.character_id WHERE m.team_id = ? AND ch.account_id = ? LIMIT 1")
    .bind(teamId, account).first();
  if (!m) throw new HttpError(403, "Only members can open this team's bank.");
  return t;
}

/** The About page as plain text, whichever layout it uses. */
function aboutText(a: Obj): string {
  if (String(a.text ?? "").trim()) return String(a.text);
  const frames = Array.isArray(a.frames) ? (a.frames as Obj[]).map((f) => String(f.text ?? "")).filter((t) => t.trim()) : [];
  if (frames.length) return frames.join("\n\n");
  return [a.appearance, a.personality, a.history].map((x) => String(x ?? "")).filter((t) => t.trim()).join("\n\n");
}

const esc = (s: unknown) => String(s ?? "").replace(/[&<>"']/g, (c) => ({ "&": "&amp;", "<": "&lt;", ">": "&gt;", '"': "&quot;", "'": "&#39;" }[c]!));

/** You're in one scene at a time: step out of any other, and close it if you were the last one there. */
async function leaveOthers(env: Env, cid: unknown, except: string) {
  const r = await env.DB.prepare("SELECT s.* FROM scene_members m JOIN scenes s ON s.id = m.scene_id WHERE m.character_id = ? AND m.scene_id <> ?").bind(cid, except).all<Obj>();
  for (const s of r.results) {
    await env.DB.prepare("DELETE FROM scene_members WHERE scene_id = ? AND character_id = ?").bind(s.id, cid).run();
    const left = await env.DB.prepare("SELECT 1 AS x FROM scene_members WHERE scene_id = ? LIMIT 1").bind(s.id).first();
    if (!left) await closeScene(env, s);
  }
}

/** The scene a character is in, the open ones around them, and that they're playing right now. */
export async function scenesFor(env: Env, c: Obj, q: { world?: unknown; territory?: unknown; ward?: unknown; since?: unknown }) {
  // the plugin asks this every minute while you play, so it's also how "playing now" is known
  if (Number(c.seen ?? 0) < now() - 5 * 60_000) {
    // one player, one character at a time: whoever they were on before has logged out
    const gone = now() - ONLINE_MS;
    await env.DB.batch([
      env.DB.prepare("UPDATE characters SET seen = ? WHERE id = ?").bind(now(), c.id),
      env.DB.prepare("UPDATE characters SET seen = ? WHERE account_id = ? AND id <> ? AND seen > ?").bind(gone, c.account_id, c.id, gone),
    ]);
  }
  const mine = await env.DB.prepare(
    `SELECT s.*, ch.name AS owner_name, ch.world AS owner_world FROM scene_members m JOIN scenes s ON s.id = m.scene_id AND s.open = 1
     JOIN characters ch ON ch.id = s.character_id WHERE m.character_id = ? AND s.updated > ? LIMIT 1`)
    .bind(c.id, now() - SCENE_IDLE_MS).first<Obj>();
  // someone's still in it: keep it from going idle
  if (mine && Number(mine.updated) < now() - 10 * 60_000 && Number(mine.created) > now() - SCENE_MAX_MS)
    await env.DB.prepare("UPDATE scenes SET updated = ? WHERE id = ?").bind(now(), mine.id).run();
  const here = await env.DB.prepare(
    `SELECT s.*, ch.name AS owner_name, ch.world AS owner_world, (SELECT COUNT(*) FROM scene_members m WHERE m.scene_id = s.id) AS n
     FROM scenes s JOIN characters ch ON ch.id = s.character_id
     WHERE lower(s.world) = lower(?) AND s.territory = ? AND s.ward = ? AND s.open = 1 AND s.updated > ? ORDER BY s.updated DESC LIMIT 20`)
    .bind(String(q.world ?? ""), int(q.territory, 0, 100000), int(q.ward, 0, 60), now() - SCENE_IDLE_MS).all<Obj>();
  return {
    bondRequests: await bondsWaiting(env, c.id),
    current: mine ? await sceneOut(env, mine, int(q.since, 0, 1e15)) : null,
    here: here.results.map((s) => ({ id: s.id, title: s.title, owner: s.owner_name, ownerWorld: s.owner_world, zone: s.zone, count: s.n, updated: s.updated })),
  };
}

export async function communityRoutes(req: Request, env: Env, m: string, path: string, url: URL): Promise<Response | null> {
  // ===== scenes =====
  if (m === "POST" && path === "/scenes") {
    const account = await auth(req, env);
    await limit(env, `scene:${account}`, 20, HOUR);
    const b = await body<Obj>(req);
    const c = await ownCharacter(env, account, int(b.characterId, 0, 1e12));
    const title = str(b.title, 60, "title").trim() || "A scene";
    const id = "SC-" + randomToken(9).replace(/[-_]/g, "x");
    const t = now();
    // you're in one scene at a time
    await leaveOthers(env, c.id, id);
    await env.DB.prepare("INSERT INTO scenes (id, account_id, character_id, title, world, territory, ward, zone, created, updated, listed) VALUES (?,?,?,?,?,?,?,?,?,?,?)")
      .bind(id, account, c.id, title, String(b.world ?? "").slice(0, 20), int(b.territory, 0, 100000), int(b.ward, 0, 60), String(b.zone ?? "").slice(0, 60), t, t, b.listed === true ? 1 : 0).run();
    await env.DB.prepare("INSERT INTO scene_members (scene_id, character_id, joined) VALUES (?,?,?)").bind(id, c.id, t).run();
    await env.DB.prepare("INSERT OR IGNORE INTO scene_people (scene_id, character_id) VALUES (?,?)").bind(id, c.id).run();
    return json({ ok: true, id });
  }

  // open scenes where you are, and the one you're in
  if (m === "GET" && path === "/scenes") {
    const account = await auth(req, env);
    throttle(`scenes:${account}`, 60, 60_000);
    const cid = int(url.searchParams.get("characterId"), 0, 1e12);
    const c = await ownCharacter(env, account, cid);
    return json(await scenesFor(env, c, { world: url.searchParams.get("world"), territory: url.searchParams.get("territory"), ward: url.searchParams.get("ward"), since: url.searchParams.get("since") }));
  }

  const scm = path.match(/^\/scenes\/(SC-[A-Za-z0-9]{6,20})\/(join|leave|roll|rolled|end)$/);
  if (m === "POST" && scm) {
    const account = await auth(req, env);
    const b = await body<Obj>(req);
    const c = await ownCharacter(env, account, int(b.characterId, 0, 1e12));
    const s = await env.DB.prepare("SELECT * FROM scenes WHERE id = ?").bind(scm[1]).first<Obj>();
    if (!s || s.open !== 1 || Number(s.updated) < now() - SCENE_IDLE_MS) throw new HttpError(404, "That scene has ended.");
    const what = scm[2];
    if (what === "join") {
      const n = await env.DB.prepare("SELECT COUNT(*) AS n FROM scene_members WHERE scene_id = ?").bind(s.id).first<{ n: number }>();
      if ((n?.n ?? 0) >= MAX_SCENE_MEMBERS) throw new HttpError(400, "That scene is full.");
      await leaveOthers(env, c.id, String(s.id));
      await env.DB.prepare("INSERT OR IGNORE INTO scene_people (scene_id, character_id) VALUES (?,?)").bind(s.id, c.id).run();
      await env.DB.prepare("INSERT OR IGNORE INTO scene_members (scene_id, character_id, joined) VALUES (?,?,?)").bind(s.id, c.id, now()).run();
    } else if (what === "leave") {
      await env.DB.prepare("DELETE FROM scene_members WHERE scene_id = ? AND character_id = ?").bind(s.id, c.id).run();
      const left = await env.DB.prepare("SELECT COUNT(*) AS n FROM scene_members WHERE scene_id = ?").bind(s.id).first<{ n: number }>();
      if ((left?.n ?? 0) === 0) return json({ ok: true, memory: await closeScene(env, s) });
    } else if (what === "end") {
      if (s.account_id !== account) throw new HttpError(403, "Only whoever started the scene can end it.");
      return json({ ok: true, memory: await closeScene(env, s) });
    } else if (what === "rolled") {
      // a /roll already posted in chat, sent along by whoever rolled it so the scene's memory can recall it
      throttle(`rolled:${account}`, 400, HOUR);
      const inIt = await env.DB.prepare("SELECT 1 AS x FROM scene_members WHERE scene_id = ? AND character_id = ?").bind(s.id, c.id).first();
      if (!inIt) throw new HttpError(403, "You aren't in that scene.");
      const spec = String(b.spec ?? "").slice(0, 60);
      if (!/^[0-9dD+\-]{2,60}$/.test(spec)) throw new HttpError(400, "That isn't a roll.");
      const dice = (Array.isArray(b.rolls) ? b.rolls : []).slice(0, 50).map((x) => int(x, 0, 1000, 0));
      await env.DB.prepare("INSERT INTO scene_rolls (scene_id, character_id, label, spec, rolls, total, created, posted) VALUES (?,?,?,?,?,?,?,1)")
        .bind(s.id, c.id, str(b.label, 40, "label").trim(), spec, JSON.stringify(dice), int(b.total, -1_000_000, 1_000_000, 0), now()).run();
    } else {
      await limit(env, `roll:${account}`, 300, HOUR, "That's a lot of rolling. Take a breath.");
      const inIt = await env.DB.prepare("SELECT 1 AS x FROM scene_members WHERE scene_id = ? AND character_id = ?").bind(s.id, c.id).first();
      if (!inIt) throw new HttpError(403, "Join the scene to roll in it.");
      const spec = str(b.spec, 20, "dice").trim() || "1d20";
      if (!DICE.test(spec)) throw new HttpError(400, "Dice look like 1d20, 2d6 or 1d100+5.");
      const r = rollDice(spec)!;
      await env.DB.prepare("INSERT INTO scene_rolls (scene_id, character_id, label, spec, rolls, total, created) VALUES (?,?,?,?,?,?,?)")
        .bind(s.id, c.id, str(b.label, 40, "label").trim(), r.spec.replace(/\s+/g, ""), JSON.stringify(r.rolls), r.total, now()).run();
    }
    await env.DB.prepare("UPDATE scenes SET updated = ? WHERE id = ?").bind(now(), s.id).run();
    return json({ ok: true });
  }

  // ===== thank-you notes =====
  if (m === "POST" && path === "/kudos") {
    const account = await auth(req, env);
    await limit(env, `kudos:${account}`, 100, 24 * HOUR, "You've sent a lot of thanks today. That's lovely; try again tomorrow.");
    const b = await body<Obj>(req);
    const c = await ownCharacter(env, account, int(b.characterId, 0, 1e12));
    const to = await env.DB.prepare("SELECT ch.id, ch.account_id FROM characters ch JOIN accounts a ON a.id = ch.account_id AND a.banned = 0 WHERE ch.name_key = ?")
      .bind(nameKey(String(b.toName ?? ""), String(b.toWorld ?? ""))).first<Obj>();
    if (!to) throw new HttpError(404, "They aren't on Commsphere.");
    if (to.account_id === account) throw new HttpError(400, "Thanking your own character? Bold.");
    const text = str(b.text, 300, "note").trim();
    if (text.length < 2) throw new HttpError(400, "Say a few words.");
    const dup = await env.DB.prepare("SELECT 1 AS x FROM kudos WHERE from_char = ? AND to_char = ? AND created > ?").bind(c.id, to.id, now() - 6 * HOUR).first();
    if (dup) throw new HttpError(400, "You've thanked them recently already.");
    await env.DB.prepare("INSERT INTO kudos (from_char, to_char, text, created) VALUES (?,?,?,?)").bind(c.id, to.id, text, now()).run();
    return json({ ok: true });
  }

  if (m === "GET" && path === "/kudos") {
    const account = await auth(req, env);
    const c = await ownCharacter(env, account, int(url.searchParams.get("characterId"), 0, 1e12));
    const r = await env.DB.prepare(
      `SELECT k.*, f.name AS from_name, f.world AS from_world FROM kudos k JOIN characters f ON f.id = k.from_char
       WHERE k.to_char = ? ORDER BY k.created DESC LIMIT 100`).bind(c.id).all<Obj>();
    return json({ results: r.results.map((k) => ({ id: k.id, from: k.from_name, fromWorld: k.from_world, text: k.text, shown: k.shown === 1, created: k.created })) });
  }

  const km = path.match(/^\/kudos\/(\d+)$/);
  if (km && (m === "PUT" || m === "DELETE")) {
    const account = await auth(req, env);
    const k = await env.DB.prepare("SELECT k.* FROM kudos k JOIN characters ch ON ch.id = k.to_char AND ch.account_id = ? WHERE k.id = ?").bind(account, Number(km[1])).first<Obj>();
    if (!k) throw new HttpError(404, "Not found.");
    if (m === "DELETE") await env.DB.prepare("DELETE FROM kudos WHERE id = ?").bind(k.id).run();
    else {
      const b = await body<Obj>(req);
      if (b.shown) {
        const n = await env.DB.prepare("SELECT COUNT(*) AS n FROM kudos WHERE to_char = ? AND shown = 1").bind(k.to_char).first<{ n: number }>();
        if ((n?.n ?? 0) >= 6) throw new HttpError(400, "You can show 6 on your profile. Hide one first.");
      }
      await env.DB.prepare("UPDATE kudos SET shown = ? WHERE id = ?").bind(b.shown ? 1 : 0, k.id).run();
    }
    return json({ ok: true });
  }

  // ===== team bank =====
  const tb = path.match(/^\/teams\/([A-Za-z0-9_-]{4,40})\/bank(?:\/(take|put))?$/);
  if (tb) {
    const account = await auth(req, env);
    const team = await teamAccess(env, account, tb[1]);
    if (m === "GET" && !tb[2]) {
      const r = await env.DB.prepare(
        `SELECT tb.id AS sid, tb.count, tb.note, ${ITEM_COLS}, (i.account_id = ?) AS mine
         FROM team_bank tb JOIN items i ON i.id = tb.item_id AND i.hidden = 0 LEFT JOIN characters mk ON mk.id = i.character_id
         WHERE tb.team_id = ? ORDER BY tb.created`).bind(account, team.id).all<Obj>();
      return json({ id: team.id, name: team.name, items: r.results.map((x) => ({ id: x.sid, count: x.count, note: x.note, item: itemOut(x) })) });
    }
    const b = await body<Obj>(req);
    if (m === "POST" && tb[2] === "put") {
      throttle(`bank:${account}`, 200, HOUR);
      const stack = await ownStack(env, account, int(b.inventoryId, 0, 1e12));
      const count = Math.min(int(b.count, 1, 999, 1), Number(stack.count));
      const n = await env.DB.prepare("SELECT COUNT(*) AS n FROM team_bank WHERE team_id = ?").bind(team.id).first<{ n: number }>();
      if ((n?.n ?? 0) >= 60) throw new HttpError(400, "The bank is full.");
      await takeFromStack(env, stack, count);
      await env.DB.prepare("INSERT INTO team_bank (team_id, item_id, count, note, added_by, created) VALUES (?,?,?,?,?,?)")
        .bind(team.id, stack.item_id, count, stack.note ?? "", stack.character_id, now()).run();
      return json({ ok: true });
    }
    if (m === "POST" && tb[2] === "take") {
      throttle(`bank:${account}`, 200, HOUR);
      const c = await ownCharacter(env, account, int(b.characterId, 0, 1e12));
      const row = await env.DB.prepare("SELECT * FROM team_bank WHERE id = ? AND team_id = ?").bind(int(b.slot, 0, 1e12), team.id).first<Obj>();
      if (!row) throw new HttpError(404, "Someone already took that.");
      const count = Math.min(int(b.count, 1, 999, 1), Number(row.count));
      const upd = count >= Number(row.count)
        ? await env.DB.prepare("DELETE FROM team_bank WHERE id = ? AND count = ?").bind(row.id, row.count).run()
        : await env.DB.prepare("UPDATE team_bank SET count = count - ? WHERE id = ? AND count >= ?").bind(count, row.id, count).run();
      if (!upd.meta.changes) throw new HttpError(409, "Someone got there first.");
      try { await addToBag(env, Number(c.id), String(row.item_id), count, String(row.note ?? "")); }
      catch (e) {
        await env.DB.prepare("INSERT INTO team_bank (team_id, item_id, count, note, added_by, created) VALUES (?,?,?,?,?,?)")
          .bind(team.id, row.item_id, count, row.note ?? "", row.added_by, row.created).run();
        throw e;
      }
      return json({ ok: true });
    }
  }

  // ===== event pins: a board event's spot on the map =====
  const pm = path.match(/^\/board\/([A-Za-z0-9_-]{4,40})\/pin$/);
  if (pm && (m === "POST" || m === "DELETE")) {
    const account = await auth(req, env);
    const p = await env.DB.prepare("SELECT id, kind FROM posts WHERE id = ? AND account_id = ?").bind(pm[1], account).first<Obj>();
    if (!p) throw new HttpError(404, "That isn't your post.");
    if (m === "DELETE") { await env.DB.prepare("UPDATE posts SET pin = '' WHERE id = ?").bind(p.id).run(); return json({ ok: true }); }
    const b = await body<Obj>(req);
    const n = (v: unknown) => { const x = Number(v); if (!Number.isFinite(x)) throw new HttpError(400, "Where?"); return Math.round(x * 10) / 10; };
    const pin = { territory: int(b.territory, 1, 100000), map: int(b.map, 0, 100000), ward: int(b.ward, 0, 60), x: n(b.x), z: n(b.z), zone: String(b.zone ?? "").slice(0, 60) };
    await env.DB.prepare("UPDATE posts SET pin = ? WHERE id = ?").bind(JSON.stringify(pin), p.id).run();
    return json({ ok: true });
  }

  // ===== crafting: use a recipe item's ingredients from your bag to make it =====
  if (m === "POST" && path === "/craft") {
    const account = await auth(req, env);
    throttle(`craft:${account}`, 200, HOUR);
    const b = await body<Obj>(req);
    const c = await ownCharacter(env, account, int(b.characterId, 0, 1e12));
    const it = await env.DB.prepare("SELECT * FROM items WHERE id = ? AND hidden = 0 AND retired = 0").bind(String(b.itemId ?? "")).first<Obj>();
    if (!it) throw new HttpError(404, "That recipe is gone.");
    const carries = await env.DB.prepare("SELECT 1 AS x FROM inventory WHERE character_id = ? AND item_id = ? LIMIT 1").bind(c.id, it.id).first();
    if (it.account_id !== account && it.shared !== 1 && !carries) throw new HttpError(403, "You don't know how to make that.");
    let recipe: { item: string; count: number }[] = [];
    try { recipe = (JSON.parse(String(it.data)).recipe ?? []) as typeof recipe; } catch { recipe = []; }
    if (recipe.length === 0) throw new HttpError(400, "That item has no recipe.");
    // check everything first, then take it all
    const bag = await env.DB.prepare("SELECT * FROM inventory WHERE character_id = ?").bind(c.id).all<Obj>();
    for (const r of recipe) {
      const have = bag.results.filter((x) => x.item_id === r.item).reduce((a, x) => a + Number(x.count), 0);
      if (have < r.count) {
        const nm = await env.DB.prepare("SELECT name FROM items WHERE id = ?").bind(r.item).first<{ name: string }>();
        throw new HttpError(400, `You need ${r.count}x ${nm?.name ?? "an ingredient"} (you have ${have}).`);
      }
    }
    for (const r of recipe) {
      let need = r.count;
      for (const x of bag.results.filter((y) => y.item_id === r.item)) {
        if (need <= 0) break;
        const take = Math.min(need, Number(x.count));
        await takeFromStack(env, x, take);
        x.count = Number(x.count) - take;
        need -= take;
      }
    }
    await addToBag(env, Number(c.id), String(it.id), 1);
    return json({ ok: true });
  }

  // ===== the public web page for a profile, with a preview card for Discord and friends =====
  const wp = path.match(/^\/c\/([^/]{3,60})$/);
  if (m === "GET" && wp) {
    throttle(`web:${req.headers.get("cf-connecting-ip") ?? ""}`, 60, 60_000);
    const raw = decodeURIComponent(wp[1]).replace(/-/g, " ");
    const at = raw.lastIndexOf("@");
    const name = at > 0 ? raw.slice(0, at).trim() : raw.trim();
    const world = at > 0 ? raw.slice(at + 1).trim() : "";
    const ch = await env.DB.prepare(
      "SELECT ch.* FROM characters ch JOIN accounts a ON a.id = ch.account_id AND a.banned = 0 WHERE ch.name_key = ? AND ch.listed = 1")
      .bind(nameKey(name, world)).first<Obj>();
    const card = ch?.active_card ? await env.DB.prepare("SELECT * FROM cards WHERE id = ? AND hidden = 0").bind(ch.active_card).first<Obj>() : null;
    const base = `${url.protocol}//${url.host}`;
    let c: Obj = {}, about: Obj = {}, misc: Obj = {};
    try { c = JSON.parse(String(card?.data_c ?? "{}")); } catch { c = {}; }
    try { about = JSON.parse(String(card?.data_a ?? "{}")); } catch { about = {}; }
    try { misc = JSON.parse(String(card?.data_m ?? "{}")); } catch { misc = {}; }
    const adult = misc.adult === true || misc.adult === 1;
    const display = `${c.first ?? ""} ${c.last ?? ""}`.trim() || String(ch?.name ?? name);
    const title = String(c.title ?? "");
    const pic = ch?.picture && !ch.picture_hidden ? `${base}/img/${ch.picture}` : String(ch?.portrait ?? "");
    const on = isOn(ch?.seen);
    const ic = ch?.ic === 1 && on;
    const facts = [["Race", c.race], ["Job", c.job], ["Age", c.age], ["Pronouns", c.pronouns], ["Height", c.height], ["Residence", c.residence]]
      .filter(([, v]) => String(v ?? "").trim() !== "");
    const blurb = adult ? "This profile is marked 18+. Open it in game with Commsphere." : aboutText(about).replace(/\{[^}]*\}/g, "").slice(0, 900);
    const desc = ch ? `${title ? title + " \u00B7 " : ""}${ic ? "In Character" : on ? "Out of Character" : "Offline"}${ch.currently ? " \u00B7 " + String(ch.currently).slice(0, 120) : ""}` : "Not on the Commsphere RP Network.";
    const color = typeof c.nameColor === "string" && /^#?[0-9a-fA-F]{6}$/.test(c.nameColor) ? "#" + String(c.nameColor).replace("#", "") : "#ffc23a";
    const auras = ch ? liveAuras(ch.auras) : [];
    // the picture's frame and background, as near as a web page needs
    const frames: Record<string, string> = { none: "0", gold: "4px ridge #e0ab48", blitz: "3px solid #8cebff", sphere: "4px solid #4cd1f2", crystal: "4px solid #adccff", orbs: "5px ridge #6b788f",
      window: "4px solid #f2f5ff", filigree: "5px double #e6ad47", airship: "5px ridge #b87040", glyph: "5px double #9e73ff" };
    const backs: Record<string, string> = { water: "linear-gradient(#1a9fd0,#0a3da0)", pool: "radial-gradient(#5fc8f5,#0d4fae 60%,#050f2c)", motes: "linear-gradient(#0d0a2b,#522968)", sunset: "linear-gradient(#291f61,#f57a57 60%,#4a2050)",
      city: "linear-gradient(#050821,#294d94)", crystal: "linear-gradient(#0a0a2e,#4a66c8)", aether: "linear-gradient(#001a29,#0f8a78)", stars: "linear-gradient(#040517,#21144d)", snow: "linear-gradient(#08172f,#9ecce6)",
      ember: "linear-gradient(#12050a,#bf380f)", menu: "linear-gradient(#3b54cc,#080d40)", parchment: "linear-gradient(#e6cf9e,#bd9966)" };
    const own = (o: Record<string, string>, k: unknown) => (typeof k === "string" && Object.hasOwn(o, k) ? o[k] : "");
    const picBorder = own(frames, c.picFrame) || "3px solid #d9e6ff";
    const picBack = c.picBack === "colour" && typeof c.picBackColor === "string" && /^#?[0-9a-fA-F]{6}$/.test(c.picBackColor) ? "#" + c.picBackColor.replace("#", "") : own(backs, c.picBack) || "transparent";
    const html = `<!DOCTYPE html><html lang="en"><head><meta charset="utf-8"><meta name="viewport" content="width=device-width,initial-scale=1">
<title>${esc(display)} \u00B7 Commsphere</title>
<meta property="og:title" content="${esc(display)}${ch ? ` (${esc(ch.name)} @ ${esc(ch.world)})` : ""}">
<meta property="og:description" content="${esc(desc)}">
${pic && !adult ? `<meta property="og:image" content="${esc(pic)}">` : ""}
<meta property="og:site_name" content="Commsphere RP Network"><meta name="theme-color" content="${esc(color)}">
<style>
body{margin:0;font-family:"Exo 2",system-ui,sans-serif;background:linear-gradient(160deg,#0a3d7a,#06244f 55%,#0b5d73);color:#fff;min-height:100vh}
.wrap{max-width:860px;margin:0 auto;padding:28px 18px}
.bar{background:linear-gradient(#3375eb,#143e9e);border:1.5px solid #9fe6ff;padding:14px 18px;display:flex;align-items:center;gap:14px}
.name{font-size:30px;font-weight:700;color:${esc(color)}}.sub{color:#9fe6ff;font-size:15px}
.badge{margin-left:auto;width:54px;height:54px;border-radius:50%;background:#050508;border:3px solid #8b93a5;display:flex;align-items:center;justify-content:center;font-weight:700;color:${ic ? "#80e07a" : "#b3b8c4"}}
.row{display:flex;gap:20px;margin-top:18px;flex-wrap:wrap}.pic{width:220px;max-width:100%;align-self:flex-start;border:${picBorder};background:${picBack}}
.facts{flex:1;min-width:240px}.f{display:flex;justify-content:space-between;background:rgba(80,50,200,.75);border:1px solid rgba(220,210,255,.5);padding:7px 12px;margin-bottom:8px}
.f b{color:#ffc23a;font-weight:600}.about{margin-top:20px;background:rgba(2,15,40,.65);border:1px solid rgba(143,230,255,.5);padding:16px 18px;line-height:1.6;white-space:pre-wrap}
.aura{display:inline-block;border:1px solid #5fe0c8;color:#5fe0c8;padding:2px 10px;margin:8px 6px 0 0;font-size:14px}
.foot{margin-top:24px;color:#a9d8ee;font-size:13px}a{color:#8fe6ff}
</style></head><body><div class="wrap">
${ch ? `<div class="bar"><div><div class="name">${esc(display)}</div><div class="sub">${title ? esc(title) + " \u00B7 " : ""}${esc(ch.name)} @ ${esc(ch.world)}</div></div><div class="badge"${on ? "" : ' style="font-size:12px"'}>${ic ? "IC" : on ? "OOC" : "Offline"}</div></div>
${ch.currently ? `<p class="sub" style="margin:10px 2px">Currently: <span style="color:#fff">${esc(ch.currently)}</span></p>` : ""}
${auras.map((a) => `<span class="aura">${esc(a.name)}</span>`).join("")}
<div class="row">${pic && !adult ? `<img class="pic" src="${esc(pic)}" alt="">` : ""}<div class="facts">${facts.map(([k, v]) => `<div class="f"><b>${esc(k)}</b><span>${esc(v)}</span></div>`).join("")}</div></div>
${blurb.trim() ? `<div class="about">${esc(blurb)}</div>` : ""}` : `<div class="bar"><div><div class="name">${esc(name)}</div><div class="sub">Not on the Commsphere RP Network.</div></div></div>`}
<div class="foot">Commsphere RP Network \u00B7 a roleplay profile plugin for FINAL FANTASY XIV, made by SYN.exe</div>
</div></body></html>`;
    return new Response(html, { status: ch ? 200 : 404, headers: { "content-type": "text/html; charset=utf-8", "cache-control": "public, max-age=300" } });
  }

  return null;
}
