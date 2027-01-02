/**
 * Commsphere RP Network: API server (Cloudflare Worker + D1).
 *
 * Phase 1: accounts, Lodestone verification, Sphere Cards, broadcast status,
 * profile lookup by name@world, and cheap batch version checks.
 */

import { typing } from "./typing";
import { forgetParked, leftParked, parked, parkedAt } from "./parked";
import { grantRoutes, grantsFor } from "./grants";
import { isRp, tagListing, isSocial, dcOfWorld } from "./pf";
import { pullXivpf } from "./xivpf";
import { ONLINE_MS, icNow, isOn, CODE_TTL_MS, Env, HOUR, HttpError, LODESTONE, MAX_BATCH, MAX_CARDS, MAX_CHARACTERS, MAX_ICON, MAX_PETS, MAX_PICTURE, MAX_SECTION_BYTES, PET_KINDS, auth, body, hits, isAdmin, isOwner, json, limit, nameKey, now, optionalAuth, ownCharacter, randomCode, randomToken, requireAdmin, section, sha256, sniffImage, str, throttle, validName, cleanAuras, liveAuras, ensureColumns } from "./core";
import { extendedRoutes, expireTrades } from "./extended";
import { questRoutes } from "./quests";
import { dropRoles, forgetRoles, roleRoutes } from "./roles";
import { battleRoutes, forgetBattles } from "./battles";
import { crewRoutes, forgetCrews } from "./crews";
import { communityRoutes, scenesFor } from "./community";
import { storyRoutes, bondsFor, closeIdleScenes, forgetCharacters } from "./story";
// ---------- Lodestone ----------

async function lodestoneFetch(url: string): Promise<string> {
  const r = await fetch(url, { headers: { "user-agent": "CommsphereRP/1.0 (+profile verification)" } });
  if (!r.ok) throw new HttpError(502, `Lodestone answered ${r.status}. Try again shortly.`);
  return await r.text();
}

async function findLodestoneId(name: string, world: string): Promise<string> {
  const q = `${LODESTONE}/?q=${encodeURIComponent(name)}&worldname=${encodeURIComponent(world)}`;
  const html = await lodestoneFetch(q);
  // Each search result is a <div class="entry"> holding a link to /lodestone/character/<id>/ and the name.
  for (const chunk of html.split('class="entry"').slice(1)) {
    const id = /\/lodestone\/character\/(\d+)\//.exec(chunk)?.[1];
    const found = /entry__name">([^<]+)</.exec(chunk)?.[1];
    if (id && found && found.trim().toLowerCase() === name.toLowerCase()) return id;
  }
  throw new HttpError(404, "Couldn't find that character on the Lodestone. Paste your Lodestone profile link instead.");
}

/** Full-body portrait (…fl0.jpg) and face icon (…fc0.jpg) the Lodestone shows for a character. */
function lodestoneImages(html: string): { portrait: string; face: string } {
  const pick = (kind: string) =>
    new RegExp(`https://img\\d?\\.finalfantasyxiv\\.com/f/[^"'\\s]+?${kind}\\.jpg(?:\\?[^"'\\s]*)?`).exec(html)?.[0] ?? "";
  return { portrait: pick("fl0"), face: pick("fc0") };
}

/** The layers of their Free Company's crest (bottom first), at the biggest size the Lodestone keeps. Empty without an FC. */
function lodestoneCrest(html: string): string[] {
  const at = html.indexOf("character__freecompany__crest");
  if (at < 0) return [];
  const pvp = html.indexOf("character__pvpteam", at);
  const part = html.slice(at, Math.min(at + 2500, pvp < 0 ? Infinity : pvp));
  const found = [...part.matchAll(/https:\/\/img\d?\.finalfantasyxiv\.com\/c\/[A-Za-z0-9_]+?_\d+x\d+\.png/g)].map((m) => m[0].replace(/_\d+x\d+\.png$/, "_128x128.png"));
  return [...new Set(found)].slice(0, 3);
}

async function lodestonePage(id: string): Promise<string> {
  return await lodestoneFetch(`${LODESTONE}/${id}/`);
}

// ---------- XIVAuth ----------

/** Where XIVAuth sends the browser back to: the game on the same computer, which is waiting for it. */
const XIVAUTH_BACK = "http://127.0.0.1:47113/commsphere";

type Proven = { id: string; name: string; world: string; portrait: string; face: string };

/**
 * The characters someone chose to share on XIVAuth. The code only works for our own app there and with the verifier of the game
 * that asked, so nobody can hand in one meant for something else.
 */
async function xivauthCharacters(env: Env, code: string, verifier: string): Promise<Proven[]> {
  const site = env.XIVAUTH_SITE ?? "https://xivauth.net";
  const agent = { "user-agent": "CommsphereRP/1.0", accept: "application/json" };
  const t = await fetch(`${site}/oauth/token`, {
    method: "POST", headers: { ...agent, "content-type": "application/x-www-form-urlencoded" },
    body: new URLSearchParams({ grant_type: "authorization_code", code, redirect_uri: XIVAUTH_BACK, client_id: env.XIVAUTH_ID!, code_verifier: verifier }).toString(),
  });
  const token = t.ok ? (await t.json<{ access_token?: string }>()).access_token : null;
  if (!token) throw new HttpError(400, "XIVAuth didn't accept that. Try again.");
  const r = await fetch(`${site}/api/v1/characters`, { headers: { ...agent, authorization: `Bearer ${token}` } });
  if (!r.ok) throw new HttpError(502, `XIVAuth answered ${r.status}. Try again shortly.`);
  const all = await r.json<Record<string, unknown>[]>();
  const found: Proven[] = [];
  for (const c of Array.isArray(all) ? all.slice(0, 40) : []) {
    const id = String(c.lodestone_id ?? ""), name = String(c.name ?? "").trim(), world = String(c.home_world ?? "").trim();
    if (c.verified === false || !/^\d{1,12}$/.test(id)) continue;
    try { validName(name, world); } catch { continue; }
    let img = { portrait: "", face: "" };
    // the pictures come from their Lodestone page, as with a code (a missing one can be fetched later)
    if (env.DEV_SKIP_LODESTONE !== "1" && found.length < 12) try { img = lodestoneImages(await lodestonePage(id)); } catch { /* no picture for now */ }
    found.push({ id, name, world, ...img });
  }
  if (found.length === 0) throw new HttpError(404, "XIVAuth didn't share a verified character. Pick at least one there.");
  return found;
}

/** Puts characters shown to be theirs on someone's account: the one they're signed in to, or a new one. */
async function linkCharacters(req: Request, env: Env, chars: Proven[]) {
  // A character on a suspended account can't be moved to a fresh one.
  for (const c of chars) {
    const banned = await env.DB.prepare(
      "SELECT 1 AS b FROM characters ch JOIN accounts a ON a.id = ch.account_id WHERE (ch.lodestone_id = ? OR ch.name_key = ?) AND a.banned = 1")
      .bind(c.id, nameKey(c.name, c.world)).first<{ b: number }>();
    if (banned) throw new HttpError(403, `${c.name}'s Commsphere account is suspended.`);
  }

  // Signed in already? Add the character to that account. Otherwise make a new account.
  let account: string | null = null;
  if (req.headers.get("authorization")) account = await auth(req, env);

  let token: string | null = null;
  if (!account) {
    account = crypto.randomUUID();
    await env.DB.prepare("INSERT INTO accounts (id, created) VALUES (?, ?)").bind(account, now()).run();
    token = randomToken();
    await env.DB.prepare("INSERT INTO tokens (hash, account_id, created, last_used) VALUES (?,?,?,?)")
      .bind(await sha256(token), account, now(), now()).run();
  }

  const count = await env.DB.prepare("SELECT COUNT(*) AS n FROM characters WHERE account_id = ?")
    .bind(account).first<{ n: number }>();
  if ((count?.n ?? 0) + chars.length > MAX_CHARACTERS) throw new HttpError(400, "That account already has the most characters allowed.");

  // Showing it's yours is what counts, so a character moves to whoever verifies it.
  for (const c of chars) {
    const key = nameKey(c.name, c.world);
    await env.DB.batch([
      env.DB.prepare("DELETE FROM characters WHERE (lodestone_id = ? OR name_key = ?) AND account_id <> ?").bind(c.id, key, account),
      env.DB.prepare(
        "INSERT INTO characters (account_id, lodestone_id, name, world, name_key, portrait, face, created, updated) VALUES (?,?,?,?,?,?,?,?,?) " +
        "ON CONFLICT(lodestone_id) DO UPDATE SET name=excluded.name, world=excluded.world, name_key=excluded.name_key, " +
        "portrait=CASE WHEN excluded.portrait <> '' THEN excluded.portrait ELSE portrait END, face=CASE WHEN excluded.face <> '' THEN excluded.face ELSE face END, updated=excluded.updated"
      ).bind(account, c.id, c.name, c.world, key, c.portrait, c.face, now(), now()),
      env.DB.prepare("DELETE FROM pending WHERE lodestone_id = ?").bind(c.id),
    ]);
  }
  return { token, ...(await me(env, account)) };
}

// ---------- shapes ----------

function cardOut(c: Record<string, unknown>, withData = true) {
  const out: Record<string, unknown> = {
    id: c.id, label: c.label,
    v: { c: c.v_c, a: c.v_a, m: c.v_m },
    picture: c.picture && !c.picture_hidden ? `/img/${c.picture}` : "",
    icon: c.icon && !c.picture_hidden ? `/img/${c.icon}` : "",
    updated: c.updated,
  };
  if (withData) {
    out.characteristics = JSON.parse(c.data_c as string);
    out.about = JSON.parse(c.data_a as string);
    out.misc = JSON.parse(c.data_m as string);
  }
  return out;
}

function petOut(p: Record<string, unknown>) {
  return { id: p.id, characterId: p.character_id, kind: p.kind, gameId: p.game_id, hidden: p.hidden === 1, data: JSON.parse(String(p.data || "{}")), updated: p.updated };
}

/** A pet's text: name, subtitle, about, a few info rows. Small and plain. */
function petData(v: unknown): string {
  const d = (v ?? {}) as Record<string, unknown>;
  const rows = Array.isArray(d.rows) ? (d.rows as Record<string, unknown>[]).slice(0, 8).map((r) => ({
    name: String(r?.name ?? "").slice(0, 40), value: String(r?.value ?? "").slice(0, 160),
  })) : [];
  const t = (k: string, n: number) => String(d[k] ?? "").slice(0, n);
  const out = {
    name: t("name", 40),
    title: String(d.title ?? d.subtitle ?? "").slice(0, 80),   // older pets kept this as "subtitle"
    species: t("species", 60), age: t("age", 32), sex: t("sex", 32), size: t("size", 32),
    temperament: t("temperament", 60), diet: t("diet", 60),
    glances: Array.isArray(d.glances) ? (d.glances as Record<string, unknown>[]).slice(0, 5).map((g) => ({
      on: g?.on === true, icon: Math.max(0, Math.floor(Number(g?.icon ?? 0)) || 0),
      title: String(g?.title ?? "").slice(0, 60), text: String(g?.text ?? "").slice(0, 400),
    })) : [],
    about: String(d.about ?? "").slice(0, 4000),
    color: /^[0-9a-fA-F]{6}$/.test(String(d.color ?? "")) ? String(d.color) : "",
    rows,
  };
  return JSON.stringify(out);
}

function statusOut(c: Record<string, unknown>) {
  const pic = c.picture && !c.picture_hidden ? `/img/${c.picture}` : "";
  return {
    ic: c.ic, pstatus: c.pstatus, currently: c.currently, ooc: c.ooc, v: c.v_status, portrait: c.portrait ?? "", face: c.face ?? "", picture: pic,
    lfrp: c.lfrp === 1, auras: liveAuras(c.auras), online: isOn(c.seen), posts: Number(c.battle_posts ?? -1),
  };
}

/** The effect on the weapon somebody's made and equipped, if it has one. */
const GLOW = "(SELECT json_extract(gi.data, '$.glow') FROM inventory gv JOIN items gi ON gi.id = gv.item_id AND gi.hidden = 0 WHERE gv.character_id = ch.id AND gv.slot = 'weapon' LIMIT 1)";

const DIRECTORY_PAGE = 50;

// ---------- LFRP board ----------
const POST_KINDS = ["recruiting", "looking", "advert", "event"];
const POST_SECTIONS = ["fc", "linkshell", "venue", "story", "partner", "other"];
const POST_SUBS: Record<string, string[]> = { fc: ["blitzball"] };   // subsections
const MAX_POSTS = 10;              // live posts per account
const MAX_POST_DAYS = 30;
const BUMP_EVERY_MS = 12 * 60 * 60 * 1000;
const DAY = 24 * 60 * 60 * 1000;

function postOut(r: Record<string, unknown>, mine = false) {
  return {
    id: r.id, kind: r.kind, section: r.section, sub: r.sub ?? "", title: r.title, body: r.body, tags: r.tags,
    world: r.world, location: r.location, when: r.when_text, created: r.created, bumped: r.bumped, expires: r.expires,
    name: r.name, homeWorld: r.home_world, ic: icNow({ ic: r.ic, seen: r.char_seen }), face: r.face ?? "", mine,
    mature: r.mature === 1, teamId: r.team_id ?? null, teamName: r.team_name ?? "",
    applicants: mine ? Number(r.applicants ?? 0) : 0,
    starts: r.starts ?? null, going: Number(r.going ?? 0),
    pin: (() => { try { return r.pin ? JSON.parse(String(r.pin)) : null; } catch { return null; } })(),
  };
}

function startsAt(v: unknown): number | null {
  if (v === undefined || v === null || v === "") return null;
  const t = Math.floor(Number(v));
  if (!Number.isFinite(t) || t < now() - DAY || t > now() + 400 * DAY) throw new HttpError(400, "That start time doesn't look right.");
  return t;
}

function postFields(b: Record<string, unknown>) {
  const kind = String(b.kind ?? "");
  const sectionName = String(b.section ?? "");
  if (!POST_KINDS.includes(kind)) throw new HttpError(400, "Pick what kind of post this is.");
  if (!POST_SECTIONS.includes(sectionName)) throw new HttpError(400, "Pick a section.");
  const sub = String(b.sub ?? "");
  if (sub && !(POST_SUBS[sectionName] ?? []).includes(sub)) throw new HttpError(400, "That subsection doesn't belong to this section.");
  const title = str(b.title, 80, "title").trim();
  if (title.length < 3) throw new HttpError(400, "Give the post a title.");
  const days = Math.max(1, Math.min(MAX_POST_DAYS, Number(b.days ?? 7) || 7));
  return {
    kind, section: sectionName, sub, title,
    body: str(b.body ?? "", 2000, "body"),
    tags: str(b.tags ?? "", 120, "tags"),
    world: str(b.world ?? "", 20, "world").trim(),
    location: str(b.location ?? "", 80, "location"),
    when: str(b.when ?? "", 80, "when"),
    mature: b.mature ? 1 : 0,
    starts: startsAt(b.starts),
    teamId: typeof b.teamId === "string" && b.teamId ? b.teamId : null,
    days,
  };
}

