// Party Finder listings, read every few minutes from xivpf.com (a public site that collects Party Finder
// listings from players running its companion plugin), so the LFRP board fills itself: nobody has to
// open Party Finder in game. Only the no-duty listings (Party Finder's social corner) are looked at,
// and only RP / social ones are kept, with the same rules as listings shared from the plugin.

import { isRp, isSocial, tagListing } from "./pf";

const SOURCE = "https://xivpf.com/listings";
// keep our ids apart from the game's own listing ids (shared by the plugin)
const ID_BASE = 7_000_000_000_000;

function decode(s: string): string {
  return s
    .replace(/<[^>]+>/g, "")
    .replace(/&#(\d+);/g, (_, n) => String.fromCodePoint(Number(n)))
    .replace(/&#x([0-9a-f]+);/gi, (_, n) => String.fromCodePoint(parseInt(n, 16)))
    .replace(/&quot;/g, '"').replace(/&#39;|&apos;/g, "'").replace(/&lt;/g, "<").replace(/&gt;/g, ">").replace(/&nbsp;/g, " ")
    .replace(/&amp;/g, "&")
    .replace(/\r/g, "\n")
    .trim();
}

/** "in 2 minutes", "in an hour", "in 45 seconds" -> seconds (at least a minute, at most 3 hours). */
function secondsLeft(s: string): number {
  const t = s.toLowerCase();
  const n = /(\d+)/.exec(t)?.[1];
  const v = n ? Number(n) : 1;   // "an hour", "a minute"
  let secs = 3600;
  if (t.includes("second")) secs = v;
  else if (t.includes("minute")) secs = v * 60;
  else if (t.includes("hour")) secs = v * 3600;
  return Math.max(60, Math.min(3 * 3600, secs));
}

function field(chunk: string, re: RegExp): string {
  const m = re.exec(chunk);
  return m ? decode(m[1]) : "";
}

export async function pullXivpf(db: D1Database, now: number): Promise<{ seen: number; kept: number; wrote: number }> {
  const res = await fetch(SOURCE, {
    headers: { "user-agent": "Commsphere RP Network (FFXIV RP directory; reads no-duty listings every 2 minutes)" },
    cf: { cacheTtl: 120 },
  });
  if (!res.ok) throw new Error(`xivpf answered ${res.status}`);
  const html = await res.text();

  // jump straight to the no-duty listings; the rest of the page is never parsed
  const marker = 'data-pf-category="None"';
  const stmts: D1PreparedStatement[] = [];
  let kept = 0;
  // Only what's new or changed is written. Rewriting every listing on every pull used up the database's
  // whole daily write allowance by morning, and then nothing anyone did could be saved.
  const had = new Map<number, { description: string; world: string; expires: number }>();
  const old = await db.prepare("SELECT id, description, world, expires FROM pf WHERE id >= ?").bind(ID_BASE)
    .all<{ id: number; description: string; world: string; expires: number }>();
  for (const r of old.results) had.set(Number(r.id), r);
  let seen = 0;
  let at = html.indexOf(marker);
  while (at !== -1) {
    const start = html.lastIndexOf('class="listing"', at);
    const next = html.indexOf('class="listing"', at);
    const chunk = html.slice(start, next === -1 ? at + 6000 : next);
    at = html.indexOf(marker, at + marker.length);
    seen++;

    const xid = Number(field(chunk, /data-id="(\d+)"/));
    const dc = field(chunk, /data-centre="([^"]*)"/);
    const description = field(chunk, /class="description">([\s\S]*?)<\/div>/).slice(0, 400);
    const creator = field(chunk, /class="item creator">\s*<span class="text">([^<]*)</);
    const world = field(chunk, /class="item world">\s*<span class="text">([^<]*)</);
    const expires = field(chunk, /class="item expires">\s*<span class="text">([^<]*)</);
    if (!xid || !dc || !description || !creator) continue;
    if (!isRp(description) && !isSocial(description)) continue;
    const [name, home] = creator.split(" @ ");

    const tag = tagListing(description);
    const exp = now + secondsLeft(expires) * 1000;
    kept++;
    // the site only says "in an hour", so the end time wobbles: a small shift isn't a change, unless it's about to drop off
    const was = had.get(ID_BASE + xid);
    if (was && was.description === description && was.world === world.slice(0, 20)
      && Math.abs(exp - was.expires) < 20 * 60_000 && (was.expires > now + 5 * 60_000 || exp <= was.expires + 60_000)) continue;
    stmts.push(db.prepare(
      `INSERT INTO pf (id, dc, name, home_world, world, description, category, kind, section, sub, tags, location, mature, seen, expires)
       VALUES (?,?,?,?,?,?,?,?,?,?,?,?,?,?,?)
       ON CONFLICT(id) DO UPDATE SET description=excluded.description, world=excluded.world, kind=excluded.kind, section=excluded.section,
         sub=excluded.sub, tags=excluded.tags, location=excluded.location, mature=excluded.mature, seen=excluded.seen, expires=excluded.expires`)
      .bind(ID_BASE + xid, dc.slice(0, 20), (name ?? "").slice(0, 40), (home ?? "").slice(0, 20), world.slice(0, 20), description,
        "None", tag.kind, tag.section, tag.sub, tag.tags, tag.location, tag.mature, now, exp));
  }
  let wrote = 0;
  for (let i = 0; i < stmts.length; i += 50) for (const r of await db.batch(stmts.slice(i, i + 50))) wrote += r.meta?.rows_written ?? 2;
  wrote += (await db.prepare("DELETE FROM pf WHERE expires < ?").bind(now - 3600_000).run()).meta?.rows_written ?? 0;
  return { seen, kept, wrote };
}
