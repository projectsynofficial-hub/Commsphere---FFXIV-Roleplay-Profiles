/**
 * Playing a quest together. Whoever leads the party decides what they're on and moves the story along; anyone can find what a stage
 * hides or win its battle. The server keeps the one thing everybody has to agree about: which stage they're at.
 *
 * Nobody's put in a group by a stranger: a party's let in because somebody already in it says they're with them, and anyone else
 * needs its code, or the leader's yes.
 */
import { Env, HOUR, HttpError, auth, body, json, limit, nameKey, now, ownCharacter, randomToken, throttle } from "./core";
import { mayPlay } from "./quests";

type Obj = Record<string, unknown>;
const int = (v: unknown, lo: number, hi: number) => Math.max(lo, Math.min(hi, Math.floor(Number(v) || 0)));
const MOST = 48;                 // two full alliances
const LEAD_MS = 90_000;          // a leader who's not been heard from in this long has gone
const GONE_MS = 30 * 60_000;     // and anybody else in this long
const ASK_MS = 60_000;
const PLAN_MS = 3 * 24 * HOUR;   // how long one that's been planned waits for the people it's asked

type Crew = { id: string; item_id: string; lead: number; code: string; step: number; turn: number; spots: string; talk: number; done: number; created: number; updated: number; begun: number; rested: number; saved: number; rest_by: number };
type Person = { character_id: number; state: string; near: string; joined: number; seen: number; pl: number; team: number; name: string; world: string; first: string | null; last: string | null };

const newCode = () => { const a = "ABCDEFGHJKMNPQRSTUVWXYZ23456789", r = crypto.getRandomValues(new Uint8Array(6)); return "G-" + [...r].map((x) => a[x % a.length]).join(""); };
const crewOf = (env: Env, id: string) => env.DB.prepare("SELECT * FROM crews WHERE id = ?").bind(id).first<Crew>();
const people = async (env: Env, id: string) => (await env.DB.prepare(
  `SELECT p.*, ch.name, ch.world, json_extract(k.data_c, '$.first') AS first, json_extract(k.data_c, '$.last') AS last FROM crew_people p JOIN characters ch ON ch.id = p.character_id
   LEFT JOIN cards k ON k.id = ch.active_card AND k.hidden = 0 WHERE p.crew_id = ? ORDER BY p.joined, p.character_id`).bind(id).all<Person>()).results;

/** The names somebody says are with them, their party's and their alliance's. */
const names = (v: unknown) => [...new Set((Array.isArray(v) ? v : []).slice(0, MOST).map((o: Obj) => nameKey(String(o?.name ?? "").slice(0, 32), String(o?.world ?? "").slice(0, 20))))];

async function steps(env: Env, item: string): Promise<Obj[]> {
  const r = await env.DB.prepare("SELECT data FROM items WHERE id = ?").bind(item).first<{ data: string }>();
  try { const s = JSON.parse(String(r?.data ?? "{}")).steps; return Array.isArray(s) ? s : []; } catch { return []; }
}

/** Whoever's next, when the leader's gone: the one who's been in it longest and is still about. */
async function pass(env: Env, c: Crew, list: Person[]): Promise<boolean> {
  const t = now();
  const lead = list.find((p) => p.character_id === c.lead && p.state === "in");
  if (lead && t - lead.seen < LEAD_MS) return false;
  const next = list.find((p) => p.state === "in" && p.character_id !== c.lead && t - p.seen < LEAD_MS);
  if (!next) return false;
  const r = await env.DB.prepare("UPDATE crews SET lead = ?, updated = ? WHERE id = ? AND lead = ?").bind(next.character_id, t, c.id, c.lead).run();
  if (r.meta.changes) c.lead = next.character_id;
  return r.meta.changes > 0;
}

