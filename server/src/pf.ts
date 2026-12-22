// Party Finder: work out whether a listing is RP and tag it from its text.

const RP = [
  /\brp\b/i, /\brping\b/i, /role[\s-]?play/i, /\blfrp\b/i, /\bic\b/i, /\bin[\s-]character\b/i,
  /\bvenue\b/i, /\bclub\b/i, /\btavern\b/i, /\blounge\b/i, /\bbar\b/i, /\bcaf[eé]\b/i, /\btea ?house\b/i,
  /\bbath ?house\b/i, /\btheat(er|re)\b/i, /\bgallery\b/i, /\bwalk[\s-]?(ups?|ins?)\b/i, /\bopen (now|tonight)\b/i,
  /\bstoryline\b/i, /\bcampaign\b/i, /\btarot\b/i, /\bblitzball\b/i, /\bgpose\b/i, /\bdjs?\b/i, /\brave\b/i, /\bauction\b/i,
  /\bclubs?\b/i, /\bvenues?\b/i,
];

// Listings with no duty are Party Finder's social corner. Keep them unless they're plainly combat or trading.
const NOT_SOCIAL = /\b(static|prog|savage|ultimate|extreme|unreal|criterion|reclears?|clears?|carry|carries|farm(ing)?|gil|wts|wtb|selling|parse|fresh|blind|duty|raid|dungeon|exp|leveling|levelling|maps?|treasure|hunt train|fate)\b/i;

export function isSocial(text: string): boolean {
  return !NOT_SOCIAL.test(text);
}

