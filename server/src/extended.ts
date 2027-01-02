/**
 * Commsphere Workshop: items, documents and quests people make, the bag each character carries,
 * giving things to other players, and stashes left at spots in the world.
 *
 * An item row is the "blueprint". Bags and stashes hold copies that point at it, so when the maker fixes
 * a typo every copy shows the fix. Deleting a blueprint only retires it: copies keep working, no new ones.
 *
 * Items can't run anything in the game. "Use" can roll dice on the server, show the item's own text to
 * the user, open a document, start a quest, or hand over other things its maker made (rules.ts). Nothing an item does can make your character say or do
 * something in game chat, so there's nothing rigged to guard against.
 */
import {
  Env, HttpError, json, now, randomToken, nameKey, body, str, auth, limit, HOUR, ownCharacter, optionalAuth, throttle,
} from "./core";
import { cleanIf, cleanRules, cleanThen, changeAuras, runRules, usedRules, RULE_ID, Ran } from "./rules";
import { dcOfWorld } from "./pf";
import { mayPlay, refreshCard } from "./quests";

const MAX_ITEM_DATA = 64 * 1024;
const MAX_QUEST_DATA = 192 * 1024;   // trails and enemies take room
export const MAX_BLUEPRINTS = 1000;      // per account
export const MAX_BAG = 200;              // stacks per character
const MAX_STACK = 999;
const SLOTS = ["weapon", "offhand", "head", "body", "hands", "legs", "feet", "ears", "neck", "wrists", "ring", "ring2"];
const MAX_SHOWN = 60;            // things a character can show others they carry
const MAX_STASHES = 40;          // per character
const MAX_STASH_SLOTS = 60;
const STASH_REACH = 15;          // yalms
const TRADE_DAYS = 7;
const MAX_OPEN_GIVES = 60;
const KINDS = ["item", "document", "quest"];
const GOALS = ["place", "item", "emote", "say", "talk", "time", "weather", "battle", "search"];
const STYLES = ["parchment", "letter", "book", "sphere", "plain"];

type Obj = Record<string, unknown>;
const obj = (v: unknown): Obj => (v && typeof v === "object" && !Array.isArray(v) ? (v as Obj) : {});
const arr = (v: unknown, max: number): unknown[] => (Array.isArray(v) ? v.slice(0, max) : []);
const int = (v: unknown, lo: number, hi: number, d = lo) => {
  const n = Math.floor(Number(v));
  return Number.isFinite(n) ? Math.max(lo, Math.min(hi, n)) : d;
};
const txt = (v: unknown, max: number) => (typeof v === "string" ? v.slice(0, max) : "");
const flag = (v: unknown) => v === true || v === 1;
const DICE = /^\s*(\d{1,2})d(\d{1,3})\s*([+-]\s*\d{1,3})?\s*$/i;

/** Only weapons have an effect: one that isn't said to go anywhere can still be one by its name, which the plugin works out. */
const slotOf = (d: Obj) => ["", "weapon"].includes(SLOTS.includes(String(d.slot)) ? String(d.slot) : "");

const num = (v: unknown) => { const n = Number(v); return Number.isFinite(n) ? Math.round(Math.max(-5000, Math.min(5000, n)) * 10) / 10 : 0; };

const fine = (v: unknown) => { const n = Number(v); return Number.isFinite(n) ? Math.round(Math.max(-5000, Math.min(5000, n)) * 100) / 100 : 0; };

/** Somebody to fight: what it looks like (a creature by its number, or a person who's already standing there) and how tough it is. */
export const foe = (v: unknown) => {
  const f = obj(v), size = Number(f.size);
  return {
    ...(/^RL-[A-Za-z0-9]{6,20}$/.test(String(f.role ?? "")) ? { role: String(f.role) } : {}),     // a player who's said they'd be this one
    name: txt(f.name, 60), base: int(f.base, 0, 4294967295, 0), nameId: int(f.nameId, 0, 4294967295, 0), person: flag(f.person), level: int(f.level, 0, 3, 1),
    size: Number.isFinite(size) ? Math.round(Math.max(0.3, Math.min(4, size)) * 100) / 100 : 1, ally: flag(f.ally), betrays: flag(f.ally) && flag(f.betrays),
    t: int(f.t, 0, 100000), x: fine(f.x), y: fine(f.y), z: fine(f.z), yaw: fine(f.yaw), lift: Math.max(-10, Math.min(50, fine(f.lift))),
  };
};
const foes = (v: unknown, max: number) => arr(v, max).map(foe).filter((f) => f.base > 0);
// the medicines battles know
const MEDICINE = ["Potion", "Hi-Potion", "X-Potion", "Mega-Potion", "Ether", "Elixir", "Phoenix Down", "Antidote", "Eye Drops", "Echo Drops", "Max-Potion", "Super-Potion", "Hyper-Potion", "Ultra-Potion",
  "Hi-Ether", "Mega-Ether", "X-Ether", "Max-Ether", "Super-Ether", "Hi-Elixir"];
const IT = /^IT-[A-Za-z0-9]{6,20}$/;

/** What a battle leaves behind: the game's own idea of it, nothing, or the maker's: some with a chance each, and a wheel that lands on one. */
export function dropsOf(v: unknown) {
  const d = obj(v), mode = d.mode === "mine" || d.mode === "none" ? String(d.mode) : "";
  const list = (l: unknown) => arr(l, 10).map(obj).map((g) => ({ item: txt(g.item, 24), itemName: txt(g.itemName, 60), n: int(g.n, 1, 99, 1), chance: int(g.chance, 1, 100, 100) }))
    .filter((g) => IT.test(g.item) || MEDICINE.includes(g.item));
  return mode === "mine" ? { mode, items: list(d.items), wheel: list(d.wheel), spins: int(d.spins, 1, 3, 1) } : { mode };
}

/** Enemies met together on the way: once, in a place or wherever they've got to by then, or again and again. */
const groupOf = (v: unknown) => {
  const g = obj(v);
  return {
    foes: foes(g.foes, 5), local: flag(g.local), called: txt(g.called, 40).trim(), many: int(g.many, 1, 5, 3), level: int(g.level, 0, 3, 1), again: flag(g.again),
    t: int(g.t, 0, 100000), x: num(g.x), z: num(g.z), radius: int(g.radius, 10, 400, 60), text: txt(g.text, 300), drops: dropsOf(g.drops),
  };
};

/** Something to look at: a glint, something from the game's own furnishings and scenery, or a thing that's there already. */
const thingOf = (v: unknown) => {
  const o = obj(v), size = Number(o.size);
  return {
    name: txt(o.name, 60), look: /^(glint|none|orb|[fye]\d{1,8}|p:bg(common)?\/[a-z0-9_\/]{1,120}\.(sgb|mdl))$/.test(String(o.look)) ? String(o.look) : "glint", verb: txt(o.verb, 24), act: ["search", "touch", "look", "open", "pick", "none", "save"].includes(String(o.act)) ? String(o.act) : "search",
    seconds: int(o.seconds, 0, 60, 3), text: txt(o.text, 600), extra: flag(o.extra), size: Number.isFinite(size) && size > 0 ? Math.round(Math.max(0.1, Math.min(10, size)) * 100) / 100 : 1,
    t: int(o.t, 0, 100000), x: fine(o.x), y: fine(o.y), z: fine(o.z), yaw: fine(o.yaw), lift: Math.max(-10, Math.min(50, fine(o.lift))),
  };
};
const LINES = ["seen", "start", "hurt", "hp", "alone", "flees", "down", "lost", "turns"];

