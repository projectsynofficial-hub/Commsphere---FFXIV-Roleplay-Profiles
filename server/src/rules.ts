/**
 * What makes Workshop things react: "when this happens, if that's true, then do these".
 *
 * A rule sits on an item, a document or a quest; an answer in a quest's talk can carry one too. The plugin works out
 * what only it can see (where you are, the time, what a quest remembers) and asks for the rules that passed. Everything
 * that changes a bag is decided here: what's given and taken is read from the maker's own saved copy, and a quest's or
 * document's gifts are handed over once per character.
 *
 * No rule can say, emote or run anything in the game as you.
 */
import { Env, HttpError, now, cleanAuras, liveAuras } from "./core";
import { addToBag, MAX_BAG } from "./extended";

type Obj = Record<string, unknown>;
const obj = (v: unknown): Obj => (v && typeof v === "object" && !Array.isArray(v) ? (v as Obj) : {});
const arr = (v: unknown, max: number): unknown[] => (Array.isArray(v) ? v.slice(0, max) : []);
const int = (v: unknown, lo: number, hi: number, d = lo) => {
  const n = Math.floor(Number(v));
  return Number.isFinite(n) ? Math.max(lo, Math.min(hi, n)) : d;
};
const txt = (v: unknown, max: number) => (typeof v === "string" ? v.slice(0, max) : "");
const ITEM = /^IT-[A-Za-z0-9]{6,20}$/;
const itemId = (v: unknown) => (ITEM.test(txt(v, 24)) ? String(v) : "");
export const RULE_ID = /^[A-Za-z0-9]{4,12}$/;

const WHENS = ["used", "opened", "link", "started", "step", "finished"];
const IFS = ["knows", "unknown", "item", "noitem", "condition", "nocondition", "roll", "rollunder", "chance", "time", "place"];
const THENS = ["say", "give", "take", "doc", "quest", "remember", "forget", "aura", "cure", "step"];
const NEEDS_ITEM = ["item", "noitem", "give", "take", "doc", "quest"];
const NEEDS_TEXT = ["knows", "unknown", "condition", "nocondition", "say", "remember", "forget", "aura", "cure"];

export type Rule = { id: string; when: string; arg: string; step: number; if: Obj[]; then: Obj[]; otherwise: string; once: boolean };

function part(v: unknown, kinds: string[]): Obj | null {
  const p = obj(v), kind = String(p.kind);
  if (!kinds.includes(kind)) return null;
  const out: Obj = {
    kind, text: txt(p.text, kind === "say" ? 400 : 60).trim(), item: itemId(p.item), itemName: txt(p.itemName, 60),
    n: int(p.n, 0, 100000, 0), m: int(p.m, 0, 100000, 0),
  };
  if (NEEDS_ITEM.includes(kind) && !out.item) return null;
  if (NEEDS_TEXT.includes(kind) && !out.text) return null;
  if (["item", "noitem", "give", "take"].includes(kind)) out.n = int(p.n, 1, 99, 1);
  if (kind === "aura") { out.n = int(p.n, 0, 10080, 30); out.icon = int(p.icon, 0, 999999, 0); }
  if (kind === "place") out.n = int(p.n, 1, 100000, 1);
  return out;
}
export const cleanIf = (v: unknown, max: number) => arr(v, max).map((p) => part(p, IFS)).filter((p): p is Obj => !!p);
export const cleanThen = (v: unknown, max: number) => arr(v, max).map((p) => part(p, THENS)).filter((p): p is Obj => !!p);

export function cleanRules(v: unknown): Rule[] {
  const seen = new Set<string>();
  const out: Rule[] = [];
  for (const raw of arr(v, 30)) {
    const r = obj(raw), id = String(r.id ?? "");
    if (!RULE_ID.test(id) || id === "reward" || seen.has(id) || !WHENS.includes(String(r.when))) continue;
    seen.add(id);
    out.push({
      id, when: String(r.when), arg: txt(r.arg, 40).trim(), step: int(r.step, 0, 29, 0),
      if: cleanIf(r.if, 5), then: cleanThen(r.then, 8), otherwise: txt(r.otherwise, 400), once: r.once === true,
    });
  }
  return out;
}

