/**
 * Things that outlast the moment: scene memories (a page in everyone's Journal once a scene ends), memory
 * spheres (a moment left at a spot in the world for others to find), bonds between characters, Blitzball
 * matches between teams, and "Tonight" (what's going on across the data centre, for the Home page).
 */
import { ONLINE_MS,
  Env, HttpError, json, now, randomToken, nameKey, body, str, auth, limit, HOUR, ownCharacter, throttle,
} from "./core";
import { dcOfWorld } from "./pf";

type Obj = Record<string, unknown>;
const obj = (v: unknown): Obj => (v && typeof v === "object" && !Array.isArray(v) ? (v as Obj) : {});
const int = (v: unknown, lo: number, hi: number, d = lo) => {
  const n = Math.floor(Number(v));
  return Number.isFinite(n) ? Math.max(lo, Math.min(hi, n)) : d;
};
const txt = (v: unknown, max: number) => (typeof v === "string" ? v.slice(0, max) : "");
const flag = (v: unknown) => v === true || v === 1;
const parse = <T>(v: unknown, d: T): T => { try { return JSON.parse(String(v)) as T; } catch { return d; } };
const newId = (p: string) => p + randomToken(9).replace(/[-_]/g, "x");

const DAY = 24 * HOUR;
export const SCENE_IDLE_MS = 4 * HOUR;       // a scene nobody's touched in 4 hours is over
export const SCENE_MAX_MS = 12 * HOUR;       // and none stays open by itself longer than this
const REACH = 15;                            // yalms
const MAX_SPHERES = 50;                      // per character
const MAX_LINES = 24;
const MAX_REPLIES = 150;
const MAX_BONDS = 100;

/** The first name / last name a character goes by, with their own name as the fallback. */
const DISPLAY = `trim(coalesce(json_extract(cd.data_c, '$.first'), '') || ' ' || coalesce(json_extract(cd.data_c, '$.last'), ''))`;
const CARD = "LEFT JOIN cards cd ON cd.id = ch.active_card AND cd.hidden = 0";
const shown = (r: Obj) => String(r.display ?? "").trim() || r.name;

// ---------- scene memories ----------

type Highlight = { name: unknown; label: unknown; spec: unknown; total: number; nat: number };

/** Close a scene for good and, if two or more characters were in it, write the page they all keep. */
export async function closeScene(env: Env, s: Obj): Promise<string | null> {
  const done = await env.DB.prepare("UPDATE scenes SET open = 0 WHERE id = ? AND open = 1").bind(s.id).run();
  await env.DB.prepare("DELETE FROM scene_members WHERE scene_id = ?").bind(s.id).run();
  if (!done.meta.changes) return null;   // someone else closed it a moment ago
  const people = await env.DB.prepare("SELECT character_id FROM scene_people WHERE scene_id = ?").bind(s.id).all<Obj>();
  if (people.results.length < 2) return null;
  const rolls = await env.DB.prepare(
    `SELECT r.*, ch.name FROM scene_rolls r JOIN characters ch ON ch.id = r.character_id WHERE r.scene_id = ? ORDER BY r.id LIMIT 500`).bind(s.id).all<Obj>();
  const all: Highlight[] = rolls.results.map((r) => {
    const dice = parse<number[]>(r.rolls, []);
    const oneD20 = /^1?d20([+-]\d+)*$/i.test(String(r.spec)) && dice.length === 1;
    return { name: r.name, label: r.label, spec: r.spec, total: Number(r.total), nat: oneD20 && dice[0] === 20 ? 20 : oneD20 && dice[0] === 1 ? 1 : 0 };
  });
  const best = [
    ...all.filter((r) => r.nat === 20).slice(0, 3),
    ...all.filter((r) => r.nat === 1).slice(0, 2),
    ...all.filter((r) => r.nat === 0).sort((a, b) => b.total - a.total),
  ].slice(0, 6);
  const id = newId("MM-");
  const t = now();
  await env.DB.batch([
    env.DB.prepare("INSERT INTO memories (id, scene_id, kind, title, world, zone, ward, data, started, ended) VALUES (?,?,?,?,?,?,?,?,?,?)")
      .bind(id, s.id, "scene", s.title, s.world, s.zone, s.ward, JSON.stringify({ rolls: all.length, best }), s.created, Math.max(Number(s.created), Math.min(t, Number(s.updated)))),
    ...people.results.map((p) => env.DB.prepare("INSERT OR IGNORE INTO memory_people (memory_id, character_id) VALUES (?,?)").bind(id, p.character_id)),
  ]);
  return id;
}

/** Scenes everyone wandered off from: close them so their memory gets written. Runs every couple of minutes. */
export async function closeIdleScenes(env: Env) {
  const t = now();
  const r = await env.DB.prepare("SELECT * FROM scenes WHERE open = 1 AND (updated < ? OR created < ?) LIMIT 20").bind(t - SCENE_IDLE_MS, t - SCENE_MAX_MS).all<Obj>();
  for (const s of r.results) await closeScene(env, s);
}