function fightOf(v: unknown) {
  const f = obj(v);
  return {
    foes: foes(f.foes, 5),
    // said when something happens: they notice you, it starts, they're first hurt, they're down to so much, their friends have gone...
    lines: arr(f.lines, 45).map((x) => { const l = obj(x); return { at: LINES.includes(String(l.at)) ? String(l.at) : "start", hp: int(l.hp, 1, 99, 50), who: int(l.who, 0, 4, 0), text: txt(l.text, 300) }; }).filter((l) => l.text.trim()),
    fleeHp: int(f.fleeHp, 0, 99, 0), fleeAlone: flag(f.fleeAlone), leaderOnly: flag(f.leaderOnly), posts: f.posts === undefined ? 1 : int(f.posts, 0, 2, 1), song: int(f.song, 0, 65535, 0), drops: dropsOf(f.drops),
  };
}

/** What's said, a line at a time, with answers. */
const talkOf = (v: unknown, max: number) => arr(v, max).map((l) => {
  const ln = obj(l);
  return {
    icon: int(ln.icon, 0, 999999, 0),
    speaker: txt(ln.speaker, 40),
    text: txt(ln.text, 600),
    // goto: -1 = carry on, -2 = end the talk, -3 = finish the quest, 0..29 = go to that step
    choices: arr(ln.choices, 4).map((c) => {
      const ch = obj(c), id = String(ch.id ?? "");
      return {
        text: txt(ch.text, 120), goto: int(ch.goto, -3, 29, -1),
        id: RULE_ID.test(id) && id !== "reward" ? id : "", if: cleanIf(ch.if, 5), then: cleanThen(ch.then, 8),
        // a check: roll this, reach that, or go somewhere else instead
        dice: DICE.test(txt(ch.dice, 20)) ? txt(ch.dice, 20).replace(/\s+/g, "") : "", need: int(ch.need, 0, 999, 0), fail: int(ch.fail, -3, 29, -1),
      };
    }),
  };
});

/** Somebody standing about, and what they say: as you come near, when they're talked to, and when they're talked to again. */
const personOf = (v: unknown) => {
  const o = obj(v), meet = txt(o.meet, 300), again = txt(o.again, 300), talk = talkOf(o.talk, 20);
  return { ...foe(v), ...(meet.trim() ? { meet } : {}), ...(again.trim() ? { again } : {}), ...(talk.length ? { talk } : {}) };
};

/** Keep only the fields we know, each trimmed to its size. */
function itemData(kind: string, v: unknown): string {
  const d = obj(v);
  const out: Obj = {
    description: txt(d.description, 2000),
    category: txt(d.category, 40),
    // where it's worn. Nothing anybody makes changes their stats or how they fight
    slot: SLOTS.includes(String(d.slot)) ? String(d.slot) : "",
    mark: /^[A-Za-z]{1,20}$/.test(String(d.mark ?? "")) ? String(d.mark) : "",   // its small icon in lists
    value: txt(d.value, 40),
    weight: txt(d.weight, 40),
    usable: flag(d.usable),
    useVerb: txt(d.useVerb, 24),
    useText: txt(d.useText, 400),
    consumable: flag(d.consumable),
    uses: int(d.uses, 1, 99, 1),               // used up after this many
    cooldown: int(d.cooldown, 0, 10080, 0),    // minutes to wait between uses
    rules: cleanRules(d.rules),
    unique: flag(d.unique),
    dice: DICE.test(txt(d.dice, 20)) ? txt(d.dice, 20).replace(/\s+/g, "") : "",
    craftNote: txt(d.craftNote, 200),
    // using it can put a condition on you (a "Drunk" for 30 minutes) or take one off ("Injured")
    aura: obj(d.aura).name ? {
      name: txt(obj(d.aura).name, 32).trim(), icon: int(obj(d.aura).icon, 0, 999999, 0),
      color: /^[0-9a-fA-F]{6}$/.test(txt(obj(d.aura).color, 6)) ? txt(obj(d.aura).color, 6) : "", minutes: int(obj(d.aura).minutes, 0, 10080, 30),
      note: txt(obj(d.aura).note, 160),
    } : null,
    clearAura: txt(d.clearAura, 32).trim(),
    glow: slotOf(d) && /^\d{1,4}-\d{1,4}-\d{1,3}$/.test(String(d.glow ?? "")) ? String(d.glow) : "",   // another weapon's effect, for looks
    // crafting: using this recipe takes these from your bag and gives the item itself
    recipe: arr(d.recipe, 6).map((r) => ({ item: txt(obj(r).item, 20), count: int(obj(r).count, 1, 99, 1) })).filter((r) => /^IT-[A-Za-z0-9]{6,20}$/.test(r.item)),
  };
  if (kind === "document") {
    out.style = STYLES.includes(String(d.style)) ? d.style : "parchment";
    out.pages = arr(d.pages, 30).map((p) => txt(p, 6000));
  }
  if (kind === "quest") {
    out.summary = txt(d.summary, 600);
    out.reward = txt(d.reward, 200);
    out.campaign = txt(d.campaign, 60).trim();   // quests that belong together, and where this one comes
    out.chapter = int(d.chapter, 0, 99, 0);
    // really handed over when it's finished, once per character
    out.rewards = arr(d.rewards, 6).map((g) => ({ item: txt(obj(g).item, 24), itemName: txt(obj(g).itemName, 60), n: int(obj(g).n, 1, 99, 1) })).filter((g) => /^IT-[A-Za-z0-9]{6,20}$/.test(g.item));
    let points = 600;                  // across the whole quest
    out.steps = arr(d.steps, 30).map((s) => {
      const st = obj(s);
      return {
        title: txt(st.title, 80),
        text: txt(st.text, 1500),
        hint: txt(st.hint, 200),
        optional: flag(st.optional), minutes: int(st.minutes, 0, 1440, 0), onFail: ["back", "on"].includes(String(st.onFail)) ? String(st.onFail) : "", failText: txt(st.failText, 300),
        card: flag(st.card), after: txt(st.after, 300),
        // the way there, drawn on the player's map; a point only names its zone when it's a new one
        trail: arr(st.trail, 200).map(obj).map((p) => ({ t: int(p.t, 0, 100000), x: num(p.x), z: num(p.z), ...(txt(p.zone, 60) ? { zone: txt(p.zone, 60) } : {}) })).filter((p) => p.t > 0 && points-- > 0),
        spots: arr(st.spots, 8).map(obj).map((p) => ({ kind: p.kind === "ambush" ? "ambush" : "message", t: int(p.t, 0, 100000), x: num(p.x), z: num(p.z), radius: int(p.radius, 3, 40, 8), speaker: txt(p.speaker, 40), text: txt(p.text, 300), foes: foes(p.foes, 4), drops: dropsOf(p.drops) })).filter((p) => p.t > 0),
        people: arr(st.people, 8).map(personOf).filter((f) => f.base > 0),            // standing about while it's this step
        // random battles on the way: whatever the player has set, none, or the maker's own
        walk: ["none", "mine"].includes(String(st.walk)) ? String(st.walk) : "", walkFoes: foes(st.walkFoes, 6), groups: arr(st.groups, 10).map(groupOf), onFoot: flag(st.onFoot), things: arr(st.things, 12).map(thingOf), find: int(st.find, 0, 12, 0), walkOften: int(st.walkOften, 0, 2, 1), pace: int(st.pace, 0, 3, 0),
        fight: obj(st.goal).kind === "battle" ? fightOf(st.fight) : null,
        // finishes by itself when you get somewhere, or have something in your bag
        goal: (() => {
          const g = obj(st.goal);
          const kind = GOALS.includes(String(g.kind)) ? String(g.kind) : "";
          if (!kind) return null;
          return {
            kind, territory: int(g.territory, 0, 100000), ward: int(g.ward, 0, 60), x: Number(g.x) || 0, z: Number(g.z) || 0, y: Number(g.y) || 0, seconds: int(g.seconds, 0, 60, 4),
            radius: int(g.radius, 3, 200, 10), zone: txt(g.zone, 60), item: txt(g.item, 20), itemName: txt(g.itemName, 60), count: int(g.count, 1, 99, 1),
            // an emote or a few words, maybe to someone in particular; an hour or a weather to wait for
            emote: int(g.emote, 0, 65535, 0), text: txt(g.text, 80).trim(), npc: int(g.npc, 0, 4294967295, 0), npcName: txt(g.npcName, 60),
            from: int(g.from, 0, 23, 0), to: int(g.to, 0, 23, 0), weather: int(g.weather, 0, 255, 0),
          };
        })(),
        dialogue: talkOf(st.dialogue, 40),
      };
    });
  }
  const s = JSON.stringify(out);
  if (new TextEncoder().encode(s).length > (kind === "quest" ? MAX_QUEST_DATA : MAX_ITEM_DATA)) throw new HttpError(400, "That item is too large. Shorten its pages or steps.");
  return s;
}

