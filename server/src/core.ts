/** Shared helpers for the Commsphere server. */
export interface Env {
  DB: D1Database;
  /** Set to "1" only in .dev.vars for local testing: skips the Lodestone fetch. */
  DEV_SKIP_LODESTONE?: string;
  /** Lodestone IDs of moderators, comma separated. Set with: npx wrangler secret put ADMINS */
  ADMINS?: string;
  /** Uploaded portraits (Cloudflare R2). Optional: without it, uploads are switched off. */
  IMAGES?: R2Bucket;
  /** The app's Client ID on xivauth.net (not a secret). Without it, linking with XIVAuth isn't offered. Set with: npx wrangler secret put XIVAUTH_ID */
  XIVAUTH_ID?: string;
  /** Only for local testing: somewhere else to ask than xivauth.net. */
  XIVAUTH_SITE?: string;
}


export const LODESTONE = "https://na.finalfantasyxiv.com/lodestone/character";
export const CODE_TTL_MS = 30 * 60 * 1000;
export const MAX_CARDS = 60;
export const MAX_PETS = 100;
export const PET_KINDS = ["chocobo", "minion", "mount"];
export const MAX_CHARACTERS = 80;
export const MAX_SECTION_BYTES = 48 * 1024;
export const MAX_BATCH = 48;

// ---------- helpers ----------

export class HttpError extends Error {
  constructor(public status: number, message: string) { super(message); }
}

export const json = (data: unknown, status = 200) =>
  new Response(JSON.stringify(data), {
    status,
    headers: {
      "content-type": "application/json; charset=utf-8",
      "access-control-allow-origin": "*",
      "access-control-allow-headers": "authorization, content-type",
      "access-control-allow-methods": "GET, POST, PUT, DELETE, OPTIONS",
    },
  });

export const now = () => Date.now();