const POST_SELECT = `SELECT p.*, ch.name AS name, ch.world AS home_world, ch.ic AS ic, ch.seen AS char_seen, ch.face AS face, tm.name AS team_name,
    (SELECT COUNT(*) FROM applications ap WHERE ap.post_id = p.id AND ap.status = 'open') AS applicants,
    (SELECT COUNT(*) FROM applications ap WHERE ap.post_id = p.id AND ap.status <> 'declined') AS going
  FROM posts p JOIN characters ch ON ch.id = p.character_id
  JOIN accounts acc ON acc.id = p.account_id AND acc.banned = 0
  LEFT JOIN teams tm ON tm.id = p.team_id`;

async function ownTeam(env: Env, account: string, id: string | null) {
  if (!id) return null;
  const t = await env.DB.prepare("SELECT * FROM teams WHERE id = ? AND account_id = ?").bind(id, account).first<Record<string, unknown>>();
  if (!t) throw new HttpError(404, "Team not found on your account.");
  return t;
}

// ---------- routes ----------

const FEED_WRITES = 30_000;   // rows a day; the free plan has 100,000 for everything

/** Refresh the Party Finder feed from xivpf.com and note how it went (GET /pf/status shows it). */
async function runPull(env: Env): Promise<void> {
  const at = now();
  const day = new Date(at).toISOString().slice(0, 10);
  let note: Record<string, unknown>;
  // the feed may only use a share of what the database can write in a day: people's own changes always come first
  const last = await pullNote(env);
  const wrote = last?.day === day ? Number(last.wrote ?? 0) : 0;
  if (wrote > FEED_WRITES) return;
  try {
    const r = await pullXivpf(env.DB, at);
    note = { at, ok: true, seen: r.seen, kept: r.kept, day, wrote: wrote + r.wrote + 1 };
  } catch (e) {
    note = { at, ok: false, error: String((e as Error)?.message ?? e).slice(0, 300), day, wrote: wrote + 1 };
  }
  await env.DB.prepare("INSERT INTO meta (key, value) VALUES ('xivpf', ?) ON CONFLICT(key) DO UPDATE SET value = excluded.value")
    .bind(JSON.stringify(note)).run();
}

async function pullNote(env: Env): Promise<Record<string, unknown> | null> {
  try {
    const row = await env.DB.prepare("SELECT value FROM meta WHERE key = 'xivpf'").first<{ value: string }>();
    return row ? JSON.parse(row.value) : null;
  } catch {
    return null;   // meta table not made yet
  }
}