/** Every rule in a thing, by id: its own, the answers in its talk, and a quest's reward. */
function rulesIn(kind: string, d: Obj): Map<string, Rule> {
  const all = new Map<string, Rule>();
  for (const r of cleanRules(d.rules)) all.set(r.id, r);
  if (kind === "quest") {
    for (const s of arr(d.steps, 30)) for (const l of [...arr(obj(s).dialogue, 40), ...arr(obj(s).people, 8).flatMap((p) => arr(obj(p).talk, 20))]) for (const c of arr(obj(l).choices, 4)) {
      const ch = obj(c), id = String(ch.id ?? "");
      if (RULE_ID.test(id) && !all.has(id)) all.set(id, { id, when: "answer", arg: "", step: 0, if: cleanIf(ch.if, 5), then: cleanThen(ch.then, 8), otherwise: "", once: true });
    }
    const gifts = arr(d.rewards, 6).map((g) => part({ ...obj(g), kind: "give" }, ["give"])).filter((g): g is Obj => !!g);
    if (gifts.length) all.set("reward", { id: "reward", when: "finished", arg: "", step: 0, if: [], then: gifts, otherwise: "", once: true });
  }
  return all;
}

export const usedRules = (d: Obj) => cleanRules(d.rules).filter((r) => r.when === "used");

export type Ran = { ran: string[]; failed: string[]; tried: boolean; gave: Obj[]; took: Obj[]; aura: string };

/** Puts conditions on a character or takes them off, and says so in words. */
export async function changeAuras(env: Env, cid: number, put: Obj[], clear: string[]): Promise<string> {
  if (!put.length && !clear.length) return "";
  const ch = await env.DB.prepare("SELECT auras FROM characters WHERE id = ?").bind(cid).first<{ auras: string }>();
  let list = liveAuras(ch?.auras);
  const said: string[] = [];
  for (const name of clear) {
    const before = list.length;
    list = list.filter((x) => x.name.toLowerCase() !== name.toLowerCase());
    if (list.length < before) said.push(`${name} wore off.`);
  }
  for (const a of put) {
    const name = String(a.name), minutes = Number(a.minutes) || 0;
    list = list.filter((x) => x.name.toLowerCase() !== name.toLowerCase());
    list.unshift({ name, icon: Number(a.icon) || 0, color: String(a.color ?? ""), until: minutes ? now() + minutes * 60_000 : 0, note: String(a.note ?? "") });
    said.push(`You're now ${name}${minutes ? ` for ${minutes >= 60 ? `${Math.round(minutes / 60)} hour${minutes >= 90 ? "s" : ""}` : `${minutes} minute${minutes === 1 ? "" : "s"}`}` : ""}.`);
  }
  await env.DB.prepare("UPDATE characters SET auras = ?, v_status = v_status + 1 WHERE id = ?").bind(JSON.stringify(cleanAuras(list)), cid).run();
  return said.join(" ");
}

/** Take some of an item out of a bag, or nothing at all when there isn't enough. */
async function takeItems(env: Env, cid: number, id: string, count: number): Promise<boolean> {
  const stacks = (await env.DB.prepare("SELECT id, count FROM inventory WHERE character_id = ? AND item_id = ? ORDER BY slot <> '', count").bind(cid, id).all<{ id: number; count: number }>()).results;
  if (stacks.reduce((n, s) => n + s.count, 0) < count) return false;
  for (const s of stacks) {
    if (count <= 0) break;
    const n = Math.min(count, s.count);
    const r = await env.DB.prepare("UPDATE inventory SET count = count - ? WHERE id = ? AND count >= ?").bind(n, s.id, n).run();
    if (!r.meta.changes) throw new HttpError(409, "Your bag changed just now. Try again.");
    count -= n;
  }
  await env.DB.prepare("DELETE FROM inventory WHERE character_id = ? AND item_id = ? AND count <= 0").bind(cid, id).run();
  return true;
}

/**
 * Run the rules asked for, in order. `it` is the thing they belong to (its row). Two passes: first decide which hold,
 * so a full bag stops everything before anything is taken; then do them.
 */