async function memoriesOut(env: Env, account: string, cid: number, rows: Obj[]) {
  if (rows.length === 0) return [];
  // everyone in all of them at once, in groups (the database takes 100 values at a time)
  const people: Obj[] = [];
  for (let i = 0; i < rows.length; i += 80) {
    const ids = rows.slice(i, i + 80).map((m) => m.id);
    const r = await env.DB.prepare(
      `SELECT mp.memory_id, ch.id, ch.name, ch.world, ch.account_id, ${DISPLAY} AS display, json_extract(cd.data_c, '$.nameColor') AS color
       FROM memory_people mp JOIN characters ch ON ch.id = mp.character_id ${CARD}
       WHERE mp.memory_id IN (${ids.map(() => "?").join(",")}) ORDER BY ch.name`).bind(...ids).all<Obj>();
    people.push(...r.results);
  }
  const thanks = await env.DB.prepare("SELECT to_char, created FROM kudos WHERE from_char = ? ORDER BY created DESC LIMIT 500").bind(cid).all<Obj>();
  return rows.map((m) => ({
    id: m.id, kind: m.kind, title: m.title, world: m.world, zone: m.zone, ward: m.ward, started: m.started, ended: m.ended, note: m.note ?? "",
    data: parse<Obj>(m.data, {}),
    people: people.filter((p) => p.memory_id === m.id).map((p) => ({
      name: p.name, world: p.world, display: shown(p), color: p.color ?? "", mine: p.account_id === account,
      thanked: thanks.results.some((k) => k.to_char === p.id && Number(k.created) >= Number(m.started)),
    })),
  }));
}

// ---------- spheres ----------

type Where = { world: string; territory: number; ward: number; x: number; y: number; z: number };
function where(b: Obj): Where {
  const n = (v: unknown) => { const x = Number(v); if (!Number.isFinite(x)) throw new HttpError(400, "Where are you?"); return Math.round(x * 100) / 100; };
  return { world: String(b.world ?? "").trim().slice(0, 20), territory: int(b.territory, 0, 100000), ward: int(b.ward, 0, 60), x: n(b.x), y: n(b.y), z: n(b.z) };
}
function near(s: Obj, w: Where) {
  if (String(s.world).toLowerCase() !== w.world.toLowerCase() || Number(s.territory) !== w.territory || Number(s.ward) !== w.ward) return false;
  return Math.hypot(Number(s.x) - w.x, Number(s.y) - w.y, Number(s.z) - w.z) <= REACH;
}

function sphereLines(v: unknown) {
  const list = (Array.isArray(v) ? v.slice(0, MAX_LINES) : []).map((raw) => {
    const l = obj(raw);
    return { speaker: txt(l.speaker, 40).trim(), text: txt(l.text, 400).trim(), icon: int(l.icon, 0, 999999, 0) };
  }).filter((l) => l.text !== "");
  if (list.length === 0) throw new HttpError(400, "A sphere needs at least one line.");
  return JSON.stringify(list);
}

async function sphereRules(env: Env, account: string, b: Obj) {
  const audience = ["anyone", "team", "bonds"].includes(String(b.audience)) ? String(b.audience) : "anyone";
  let team = "";
  if (audience === "team") {
    team = txt(b.teamId, 40);
    const ok = await env.DB.prepare(
      "SELECT 1 AS x FROM teams t WHERE t.id = ?1 AND (t.account_id = ?2 OR EXISTS (SELECT 1 FROM team_members m JOIN characters c ON c.id = m.character_id WHERE m.team_id = t.id AND c.account_id = ?2))")
      .bind(team, account).first();
    if (!ok) throw new HttpError(400, "Pick an FC or team you're in.");
  }
  let key = txt(b.keyItem, 40);
  if (key) {
    const it = await env.DB.prepare("SELECT id FROM items WHERE id = ? AND account_id = ?").bind(key, account).first();
    if (!it) key = "";
  }
  return { audience, team, key };
}

const SPHERE_SELECT = `SELECT s.*, ch.name, ch.world AS owner_world, ${DISPLAY} AS display, k.name AS key_name, tm.name AS team_name,
    (SELECT COUNT(*) FROM sphere_replies r WHERE r.sphere_id = s.id) AS replies
  FROM spheres s JOIN characters ch ON ch.id = s.character_id JOIN accounts a ON a.id = s.account_id AND a.banned = 0 ${CARD}
  LEFT JOIN items k ON k.id = s.key_item LEFT JOIN teams tm ON tm.id = s.team_id`;

// who a sphere is for: everyone, people in the same FC or team, or people its maker has a bond with
const MAY_SEE = `(s.account_id = ?1 OR s.audience = 'anyone'
  OR (s.audience = 'team' AND EXISTS (SELECT 1 FROM team_members m JOIN characters c ON c.id = m.character_id WHERE m.team_id = s.team_id AND c.account_id = ?1))
  OR (s.audience = 'bonds' AND EXISTS (SELECT 1 FROM bonds b JOIN characters c ON c.id IN (b.from_char, b.to_char) AND c.account_id = ?1
        WHERE b.status = 'accepted' AND s.character_id IN (b.from_char, b.to_char))))`;

function sphereOut(s: Obj, account: string) {
  const mine = s.account_id === account;
  return {
    id: s.id, title: s.title, world: s.world, territory: s.territory, map: s.map, zone: s.zone, ward: s.ward, plot: s.plot, x: s.x, y: s.y, z: s.z,
    owner: s.name, ownerWorld: s.owner_world, display: shown(s), mine, mature: s.mature === 1, hiddenScan: s.hidden_scan === 1,
    audience: s.audience, teamId: mine ? s.team_id : "", teamName: s.team_name ?? "", keyItem: mine ? s.key_item : "", keyName: s.key_item ? s.key_name ?? "an item" : "",
    replies: Number(s.replies ?? 0), plays: mine ? s.plays : 0, created: s.created,
    lines: mine ? parse<Obj[]>(s.lines, []) : [],
  };
}