async function route(req: Request, env: Env, ctx?: ExecutionContext): Promise<Response> {
  const url = new URL(req.url);
  const path = url.pathname.replace(/\/+$/, "") || "/";
  const m = req.method;
  const ip = req.headers.get("cf-connecting-ip") ?? "local";

  if (m === "OPTIONS") return json({});
  if (path === "/" || path === "/health") return json({ ok: true, service: "commsphere", phase: 1 });

  // Community: scenes and dice, thank-you notes, team banks, event pins, crafting, profile web pages.
  if (/^\/(scenes|kudos|craft|c)(\/|$)/.test(path) || /^\/teams\/[^/]+\/bank/.test(path) || /^\/board\/[^/]+\/pin$/.test(path)) {
    const r = await communityRoutes(req, env, m, path, url);
    if (r) return r;
  }


  // Memories, spheres, bonds, matches and Tonight.
  if (/^\/(memories|spheres|bonds|matches|tonight)(\/|$)/.test(path)) {
    const r = await storyRoutes(req, env, m, path, url);
    if (r) return r;
  }

  // Step 1: get a code to put in your Lodestone profile.
  if (m === "POST" && path === "/auth/start") {
    throttle(`start:${ip}`, 10, 60_000);
    await limit(env, `start:${ip}`, 30, HOUR);
    const b = await body<{ name: string; world: string; lodestoneId?: string }>(req);
    const name = str(b.name, 32, "name").trim();
    const world = str(b.world, 24, "world").trim();
    validName(name, world);

    let id = str(b.lodestoneId, 400, "lodestoneId").trim();
    const fromUrl = /character\/(\d+)/.exec(id)?.[1];
    if (fromUrl) id = fromUrl;
    if (id && !/^\d{1,12}$/.test(id)) throw new HttpError(400, "Lodestone ID should be the number from your profile link.");
    if (!id) id = env.DEV_SKIP_LODESTONE === "1" ? String(10000000 + Math.floor(Math.random() * 1e6)) : await findLodestoneId(name, world);

    const code = randomCode();
    await env.DB.prepare(
      "INSERT INTO pending (lodestone_id, code, name, world, expires) VALUES (?,?,?,?,?) " +
      "ON CONFLICT(lodestone_id) DO UPDATE SET code=excluded.code, name=excluded.name, world=excluded.world, expires=excluded.expires"
    ).bind(id, code, name, world, now() + CODE_TTL_MS).run();

    return json({
      lodestoneId: id, code, expiresInMinutes: CODE_TTL_MS / 60000,
      editUrl: "https://na.finalfantasyxiv.com/lodestone/my/setting/profile/",
      instructions: `Paste ${code} anywhere in your Lodestone Character Profile, save it, then press Verify.`,
    });
  }

  // Step 2: we read your Lodestone page; if the code is there, the character is yours.
  if (m === "POST" && path === "/auth/verify") {
    throttle(`verify:${ip}`, 10, 60_000);
    await limit(env, `verify:${ip}`, 30, HOUR);
    const b = await body<{ lodestoneId: string }>(req);
    const id = str(b.lodestoneId, 12, "lodestoneId").trim();
    const p = await env.DB.prepare("SELECT * FROM pending WHERE lodestone_id = ?").bind(id)
      .first<{ code: string; name: string; world: string; expires: number }>();
    if (!p || p.expires < now()) throw new HttpError(400, "No code waiting for this character, or it expired. Start again.");

    const html = env.DEV_SKIP_LODESTONE === "1" ? `${p.code} ${p.name}` : await lodestonePage(id);
    const ok = html.includes(p.code) && html.toLowerCase().includes(p.name.toLowerCase());
    const img = lodestoneImages(html);
    if (!ok) throw new HttpError(400, `Couldn't see ${p.code} on your Lodestone page yet. The Lodestone can take a minute to update.`);

    return json({ ok: true, ...(await linkCharacters(req, env, [{ id, name: p.name, world: p.world, ...img }])) });
  }

  // Or with XIVAuth, where someone has shown once, for every app, which characters are theirs.
  if (m === "GET" && path === "/auth/xivauth") return json({ id: env.XIVAUTH_ID ?? "", redirect: XIVAUTH_BACK });

  if (m === "POST" && path === "/auth/xivauth") {
    throttle(`verify:${ip}`, 10, 60_000);
    await limit(env, `verify:${ip}`, 30, HOUR);
    if (!env.XIVAUTH_ID) throw new HttpError(400, "Linking with XIVAuth isn't set up here. Use a Lodestone code.");
    const b = await body<{ code: string; verifier: string }>(req);
    const code = str(b.code, 400, "code").trim();
    const verifier = str(b.verifier, 128, "verifier").trim();
    if (!code || verifier.length < 43) throw new HttpError(400, "XIVAuth didn't answer properly. Try again.");
    return json({ ok: true, ...(await linkCharacters(req, env, await xivauthCharacters(env, code, verifier))) });
  }

  if (m === "GET" && path === "/me") return json(await me(env, await auth(req, env)));

  if (m === "DELETE" && path === "/me") {
    const account = await auth(req, env);
    await dropRoles(env, "player = ?1 OR account_id = ?1", account);
    if (env.IMAGES) {
      const pics = await env.DB.prepare(
        "SELECT picture FROM characters WHERE account_id = ? AND picture <> '' UNION ALL SELECT picture FROM cards WHERE account_id = ? AND picture <> '' UNION ALL SELECT icon AS picture FROM cards WHERE account_id = ? AND icon <> '' UNION ALL SELECT logo AS picture FROM teams WHERE account_id = ? AND logo <> '' UNION ALL SELECT banner AS picture FROM teams WHERE account_id = ? AND banner <> ''")
        .bind(account, account, account, account, account).all<{ picture: string }>();
      for (const p of pics.results) await env.IMAGES.delete(p.picture);
    }
    await env.DB.batch([
      env.DB.prepare("DELETE FROM posts WHERE account_id = ?").bind(account),
      env.DB.prepare("DELETE FROM applications WHERE account_id = ?").bind(account),
      env.DB.prepare("DELETE FROM team_members WHERE team_id IN (SELECT id FROM teams WHERE account_id = ?)").bind(account),
      env.DB.prepare("DELETE FROM team_asks WHERE team_id IN (SELECT id FROM teams WHERE account_id = ?) OR character_id IN (SELECT id FROM characters WHERE account_id = ?)").bind(account, account),
      env.DB.prepare("DELETE FROM teams WHERE account_id = ?").bind(account),
      env.DB.prepare("DELETE FROM team_members WHERE character_id IN (SELECT id FROM characters WHERE account_id = ?)").bind(account),
      env.DB.prepare("DELETE FROM cards WHERE account_id = ?").bind(account),
      env.DB.prepare("DELETE FROM pets WHERE account_id = ?").bind(account),
      env.DB.prepare("DELETE FROM matches WHERE home_team IN (SELECT id FROM teams WHERE account_id = ?) AND status <> 'done'").bind(account),
      ...forgetCharacters(env, "SELECT id FROM characters WHERE account_id = ?", account),
      env.DB.prepare("DELETE FROM characters WHERE account_id = ?").bind(account),
      env.DB.prepare("DELETE FROM tokens WHERE account_id = ?").bind(account),
      env.DB.prepare("DELETE FROM moderators WHERE account_id = ?").bind(account),
      env.DB.prepare("DELETE FROM accounts WHERE id = ?").bind(account),
    ]);
    return json({ ok: true, deleted: true });
  }

  // Pet profiles
  if (m === "POST" && path === "/pets") {
    const account = await auth(req, env);
    await limit(env, `pets:${account}`, 100, 24 * HOUR, "You've made a lot of pet profiles today. Try again tomorrow.");
    const n = await env.DB.prepare("SELECT COUNT(*) AS n FROM pets WHERE account_id = ?").bind(account).first<{ n: number }>();
    if ((n?.n ?? 0) >= MAX_PETS) throw new HttpError(400, `You can keep up to ${MAX_PETS} pet profiles.`);
    const b = await body<{ characterId: number; kind: string; gameId?: number; data?: unknown }>(req);
    const ch = await ownCharacter(env, account, Number(b.characterId));
    const kind = PET_KINDS.includes(b.kind) ? b.kind : "minion";
    const id = crypto.randomUUID();
    await env.DB.prepare("INSERT INTO pets (id, account_id, character_id, kind, game_id, data, created, updated) VALUES (?,?,?,?,?,?,?,?)")
      .bind(id, account, ch.id, kind, kind === "chocobo" ? 0 : Math.max(0, Math.floor(Number(b.gameId ?? 0)) || 0), petData(b.data), now(), now()).run();
    const row = await env.DB.prepare("SELECT * FROM pets WHERE id = ?").bind(id).first<Record<string, unknown>>();
    return json(petOut(row!));
  }
  const petMatch = /^\/pets\/([0-9a-f-]{36})$/.exec(path);
  if (petMatch && (m === "PUT" || m === "DELETE")) {
    const account = await auth(req, env);
    const p = await env.DB.prepare("SELECT * FROM pets WHERE id = ? AND account_id = ?").bind(petMatch[1], account).first<Record<string, unknown>>();
    if (!p) throw new HttpError(404, "Pet profile not found.");
    if (m === "DELETE") {
      await env.DB.prepare("DELETE FROM pets WHERE id = ?").bind(p.id).run();
      return json({ ok: true });
    }
    throttle(`petput:${account}`, 30, 60_000);
    const b = await body<{ kind?: string; gameId?: number; data?: unknown }>(req);
    const kind = b.kind && PET_KINDS.includes(b.kind) ? b.kind : String(p.kind);
    const gameId = kind === "chocobo" ? 0 : Math.max(0, Math.floor(Number(b.gameId ?? p.game_id)) || 0);
    await env.DB.prepare("UPDATE pets SET kind = ?, game_id = ?, data = ?, updated = ? WHERE id = ?")
      .bind(kind, gameId, b.data === undefined ? String(p.data) : petData(b.data), now(), p.id).run();
    const row = await env.DB.prepare("SELECT * FROM pets WHERE id = ?").bind(p.id).first<Record<string, unknown>>();
    return json(petOut(row!));
  }

  // Sphere Cards
  if (m === "POST" && path === "/cards") {
    const account = await auth(req, env);
    await limit(env, `cards:${account}`, 100, 24 * HOUR, "You've made a lot of profiles today. Try again tomorrow.");
    const n = await env.DB.prepare("SELECT COUNT(*) AS n FROM cards WHERE account_id = ?").bind(account).first<{ n: number }>();
    if ((n?.n ?? 0) >= MAX_CARDS) throw new HttpError(400, `You can keep up to ${MAX_CARDS} profiles.`);
    const b = await body<{ label?: string; characteristics?: unknown; about?: unknown; misc?: unknown }>(req);
    const id = crypto.randomUUID();
    await env.DB.prepare(
      "INSERT INTO cards (id, account_id, label, data_c, data_a, data_m, created, updated) VALUES (?,?,?,?,?,?,?,?)"
    ).bind(id, account, str(b.label, 40, "label") || "New profile",
      section(b.characteristics, "characteristics"), section(b.about, "about"), section(b.misc, "misc"), now(), now()).run();
    const c = await env.DB.prepare("SELECT * FROM cards WHERE id = ?").bind(id).first<Record<string, unknown>>();
    return json(cardOut(c!));
  }

  // A card's own picture (so a disguise card can look different). Raw image bytes in the body.
  // ...and its own uploaded icon (a small square image), stored and moderated the same way.
  const cardPic = /^\/cards\/([0-9a-f-]{36})\/(picture|icon)$/.exec(path);
  if (cardPic && (m === "POST" || m === "DELETE")) {
    const col = cardPic[2] === "icon" ? "icon" : "picture";
    const what = col === "icon" ? "icon" : "picture";
    const account = await auth(req, env);
    const c = await env.DB.prepare("SELECT * FROM cards WHERE id = ? AND account_id = ?").bind(cardPic[1], account).first<Record<string, unknown>>();
    if (!c) throw new HttpError(404, "Profile not found.");
    if (!env.IMAGES) throw new HttpError(503, "Picture uploads aren't switched on for this server yet.");
    if (m === "DELETE") {
      if (c[col]) await env.IMAGES.delete(String(c[col]));
      await env.DB.prepare(`UPDATE cards SET ${col}='', v_c=v_c+1, updated=? WHERE id=?`).bind(now(), c.id).run();
      return json({ ok: true, [col]: "" });
    }
    throttle(`pic:${account}`, 4, 60_000);
    await limit(env, `pic:${account}`, 60, 24 * HOUR, "You've uploaded a lot of pictures today. Try again tomorrow.");
    const bytes = new Uint8Array(await req.arrayBuffer());
    if (bytes.length < 100) throw new HttpError(400, `That ${what} is empty.`);
    const max = col === "icon" ? MAX_ICON : MAX_PICTURE;
    if (bytes.length > max) throw new HttpError(413, col === "icon" ? "That icon is too big (200 KB at most)." : "That picture is too big (1 MB at most).");
    const type = sniffImage(bytes);
    if (!type) throw new HttpError(400, "Only JPEG, PNG or WebP pictures.");
    const key = `pic/${randomToken(12)}.${type.ext}`;
    await env.IMAGES.put(key, bytes, { httpMetadata: { contentType: type.mime } });
    if (c[col]) await env.IMAGES.delete(String(c[col]));
    // a new upload goes back up visible; a moderator can hide it again
    await env.DB.prepare(`UPDATE cards SET ${col}=?, picture_hidden=0, v_c=v_c+1, updated=? WHERE id=?`).bind(key, now(), c.id).run();
    return json({ ok: true, [col]: `/img/${key}` });
  }

  const cardMatch = /^\/cards\/([0-9a-f-]{36})$/.exec(path);
  if (cardMatch && (m === "PUT" || m === "DELETE" || m === "GET")) {
    const account = await auth(req, env);
    const c = await env.DB.prepare("SELECT * FROM cards WHERE id = ? AND account_id = ?")
      .bind(cardMatch[1], account).first<Record<string, unknown>>();
    if (!c) throw new HttpError(404, "Profile not found.");
    if (m === "GET") return json(cardOut(c));

    if (m === "DELETE") {
      if (env.IMAGES && c.picture) await env.IMAGES.delete(String(c.picture));
      if (env.IMAGES && c.icon) await env.IMAGES.delete(String(c.icon));
      await env.DB.batch([
        env.DB.prepare("UPDATE characters SET active_card = NULL, v_status = v_status + 1 WHERE active_card = ?").bind(c.id),
        env.DB.prepare("DELETE FROM cards WHERE id = ?").bind(c.id),
      ]);
      return json({ ok: true });
    }

    // Only the sections sent are replaced, and only changed sections get a new version number.
    const b = await body<{ label?: string; characteristics?: unknown; about?: unknown; misc?: unknown }>(req);
    const next = { ...c };
    if (b.label !== undefined) next.label = str(b.label, 40, "label") || "Profile";
    for (const [k, col, v] of [["characteristics", "data_c", "v_c"], ["about", "data_a", "v_a"], ["misc", "data_m", "v_m"]] as const) {
      const val = (b as Record<string, unknown>)[k];
      if (val === undefined) continue;
      const s = section(val, k);
      if (s !== c[col]) { next[col] = s; next[v] = (c[v] as number) + 1; }
    }
    await env.DB.prepare("UPDATE cards SET label=?, data_c=?, data_a=?, data_m=?, v_c=?, v_a=?, v_m=?, updated=? WHERE id=?")
      .bind(next.label, next.data_c, next.data_a, next.data_m, next.v_c, next.v_a, next.v_m, now(), c.id).run();
    const fresh = await env.DB.prepare("SELECT * FROM cards WHERE id = ?").bind(c.id).first<Record<string, unknown>>();
    return json(cardOut(fresh!));
  }

  // Character status: active card, Broadcasting / Off-air, player status, Currently, OOC.
  const charMatch = /^\/characters\/(\d+)$/.exec(path);
  if (charMatch && m === "PUT") {
    const account = await auth(req, env);
    const c = await ownCharacter(env, account, Number(charMatch[1]));
    const b = await body<{ activeCard?: string | null; ic?: number; pstatus?: number; currently?: string; ooc?: string; listed?: boolean; lfrp?: boolean; auras?: unknown }>(req);

    let active = c.active_card as string | null;
    if (b.activeCard !== undefined) {
      if (b.activeCard === null || b.activeCard === "") active = null;
      else {
        const own = await env.DB.prepare("SELECT id FROM cards WHERE id = ? AND account_id = ?").bind(b.activeCard, account).first();
        if (!own) throw new HttpError(400, "That profile isn't on your account.");
        active = b.activeCard;
      }
    }
    const ic = b.ic === undefined ? c.ic : (b.ic ? 1 : 0);
    const pstatus = b.pstatus === undefined ? c.pstatus : Math.max(0, Math.min(2, Math.trunc(b.pstatus)));
    const currently = b.currently === undefined ? c.currently : str(b.currently, 400, "currently");
    const ooc = b.ooc === undefined ? c.ooc : str(b.ooc, 400, "ooc");

    const listed = b.listed === undefined ? c.listed : (b.listed ? 1 : 0);
    const lfrp = b.lfrp === undefined ? (c.lfrp ?? 0) : (b.lfrp ? 1 : 0);
    const auras = b.auras === undefined ? String(c.auras ?? "[]") : JSON.stringify(cleanAuras(b.auras));
    await env.DB.prepare("UPDATE characters SET active_card=?, ic=?, pstatus=?, currently=?, ooc=?, listed=?, lfrp=?, auras=?, v_status=v_status+1, updated=? WHERE id=?")
      .bind(active, ic, pstatus, currently, ooc, listed, lfrp, auras, now(), c.id).run();
    const fresh = await ownCharacter(env, account, Number(c.id));
    return json({ id: fresh.id, activeCard: fresh.active_card, status: statusOut(fresh) });
  }

  if (charMatch && m === "DELETE") {
    const account = await auth(req, env);
    const c = await ownCharacter(env, account, Number(charMatch[1]));
    if (env.IMAGES && c.picture) await env.IMAGES.delete(String(c.picture));
    await dropRoles(env, "character_id = ?", c.id);
    await env.DB.batch([
      env.DB.prepare("DELETE FROM posts WHERE character_id = ?").bind(c.id),
      env.DB.prepare("DELETE FROM applications WHERE character_id = ?").bind(c.id),
      env.DB.prepare("DELETE FROM team_members WHERE character_id = ?").bind(c.id),
      env.DB.prepare("DELETE FROM team_asks WHERE character_id = ?").bind(c.id),
      env.DB.prepare("DELETE FROM pets WHERE character_id = ?").bind(c.id),
      ...forgetCharacters(env, "?", c.id),
    ]);
    await env.DB.prepare("DELETE FROM characters WHERE id = ?").bind(c.id).run();
    return json({ ok: true });
  }

  // Uploaded portrait (a screenshot, so mods show). Raw image bytes in the body.
  const picMatch = /^\/characters\/(\d+)\/picture$/.exec(path);
  if (picMatch && (m === "POST" || m === "DELETE")) {
    const account = await auth(req, env);
    const c = await ownCharacter(env, account, Number(picMatch[1]));
    if (!env.IMAGES) throw new HttpError(503, "Picture uploads aren't switched on for this server yet.");
    if (m === "DELETE") {
      if (c.picture) await env.IMAGES.delete(String(c.picture));
      await env.DB.prepare("UPDATE characters SET picture='', picture_hidden=0, v_status=v_status+1, updated=? WHERE id=?").bind(now(), c.id).run();
      return json({ ok: true });
    }
    throttle(`pic:${account}`, 4, 60_000);
    await limit(env, `pic:${account}`, 60, 24 * HOUR, "You've uploaded a lot of pictures today. Try again tomorrow.");
    const bytes = new Uint8Array(await req.arrayBuffer());
    if (bytes.length < 100) throw new HttpError(400, "That picture is empty.");
    if (bytes.length > MAX_PICTURE) throw new HttpError(413, "That picture is too big (1 MB at most).");
    const type = sniffImage(bytes);
    if (!type) throw new HttpError(400, "Only JPEG, PNG or WebP pictures.");
    const key = `pic/${randomToken(12)}.${type.ext}`;
    await env.IMAGES.put(key, bytes, { httpMetadata: { contentType: type.mime } });
    if (c.picture) await env.IMAGES.delete(String(c.picture));
    await env.DB.prepare("UPDATE characters SET picture=?, picture_hidden=0, v_status=v_status+1, updated=? WHERE id=?").bind(key, now(), c.id).run();
    return json({ ok: true, picture: `/img/${key}` });
  }

  // Serve an uploaded portrait. Only while it's still someone's current, visible picture.
  const imgMatch = /^\/img\/(pic\/[A-Za-z0-9_-]{8,40}\.(?:jpg|png|webp))$/.exec(path);
  if (imgMatch && m === "GET") {
    if (!env.IMAGES) throw new HttpError(404, "Not found.");
    const owner = await env.DB.prepare(
      `SELECT 1 AS ok FROM characters ch JOIN accounts acc ON acc.id = ch.account_id AND acc.banned = 0 WHERE ch.picture = ? AND ch.picture_hidden = 0
       UNION ALL
       SELECT 1 AS ok FROM cards cd JOIN accounts acc ON acc.id = cd.account_id AND acc.banned = 0 WHERE (cd.picture = ? OR cd.icon = ?) AND cd.picture_hidden = 0 AND cd.hidden = 0
       UNION ALL
       SELECT 1 AS ok FROM teams t JOIN accounts acc ON acc.id = t.account_id AND acc.banned = 0 WHERE (t.logo = ? OR t.banner = ?) AND t.hidden = 0`)
      .bind(imgMatch[1], imgMatch[1], imgMatch[1], imgMatch[1], imgMatch[1]).first<{ ok: number }>();
    if (!owner) throw new HttpError(404, "Not found.");
    const obj = await env.IMAGES.get(imgMatch[1]);
    if (!obj) throw new HttpError(404, "Not found.");
    return new Response(obj.body, {
      headers: {
        "content-type": obj.httpMetadata?.contentType ?? "application/octet-stream",
        "cache-control": "public, max-age=3600",
        "x-content-type-options": "nosniff",
        "content-security-policy": "default-src 'none'",
      },
    });
  }

  // Re-read the Lodestone portrait after a glamour change (the Lodestone updates when you log out).
  const portraitMatch = /^\/characters\/(\d+)\/portrait$/.exec(path);
  if (portraitMatch && m === "POST") {
    const account = await auth(req, env);
    throttle(`portrait:${account}`, 6, 60_000);
    const c = await ownCharacter(env, account, Number(portraitMatch[1]));
    const img = env.DEV_SKIP_LODESTONE === "1" ? { portrait: "", face: "" } : lodestoneImages(await lodestonePage(c.lodestone_id as string));
    await env.DB.prepare("UPDATE characters SET portrait=?, face=?, v_status=v_status+1, updated=? WHERE id=?")
      .bind(img.portrait, img.face, now(), c.id).run();
    return json({ ok: true, ...img });
  }

  // Report a profile that breaks the rules. Stored for moderators; nothing is hidden automatically.
  if (m === "POST" && path === "/report") {
    throttle(`report:${ip}`, 5, 60_000);
    await limit(env, `report:${ip}`, 20, 24 * HOUR, "You've sent a lot of reports today. Thank you; try again tomorrow.");
    const b = await body<{ name: string; world: string; cardId?: string; postId?: string; teamId?: string; pfId?: number; itemId?: string; stashId?: string; sphereId?: string; reason: string }>(req);
    const reason = str(b.reason, 500, "reason").trim();
    if (reason.length < 3) throw new HttpError(400, "Say briefly what's wrong.");
    let reporter: string | null = null;
    if (req.headers.get("authorization")) { try { reporter = await auth(req, env); } catch { reporter = null; } }
    // a quest whose maker's name is off it still gets reported to the right door
    if (b.itemId) {
      const mk = await env.DB.prepare("SELECT c.name, c.world FROM items i JOIN characters c ON c.id = i.character_id WHERE i.id = ?").bind(String(b.itemId)).first<{ name: string; world: string }>();
      if (mk) { b.name = mk.name; b.world = mk.world; }
    }
    await env.DB.prepare("INSERT INTO reports (reporter, name_key, card_id, reason, created) VALUES (?,?,?,?,?)")
      .bind(reporter, nameKey(String(b.name ?? ""), String(b.world ?? "")), b.cardId ?? (b.itemId ? `item:${String(b.itemId).slice(0, 40)}` : b.stashId ? `stash:${String(b.stashId).slice(0, 40)}` : b.sphereId ? `sphere:${String(b.sphereId).slice(0, 40)}` : b.postId ? `post:${String(b.postId).slice(0, 40)}` : b.teamId ? `team:${String(b.teamId).slice(0, 40)}` : b.pfId ? `pf:${Math.floor(Number(b.pfId))}` : null), reason, now()).run();
    return json({ ok: true });
  }

  // LFRP board: public list
  if (m === "GET" && path === "/board") {
    throttle(`board:${ip}`, 60, 60_000);
    const kind = url.searchParams.get("kind") ?? "";
    const sec = url.searchParams.get("section") ?? "";
    const world = (url.searchParams.get("world") ?? "").trim().toLowerCase().slice(0, 20);
    const q = (url.searchParams.get("q") ?? "").trim().toLowerCase().slice(0, 40);
    const offset = Math.max(0, Math.min(1_000_000, Number(url.searchParams.get("offset") ?? 0) || 0));
    const where = ["p.expires > ?", "p.hidden = 0"];
    const args: unknown[] = [now()];
    if (POST_KINDS.includes(kind)) { where.push("p.kind = ?"); args.push(kind); }
    if (POST_SECTIONS.includes(sec)) { where.push("p.section = ?"); args.push(sec); }
    const sub = url.searchParams.get("sub") ?? "";
    if (sub && (POST_SUBS[sec] ?? []).includes(sub)) { where.push("p.sub = ?"); args.push(sub); }
    if (world) { where.push("(lower(p.world) = ? OR p.world = '')"); args.push(world); }
    if (q) { where.push("(lower(p.title) LIKE ? OR lower(p.tags) LIKE ? OR lower(p.body) LIKE ?)"); args.push(`%${q}%`, `%${q}%`, `%${q}%`); }
    let account: string | null = null;
    if (req.headers.get("authorization")) { try { account = await auth(req, env); } catch { account = null; } }
    const rows = await env.DB.prepare(`${POST_SELECT} WHERE ${where.join(" AND ")} ORDER BY p.bumped DESC LIMIT ? OFFSET ?`)
      .bind(...args, DIRECTORY_PAGE + 1, offset).all<Record<string, unknown>>();
    return json({
      results: rows.results.slice(0, DIRECTORY_PAGE).map((r) => postOut(r, account !== null && r.account_id === account)),
      more: rows.results.length > DIRECTORY_PAGE, offset,
    });
  }

  // LFRP board: new post
  if (m === "POST" && path === "/board") {
    const account = await auth(req, env);
    throttle(`post:${account}`, 6, 60 * 60_000);
    await limit(env, `post:${account}`, 30, 24 * HOUR, "You've made a lot of posts today. Try again tomorrow.");
    const b = await body<Record<string, unknown>>(req);
    const ch = await ownCharacter(env, account, Number(b.characterId));
    const f = postFields(b);
    await ownTeam(env, account, f.teamId);
    const live = await env.DB.prepare("SELECT COUNT(*) AS n FROM posts WHERE account_id = ? AND expires > ?").bind(account, now()).first<{ n: number }>();
    if ((live?.n ?? 0) >= MAX_POSTS) throw new HttpError(400, `You can have ${MAX_POSTS} posts up at once. Take one down first.`);
    await env.DB.prepare("DELETE FROM posts WHERE expires < ?").bind(now()).run();
    const id = randomToken(9);
    const t = now();
    await env.DB.prepare(`INSERT INTO posts (id, account_id, character_id, kind, section, sub, title, body, tags, world, location, when_text, team_id, mature, starts, created, bumped, expires)
      VALUES (?,?,?,?,?,?,?,?,?,?,?,?,?,?,?,?,?,?)`)
      .bind(id, account, ch.id, f.kind, f.section, f.sub, f.title, f.body, f.tags, f.world || ch.world, f.location, f.when, f.teamId, f.mature, f.starts, t, t,
        Math.max(t + f.days * DAY, (f.starts ?? 0) + 6 * HOUR)).run();
    const row = await env.DB.prepare(`${POST_SELECT} WHERE p.id = ?`).bind(id).first<Record<string, unknown>>();
    return json(postOut(row!, true));
  }

  // LFRP board: edit, bump, take down
  const pm = path.match(/^\/board\/([A-Za-z0-9_-]{6,40})(\/bump)?$/);
  const ap = path.match(/^\/board\/([A-Za-z0-9_-]{6,40})\/(apply|applications)$/);
  if (ap) return applicationRoutes(req, env, m, ap[1], ap[2]);
  const am = path.match(/^\/applications\/([A-Za-z0-9_-]{6,40})$/);
  if (am) return decideApplication(req, env, m, am[1]);
  if (m === "GET" && path === "/me/applications") return myApplications(req, env);
  if (path === "/teams" || path.startsWith("/teams/")) return teamRoutes(req, env, m, path, url);
  if (path.startsWith("/admin/")) return adminRoutes(req, env, m, path, url);
  if (pm) {
    const account = await auth(req, env);
    const post = await env.DB.prepare("SELECT * FROM posts WHERE id = ? AND account_id = ?").bind(pm[1], account).first<Record<string, unknown>>();
    if (!post) throw new HttpError(404, "Post not found on your account.");
    if (m === "DELETE" && !pm[2]) {
      await env.DB.batch([
        env.DB.prepare("DELETE FROM applications WHERE post_id = ?").bind(post.id),
        env.DB.prepare("DELETE FROM posts WHERE id = ?").bind(post.id),
      ]);
      return json({ ok: true });
    }
    if (m === "POST" && pm[2]) {
      if (now() - Number(post.bumped) < BUMP_EVERY_MS) throw new HttpError(429, "You can bump a post every 12 hours.");
      await env.DB.prepare("UPDATE posts SET bumped = ? WHERE id = ?").bind(now(), post.id).run();
      return json({ ok: true });
    }
    if (m === "PUT" && !pm[2]) {
      const b = await body<Record<string, unknown>>(req);
      const ch = b.characterId !== undefined ? await ownCharacter(env, account, Number(b.characterId)) : { id: post.character_id, world: post.world };
      const f = postFields(b);
      await ownTeam(env, account, f.teamId);
      await env.DB.prepare(`UPDATE posts SET character_id=?, kind=?, section=?, sub=?, title=?, body=?, tags=?, world=?, location=?, when_text=?, team_id=?, mature=?, starts=?, expires=? WHERE id=?`)
        .bind(ch.id, f.kind, f.section, f.sub, f.title, f.body, f.tags, f.world || String(ch.world), f.location, f.when, f.teamId, f.mature, f.starts, Math.max(Number(post.created) + f.days * DAY, (f.starts ?? 0) + 6 * HOUR), post.id).run();
      const row = await env.DB.prepare(`${POST_SELECT} WHERE p.id = ?`).bind(post.id).first<Record<string, unknown>>();
      return json(postOut(row!, true));
    }
  }

  // Party Finder: Commsphere players share the RP listings their game receives while they browse PF.
  if (m === "POST" && path === "/pf") {
    const account = await auth(req, env);
    throttle(`pf:${account}`, 30, 60_000);
    await limit(env, `pf:${account}`, 400, HOUR);
    const b = await body<{ listings: Record<string, unknown>[] }>(req);
    const list = Array.isArray(b.listings) ? b.listings.slice(0, 50) : [];
    const t = now();
    const stmts = [];
    for (const l of list) {
      // the game's ids are 64-bit; fold them into the range the database stores exactly
      let id: number;
      try {
        const big = BigInt(String(l.id ?? "").trim());
        if (big <= 0n) continue;
        id = Number(big % 9007199254740881n) + 1;
      } catch { continue; }
      const description = String(l.description ?? "").slice(0, 400);
      if (!isRp(description) && !(l.noDuty === true && isSocial(description))) continue;
      const secs = Math.max(60, Math.min(3 * 3600, Math.floor(Number(l.secondsLeft ?? 3600) || 3600)));
      const tag = tagListing(description);
      stmts.push(env.DB.prepare(
        `INSERT INTO pf (id, dc, name, home_world, world, description, category, kind, section, sub, tags, location, mature, seen, expires)
         VALUES (?,?,?,?,?,?,?,?,?,?,?,?,?,?,?)
         ON CONFLICT(id) DO UPDATE SET dc=excluded.dc, description=excluded.description, world=excluded.world, kind=excluded.kind, section=excluded.section,
           sub=excluded.sub, tags=excluded.tags, location=excluded.location, mature=excluded.mature, seen=excluded.seen, expires=excluded.expires`)
        .bind(id, (dcOfWorld(String(l.world ?? "")) || String(l.dc ?? "")).slice(0, 20), String(l.name ?? "").slice(0, 40), String(l.homeWorld ?? "").slice(0, 20),
          String(l.world ?? "").slice(0, 20), description, String(l.category ?? "").slice(0, 30),
          tag.kind, tag.section, tag.sub, tag.tags, tag.location, tag.mature, t, t + secs * 1000));
    }
    if (stmts.length) await env.DB.batch(stmts);
    if (Math.random() < 0.05) await env.DB.prepare("DELETE FROM pf WHERE expires < ?").bind(t - HOUR).run();
    return json({ ok: true, kept: stmts.length });
  }

  if (m === "GET" && path === "/pf/status") return json({ xivpf: await pullNote(env) });

  if (m === "GET" && path === "/pf") {
    throttle(`pfget:${ip}`, 60, 60_000);
    // the timer refreshes the feed every 2 minutes; if it's gone quiet, someone looking at the board starts one
    const last = await pullNote(env);
    const spent = last?.day === new Date(now()).toISOString().slice(0, 10) && Number(last?.wrote ?? 0) > FEED_WRITES;
    if (ctx && !spent && (!last || now() - Number(last.at ?? 0) > 3 * 60_000)) {
      await env.DB.prepare("INSERT INTO meta (key, value) VALUES ('xivpf', ?) ON CONFLICT(key) DO UPDATE SET value = excluded.value")
        .bind(JSON.stringify({ ...(last ?? {}), at: now(), starting: true })).run().catch(() => {});
      ctx.waitUntil(runPull(env));
    }
    const dc = (url.searchParams.get("dc") ?? "").trim().slice(0, 20);
    const where = ["expires > ?", "hidden = 0"];
    const args: unknown[] = [now()];
    if (dc) { where.push("lower(dc) = lower(?)"); args.push(dc); }
    const kind = url.searchParams.get("kind") ?? "";
    if (POST_KINDS.includes(kind)) { where.push("kind = ?"); args.push(kind); }
    const sec = url.searchParams.get("section") ?? "";
    if (POST_SECTIONS.includes(sec)) { where.push("section = ?"); args.push(sec); }
    const sub = url.searchParams.get("sub") ?? "";
    if (sub) { where.push("sub = ?"); args.push(sub); }
    const q = (url.searchParams.get("q") ?? "").trim().toLowerCase().slice(0, 40);
    if (q) { where.push("(lower(description) LIKE ? OR lower(tags) LIKE ? OR lower(name) LIKE ?)"); args.push(`%${q}%`, `%${q}%`, `%${q}%`); }
    const rows = await env.DB.prepare(`SELECT * FROM pf WHERE ${where.join(" AND ")} ORDER BY seen DESC LIMIT 1000`).bind(...args).all<Record<string, unknown>>();
    const once = new Set<string>();
    const unique = rows.results.filter((r) => {
      const k = `${String(r.name).toLowerCase()}|${String(r.home_world).toLowerCase()}|${String(r.description).slice(0, 60)}`;
      if (once.has(k)) return false;
      once.add(k);
      return true;
    }).slice(0, 300);   // every data centre fits
    return json({
      results: unique.map((r) => ({
        id: r.id, dc: r.dc, name: r.name, homeWorld: r.home_world, world: r.world, description: r.description, category: r.category,
        kind: r.kind, section: r.section, sub: r.sub, tags: r.tags, location: r.location, mature: r.mature === 1, seen: r.seen, expires: r.expires,
      })),
    });
  }

  // Public: the network directory. Characters with a card on, who haven't opted out. Whoever's playing now comes first
  // (In Character before Out), then everyone else, latest first.
  if (m === "GET" && path === "/directory") {
    throttle(`dir:${ip}`, 60, 60_000);
    const q = (url.searchParams.get("q") ?? "").trim().toLowerCase().slice(0, 40);
    const world = (url.searchParams.get("world") ?? "").trim().toLowerCase().slice(0, 20);
    const icOnly = url.searchParams.get("ic") === "1";
    const offset = Math.max(0, Math.min(1_000_000, Number(url.searchParams.get("offset") ?? 0) || 0));
    const where = ["ch.listed = 1", "ch.active_card IS NOT NULL"];
    const args: unknown[] = [];
    if (q) {
      where.push("ch.id IN (SELECT id FROM characters WHERE name_key LIKE ? OR shown LIKE ?)");
      args.push(`%${q}%`, `%${q}%`);
    }
    if (world) { where.push("lower(ch.world) = ?"); args.push(world); }
    const from = `FROM characters ch JOIN cards cd ON cd.id = ch.active_card AND cd.hidden = 0
       JOIN accounts acc ON acc.id = ch.account_id AND acc.banned = 0`;
    const cut = now() - ONLINE_MS;
    const page = async (extra: string, order: string, take: number, skip: number) => take <= 0 ? [] : (await env.DB.prepare(
      `SELECT ch.name, ch.world, ch.ic, ch.seen, ch.face, ch.updated, ch.currently,
              json_extract(cd.data_c, '$.title') AS title, json_extract(cd.data_c, '$.first') AS first,
              json_extract(cd.data_c, '$.last') AS last, json_extract(cd.data_c, '$.fullTitle') AS fullTitle,
              json_extract(cd.data_c, '$.race') AS race
       ${from} WHERE ${where.join(" AND ")} AND ${extra} ORDER BY ${order} LIMIT ? OFFSET ?`
    ).bind(...args, cut, take, skip).all<Record<string, unknown>>()).results;
    const want = DIRECTORY_PAGE + 1;
    const rows = await page(icOnly ? "ch.ic = 1 AND ch.seen > ?" : "ch.seen > ?", "ch.ic DESC, ch.updated DESC", want, offset);
    if (!icOnly && rows.length < want) {
      // past the last person online: carry on with those who aren't
      const on = rows.length > 0 || offset === 0 ? offset + rows.length
        : (await env.DB.prepare(`SELECT COUNT(*) AS n ${from} WHERE ${where.join(" AND ")} AND ch.seen > ?`).bind(...args, cut).first<{ n: number }>())?.n ?? 0;
      rows.push(...await page("ch.seen <= ?", "ch.seen DESC, ch.id DESC", want - rows.length, Math.max(0, offset - on)));
    }
    const list = rows.slice(0, DIRECTORY_PAGE).map((r) => ({
      name: r.name, world: r.world, ic: icNow(r), online: isOn(r.seen), face: r.face ?? "", updated: r.updated,
      display: `${r.first ?? ""} ${r.last ?? ""}`.trim() || r.name,   // First Last only; the title is on the card
      fullTitle: r.fullTitle ?? "", race: r.race ?? "",
      currently: String(r.currently ?? "").slice(0, 120),
    }));
    return json({ results: list, more: rows.length > DIRECTORY_PAGE, offset });
  }

  // RP Map: share where you are (opt-in, In Character only), stop sharing, and see who's where.
  if (m === "POST" && path === "/beat") return beat(req, env);
  if (m === "POST" && path === "/typing") return typing(req, env);
  if (m === "POST" && path === "/parked") return parked(req, env);
  if (path === "/map" || path.startsWith("/map/")) return mapRoutes(req, env, m, path, url);

  // Workshop: items, documents and quests people make; bags, gifts and stashes.
  if (/^\/(items|inventory|trades|stashes|carried)(\/|$)/.test(path)) {
    const r = await extendedRoutes(req, env, m, path, url);
    if (r) return r;
  }

  if (path === "/roles" || path.startsWith("/roles/")) {
    const r = await roleRoutes(req, env, m, path, url);
    if (r) return r;
  }

  if (path === "/quests" || path.startsWith("/quests/")) {
    const r = await questRoutes(req, env, m, path, url);
    if (r) return r;
  }

  if (path === "/crews" || path.startsWith("/crews/")) {
    const r = await crewRoutes(req, env, m, path);
    if (r) return r;
  }

  if (path === "/battles" || path.startsWith("/battles/")) {
    const r = await battleRoutes(req, env, m, path, url);
    if (r) return r;
  }

  // Public: someone's profile by name and world.
  if (m === "GET" && path === "/p") {
    const name = url.searchParams.get("name") ?? "";
    const world = url.searchParams.get("world") ?? "";
    const c = await env.DB.prepare("SELECT ch.* FROM characters ch JOIN accounts acc ON acc.id = ch.account_id AND acc.banned = 0 WHERE ch.name_key = ?")
      .bind(nameKey(name, world)).first<Record<string, unknown>>();
    if (!c) return json({ found: false }, 404);
    const card = c.active_card
      ? await env.DB.prepare("SELECT * FROM cards WHERE id = ? AND hidden = 0").bind(c.active_card).first<Record<string, unknown>>()
      : null;
    const teams = await env.DB.prepare(
      `SELECT t.id, t.name, t.kind, t.tag, t.wins, t.losses, t.draws, m.position, m.role FROM team_members m JOIN teams t ON t.id = m.team_id AND t.hidden = 0
       WHERE m.character_id = ? ORDER BY t.kind, t.name`).bind(c.id).all<Record<string, unknown>>();
    const pets = await env.DB.prepare("SELECT * FROM pets WHERE character_id = ? AND hidden = 0 ORDER BY created").bind(c.id).all<Record<string, unknown>>();
    let thanks: Record<string, unknown>[] = [];
    try {
      thanks = (await env.DB.prepare(
        `SELECT k.text, k.created, f.name AS from_name, f.world AS from_world FROM kudos k JOIN characters f ON f.id = k.from_char
         WHERE k.to_char = ? AND k.shown = 1 ORDER BY k.created DESC LIMIT 6`).bind(c.id).all<Record<string, unknown>>()).results;
    } catch { thanks = []; }
    let bonds: Record<string, unknown>[] = [];
    try { bonds = await bondsFor(env, c.id); } catch { bonds = []; }
    // the next match of any Blitzball team they're on
    let match: Record<string, unknown> | null = null;
    try {
      match = await env.DB.prepare(
        `SELECT mt.id, mt.starts, mt.place, mt.status, h.name AS home, coalesce(w.name, mt.away_name) AS away FROM matches mt JOIN teams h ON h.id = mt.home_team AND h.hidden = 0
         LEFT JOIN teams w ON w.id = mt.away_team JOIN team_members m ON m.team_id IN (mt.home_team, mt.away_team) AND m.character_id = ?
         WHERE mt.status IN ('planned','live') AND mt.starts > ? ORDER BY mt.starts LIMIT 1`).bind(c.id, now() - 3 * HOUR).first<Record<string, unknown>>();
    } catch { match = null; }
    const glow = await env.DB.prepare(`SELECT ${GLOW} AS glow FROM characters ch WHERE ch.id = ?`).bind(c.id).first<{ glow: string | null }>();
    return json({
      glow: glow?.glow ?? "",
      found: true, name: c.name, world: c.world, status: statusOut(c), card: card ? cardOut(card) : null, teams: teams.results, pets: pets.results.map(petOut),
      thanks: thanks.map((k) => ({ from: k.from_name, fromWorld: k.from_world, text: k.text, created: k.created })),
      bonds, match,
    });
  }

  // Public: version numbers for many characters at once (party, nearby players).
  if (m === "POST" && path === "/versions") {
    const b = await body<{ chars: { name: string; world: string }[] }>(req);
    const list = Array.isArray(b.chars) ? b.chars.slice(0, MAX_BATCH) : [];
    if (list.length === 0) return json({ results: [] });
    const keys = list.map((x) => nameKey(String(x.name ?? ""), String(x.world ?? "")));
    const marks = keys.map(() => "?").join(",");
    const rows = await env.DB.prepare(
      `SELECT ch.name_key, ch.v_status, ch.ic, ch.seen, ch.lfrp, ch.active_card, cd.v_c, cd.v_a, cd.v_m, ${GLOW} AS glow
       FROM characters ch LEFT JOIN cards cd ON cd.id = ch.active_card AND cd.hidden = 0
       JOIN accounts acc ON acc.id = ch.account_id AND acc.banned = 0
       WHERE ch.name_key IN (${marks})`
    ).bind(...keys).all<Record<string, unknown>>();
    const byKey = new Map(rows.results.map((r) => [r.name_key as string, r]));
    return json({
      results: keys.map((k) => {
        const r = byKey.get(k);
        return r
          ? { key: k, found: true, ic: r.ic, online: isOn(r.seen), lfrp: r.lfrp === 1, status: r.v_status, card: r.active_card, c: r.v_c ?? 0, a: r.v_a ?? 0, m: r.v_m ?? 0, glow: r.glow ?? "" }
          : { key: k, found: false };
      }),
    });
  }

  throw new HttpError(404, "Unknown endpoint.");
}