async function state(env: Env, id: string, me: number): Promise<Obj> {
  const c = await crewOf(env, id);
  const list = c ? await people(env, id) : [];
  const mine = list.find((p) => p.character_id === me);
  if (!c || !mine || !['in', 'ask'].includes(mine.state)) throw new HttpError(404, "That group isn't there any more.");
  if (mine.state === "ask") return { id, waiting: true, people: [] };
  await pass(env, c, list);
  const t = now(), shown = (p: Person) => `${p.first ?? ""} ${p.last ?? ""}`.trim() || p.name;
  const q = await env.DB.prepare("SELECT i.name, coalesce(q.adult, 0) AS adult FROM items i LEFT JOIN quests q ON q.item_id = i.id WHERE i.id = ?").bind(c.item_id).first<Obj>();
  return {
    id, item: c.item_id, name: q?.name ?? "", adult: q?.adult === 1, code: c.code, step: c.step, turn: c.turn, talk: c.talk, done: c.done === 1, ended: c.done === 2, held: c.done === 3, made: c.created, spots: JSON.parse(c.spots), since: c.begun ? t - c.begun : 0, rested: c.rested, saved: c.saved, restBy: c.rest_by,
    // everyone who's been asked and isn't here: whether they're coming
    guests: list.filter((p) => ['invite', 'yes', 'no'].includes(p.state)).map((p) => ({ id: p.character_id, name: p.name, world: p.world, display: shown(p), says: p.state, partyLead: p.pl === 1, team: p.team })),
    people: list.filter((p) => p.state === "in" || (p.state === "ask" && c.lead === me && t - p.seen < ASK_MS)).map((p) => ({
      id: p.character_id, name: p.name, world: p.world, display: shown(p), partyLead: p.pl === 1, team: p.team, lead: p.character_id === c.lead, you: p.character_id === me, asks: p.state === "ask", here: t - p.seen < LEAD_MS,
    })),
  };
}

/** One at a time: going into one takes you out of any other. */
async function leaveAll(env: Env, me: unknown, but = "") {
  const r = await env.DB.prepare("SELECT crew_id FROM crew_people WHERE character_id = ? AND state IN ('in','ask') AND crew_id <> ?").bind(me, but).all<{ crew_id: string }>();
  for (const x of r.results) await leave(env, x.crew_id, me);
}

async function leave(env: Env, id: string, me: unknown) {
  await env.DB.prepare("DELETE FROM crew_people WHERE crew_id = ? AND character_id = ?").bind(id, me).run();
  const c = await crewOf(env, id);
  if (!c) return;
  const list = await people(env, id);
  if (!list.some((p) => p.state === "in")) { await drop(env, [id]); return; }
  if (c.lead === Number(me) && !await pass(env, c, list)) await env.DB.prepare("UPDATE crews SET lead = ? WHERE id = ?").bind(list.find((p) => p.state === "in")!.character_id, id).run();
}

const drop = (env: Env, ids: string[]) => env.DB.batch(ids.flatMap((id) => [env.DB.prepare("DELETE FROM crew_people WHERE crew_id = ?").bind(id), env.DB.prepare("DELETE FROM crews WHERE id = ?").bind(id)]));

async function enter(env: Env, c: Crew, me: unknown, st = "in") {
  const n = await env.DB.prepare("SELECT COUNT(*) AS n FROM crew_people WHERE crew_id = ? AND state = 'in'").bind(c.id).first<{ n: number }>();
  if ((n?.n ?? 0) >= MOST) throw new HttpError(409, "That group's full.");
  if (c.done) throw new HttpError(409, "They've just finished it.");
  await leaveAll(env, me, c.id);
  await env.DB.prepare("INSERT INTO crew_people (crew_id, character_id, state, near, joined, seen) VALUES (?,?,?,'[]',?,?) ON CONFLICT(crew_id, character_id) DO UPDATE SET state = CASE WHEN state = 'in' THEN 'in' ELSE excluded.state END, seen = excluded.seen")
    .bind(c.id, me, st, now(), now()).run();
}