export async function runRules(env: Env, cid: number, it: Obj, ids: string[], roll: number | null): Promise<Ran> {
  const out: Ran = { ran: [], failed: [], tried: false, gave: [], took: [], aura: "" };
  let d: Obj = {};
  try { d = obj(JSON.parse(String(it.data ?? "{}"))); } catch { /* nothing in it */ }
  const all = rulesIn(String(it.kind), d);
  const wanted = [...new Set(ids)].slice(0, 30).map((id) => all.get(id)).filter((r): r is Rule => !!r);
  if (!wanted.length) return out;

  const bag = new Map<string, number>();
  const rows = (await env.DB.prepare("SELECT item_id, count FROM inventory WHERE character_id = ?").bind(cid).all<{ item_id: string; count: number }>()).results;
  for (const r of rows) bag.set(r.item_id, (bag.get(r.item_id) ?? 0) + r.count);
  const auras = wanted.some((r) => r.if.some((c) => String(c.kind).endsWith("condition")))
    ? liveAuras((await env.DB.prepare("SELECT auras FROM characters WHERE id = ?").bind(cid).first<{ auras: string }>())?.auras).map((a) => a.name.toLowerCase()) : [];
  const done = new Set((await env.DB.prepare("SELECT rule FROM claims WHERE character_id = ? AND item_id = ?").bind(cid, it.id).all<{ rule: string }>()).results.map((r) => r.rule));

  // only things the same maker made, and still offers, can be handed out
  const refs = [...new Set(wanted.flatMap((r) => r.then).filter((t) => ["give", "quest"].includes(String(t.kind))).map((t) => String(t.item)))].slice(0, 60);
  const mine = new Map<string, string>();
  if (refs.length) {
    const r = await env.DB.prepare(`SELECT id, name FROM items WHERE account_id = ? AND retired = 0 AND hidden = 0 AND id IN (${refs.map(() => "?").join(",")})`)
      .bind(it.account_id, ...refs).all<{ id: string; name: string }>();
    for (const x of r.results) mine.set(x.id, x.name);
  }

  const go: { rule: Rule; first: boolean }[] = [];
  let fresh = 0;
  for (const rule of wanted) {
    let ok = true;
    for (const c of rule.if) {
      const n = Number(c.n), text = String(c.text).toLowerCase(), have = bag.get(String(c.item)) ?? 0;
      switch (c.kind) {
        case "item": ok = have >= n; break;
        case "noitem": ok = have < n; break;
        case "condition": ok = auras.includes(text); break;
        case "nocondition": ok = !auras.includes(text); break;
        case "roll": ok = roll !== null && roll >= n; out.tried = true; break;
        case "rollunder": ok = roll !== null && roll < n; out.tried = true; break;
        case "chance": ok = crypto.getRandomValues(new Uint32Array(1))[0] % 100 < n; out.tried = true; break;
      }
      if (!ok) break;
    }
    // quests and documents hand their things over once, but the rest of the rule still plays again. An item's rule happens
    // each time, unless its maker says once: then it doesn't hold any more, and "otherwise" is what's left (an empty chest).
    const before = (rule.once || it.kind !== "item") && done.has(rule.id);
    if (before && it.kind === "item") ok = false;
    const first = !before;
    if (ok && first) {
      const need = new Map<string, number>();
      for (const t of rule.then) if (t.kind === "take") need.set(String(t.item), (need.get(String(t.item)) ?? 0) + Number(t.n));
      for (const [id, n] of need) if ((bag.get(id) ?? 0) < n) ok = false;
      if (ok) for (const [id, n] of need) bag.set(id, (bag.get(id) ?? 0) - n);
    }
    if (!ok) { out.failed.push(rule.id); continue; }
    if (first) for (const t of rule.then) if ((t.kind === "give" || t.kind === "quest") && mine.has(String(t.item)) && !bag.has(String(t.item))) { fresh++; bag.set(String(t.item), 0); }
    go.push({ rule, first });
  }
  if (fresh > 0 && rows.length + fresh > MAX_BAG) throw new HttpError(400, "Your bag is full. Make some room and try again.");

  const put: Obj[] = [], clear: string[] = [];
  for (const { rule, first } of go) {
    let real = first;
    const moves = rule.then.some((t) => t.kind === "give" || t.kind === "take");
    if (first && (it.kind === "item" ? rule.once : moves)) {
      const c = await env.DB.prepare("INSERT OR IGNORE INTO claims (character_id, item_id, rule, created) VALUES (?,?,?,?)").bind(cid, it.id, rule.id, now()).run();
      real = c.meta.changes > 0;
    }
    if (real) for (const t of rule.then) if (t.kind === "take") {
      if (await takeItems(env, cid, String(t.item), Number(t.n))) out.took.push({ name: t.itemName, count: t.n });
      else throw new HttpError(409, "Your bag changed just now. Try again.");
    }
    for (const t of rule.then) {
      const id = String(t.item);
      if (t.kind === "give" && real && mine.has(id)) {
        try { await addToBag(env, cid, id, Number(t.n)); out.gave.push({ name: mine.get(id), count: t.n }); } catch { /* they already carry the only one they can */ }
      } else if (t.kind === "quest" && mine.has(id)) {
        // one scroll, however many times it's asked for at once
        const put = await env.DB.prepare("INSERT INTO inventory (character_id, item_id, count, note, created) SELECT ?1, ?2, 1, '', ?3 WHERE NOT EXISTS (SELECT 1 FROM inventory WHERE character_id = ?1 AND item_id = ?2)")
          .bind(cid, id, now()).run();
        if (put.meta.changes) out.gave.push({ name: mine.get(id), count: 1 });
      } else if (t.kind === "aura") put.push({ name: t.text, icon: t.icon, minutes: t.n });
      else if (t.kind === "cure") clear.push(String(t.text));
    }
    out.ran.push(rule.id);
  }
  out.aura = await changeAuras(env, cid, put, clear);
  return out;
}
