-- Commsphere RP Network: database schema (Cloudflare D1 / SQLite)
-- Apply with: npx wrangler d1 execute commsphere --remote --file=schema.sql

CREATE TABLE IF NOT EXISTS accounts (
  id          TEXT PRIMARY KEY,
  banned      INTEGER NOT NULL DEFAULT 0,   -- 1 = suspended by a moderator
  created     INTEGER NOT NULL
);

-- Login tokens. Only a SHA-256 hash of each token is stored.
CREATE TABLE IF NOT EXISTS tokens (
  hash        TEXT PRIMARY KEY,
  account_id  TEXT NOT NULL REFERENCES accounts(id) ON DELETE CASCADE,
  created     INTEGER NOT NULL,
  last_used   INTEGER NOT NULL
);
CREATE INDEX IF NOT EXISTS tokens_account ON tokens(account_id);

-- One row per verified FFXIV character.
CREATE TABLE IF NOT EXISTS characters (
  id            INTEGER PRIMARY KEY AUTOINCREMENT,
  account_id    TEXT NOT NULL REFERENCES accounts(id) ON DELETE CASCADE,
  lodestone_id  TEXT NOT NULL UNIQUE,
  name          TEXT NOT NULL,
  world         TEXT NOT NULL,
  name_key      TEXT NOT NULL,          -- lower(name)@lower(world), for lookups
  active_card   TEXT,                   -- cards.id shown to other players
  ic            INTEGER NOT NULL DEFAULT 0,   -- 0 off-air (OOC), 1 broadcasting (IC)
  pstatus       INTEGER NOT NULL DEFAULT 0,   -- 0 normal, 1 away, 2 do not disturb
  currently     TEXT NOT NULL DEFAULT '',
  ooc           TEXT NOT NULL DEFAULT '',
  v_status      INTEGER NOT NULL DEFAULT 1,
  portrait      TEXT NOT NULL DEFAULT '',   -- Lodestone full-body image URL
  face          TEXT NOT NULL DEFAULT '',   -- Lodestone face icon URL
  picture       TEXT NOT NULL DEFAULT '',   -- uploaded portrait (R2 key), shown instead of the Lodestone one
  picture_hidden INTEGER NOT NULL DEFAULT 0, -- 1 = hidden by a moderator
  listed        INTEGER NOT NULL DEFAULT 1, -- shown in the network directory
  open_bag      INTEGER NOT NULL DEFAULT 0, -- 1 = anyone can browse their whole bag on their profile
  lfrp          INTEGER NOT NULL DEFAULT 0, -- 1 = looking for RP: open to walk-ups
  auras         TEXT NOT NULL DEFAULT '[]', -- conditions on the character right now (Injured, Drunk...), JSON
  created       INTEGER NOT NULL,
  updated       INTEGER NOT NULL
);
CREATE UNIQUE INDEX IF NOT EXISTS characters_name_key ON characters(name_key);
CREATE INDEX IF NOT EXISTS characters_account ON characters(account_id);
CREATE INDEX IF NOT EXISTS characters_listed ON characters(listed, ic, updated);

-- Sphere Cards. Account-wide; any of the account's characters can wear one.
CREATE TABLE IF NOT EXISTS cards (
  id          TEXT PRIMARY KEY,
  account_id  TEXT NOT NULL REFERENCES accounts(id) ON DELETE CASCADE,
  label       TEXT NOT NULL,
  data_c      TEXT NOT NULL DEFAULT '{}', -- Characteristics (JSON)
  data_a      TEXT NOT NULL DEFAULT '{}', -- About (JSON)
  data_m      TEXT NOT NULL DEFAULT '{}', -- Misc: glances, match rules (JSON)
  v_c         INTEGER NOT NULL DEFAULT 1,
  v_a         INTEGER NOT NULL DEFAULT 1,
  v_m         INTEGER NOT NULL DEFAULT 1,
  hidden      INTEGER NOT NULL DEFAULT 0,  -- 1 = hidden by a moderator
  picture     TEXT NOT NULL DEFAULT '',    -- this card's own uploaded picture (R2 key)
  icon        TEXT NOT NULL DEFAULT '',    -- this card's own uploaded icon (R2 key); hidden along with the picture
  picture_hidden INTEGER NOT NULL DEFAULT 0,
  created     INTEGER NOT NULL,
  updated     INTEGER NOT NULL
);
CREATE INDEX IF NOT EXISTS cards_account ON cards(account_id);

-- Lodestone verification codes waiting to be checked.
CREATE TABLE IF NOT EXISTS pending (
  lodestone_id TEXT PRIMARY KEY,
  code         TEXT NOT NULL,
  name         TEXT NOT NULL,
  world        TEXT NOT NULL,
  expires      INTEGER NOT NULL
);