export async function crewRoutes(req: Request, env: Env, m: string, path: string): Promise<Response | null> {
  if (m !== "POST" || !(path === "/crews" || path.startsWith("/crews/"))) return null;
  const account = await auth(req, env);
  throttle(`crew:${account}`, 90, 60_000);
  const b = await body<Obj>(req);
  const me = await ownCharacter(env, account, int(b.characterId, 0, 1e12));
  const mine = Number(me.id);

  // this is what I'm on, and whoever's with me is on it too. Said again when I change quests
  if (path === "/crews") {
    await limit(env, `crewnew:${account}`, 120, HOUR);
    const item = String(b.item ?? "");
    const it = await env.DB.prepare("SELECT id FROM items WHERE id = ? AND kind = 'quest' AND hidden = 0").bind(item).first();
    if (!it || !await mayPlay(env, account, item)) throw new HttpError(404, "That quest isn't here any more.");
    const step = int(b.step, 0, 29), near = JSON.stringify(names(b.with)), t = now();
    const had = await env.DB.prepare("SELECT c.* FROM crews c JOIN crew_people p ON p.crew_id = c.id AND p.character_id = c.lead AND p.state = 'in' WHERE c.lead = ? LIMIT 1").bind(mine).first<Crew>();
    if (had) {
      if (had.item_id !== item || had.done) await env.DB.prepare("UPDATE crews SET item_id = ?, step = ?, turn = turn + 1, spots = '[]', talk = 0, done = 0, updated = ?, begun = ?, created = ? WHERE id = ?").bind(item, step, t, t, t, had.id).run();
      await env.DB.prepare("UPDATE crew_people SET near = ?, seen = ? WHERE crew_id = ? AND character_id = ?").bind(near, t, had.id, mine).run();
      return json(await state(env, had.id, mine));
    }
    await leaveAll(env, mine);
    const id = "C-" + randomToken(9).replace(/[-_]/g, "x");
    await env.DB.batch([
      env.DB.prepare("INSERT INTO crews (id, item_id, lead, code, step, created, updated, begun) VALUES (?,?,?,?,?,?,?,?)").bind(id, item, mine, newCode(), step, t, t, t),
      env.DB.prepare("INSERT INTO crew_people (crew_id, character_id, state, near, joined, seen) VALUES (?,?,'in',?,?,?)").bind(id, mine, near, t, t),
    ]);
    return json(await state(env, id, mine));
  }

  // is my party's leader on something? If not, is anybody leading one in my alliance? Only groups where they say I'm with them
  if (path === "/crews/find") {
    const lead = names([b.lead])[0], others = names(b.all).filter((x) => x !== lead).slice(0, MOST);
    const party = names(b.party).filter((x) => x !== lead);
    const all = [...new Set([lead, ...party, ...others].filter(Boolean))].slice(0, 80);
    if (!all.length) return json({ id: "" });
    const r = await env.DB.prepare(
      `SELECT c.id, c.lead, c.created, p.pl, ch.id AS who, ch.name_key, i.name, coalesce(q.adult, 0) AS adult FROM crew_people p JOIN crews c ON c.id = p.crew_id AND c.done = 0 JOIN characters ch ON ch.id = p.character_id JOIN items i ON i.id = c.item_id LEFT JOIN quests q ON q.item_id = c.item_id
       WHERE p.state = 'in' AND p.seen > ? AND ch.name_key IN (${all.map(() => "?").join(",")}) AND EXISTS (SELECT 1 FROM json_each(p.near) n WHERE n.value = ?)`)
      .bind(now() - LEAD_MS, ...all, me.name_key).all<Obj>();
    const hit = r.results.find((x) => x.name_key === lead) ?? r.results.find((x) => x.pl === 1 && party.includes(String(x.name_key)))
      ?? r.results.filter((x) => x.lead === x.who && others.includes(String(x.name_key))).sort((x, y) => all.indexOf(String(x.name_key)) - all.indexOf(String(y.name_key)))[0];
    return json(hit ? { id: hit.id, name: hit.name, adult: hit.adult === 1, made: hit.created } : { id: "" });
  }

  // who's asked me along, and what I've said so far
  if (path === "/crews/invites") {
    const r = await env.DB.prepare(
      `SELECT c.id, c.step, p.state, p.pl, i.name, coalesce(q.adult, 0) AS adult, coalesce(json_extract(q.card, '$.steps'), 0) AS steps, l.name AS lname, json_extract(k.data_c, '$.first') AS first, json_extract(k.data_c, '$.last') AS last,
         (SELECT COUNT(*) FROM crew_people x WHERE x.crew_id = c.id AND x.state = 'in') AS n
       FROM crew_people p JOIN crews c ON c.id = p.crew_id AND c.done = 0 JOIN items i ON i.id = c.item_id LEFT JOIN quests q ON q.item_id = c.item_id JOIN characters l ON l.id = c.lead LEFT JOIN cards k ON k.id = l.active_card AND k.hidden = 0
       WHERE p.character_id = ? AND p.state IN ('invite','yes') ORDER BY p.joined DESC LIMIT 10`).bind(mine).all<Obj>();
    return json({ results: r.results.map((x) => ({ id: x.id, name: x.name, adult: x.adult === 1, step: x.step, steps: x.steps, from: `${x.first ?? ""} ${x.last ?? ""}`.trim() || x.lname, partyLead: x.pl === 1, coming: x.state === "yes", people: x.n })) });
  }

  // somebody's read me a code
  if (path === "/crews/code") {
    await limit(env, `crewcode:${account}`, 40, HOUR);
    const code = "G-" + String(b.code ?? "").toUpperCase().replace(/[^A-Z0-9]/g, "").replace(/^G(?=.{6}$)/, "");
    const c = await env.DB.prepare("SELECT * FROM crews WHERE code = ? AND done = 0").bind(code).first<Crew>();
    if (!c) throw new HttpError(404, "No group with that code. They may have finished.");
    await enter(env, c, mine);
    return json(await state(env, c.id, mine));
  }

  // asking to come along with somebody. Their leader says
  if (path === "/crews/ask") {
    const t = await env.DB.prepare("SELECT ch.* FROM characters ch JOIN accounts a ON a.id = ch.account_id AND a.banned = 0 WHERE ch.name_key = ?").bind(nameKey(String(b.name ?? ""), String(b.world ?? ""))).first<Obj>();
    const c = t && await env.DB.prepare("SELECT c.* FROM crews c JOIN crew_people p ON p.crew_id = c.id WHERE p.character_id = ? AND p.state = 'in' AND p.seen > ? AND c.done = 0").bind(t.id, now() - LEAD_MS).first<Crew>();
    if (!c) throw new HttpError(404, `${String(b.name ?? "They").slice(0, 40)} isn't on a quest with anyone. They can press Play together in their Journal.`);
    const no = await env.DB.prepare("SELECT 1 AS x FROM battle_blocks k JOIN characters l ON l.account_id = k.account_id AND l.id = ? WHERE k.name_key = ?").bind(c.lead, me.name_key).first();
    if (no) throw new HttpError(403, "They aren't taking anyone else.");
    await limit(env, `crewask:${account}:${c.id}`, 5, 10 * 60_000, "You've asked a few times already. Give it ten minutes.");
    await enter(env, c, mine, "ask");
    return json(await state(env, c.id, mine));
  }

  const at = path.match(/^\/crews\/(C-[A-Za-z0-9]+)\/(join|sync|stop|step|spot|rest|talk|lead|admit|drop|leave|invite|answer|mark)$/);
  if (!at) return null;
  const [, id, what] = at;
  if (what === "leave") { await leave(env, id, mine); return json({ ok: true }); }
  const c = await crewOf(env, id);
  if (!c) throw new HttpError(404, "That group isn't there any more.");

  if (what === "join") {
    const ok = await env.DB.prepare("SELECT 1 AS x FROM crew_people p WHERE p.crew_id = ? AND p.state = 'in' AND EXISTS (SELECT 1 FROM json_each(p.near) n WHERE n.value = ?) LIMIT 1").bind(id, me.name_key).first();
    if (!ok) throw new HttpError(403, "Nobody in that group's with you.");
    await enter(env, c, mine);
    return json(await state(env, id, mine));
  }

  // I've been asked: straight in, coming when it's time, or not this once
  if (what === "answer") {
    const say = String(b.say ?? "");
    const asked = await env.DB.prepare("SELECT 1 AS x FROM crew_people WHERE crew_id = ? AND character_id = ? AND state IN ('invite','yes','no')").bind(id, mine).first();
    if (!asked) throw new HttpError(404, "That invite isn't there any more.");
    if (say === "join") { await enter(env, c, mine); return json(await state(env, id, mine)); }
    await env.DB.prepare("UPDATE crew_people SET state = ?, seen = ? WHERE crew_id = ? AND character_id = ?").bind(say === "yes" ? "yes" : "no", now(), id, mine).run();
    return json({ ok: true });
  }

  const p = await env.DB.prepare("SELECT * FROM crew_people WHERE crew_id = ? AND character_id = ? AND state IN ('in','ask')").bind(id, mine).first<Obj>();
  if (!p) throw new HttpError(404, "You're not in that group any more.");

  // still here, and who's with me. Only written down when it's changed or been a while
  if (what === "sync") {
    const near = Array.isArray(b.with) ? JSON.stringify(names(b.with)) : String(p.near);
    if (near !== p.near || (p.state === "in" && now() - Number(p.seen) > 20_000)) await env.DB.prepare("UPDATE crew_people SET near = ?, seen = ? WHERE crew_id = ? AND character_id = ?").bind(near, now(), id, mine).run();
    return json(await state(env, id, mine));
  }
  if (p.state !== "in") throw new HttpError(403, "You're not in that group yet.");
  const leads = c.lead === mine;
  const leadOnly = () => { if (!leads) throw new HttpError(403, "That's for whoever's leading."); };

  // whoever's leading has put it down, or given it up, and it's the same for everybody. It's all here still for when they start it again
  if (what === "stop") {
    leadOnly();
    await env.DB.prepare("UPDATE crews SET done = ?, turn = turn + 1, talk = 0, updated = ? WHERE id = ? AND done = 0").bind(b.over === true ? 2 : 3, now(), id).run();
    return json({ ok: true });
  }

  // a stage is over, or it's back to an earlier one. It only counts from where everyone is, so two people finishing the same one at once is one
  if (what === "step") {
    const from = int(b.from, 0, 29), to = int(b.to, 0, 30), turn = int(b.turn, 0, 1e9);
    const st = await steps(env, c.item_id);
    const kind = String((st[from]?.goal as Obj | undefined)?.kind ?? "");
    if (!leads && !(to === from + 1 && (kind === "battle" || kind === "search"))) throw new HttpError(403, "That's for whoever's leading.");
    const done = to >= st.length ? 1 : 0;
    await env.DB.prepare("UPDATE crews SET step = ?, turn = turn + 1, spots = '[]', talk = 0, done = ?, updated = ?, begun = ?, created = CASE WHEN ? = 1 THEN ? ELSE created END WHERE id = ? AND step = ? AND turn = ? AND done = 0").bind(done ? from : to, done, now(), now(), to === 0 ? 1 : 0, now(), id, from, turn).run();
    return json(await state(env, id, mine));
  }

  // somebody's set off an ambush: it's theirs, and nobody else's after that
  if (what === "spot") {
    const n = int(b.n, 0, 31);
    const r = await env.DB.prepare("UPDATE crews SET spots = json_insert(spots, '$[#]', ?), updated = ? WHERE id = ? AND turn = ? AND NOT EXISTS (SELECT 1 FROM json_each(spots) WHERE value = ?)").bind(n, now(), id, int(b.turn, 0, 1e9), n).run();
    return json({ first: r.meta.changes > 0 });
  }

  // somebody's touched a save point: it's for everyone, and so is saving at it
  if (what === "rest") {
    const save = b.save === true ? 1 : 0;
    await env.DB.prepare("UPDATE crews SET rested = rested + ?, saved = saved + ?, rest_by = ?, updated = ? WHERE id = ?").bind(1 - save, save, mine, now(), id).run();
    return json(await state(env, id, mine));
  }

  // the leader's talking to someone: everyone near hears it
  if (what === "talk") { leadOnly(); await env.DB.prepare("UPDATE crews SET talk = ? WHERE id = ? AND turn = ?").bind(int(b.turn, 0, 1e9), id, int(b.turn, 0, 1e9)).run(); return json({ ok: true }); }

  leadOnly();
  const who = int(b.who, 0, 1e12);
  // asking somebody along, to bring a party if that's what they're for
  if (what === "invite") {
    const t = await env.DB.prepare("SELECT ch.* FROM characters ch JOIN accounts a ON a.id = ch.account_id AND a.banned = 0 WHERE ch.name_key = ?").bind(nameKey(String(b.name ?? ""), String(b.world ?? ""))).first<Obj>();
    if (!t) throw new HttpError(404, `${String(b.name ?? "They").slice(0, 40)} isn't on Commsphere.`);
    if (Number(t.id) === mine) throw new HttpError(400, "That's you.");
    if (await env.DB.prepare("SELECT 1 AS x FROM battle_blocks WHERE account_id = ? AND name_key = ?").bind(t.account_id, me.name_key).first()) throw new HttpError(403, `${t.name} isn't taking invites.`);
    const n = await env.DB.prepare("SELECT COUNT(*) AS n FROM crew_people WHERE crew_id = ?").bind(id).first<{ n: number }>();
    if ((n?.n ?? 0) >= MOST * 2) throw new HttpError(409, "That's as many as you can ask.");
    await limit(env, `crewinvite:${account}`, 120, HOUR);
    await limit(env, `crewinvite:${account}:${t.id}`, 4, HOUR, `You've asked ${t.name} a few times already.`);
    const pl = b.partyLead === true ? 1 : 0;
    await env.DB.prepare("INSERT INTO crew_people (crew_id, character_id, state, near, joined, seen, pl) VALUES (?1,?2,'invite','[]',?3,?3,?4) ON CONFLICT(crew_id, character_id) DO UPDATE SET pl = ?4, state = CASE WHEN state IN ('no','ask') THEN 'invite' ELSE state END").bind(id, t.id, now(), pl).run();
    await env.DB.prepare("UPDATE crews SET updated = ? WHERE id = ?").bind(now(), id).run();
    return json(await state(env, id, mine));
  }
  // who leads a party, and whose party everybody else is in. It only counts for people in it or asked to it
  if (what === "mark") {
    if (typeof b.partyLead === "boolean") {
      await env.DB.prepare("UPDATE crew_people SET pl = ?, team = 0 WHERE crew_id = ? AND character_id = ?").bind(b.partyLead ? 1 : 0, id, who).run();
      if (!b.partyLead) await env.DB.prepare("UPDATE crew_people SET team = 0 WHERE crew_id = ? AND team = ?").bind(id, who).run();
    } else {
      const team = int(b.team, 0, 1e12);
      if (team && ((await env.DB.prepare("SELECT COUNT(*) AS n FROM crew_people WHERE crew_id = ? AND team = ? AND character_id <> ?").bind(id, team, who).first<{ n: number }>())?.n ?? 0) >= 7) throw new HttpError(409, "That party's full.");
      await env.DB.prepare("UPDATE crew_people SET team = ?1 WHERE crew_id = ?2 AND character_id = ?3 AND pl = 0 AND (?1 = 0 OR EXISTS (SELECT 1 FROM crew_people WHERE crew_id = ?2 AND character_id = ?1 AND pl = 1))").bind(team, id, who).run();
    }
    return json(await state(env, id, mine));
  }
  if (what === "lead") {
    await env.DB.prepare("UPDATE crews SET lead = ?1, updated = ?2 WHERE id = ?3 AND EXISTS (SELECT 1 FROM crew_people WHERE crew_id = ?3 AND character_id = ?1 AND state = 'in')").bind(who, now(), id).run();
  } else if (what === "admit") {
    if (b.yes === true) await env.DB.prepare("UPDATE crew_people SET state = 'in', joined = ?, seen = ? WHERE crew_id = ? AND character_id = ? AND state = 'ask'").bind(now(), now(), id, who).run();
    else await env.DB.prepare("DELETE FROM crew_people WHERE crew_id = ? AND character_id = ? AND state = 'ask'").bind(id, who).run();
  } else if (what === "drop" && who !== mine) await env.DB.prepare("DELETE FROM crew_people WHERE crew_id = ? AND character_id = ?").bind(id, who).run();
  return json(await state(env, id, mine));
}

/** Groups aren't kept: gone soon after the end, or once nobody in it has been heard from in half an hour. */
export async function forgetCrews(env: Env) {
  const t = now();
  await env.DB.prepare("DELETE FROM crew_people WHERE state = 'ask' AND seen < ?").bind(t - 5 * 60_000).run();
  const r = await env.DB.prepare("SELECT c.id FROM crews c WHERE (c.done IN (1,2) AND c.updated < ?) OR (NOT EXISTS (SELECT 1 FROM crew_people p WHERE p.crew_id = c.id AND p.state = 'in' AND p.seen > ?) AND (c.updated < ? OR NOT EXISTS (SELECT 1 FROM crew_people p WHERE p.crew_id = c.id AND p.state IN ('invite','yes')))) LIMIT 40").bind(t - 5 * 60_000, t - GONE_MS, t - PLAN_MS).all<{ id: string }>();
  if (r.results.length) await drop(env, r.results.map((x) => x.id));
}