// ---------- bonds ----------

/** The bonds a character shows on their profile. */
export async function bondsFor(env: Env, cid: unknown) {
  const r = await env.DB.prepare(
    `SELECT CASE WHEN b.from_char = ?1 THEN b.from_label ELSE b.to_label END AS label, ch.name, ch.world, ${DISPLAY} AS display,
            json_extract(cd.data_c, '$.nameColor') AS color
     FROM bonds b JOIN characters ch ON ch.id = CASE WHEN b.from_char = ?1 THEN b.to_char ELSE b.from_char END
     JOIN accounts a ON a.id = ch.account_id AND a.banned = 0 ${CARD}
     WHERE b.status = 'accepted' AND ((b.from_char = ?1 AND b.from_shown = 1) OR (b.to_char = ?1 AND b.to_shown = 1)) ORDER BY b.updated LIMIT 24`).bind(cid).all<Obj>();
  return r.results.map((b) => ({ name: b.name, world: b.world, display: shown(b), label: b.label, color: b.color ?? "" }));
}

const touch = (env: Env, ...ids: unknown[]) =>
  env.DB.prepare(`UPDATE characters SET v_status = v_status + 1 WHERE id IN (${ids.map(() => "?").join(",")})`).bind(...ids);

/** How many things are waiting for an answer: bond requests to this character. */
export async function bondsWaiting(env: Env, cid: unknown): Promise<number> {
  const n = await env.DB.prepare("SELECT COUNT(*) AS n FROM bonds WHERE to_char = ? AND status = 'open'").bind(cid).first<{ n: number }>();
  return n?.n ?? 0;
}

// ---------- matches ----------

const MATCH_SELECT = `SELECT mt.*, h.name AS home_name, h.color1 AS home_color, h.icon AS home_icon, h.world AS home_world, h.account_id AS home_account,
    w.name AS away_team_name, w.color1 AS away_color, w.icon AS away_icon, w.account_id AS away_account
  FROM matches mt JOIN teams h ON h.id = mt.home_team AND h.hidden = 0 LEFT JOIN teams w ON w.id = mt.away_team AND w.hidden = 0`;

/** Who may run a team's matches: the page's owner, or a captain on its roster. */
async function runsTeam(env: Env, account: string, team: unknown): Promise<boolean> {
  if (!team) return false;
  const r = await env.DB.prepare(
    `SELECT 1 AS x FROM teams t WHERE t.id = ?1 AND (t.account_id = ?2 OR EXISTS
       (SELECT 1 FROM team_members m JOIN characters c ON c.id = m.character_id WHERE m.team_id = t.id AND m.role = 'captain' AND c.account_id = ?2))`)
    .bind(team, account).first();
  return !!r;
}

function matchOut(r: Obj, side = "") {
  return {
    id: r.id, homeTeam: r.home_team, home: r.home_name, homeColor: r.home_color, homeIcon: r.home_icon, awayTeam: r.away_team ?? "", away: r.away_team_name ?? r.away_name,
    awayColor: r.away_color ?? "#8a94a8", awayIcon: r.away_icon ?? 0, stage: r.stage, place: r.place, world: r.home_world, starts: r.starts,
    status: r.status, homeScore: r.home_score, awayScore: r.away_score, note: r.note, side,
    // a final score waits for the other team's yes when both have a page here
    waitingOn: r.status === "asked" ? "away" : r.status === "final" ? (r.final_by === "home" ? "away" : "home") : "",
    updated: r.updated,
  };
}

/** Both sides agree: the result counts, and everyone on the rosters gets a page in their Journal. */
async function finishMatch(env: Env, r: Obj) {
  const done = await env.DB.prepare("UPDATE matches SET status = 'done', updated = ? WHERE id = ? AND status <> 'done'").bind(now(), r.id).run();
  if (!done.meta.changes) return;
  const h = Number(r.home_score), a = Number(r.away_score);
  const col = (x: number, y: number) => (x > y ? "wins" : x < y ? "losses" : "draws");
  const id = newId("MM-");
  const away = String(r.away_team_name ?? r.away_name);
  const people = await env.DB.prepare("SELECT DISTINCT character_id FROM team_members WHERE team_id IN (?, ?) LIMIT 60").bind(r.home_team, r.away_team ?? "").all<Obj>();
  await env.DB.batch([
    env.DB.prepare(`UPDATE teams SET ${col(h, a)} = ${col(h, a)} + 1, updated = ? WHERE id = ?`).bind(now(), r.home_team),
    ...(r.away_team ? [env.DB.prepare(`UPDATE teams SET ${col(a, h)} = ${col(a, h)} + 1, updated = ? WHERE id = ?`).bind(now(), r.away_team)] : []),
    env.DB.prepare("INSERT INTO memories (id, scene_id, kind, title, world, zone, ward, data, started, ended) VALUES (?,?,?,?,?,?,0,?,?,?)")
      .bind(id, String(r.id), "match", `${r.home_name} vs ${away}`.slice(0, 90), r.home_world, r.place,
        JSON.stringify({ home: r.home_name, away, homeScore: h, awayScore: a, stage: r.stage, note: r.note }), r.starts, Math.max(Number(r.starts), now())),
    ...people.results.map((p) => env.DB.prepare("INSERT OR IGNORE INTO memory_people (memory_id, character_id) VALUES (?,?)").bind(id, p.character_id)),
  ]);
}

// ---------- when a character or account goes ----------