-- Player reports for moderation (phase 2 builds the review tools).
CREATE TABLE IF NOT EXISTS reports (
  id          INTEGER PRIMARY KEY AUTOINCREMENT,
  reporter    TEXT,                    -- account id, or NULL if signed out
  name_key    TEXT NOT NULL,
  card_id     TEXT,
  reason      TEXT NOT NULL,
  status      TEXT NOT NULL DEFAULT 'open',  -- open | closed
  handled_by  TEXT,
  note        TEXT NOT NULL DEFAULT '',
  created     INTEGER NOT NULL
);
CREATE INDEX IF NOT EXISTS reports_key ON reports(name_key);

-- The LFRP board: recruiting, looking-for, adverts and events. Posts expire.
CREATE TABLE IF NOT EXISTS posts (
  id           TEXT PRIMARY KEY,
  account_id   TEXT NOT NULL,
  character_id INTEGER NOT NULL,          -- who to contact (one of the poster's linked characters)
  kind         TEXT NOT NULL,             -- recruiting | looking | advert | event
  section      TEXT NOT NULL,             -- fc | linkshell | venue | story | partner | other
  sub          TEXT NOT NULL DEFAULT '',  -- subsection, e.g. fc > blitzball (a team inside an FC)
  title        TEXT NOT NULL,
  body         TEXT NOT NULL DEFAULT '',
  tags         TEXT NOT NULL DEFAULT '',
  world        TEXT NOT NULL,
  location     TEXT NOT NULL DEFAULT '',
  when_text    TEXT NOT NULL DEFAULT '',
  team_id      TEXT,                      -- recruiting for this team (optional)
  starts       INTEGER,                   -- events: start time (UTC milliseconds)
  pin          TEXT NOT NULL DEFAULT '',  -- events: a spot on the map (JSON: territory, map, ward, x, z, zone)
  mature       INTEGER NOT NULL DEFAULT 0,
  hidden       INTEGER NOT NULL DEFAULT 0,
  created      INTEGER NOT NULL,
  bumped       INTEGER NOT NULL,
  expires      INTEGER NOT NULL
);
CREATE INDEX IF NOT EXISTS posts_list ON posts(expires, bumped);
CREATE INDEX IF NOT EXISTS posts_account ON posts(account_id);

-- Write limits shared by every server copy (one row per key per time window).
CREATE TABLE IF NOT EXISTS limits (
  key      TEXT PRIMARY KEY,
  n        INTEGER NOT NULL,
  expires  INTEGER NOT NULL
);

-- Teams: Free Companies and Blitzball teams (a Blitzball team can sit under an FC).
CREATE TABLE IF NOT EXISTS teams (
  id          TEXT PRIMARY KEY,
  account_id  TEXT NOT NULL,              -- owner
  kind        TEXT NOT NULL,              -- fc | blitzball
  focus       TEXT NOT NULL DEFAULT '',   -- what sort of FC (mercenaries, tavern...), '' = not said
  focus2      TEXT NOT NULL DEFAULT '',   -- and what else
  focus_other TEXT NOT NULL DEFAULT '',   -- their own word, for 'other'
  parent_id   TEXT,                       -- the FC a Blitzball team belongs to
  name        TEXT NOT NULL,
  tag         TEXT NOT NULL DEFAULT '',   -- short tag, like an FC tag
  world       TEXT NOT NULL,
  motto       TEXT NOT NULL DEFAULT '',
  about       TEXT NOT NULL DEFAULT '',
  color1      TEXT NOT NULL DEFAULT '#3aa0ff',
  color2      TEXT NOT NULL DEFAULT '#ffc23a',
  icon        INTEGER NOT NULL DEFAULT 0, -- game icon id for the emblem
  logo        TEXT NOT NULL DEFAULT '',   -- uploaded logo (R2 key), shown instead of the crest
  banner      TEXT NOT NULL DEFAULT '',   -- uploaded banner (R2 key)
  crest       TEXT NOT NULL DEFAULT '[]', -- the Free Company's crest from the Lodestone: its layers' image URLs, bottom first
  crest_at    INTEGER NOT NULL DEFAULT 0, -- when the crest was last read
  page        TEXT NOT NULL DEFAULT '{}', -- base, hours, joining, rumours, OOC notes, link, 18+, rank names (JSON)
  recruiting  INTEGER NOT NULL DEFAULT 0,
  wins        INTEGER NOT NULL DEFAULT 0,
  losses      INTEGER NOT NULL DEFAULT 0,
  draws       INTEGER NOT NULL DEFAULT 0,
  hidden      INTEGER NOT NULL DEFAULT 0,
  created     INTEGER NOT NULL,
  updated     INTEGER NOT NULL
);
CREATE INDEX IF NOT EXISTS teams_account ON teams(account_id);
CREATE INDEX IF NOT EXISTS teams_parent ON teams(parent_id);

CREATE TABLE IF NOT EXISTS team_members (
  team_id      TEXT NOT NULL,
  character_id INTEGER NOT NULL,
  position     TEXT NOT NULL DEFAULT '',  -- LF RF MF LD RD GK, or an FC rank
  role         TEXT NOT NULL DEFAULT 'member',  -- captain | member
  rank         INTEGER NOT NULL DEFAULT 0,  -- one of the ids in the team's rank list, 0 = none
  title        TEXT NOT NULL DEFAULT '',    -- what they do ("Quartermaster")
  joined       INTEGER NOT NULL,
  PRIMARY KEY (team_id, character_id)
);
CREATE INDEX IF NOT EXISTS team_members_char ON team_members(character_id);

-- Joining a group: someone asking, or someone invited. Nobody is listed without both sides saying yes.
CREATE TABLE IF NOT EXISTS team_asks (
  team_id      TEXT NOT NULL,
  character_id INTEGER NOT NULL,
  kind         TEXT NOT NULL,              -- ask | invite | declined (by the group) | refused (by the player)
  message      TEXT NOT NULL DEFAULT '',
  created      INTEGER NOT NULL,
  PRIMARY KEY (team_id, character_id)
);
CREATE INDEX IF NOT EXISTS team_asks_char ON team_asks(character_id, kind);
CREATE INDEX IF NOT EXISTS team_members_char ON team_members(character_id);

-- "I'm interested" on board posts.
CREATE TABLE IF NOT EXISTS applications (
  id           TEXT PRIMARY KEY,
  post_id      TEXT NOT NULL,
  account_id   TEXT NOT NULL,              -- applicant's account
  character_id INTEGER NOT NULL,           -- applicant's character
  message      TEXT NOT NULL DEFAULT '',
  status       TEXT NOT NULL DEFAULT 'open',  -- open | accepted | declined
  created      INTEGER NOT NULL,
  UNIQUE (post_id, character_id)
);
CREATE INDEX IF NOT EXISTS applications_post ON applications(post_id);
CREATE INDEX IF NOT EXISTS applications_account ON applications(account_id);

-- RP listings seen in the game's Party Finder, shared by Commsphere players as they browse it.
CREATE TABLE IF NOT EXISTS pf (
  id          INTEGER PRIMARY KEY,         -- the game's listing id
  dc          TEXT NOT NULL,               -- data center (Party Finder is per data center)
  name        TEXT NOT NULL,               -- who posted it
  home_world  TEXT NOT NULL,
  world       TEXT NOT NULL,               -- where it's happening (their current world)
  description TEXT NOT NULL,
  category    TEXT NOT NULL DEFAULT '',
  kind        TEXT NOT NULL,               -- recruiting | looking | advert | event (guessed)
  section     TEXT NOT NULL,
  sub         TEXT NOT NULL DEFAULT '',
  tags        TEXT NOT NULL DEFAULT '',
  location    TEXT NOT NULL DEFAULT '',
  mature      INTEGER NOT NULL DEFAULT 0,
  hidden      INTEGER NOT NULL DEFAULT 0,
  seen        INTEGER NOT NULL,
  expires     INTEGER NOT NULL
);
CREATE INDEX IF NOT EXISTS pf_list ON pf(dc, expires);

-- Pet profiles: a chocobo companion, minion or mount with its own little profile, per character.
CREATE TABLE IF NOT EXISTS pets (
  id           TEXT PRIMARY KEY,
  account_id   TEXT NOT NULL,
  character_id INTEGER NOT NULL,
  kind         TEXT NOT NULL,              -- chocobo | minion | mount
  game_id      INTEGER NOT NULL DEFAULT 0, -- the game's minion (Companion) or Mount row; 0 for the chocobo
  data         TEXT NOT NULL,              -- name, subtitle, about, rows (JSON)
  hidden       INTEGER NOT NULL DEFAULT 0, -- 1 = hidden by a moderator
  created      INTEGER NOT NULL,
  updated      INTEGER NOT NULL
);
CREATE INDEX IF NOT EXISTS pets_character ON pets(character_id);

-- Small server notes, e.g. how the last Party Finder feed refresh went.
CREATE TABLE IF NOT EXISTS meta (
  key   TEXT PRIMARY KEY,
  value TEXT NOT NULL
);

-- RP Map: where people who opted in are roleplaying right now. Rows older than a few minutes are ignored and cleaned up.
CREATE TABLE IF NOT EXISTS rpmap (
  character_id  INTEGER PRIMARY KEY REFERENCES characters(id) ON DELETE CASCADE,
  world         TEXT NOT NULL,          -- the world they're on now (may be visiting)
  dc            TEXT NOT NULL,
  territory     INTEGER NOT NULL,
  map           INTEGER NOT NULL,
  zone          TEXT NOT NULL,          -- place name, e.g. "The Goblet"
  ward          INTEGER NOT NULL DEFAULT 0,
  plot          INTEGER NOT NULL DEFAULT 0,
  x             REAL,                   -- world position, only when they share their spot
  z             REAL,
  updated       INTEGER NOT NULL
);
CREATE INDEX IF NOT EXISTS rpmap_dc ON rpmap(dc, updated);

-- ===== Commsphere Workshop (items, documents, quests), bags, trades and stashes =====

-- An item made in the Workshop: the "blueprint". Copies in bags and stashes point at it, so fixing a typo fixes every copy.
CREATE TABLE IF NOT EXISTS items (
  id           TEXT PRIMARY KEY,           -- also the share code
  account_id   TEXT NOT NULL,
  character_id INTEGER NOT NULL,           -- the maker's character (shown as "Made by")
  kind         TEXT NOT NULL,              -- item | document | quest
  name         TEXT NOT NULL,
  icon         INTEGER NOT NULL DEFAULT 0, -- game icon id
  quality      INTEGER NOT NULL DEFAULT 1, -- 0 poor .. 5 legendary
  data         TEXT NOT NULL,              -- description, category, pages, quest steps... (JSON)
  shared       INTEGER NOT NULL DEFAULT 0, -- 1 = anyone with the code can take a copy
  retired      INTEGER NOT NULL DEFAULT 0, -- 1 = deleted by the maker; copies keep working, no new ones
  hidden       INTEGER NOT NULL DEFAULT 0, -- 1 = hidden by a moderator
  version      INTEGER NOT NULL DEFAULT 1,
  created      INTEGER NOT NULL,
  updated      INTEGER NOT NULL
);
CREATE INDEX IF NOT EXISTS items_account ON items(account_id, retired);

-- What a character carries.
CREATE TABLE IF NOT EXISTS inventory (
  id           INTEGER PRIMARY KEY AUTOINCREMENT,
  character_id INTEGER NOT NULL,
  item_id      TEXT NOT NULL,
  count        INTEGER NOT NULL DEFAULT 1,
  note         TEXT NOT NULL DEFAULT '',   -- the owner's own note on this copy
  shown        INTEGER NOT NULL DEFAULT 0, -- 1 = others can see they carry it
  slot         TEXT NOT NULL DEFAULT '',   -- equipped in this slot (weapon, head, body...); '' = just in the bag
  spent        INTEGER NOT NULL DEFAULT 0, -- uses gone from the one in hand, for things with a few uses
  used_at      INTEGER NOT NULL DEFAULT 0, -- last used, for things with a wait between uses
  created      INTEGER NOT NULL
);
CREATE INDEX IF NOT EXISTS inventory_character ON inventory(character_id);

-- What quests and documents have already handed someone, so it's only once per character.
CREATE TABLE IF NOT EXISTS claims (
  character_id INTEGER NOT NULL,
  item_id      TEXT NOT NULL,
  rule         TEXT NOT NULL,
  created      INTEGER NOT NULL,
  PRIMARY KEY (character_id, item_id, rule)
);

-- Giving: the items leave your bag at once and wait here until they're accepted, declined or a week passes.
CREATE TABLE IF NOT EXISTS trades (
  id           INTEGER PRIMARY KEY AUTOINCREMENT,
  from_char    INTEGER NOT NULL,
  to_char      INTEGER NOT NULL,
  item_id      TEXT NOT NULL,
  count        INTEGER NOT NULL,
  note         TEXT NOT NULL DEFAULT '',
  message      TEXT NOT NULL DEFAULT '',
  status       TEXT NOT NULL DEFAULT 'open',  -- open | accepted | declined | cancelled | expired
  deliver_at   INTEGER NOT NULL DEFAULT 0,    -- letters: not shown to them before this time
  created      INTEGER NOT NULL,
  decided      INTEGER
);
CREATE INDEX IF NOT EXISTS trades_to ON trades(to_char, status);
CREATE INDEX IF NOT EXISTS trades_from ON trades(from_char, status);

-- A stash: a box left at a spot in the world that others can open when they stand next to it.
CREATE TABLE IF NOT EXISTS stashes (
  id           TEXT PRIMARY KEY,
  account_id   TEXT NOT NULL,
  character_id INTEGER NOT NULL,
  name         TEXT NOT NULL,
  icon         INTEGER NOT NULL DEFAULT 0,
  world        TEXT NOT NULL,
  dc           TEXT NOT NULL,
  territory    INTEGER NOT NULL,
  map          INTEGER NOT NULL DEFAULT 0,
  zone         TEXT NOT NULL,
  ward         INTEGER NOT NULL DEFAULT 0,
  plot         INTEGER NOT NULL DEFAULT 0,
  x            REAL NOT NULL,
  y            REAL NOT NULL,
  z            REAL NOT NULL,
  hidden_scan  INTEGER NOT NULL DEFAULT 0, -- 1 = not shown by Scan; found only by walking up to it
  locked       INTEGER NOT NULL DEFAULT 0, -- 1 = others may look and take, but not put things in
  hidden       INTEGER NOT NULL DEFAULT 0, -- 1 = hidden by a moderator
  created      INTEGER NOT NULL,
  updated      INTEGER NOT NULL
);
CREATE INDEX IF NOT EXISTS stashes_place ON stashes(world, territory, ward);

CREATE TABLE IF NOT EXISTS stash_items (
  id        INTEGER PRIMARY KEY AUTOINCREMENT,
  stash_id  TEXT NOT NULL,
  item_id   TEXT NOT NULL,
  count     INTEGER NOT NULL DEFAULT 1,
  note      TEXT NOT NULL DEFAULT '',
  added_by  INTEGER NOT NULL,
  created   INTEGER NOT NULL
);
CREATE INDEX IF NOT EXISTS stash_items_stash ON stash_items(stash_id);

-- ===== Community: scenes, thanks, team banks, event pins =====

-- A scene: a group of people roleplaying together right now, party or not. Dice rolled in it are
-- rolled by the server and shown to everyone in it.
CREATE TABLE IF NOT EXISTS scenes (
  id          TEXT PRIMARY KEY,
  account_id  TEXT NOT NULL,
  character_id INTEGER NOT NULL,          -- who started it
  title       TEXT NOT NULL,
  world       TEXT NOT NULL,
  territory   INTEGER NOT NULL,
  ward        INTEGER NOT NULL DEFAULT 0,
  zone        TEXT NOT NULL DEFAULT '',
  open        INTEGER NOT NULL DEFAULT 1, -- 0 = ended
  created     INTEGER NOT NULL,
  updated     INTEGER NOT NULL
);
CREATE INDEX IF NOT EXISTS scenes_place ON scenes(world, territory, open);

CREATE TABLE IF NOT EXISTS scene_members (
  scene_id     TEXT NOT NULL,
  character_id INTEGER NOT NULL,
  joined       INTEGER NOT NULL,
  PRIMARY KEY (scene_id, character_id)
);
CREATE INDEX IF NOT EXISTS scene_members_char ON scene_members(character_id);

CREATE TABLE IF NOT EXISTS scene_rolls (
  id           INTEGER PRIMARY KEY AUTOINCREMENT,
  scene_id     TEXT NOT NULL,
  character_id INTEGER NOT NULL,
  label        TEXT NOT NULL DEFAULT '',
  spec         TEXT NOT NULL,
  rolls        TEXT NOT NULL,             -- JSON list of each die
  total        INTEGER NOT NULL,
  created      INTEGER NOT NULL
);
CREATE INDEX IF NOT EXISTS scene_rolls_scene ON scene_rolls(scene_id, id);

-- Thank-you notes after a scene. Private until the person thanked chooses to show one on their profile.
CREATE TABLE IF NOT EXISTS kudos (
  id         INTEGER PRIMARY KEY AUTOINCREMENT,
  from_char  INTEGER NOT NULL,
  to_char    INTEGER NOT NULL,
  text       TEXT NOT NULL,
  shown      INTEGER NOT NULL DEFAULT 0,
  created    INTEGER NOT NULL
);
CREATE INDEX IF NOT EXISTS kudos_to ON kudos(to_char, created);

-- An FC's or team's shared bank: any member can open it from anywhere.
CREATE TABLE IF NOT EXISTS team_bank (
  id        INTEGER PRIMARY KEY AUTOINCREMENT,
  team_id   TEXT NOT NULL,
  item_id   TEXT NOT NULL,
  count     INTEGER NOT NULL DEFAULT 1,
  note      TEXT NOT NULL DEFAULT '',
  added_by  INTEGER NOT NULL,
  created   INTEGER NOT NULL
);
CREATE INDEX IF NOT EXISTS team_bank_team ON team_bank(team_id);

-- Everyone who was ever in a scene (scene_members only holds who's in it right now).
CREATE TABLE IF NOT EXISTS scene_people (
  scene_id     TEXT NOT NULL,
  character_id INTEGER NOT NULL,
  PRIMARY KEY (scene_id, character_id)
);

-- Memories: the page everyone who was there keeps in their Journal once a scene (or a match) is over.
CREATE TABLE IF NOT EXISTS memories (
  id        TEXT PRIMARY KEY,
  scene_id  TEXT NOT NULL UNIQUE,        -- the scene, or the match
  kind      TEXT NOT NULL,               -- scene | match
  title     TEXT NOT NULL,
  world     TEXT NOT NULL,
  zone      TEXT NOT NULL DEFAULT '',
  ward      INTEGER NOT NULL DEFAULT 0,
  data      TEXT NOT NULL,               -- JSON: best rolls, or the final score
  started   INTEGER NOT NULL,
  ended     INTEGER NOT NULL
);
CREATE TABLE IF NOT EXISTS memory_people (
  memory_id    TEXT NOT NULL,
  character_id INTEGER NOT NULL,
  note         TEXT NOT NULL DEFAULT '', -- what they wrote about it, only for them
  removed      INTEGER NOT NULL DEFAULT 0,
  PRIMARY KEY (memory_id, character_id)
);
CREATE INDEX IF NOT EXISTS memory_people_char ON memory_people(character_id);

-- Memory spheres: a moment (a few lines, played like a conversation) left at a spot in the world.
CREATE TABLE IF NOT EXISTS spheres (
  id           TEXT PRIMARY KEY,
  account_id   TEXT NOT NULL,
  character_id INTEGER NOT NULL,
  title        TEXT NOT NULL,
  lines        TEXT NOT NULL,            -- JSON: speaker, text, icon
  world        TEXT NOT NULL,
  territory    INTEGER NOT NULL,
  map          INTEGER NOT NULL DEFAULT 0,
  zone         TEXT NOT NULL,
  ward         INTEGER NOT NULL DEFAULT 0,
  plot         INTEGER NOT NULL DEFAULT 0,
  x            REAL NOT NULL,
  y            REAL NOT NULL,
  z            REAL NOT NULL,
  audience     TEXT NOT NULL DEFAULT 'anyone', -- anyone | team | bonds
  team_id      TEXT NOT NULL DEFAULT '',
  key_item     TEXT NOT NULL DEFAULT '', -- needs this item in your bag to play
  hidden_scan  INTEGER NOT NULL DEFAULT 0,
  mature       INTEGER NOT NULL DEFAULT 0,
  plays        INTEGER NOT NULL DEFAULT 0,
  hidden       INTEGER NOT NULL DEFAULT 0, -- 1 = hidden by a moderator
  created      INTEGER NOT NULL,
  updated      INTEGER NOT NULL
);
CREATE INDEX IF NOT EXISTS spheres_spot ON spheres(territory, world);
CREATE INDEX IF NOT EXISTS spheres_owner ON spheres(account_id);
CREATE TABLE IF NOT EXISTS sphere_replies (
  id           INTEGER PRIMARY KEY AUTOINCREMENT,
  sphere_id    TEXT NOT NULL,
  account_id   TEXT NOT NULL,
  character_id INTEGER NOT NULL,
  text         TEXT NOT NULL,
  created      INTEGER NOT NULL
);
CREATE INDEX IF NOT EXISTS sphere_replies_sphere ON sphere_replies(sphere_id, created);

-- Bonds: what two characters are to each other. Nothing shows on either profile until both say yes.
CREATE TABLE IF NOT EXISTS bonds (
  id         INTEGER PRIMARY KEY AUTOINCREMENT,
  from_char  INTEGER NOT NULL,
  to_char    INTEGER NOT NULL,
  from_label TEXT NOT NULL,              -- what they are to the one who asked
  to_label   TEXT NOT NULL DEFAULT '',   -- and the other way round
  from_shown INTEGER NOT NULL DEFAULT 1,
  to_shown   INTEGER NOT NULL DEFAULT 1,
  status     TEXT NOT NULL DEFAULT 'open', -- open | accepted | declined
  created    INTEGER NOT NULL,
  updated    INTEGER NOT NULL
);
CREATE INDEX IF NOT EXISTS bonds_from ON bonds(from_char);
CREATE INDEX IF NOT EXISTS bonds_to ON bonds(to_char);

-- Blitzball matches between teams (the other team can be one that isn't on Commsphere).
CREATE TABLE IF NOT EXISTS matches (
  id         TEXT PRIMARY KEY,
  home_team  TEXT NOT NULL,
  away_team  TEXT,
  away_name  TEXT NOT NULL DEFAULT '',
  stage      TEXT NOT NULL DEFAULT '',   -- "Season 5, week 2", "Friendly"
  place      TEXT NOT NULL DEFAULT '',
  starts     INTEGER NOT NULL,
  status     TEXT NOT NULL DEFAULT 'planned', -- asked | planned | live | final (waiting for the other team's yes) | done
  final_by   TEXT NOT NULL DEFAULT '',
  home_score INTEGER NOT NULL DEFAULT 0,
  away_score INTEGER NOT NULL DEFAULT 0,
  note       TEXT NOT NULL DEFAULT '',
  created_by TEXT NOT NULL,
  created    INTEGER NOT NULL,
  updated    INTEGER NOT NULL
);
CREATE INDEX IF NOT EXISTS matches_home ON matches(home_team, starts);
CREATE INDEX IF NOT EXISTS matches_away ON matches(away_team, starts);
CREATE INDEX IF NOT EXISTS matches_when ON matches(status, starts);

-- Moderators picked by whoever runs the server (who are in the ADMINS secret, not here).
CREATE TABLE IF NOT EXISTS moderators ( account_id TEXT PRIMARY KEY, character_id INTEGER NOT NULL, added_by TEXT NOT NULL, created INTEGER NOT NULL );

-- Battles between players: what each character allows, who they've blocked, requests and battles, who's in them, and the moves.
-- Nothing here is kept longer than a day, apart from the first two.
CREATE TABLE IF NOT EXISTS battle_prefs ( character_id INTEGER PRIMARY KEY, on_ INTEGER NOT NULL DEFAULT 0, invites TEXT NOT NULL DEFAULT 'anyone', party TEXT NOT NULL DEFAULT '{}', updated INTEGER NOT NULL, vit TEXT NOT NULL DEFAULT '', posts INTEGER NOT NULL DEFAULT 1 );
CREATE TABLE IF NOT EXISTS battle_aid ( id INTEGER PRIMARY KEY AUTOINCREMENT, to_char INTEGER NOT NULL, from_char INTEGER NOT NULL, label TEXT NOT NULL, hp INTEGER NOT NULL, mp INTEGER NOT NULL, cure INTEGER NOT NULL, created INTEGER NOT NULL );
CREATE INDEX IF NOT EXISTS battle_aid_to ON battle_aid(to_char);
CREATE TABLE IF NOT EXISTS battle_blocks ( account_id TEXT NOT NULL, name_key TEXT NOT NULL, PRIMARY KEY (account_id, name_key) );
CREATE TABLE IF NOT EXISTS battles ( id TEXT PRIMARY KEY, status TEXT NOT NULL, from_char INTEGER NOT NULL, to_char INTEGER NOT NULL, mine INTEGER NOT NULL, theirs INTEGER NOT NULL, created INTEGER NOT NULL, started INTEGER NOT NULL DEFAULT 0, place TEXT NOT NULL DEFAULT '', open INTEGER NOT NULL DEFAULT 0, npcs TEXT NOT NULL DEFAULT '', wild INTEGER NOT NULL DEFAULT 0, posts INTEGER NOT NULL DEFAULT 1 );
CREATE INDEX IF NOT EXISTS battles_created ON battles(created);
CREATE TABLE IF NOT EXISTS battle_people ( battle_id TEXT NOT NULL, character_id INTEGER NOT NULL, side INTEGER NOT NULL, spot INTEGER NOT NULL, state TEXT NOT NULL, sheet TEXT NOT NULL DEFAULT '', seen INTEGER NOT NULL DEFAULT 0, via INTEGER NOT NULL DEFAULT 0, late INTEGER NOT NULL DEFAULT 0, PRIMARY KEY (battle_id, character_id) );
CREATE INDEX IF NOT EXISTS battle_people_char ON battle_people(character_id, state);
CREATE TABLE IF NOT EXISTS battle_moves ( battle_id TEXT NOT NULL, n INTEGER NOT NULL, character_id INTEGER NOT NULL, data TEXT NOT NULL, created INTEGER NOT NULL, PRIMARY KEY (battle_id, n) );

-- who's writing something right now
CREATE TABLE IF NOT EXISTS typing ( character_id INTEGER PRIMARY KEY, kind TEXT NOT NULL, to_key TEXT NOT NULL DEFAULT '', until INTEGER NOT NULL );
CREATE INDEX IF NOT EXISTS typing_until ON typing(until);

-- what moderators have given people: handed over at the next check-in. And lasting changes to someone's battle stats
CREATE TABLE IF NOT EXISTS grants ( id INTEGER PRIMARY KEY AUTOINCREMENT, to_char INTEGER NOT NULL, by_account TEXT NOT NULL, data TEXT NOT NULL, created INTEGER NOT NULL );
CREATE INDEX IF NOT EXISTS grants_to ON grants(to_char, id);
CREATE TABLE IF NOT EXISTS boons ( character_id INTEGER PRIMARY KEY, plus TEXT NOT NULL, by_account TEXT NOT NULL, updated INTEGER NOT NULL );

-- Quests: who can play each one, who has, and what they said to its maker. The quest itself is a row in items.
CREATE TABLE IF NOT EXISTS quests ( item_id TEXT PRIMARY KEY, account_id TEXT NOT NULL, who TEXT NOT NULL DEFAULT 'me', code TEXT NOT NULL DEFAULT '', named INTEGER NOT NULL DEFAULT 0, adult INTEGER NOT NULL DEFAULT 0, done INTEGER NOT NULL DEFAULT 0, notes INTEGER NOT NULL DEFAULT 1, copies INTEGER NOT NULL DEFAULT 0, kinds TEXT NOT NULL DEFAULT '[]', card TEXT NOT NULL DEFAULT '{}', minutes INTEGER NOT NULL DEFAULT 0, anon TEXT NOT NULL DEFAULT '', from_name TEXT NOT NULL DEFAULT '', shared_at INTEGER NOT NULL DEFAULT 0, updated INTEGER NOT NULL );
CREATE INDEX IF NOT EXISTS quests_account ON quests(account_id);
CREATE INDEX IF NOT EXISTS quests_who ON quests(who, shared_at);
CREATE INDEX IF NOT EXISTS quests_code ON quests(code);
CREATE TABLE IF NOT EXISTS quest_people ( item_id TEXT NOT NULL, kind TEXT NOT NULL, ref TEXT NOT NULL, name TEXT NOT NULL, world TEXT NOT NULL DEFAULT '', PRIMARY KEY (item_id, kind, ref) );
CREATE INDEX IF NOT EXISTS quest_people_ref ON quest_people(kind, ref);
CREATE TABLE IF NOT EXISTS quest_runs ( item_id TEXT NOT NULL, character_id INTEGER NOT NULL, started INTEGER NOT NULL, finished INTEGER NOT NULL DEFAULT 0, PRIMARY KEY (item_id, character_id) );
CREATE TABLE IF NOT EXISTS quest_notes ( id INTEGER PRIMARY KEY AUTOINCREMENT, item_id TEXT NOT NULL, character_id INTEGER NOT NULL, text TEXT NOT NULL, created INTEGER NOT NULL, seen INTEGER NOT NULL DEFAULT 0 );
CREATE INDEX IF NOT EXISTS quest_notes_item ON quest_notes(item_id);

-- Groups playing a quest together: whoever leads it, the stage they're all on, and who's in it. They go when it's over or everyone's left.
CREATE TABLE IF NOT EXISTS crews ( id TEXT PRIMARY KEY, item_id TEXT NOT NULL, lead INTEGER NOT NULL, code TEXT NOT NULL, step INTEGER NOT NULL DEFAULT 0, turn INTEGER NOT NULL DEFAULT 1, spots TEXT NOT NULL DEFAULT '[]', talk INTEGER NOT NULL DEFAULT 0, done INTEGER NOT NULL DEFAULT 0, created INTEGER NOT NULL, updated INTEGER NOT NULL, begun INTEGER NOT NULL DEFAULT 0, rested INTEGER NOT NULL DEFAULT 0, saved INTEGER NOT NULL DEFAULT 0, rest_by INTEGER NOT NULL DEFAULT 0 );
CREATE INDEX IF NOT EXISTS crews_code ON crews(code);
CREATE INDEX IF NOT EXISTS crews_lead ON crews(lead);
CREATE TABLE IF NOT EXISTS crew_people ( crew_id TEXT NOT NULL, character_id INTEGER NOT NULL, state TEXT NOT NULL, near TEXT NOT NULL DEFAULT '[]', joined INTEGER NOT NULL, seen INTEGER NOT NULL, pl INTEGER NOT NULL DEFAULT 0, team INTEGER NOT NULL DEFAULT 0, PRIMARY KEY (crew_id, character_id) );
CREATE INDEX IF NOT EXISTS crew_people_char ON crew_people(character_id, state);

-- mounts people have left standing
CREATE TABLE IF NOT EXISTS parked ( character_id INTEGER PRIMARY KEY, id TEXT NOT NULL, world TEXT NOT NULL, territory INTEGER NOT NULL, ward INTEGER NOT NULL DEFAULT 0, instance INTEGER NOT NULL DEFAULT 0, mount INTEGER NOT NULL, gear TEXT NOT NULL DEFAULT '[]', size REAL NOT NULL DEFAULT 1, x REAL NOT NULL, y REAL NOT NULL, z REAL NOT NULL, yaw REAL NOT NULL, created INTEGER NOT NULL );
CREATE INDEX IF NOT EXISTS parked_place ON parked(territory, world);

-- players who've said they'll be an enemy in somebody's quest: how they look and fight, what they say, and who may see it
CREATE TABLE IF NOT EXISTS roles ( id TEXT PRIMARY KEY, item_id TEXT NOT NULL, account_id TEXT NOT NULL, character_id INTEGER NOT NULL, player TEXT NOT NULL, title TEXT NOT NULL, note TEXT NOT NULL DEFAULT '', state TEXT NOT NULL, shown TEXT NOT NULL DEFAULT '', look TEXT NOT NULL DEFAULT '', moves TEXT NOT NULL DEFAULT '[]', lines TEXT NOT NULL DEFAULT '[]', scope TEXT NOT NULL DEFAULT '', mod_scope TEXT NOT NULL DEFAULT '', who_then TEXT NOT NULL DEFAULT 'me', adult INTEGER NOT NULL DEFAULT 0, live INTEGER NOT NULL DEFAULT 1, pack_key TEXT NOT NULL DEFAULT '', pack_bytes INTEGER NOT NULL DEFAULT 0, pack_stamp INTEGER NOT NULL DEFAULT 0, created INTEGER NOT NULL, updated INTEGER NOT NULL );
CREATE INDEX IF NOT EXISTS roles_item ON roles(item_id);
CREATE INDEX IF NOT EXISTS roles_char ON roles(character_id, state);