export function itemOut(r: Obj) {
  let data: unknown = {};
  try { data = JSON.parse(String(r.data ?? "{}")); } catch { data = {}; }
  return {
    id: r.id, kind: r.kind, name: r.name, icon: r.icon, quality: r.quality, data, shared: r.shared === 1,
    retired: r.retired === 1, version: r.version, maker: r.maker_name ?? "", makerWorld: r.maker_world ?? "",
    mine: r.mine === 1, updated: r.updated, by: r.by_mark ?? "",
  };
}

function fields(b: Obj) {
  const kind = KINDS.includes(String(b.kind)) ? String(b.kind) : "item";
  const name = str(b.name, 60, "name").trim();
  if (name.length < 1) throw new HttpError(400, "Give it a name.");
  return {
    kind, name,
    icon: int(b.icon, 0, 999999, 0),
    quality: int(b.quality, 0, 5, 1),
    data: itemData(kind, b.data),
    shared: flag(b.shared) ? 1 : 0,
  };
}

export const ITEM_COLS = `i.id, i.kind, i.name, i.icon, i.quality, i.data, i.shared, i.retired, i.version, i.updated,
  CASE WHEN (SELECT qn.named FROM quests qn WHERE qn.item_id = i.id) = 0 THEN '' ELSE mk.name END AS maker_name,
  CASE WHEN (SELECT qn.named FROM quests qn WHERE qn.item_id = i.id) = 0 THEN '' ELSE mk.world END AS maker_world,
  (SELECT qn.anon FROM quests qn WHERE qn.item_id = i.id AND qn.named = 0) AS by_mark`;

async function bagCount(env: Env, cid: number) {
  const r = await env.DB.prepare("SELECT COUNT(*) AS n FROM inventory WHERE character_id = ?").bind(cid).first<{ n: number }>();
  return r?.n ?? 0;
}

/** Put copies in a bag, stacking onto an existing stack of the same item (with no note) unless it's unique. */
export async function addToBag(env: Env, cid: number, itemId: string, count: number, note = "") {
  const it = await env.DB.prepare("SELECT data FROM items WHERE id = ?").bind(itemId).first<{ data: string }>();
  let unique = false;
  try { unique = !!JSON.parse(it?.data ?? "{}").unique; } catch { /* plain item */ }
  if (!unique && !note) {
    const s = await env.DB.prepare("SELECT id, count FROM inventory WHERE character_id = ? AND item_id = ? AND note = '' AND count < ? LIMIT 1")
      .bind(cid, itemId, MAX_STACK).first<{ id: number; count: number }>();
    if (s) {
      const room = MAX_STACK - s.count;
      const put = Math.min(room, count);
      await env.DB.prepare("UPDATE inventory SET count = count + ? WHERE id = ?").bind(put, s.id).run();
      count -= put;
      if (count <= 0) return;
    }
  }
  if ((await bagCount(env, cid)) >= MAX_BAG) throw new HttpError(400, "That bag is full.");
  if (unique) {
    const put = await env.DB.prepare("INSERT INTO inventory (character_id, item_id, count, note, created) SELECT ?1, ?2, 1, ?3, ?4 WHERE NOT EXISTS (SELECT 1 FROM inventory WHERE character_id = ?1 AND item_id = ?2)")
      .bind(cid, itemId, note, now()).run();
    if (!put.meta.changes) throw new HttpError(400, "They can only carry one of that.");
    return;
  }
  await env.DB.prepare("INSERT INTO inventory (character_id, item_id, count, note, created) VALUES (?,?,?,?,?)")
    .bind(cid, itemId, Math.min(count, MAX_STACK), note, now()).run();
}

export async function ownStack(env: Env, account: string, id: number) {
  const r = await env.DB.prepare(
    `SELECT v.* FROM inventory v JOIN characters ch ON ch.id = v.character_id AND ch.account_id = ? WHERE v.id = ?`)
    .bind(account, id).first<Obj>();
  if (!r) throw new HttpError(404, "That isn't in your bag any more.");
  return r;
}

export async function takeFromStack(env: Env, stack: Obj, count: number) {
  const have = Number(stack.count);
  if (count > have) throw new HttpError(400, `You only have ${have}.`);
  if (count === have) await env.DB.prepare("DELETE FROM inventory WHERE id = ?").bind(stack.id).run();
  else await env.DB.prepare("UPDATE inventory SET count = count - ? WHERE id = ?").bind(count, stack.id).run();
}