async function me(env: Env, account: string) {
  const chars = await env.DB.prepare("SELECT * FROM characters WHERE account_id = ? ORDER BY created").bind(account).all<Record<string, unknown>>();
  const cards = await env.DB.prepare("SELECT * FROM cards WHERE account_id = ? ORDER BY created").bind(account).all<Record<string, unknown>>();
  const pets = await env.DB.prepare("SELECT * FROM pets WHERE account_id = ? ORDER BY created").bind(account).all<Record<string, unknown>>();
  return {
    pets: pets.results.map(petOut),
    account,
    characters: chars.results.map((c) => ({
      id: c.id, name: c.name, world: c.world, lodestoneId: c.lodestone_id, activeCard: c.active_card, status: statusOut(c), listed: c.listed === 1,
    })),
    cards: cards.results.map((c) => cardOut(c)),
    admin: await isAdmin(env, account),
    owner: await isOwner(env, account),
  };
}

// ---------- applications ("I'm interested") ----------

async function applicationRoutes(req: Request, env: Env, m: string, postId: string, what: string): Promise<Response> {
  const account = await auth(req, env);
  const post = await env.DB.prepare("SELECT * FROM posts WHERE id = ? AND hidden = 0 AND expires > ?").bind(postId, now()).first<Record<string, unknown>>();
  if (!post) throw new HttpError(404, "That post has come down.");

  if (what === "apply" && m === "POST") {
    if (post.account_id === account) throw new HttpError(400, "That's your own post.");
    await limit(env, `apply:${account}`, 100, 24 * HOUR, "You've sent a lot today. Try again tomorrow.");
    const b = await body<{ characterId: number; message?: string }>(req);
    const ch = await ownCharacter(env, account, Number(b.characterId));
    const msg = str(b.message ?? "", 500, "message");
    const existing = await env.DB.prepare("SELECT id FROM applications WHERE post_id = ? AND character_id = ?").bind(post.id, ch.id).first<{ id: string }>();
    if (existing) {
      await env.DB.prepare("UPDATE applications SET message = ?, status = 'open', created = ? WHERE id = ?").bind(msg, now(), existing.id).run();
      return json({ ok: true, id: existing.id });
    }
    const id = randomToken(9);
    await env.DB.prepare("INSERT INTO applications (id, post_id, account_id, character_id, message, status, created) VALUES (?,?,?,?,?, 'open', ?)")
      .bind(id, post.id, account, ch.id, msg, now()).run();
    return json({ ok: true, id });
  }

  if (what === "apply" && m === "DELETE") {
    await env.DB.prepare("DELETE FROM applications WHERE post_id = ? AND account_id = ?").bind(post.id, account).run();
    return json({ ok: true });
  }

  if (what === "applications" && m === "GET") {
    if (post.account_id !== account) throw new HttpError(403, "Only the poster sees who's interested.");
    const rows = await env.DB.prepare(
      `SELECT ap.id, ap.message, ap.status, ap.created, ch.name, ch.world, ch.face, ch.ic, ch.seen
       FROM applications ap JOIN characters ch ON ch.id = ap.character_id
       JOIN accounts acc ON acc.id = ap.account_id AND acc.banned = 0
       WHERE ap.post_id = ? ORDER BY ap.status = 'open' DESC, ap.created DESC LIMIT 200`).bind(post.id).all<Record<string, unknown>>();
    return json({ results: rows.results.map((r) => ({ ...r, ic: icNow(r), seen: undefined, face: r.face ?? "" })) });
  }
  throw new HttpError(404, "Not found.");
}