export function forgetCharacters(env: Env, sql: string, arg: unknown) {
  const q = (t: string) => env.DB.prepare(t.replace(/\$C/g, sql)).bind(arg);
  return [
    q("DELETE FROM sphere_replies WHERE character_id IN ($C)"),
    q("DELETE FROM sphere_replies WHERE sphere_id IN (SELECT id FROM spheres WHERE character_id IN ($C))"),
    q("DELETE FROM spheres WHERE character_id IN ($C)"),
    q("DELETE FROM bonds WHERE from_char IN ($C)"),
    q("DELETE FROM bonds WHERE to_char IN ($C)"),
    q("DELETE FROM memory_people WHERE character_id IN ($C)"),
    q("DELETE FROM scene_people WHERE character_id IN ($C)"),
    q("DELETE FROM claims WHERE character_id IN ($C)"),
    q("DELETE FROM battle_prefs WHERE character_id IN ($C)"),
    q("DELETE FROM typing WHERE character_id IN ($C)"),
    q("DELETE FROM parked WHERE character_id IN ($C)"),
    q("DELETE FROM grants WHERE to_char IN ($C)"),
    q("DELETE FROM boons WHERE character_id IN ($C)"),
    q("DELETE FROM battle_aid WHERE to_char IN ($C)"),
    q("DELETE FROM battle_aid WHERE from_char IN ($C)"),
    q("DELETE FROM battle_people WHERE character_id IN ($C)"),
    q("DELETE FROM quest_people WHERE kind = 'char' AND ref IN (SELECT CAST(id AS TEXT) FROM characters WHERE id IN ($C))"),
    q("DELETE FROM quest_runs WHERE character_id IN ($C)"),
    q("DELETE FROM quest_notes WHERE character_id IN ($C)"),
    // a quest stays with whoever has it, but nobody new finds one whose maker has gone
    q("UPDATE quests SET who = 'me' WHERE item_id IN (SELECT id FROM items WHERE character_id IN ($C))"),
  ];
}

// ---------- routes ----------