export function rollDice(spec: string) {
  const m = DICE.exec(spec);
  if (!m) return null;
  const n = Math.max(1, Math.min(20, Number(m[1]))), sides = Math.max(2, Math.min(1000, Number(m[2])));
  const add = m[3] ? Number(m[3].replace(/\s+/g, "")) : 0;
  const rolls: number[] = [];
  const rnd = crypto.getRandomValues(new Uint32Array(n));
  for (let i = 0; i < n; i++) rolls.push(1 + (rnd[i] % sides));
  return { spec, rolls, total: rolls.reduce((a, b) => a + b, 0) + add };
}

/** Return everything still waiting in old gives to whoever sent it. */
export async function expireTrades(env: Env) {
  const old = await env.DB.prepare("SELECT * FROM trades WHERE status = 'open' AND max(created, deliver_at) < ? LIMIT 200")
    .bind(now() - TRADE_DAYS * 24 * HOUR).all<Obj>();
  for (const t of old.results) {
    try { await addToBag(env, Number(t.from_char), String(t.item_id), Number(t.count), String(t.note ?? "")); } catch { /* bag full: it's lost to the void below */ }
    await env.DB.prepare("UPDATE trades SET status = 'expired', decided = ? WHERE id = ?").bind(now(), t.id).run();
  }
}

// ---------- stashes ----------

function stashOut(s: Obj, viewer: string | null, items?: Obj[]) {
  return {
    id: s.id, name: s.name, icon: s.icon, world: s.world, dc: s.dc, territory: s.territory, map: s.map, zone: s.zone,
    ward: s.ward, plot: s.plot, x: viewer ? s.x : null, y: viewer ? s.y : null, z: viewer ? s.z : null,
    hiddenScan: s.hidden_scan === 1, locked: s.locked === 1, mine: !!viewer && s.account_id === viewer,
    owner: s.owner_name ?? "", ownerWorld: s.owner_world ?? "", count: s.n ?? undefined, updated: s.updated,
    items: items?.map((r) => ({ id: r.sid, count: r.count, note: r.note, item: itemOut(r) })),
  };
}

type Where = { world: string; territory: number; ward: number; x: number; y: number; z: number };
function where(b: Obj): Where {
  const n = (v: unknown) => { const x = Number(v); if (!Number.isFinite(x)) throw new HttpError(400, "Where are you?"); return Math.round(x * 100) / 100; };
  return { world: String(b.world ?? "").trim().slice(0, 20), territory: int(b.territory, 0, 100000), ward: int(b.ward, 0, 60), x: n(b.x), y: n(b.y), z: n(b.z) };
}
function near(s: Obj, w: Where) {
  if (String(s.world).toLowerCase() !== w.world.toLowerCase() || Number(s.territory) !== w.territory || Number(s.ward) !== w.ward) return false;
  const dx = Number(s.x) - w.x, dy = Number(s.y) - w.y, dz = Number(s.z) - w.z;
  return Math.sqrt(dx * dx + dy * dy + dz * dz) <= STASH_REACH;
}

async function stashContents(env: Env, id: string) {
  const r = await env.DB.prepare(
    `SELECT si.id AS sid, si.count, si.note, ${ITEM_COLS}
     FROM stash_items si JOIN items i ON i.id = si.item_id AND i.hidden = 0 LEFT JOIN characters mk ON mk.id = i.character_id
     WHERE si.stash_id = ? ORDER BY si.created`).bind(id).all<Obj>();
  return r.results;
}

// ---------- routes ----------