async function decideApplication(req: Request, env: Env, m: string, id: string): Promise<Response> {
  if (m !== "POST") throw new HttpError(404, "Not found.");
  const account = await auth(req, env);
  const a = await env.DB.prepare(
    "SELECT ap.*, p.account_id AS owner, p.team_id FROM applications ap JOIN posts p ON p.id = ap.post_id WHERE ap.id = ?").bind(id).first<Record<string, unknown>>();
  if (!a || a.owner !== account) throw new HttpError(404, "Application not found.");
  const b = await body<{ status: string; position?: string }>(req);
  if (!["accepted", "declined", "open"].includes(b.status)) throw new HttpError(400, "Accept or decline.");
  await env.DB.prepare("UPDATE applications SET status = ? WHERE id = ?").bind(b.status, id).run();
  let drafted = false;
  if (b.status === "accepted" && a.team_id) {
    const n = await env.DB.prepare("SELECT COUNT(*) AS n FROM team_members WHERE team_id = ?").bind(a.team_id).first<{ n: number }>();
    if ((n?.n ?? 0) >= MAX_ROSTER) throw new HttpError(400, `A roster holds up to ${MAX_ROSTER}.`);
    await env.DB.prepare("INSERT OR IGNORE INTO team_members (team_id, character_id, position, role, joined) VALUES (?,?,?, 'member', ?)")
      .bind(a.team_id, a.character_id, position(b.position), now()).run();
    drafted = true;
  }
  return json({ ok: true, drafted });
}

async function myApplications(req: Request, env: Env): Promise<Response> {
  const account = await auth(req, env);
  const rows = await env.DB.prepare(
    `SELECT ap.id, ap.post_id AS postId, ap.status, ap.message, ap.created, p.title, p.kind, ch.name AS asName
     FROM applications ap JOIN posts p ON p.id = ap.post_id JOIN characters ch ON ch.id = ap.character_id
     WHERE ap.account_id = ? ORDER BY ap.created DESC LIMIT 100`).bind(account).all<Record<string, unknown>>();
  return json({ results: rows.results });
}

// ---------- teams ----------