// the ways people actually mark a listing adults-only: 18+, +18, 18 and up, 21+, R18, the no-under-18 emoji,
// MDNI / minors DNI, "mature content", NSFW in all its spellings, ERP and friends
const MATURE = [
  /(^|[^\d])18\+/, /\(\s*18\s*\+\s*\)/, /\+\s*18\b/, /\b18\s*(and\s*(up|over|older)|plus|or\s*older|over|only)\b/i, /\b(19|20|21)\s*\+/,
  /\br-?18\b/i, /\u{1F51E}/u, /\bmdni\b/i, /\bminors?\s*(d\.?n\.?i|do\s*not|don'?t|not\s*allowed|stay\s*out)\b/i, /\bno\s*minors\b/i,
  /\bmature\s*(content|themes?|rp|venue|only|audiences?)\b/i, /\b(nsfw|ns\/fw|n\.s\.f\.w)/i, /\berp\b/i, /\blewd\b/i, /\bspicy\b/i,
  /\bexplicit\b/i, /\bkink/i, /\badults?\s*only\b/i, /\bafter\s*dark\b/i, /\bsultry\b/i, /\bsmut\b/i,
];

export function isMature(text: string): boolean {
  return MATURE.some((r) => r.test(text));
}

const TAGS: [RegExp, string][] = [
  [/\bsfw\b/i, "sfw"], [/(^|[^\d])18\+|\+\s*18\b|\bmdni\b|\u{1F51E}/iu, "18+"], [/\bnsfw\b/i, "nsfw"], [/\bwalk[\s-]?(ups?|ins?)\b/i, "walk-ups"],
  [/\bdjs?\b|\bmusic\b|\blive music\b|\bbard/i, "music"], [/\btarot\b/i, "tarot"], [/\bgpose\b/i, "gpose"],
  [/\blgbt|\bqueer\b|\bpride\b/i, "lgbtq+"], [/\bdanc(e|ers?|ing)\b/i, "dancing"], [/\bfood\b|\bdrinks?\b|\bmenu\b/i, "food & drink"],
  [/\bblitzball\b/i, "blitzball"], [/\bnewbies?\b|\bnew to rp\b|\bbeginner/i, "new rpers welcome"], [/\bmedieval\b|\bfantasy\b/i, "fantasy"],
  [/\bhorror\b|\bspooky\b/i, "horror"], [/\bmystery\b/i, "mystery"], [/\bcombat\b|\bdice\b/i, "combat/dice"],
];

const HOUSING = /\b(mist|goblet|lavender beds?|lb|shirogane|empyreum)\b[^.\n]{0,24}?\b(w(ard)?\s*\d{1,2})\b[^.\n]{0,12}?\b(p(lot)?\s*\d{1,2})\b/i;
const HOUSING_TIGHT = /(mist|goblet|lavender beds?|lb|shirogane|empyreum)\s*,?\s*w?(ard)?\s*\d{1,2}\s*[,/ ]?\s*p(lot)?\s*\d{1,2}\b/i;
const WARD_PLOT = /\b(w(ard)?\s*\d{1,2})\s*[,/ ]?\s*(p(lot)?\s*\d{1,2})\b/i;

export function isRp(text: string): boolean {
  return RP.some((r) => r.test(text));
}

export function tagListing(text: string): { kind: string; section: string; sub: string; tags: string; location: string; mature: number } {
  const t = text;
  const has = (...rs: RegExp[]) => rs.some((r) => r.test(t));

  let section = "other";
  if (has(/\bblitzball\b/i)) section = "fc";
  else if (has(/\bvenue\b/i, /\bclub\b/i, /\btavern\b/i, /\blounge\b/i, /\bbar\b/i, /\bcaf[eé]\b/i, /\btea ?house\b/i, /\bbath ?house\b/i, /\btheat(er|re)\b/i, /\bgallery\b/i, /\bshop\b/i, /\bboutique\b/i)) section = "venue";
  else if (has(/\bfree ?company\b/i, /\bfc\b/i)) section = "fc";
  else if (has(/\bcw?ls\b/i, /\blink ?shell\b/i, /\bdiscord\b/i, /\bcommunity\b/i, /\bfinder\b/i, /\bfriends(hips)?\b/i)) section = "linkshell";
  else if (has(/\bstory(line)?\b/i, /\bcampaign\b/i, /\bplot\b(?!\s*\d)/i, /\barc\b/i, /\bquest\b/i, /\badventure rp\b/i)) section = "story";
  else if (has(/\blfrp\b/i, /\bpartners?\b/i, /\b1[x:]1\b/i, /\bone on one\b/i)) section = "partner";
  const sub = has(/\bblitzball\b/i) ? "blitzball" : "";

  let kind = "advert";
  if (has(/\brecruit/i, /\bhiring\b/i, /\blooking for (members|staff|players|dancers|bartenders|performers)\b/i, /\b(staff|dancers|players) wanted\b/i, /\bjoin (us|our)\b/i, /\blf (new )?(members|staff|dancers|bartenders|performers|hosts)\b/i)) kind = "recruiting";
  else if (has(/\blfrp\b/i, /\blooking for (rp|roleplay|an? fc|a group|partners?|someone)\b/i, /\bseeking\b/i, /\blf\b/i)) kind = "looking";
  else if (has(/\bopen (now|tonight)\b/i, /\btonight\b/i, /\bnow open\b/i, /\bstarts?\b/i, /\buntil\b/i, /\b\d{1,2}(:\d\d)?\s*(am|pm|st)\b/i, /\bevent\b/i, /\bparty\b/i, /\bnight\b/i, /\braffle\b/i, /\bscavenger hunt\b/i, /\bsign ?ups?\b/i)) kind = "event";

  const tags = TAGS.filter(([r]) => r.test(t)).map(([, n]) => n);
  let location = "";
  const h = HOUSING.exec(t) ?? HOUSING_TIGHT.exec(t) ?? WARD_PLOT.exec(t);
  if (h) location = h[0].replace(/\s+/g, " ").trim().slice(0, 60);

  return { kind, section, sub, tags: Array.from(new Set(tags)).join(", "), location, mature: isMature(t) ? 1 : 0 };
}

// world -> data centre, so a listing's data centre comes from its world name, not whatever the sender said
const DCS: [string, string][] = [
  ["Aether", "Adamantoise Cactuar Faerie Gilgamesh Jenova Midgardsormr Sargatanas Siren"],
  ["Crystal", "Balmung Brynhildr Coeurl Diabolos Goblin Malboro Mateus Zalera"],
  ["Primal", "Behemoth Excalibur Exodus Famfrit Hyperion Lamia Leviathan Ultros"],
  ["Dynamis", "Cuchulainn Golem Halicarnassus Kraken Maduin Marilith Rafflesia Seraph"],
  ["Chaos", "Cerberus Louisoix Moogle Omega Phantom Ragnarok Sagittarius Spriggan"],
  ["Light", "Alpha Lich Odin Phoenix Raiden Shiva Twintania Zodiark"],
  ["Materia", "Bismarck Ravana Sephirot Sophia Zurvan"],
  ["Elemental", "Aegis Atomos Carbuncle Garuda Gungnir Kujata Tonberry Typhon"],
  ["Gaia", "Alexander Bahamut Durandal Fenrir Ifrit Ridill Tiamat Ultima"],
  ["Mana", "Anima Asura Chocobo Hades Ixion Masamune Pandaemonium Titan"],
  ["Meteor", "Belias Mandragora Ramuh Shinryu Unicorn Valefor Yojimbo Zeromus"],
];
const WORLD_DC = new Map<string, string>();
for (const [dc, ws] of DCS) for (const w of ws.split(" ")) WORLD_DC.set(w.toLowerCase(), dc);

export function dcOfWorld(world: string): string {
  return WORLD_DC.get(String(world ?? "").trim().toLowerCase()) ?? "";
}