export async function extendedRoutes(req: Request, env: Env, m: string, path: string, url: URL): Promise<Response | null> {
  // ===== the Workshop: things you've made =====
  if (m === "GET" && path === "/items/mine") {
    const account = await auth(req, env);
    const r = await env.DB.prepare(
      `SELECT ${ITEM_COLS}, 1 AS mine FROM items i LEFT JOIN characters mk ON mk.id = i.character_id
       WHERE i.account_id = ? AND i.retired = 0 ORDER BY i.updated DESC LIMIT ?`).bind(account, MAX_BLUEPRINTS).all<Obj>();
    return json({ results: r.results.map(itemOut) });
  }

  if (m === "POST" && path === "/items") {
    const account = await auth(req, env);
    await limit(env, `items:${account}`, 60, HOUR);
    const b = await body<Obj>(req);
    const c = await ownCharacter(env, account, int(b.characterId, 0, 1e12));
    const n = await env.DB.prepare("SELECT COUNT(*) AS n FROM items WHERE account_id = ? AND retired = 0").bind(account).first<{ n: number }>();
    if ((n?.n ?? 0) >= MAX_BLUEPRINTS) throw new HttpError(400, `You can keep up to ${MAX_BLUEPRINTS} creations. Delete some old ones first.`);
    const f = fields(b);
    const id = "IT-" + randomToken(9).replace(/[-_]/g, "x");
    const t = now();
    await env.DB.prepare(
      "INSERT INTO items (id, account_id, character_id, kind, name, icon, quality, data, shared, created, updated) VALUES (?,?,?,?,?,?,?,?,?,?,?)")
      .bind(id, account, c.id, f.kind, f.name, f.icon, f.quality, f.data, f.shared, t, t).run();
    if (flag(b.addCopy)) await addToBag(env, Number(c.id), id, 1);
    return json({ ok: true, id });
  }

  const im = path.match(/^\/items\/(IT-[A-Za-z0-9]{6,20})(\/copies)?$/);
  if (im) {
    const id = im[1];
    if (m === "GET" && !im[2]) {
      throttle(`item:${req.headers.get("cf-connecting-ip") ?? ""}`, 120, 60_000);
      const viewer = await optionalAuth(req, env);
      const r = await env.DB.prepare(`SELECT ${ITEM_COLS}, (i.account_id = ?) AS mine FROM items i LEFT JOIN characters mk ON mk.id = i.character_id WHERE i.id = ? AND i.hidden = 0`)
        .bind(viewer ?? "", id).first<Obj>();
      if (!r || r.kind === "quest" && !await mayPlay(env, viewer, id)) throw new HttpError(404, "No item with that code.");
      return json(itemOut(r));
    }
    const account = await auth(req, env);
    const it = await env.DB.prepare("SELECT * FROM items WHERE id = ? AND account_id = ?").bind(id, account).first<Obj>();
    if (!it) throw new HttpError(404, "That isn't one of your creations.");
    if (m === "PUT" && !im[2]) {
      await limit(env, it.kind === "quest" ? `quests:${account}` : `items:${account}`, it.kind === "quest" ? 240 : 60, HOUR);
      const f = fields({ ...(await body<Obj>(req)), kind: it.kind });
      await env.DB.prepare("UPDATE items SET name = ?, icon = ?, quality = ?, data = ?, shared = ?, version = version + 1, updated = ? WHERE id = ?")
        .bind(f.name, f.icon, f.quality, f.data, f.shared, now(), id).run();
      if (it.kind === "quest") await refreshCard(env, id, f.data);
      return json({ ok: true });
    }
    if (m === "DELETE" && !im[2]) {
      await env.DB.prepare("UPDATE items SET retired = 1, updated = ? WHERE id = ?").bind(now(), id).run();
      return json({ ok: true });
    }
    // add copies of my own creation to one of my characters' bags
    if (m === "POST" && im[2]) {
      if (it.retired === 1) throw new HttpError(400, "That creation was deleted.");
      throttle(`copies:${account}`, 200, HOUR);
      const b = await body<Obj>(req);
      const c = await ownCharacter(env, account, int(b.characterId, 0, 1e12));
      await addToBag(env, Number(c.id), id, int(b.count, 1, 99, 1));
      return json({ ok: true });
    }
  }

  // A document's or quest's rules: what a link, an answer or finishing gives, takes and changes.
  const rm = path.match(/^\/items\/(IT-[A-Za-z0-9]{6,20})\/run$/);
  if (m === "POST" && rm) {
    const account = await auth(req, env);
    throttle(`run:${account}`, 600, HOUR);
    const b = await body<Obj>(req);
    const c = await ownCharacter(env, account, int(b.characterId, 0, 1e12));
    const it = await env.DB.prepare("SELECT id, account_id, kind, name, data FROM items WHERE id = ? AND hidden = 0").bind(rm[1]).first<Obj>();
    if (!it || it.kind === "item") throw new HttpError(404, "That isn't here any more.");
    const has = await env.DB.prepare("SELECT 1 AS x FROM inventory WHERE character_id = ? AND item_id = ? LIMIT 1").bind(c.id, it.id).first();
    if (!has) throw new HttpError(400, `You need ${it.name} in your bag for that.`);
    const res = await runRules(env, Number(c.id), it, arr(b.rules, 30).map(String), null);
    return json({ ok: true, ...res });
  }

  // Import by share code: one copy of something its maker has marked "Anyone with the code".
  if (m === "POST" && path === "/items/import") {
    const account = await auth(req, env);
    await limit(env, `import:${account}`, 30, HOUR);
    const b = await body<Obj>(req);
    const c = await ownCharacter(env, account, int(b.characterId, 0, 1e12));
    const code = str(b.code, 40, "code").trim();
    const it = await env.DB.prepare("SELECT id, account_id, kind, shared, retired, hidden FROM items WHERE id = ?").bind(code).first<Obj>();
    if (!it || it.hidden === 1 || it.retired === 1 || (it.shared !== 1 && it.account_id !== account) || it.kind === "quest" && !await mayPlay(env, account, code))
      throw new HttpError(404, "Nothing to import with that code (or its maker hasn't shared it).");
    await addToBag(env, Number(c.id), code, 1);
    return json({ ok: true });
  }

  // ===== the bag =====
  if (m === "GET" && path === "/inventory") {
    const account = await auth(req, env);
    const c = await ownCharacter(env, account, int(url.searchParams.get("characterId"), 0, 1e12));
    const r = await env.DB.prepare(
      `SELECT v.id AS vid, v.count, v.note, v.shown, v.slot, v.created AS got, v.spent, v.used_at, ${ITEM_COLS}, (i.account_id = ?) AS mine
       FROM inventory v JOIN items i ON i.id = v.item_id LEFT JOIN characters mk ON mk.id = i.character_id
       WHERE v.character_id = ? AND i.hidden = 0 ORDER BY v.created`).bind(account, c.id).all<Obj>();
    const open = await env.DB.prepare("SELECT COUNT(*) AS n FROM trades WHERE to_char = ? AND status = 'open' AND deliver_at <= ?").bind(c.id, now()).first<{ n: number }>();
    return json({
      results: r.results.map((x) => ({ id: x.vid, count: x.count, note: x.note, shown: x.shown === 1, slot: String(x.slot ?? ""), got: x.got, spent: Number(x.spent ?? 0), usedAt: Number(x.used_at ?? 0), item: itemOut(x) })),
      size: MAX_BAG, incoming: open?.n ?? 0, open: Number(c.open_bag ?? 0) === 1,
    });
  }

  // Open bag: anyone can browse everything this character carries on their profile (not just what they show)
  if (m === "PUT" && path === "/inventory/open") {
    const account = await auth(req, env);
    const b = await body<Obj>(req);
    const c = await ownCharacter(env, account, int(b.characterId, 0, 1e12));
    await env.DB.prepare("UPDATE characters SET open_bag = ? WHERE id = ?").bind(flag(b.open) ? 1 : 0, c.id).run();
    return json({ ok: true });
  }

  const vm = path.match(/^\/inventory\/(\d+)(?:\/(use|give))?$/);
  if (vm) {
    const account = await auth(req, env);
    const stack = await ownStack(env, account, Number(vm[1]));
    if (m === "PUT" && !vm[2]) {
      const b = await body<Obj>(req);
      const note = b.note === undefined ? String(stack.note ?? "") : str(b.note, 200, "note");
      const shown = b.shown === undefined ? Number(stack.shown ?? 0) : flag(b.shown) ? 1 : 0;
      if (shown === 1 && Number(stack.shown) !== 1) {
        const n = await env.DB.prepare("SELECT COUNT(*) AS n FROM inventory WHERE character_id = ? AND shown = 1").bind(stack.character_id).first<{ n: number }>();
        if ((n?.n ?? 0) >= MAX_SHOWN) throw new HttpError(400, `You can show up to ${MAX_SHOWN} things at once.`);
      }
      // equipping: one thing per slot, only plain items (not letters or quests); equipped things are on show
      let slot = String(stack.slot ?? "");
      if (b.slot !== undefined) {
        slot = String(b.slot ?? "");
        if (slot !== "" && !SLOTS.includes(slot)) throw new HttpError(400, "That isn't an equipment slot.");
        if (slot !== "") {
          const kind = await env.DB.prepare("SELECT kind FROM items WHERE id = ?").bind(stack.item_id).first<{ kind: string }>();
          if (kind?.kind !== "item") throw new HttpError(400, "Only items can be equipped.");
          await env.DB.prepare("UPDATE inventory SET slot = '' WHERE character_id = ? AND slot = ? AND id <> ?").bind(stack.character_id, slot, stack.id).run();
        }
      }
      await env.DB.prepare("UPDATE inventory SET note = ?, shown = ?, slot = ? WHERE id = ?").bind(note, shown, slot, stack.id).run();
      return json({ ok: true });
    }
    if (m === "DELETE" && !vm[2]) {
      const count = int(url.searchParams.get("count"), 1, MAX_STACK, Number(stack.count));
      await takeFromStack(env, stack, Math.min(count, Number(stack.count)));
      return json({ ok: true });
    }
    if (m === "POST" && vm[2] === "use") {
      throttle(`use:${account}`, 600, HOUR);
      const b = await body<Obj>(req).catch(() => ({}) as Obj);
      const it = await env.DB.prepare("SELECT id, account_id, kind, data FROM items WHERE id = ?").bind(stack.item_id).first<Obj>();
      let d: Obj = {};
      try { d = JSON.parse(String(it?.data ?? "{}")); } catch { d = {}; }
      const t = now(), wait = int(d.cooldown, 0, 10080, 0) * 60_000, since = t - Number(stack.used_at ?? 0);
      if (wait && since < wait) {
        const left = Math.ceil((wait - since) / 60_000);
        throw new HttpError(400, `Not yet. You can use it again in ${left >= 60 ? `${Math.floor(left / 60)}h ${left % 60}m` : `${left} minute${left === 1 ? "" : "s"}`}.`);
      }
      if (wait) {
        const r = await env.DB.prepare("UPDATE inventory SET used_at = ? WHERE id = ? AND used_at = ?").bind(t, stack.id, Number(stack.used_at ?? 0)).run();
        if (!r.meta.changes) throw new HttpError(409, "You just used it.");
      }
      const roll = d.dice ? rollDice(String(d.dice)) : null;
      // its rules: the plugin says which ones hold as far as it can see, and the rest is decided here
      let res: Ran = { ran: [], failed: [], tried: false, gave: [], took: [], aura: "" };
      const rules = usedRules(d);
      try {
        if (it && rules.length) res = await runRules(env, Number(stack.character_id), it, arr(b.rules, 30).map(String), roll?.total ?? null);
      } catch (e) {
        if (wait) await env.DB.prepare("UPDATE inventory SET used_at = ? WHERE id = ?").bind(Number(stack.used_at ?? 0), stack.id).run();
        throw e;
      }
      // a locked chest isn't used up by finding out it's locked, but a try that came down to luck is
      const counts = rules.length === 0 || res.ran.length > 0 || res.tried;
      if (!counts && wait) await env.DB.prepare("UPDATE inventory SET used_at = ? WHERE id = ?").bind(Number(stack.used_at ?? 0), stack.id).run();
      const uses = int(d.uses, 1, 99, 1), spent = Number(stack.spent ?? 0) + 1;
      let left = Number(stack.count), usesLeft = 0, gone = false;
      if (d.consumable && counts) {
        if (spent < uses) { await env.DB.prepare("UPDATE inventory SET spent = ? WHERE id = ?").bind(spent, stack.id).run(); usesLeft = uses - spent; }
        else {
          // the rules may have taken from this same stack, so go by what's there now
          await env.DB.prepare("UPDATE inventory SET count = count - 1, spent = 0 WHERE id = ?").bind(stack.id).run();
          await env.DB.prepare("DELETE FROM inventory WHERE id = ? AND count <= 0").bind(stack.id).run();
          left--; gone = true;
        }
      }
      const a = obj(d.aura);
      const own = counts ? await changeAuras(env, Number(stack.character_id), a.name ? [a] : [], d.clearAura ? [String(d.clearAura)] : []) : "";
      return json({ ok: true, roll, used: gone, left, usesLeft, counted: counts, aura: [own, res.aura].filter(Boolean).join(" "), ran: res.ran, failed: res.failed, gave: res.gave, took: res.took });
    }
    if (m === "POST" && vm[2] === "give") {
      await limit(env, `give:${account}`, 60, HOUR);
      const b = await body<Obj>(req);
      const count = int(b.count, 1, MAX_STACK, 1);
      const to = await env.DB.prepare(
        "SELECT ch.id, ch.account_id FROM characters ch JOIN accounts a ON a.id = ch.account_id AND a.banned = 0 WHERE ch.name_key = ?")
        .bind(nameKey(String(b.toName ?? ""), String(b.toWorld ?? ""))).first<Obj>();
      if (!to) throw new HttpError(404, "They aren't on Commsphere yet, so they can't receive items.");
      if (Number(to.id) === Number(stack.character_id)) throw new HttpError(400, "That's already yours.");
      const open = await env.DB.prepare("SELECT COUNT(*) AS n FROM trades WHERE from_char = ? AND status = 'open'").bind(stack.character_id).first<{ n: number }>();
      if ((open?.n ?? 0) >= MAX_OPEN_GIVES) throw new HttpError(400, "You have a lot of gifts still waiting. Wait for some to be answered.");
      await takeFromStack(env, stack, count);
      // letters can be sent to arrive later (up to a week)
      const delay = int(b.delayMinutes, 0, 7 * 24 * 60, 0);
      await env.DB.prepare("INSERT INTO trades (from_char, to_char, item_id, count, note, message, deliver_at, created) VALUES (?,?,?,?,?,?,?,?)")
        .bind(stack.character_id, to.id, stack.item_id, count, stack.note ?? "", str(b.message, 300, "message"), delay ? now() + delay * 60_000 : 0, now()).run();
      return json({ ok: true });
    }
  }

  // What someone carries openly: only the things they ticked "Show to others" on. Anyone can look.
  if (m === "GET" && path === "/carried") {
    throttle(`carried:${req.headers.get("cf-connecting-ip") ?? ""}`, 120, 60_000);
    const viewer = await optionalAuth(req, env);
    const ch = await env.DB.prepare(
      `SELECT ch.id, ch.name, ch.world, ch.open_bag FROM characters ch JOIN accounts a ON a.id = ch.account_id AND a.banned = 0
       WHERE ch.name_key = ? AND ch.listed = 1`).bind(nameKey(String(url.searchParams.get("name") ?? ""), String(url.searchParams.get("world") ?? ""))).first<Obj>();
    if (!ch) return json({ found: false, results: [] });
    const r = await env.DB.prepare(
      `SELECT v.id AS vid, v.count, v.shown, v.slot, ${ITEM_COLS}, (i.account_id = ?) AS mine
       FROM inventory v JOIN items i ON i.id = v.item_id AND i.hidden = 0 LEFT JOIN characters mk ON mk.id = i.character_id
       WHERE v.character_id = ? AND (? = 1 OR v.shown = 1 OR v.slot <> '') ORDER BY v.created LIMIT ?`)
      .bind(viewer ?? "", ch.id, Number(ch.open_bag ?? 0), MAX_BAG).all<Obj>();
    const openBag = Number(ch.open_bag ?? 0) === 1;
    // what they carry is on show, but not what quests and letters say inside
    return json({
      found: true, name: ch.name, world: ch.world, open: openBag,
      results: r.results.map((x) => {
        const it = itemOut(x) as Record<string, unknown> & { data: Obj; kind: string };
        delete it.data.rules;   // what it does when used stays a surprise
        if (it.kind !== "item") it.data = { description: String(it.data.description ?? ""), category: String(it.data.category ?? "") };
        return { id: x.vid, count: x.count, note: "", shown: openBag || x.shown === 1, slot: String(x.slot ?? ""), item: it };
      }),
    });
  }

  // ===== giving =====
  if (m === "GET" && path === "/trades") {
    const account = await auth(req, env);
    const c = await ownCharacter(env, account, int(url.searchParams.get("characterId"), 0, 1e12));
    const since = now() - TRADE_DAYS * 24 * HOUR;
    const r = await env.DB.prepare(
      `SELECT t.id AS tid, t.from_char, t.to_char, t.count, t.note, t.message, t.status, t.created AS tcreated, t.decided, t.deliver_at, f.name AS from_name, f.world AS from_world, o.name AS to_name, o.world AS to_world, ${ITEM_COLS}, (i.account_id = ?) AS mine
       FROM trades t JOIN items i ON i.id = t.item_id LEFT JOIN characters mk ON mk.id = i.character_id
       JOIN characters f ON f.id = t.from_char JOIN characters o ON o.id = t.to_char
       WHERE (t.to_char = ? OR t.from_char = ?) AND (t.status = 'open' OR t.created > ?)
         AND (t.from_char = ? OR t.deliver_at <= ?)
       ORDER BY t.id DESC LIMIT 100`).bind(account, c.id, c.id, since, c.id, now()).all<Obj>();
    return json({
      results: r.results.map((t) => ({
        id: t.tid, incoming: Number(t.to_char) === Number(c.id), from: t.from_name, fromWorld: t.from_world, to: t.to_name, toWorld: t.to_world,
        count: t.count, note: t.note, message: t.message, status: t.status, created: Math.max(Number(t.tcreated), Number(t.deliver_at ?? 0)), decided: t.decided ?? null,
        deliverAt: Number(t.deliver_at ?? 0), item: itemOut(t),
      })),
    });
  }

  const tm = path.match(/^\/trades\/(\d+)\/(accept|decline|cancel)$/);
  if (m === "POST" && tm) {
    const account = await auth(req, env);
    const t = await env.DB.prepare(
      `SELECT t.*, o.account_id AS to_acc, f.account_id AS from_acc FROM trades t JOIN characters o ON o.id = t.to_char JOIN characters f ON f.id = t.from_char WHERE t.id = ?`)
      .bind(Number(tm[1])).first<Obj>();
    if (!t || t.status !== "open") throw new HttpError(404, "That gift has already been answered.");
    const what = tm[2];
    if (what === "cancel" ? t.from_acc !== account : t.to_acc !== account) throw new HttpError(403, "That isn't yours to answer.");
    if (what !== "cancel" && Number(t.deliver_at ?? 0) > now()) throw new HttpError(404, "That hasn't arrived yet.");
    // claim it first, so a double click can't hand it over twice
    const claim = await env.DB.prepare("UPDATE trades SET status = ?, decided = ? WHERE id = ? AND status = 'open'")
      .bind(what === "accept" ? "accepted" : what === "decline" ? "declined" : "cancelled", now(), t.id).run();
    if (!claim.meta.changes) throw new HttpError(409, "That gift has already been answered.");
    const target = what === "accept" ? Number(t.to_char) : Number(t.from_char);
    try { await addToBag(env, target, String(t.item_id), Number(t.count), String(t.note ?? "")); }
    catch (e) {
      await env.DB.prepare("UPDATE trades SET status = 'open', decided = NULL WHERE id = ?").bind(t.id).run();
      throw e;
    }
    return json({ ok: true });
  }

  // ===== stashes =====
  if (m === "POST" && path === "/stashes") {
    const account = await auth(req, env);
    await limit(env, `stash:${account}`, 30, HOUR);
    const b = await body<Obj>(req);
    const c = await ownCharacter(env, account, int(b.characterId, 0, 1e12));
    const n = await env.DB.prepare("SELECT COUNT(*) AS n FROM stashes WHERE character_id = ?").bind(c.id).first<{ n: number }>();
    if ((n?.n ?? 0) >= MAX_STASHES) throw new HttpError(400, `You can have ${MAX_STASHES} stashes. Pick one up first.`);
    const w = where(b);
    const dc = dcOfWorld(w.world);
    if (!dc) throw new HttpError(400, "Unknown world.");
    const name = str(b.name, 40, "name").trim() || "Stash";
    const id = "ST-" + randomToken(9).replace(/[-_]/g, "x");
    const t = now();
    await env.DB.prepare(
      `INSERT INTO stashes (id, account_id, character_id, name, icon, world, dc, territory, map, zone, ward, plot, x, y, z, hidden_scan, locked, created, updated)
       VALUES (?,?,?,?,?,?,?,?,?,?,?,?,?,?,?,?,?,?,?)`)
      .bind(id, account, c.id, name, int(b.icon, 0, 999999), w.world, dc, w.territory, int(b.map, 0, 100000), txt(b.zone, 60) || "Somewhere",
        w.ward, int(b.plot, 0, 99), w.x, w.y, w.z, flag(b.hiddenScan) ? 1 : 0, flag(b.locked) ? 1 : 0, t, t).run();
    return json({ ok: true, id });
  }

  if (m === "GET" && path === "/stashes/mine") {
    const account = await auth(req, env);
    const r = await env.DB.prepare(
      `SELECT s.*, ch.name AS owner_name, ch.world AS owner_world, (SELECT COUNT(*) FROM stash_items si WHERE si.stash_id = s.id) AS n
       FROM stashes s JOIN characters ch ON ch.id = s.character_id WHERE s.account_id = ? ORDER BY s.created`).bind(account).all<Obj>();
    return json({ results: r.results.map((s) => stashOut(s, account)) });
  }

  // Scan a zone for stashes (the ones not hidden from Scan, plus your own).
  if (m === "GET" && path === "/stashes") {
    const viewer = await auth(req, env);
    throttle(`stashes:${viewer}`, 60, 60_000);
    const world = (url.searchParams.get("world") ?? "").trim().slice(0, 20);
    const territory = int(url.searchParams.get("territory"), 0, 100000);
    const ward = url.searchParams.has("ward") ? int(url.searchParams.get("ward"), 0, 60) : -1;
    if (!world || !territory) throw new HttpError(400, "Which zone?");
    const r = await env.DB.prepare(
      `SELECT s.*, ch.name AS owner_name, ch.world AS owner_world, (SELECT COUNT(*) FROM stash_items si WHERE si.stash_id = s.id) AS n
       FROM stashes s JOIN characters ch ON ch.id = s.character_id JOIN accounts a ON a.id = s.account_id AND a.banned = 0
       WHERE lower(s.world) = lower(?) AND s.territory = ? AND (? < 0 OR s.ward = ?) AND s.hidden = 0 AND (s.hidden_scan = 0 OR s.account_id = ?)
       LIMIT 200`).bind(world, territory, ward, ward, viewer).all<Obj>();
    return json({ results: r.results.map((s) => stashOut(s, viewer)) });
  }

  // Stashes within reach of where you're standing, hidden ones included: walking up to a box finds it.
  if (m === "POST" && path === "/stashes/near") {
    const viewer = await auth(req, env);
    throttle(`stashnear:${viewer}`, 30, 60_000);
    const w = where(await body<Obj>(req));
    const r = await env.DB.prepare(
      `SELECT s.*, ch.name AS owner_name, ch.world AS owner_world, (SELECT COUNT(*) FROM stash_items si WHERE si.stash_id = s.id) AS n
       FROM stashes s JOIN characters ch ON ch.id = s.character_id JOIN accounts a ON a.id = s.account_id AND a.banned = 0
       WHERE lower(s.world) = lower(?) AND s.territory = ? AND s.ward = ? AND s.hidden = 0
         AND abs(s.x - ?) <= ? AND abs(s.z - ?) <= ? LIMIT 50`)
      .bind(w.world, w.territory, w.ward, w.x, STASH_REACH, w.z, STASH_REACH).all<Obj>();
    return json({ results: r.results.filter((s) => near(s, w)).map((s) => stashOut(s, viewer)) });
  }

  const sm = path.match(/^\/stashes\/(ST-[A-Za-z0-9]{6,20})(?:\/(open|take|put))?$/);
  if (sm) {
    const account = await auth(req, env);
    const s = await env.DB.prepare(
      "SELECT s.*, ch.name AS owner_name, ch.world AS owner_world FROM stashes s JOIN characters ch ON ch.id = s.character_id WHERE s.id = ? AND s.hidden = 0")
      .bind(sm[1]).first<Obj>();
    if (!s) throw new HttpError(404, "That stash is gone.");
    const mine = s.account_id === account;
    const what = sm[2] ?? "";

    if (m === "PUT" && !what) {
      if (!mine) throw new HttpError(403, "That isn't your stash.");
      const b = await body<Obj>(req);
      const name = str(b.name, 40, "name").trim() || String(s.name);
      let pos = { x: s.x, y: s.y, z: s.z, world: s.world, territory: s.territory, ward: s.ward, map: s.map, zone: s.zone, plot: s.plot, dc: s.dc };
      if (flag(b.move)) {
        const w = where(b);
        const dc = dcOfWorld(w.world);
        if (!dc) throw new HttpError(400, "Unknown world.");
        pos = { ...w, map: int(b.map, 0, 100000), zone: txt(b.zone, 60) || "Somewhere", plot: int(b.plot, 0, 99), dc };
      }
      await env.DB.prepare(
        `UPDATE stashes SET name = ?, icon = ?, hidden_scan = ?, locked = ?, world = ?, dc = ?, territory = ?, map = ?, zone = ?, ward = ?, plot = ?, x = ?, y = ?, z = ?, updated = ? WHERE id = ?`)
        .bind(name, int(b.icon, 0, 999999, Number(s.icon)), flag(b.hiddenScan) ? 1 : 0, flag(b.locked) ? 1 : 0,
          pos.world, pos.dc, pos.territory, pos.map, pos.zone, pos.ward, pos.plot, pos.x, pos.y, pos.z, now(), s.id).run();
      return json({ ok: true });
    }

    // pick it up: everything inside goes back to the character who placed it
    if (m === "DELETE" && !what) {
      if (!mine) throw new HttpError(403, "That isn't your stash.");
      const inside = await env.DB.prepare("SELECT * FROM stash_items WHERE stash_id = ?").bind(s.id).all<Obj>();
      let lost = 0;
      for (const r of inside.results) {
        try { await addToBag(env, Number(s.character_id), String(r.item_id), Number(r.count), String(r.note ?? "")); } catch { lost++; }
      }
      if (lost && !flag(url.searchParams.get("force"))) throw new HttpError(400, "Your bag is too full to take everything back. Make room, or empty the stash first.");
      await env.DB.prepare("DELETE FROM stash_items WHERE stash_id = ?").bind(s.id).run();
      await env.DB.prepare("DELETE FROM stashes WHERE id = ?").bind(s.id).run();
      return json({ ok: true });
    }

    const b = m === "POST" ? await body<Obj>(req) : {};
    // opening, taking and putting need you standing at the box; the owner can always look inside
    if (what && !(mine && what === "open")) {
      if (!near(s, where(b))) throw new HttpError(400, `Walk up to the stash first (within ${STASH_REACH} yalms).`);
    }

    if (m === "POST" && what === "open") {
      return json(stashOut(s, account, await stashContents(env, String(s.id))));
    }

    if (m === "POST" && what === "take") {
      throttle(`stashtake:${account}`, 200, HOUR);
      const c = await ownCharacter(env, account, int(b.characterId, 0, 1e12));
      const row = await env.DB.prepare("SELECT * FROM stash_items WHERE id = ? AND stash_id = ?").bind(int(b.slot, 0, 1e12), s.id).first<Obj>();
      if (!row) throw new HttpError(404, "Someone already took that.");
      const count = Math.min(int(b.count, 1, MAX_STACK, 1), Number(row.count));
      // remove first so two people can't both take the last one
      const upd = count >= Number(row.count)
        ? await env.DB.prepare("DELETE FROM stash_items WHERE id = ? AND count = ?").bind(row.id, row.count).run()
        : await env.DB.prepare("UPDATE stash_items SET count = count - ? WHERE id = ? AND count >= ?").bind(count, row.id, count).run();
      if (!upd.meta.changes) throw new HttpError(409, "Someone got there first. Open it again.");
      try { await addToBag(env, Number(c.id), String(row.item_id), count, String(row.note ?? "")); }
      catch (e) {
        await env.DB.prepare("INSERT INTO stash_items (stash_id, item_id, count, note, added_by, created) VALUES (?,?,?,?,?,?)")
          .bind(s.id, row.item_id, count, row.note ?? "", row.added_by, row.created).run();
        throw e;
      }
      return json({ ok: true });
    }

    if (m === "POST" && what === "put") {
      if (s.locked === 1 && !mine) throw new HttpError(403, "Only its owner can put things in this stash.");
      throttle(`stashput:${account}`, 200, HOUR);
      const stack = await ownStack(env, account, int(b.inventoryId, 0, 1e12));
      const count = Math.min(int(b.count, 1, MAX_STACK, 1), Number(stack.count));
      const n = await env.DB.prepare("SELECT COUNT(*) AS n FROM stash_items WHERE stash_id = ?").bind(s.id).first<{ n: number }>();
      const same = await env.DB.prepare("SELECT id FROM stash_items WHERE stash_id = ? AND item_id = ? AND note = ? AND count + ? <= ? LIMIT 1")
        .bind(s.id, stack.item_id, stack.note ?? "", count, MAX_STACK).first<{ id: number }>();
      if (!same && (n?.n ?? 0) >= MAX_STASH_SLOTS) throw new HttpError(400, "That stash is full.");
      await takeFromStack(env, stack, count);
      if (same) await env.DB.prepare("UPDATE stash_items SET count = count + ? WHERE id = ?").bind(count, same.id).run();
      else await env.DB.prepare("INSERT INTO stash_items (stash_id, item_id, count, note, added_by, created) VALUES (?,?,?,?,?,?)")
        .bind(s.id, stack.item_id, count, stack.note ?? "", stack.character_id, now()).run();
      await env.DB.prepare("UPDATE stashes SET updated = ? WHERE id = ?").bind(now(), s.id).run();
      return json({ ok: true });
    }
  }

  return null;
}