const MAX_TEAMS = 25;        // teams one account can own
const MAX_ROSTER = 512;   // a full Free Company
const POSITIONS = ["", "LF", "RF", "MF", "LD", "RD", "GK", "Sub", "Coach"];
const position = (v: unknown) => (POSITIONS.includes(String(v ?? "")) ? String(v ?? "") : "");
const hexColor = (v: unknown, d: string) => (/^#?[0-9a-fA-F]{6}$/.test(String(v ?? "")) ? `#${String(v).replace("#", "")}` : d);   // the plugin's picker leaves the # off
// what sort of Free Company it is (the plugin's TeamLabels.Types)
const FC_TYPES = ["adventurers", "mercenaries", "hunters", "military", "knights", "resistance", "merchants", "tavern", "performers", "crime", "investigators", "explorers", "pirates",
  "scholars", "research", "occult", "healers", "sanctuary", "faith", "noble", "clan", "social", "other"];
const fcType = (v: unknown) => (FC_TYPES.includes(String(v ?? "")) ? String(v) : "");

type Rank = { id: number; name: string };
type PageInfo = { base: string; hours: string; join: string; known: string; ooc: string; link: string; adult: boolean; emblem: boolean; ranks: Rank[] };
const NO_PAGE: PageInfo = { base: "", hours: "", join: "", known: "", ooc: "", link: "", adult: false, emblem: false, ranks: [] };

function pageOf(t: Record<string, unknown>): PageInfo {
  try { return { ...NO_PAGE, ...JSON.parse(String(t.page ?? "{}")) }; } catch { return NO_PAGE; }
}

/** What a group says about itself beyond the basics. An older plugin doesn't send any of it: then nothing changes. */
function pageFields(b: Record<string, unknown>, old: PageInfo): PageInfo {
  if (b.ranks === undefined && b.base === undefined) return old;
  const ranks: Rank[] = [];
  for (const r of (Array.isArray(b.ranks) ? b.ranks : []) as Record<string, unknown>[]) {
    const id = Math.floor(Number(r?.id) || 0), name = String(r?.name ?? "").trim().slice(0, 24);
    if (id > 0 && id < 1e6 && name && !ranks.some((x) => x.id === id)) ranks.push({ id, name });
    if (ranks.length >= 16) break;
  }
  const link = str(b.link ?? "", 200, "link").trim();
  if (link && !/^https:\/\/[^\s]+\.[^\s]+$/.test(link)) throw new HttpError(400, "The link should start with https://");
  return {
    base: str(b.base ?? "", 80, "base").trim(), hours: str(b.hours ?? "", 100, "hours").trim(), join: str(b.join ?? "", 600, "joining").trim(),
    known: str(b.known ?? "", 800, "rumours").trim(), ooc: str(b.ooc ?? "", 800, "OOC notes").trim(), link,
    adult: b.adult === true, emblem: b.emblem === true, ranks,
  };
}

function teamOut(t: Record<string, unknown>, mine = false, brief = false) {
  const p = pageOf(t);
  let crest: string[] = [];
  try { crest = JSON.parse(String(t.crest ?? "[]")); } catch { crest = []; }
  return {
    logo: t.logo ? `/img/${t.logo}` : "", banner: t.banner ? `/img/${t.banner}` : "", crest, crestAt: Number(t.crest_at ?? 0),
    ...p, ...(brief ? { join: "", known: "", ooc: "", ranks: [] } : {}), invited: Number(t.invited ?? 0) > 0, waiting: Number(t.waiting ?? 0),
    id: t.id, kind: t.kind, focus: t.focus ?? "", focus2: t.focus2 ?? "", focusOther: t.focus_other ?? "", parentId: t.parent_id ?? null, parentName: t.parent_name ?? "", name: t.name, tag: t.tag, world: t.world,
    motto: t.motto, about: brief ? "" : t.about, color1: t.color1, color2: t.color2, icon: t.icon, recruiting: t.recruiting === 1,
    wins: t.wins, losses: t.losses, draws: t.draws, members: Number(t.members ?? 0), mine,
  };
}

const TEAM_SELECT = `SELECT t.*, pt.name AS parent_name, (SELECT COUNT(*) FROM team_members m WHERE m.team_id = t.id) AS members
  FROM teams t LEFT JOIN teams pt ON pt.id = t.parent_id JOIN accounts acc ON acc.id = t.account_id AND acc.banned = 0`;

async function teamFields(env: Env, account: string, b: Record<string, unknown>) {
  const kind = b.kind === "blitzball" ? "blitzball" : "fc";
  const name = str(b.name, 40, "name").trim();
  if (name.length < 2) throw new HttpError(400, "Give the team a name.");
  let parent: string | null = typeof b.parentId === "string" && b.parentId ? b.parentId : null;
  if (kind === "fc") parent = null;
  if (parent) {
    const pt = await env.DB.prepare("SELECT kind, account_id FROM teams WHERE id = ?").bind(parent).first<Record<string, unknown>>();
    if (!pt || pt.kind !== "fc" || pt.account_id !== account) throw new HttpError(400, "A Blitzball team can only sit under an FC you run.");
  }
  const n = (v: unknown) => Math.max(0, Math.min(9999, Math.floor(Number(v ?? 0) || 0)));
  return {
    kind, name, parent,
    focus: kind === "fc" ? fcType(b.focus) : "",
    focus2: kind === "fc" && b.focus2 !== b.focus ? fcType(b.focus2) : "",
    focusOther: kind === "fc" ? str(b.focusOther ?? "", 30, "type").trim() : "",
    tag: str(b.tag ?? "", 5, "tag").trim(),
    world: str(b.world ?? "", 20, "world").trim(),
    motto: str(b.motto ?? "", 120, "motto"),
    about: str(b.about ?? "", 4000, "about"),
    color1: hexColor(b.color1, "#3aa0ff"),
    color2: hexColor(b.color2, "#ffc23a"),
    icon: Math.max(0, Math.min(999999, Math.floor(Number(b.icon ?? 0) || 0))),
    recruiting: b.recruiting ? 1 : 0,
    wins: n(b.wins), losses: n(b.losses), draws: n(b.draws),
  };
}

async function teamDetail(env: Env, id: string, account: string | null) {
  const t = await env.DB.prepare(`${TEAM_SELECT} WHERE t.id = ? AND t.hidden = 0`).bind(id).first<Record<string, unknown>>();
  if (!t) throw new HttpError(404, "Team not found.");
  const roster = await env.DB.prepare(
    `SELECT m.character_id AS id, m.position, m.role, m.joined, ch.name, ch.world, ch.ic, ch.seen, ch.face, ch.account_id, m.rank, m.title,
            trim(coalesce(json_extract(cd.data_c, '$.first'), '') || ' ' || coalesce(json_extract(cd.data_c, '$.last'), '')) AS display
     FROM team_members m JOIN characters ch ON ch.id = m.character_id
     JOIN accounts acc ON acc.id = ch.account_id AND acc.banned = 0
     LEFT JOIN cards cd ON cd.id = ch.active_card AND cd.hidden = 0
     WHERE m.team_id = ? ORDER BY m.role = 'captain' DESC, m.position = '' , m.position, ch.name`).bind(id).all<Record<string, unknown>>();
  const subs = await env.DB.prepare(`${TEAM_SELECT} WHERE t.parent_id = ? AND t.hidden = 0 ORDER BY t.name`).bind(id).all<Record<string, unknown>>();
  const mine = account !== null && t.account_id === account;
  const lead = mine || (account !== null && roster.results.some((r) => r.account_id === account && r.role === "captain"));
  // who's asking and who's been invited: the group's leads see all of it, everyone else only their own
  const asks = account === null ? [] : (await env.DB.prepare(
    `SELECT a.character_id AS id, a.kind, a.message, a.created, ch.name, ch.world, ch.seen, ch.account_id,
            trim(coalesce(json_extract(cd.data_c, '$.first'), '') || ' ' || coalesce(json_extract(cd.data_c, '$.last'), '')) AS display
     FROM team_asks a JOIN characters ch ON ch.id = a.character_id LEFT JOIN cards cd ON cd.id = ch.active_card AND cd.hidden = 0
     WHERE a.team_id = ? AND a.kind IN ('ask', 'invite') ${lead ? "" : "AND ch.account_id = ?"} ORDER BY a.created LIMIT 200`)
    .bind(...(lead ? [id] : [id, account])).all<Record<string, unknown>>()).results;
  const posts = await env.DB.prepare(`${POST_SELECT} WHERE p.team_id = ? AND p.hidden = 0 AND p.expires > ? ORDER BY p.starts IS NULL, p.starts, p.bumped DESC LIMIT 20`)
    .bind(id, now()).all<Record<string, unknown>>();
  return {
    ...teamOut(t, mine),
    lead,
    asks: asks.map((a) => ({ id: a.id, kind: a.kind, message: a.message, created: a.created, name: a.name, world: a.world, display: a.display || a.name, online: isOn(a.seen), me: a.account_id === account })),
    posts: posts.results.map((p) => postOut(p, account !== null && p.account_id === account)),
    roster: roster.results.map((r) => ({
      id: r.id, name: r.name, world: r.world, ic: icNow(r), online: isOn(r.seen), face: r.face ?? "", position: r.position, role: r.role, joined: r.joined, rank: Number(r.rank ?? 0), title: r.title ?? "", display: r.display || r.name,
      me: account !== null && r.account_id === account,
    })),
    subTeams: subs.results.map((x) => teamOut(x, false, true)),
  };
}


async function teamRoutes(req: Request, env: Env, m: string, path: string, url: URL): Promise<Response> {
  // list
  if (m === "GET" && path === "/teams") {
    const q = (url.searchParams.get("q") ?? "").trim().toLowerCase().slice(0, 40);
    const kind = url.searchParams.get("kind") ?? "";
    const world = (url.searchParams.get("world") ?? "").trim().toLowerCase().slice(0, 20);
    const offset = Math.max(0, Math.min(1_000_000, Number(url.searchParams.get("offset") ?? 0) || 0));
    const account = await optionalAuth(req, env);
    const where = ["t.hidden = 0"];
    const args: unknown[] = [];
    if (kind === "fc" || kind === "blitzball") { where.push("t.kind = ?"); args.push(kind); }
    const focus = fcType(url.searchParams.get("focus"));
    if (focus) { where.push("(t.focus = ? OR t.focus2 = ?)"); args.push(focus, focus); }
    if (url.searchParams.get("recruiting") === "1") where.push("t.recruiting = 1");
    if (world) { where.push("lower(t.world) = ?"); args.push(world); }
    if (q) { where.push("(lower(t.name) LIKE ? OR lower(t.tag) LIKE ?)"); args.push(`%${q}%`, `%${q}%`); }
    if (url.searchParams.get("mine") === "1") {
      if (!account) throw new HttpError(401, "Not signed in.");
      where.push("(t.account_id = ? OR t.id IN (SELECT m.team_id FROM team_members m JOIN characters c ON c.id = m.character_id WHERE c.account_id = ?))");
      where[where.length - 1] = where[where.length - 1].replace(/\)$/, " OR t.id IN (SELECT a.team_id FROM team_asks a JOIN characters c ON c.id = a.character_id WHERE c.account_id = ? AND a.kind = 'invite'))");
      args.push(account, account, account);
    }
    // your own list also says where you're invited, and how many people are waiting on you
    const extra = url.searchParams.get("mine") === "1" && account
      ? TEAM_SELECT.replace("SELECT t.*,", `SELECT t.*, (SELECT COUNT(*) FROM team_asks a JOIN characters c ON c.id = a.character_id WHERE a.team_id = t.id AND a.kind = 'invite' AND c.account_id = '${account.replace(/[^A-Za-z0-9_-]/g, "")}') AS invited,
          (SELECT COUNT(*) FROM team_asks a WHERE a.team_id = t.id AND a.kind = 'ask' AND (t.account_id = '${account.replace(/[^A-Za-z0-9_-]/g, "")}' OR EXISTS (SELECT 1 FROM team_members m JOIN characters c ON c.id = m.character_id WHERE m.team_id = t.id AND m.role = 'captain' AND c.account_id = '${account.replace(/[^A-Za-z0-9_-]/g, "")}'))) AS waiting,`)
      : TEAM_SELECT;
    const rows = await env.DB.prepare(`${extra} WHERE ${where.join(" AND ")} ORDER BY t.recruiting DESC, t.updated DESC LIMIT ? OFFSET ?`)
      .bind(...args, 51, offset).all<Record<string, unknown>>();
    return json({ results: rows.results.slice(0, 50).map((t) => teamOut(t, account !== null && t.account_id === account, true)), more: rows.results.length > 50, offset });
  }

  // create
  if (m === "POST" && path === "/teams") {
    const account = await auth(req, env);
    await limit(env, `teams:${account}`, 25, 24 * HOUR, "You've made a lot of FC and team pages today. Try again tomorrow.");
    const b = await body<Record<string, unknown>>(req);
    const owned = await env.DB.prepare("SELECT COUNT(*) AS n FROM teams WHERE account_id = ?").bind(account).first<{ n: number }>();
    if ((owned?.n ?? 0) >= MAX_TEAMS) throw new HttpError(400, `You can run up to ${MAX_TEAMS} FC and team pages.`);
    const f = await teamFields(env, account, b);
    const captain = b.captainId !== undefined ? await ownCharacter(env, account, Number(b.captainId)) : null;
    const id = randomToken(9);
    const t = now();
    await env.DB.prepare(`INSERT INTO teams (id, account_id, kind, focus, focus2, focus_other, parent_id, name, tag, world, motto, about, color1, color2, icon, recruiting, wins, losses, draws, created, updated)
      VALUES (?,?,?,?,?,?,?,?,?,?,?,?,?,?,?,?,?,?,?,?,?)`)
      .bind(id, account, f.kind, f.focus, f.focus2, f.focusOther, f.parent, f.name, f.tag, f.world || String(captain?.world ?? ""), f.motto, f.about, f.color1, f.color2, f.icon, f.recruiting, f.wins, f.losses, f.draws, t, t).run();
    if (captain)
      await env.DB.prepare("INSERT INTO team_members (team_id, character_id, position, role, joined) VALUES (?,?, '', 'captain', ?)").bind(id, captain.id, t).run();
    await env.DB.prepare("UPDATE teams SET page = ? WHERE id = ?").bind(JSON.stringify(pageFields(b, NO_PAGE)), id).run();
    if (captain && f.kind === "fc") await readCrest(env, id, captain).catch(() => {});   // the Lodestone being slow mustn't stop the page being made
    return json(await teamDetail(env, id, account));
  }

  const gm = path.match(/^\/teams\/([A-Za-z0-9_-]{6,40})\/(picture|crest|asks|invites)(?:\/(\d+))?$/);
  if (gm) return groupRoutes(req, env, m, url, gm[1], gm[2], gm[3] ? Number(gm[3]) : 0);

  const tm = path.match(/^\/teams\/([A-Za-z0-9_-]{6,40})(?:\/members\/(\d+))?$/);
  if (!tm) throw new HttpError(404, "Not found.");
  const id = tm[1];

  if (m === "GET" && !tm[2]) return json(await teamDetail(env, id, await optionalAuth(req, env)));

  const account = await auth(req, env);
  const team = await env.DB.prepare("SELECT * FROM teams WHERE id = ?").bind(id).first<Record<string, unknown>>();
  if (!team) throw new HttpError(404, "Team not found.");
  const owner = team.account_id === account;

  if (!tm[2]) {
    if (!owner) throw new HttpError(403, "Only the team's owner can change it.");
    if (m === "PUT") {
      const b = await body<Record<string, unknown>>(req);
      const f = await teamFields(env, account, b);
      if (f.parent === id) throw new HttpError(400, "A team can't sit under itself.");
      await env.DB.prepare(`UPDATE teams SET kind=?, focus=?, focus2=?, focus_other=?, parent_id=?, name=?, tag=?, world=?, motto=?, about=?, color1=?, color2=?, icon=?, recruiting=?, wins=?, losses=?, draws=?, page=?, updated=? WHERE id=?`)
        .bind(f.kind, f.focus, f.focus2, f.focusOther, f.parent, f.name, f.tag, f.world || String(team.world), f.motto, f.about, f.color1, f.color2, f.icon, f.recruiting, f.wins, f.losses, f.draws, JSON.stringify(pageFields(b, pageOf(team))), now(), id).run();
      return json(await teamDetail(env, id, account));
    }
    if (m === "DELETE") {
      if (env.IMAGES) for (const k of [team.logo, team.banner]) if (k) await env.IMAGES.delete(String(k));
      await env.DB.batch([
        env.DB.prepare("DELETE FROM team_asks WHERE team_id = ?").bind(id),
        env.DB.prepare("UPDATE teams SET parent_id = NULL WHERE parent_id = ?").bind(id),
        env.DB.prepare("UPDATE posts SET team_id = NULL WHERE team_id = ?").bind(id),
        env.DB.prepare("DELETE FROM team_members WHERE team_id = ?").bind(id),
        env.DB.prepare("DELETE FROM matches WHERE home_team = ? AND status <> 'done'").bind(id),
        env.DB.prepare("UPDATE matches SET away_team = NULL WHERE away_team = ?").bind(id),
        env.DB.prepare("UPDATE spheres SET audience = 'bonds', team_id = '' WHERE team_id = ?").bind(id),
        env.DB.prepare("DELETE FROM teams WHERE id = ?").bind(id),
      ]);
      return json({ ok: true });
    }
    throw new HttpError(404, "Not found.");
  }

  // one roster spot
  const charId = Number(tm[2]);
  const member = await env.DB.prepare(
    "SELECT m.*, ch.account_id FROM team_members m JOIN characters ch ON ch.id = m.character_id WHERE m.team_id = ? AND m.character_id = ?")
    .bind(id, charId).first<Record<string, unknown>>();
  if (m === "PUT") {
    if (!member) throw new HttpError(404, "Not on this roster.");
    const lead = owner || await leads(env, id, account);
    const self = member.account_id === account;
    if (!lead && !self) throw new HttpError(403, "Only the people running it can change this.");
    const b = await body<{ position?: string; role?: string; rank?: number; title?: string }>(req);
    // you can say what you do yourself; rank and position come from whoever runs it, and only the owner picks who that is
    const ranks = pageOf(team).ranks;
    const rank = lead && b.rank !== undefined ? (ranks.some((r) => r.id === Number(b.rank)) ? Number(b.rank) : 0) : Number(member.rank ?? 0);
    const title = b.title !== undefined ? str(b.title, 40, "title").trim() : String(member.title ?? "");
    const role = owner && b.role !== undefined ? (b.role === "captain" ? "captain" : "member") : String(member.role);
    await env.DB.prepare("UPDATE team_members SET position = ?, role = ?, rank = ?, title = ? WHERE team_id = ? AND character_id = ?")
      .bind(lead ? position(b.position ?? member.position) : position(member.position), role, rank, title, id, charId).run();
    return json(await teamDetail(env, id, account));
  }
  if (m === "DELETE") {
    if (!member) throw new HttpError(404, "Not on this roster.");
    if (!owner && member.account_id !== account && !(member.role !== "captain" && await leads(env, id, account)))
      throw new HttpError(403, "You can only take yourself off a roster.");
    await env.DB.prepare("DELETE FROM team_members WHERE team_id = ? AND character_id = ?").bind(id, charId).run();
    return json({ ok: true });
  }
  if (m === "POST") {
    // the owner adds one of their own characters (anyone else joins through a post)
    if (!owner) throw new HttpError(403, "Join a team by answering one of its posts.");
    const ch = await ownCharacter(env, account, charId);
    await env.DB.prepare("INSERT OR IGNORE INTO team_members (team_id, character_id, position, role, joined) VALUES (?,?, '', 'member', ?)").bind(id, ch.id, now()).run();
    return json(await teamDetail(env, id, account));
  }
  throw new HttpError(404, "Not found.");
}

// ---------- a group's pictures, crest and who's in it ----------

/** Runs it: on the roster as a lead (or captain). The owner is checked separately. */
async function leads(env: Env, team: string, account: string): Promise<boolean> {
  return (await env.DB.prepare("SELECT 1 AS ok FROM team_members m JOIN characters c ON c.id = m.character_id WHERE m.team_id = ? AND m.role = 'captain' AND c.account_id = ? LIMIT 1")
    .bind(team, account).first()) !== null;
}

/** Reads the crest off a character's Lodestone page. */
async function readCrest(env: Env, team: string, c: Record<string, unknown>) {
  const crest = env.DEV_SKIP_LODESTONE === "1" ? [] : lodestoneCrest(await lodestonePage(String(c.lodestone_id)));
  await env.DB.prepare("UPDATE teams SET crest = ?, crest_at = ? WHERE id = ?").bind(JSON.stringify(crest), now(), team).run();
}

async function addMember(env: Env, team: string, character: number) {
  const n = await env.DB.prepare("SELECT COUNT(*) AS n FROM team_members WHERE team_id = ?").bind(team).first<{ n: number }>();
  if ((n?.n ?? 0) >= MAX_ROSTER) throw new HttpError(400, `A roster holds up to ${MAX_ROSTER}.`);
  await env.DB.batch([
    env.DB.prepare("INSERT OR IGNORE INTO team_members (team_id, character_id, position, role, joined) VALUES (?,?, '', 'member', ?)").bind(team, character, now()),
    env.DB.prepare("DELETE FROM team_asks WHERE team_id = ? AND character_id = ?").bind(team, character),
  ]);
}