export async function storyRoutes(req: Request, env: Env, m: string, path: string, url: URL): Promise<Response | null> {
  const account = await auth(req, env);
  const cidQ = () => int(url.searchParams.get("characterId"), 0, 1e12);

  // ===== memories =====
  if (m === "GET" && path === "/memories") {
    const c = await ownCharacter(env, account, cidQ());
    const r = await env.DB.prepare(
      `SELECT mm.*, mp.note FROM memory_people mp JOIN memories mm ON mm.id = mp.memory_id
       WHERE mp.character_id = ? AND mp.removed = 0 ORDER BY mm.ended DESC LIMIT 200`).bind(c.id).all<Obj>();
    return json({ results: await memoriesOut(env, account, Number(c.id), r.results) });
  }
  const mm = path.match(/^\/memories\/(MM-[A-Za-z0-9]{6,20})$/);
  if (mm && (m === "PUT" || m === "DELETE")) {
    const b = m === "PUT" ? await body<Obj>(req) : {};
    const c = await ownCharacter(env, account, m === "PUT" ? int(b.characterId, 0, 1e12) : cidQ());
    const r = m === "PUT"
      ? await env.DB.prepare("UPDATE memory_people SET note = ? WHERE memory_id = ? AND character_id = ?").bind(str(b.note, 3000, "note"), mm[1], c.id).run()
      : await env.DB.prepare("UPDATE memory_people SET removed = 1, note = '' WHERE memory_id = ? AND character_id = ?").bind(mm[1], c.id).run();
    if (!r.meta.changes) throw new HttpError(404, "That isn't in your Journal.");
    return json({ ok: true });
  }

  // ===== tonight =====
  if (m === "GET" && path === "/tonight") {
    throttle(`tonight:${account}`, 20, 60_000);
    const dc = dcOfWorld((url.searchParams.get("world") ?? "").trim());
    if (!dc) throw new HttpError(400, "Unknown world.");
    const t = now();
    const on = (w: unknown) => dcOfWorld(String(w ?? "")) === dc;
    const lf = await env.DB.prepare(
      `SELECT ch.id, ch.name, ch.world, ch.currently, ch.ic, ${DISPLAY} AS display, json_extract(cd.data_c, '$.nameColor') AS color, json_extract(cd.data_m, '$.adult') AS adult,
              r.world AS at_world, r.zone, r.ward
       FROM characters ch JOIN accounts a ON a.id = ch.account_id AND a.banned = 0 ${CARD} LEFT JOIN rpmap r ON r.character_id = ch.id AND r.updated > ?
       WHERE ch.lfrp = 1 AND ch.listed = 1 AND ch.seen > ? AND ch.account_id <> ? ORDER BY ch.seen DESC LIMIT 200`)
      .bind(t - 7 * 60_000, t - ONLINE_MS, account).all<Obj>();
    const sc = await env.DB.prepare(
      `SELECT s.id, s.title, s.world, s.zone, s.ward, s.created, ch.name AS owner, (SELECT COUNT(*) FROM scene_members m WHERE m.scene_id = s.id) AS n
       FROM scenes s JOIN characters ch ON ch.id = s.character_id JOIN accounts a ON a.id = s.account_id AND a.banned = 0
       WHERE s.open = 1 AND s.listed = 1 AND s.updated > ? ORDER BY s.updated DESC LIMIT 100`).bind(t - SCENE_IDLE_MS).all<Obj>();
    const ev = await env.DB.prepare(
      `SELECT p.id, p.title, p.world, p.location, p.starts, p.mature, ch.name AS host FROM posts p JOIN characters ch ON ch.id = p.character_id JOIN accounts a ON a.id = p.account_id AND a.banned = 0
       WHERE p.kind = 'event' AND p.hidden = 0 AND p.expires > ? AND p.starts BETWEEN ? AND ? ORDER BY p.starts LIMIT 100`).bind(t, t - 2 * HOUR, t + 36 * HOUR).all<Obj>();
    const mt = await env.DB.prepare(
      `${MATCH_SELECT} WHERE (mt.status = 'live' AND mt.updated > ?) OR (mt.status = 'planned' AND mt.starts BETWEEN ? AND ?) ORDER BY mt.starts LIMIT 100`)
      .bind(t - 6 * HOUR, t - 2 * HOUR, t + 3 * DAY).all<Obj>();
    return json({
      dc,
      lfrp: lf.results.filter((r) => on(r.at_world ?? r.world)).slice(0, 12).map((r) => ({
        name: r.name, world: r.world, display: shown(r), color: r.color ?? "", currently: String(r.currently ?? "").slice(0, 120), ic: r.ic === 1,
        adult: r.adult === 1, zone: r.zone ?? "", ward: r.ward ?? 0, at: r.at_world ?? "",
      })),
      scenes: sc.results.filter((s) => on(s.world)).slice(0, 8).map((s) => ({ id: s.id, title: s.title, world: s.world, zone: s.zone, ward: s.ward, owner: s.owner, count: s.n, created: s.created })),
      events: ev.results.filter((e) => on(e.world)).slice(0, 8).map((e) => ({ id: e.id, title: e.title, world: e.world, location: e.location, starts: e.starts, host: e.host, mature: e.mature === 1 })),
      matches: mt.results.filter((x) => on(x.home_world)).slice(0, 6).map((x) => matchOut(x)),
    });
  }

  // ===== memory spheres =====
  if (path === "/spheres" && m === "POST") {
    await limit(env, `sphere:${account}`, 20, HOUR);
    const b = await body<Obj>(req);
    const c = await ownCharacter(env, account, int(b.characterId, 0, 1e12));
    const n = await env.DB.prepare("SELECT COUNT(*) AS n FROM spheres WHERE character_id = ?").bind(c.id).first<{ n: number }>();
    if ((n?.n ?? 0) >= MAX_SPHERES) throw new HttpError(400, `You can leave ${MAX_SPHERES} spheres. Take one back first.`);
    const w = where(b);
    const dc = dcOfWorld(w.world);
    if (!dc) throw new HttpError(400, "Unknown world.");
    const lines = sphereLines(b.lines);
    const ru = await sphereRules(env, account, b);
    const id = newId("SP-");
    const t = now();
    await env.DB.prepare(
      `INSERT INTO spheres (id, account_id, character_id, title, lines, world, territory, map, zone, ward, plot, x, y, z, audience, team_id, key_item, hidden_scan, mature, created, updated)
       VALUES (?,?,?,?,?,?,?,?,?,?,?,?,?,?,?,?,?,?,?,?,?)`)
      .bind(id, account, c.id, str(b.title, 60, "title").trim() || "A memory", lines, w.world, w.territory, int(b.map, 0, 100000), txt(b.zone, 60) || "Somewhere", w.ward, int(b.plot, 0, 99),
        w.x, w.y, w.z, ru.audience, ru.team, ru.key, flag(b.hiddenScan) ? 1 : 0, flag(b.mature) ? 1 : 0, t, t).run();
    return json({ ok: true, id });
  }
  if (path === "/spheres/mine" && m === "GET") {
    const r = await env.DB.prepare(`${SPHERE_SELECT} WHERE s.account_id = ? ORDER BY s.created DESC`).bind(account).all<Obj>();
    return json({ results: r.results.map((s) => sphereOut(s, account)) });
  }
  if (path === "/spheres" && m === "GET") {
    throttle(`spheres:${account}`, 60, 60_000);
    const world = (url.searchParams.get("world") ?? "").trim().slice(0, 20);
    const territory = int(url.searchParams.get("territory"), 0, 100000);
    if (!world || !territory) throw new HttpError(400, "Which zone?");
    const r = await env.DB.prepare(
      `${SPHERE_SELECT} WHERE ${MAY_SEE} AND lower(s.world) = lower(?2) AND s.territory = ?3 AND s.hidden = 0 AND (s.hidden_scan = 0 OR s.account_id = ?1) LIMIT 200`)
      .bind(account, world, territory).all<Obj>();
    return json({ results: r.results.map((s) => sphereOut(s, account)) });
  }
  // the ones within reach, hidden ones too: walking up to one finds it
  if (path === "/spheres/near" && m === "POST") {
    throttle(`spherenear:${account}`, 30, 60_000);
    const w = where(await body<Obj>(req));
    const r = await env.DB.prepare(
      `${SPHERE_SELECT} WHERE ${MAY_SEE} AND lower(s.world) = lower(?2) AND s.territory = ?3 AND s.ward = ?4 AND s.hidden = 0 AND abs(s.x - ?5) <= ?7 AND abs(s.z - ?6) <= ?7 LIMIT 50`)
      .bind(account, w.world, w.territory, w.ward, w.x, w.z, REACH).all<Obj>();
    return json({ results: r.results.filter((s) => near(s, w)).map((s) => sphereOut(s, account)) });
  }
  const sp = path.match(/^\/spheres\/(SP-[A-Za-z0-9]{6,20})(?:\/(play|reply|replies)(?:\/(\d+))?)?$/);
  if (sp) {
    const s = await env.DB.prepare(`${SPHERE_SELECT} WHERE ${MAY_SEE} AND s.id = ?2 AND s.hidden = 0`).bind(account, sp[1]).first<Obj>();
    if (!s) throw new HttpError(404, "That sphere is gone.");
    const mine = s.account_id === account;
    const what = sp[2] ?? "";
    if (m === "PUT" && !what) {
      if (!mine) throw new HttpError(403, "That isn't your sphere.");
      const b = await body<Obj>(req);
      const ru = await sphereRules(env, account, b);
      await env.DB.prepare("UPDATE spheres SET title = ?, lines = ?, audience = ?, team_id = ?, key_item = ?, hidden_scan = ?, mature = ?, updated = ? WHERE id = ?")
        .bind(str(b.title, 60, "title").trim() || String(s.title), sphereLines(b.lines), ru.audience, ru.team, ru.key, flag(b.hiddenScan) ? 1 : 0, flag(b.mature) ? 1 : 0, now(), s.id).run();
      return json({ ok: true });
    }
    if (m === "DELETE" && !what) {
      if (!mine) throw new HttpError(403, "That isn't your sphere.");
      await env.DB.batch([env.DB.prepare("DELETE FROM sphere_replies WHERE sphere_id = ?").bind(s.id), env.DB.prepare("DELETE FROM spheres WHERE id = ?").bind(s.id)]);
      return json({ ok: true });
    }
    if (m === "DELETE" && what === "replies" && sp[3]) {
      // its writer, or the sphere's maker
      const r = await env.DB.prepare("DELETE FROM sphere_replies WHERE id = ? AND sphere_id = ? AND (account_id = ? OR ? = 1)").bind(Number(sp[3]), s.id, account, mine ? 1 : 0).run();
      if (!r.meta.changes) throw new HttpError(404, "That reply isn't yours to remove.");
      return json({ ok: true });
    }
    if (m === "POST" && (what === "play" || what === "reply")) {
      const b = await body<Obj>(req);
      const c = await ownCharacter(env, account, int(b.characterId, 0, 1e12));
      if (!mine) {
        if (!near(s, where(b))) throw new HttpError(400, `Walk up to the sphere first (within ${REACH} yalms).`);
        if (s.key_item) {
          const has = await env.DB.prepare("SELECT 1 AS x FROM inventory WHERE character_id = ? AND item_id = ? LIMIT 1").bind(c.id, s.key_item).first();
          if (!has) throw new HttpError(403, `It won't play. You'd need ${s.key_name ?? "the right item"} in your bag.`);
        }
      }
      if (what === "reply") {
        await limit(env, `spherereply:${account}`, 100, HOUR);
        const text = str(b.text, 300, "reply").trim();
        if (text.length < 2) throw new HttpError(400, "Say a few words.");
        if (Number(s.replies) >= MAX_REPLIES) throw new HttpError(400, "This sphere has no room for more replies.");
        await env.DB.prepare("INSERT INTO sphere_replies (sphere_id, account_id, character_id, text, created) VALUES (?,?,?,?,?)").bind(s.id, account, c.id, text, now()).run();
      } else if (!mine) {
        await env.DB.prepare("UPDATE spheres SET plays = plays + 1 WHERE id = ?").bind(s.id).run();
      }
      const rs = await env.DB.prepare(
        `SELECT r.id, r.text, r.created, r.account_id, ch.name, ch.world, ${DISPLAY} AS display FROM sphere_replies r JOIN characters ch ON ch.id = r.character_id
         JOIN accounts a ON a.id = r.account_id AND a.banned = 0 ${CARD} WHERE r.sphere_id = ? ORDER BY r.created LIMIT ${MAX_REPLIES}`).bind(s.id).all<Obj>();
      return json({
        ...sphereOut(s, account), lines: parse<Obj[]>(s.lines, []), replies: rs.results.length,
        said: rs.results.map((r) => ({ id: r.id, text: r.text, created: r.created, name: r.name, world: r.world, display: shown(r), mine: r.account_id === account })),
      });
    }
  }

  // ===== bonds =====
  if (path === "/bonds" && m === "GET") {
    const c = await ownCharacter(env, account, cidQ());
    const r = await env.DB.prepare(
      `SELECT b.*, ch.name, ch.world, ${DISPLAY} AS display, json_extract(cd.data_c, '$.nameColor') AS color FROM bonds b
       JOIN characters ch ON ch.id = CASE WHEN b.from_char = ?1 THEN b.to_char ELSE b.from_char END JOIN accounts a ON a.id = ch.account_id AND a.banned = 0 ${CARD}
       WHERE (b.from_char = ?1 AND b.status IN ('open','accepted')) OR (b.to_char = ?1 AND b.status IN ('open','accepted')) ORDER BY b.updated DESC LIMIT 100`).bind(c.id).all<Obj>();
    return json({
      results: r.results.map((b) => {
        const mineIsFrom = b.from_char === c.id;
        return {
          id: b.id, name: b.name, world: b.world, display: shown(b), color: b.color ?? "", status: b.status, incoming: !mineIsFrom,
          label: mineIsFrom ? b.from_label : b.to_label, theirs: mineIsFrom ? b.to_label : b.from_label, shown: (mineIsFrom ? b.from_shown : b.to_shown) === 1, updated: b.updated,
        };
      }),
    });
  }
  if (path === "/bonds" && m === "POST") {
    await limit(env, `bond:${account}`, 60, DAY, "That's a lot of bonds for one day. Try again tomorrow.");
    const b = await body<Obj>(req);
    const c = await ownCharacter(env, account, int(b.characterId, 0, 1e12));
    const label = str(b.label, 40, "bond").trim();
    if (!label) throw new HttpError(400, "What are they to you?");
    const to = await env.DB.prepare("SELECT ch.id FROM characters ch JOIN accounts a ON a.id = ch.account_id AND a.banned = 0 WHERE ch.name_key = ?")
      .bind(nameKey(String(b.toName ?? ""), String(b.toWorld ?? ""))).first<Obj>();
    if (!to) throw new HttpError(404, "They aren't on Commsphere.");
    if (to.id === c.id) throw new HttpError(400, "That's you.");
    const n = await env.DB.prepare("SELECT COUNT(*) AS n FROM bonds WHERE status IN ('open','accepted') AND (from_char = ?1 OR to_char = ?1)").bind(c.id).first<{ n: number }>();
    if ((n?.n ?? 0) >= MAX_BONDS * 2) throw new HttpError(400, "You have too many bonds already.");
    const old = await env.DB.prepare("SELECT * FROM bonds WHERE (from_char = ?1 AND to_char = ?2) OR (from_char = ?2 AND to_char = ?1)").bind(c.id, to.id).all<Obj>();
    const t = now();
    for (const o of old.results) {
      if (o.status === "accepted") throw new HttpError(400, "You already have a bond with them.");
      if (o.status === "open" && o.from_char === c.id) throw new HttpError(400, "You've asked already. It's up to them now.");
      if (o.status === "open") {   // they asked you first: this is a yes
        await env.DB.batch([env.DB.prepare("UPDATE bonds SET status = 'accepted', to_label = ?, updated = ? WHERE id = ?").bind(label, t, o.id), touch(env, c.id, to.id)]);
        return json({ ok: true, accepted: true });
      }
      if (o.status === "declined" && o.from_char === c.id && Number(o.updated) > t - 30 * DAY) throw new HttpError(400, "They said no. Give it some time.");
      await env.DB.prepare("DELETE FROM bonds WHERE id = ?").bind(o.id).run();
    }
    await env.DB.prepare("INSERT INTO bonds (from_char, to_char, from_label, created, updated) VALUES (?,?,?,?,?)").bind(c.id, to.id, label, t, t).run();
    return json({ ok: true, accepted: false });
  }
  const bd = path.match(/^\/bonds\/(\d+)$/);
  if (bd && (m === "PUT" || m === "DELETE")) {
    const b = m === "PUT" ? await body<Obj>(req) : {};
    const c = await ownCharacter(env, account, m === "PUT" ? int(b.characterId, 0, 1e12) : cidQ());
    const o = await env.DB.prepare("SELECT * FROM bonds WHERE id = ? AND (from_char = ? OR to_char = ?) AND status IN ('open','accepted')").bind(Number(bd[1]), c.id, c.id).first<Obj>();
    if (!o) throw new HttpError(404, "That bond is gone.");
    const from = o.from_char === c.id;
    if (m === "DELETE") {
      // turning a request down is remembered for a while, so they can't just ask again; anything else simply ends
      if (o.status === "open" && !from) await env.DB.prepare("UPDATE bonds SET status = 'declined', updated = ? WHERE id = ?").bind(now(), o.id).run();
      else await env.DB.prepare("DELETE FROM bonds WHERE id = ?").bind(o.id).run();
      await touch(env, o.from_char, o.to_char).run();
      return json({ ok: true });
    }
    const label = str(b.label, 40, "bond").trim() || String(from ? o.from_label : o.to_label);
    if (!label) throw new HttpError(400, "What are they to you?");
    if (o.status === "open" && !from && !flag(b.accept)) throw new HttpError(400, "Accept it first.");
    const show = b.shown === undefined ? Number(from ? o.from_shown : o.to_shown) : flag(b.shown) ? 1 : 0;
    const status = o.status === "open" && !from ? "accepted" : o.status;
    await env.DB.batch([
      env.DB.prepare(from ? "UPDATE bonds SET from_label = ?, from_shown = ?, status = ?, updated = ? WHERE id = ?" : "UPDATE bonds SET to_label = ?, to_shown = ?, status = ?, updated = ? WHERE id = ?")
        .bind(label, show, status, now(), o.id),
      touch(env, o.from_char, o.to_char),
    ]);
    return json({ ok: true });
  }

  // ===== Blitzball matches =====
  if (path === "/matches" && m === "GET") {
    const team = String(url.searchParams.get("team") ?? "").slice(0, 40);
    const runs = await runsTeam(env, account, team);
    // a match someone else proposed is only shown to the people who can answer it
    const r = await env.DB.prepare(
      `${MATCH_SELECT} WHERE (mt.home_team = ?1 OR mt.away_team = ?1) AND (mt.status <> 'asked' OR ?2 = 1)
       ORDER BY CASE mt.status WHEN 'live' THEN 0 WHEN 'final' THEN 1 WHEN 'asked' THEN 2 WHEN 'planned' THEN 3 ELSE 4 END,
                CASE WHEN mt.status = 'planned' THEN mt.starts ELSE -mt.starts END LIMIT 40`).bind(team, runs ? 1 : 0).all<Obj>();
    return json({ results: r.results.map((x) => matchOut(x, runs ? (x.home_team === team ? "home" : "away") : "")), runs });
  }
  if (path === "/matches" && m === "POST") {
    await limit(env, `match:${account}`, 30, DAY);
    const b = await body<Obj>(req);
    const home = String(b.teamId ?? "");
    const ht = await env.DB.prepare("SELECT id, kind FROM teams WHERE id = ? AND hidden = 0").bind(home).first<Obj>();
    if (!ht || ht.kind !== "blitzball") throw new HttpError(400, "Matches are for Blitzball teams.");
    if (!(await runsTeam(env, account, home))) throw new HttpError(403, "Only the team's owner or a captain can set up matches.");
    const starts = Math.floor(Number(b.starts));
    if (!Number.isFinite(starts) || starts < now() - 30 * DAY || starts > now() + 400 * DAY) throw new HttpError(400, "That start time doesn't look right.");
    let away: string | null = null, awayName = str(b.awayName, 40, "team name").trim(), status = "planned";
    if (b.awayTeamId) {
      const at = await env.DB.prepare("SELECT id, name, kind FROM teams WHERE id = ? AND hidden = 0").bind(String(b.awayTeamId)).first<Obj>();
      if (!at || at.kind !== "blitzball") throw new HttpError(400, "That isn't a Blitzball team.");
      if (at.id === home) throw new HttpError(400, "A team can't play itself.");
      away = String(at.id); awayName = String(at.name);
      if (!(await runsTeam(env, account, away))) status = "asked";
    }
    if (awayName.length < 2) throw new HttpError(400, "Who are they playing?");
    const id = newId("MT-");
    const t = now();
    await env.DB.prepare("INSERT INTO matches (id, home_team, away_team, away_name, stage, place, starts, status, created_by, created, updated) VALUES (?,?,?,?,?,?,?,?,?,?,?)")
      .bind(id, home, away, awayName, str(b.stage, 40, "stage").trim(), str(b.place, 80, "place").trim(), starts, status, account, t, t).run();
    return json({ ok: true, id });
  }
  const mx = path.match(/^\/matches\/(MT-[A-Za-z0-9]{6,20})$/);
  if (mx) {
    const r = await env.DB.prepare(`${MATCH_SELECT} WHERE mt.id = ?`).bind(mx[1]).first<Obj>();
    if (!r) throw new HttpError(404, "That match is gone.");
    const homeRuns = await runsTeam(env, account, r.home_team), awayRuns = await runsTeam(env, account, r.away_team);
    const side = homeRuns ? "home" : awayRuns ? "away" : "";
    if (m === "GET") {
      throttle(`match:${account}`, 40, 60_000);
      if (r.status === "asked" && !side) throw new HttpError(404, "That match is gone.");
      return json(matchOut(r, side));
    }
    if (!side) throw new HttpError(403, "Only the teams' owners and captains can do that.");
    if (m === "DELETE") {
      if (r.status === "done") throw new HttpError(400, "It's been played: the result stays.");
      await env.DB.prepare("DELETE FROM matches WHERE id = ?").bind(r.id).run();
      return json({ ok: true });
    }
    if (m === "PUT") {
      const b = await body<Obj>(req);
      const what = String(b.action ?? "");
      const set = async (sql: string, ...a: unknown[]) => { await env.DB.prepare(`UPDATE matches SET ${sql}, updated = ? WHERE id = ?`).bind(...a, now(), r.id).run(); };
      if (r.status === "done") throw new HttpError(400, "That match is over.");
      if (r.status === "asked" && what !== "accept" && what !== "edit") throw new HttpError(400, "The other team hasn't said yes yet.");
      if (what === "accept") {
        if (r.status !== "asked" || !awayRuns) throw new HttpError(400, "There's nothing to accept.");
        await set("status = 'planned'");
      } else if (what === "edit") {
        const starts = Math.floor(Number(b.starts));
        if (!Number.isFinite(starts) || starts < now() - 30 * DAY || starts > now() + 400 * DAY) throw new HttpError(400, "That start time doesn't look right.");
        await set("starts = ?, place = ?, stage = ?", starts, str(b.place, 80, "place").trim(), str(b.stage, 40, "stage").trim());
      } else if (what === "score") {
        // the first score starts the match; changing it later takes back an unconfirmed final
        await set("status = 'live', final_by = '', home_score = ?, away_score = ?", int(b.homeScore, 0, 999), int(b.awayScore, 0, 999));
      } else if (what === "final") {
        const next = { ...r, home_score: int(b.homeScore, 0, 999), away_score: int(b.awayScore, 0, 999), note: str(b.note, 400, "note").trim() } as Obj;
        await set("status = 'final', final_by = ?, home_score = ?, away_score = ?, note = ?", side, next.home_score, next.away_score, next.note);
        // nobody else to ask: the other side has no page here, or it's yours as well
        if (!r.away_team_name || (homeRuns && awayRuns)) await finishMatch(env, next);
      } else if (what === "confirm") {
        if (r.status !== "final") throw new HttpError(400, "There's no final score to confirm.");
        if (!(r.final_by === "home" ? awayRuns : homeRuns)) throw new HttpError(400, "The other team has to confirm it.");
        await finishMatch(env, r);
      } else throw new HttpError(400, "Do what?");
      const again = await env.DB.prepare(`${MATCH_SELECT} WHERE mt.id = ?`).bind(r.id).first<Obj>();
      return json(matchOut(again!, side));
    }
  }
  return null;
}