export function randomToken(bytes = 32): string {
  const b = crypto.getRandomValues(new Uint8Array(bytes));
  return btoa(String.fromCharCode(...b)).replace(/\+/g, "-").replace(/\//g, "_").replace(/=+$/, "");
}

export function randomCode(): string {
  const alphabet = "ABCDEFGHJKLMNPQRSTUVWXYZ23456789";
  const b = crypto.getRandomValues(new Uint8Array(6));
  return "BLITZ-" + Array.from(b, (x) => alphabet[x % alphabet.length]).join("");
}

export async function sha256(text: string): Promise<string> {
  const d = await crypto.subtle.digest("SHA-256", new TextEncoder().encode(text));
  return [...new Uint8Array(d)].map((x) => x.toString(16).padStart(2, "0")).join("");
}

export const nameKey = (name: string, world: string) =>
  `${name.trim().toLowerCase()}@${world.trim().toLowerCase()}`;

export async function body<T>(req: Request): Promise<T> {
  try { return (await req.json()) as T; }
  catch { throw new HttpError(400, "Body must be JSON."); }
}

export function str(v: unknown, max: number, field: string): string {
  if (v === undefined || v === null) return "";
  if (typeof v !== "string") throw new HttpError(400, `${field} must be text.`);
  if (v.length > max) throw new HttpError(400, `${field} is too long (max ${max}).`);
  return v;
}

export function validName(name: string, world: string) {
  if (!/^[A-Za-z'\-]{2,15} [A-Za-z'\-]{2,15}$/.test(name)) throw new HttpError(400, "Character name looks wrong.");
  if (!/^[A-Za-z]{3,20}$/.test(world)) throw new HttpError(400, "World name looks wrong.");
}

export function section(v: unknown, field: string): string {
  const s = JSON.stringify(v ?? {});
  if (new TextEncoder().encode(s).length > MAX_SECTION_BYTES) throw new HttpError(400, `${field} is too large.`);
  return s;
}

// Simple per-isolate throttle for the Lodestone endpoints.
export const hits = new Map<string, number[]>();
export function throttle(key: string, limit: number, windowMs: number) {
  const t = now();
  const list = (hits.get(key) ?? []).filter((x) => t - x < windowMs);
  if (list.length >= limit) throw new HttpError(429, "Slow down a little and try again in a minute.");
  list.push(t);
  hits.set(key, list);
  // forget the ones nobody has touched for an hour, so a busy day doesn't fill the memory up
  if (hits.size > 5000 && Math.random() < 0.01) for (const [k, v] of hits) if (t - (v[v.length - 1] ?? 0) > HOUR) hits.delete(k);
}

export async function auth(req: Request, env: Env): Promise<string> {
  const h = req.headers.get("authorization") ?? "";
  const token = h.startsWith("Bearer ") ? h.slice(7) : "";
  if (!token) throw new HttpError(401, "Not signed in.");
  const row = await env.DB.prepare("SELECT t.account_id, a.banned FROM tokens t JOIN accounts a ON a.id = t.account_id WHERE t.hash = ?")
    .bind(await sha256(token)).first<{ account_id: string; banned: number }>();
  if (!row) throw new HttpError(401, "Sign-in expired. Link your character again.");
  if (row.banned) throw new HttpError(403, "This Commsphere account is suspended.");
  return row.account_id;
}

/** The ones who run the server, named in ADMINS. They pick the other moderators, and only the server's own settings can change them. */
export async function isOwner(env: Env, account: string): Promise<boolean> {
  const ids = (env.ADMINS ?? "").split(",").map((x) => x.trim()).filter((x) => /^\d+$/.test(x));
  if (ids.length === 0) return false;
  const r = await env.DB.prepare(`SELECT 1 AS ok FROM characters WHERE account_id = ? AND lodestone_id IN (${ids.map(() => "?").join(",")}) LIMIT 1`)
    .bind(account, ...ids).first<{ ok: number }>();
  return !!r;
}

/** Any moderator: whoever runs the server, or somebody they've picked. */
export async function isAdmin(env: Env, account: string): Promise<boolean> {
  return (await isOwner(env, account)) || !!(await env.DB.prepare("SELECT 1 AS ok FROM moderators WHERE account_id = ?").bind(account).first());
}

export async function requireAdmin(req: Request, env: Env): Promise<string> {
  const account = await auth(req, env);
  if (!(await isAdmin(env, account))) throw new HttpError(403, "Moderators only.");
  return account;
}

// Write limits kept in the database, so they hold across every copy of the server.
export async function limit(env: Env, key: string, max: number, windowMs: number, message = "That's a lot at once. Try again later.") {
  const t = now();
  const w = Math.floor(t / windowMs);
  const r = await env.DB.prepare("INSERT INTO limits (key, n, expires) VALUES (?, 1, ?) ON CONFLICT(key) DO UPDATE SET n = n + 1 RETURNING n")
    .bind(`${key}:${w}`, (w + 1) * windowMs).first<{ n: number }>();
  if (Math.random() < 0.02) await env.DB.prepare("DELETE FROM limits WHERE expires < ?").bind(t).run();
  if ((r?.n ?? 0) > max) throw new HttpError(429, message);
}

export const HOUR = 60 * 60 * 1000;
export const MAX_PICTURE = 1_000_000;
export const MAX_ICON = 200_000;

export function sniffImage(b: Uint8Array): { ext: string; mime: string } | null {
  if (b[0] === 0xff && b[1] === 0xd8 && b[2] === 0xff) return { ext: "jpg", mime: "image/jpeg" };
  if (b[0] === 0x89 && b[1] === 0x50 && b[2] === 0x4e && b[3] === 0x47) return { ext: "png", mime: "image/png" };
  if (b[0] === 0x52 && b[1] === 0x49 && b[2] === 0x46 && b[3] === 0x46 && b[8] === 0x57 && b[9] === 0x45 && b[10] === 0x42 && b[11] === 0x50)
    return { ext: "webp", mime: "image/webp" };
  return null;
}

/** Checked in this recently = playing right now. (The plugin checks in every 2 minutes and it's written down every 5.) */
export const ONLINE_MS = 9 * 60_000;
export const isOn = (seen: unknown) => Number(seen ?? 0) > now() - ONLINE_MS;
/** In Character only counts while they're actually playing. */
export const icNow = (r: Record<string, unknown>) => (r.ic === 1 && isOn(r.seen) ? 1 : 0);

export async function ownCharacter(env: Env, account: string, id: number) {
  const c = await env.DB.prepare("SELECT * FROM characters WHERE id = ? AND account_id = ?")
    .bind(id, account).first<Record<string, unknown>>();
  if (!c) throw new HttpError(404, "Character not found on your account.");
  return c;
}


export async function optionalAuth(req: Request, env: Env): Promise<string | null> {
  if (!req.headers.get("authorization")) return null;
  try { return await auth(req, env); } catch { return null; }
}

// ---------- auras: conditions on a character (Injured, Drunk, Soaked...) ----------
export const MAX_AURAS = 8;
export type Aura = { name: string; icon: number; color: string; until: number; note: string };

/** Keep an aura list tidy: known fields, sizes, at most 8, the expired ones gone. */
export function cleanAuras(v: unknown): Aura[] {
  const t = Date.now();
  const list = Array.isArray(v) ? v : [];
  const out: Aura[] = [];
  for (const raw of list.slice(0, 20)) {
    if (!raw || typeof raw !== "object") continue;
    const a = raw as Record<string, unknown>;
    const name = typeof a.name === "string" ? a.name.trim().slice(0, 32) : "";
    if (!name) continue;
    const until = Math.floor(Number(a.until) || 0);
    if (until && until < t) continue;
    out.push({
      name,
      icon: Math.max(0, Math.min(999999, Math.floor(Number(a.icon) || 0))),
      color: typeof a.color === "string" && /^[0-9a-fA-F]{6}$/.test(a.color) ? a.color : "",
      until: until && until > t + 30 * 24 * 3600 * 1000 ? 0 : until,
      note: typeof a.note === "string" ? a.note.slice(0, 160) : "",
    });
    if (out.length >= MAX_AURAS) break;
  }
  return out;
}

export function liveAuras(stored: unknown): Aura[] {
  try { return cleanAuras(JSON.parse(String(stored ?? "[]"))); } catch { return []; }
}

// ---------- columns added after a server was first set up ----------
// schema.sql makes new tables, but can't add columns to tables that already exist. Each server copy
// adds any that are missing the first time it starts (an "already there" error just means it's done).
const LATE_COLUMNS = [
  "ALTER TABLE characters ADD COLUMN role_asks TEXT NOT NULL DEFAULT 'bonds'",
  "ALTER TABLE battles ADD COLUMN posts INTEGER NOT NULL DEFAULT 1",
  "ALTER TABLE battle_prefs ADD COLUMN posts INTEGER NOT NULL DEFAULT 1",
  "ALTER TABLE characters ADD COLUMN battle_posts INTEGER NOT NULL DEFAULT -1",
  "ALTER TABLE characters ADD COLUMN lfrp INTEGER NOT NULL DEFAULT 0",
  "ALTER TABLE characters ADD COLUMN auras TEXT NOT NULL DEFAULT '[]'",
  "ALTER TABLE posts ADD COLUMN pin TEXT NOT NULL DEFAULT ''",
  "ALTER TABLE inventory ADD COLUMN shown INTEGER NOT NULL DEFAULT 0",
  "ALTER TABLE trades ADD COLUMN deliver_at INTEGER NOT NULL DEFAULT 0",
  "ALTER TABLE inventory ADD COLUMN slot TEXT NOT NULL DEFAULT ''",
  "ALTER TABLE characters ADD COLUMN open_bag INTEGER NOT NULL DEFAULT 0",
  "ALTER TABLE characters ADD COLUMN seen INTEGER NOT NULL DEFAULT 0",
  "ALTER TABLE scenes ADD COLUMN listed INTEGER NOT NULL DEFAULT 0",
  "ALTER TABLE teams ADD COLUMN focus TEXT NOT NULL DEFAULT ''",
  "ALTER TABLE teams ADD COLUMN focus2 TEXT NOT NULL DEFAULT ''",
  "ALTER TABLE teams ADD COLUMN focus_other TEXT NOT NULL DEFAULT ''",
  "ALTER TABLE scene_rolls ADD COLUMN posted INTEGER NOT NULL DEFAULT 0",
  // a group's own page: pictures, the crest from the Lodestone, and the rest of what it says about itself
  "ALTER TABLE teams ADD COLUMN logo TEXT NOT NULL DEFAULT ''",
  "ALTER TABLE teams ADD COLUMN banner TEXT NOT NULL DEFAULT ''",
  "ALTER TABLE teams ADD COLUMN crest TEXT NOT NULL DEFAULT '[]'",
  "ALTER TABLE teams ADD COLUMN crest_at INTEGER NOT NULL DEFAULT 0",
  "ALTER TABLE teams ADD COLUMN page TEXT NOT NULL DEFAULT '{}'",
  "ALTER TABLE team_members ADD COLUMN rank INTEGER NOT NULL DEFAULT 0",
  "ALTER TABLE team_members ADD COLUMN title TEXT NOT NULL DEFAULT ''",
  // things with a few uses in them, or a wait between uses
  "ALTER TABLE inventory ADD COLUMN spent INTEGER NOT NULL DEFAULT 0",
  "ALTER TABLE inventory ADD COLUMN used_at INTEGER NOT NULL DEFAULT 0",
  // battles people nearby can see
  "ALTER TABLE battles ADD COLUMN place TEXT NOT NULL DEFAULT ''",
  "ALTER TABLE battles ADD COLUMN open INTEGER NOT NULL DEFAULT 0",
  "ALTER TABLE battles ADD COLUMN npcs TEXT NOT NULL DEFAULT ''",
  "CREATE INDEX IF NOT EXISTS battles_place ON battles(place, status)",
  // how someone is between battles: HP and MP in thousandths, and whether anything ails them
  "ALTER TABLE battle_prefs ADD COLUMN vit TEXT NOT NULL DEFAULT ''",
  // one that found somebody as they travelled; who was asked to let someone in; and whether they came in after it had begun
  "ALTER TABLE battles ADD COLUMN wild INTEGER NOT NULL DEFAULT 0",
  "ALTER TABLE battle_people ADD COLUMN via INTEGER NOT NULL DEFAULT 0",
  "ALTER TABLE battle_people ADD COLUMN late INTEGER NOT NULL DEFAULT 0",
  // quest groups: when this stage began, who leads a party, and whose party the rest are in
  "ALTER TABLE crews ADD COLUMN begun INTEGER NOT NULL DEFAULT 0",
  "ALTER TABLE crew_people ADD COLUMN pl INTEGER NOT NULL DEFAULT 0",
  // and how often somebody's used a save point for all of them, and who did last
  "ALTER TABLE crews ADD COLUMN rested INTEGER NOT NULL DEFAULT 0",
  "ALTER TABLE crews ADD COLUMN saved INTEGER NOT NULL DEFAULT 0",
  "ALTER TABLE crews ADD COLUMN rest_by INTEGER NOT NULL DEFAULT 0",
  "ALTER TABLE crew_people ADD COLUMN team INTEGER NOT NULL DEFAULT 0",
  // so the directory and Tonight stay quick with a lot of people in them
  "CREATE INDEX IF NOT EXISTS characters_lfrp ON characters(seen) WHERE lfrp = 1",
  "CREATE INDEX IF NOT EXISTS characters_seen ON characters(listed, seen)",
  "CREATE INDEX IF NOT EXISTS characters_world ON characters(listed, lower(world), ic, updated)",
];
// Tables from 1.1.0, also in schema.sql: made here too, so updating a server is just "deploy".
const LATE_TABLES = [
  // players who've said they'll be an enemy in somebody's quest
  "CREATE TABLE IF NOT EXISTS roles ( id TEXT PRIMARY KEY, item_id TEXT NOT NULL, account_id TEXT NOT NULL, character_id INTEGER NOT NULL, player TEXT NOT NULL, title TEXT NOT NULL, note TEXT NOT NULL DEFAULT '', state TEXT NOT NULL, shown TEXT NOT NULL DEFAULT '', look TEXT NOT NULL DEFAULT '', moves TEXT NOT NULL DEFAULT '[]', lines TEXT NOT NULL DEFAULT '[]', scope TEXT NOT NULL DEFAULT '', mod_scope TEXT NOT NULL DEFAULT '', who_then TEXT NOT NULL DEFAULT 'me', adult INTEGER NOT NULL DEFAULT 0, live INTEGER NOT NULL DEFAULT 1, pack_key TEXT NOT NULL DEFAULT '', pack_bytes INTEGER NOT NULL DEFAULT 0, pack_stamp INTEGER NOT NULL DEFAULT 0, created INTEGER NOT NULL, updated INTEGER NOT NULL )",
  "CREATE INDEX IF NOT EXISTS roles_item ON roles(item_id)",
  "CREATE INDEX IF NOT EXISTS roles_char ON roles(character_id, state)",
  "CREATE TABLE IF NOT EXISTS parked ( character_id INTEGER PRIMARY KEY, id TEXT NOT NULL, world TEXT NOT NULL, territory INTEGER NOT NULL, ward INTEGER NOT NULL DEFAULT 0, instance INTEGER NOT NULL DEFAULT 0, mount INTEGER NOT NULL, gear TEXT NOT NULL DEFAULT '[]', size REAL NOT NULL DEFAULT 1, x REAL NOT NULL, y REAL NOT NULL, z REAL NOT NULL, yaw REAL NOT NULL, created INTEGER NOT NULL )",
  "CREATE INDEX IF NOT EXISTS parked_place ON parked(territory, world)",
  "CREATE TABLE IF NOT EXISTS crews ( id TEXT PRIMARY KEY, item_id TEXT NOT NULL, lead INTEGER NOT NULL, code TEXT NOT NULL, step INTEGER NOT NULL DEFAULT 0, turn INTEGER NOT NULL DEFAULT 1, spots TEXT NOT NULL DEFAULT '[]', talk INTEGER NOT NULL DEFAULT 0, done INTEGER NOT NULL DEFAULT 0, created INTEGER NOT NULL, updated INTEGER NOT NULL, begun INTEGER NOT NULL DEFAULT 0, rested INTEGER NOT NULL DEFAULT 0, saved INTEGER NOT NULL DEFAULT 0, rest_by INTEGER NOT NULL DEFAULT 0 )",
  "CREATE INDEX IF NOT EXISTS crews_code ON crews(code)",
  "CREATE INDEX IF NOT EXISTS crews_lead ON crews(lead)",
  "CREATE TABLE IF NOT EXISTS crew_people ( crew_id TEXT NOT NULL, character_id INTEGER NOT NULL, state TEXT NOT NULL, near TEXT NOT NULL DEFAULT '[]', joined INTEGER NOT NULL, seen INTEGER NOT NULL, pl INTEGER NOT NULL DEFAULT 0, team INTEGER NOT NULL DEFAULT 0, PRIMARY KEY (crew_id, character_id) )",
  "CREATE INDEX IF NOT EXISTS crew_people_char ON crew_people(character_id, state)",
  "CREATE TABLE IF NOT EXISTS grants ( id INTEGER PRIMARY KEY AUTOINCREMENT, to_char INTEGER NOT NULL, by_account TEXT NOT NULL, data TEXT NOT NULL, created INTEGER NOT NULL )",
  "CREATE INDEX IF NOT EXISTS grants_to ON grants(to_char, id)",
  "CREATE TABLE IF NOT EXISTS boons ( character_id INTEGER PRIMARY KEY, plus TEXT NOT NULL, by_account TEXT NOT NULL, updated INTEGER NOT NULL )",
  "CREATE TABLE IF NOT EXISTS typing ( character_id INTEGER PRIMARY KEY, kind TEXT NOT NULL, to_key TEXT NOT NULL DEFAULT '', until INTEGER NOT NULL )",
  "CREATE INDEX IF NOT EXISTS typing_until ON typing(until)",
  "CREATE TABLE IF NOT EXISTS moderators ( account_id TEXT PRIMARY KEY, character_id INTEGER NOT NULL, added_by TEXT NOT NULL, created INTEGER NOT NULL )",
  "CREATE TABLE IF NOT EXISTS team_asks ( team_id TEXT NOT NULL, character_id INTEGER NOT NULL, kind TEXT NOT NULL, message TEXT NOT NULL DEFAULT '', created INTEGER NOT NULL, PRIMARY KEY (team_id, character_id) )",
  "CREATE INDEX IF NOT EXISTS team_asks_char ON team_asks(character_id, kind)",
  "CREATE INDEX IF NOT EXISTS team_members_char ON team_members(character_id)",
  "CREATE TABLE IF NOT EXISTS scene_people ( scene_id TEXT NOT NULL, character_id INTEGER NOT NULL, PRIMARY KEY (scene_id, character_id) )",
  "CREATE TABLE IF NOT EXISTS memories ( id TEXT PRIMARY KEY, scene_id TEXT NOT NULL UNIQUE, kind TEXT NOT NULL, title TEXT NOT NULL, world TEXT NOT NULL, zone TEXT NOT NULL DEFAULT '', ward INTEGER NOT NULL DEFAULT 0, data TEXT NOT NULL, started INTEGER NOT NULL, ended INTEGER NOT NULL )",
  "CREATE TABLE IF NOT EXISTS memory_people ( memory_id TEXT NOT NULL, character_id INTEGER NOT NULL, note TEXT NOT NULL DEFAULT '', removed INTEGER NOT NULL DEFAULT 0, PRIMARY KEY (memory_id, character_id) )",
  "CREATE INDEX IF NOT EXISTS memory_people_char ON memory_people(character_id)",
  "CREATE TABLE IF NOT EXISTS spheres ( id TEXT PRIMARY KEY, account_id TEXT NOT NULL, character_id INTEGER NOT NULL, title TEXT NOT NULL, lines TEXT NOT NULL, world TEXT NOT NULL, territory INTEGER NOT NULL, map INTEGER NOT NULL DEFAULT 0, zone TEXT NOT NULL, ward INTEGER NOT NULL DEFAULT 0, plot INTEGER NOT NULL DEFAULT 0, x REAL NOT NULL, y REAL NOT NULL, z REAL NOT NULL, audience TEXT NOT NULL DEFAULT 'anyone', team_id TEXT NOT NULL DEFAULT '', key_item TEXT NOT NULL DEFAULT '', hidden_scan INTEGER NOT NULL DEFAULT 0, mature INTEGER NOT NULL DEFAULT 0, plays INTEGER NOT NULL DEFAULT 0, hidden INTEGER NOT NULL DEFAULT 0, created INTEGER NOT NULL, updated INTEGER NOT NULL )",
  "CREATE INDEX IF NOT EXISTS spheres_spot ON spheres(territory, world)",
  "CREATE INDEX IF NOT EXISTS spheres_owner ON spheres(account_id)",
  "CREATE TABLE IF NOT EXISTS sphere_replies ( id INTEGER PRIMARY KEY AUTOINCREMENT, sphere_id TEXT NOT NULL, account_id TEXT NOT NULL, character_id INTEGER NOT NULL, text TEXT NOT NULL, created INTEGER NOT NULL )",
  "CREATE INDEX IF NOT EXISTS sphere_replies_sphere ON sphere_replies(sphere_id, created)",
  "CREATE TABLE IF NOT EXISTS bonds ( id INTEGER PRIMARY KEY AUTOINCREMENT, from_char INTEGER NOT NULL, to_char INTEGER NOT NULL, from_label TEXT NOT NULL, to_label TEXT NOT NULL DEFAULT '', from_shown INTEGER NOT NULL DEFAULT 1, to_shown INTEGER NOT NULL DEFAULT 1, status TEXT NOT NULL DEFAULT 'open', created INTEGER NOT NULL, updated INTEGER NOT NULL )",
  "CREATE INDEX IF NOT EXISTS bonds_from ON bonds(from_char)",
  "CREATE INDEX IF NOT EXISTS bonds_to ON bonds(to_char)",
  "CREATE TABLE IF NOT EXISTS matches ( id TEXT PRIMARY KEY, home_team TEXT NOT NULL, away_team TEXT, away_name TEXT NOT NULL DEFAULT '', stage TEXT NOT NULL DEFAULT '', place TEXT NOT NULL DEFAULT '', starts INTEGER NOT NULL, status TEXT NOT NULL DEFAULT 'planned', final_by TEXT NOT NULL DEFAULT '', home_score INTEGER NOT NULL DEFAULT 0, away_score INTEGER NOT NULL DEFAULT 0, note TEXT NOT NULL DEFAULT '', created_by TEXT NOT NULL, created INTEGER NOT NULL, updated INTEGER NOT NULL )",
  "CREATE INDEX IF NOT EXISTS matches_home ON matches(home_team, starts)",
  "CREATE INDEX IF NOT EXISTS matches_away ON matches(away_team, starts)",
  "CREATE INDEX IF NOT EXISTS matches_when ON matches(status, starts)",
  // who can play a quest, who has, and what they said about it
  "CREATE TABLE IF NOT EXISTS quests ( item_id TEXT PRIMARY KEY, account_id TEXT NOT NULL, who TEXT NOT NULL DEFAULT 'me', code TEXT NOT NULL DEFAULT '', named INTEGER NOT NULL DEFAULT 0, adult INTEGER NOT NULL DEFAULT 0, done INTEGER NOT NULL DEFAULT 0, notes INTEGER NOT NULL DEFAULT 1, copies INTEGER NOT NULL DEFAULT 0, kinds TEXT NOT NULL DEFAULT '[]', card TEXT NOT NULL DEFAULT '{}', minutes INTEGER NOT NULL DEFAULT 0, anon TEXT NOT NULL DEFAULT '', from_name TEXT NOT NULL DEFAULT '', shared_at INTEGER NOT NULL DEFAULT 0, updated INTEGER NOT NULL )",
  "CREATE INDEX IF NOT EXISTS quests_account ON quests(account_id)",
  "CREATE INDEX IF NOT EXISTS quests_who ON quests(who, shared_at)",
  "CREATE INDEX IF NOT EXISTS quests_code ON quests(code)",
  "CREATE TABLE IF NOT EXISTS quest_people ( item_id TEXT NOT NULL, kind TEXT NOT NULL, ref TEXT NOT NULL, name TEXT NOT NULL, world TEXT NOT NULL DEFAULT '', PRIMARY KEY (item_id, kind, ref) )",
  "CREATE INDEX IF NOT EXISTS quest_people_ref ON quest_people(kind, ref)",
  "CREATE TABLE IF NOT EXISTS quest_runs ( item_id TEXT NOT NULL, character_id INTEGER NOT NULL, started INTEGER NOT NULL, finished INTEGER NOT NULL DEFAULT 0, PRIMARY KEY (item_id, character_id) )",
  "CREATE TABLE IF NOT EXISTS quest_notes ( id INTEGER PRIMARY KEY AUTOINCREMENT, item_id TEXT NOT NULL, character_id INTEGER NOT NULL, text TEXT NOT NULL, created INTEGER NOT NULL, seen INTEGER NOT NULL DEFAULT 0 )",
  "CREATE INDEX IF NOT EXISTS quest_notes_item ON quest_notes(item_id)",
  "CREATE TABLE IF NOT EXISTS claims ( character_id INTEGER NOT NULL, item_id TEXT NOT NULL, rule TEXT NOT NULL, created INTEGER NOT NULL, PRIMARY KEY (character_id, item_id, rule) )",
  "CREATE TABLE IF NOT EXISTS battle_prefs ( character_id INTEGER PRIMARY KEY, on_ INTEGER NOT NULL DEFAULT 0, invites TEXT NOT NULL DEFAULT 'anyone', party TEXT NOT NULL DEFAULT '{}', updated INTEGER NOT NULL )",
  "CREATE TABLE IF NOT EXISTS battle_aid ( id INTEGER PRIMARY KEY AUTOINCREMENT, to_char INTEGER NOT NULL, from_char INTEGER NOT NULL, label TEXT NOT NULL, hp INTEGER NOT NULL, mp INTEGER NOT NULL, cure INTEGER NOT NULL, created INTEGER NOT NULL )",
  "CREATE INDEX IF NOT EXISTS battle_aid_to ON battle_aid(to_char)",
  "CREATE TABLE IF NOT EXISTS battle_blocks ( account_id TEXT NOT NULL, name_key TEXT NOT NULL, PRIMARY KEY (account_id, name_key) )",
  "CREATE TABLE IF NOT EXISTS battles ( id TEXT PRIMARY KEY, status TEXT NOT NULL, from_char INTEGER NOT NULL, to_char INTEGER NOT NULL, mine INTEGER NOT NULL, theirs INTEGER NOT NULL, created INTEGER NOT NULL, started INTEGER NOT NULL DEFAULT 0 )",
  "CREATE INDEX IF NOT EXISTS battles_created ON battles(created)",
  "CREATE TABLE IF NOT EXISTS battle_people ( battle_id TEXT NOT NULL, character_id INTEGER NOT NULL, side INTEGER NOT NULL, spot INTEGER NOT NULL, state TEXT NOT NULL, sheet TEXT NOT NULL DEFAULT '', seen INTEGER NOT NULL DEFAULT 0, PRIMARY KEY (battle_id, character_id) )",
  "CREATE INDEX IF NOT EXISTS battle_people_char ON battle_people(character_id, state)",
  "CREATE TABLE IF NOT EXISTS battle_moves ( battle_id TEXT NOT NULL, n INTEGER NOT NULL, character_id INTEGER NOT NULL, data TEXT NOT NULL, created INTEGER NOT NULL, PRIMARY KEY (battle_id, n) )",
];
let schemaReady: Promise<void> | null = null;
export function ensureColumns(env: Env): Promise<void> {
  return (schemaReady ??= addMissing(env));
}
// Everyone's RP name, lowercase, beside their character: searching the directory then never has to open whole profiles.
const SHOWN = "trim(lower(coalesce(json_extract(data_c, '$.first'), '') || ' ' || coalesce(json_extract(data_c, '$.last'), '')))";
const NAME_SEARCH = [
  `CREATE TRIGGER IF NOT EXISTS shown_card AFTER UPDATE OF data_c ON cards
   WHEN coalesce(json_extract(old.data_c, '$.first'), '') <> coalesce(json_extract(new.data_c, '$.first'), '') OR coalesce(json_extract(old.data_c, '$.last'), '') <> coalesce(json_extract(new.data_c, '$.last'), '')
   BEGIN UPDATE characters SET shown = coalesce((SELECT ${SHOWN} FROM cards WHERE id = new.id), '') WHERE account_id = new.account_id AND active_card = new.id; END`,
  `CREATE TRIGGER IF NOT EXISTS shown_character AFTER UPDATE OF active_card ON characters WHEN new.active_card IS NOT old.active_card
   BEGIN UPDATE characters SET shown = coalesce((SELECT ${SHOWN} FROM cards WHERE id = new.active_card), '') WHERE id = new.id; END`,
];

async function addMissing(env: Env) {
  try { await env.DB.batch(LATE_TABLES.map((sql) => env.DB.prepare(sql))); }
  catch (e) { console.error("tables", e); }
  for (const sql of LATE_COLUMNS) {
    try { await env.DB.prepare(sql).run(); }
    catch { /* already there, or the table doesn't exist yet (run schema.sql) */ }
  }
  // the first time only: when the column is there already this stops at the first line
  try {
    await env.DB.batch([
      env.DB.prepare("ALTER TABLE characters ADD COLUMN shown TEXT NOT NULL DEFAULT ''"),
      ...NAME_SEARCH.map((sql) => env.DB.prepare(sql)),
      env.DB.prepare(`UPDATE characters SET shown = coalesce((SELECT ${SHOWN} FROM cards WHERE cards.id = characters.active_card), '') WHERE active_card IS NOT NULL`),
    ]);
  } catch (e) { if (!/duplicate column/i.test(String(e))) console.error("names", e); }
}