/** A whole Free Company at once: everyone on the list who's on Commsphere and hasn't an answer standing already. */
async function inviteMany(env: Env, id: string, account: number | string, people: { name: string; world: string }[]): Promise<Response> {
  await limit(env, `invitemany:${account}`, 10, 24 * HOUR, "You've invited everyone a few times today. Try again tomorrow.");
  const keys = [...new Set(people.slice(0, MAX_ROSTER).map((p) => nameKey(String(p?.name ?? ""), String(p?.world ?? ""))))];
  let sent = 0;
  const t = now();
  for (let i = 0; i < keys.length; i += 50) {
    const part = keys.slice(i, i + 50);
    const rows = await env.DB.prepare(
      `SELECT ch.id, ch.account_id, k.kind, k.created FROM characters ch JOIN accounts a ON a.id = ch.account_id AND a.banned = 0
       LEFT JOIN team_asks k ON k.team_id = ? AND k.character_id = ch.id
       WHERE ch.name_key IN (${part.map(() => "?").join(",")}) AND NOT EXISTS (SELECT 1 FROM team_members m WHERE m.team_id = ? AND m.character_id = ch.id)`)
      .bind(id, ...part, id).all<Record<string, unknown>>();
    const put = [];
    for (const r of rows.results) {
      if (r.kind === "ask" || r.account_id === account) { await addMember(env, id, Number(r.id)); sent++; continue; }   // they asked already, or it's your own
      if (r.kind === "invite" || (r.kind === "refused" && Number(r.created) > t - 30 * DAY)) continue;
      put.push(env.DB.prepare("INSERT INTO team_asks (team_id, character_id, kind, message, created) VALUES (?,?,'invite','',?) ON CONFLICT(team_id, character_id) DO UPDATE SET kind='invite', message='', created=excluded.created")
        .bind(id, r.id, t));
    }
    if (put.length) await env.DB.batch(put);
    sent += put.length;
  }
  return json({ ...(await teamDetail(env, id, String(account))), sent });
}

async function groupRoutes(req: Request, env: Env, m: string, url: URL, id: string, what: string, charId: number): Promise<Response> {
  const account = await auth(req, env);
  const team = await env.DB.prepare("SELECT * FROM teams WHERE id = ? AND hidden = 0").bind(id).first<Record<string, unknown>>();
  if (!team) throw new HttpError(404, "Team not found.");
  const owner = team.account_id === account;
  const detail = async () => json(await teamDetail(env, id, account));

  if (what === "picture") {
    if (!owner) throw new HttpError(403, "Only the page's owner can change its pictures.");
    if (!env.IMAGES) throw new HttpError(503, "Picture uploads aren't switched on for this server yet.");
    const col = url.searchParams.get("kind") === "banner" ? "banner" : "logo";
    if (m === "DELETE") {
      if (team[col]) await env.IMAGES.delete(String(team[col]));
      await env.DB.prepare(`UPDATE teams SET ${col} = '', updated = ? WHERE id = ?`).bind(now(), id).run();
      return detail();
    }
    if (m !== "POST") throw new HttpError(404, "Not found.");
    throttle(`pic:${account}`, 4, 60_000);
    await limit(env, `pic:${account}`, 60, 24 * HOUR, "You've uploaded a lot of pictures today. Try again tomorrow.");
    const bytes = new Uint8Array(await req.arrayBuffer());
    if (bytes.length < 100) throw new HttpError(400, "That picture is empty.");
    if (bytes.length > MAX_PICTURE) throw new HttpError(413, "That picture is too big (1 MB at most).");
    const type = sniffImage(bytes);
    if (!type) throw new HttpError(400, "Only JPEG, PNG or WebP pictures.");
    const key = `pic/${randomToken(12)}.${type.ext}`;
    await env.IMAGES.put(key, bytes, { httpMetadata: { contentType: type.mime } });
    if (team[col]) await env.IMAGES.delete(String(team[col]));
    await env.DB.prepare(`UPDATE teams SET ${col} = ?, updated = ? WHERE id = ?`).bind(key, now(), id).run();
    return detail();
  }

  // read the crest again (from the owner's character on the roster: whoever leads it, else any of theirs)
  if (what === "crest" && m === "POST") {
    if (!owner) throw new HttpError(403, "Only the page's owner can do that.");
    throttle(`crest:${account}`, 6, 60_000);
    const c = await env.DB.prepare("SELECT c.* FROM team_members m JOIN characters c ON c.id = m.character_id WHERE m.team_id = ? AND c.account_id = ? ORDER BY m.role = 'captain' DESC, m.joined LIMIT 1")
      .bind(id, account).first<Record<string, unknown>>();
    if (!c) throw new HttpError(400, "Add one of your characters to it first: the crest comes from their Free Company.");
    await readCrest(env, id, c);
    return detail();
  }

  const lead = owner || await leads(env, id, account);
  const on = async (cid: number) => (await env.DB.prepare("SELECT 1 AS ok FROM team_members WHERE team_id = ? AND character_id = ?").bind(id, cid).first()) !== null;
  const row = async (cid: number) => await env.DB.prepare("SELECT * FROM team_asks WHERE team_id = ? AND character_id = ?").bind(id, cid).first<Record<string, unknown>>();
  const put = async (cid: number, kind: string, message: string) => {
    await env.DB.prepare("INSERT INTO team_asks (team_id, character_id, kind, message, created) VALUES (?,?,?,?,?) ON CONFLICT(team_id, character_id) DO UPDATE SET kind=excluded.kind, message=excluded.message, created=excluded.created")
      .bind(id, cid, kind, message, now()).run();
  };

  // ask to join
  if (what === "asks" && m === "POST" && !charId) {
    const b = await body<{ characterId: number; message?: string }>(req);
    const c = await ownCharacter(env, account, Number(b.characterId));
    const cid = Number(c.id);
    if (await on(cid)) throw new HttpError(400, "You're already on the roster.");
    const had = await row(cid);
    if (had?.kind === "invite" || owner) { await addMember(env, id, cid); return detail(); }
    if (had?.kind === "declined" && Number(had.created) > now() - 7 * DAY) throw new HttpError(400, "They said no recently. You can ask again in a few days.");
    await limit(env, `asks:${account}`, 30, 24 * HOUR, "You've asked a lot of groups today. Try again tomorrow.");
    await put(cid, "ask", str(b.message ?? "", 200, "message").trim());
    return detail();
  }

  // invite someone who's on Commsphere
  if (what === "invites" && m === "POST") {
    if (!lead) throw new HttpError(403, "Only the people running it can invite.");
    const b = await body<{ name: string; world: string; people?: { name: string; world: string }[] }>(req);
    if (Array.isArray(b.people)) return inviteMany(env, id, account, b.people);
    const c = await env.DB.prepare("SELECT ch.id, ch.name, ch.account_id FROM characters ch JOIN accounts a ON a.id = ch.account_id AND a.banned = 0 WHERE ch.name_key = ?")
      .bind(nameKey(String(b.name ?? ""), String(b.world ?? ""))).first<Record<string, unknown>>();
    if (!c) throw new HttpError(404, "They're not on Commsphere. They need the plugin and a signed-in character first.");
    const cid = Number(c.id);
    if (await on(cid)) throw new HttpError(400, `${c.name} is already on the roster.`);
    const had = await row(cid);
    if (had?.kind === "ask" || c.account_id === account) { await addMember(env, id, cid); return detail(); }
    if (had?.kind === "refused" && Number(had.created) > now() - 30 * DAY) throw new HttpError(400, `${c.name} said no to an invite recently.`);
    await limit(env, `invites:${account}`, 200, 24 * HOUR, "That's a lot of invites for one day. Try again tomorrow.");
    await put(cid, "invite", "");
    return detail();
  }

  // answer one, or take it back
  if (what === "asks" && charId) {
    const had = await row(charId);
    if (!had || (had.kind !== "ask" && had.kind !== "invite")) throw new HttpError(404, "That's been answered already.");
    const theirs = (await env.DB.prepare("SELECT 1 AS ok FROM characters WHERE id = ? AND account_id = ?").bind(charId, account).first()) !== null;
    if (m === "DELETE") {
      if (had.kind === "ask" ? !theirs : !lead) throw new HttpError(403, "That isn't yours to take back.");
      await env.DB.prepare("DELETE FROM team_asks WHERE team_id = ? AND character_id = ?").bind(id, charId).run();
      return detail();
    }
    if (m === "POST") {
      if (had.kind === "ask" ? !lead : !theirs) throw new HttpError(403, "That isn't yours to answer.");
      const b = await body<{ accept: boolean }>(req);
      if (b.accept === true) await addMember(env, id, charId);
      else await put(charId, had.kind === "ask" ? "declined" : "refused", "");
      return detail();
    }
  }
  throw new HttpError(404, "Not found.");
}

// ---------- moderation ----------

async function adminRoutes(req: Request, env: Env, m: string, path: string, url: URL): Promise<Response> {
  const admin = await requireAdmin(req, env);

  if (m === "GET" && path === "/admin/reports") {
    const status = url.searchParams.get("status") === "closed" ? "closed" : "open";
    const rows = await env.DB.prepare(
      `SELECT r.*, ch.id AS char_id, ch.name, ch.world, ch.account_id AS target_account, acc.banned, ch.picture, ch.picture_hidden
       FROM reports r LEFT JOIN characters ch ON ch.name_key = r.name_key LEFT JOIN accounts acc ON acc.id = ch.account_id
       WHERE r.status = ? ORDER BY r.created DESC LIMIT 200`).bind(status).all<Record<string, unknown>>();
    const out = [];
    for (const r of rows.results) {
      const target = String(r.card_id ?? "");
      let what = "character", title = "", hidden = false, targetId = "", cardPicture = "", cardIcon = "", cardPictureHidden = false;
      if (target.startsWith("post:")) {
        targetId = target.slice(5); what = "post";
        const p = await env.DB.prepare("SELECT title, hidden FROM posts WHERE id = ?").bind(targetId).first<Record<string, unknown>>();
        title = String(p?.title ?? "(post is gone)"); hidden = p?.hidden === 1;
      } else if (target.startsWith("pf:")) {
        targetId = target.slice(3); what = "pf";
        const p = await env.DB.prepare("SELECT description, hidden FROM pf WHERE id = ?").bind(Number(targetId)).first<Record<string, unknown>>();
        title = String(p?.description ?? "(listing has expired)").slice(0, 80); hidden = p?.hidden === 1;
      } else if (target.startsWith("item:") || target.startsWith("stash:")) {
        what = target.startsWith("item:") ? "item" : "stash"; targetId = target.slice(what.length + 1);
        const t = await env.DB.prepare(`SELECT name, hidden FROM ${what === "item" ? "items" : "stashes"} WHERE id = ?`).bind(targetId).first<Record<string, unknown>>();
        title = String(t?.name ?? `(${what} is gone)`); hidden = t?.hidden === 1;
      } else if (target.startsWith("sphere:")) {
        targetId = target.slice(7); what = "sphere";
        const t = await env.DB.prepare("SELECT title, lines, hidden FROM spheres WHERE id = ?").bind(targetId).first<Record<string, unknown>>();
        let first = ""; try { first = String(JSON.parse(String(t?.lines ?? "[]"))[0]?.text ?? ""); } catch { first = ""; }
        title = t ? `${t.title}: ${first}`.slice(0, 120) : "(sphere is gone)"; hidden = t?.hidden === 1;
      } else if (target.startsWith("team:")) {
        targetId = target.slice(5); what = "team";
        const t = await env.DB.prepare("SELECT name, hidden FROM teams WHERE id = ?").bind(targetId).first<Record<string, unknown>>();
        title = String(t?.name ?? "(team is gone)"); hidden = t?.hidden === 1;
      } else if (target) {
        targetId = target; what = "card";
        const c = await env.DB.prepare("SELECT label, hidden, picture, icon, picture_hidden FROM cards WHERE id = ?").bind(targetId).first<Record<string, unknown>>();
        title = String(c?.label ?? "(profile is gone)"); hidden = c?.hidden === 1;
        cardPicture = c?.picture ? `/img/${c.picture}` : ""; cardIcon = c?.icon ? `/img/${c.icon}` : ""; cardPictureHidden = c?.picture_hidden === 1;
      }
      const count = await env.DB.prepare("SELECT COUNT(*) AS n FROM reports WHERE name_key = ?").bind(r.name_key).first<{ n: number }>();
      out.push({
        id: r.id, reason: r.reason, created: r.created, status: r.status, note: r.note, nameKey: r.name_key,
        name: r.name ?? "", world: r.world ?? "", account: r.target_account ?? "", banned: r.banned === 1,
        what, targetId, title, hidden, reportsOnThem: count?.n ?? 0, byAccount: !!r.reporter,
        charId: r.char_id ?? null, picture: r.picture ? `/img/${r.picture}` : "", pictureHidden: r.picture_hidden === 1,
        cardPicture, cardIcon, cardPictureHidden,
      });
    }
    return json({ results: out });
  }

  const rm = path.match(/^\/admin\/reports\/(\d+)$/);
  if (m === "POST" && rm) {
    const b = await body<{ status?: string; note?: string }>(req);
    await env.DB.prepare("UPDATE reports SET status = ?, note = ?, handled_by = ? WHERE id = ?")
      .bind(b.status === "open" ? "open" : "closed", str(b.note ?? "", 500, "note"), admin, Number(rm[1])).run();
    return json({ ok: true });
  }

  if (m === "POST" && path === "/admin/hide") {
    const b = await body<{ what: string; id: string; hidden: boolean }>(req);
    if (b.what === "pf") {
      await env.DB.prepare("UPDATE pf SET hidden = ? WHERE id = ?").bind(b.hidden ? 1 : 0, Number(b.id)).run();
      return json({ ok: true });
    }
    if (b.what === "cardpicture") {
      await env.DB.prepare("UPDATE cards SET picture_hidden = ?, v_c = v_c + 1 WHERE id = ?").bind(b.hidden ? 1 : 0, String(b.id)).run();
      return json({ ok: true });
    }
    if (b.what === "picture") {
      await env.DB.prepare("UPDATE characters SET picture_hidden = ?, v_status = v_status + 1 WHERE id = ?").bind(b.hidden ? 1 : 0, Number(b.id)).run();
      return json({ ok: true });
    }
    const table = b.what === "card" ? "cards" : b.what === "post" ? "posts" : b.what === "team" ? "teams" : b.what === "pet" ? "pets" : b.what === "item" ? "items" : b.what === "stash" ? "stashes" : b.what === "sphere" ? "spheres" : null;
    if (!table) throw new HttpError(400, "Hide what?");
    await env.DB.prepare(`UPDATE ${table} SET hidden = ? WHERE id = ?`).bind(b.hidden ? 1 : 0, String(b.id)).run();
    if (table === "cards") await env.DB.prepare("UPDATE cards SET v_c = v_c + 1, v_a = v_a + 1, v_m = v_m + 1 WHERE id = ?").bind(String(b.id)).run();
    return json({ ok: true });
  }

  // the team: every moderator can see it, only whoever runs the server can change it
  if (path === "/admin/grant" || path === "/admin/person") return grantRoutes(req, env, admin, m, path, url);

  if (path === "/admin/team" && (m === "GET" || m === "POST")) {
    if (m === "POST") {
      if (!(await isOwner(env, admin))) throw new HttpError(403, "Only the server's owner can change who's on the team.");
      const b = await body<{ name: string; world: string; on: boolean }>(req);
      const t = await env.DB.prepare("SELECT ch.id, ch.account_id, ch.name, a.banned FROM characters ch JOIN accounts a ON a.id = ch.account_id WHERE ch.name_key = ?")
        .bind(nameKey(String(b.name ?? "").trim(), String(b.world ?? "").trim())).first<Record<string, unknown>>();
      if (!t) throw new HttpError(404, "They aren't on Commsphere. Check the name and home world.");
      if (await isOwner(env, String(t.account_id))) throw new HttpError(400, b.on === true ? "They already run this server." : "They run this server, so they can't be removed here.");
      if (b.on === true) {
        if (t.banned === 1) throw new HttpError(400, "That account is suspended.");
        await env.DB.prepare("INSERT INTO moderators (account_id, character_id, added_by, created) VALUES (?,?,?,?) ON CONFLICT(account_id) DO UPDATE SET character_id = excluded.character_id")
          .bind(t.account_id, t.id, admin, now()).run();
      } else {
        const gone = await env.DB.prepare("DELETE FROM moderators WHERE account_id = ?").bind(t.account_id).run();
        if (!gone.meta.changes) throw new HttpError(404, "They aren't a moderator.");
      }
    }
    const team = await env.DB.prepare(
      `SELECT m.created, ch.name, ch.world, ch.seen, ch.face FROM moderators m JOIN characters ch ON ch.id = coalesce((SELECT id FROM characters WHERE id = m.character_id), (SELECT id FROM characters WHERE account_id = m.account_id LIMIT 1))
       ORDER BY m.created`).all<Record<string, unknown>>();
    const ids = (env.ADMINS ?? "").split(",").map((x) => x.trim()).filter((x) => /^\d+$/.test(x));
    const owners = ids.length === 0 ? [] : (await env.DB.prepare(`SELECT created, name, world, seen, face FROM characters WHERE lodestone_id IN (${ids.map(() => "?").join(",")})`).bind(...ids).all<Record<string, unknown>>()).results;
    const out = (r: Record<string, unknown>, owner: boolean) => ({ name: r.name, world: r.world, online: isOn(r.seen), face: r.face ?? "", since: r.created, owner });
    return json({ results: [...owners.map((r) => out(r, true)), ...team.results.map((r) => out(r, false))] });
  }

  if (m === "POST" && path === "/admin/ban") {
    const b = await body<{ account: string; banned: boolean }>(req);
    if (b.account === admin) throw new HttpError(400, "You can't suspend yourself.");
    if (await isAdmin(env, String(b.account))) throw new HttpError(400, "That's a moderator account.");
    await env.DB.prepare("UPDATE accounts SET banned = ? WHERE id = ?").bind(b.banned ? 1 : 0, String(b.account)).run();
    if (b.banned) await env.DB.prepare("DELETE FROM tokens WHERE account_id = ?").bind(String(b.account)).run();
    return json({ ok: true });
  }

  throw new HttpError(404, "Not found.");
}

// ---------- RP Map ----------
const MAP_STALE_MS = 7 * 60 * 1000;   // the plugin checks in every two minutes; miss three and you're off the map

async function putOnMap(env: Env, c: Record<string, unknown>, b: Record<string, unknown>): Promise<boolean> {
  // hidden characters stay off the map; Out of Character people show grey
  if (c.listed !== 1) {
    await env.DB.prepare("DELETE FROM rpmap WHERE character_id = ?").bind(c.id).run();
    return false;
  }
  const world = String(b.world ?? "").trim().slice(0, 20);
  const dc = dcOfWorld(world);
  if (!dc) throw new HttpError(400, "Unknown world.");
  const int = (v: unknown, lo: number, hi: number) => Math.max(lo, Math.min(hi, Math.floor(Number(v) || 0)));
  const num = (v: unknown) => (v === null || v === undefined || !Number.isFinite(Number(v)) ? null : Math.round(Number(v) * 10) / 10);
  // standing still: writing every other check-in is enough to stay on the map
  const last = await env.DB.prepare("SELECT world, territory, ward, plot, x, z, updated FROM rpmap WHERE character_id = ?").bind(c.id).first<Record<string, unknown>>();
  if (last && now() - Number(last.updated) < 200_000 && last.world === world && last.territory === int(b.territory, 0, 100000)
    && Number(last.ward) === int(b.ward, 0, 60) && Number(last.plot) === int(b.plot, 0, 99)
    && Math.hypot(Number(last.x ?? 0) - Number(num(b.x) ?? 0), Number(last.z ?? 0) - Number(num(b.z) ?? 0)) < 5) return true;
  await env.DB.prepare(
    `INSERT INTO rpmap (character_id, world, dc, territory, map, zone, ward, plot, x, z, updated) VALUES (?,?,?,?,?,?,?,?,?,?,?)
     ON CONFLICT(character_id) DO UPDATE SET world=excluded.world, dc=excluded.dc, territory=excluded.territory, map=excluded.map,
       zone=excluded.zone, ward=excluded.ward, plot=excluded.plot, x=excluded.x, z=excluded.z, updated=excluded.updated`)
    .bind(c.id, world, dc, int(b.territory, 0, 100000), int(b.map, 0, 100000), String(b.zone ?? "").trim().slice(0, 60) || "Somewhere",
      int(b.ward, 0, 60), int(b.plot, 0, 99), num(b.x), num(b.z), now()).run();
  return true;
}

/**
 * The plugin's check-in, every couple of minutes: puts you on the map (if you share), and brings back your scene, the
 * scenes around you, and whether gifts or bonds are waiting. One request where there used to be three every minute.
 */
async function beat(req: Request, env: Env): Promise<Response> {
  const account = await auth(req, env);
  throttle(`beat:${account}`, 40, 60_000);
  const b = await body<Record<string, unknown>>(req);
  const c = await ownCharacter(env, account, Math.floor(Number(b.characterId)) || 0);
  if (b.off === true) {
    // logged out: offline and off the map right away, instead of when the last check-in gets old
    await env.DB.batch([
      env.DB.prepare("UPDATE characters SET seen = ? WHERE id = ? AND seen > ?").bind(now() - ONLINE_MS, c.id, now() - ONLINE_MS),
      env.DB.prepare("DELETE FROM rpmap WHERE character_id = ?").bind(c.id),
      env.DB.prepare("DELETE FROM parked WHERE character_id = ?").bind(c.id),
    ]);
    return json({ ok: true });
  }
  const shown = b.share === true && dcOfWorld(String(b.world ?? "").trim()) ? await putOnMap(env, c, b) : false;
  const gifts = await env.DB.prepare("SELECT COUNT(*) AS n, coalesce(MAX(id), 0) AS last FROM trades WHERE to_char = ? AND status = 'open' AND deliver_at <= ?")
    .bind(c.id, now()).first<{ n: number; last: number }>();
  // invites waiting for this character, and people waiting on a group they run
  const g = await env.DB.prepare(`SELECT (SELECT COUNT(*) FROM team_asks WHERE character_id = ? AND kind = 'invite') AS invites,
      (SELECT COUNT(*) FROM team_asks WHERE kind = 'ask' AND team_id IN (SELECT id FROM teams WHERE account_id = ? UNION SELECT team_id FROM team_members WHERE character_id = ? AND role = 'captain')) AS asks`)
    .bind(c.id, account, c.id).first<{ invites: number; asks: number }>();
  // changes whenever one of their bonds does, so the plugin knows to look again
  const bm = await env.DB.prepare("SELECT COUNT(*) AS n, coalesce(MAX(updated), 0) AS last FROM bonds WHERE (from_char = ?1 OR to_char = ?1) AND status IN ('open','accepted')").bind(c.id).first<{ n: number; last: number }>();
  // someone asking them to battle (the plugin usually hears sooner, by looking when it notices somebody's attention)
  const asked = b.battles === true ? await env.DB.prepare("SELECT COUNT(*) AS n FROM battle_people p JOIN battles x ON x.id = p.battle_id WHERE p.character_id = ?1 AND p.state = 'asked' AND x.status = 'open' UNION ALL SELECT COUNT(*) AS n FROM battle_aid WHERE to_char = ?1 ORDER BY n DESC LIMIT 1").bind(c.id).first<{ n: number }>() : null;
  const crews = await env.DB.prepare("SELECT COUNT(*) AS n FROM crew_people p JOIN crews c ON c.id = p.crew_id AND c.done = 0 WHERE p.character_id = ? AND p.state = 'invite'").bind(c.id).first<{ n: number }>();
  const roles = await env.DB.prepare("SELECT COUNT(*) AS n FROM roles WHERE character_id = ? AND state = 'asked'").bind(c.id).first<{ n: number }>();
  await leftParked(env, Number(c.id), b);
  const standing = b.parked === true ? await parkedAt(env, Number(c.id), b) : undefined;
  return json({ roleAsks: roles?.n ?? 0, parked: standing, questInvites: crews?.n ?? 0, grants: await grantsFor(env, c.id, b.got), battleAsk: asked?.n ?? 0, bondMark: `${bm?.n ?? 0}:${bm?.last ?? 0}`, groupInvites: g?.invites ?? 0, groupAsks: g?.asks ?? 0, ...(await scenesFor(env, c, b)), shown, gifts: gifts?.n ?? 0, lastGift: gifts?.last ?? 0 });
}

async function mapRoutes(req: Request, env: Env, m: string, path: string, url: URL): Promise<Response> {
  // where I am (sent every minute while sharing)
  if (m === "POST" && path === "/map") {
    const account = await auth(req, env);
    throttle(`map:${account}`, 12, 60_000);   // in memory: this comes in every minute from everyone, so it mustn't cost a write
    const b = await body<{ characterId?: unknown; world?: unknown; territory?: unknown; map?: unknown; zone?: unknown; ward?: unknown; plot?: unknown; x?: unknown; z?: unknown }>(req);
    const cid = Math.floor(Number(b.characterId));
    if (!Number.isFinite(cid) || cid <= 0) throw new HttpError(400, "Which character?");
    const c = await ownCharacter(env, account, cid);
    return json({ ok: true, shown: await putOnMap(env, c, b) });
  }

  // stop showing me
  const dm = path.match(/^\/map\/(\d+)$/);
  if (m === "DELETE" && dm) {
    const account = await auth(req, env);
    const c = await ownCharacter(env, account, Number(dm[1]));
    await env.DB.prepare("DELETE FROM rpmap WHERE character_id = ?").bind(c.id).run();
    return json({ ok: true });
  }

  // Scan: who's sharing on one map (a zone on a world), or across a data centre for the overview.
  // Their exact spots go only to signed-in Commsphere players; signed out you just see who's where.
  if (m === "GET" && path === "/map") {
    throttle(`map:${req.headers.get("cf-connecting-ip") ?? ""}`, 60, 60_000);
    const dc = (url.searchParams.get("dc") ?? "").trim().slice(0, 20);
    const world = (url.searchParams.get("world") ?? "").trim().slice(0, 20);
    const territory = Math.floor(Number(url.searchParams.get("territory") ?? 0)) || 0;
    const viewer = await optionalAuth(req, env);
    const where = ["r.updated > ?"];
    const args: unknown[] = [now() - MAP_STALE_MS];
    if (dc) { where.push("r.dc = ?"); args.push(dc); }
    if (world) { where.push("lower(r.world) = lower(?)"); args.push(world); }
    if (territory > 0) { where.push("r.territory = ?"); args.push(territory); }
    const rows = await env.DB.prepare(
      `SELECT r.*, ch.name, ch.world AS home, ch.face, ch.currently, ch.ic, ch.lfrp,
              json_extract(cd.data_c, '$.first') AS first, json_extract(cd.data_c, '$.last') AS last,
              json_extract(cd.data_c, '$.nameColor') AS color, json_extract(cd.data_m, '$.adult') AS adult
       FROM rpmap r JOIN characters ch ON ch.id = r.character_id AND ch.listed = 1
       JOIN accounts acc ON acc.id = ch.account_id AND acc.banned = 0
       LEFT JOIN cards cd ON cd.id = ch.active_card AND cd.hidden = 0
       WHERE ${where.join(" AND ")}
       ORDER BY r.updated DESC LIMIT 2000`)
      .bind(...args).all<Record<string, unknown>>();
    const people = rows.results.map((r) => ({
      name: r.name, homeWorld: r.home, world: r.world, dc: r.dc, territory: r.territory, map: r.map, zone: r.zone,
      ward: r.ward, plot: r.plot, face: r.face ?? "", currently: String(r.currently ?? "").slice(0, 120),
      display: `${r.first ?? ""} ${r.last ?? ""}`.trim() || r.name, color: r.color ?? "",
      ic: r.ic === 1, lfrp: r.lfrp === 1, adult: r.adult === 1 || r.adult === true,
      x: viewer ? r.x : null, z: viewer ? r.z : null, updated: r.updated,
    }));
    // board events happening around now that are pinned to a spot on this map
    let events: Record<string, unknown>[] = [];
    if (territory > 0 && world) {
      try {
        const ev = await env.DB.prepare(
          `SELECT p.id, p.title, p.location, p.starts, p.pin, p.mature, ch.name AS host FROM posts p JOIN characters ch ON ch.id = p.character_id
           WHERE p.kind = 'event' AND p.hidden = 0 AND p.pin <> '' AND lower(p.world) = lower(?) AND p.expires > ?
             AND p.starts BETWEEN ? AND ? AND json_extract(p.pin, '$.territory') = ? LIMIT 20`)
          .bind(world, now(), now() - 4 * HOUR, now() + HOUR, territory).all<Record<string, unknown>>();
        events = ev.results.map((e) => {
          const pin = JSON.parse(String(e.pin));
          return { id: e.id, title: e.title, location: e.location, starts: e.starts, host: e.host, mature: e.mature === 1, map: pin.map, ward: pin.ward, x: viewer ? pin.x : null, z: viewer ? pin.z : null };
        });
      } catch { events = []; }
    }
    return json({ people, spots: !!viewer, events });
  }
  throw new HttpError(404, "Unknown endpoint.");
}

export default {
  // every 2 minutes (wrangler.toml [triggers]): refresh the Party Finder feed from xivpf.com
  async scheduled(_event: ScheduledController, env: Env, ctx: ExecutionContext): Promise<void> {
    await ensureColumns(env);
    ctx.waitUntil(runPull(env));
    ctx.waitUntil(env.DB.prepare("DELETE FROM rpmap WHERE updated < ?").bind(now() - MAP_STALE_MS).run());
    ctx.waitUntil(expireTrades(env));
    ctx.waitUntil(forgetBattles(env));
    ctx.waitUntil(forgetRoles(env));
    ctx.waitUntil(forgetCrews(env));
    ctx.waitUntil(forgetParked(env));
    ctx.waitUntil(closeIdleScenes(env));
  },

  async fetch(req: Request, env: Env, ctx: ExecutionContext): Promise<Response> {
    try {
      await ensureColumns(env);
      return await route(req, env, ctx);
    } catch (e) {
      if (e instanceof HttpError) return json({ error: e.message }, e.status);
      console.error(e);
      if (/free tier|daily row|row (read|write) limit/i.test(String((e as Error)?.message ?? e)))
        return json({ error: "The Commsphere server is out of saves for today. It works again at midnight UTC." }, 503);
      return json({ error: "Server error." }, 500);
    }
  },
};
