using System.Numerics;
using System.Text.Json;
using Dalamud.Game.ClientState.Conditions;
using Dalamud.Game.ClientState.Objects.Types;
using FFXIVClientStructs.FFXIV.Client.Game.Character;
using FFXIVClientStructs.FFXIV.Client.Game.Object;
using GameObj = FFXIVClientStructs.FFXIV.Client.Game.Object.GameObject;

namespace Commsphere;

// ---------- what a quest is made of, on top of its steps (Workshop.cs) ----------

/// <summary>A point on the way. Only the first in each zone says which zone that is.</summary>
public class TrailPoint
{
    public uint T { get; set; }
    public float X { get; set; }
    public float Z { get; set; }
    public string Zone { get; set; } = "";
}

/// <summary>Somebody to fight: a creature by its number, or a person who's already standing there.</summary>
public class QuestFoe
{
    public string Role { get; set; } = "";      // a player who's been asked to be this one (Roles)
    public string Name { get; set; } = "";
    public uint Base { get; set; }
    public uint NameId { get; set; }
    public bool Person { get; set; }
    public int Level { get; set; } = 1;          // Easy, Fair, Hard, Boss
    public float Size { get; set; } = 1;
    public bool Ally { get; set; }               // on the player's side
    public bool Betrays { get; set; }            // until it's won, and then not
    public uint T { get; set; }                  // where they've been put: 0 = nowhere in particular
    public float X { get; set; }
    public float Y { get; set; }                 // 0 = whatever the ground is there
    public float Z { get; set; }
    public float Yaw { get; set; }
    public float Lift { get; set; }              // how far off the ground, or into it

    public static readonly string[] Levels = ["Easy", "Fair", "Hard", "Boss"];
    public string Meet { get; set; } = "";       // said as you come near
    public List<DlgLine> Talk { get; set; } = []; // when they're talked to
    public string Again { get; set; } = "";      // and when they're talked to again
    public QuestFoe Clone()
    {
        var c = (QuestFoe)MemberwiseClone();
        c.Talk = System.Text.Json.JsonSerializer.Deserialize<List<DlgLine>>(System.Text.Json.JsonSerializer.Serialize(Talk ?? [], Json.Options), Json.Options) ?? [];
        return c;
    }
}

/// <summary>Something that happens at an exact place on the way: an ambush, or words on the screen.</summary>
public class TrailSpot
{
    public string Kind { get; set; } = "message";     // message | ambush
    public uint T { get; set; }
    public float X { get; set; }
    public float Z { get; set; }
    public int Radius { get; set; } = 8;
    public string Speaker { get; set; } = "";
    public string Text { get; set; } = "";
    public List<QuestFoe> Foes { get; set; } = [];
    public QuestDrops Drops { get; set; } = new();
}

public class FightLine
{
    public string At { get; set; } = "start";
    public int Hp { get; set; } = 50;            // for "hp": when they're down to this much
    public int Who { get; set; }                 // which of them says it
    public string Text { get; set; } = "";
}

public class QuestFight
{
    public List<QuestFoe> Foes { get; set; } = [];   // the first enemy leads the others
    public List<FightLine> Lines { get; set; } = [];
    public int FleeHp { get; set; }              // the leader gets away at this much, 0 = never
    public bool FleeAlone { get; set; }          // or once there's nobody else left
    public bool LeaderOnly { get; set; }         // the rest run when the leader falls
    public int Posts { get; set; } = 1;          // whether moves need writing: 0 no, 1 they can, 2 they must
    public int Song { get; set; }                // 0 = the player's own battle theme
    public QuestDrops Drops { get; set; } = new();
}

/// <summary>Who can play it and how it's listed.</summary>
public class QuestSettings
{
    public string Who { get; set; } = "me";      // me | party | people | bonds | fc | code | all
    public string Code { get; set; } = "";
    public bool Named { get; set; }
    public bool Adult { get; set; }
    public bool Finished { get; set; }
    public bool Notes { get; set; } = true;
    public bool Copies { get; set; }
    public List<string> Kinds { get; set; } = [];
    public List<QuestPerson> People { get; set; } = [];
}

public class QuestPerson
{
    public string Kind { get; set; } = "char";   // char | team
    public string Ref { get; set; } = "";
    public string Name { get; set; } = "";
    public string World { get; set; } = "";
}

/// <summary>What the list says about a quest without opening it.</summary>
public class QuestCard
{
    public string About { get; set; } = "";
    public int Steps { get; set; }
    public int Fights { get; set; }
    public int Bosses { get; set; }
    public int Posts { get; set; }               // how many of them need every move written
    public int Hardest { get; set; } = -1;
    public int Minutes { get; set; }
    public List<string> Zones { get; set; } = [];
    public List<string> Rewards { get; set; } = [];
    public string Reward { get; set; } = "";
    public List<TrailPoint> Trail { get; set; } = [];
}

public class ListedQuest : QuestSettings
{
    public WsItem Item { get; set; } = new();
    public QuestCard Card { get; set; } = new();
    public int Ended { get; set; }               // how many people have finished it
    public long SharedAt { get; set; }
    public string From { get; set; } = "";       // what it's a copy of
    public int Fresh { get; set; }               // comments you haven't read
}

public class QuestList { public List<ListedQuest> Results { get; set; } = []; public bool More { get; set; } }
public class QuestSaved { public bool Ok { get; set; } public string Code { get; set; } = ""; public List<QuestPerson> People { get; set; } = []; }
public class QuestEnded { public bool First { get; set; } public bool Notes { get; set; } }
public class QuestNote { public string Text { get; set; } = ""; public string Name { get; set; } = ""; public string World { get; set; } = ""; public long Created { get; set; } }
public class QuestNotes { public List<QuestNote> Results { get; set; } = []; }

public sealed partial class Api
{
    public Task<QuestList> Quests(string query) => Send<QuestList>(HttpMethod.Get, "/quests?" + query);
    public Task<QuestList> MyQuests() => Send<QuestList>(HttpMethod.Get, "/quests/mine");
    public Task<ListedQuest> QuestByCode(string code) => Send<ListedQuest>(HttpMethod.Get, $"/quests/code?code={Uri.EscapeDataString(code)}");
    public Task<QuestSaved> SetQuest(string id, QuestSettings s) =>
        Send<QuestSaved>(HttpMethod.Put, $"/quests/{id}", new { who = s.Who, named = s.Named, adult = s.Adult, finished = s.Finished, notes = s.Notes, copies = s.Copies, kinds = s.Kinds, people = s.People });
    public Task<JsonElement> QuestParty(object with) => Send<JsonElement>(HttpMethod.Post, "/quests/party", new { with });
    public Task<QuestSaved> NewQuestCode(string id) => Send<QuestSaved>(HttpMethod.Post, $"/quests/{id}/code", new { });
    public Task<WsItem> StartQuest(string id, long characterId, string code) => Send<WsItem>(HttpMethod.Post, $"/quests/{id}/start", new { characterId, code });
    public Task<QuestEnded> FinishQuest(string id, long characterId) => Send<QuestEnded>(HttpMethod.Post, $"/quests/{id}/finish", new { characterId });
    public Task<Created> CopyQuest(string id, long characterId, string code) => Send<Created>(HttpMethod.Post, $"/quests/{id}/copy", new { characterId, code });
    public Task<JsonElement> NoteQuest(string id, long characterId, string text) => Send<JsonElement>(HttpMethod.Post, $"/quests/{id}/note", new { characterId, text });
    public Task<QuestNotes> QuestNotes(string id) => Send<QuestNotes>(HttpMethod.Get, $"/quests/{id}/notes");
}

// ---------- the ones you're making ----------

/// <summary>A quest you're working on. It's kept on this PC as you go, and only what you Save reaches anybody else.</summary>
public class QuestDraft
{
    public string Key { get; set; } = "";        // the quest's id, or one of its own until it has one
    public WsItem Item { get; set; } = new();
    public QuestSettings Set { get; set; } = new();
    public bool Dirty { get; set; }
    [System.Text.Json.Serialization.JsonIgnore] public string Was = "";

    private static string Folder => Path.Combine(Plugin.Pi.GetPluginConfigDirectory(), "quests");
    private string File => Path.Combine(Folder, Key + ".json");
    public string Text() => JsonSerializer.Serialize(new { Item, Set }, Json.Options);

    /// <summary>Writes it down here if anything's changed since last time.</summary>
    public void Keep()
    {
        var now = Text();
        if (now == Was) return;
        if (Was != "") Dirty = true;
        Was = now;
        Write();
    }

    public void Write()
    {
        try { Directory.CreateDirectory(Folder); System.IO.File.WriteAllText(File, JsonSerializer.Serialize(this, Json.Options)); }
        catch (Exception e) { Plugin.Log.Warning(e, "Commsphere: couldn't keep a quest draft"); }
    }

    /// <summary>Nothing's been done to it yet.</summary>
    [System.Text.Json.Serialization.JsonIgnore] public bool Blank => Item.Id == "" && Item.Name.Trim() == "" && Item.Data.Summary.Trim() == "" && Item.Data.Steps.Count == 0;

    public void Forget() { try { System.IO.File.Delete(File); } catch { } }

    public static List<QuestDraft> All()
    {
        var list = new List<QuestDraft>();
        try
        {
            if (Directory.Exists(Folder))
                foreach (var f in Directory.GetFiles(Folder, "*.json"))
                    try { if (JsonSerializer.Deserialize<QuestDraft>(System.IO.File.ReadAllText(f), Json.Options) is { } d) { d.Was = d.Text(); list.Add(d); } }
                    catch (Exception e) { Plugin.Log.Warning(e, "Commsphere: a quest draft couldn't be read: " + f); }
        }
        catch (Exception e) { Plugin.Log.Warning(e, "Commsphere: quest drafts"); }
        // opening one that wasn't saved used to leave another just like it behind
        foreach (var d in list.Where(d => d.Item.Id == "").GroupBy(d => d.Was).SelectMany(g => g.Skip(1)).Concat(list.Where(d => d.Blank)).Distinct().ToList()) { d.Forget(); list.Remove(d); }
        return list;
    }

    // ---------- what's missing ----------

    /// <summary>What has to be sorted out before anybody else can play it: which step (-1 the story itself), and what.</summary>
    public static List<(int Step, string Says)> Missing(WsItem q)
    {
        var l = new List<(int, string)>();
        var d = q.Data;
        if (q.Name.Trim() == "") l.Add((-1, "It needs a title."));
        if (d.Summary.Trim() == "") l.Add((-1, "Say what it's about."));
        if (d.Steps.Count == 0) l.Add((-1, "Add a step."));
        for (var i = 0; i < d.Steps.Count; i++)
        {
            var s = d.Steps[i];
            var n = $"Step {i + 1}: ";
            if (s.Title.Trim() == "") l.Add((i, n + "it needs a title."));
            switch (s.Goal?.Kind)
            {
                case "search" when s.Things.Any(t => !t.Extra): break;
                case "place" or "search" when s.Goal.Territory == 0: l.Add((i, n + "put the place on the map.")); break;
                case "item" when s.Goal.Item == "": l.Add((i, n + "pick the item.")); break;
                case "talk" when s.Goal.Npc == 0: l.Add((i, n + "pick who they talk to.")); break;
                case "emote" when s.Goal.Emote == 0: l.Add((i, n + "pick the emote.")); break;
                case "say" when s.Goal.Text.Trim() == "": l.Add((i, n + "write the words to say.")); break;
                case "weather" when s.Goal.Weather == 0: l.Add((i, n + "pick the weather.")); break;
                case "battle" when s.Fight?.Foes.Any(f => !f.Ally) != true: l.Add((i, n + "pick who they fight.")); break;
            }
            if (s.People.FirstOrDefault(f => f.T == 0) is { } lost) l.Add((i, n + $"put {lost.Name} on the map."));
            if (s.Walk == "mine" && Encounters.Of(s) is var way && (way.Count == 0 || way.Any(g => !g.Local && g.Foes.Count == 0))) l.Add((i, n + "pick enemies for the way there."));
            if (s.Things.Any(t => t.T == 0 && Saves.Is(t))) l.Add((i, n + "put its save point on the map."));
            if (s.Things.Any(t => t.T == 0 && !Saves.Is(t))) l.Add((i, n + "put everything to look at on the map."));
            if (new[] { s.Fight?.Drops }.Concat(Encounters.Of(s).Select(g => g.Drops)).Concat(s.Spots.Select(o => o.Drops)).Any(x => x is { Mode: "mine" } && x.Items.Count + x.Wheel.Count == 0)) l.Add((i, n + "pick what the enemies leave, or set it to nothing."));
            if (s.Spots.Any(p => p.Kind == "ambush" && p.Foes.Count == 0)) l.Add((i, n + "an ambush has nobody in it."));
            if (s.Spots.Any(p => p.Kind == "message" && p.Text.Trim() == "")) l.Add((i, n + "a message has no words."));
            if (s.Spoken().Any(x => x.Text.Trim() == "")) l.Add((i, n + "a line of talk is empty."));
            if (s.Spoken().SelectMany(x => x.Choices).Any(c => c.Text.Trim() == "")) l.Add((i, n + "an answer is empty."));
            if (s.Spoken().SelectMany(x => x.Choices).Any(c => c.Goto >= d.Steps.Count || c.Fail >= d.Steps.Count)) l.Add((i, n + "an answer goes to a step that isn't there."));
        }
        return l;
    }
}

// ---------- trails ----------

/// <summary>The sums behind a trail, with nothing of the game in them.</summary>
public static class Trails
{
    /// <summary>A walked line with only the points it needs: none of them is further than this from the line that's left.</summary>
    public static List<TrailPoint> Tidy(List<TrailPoint> p, float within = 1.5f)
    {
        var keep = new List<TrailPoint>();
        for (var i = 0; i < p.Count;)
        {
            var j = i;
            while (j + 1 < p.Count && p[j + 1].T == p[i].T) j++;
            var on = new bool[j - i + 1];
            on[0] = on[^1] = true;
            var todo = new Stack<(int A, int B)>();
            todo.Push((i, j));
            while (todo.TryPop(out var s))
            {
                var (far, at) = (0f, -1);
                for (var k = s.A + 1; k < s.B; k++) if (Off(p[k], p[s.A], p[s.B]) is var o && o > far) (far, at) = (o, k);
                if (far <= within) continue;
                on[at - i] = true;
                todo.Push((s.A, at)); todo.Push((at, s.B));
            }
            for (var k = i; k <= j; k++) if (on[k - i]) keep.Add(p[k]);
            i = j + 1;
        }
        return keep;
    }

    private static float Off(TrailPoint p, TrailPoint a, TrailPoint b)
    {
        Vector2 v = new(p.X, p.Z), s = new(a.X, a.Z), e = new(b.X, b.Z), d = e - s;
        var k = d.LengthSquared() < 0.0001f ? 0 : Math.Clamp(Vector2.Dot(v - s, d) / d.LengthSquared(), 0, 1);
        return Vector2.Distance(v, s + d * k);
    }

    /// <summary>How far along it somebody is, 0 to 1, by whichever part of it they're nearest. Null in a zone it doesn't go through.</summary>
    public static float? Along(List<TrailPoint> p, uint t, float x, float z)
    {
        float all = 0, best = float.MaxValue, at = 0;
        var me = new Vector2(x, z);
        for (var i = 0; i + 1 < p.Count; i++)
        {
            if (p[i].T != p[i + 1].T) continue;
            Vector2 a = new(p[i].X, p[i].Z), d = new Vector2(p[i + 1].X, p[i + 1].Z) - a;
            var len = d.Length();
            if (p[i].T == t && len > 0.01f)
            {
                var k = Math.Clamp(Vector2.Dot(me - a, d) / (len * len), 0, 1);
                var off = Vector2.Distance(me, a + d * k);
                if (off < best) (best, at) = (off, all + len * k);
            }
            all += len;
        }
        return best == float.MaxValue || all < 0.01f ? null : at / all;
    }

    /// <summary>How much tougher than they were made, going by how far along it is: 1 harder as it goes, 2 in waves, 3 all at the end.</summary>
    public static int Harder(int pace, float along, int battle) => pace switch
    {
        1 => along > 0.75f ? 2 : along > 0.4f ? 1 : 0,
        2 => battle % 3 == 2 ? 1 : 0,
        3 => along > 0.75f ? 2 : 0,
        _ => 0,
    };
}

// ---------- the one you're following ----------

/// <summary>
/// The quest you're following: its trail on the map, what happens on the way, its battles, and its words on the screen. Only one
/// at a time, so two makers' ambushes never meet.
/// </summary>
public static class Following
{
    private static Configuration Cfg => Plugin.Config;
    /// <summary>One being tried out from the Quest Maker. It's nowhere but here, and hands nothing out.</summary>
    public static QuestProgress? Test;

    public static QuestProgress? Now => Test ?? (Crew.On ? Crew.Mine is { Done: false } m ? m : null : Followed);
    /// <summary>The one you picked yourself, whatever your party's doing.</summary>
    public static QuestProgress? Followed => (Cfg.FollowQuest != "" && Cfg.Quests.TryGetValue(Cfg.FollowQuest, out var p) && p is { Done: false, Quest: not null } && p.CharacterId == Workshop.CharacterId ? p : null);
    public static bool Is(QuestProgress p) => p == Now;
    public static QuestStep? Step => Now is { } p ? p.Quest!.Data.Steps.ElementAtOrDefault(p.Step) : null;

    public static void Follow(QuestProgress? p)
    {
        // the clock on a timed step stops while it's put down
        var was = Now;
        Crew.Chose(p);
        var t = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        if (was is { Done: false } && was != p) was.PausedAt = t;
        if (p is { PausedAt: > 0 }) { if (p.Arrived > 0) p.Arrived += t - p.PausedAt; p.PausedAt = 0; }
        Cfg.FollowQuest = p == null ? "" : Workshop.QuestKey(p.CharacterId, p.ItemId);
        Cfg.Save();
        Reset();
    }

    public static void TryOut(WsItem quest, int from)
    {
        StopTest();
        var q = quest.Clone();
        if (q.Id == "") { q.Id = "test"; Cfg.QuestSaves.Remove(Workshop.QuestKey(Workshop.CharacterId, q.Id)); }
        Cues.Restart(q);
        Vitals.Rest();
        Test = new QuestProgress { CharacterId = Workshop.CharacterId, ItemId = q.Id, Quest = q, Step = Math.Clamp(from, 0, Math.Max(0, q.Data.Steps.Count - 1)), Test = true, Started = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() };
        Reset();
        Plugin.Chat.Print($"[Commsphere] Testing {q.Name} from step {Test.Step + 1}. Nothing is handed out.");
        Workshop.Arrive(Test);
    }

    public static void StopTest()
    {
        if (Test == null) return;
        if (Test.Quest != null) Cues.Restart(Test.Quest);
        Stand.Hush();
        Test = null;
        Cast.Clear();
        Reset();
    }

    /// <summary>What you're on has changed from outside.</summary>
    public static void Moved() => Reset();

    private static string at = "", atStep = "";
    private static bool talking, left_;                      // to whoever this step's about, and: they've said no and haven't walked off yet
    private static readonly HashSet<int> passed = [];        // the spots of this step that have happened
    private static DateTime began;
    private static bool warned;
    private static Vector3 last;

    private static void Reset() { at = atStep = ""; Cast.Clear(); Cast.Fresh(); Cast.Rested(); }

    /// <summary>Whether random battles on the way are the maker's business: "none", "mine", or "" for the player's own setting.</summary>
    public static string Walk => Step is { } s && Cfg.Combat.On ? s.Walk : "";
    public static int WalkOften => Step?.WalkOften ?? 1;

    /// <summary>Where this step wants you, for the map and the pointers.</summary>
    public static (uint T, float X, float Y, float Z)? Aim()
    {
        if (Now is not { } p || Step is not { } s) return null;
        if (Things.Aim(p, s, Plugin.Ot.LocalPlayer?.Position ?? default) is { } t) return (t.T, t.X, t.Y, t.Z);
        return s.Goal is { Territory: > 0 } g && g.Kind is "place" or "search" or "battle" or "talk" ? (s.Goal.Territory, s.Goal.X, s.Goal.Y, s.Goal.Z) : null;
    }

    /// <summary>Minutes left on this step, or null when it isn't timed.</summary>
    public static double? Left => Step is { Minutes: > 0 } s && Now is { } p && p.Arrived > 0 ? Math.Max(0, s.Minutes - (DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() - p.Arrived) / 60000.0) : null;

    /// <summary>It went wrong: again, back a step, or on regardless, as its maker says.</summary>
    public static void Failed(QuestProgress p, string why)
    {
        if (p.Quest?.Data.Steps.ElementAtOrDefault(p.Step) is not { } s) return;
        Subtitles.Say("", s.FailText.Trim() != "" ? Workshop.Fill(s.FailText) : why, p.Quest.Name);
        Cast.Clear();
        // with others, it's the leader who decides whether everybody goes back
        if (Crew.Shares(p) && !Crew.Lead) return;
        var was = p.Step;
        if (s.OnFail == "on") { Workshop.Advance(p, p.Step + 1); return; }
        if (s.OnFail == "back" && p.Step > 0) { p.Cleared.Remove(p.Step - 1); p.Step--; Workshop.Arrive(p); }
        p.Arrived = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        if (!p.Test) Cfg.Save();
        if (Crew.Shares(p) && (p.Step != was || s.Minutes > 0)) Crew.Step(was, p.Step);
    }

    private static readonly HashSet<QuestFoe> met = [], spoke = [];

    /// <summary>Whoever this step's about going up to, if they've words of their own. Otherwise it's the step's narration that's heard.</summary>
    public static QuestFoe? Host(QuestStep s) => s.Goal is { Kind: "talk", Territory: > 0 } g ? s.People.FirstOrDefault(f => f.Base == g.Npc && f.Talk is { Count: > 0 }) : null;

    /// <summary>Somebody on this step you could click to talk to.</summary>
    public static bool Talks(QuestFoe f) => Step is { } s && (f.Talk is { Count: > 0 } || !string.IsNullOrWhiteSpace(f.Again)) && s.People.Contains(f) && Host(s) != f;

    public static void Chat(QuestFoe f)
    {
        if (Now is not { } p || !Talks(f) || Plugin.Talk.IsOpen) return;
        var again = f.Talk.Count == 0 || spoke.Contains(f) && !string.IsNullOrWhiteSpace(f.Again);
        spoke.Add(f);
        Plugin.Talk.With(p, p.Quest!, f, again);
    }

    /// <summary>Ten times a second.</summary>
    public static void Tick()
    {
        if (Now is not { } p || Step is not { } s) { if (at != "") Reset(); return; }
        var key = $"{p.ItemId}:{p.Step}:{p.Arrived}";
        if (key != at) { at = key; passed.Clear(); warned = false; talking = left_ = false; met.Clear(); spoke.Clear(); began = DateTime.UtcNow; if (Cast.Any) Cast.Clear(); }
        var which = $"{p.ItemId}:{p.Step}";
        if (which != atStep) { atStep = which; Cast.Fresh(); }
        if (RpMap.Where() is not { } here || Plugin.Cond[ConditionFlag.BetweenAreas] || Plugin.Cond[ConditionFlag.OccupiedInCutSceneEvent] || Plugin.Cond[ConditionFlag.WatchingCutscene]) return;
        if (CombatStage.Busy || Plugin.Talk.IsOpen) { last = here.Pos; return; }

        if (Left is { } left)
        {
            if (left <= 0 && (!Crew.Shares(p) || Crew.Lead)) { Failed(p, "You ran out of time."); return; }
            if (left <= 1 && !warned && s.Minutes > 1) { warned = true; Subtitles.Say("", "One minute left.", ""); }
        }

        // somebody the maker's put there: walk up and they talk, and once they've had their say it's done
        if (s.Goal is { Kind: "talk", Territory: > 0 } to)
        {
            var far = to.Territory == here.Territory ? Vector2.Distance(new(to.X, to.Z), new(here.Pos.X, here.Pos.Z)) : 999;
            var tells = !Crew.Shares(p) || Crew.Lead;
            if (talking) { talking = false; if (Plugin.Talk.Heard && tells) { Workshop.Advance(p, p.Step + 1); return; } left_ = true; }
            if (left_ && far > 7) left_ = false;
            if (far <= Math.Clamp(to.Radius, 3, 6) && !left_ && !Plugin.Cond[ConditionFlag.Mounted])
            {
                var host = Host(s);
                if ((host?.Talk ?? s.Dialogue).Count == 0) { if (tells) Workshop.Advance(p, p.Step + 1); return; }
                talking = true;
                Crew.Talk();
                if (host != null) Plugin.Talk.With(p, p.Quest!, host); else Plugin.Talk.Play(p, p.Quest!, p.Step);
                return;
            }
        }

        foreach (var f in s.People)
        {
            if (string.IsNullOrWhiteSpace(f.Meet) || f.T != here.Territory || met.Contains(f) || Vector2.Distance(new(f.X, f.Z), new(here.Pos.X, here.Pos.Z)) > 9) continue;
            met.Add(f);
            Subtitles.Say(f.Name, Workshop.Fill(f.Meet), p.Quest!.Name);
        }

        for (var i = 0; i < s.Spots.Count; i++)
        {
            var o = s.Spots[i];
            if (passed.Contains(i) || o.Kind != "message" && Crew.On && Crew.Now!.Spots.Contains(i) || o.T != here.Territory || Vector2.Distance(new(o.X, o.Z), new(here.Pos.X, here.Pos.Z)) > Math.Max(3, o.Radius)) continue;
            if (o.Kind == "message") { passed.Add(i); Subtitles.Say(Workshop.Fill(o.Speaker), Workshop.Fill(o.Text), p.Quest!.Name); continue; }
            if (!Cfg.Combat.On) { passed.Add(i); continue; }
            if (!s.OnFoot && !Cast.Engaged && Crew.Starts && Encounters.Halt()) continue;
            if (Cast.Engaged || !Cast.Free) continue;         // riding past, or in the middle of something: it waits for you
            passed.Add(i);
            var n = i;
            void Spring()
            {
                if (o.Text.Trim() != "") Subtitles.Say(o.Speaker.Trim() != "" ? Workshop.Fill(o.Speaker) : o.Foes.FirstOrDefault()?.Name ?? "", Workshop.Fill(o.Text), p.Quest!.Name);
                Cast.Ambush(o.Foes, spot: n);
            }
            if (Crew.Shares(p)) Crew.Claim(n, Spring); else Spring();
        }

        if (s.Goal is { Kind: "battle" } g && s.Fight is { } fight && Cfg.Combat.On) Cast.Watch(p, g, fight, here, (DateTime.UtcNow - began).TotalSeconds > 1.5);
        last = here.Pos;
    }

    /// <summary>A battle of this quest's is over: won, lost, or neither.</summary>
    internal static void Fought(QuestProgress p, bool? won)
    {
        if (Now is not { } n || n.ItemId != p.ItemId) return;
        p = n;
        // whatever's next lets you get your breath back first
        if (RpMap.Where() is { } w) Cast.Rest(w);
        if (won == true) Workshop.Advance(p, p.Step + 1);
        else
        {
            if (won == false) Failed(p, "You were beaten.");
            // the same battle's still in front of them: it doesn't start again in their face
            if (Now == p && Cast.Waiting) Subtitles.Say("", Step?.Goal is { Territory: > 0 } ? "Walk away and come back when you're ready to try again." : "Press Fight again in your Journal when you're ready.", "");
        }
    }
}

/// <summary>Words on the screen, the way FFX puts them there: along the bottom, one line after another. They go in chat too, to read back.</summary>
public static class Subtitles
{
    public sealed record Line(string Who, string Text, double For);
    private static readonly Queue<Line> next = [];
    private static DateTime since;
    public static Line? Now { get; private set; }
    public static string Card { get; private set; } = "";
    public static string CardUnder { get; private set; } = "";
    private static DateTime cardAt;
    public static double CardAge => Card == "" ? 99 : (DateTime.UtcNow - cardAt).TotalSeconds;
    public static double Age => (DateTime.UtcNow - since).TotalSeconds;

    /// <summary>About how long it takes to read, and never gone in a blink.</summary>
    public static double Time(string s) => Math.Clamp(1.6 + s.Length * 0.055, 2.4, 11);

    public static void Say(string who, string text, string from)
    {
        text = text.Trim();
        if (text == "") return;
        next.Enqueue(new Line(who, text, Time(text)));
        Plugin.Chat.Print("[Commsphere] " + (who != "" ? $"{who}: {text}" : from != "" ? $"{from}: {text}" : text));
    }

    public static int Behind => next.Count + (Now == null ? 0 : 1);
    public static void Title(string title, string under) { (Card, CardUnder, cardAt) = (title, under, DateTime.UtcNow); }

    public static void Tick()
    {
        if (Now is { } n && Age > n.For) Now = null;
        if (Now == null && next.TryDequeue(out var l)) { Now = l; since = DateTime.UtcNow; }
        if (CardAge > 4.5) Card = "";
    }

    public static void Clear() { next.Clear(); Now = null; Card = ""; }
}

/// <summary>
/// The enemies a quest brings. They're put into the world the same way a summon is: by this game's own means, on this screen and no
/// other, and the server never hears of them.
/// </summary>
public static unsafe class Cast
{
    private enum Stage { None, Standing, Coming, Asking, Fighting, Turning }
    private static readonly List<Puppet> here = [];
    public static IReadOnlyList<Puppet> Here => here;
    private static readonly List<(QuestFoe Who, ulong Id, Fighter? As)> people = [];      // who was already standing there
    private static Stage now;
    private static QuestProgress? quest;           // whose battle finishes a step; null for one on the way
    private static QuestFight? fight;
    private static bool armed = true, began, noticed, hurt, alone, wild, second;
    private static readonly HashSet<int> said = [];
    private static DateTime turnAt = DateTime.MaxValue, giveUp;

    public static bool Any => now != Stage.None;
    /// <summary>More than just standing there waiting for somebody to walk up.</summary>
    public static bool Engaged => now is not (Stage.None or Stage.Standing);
    /// <summary>A step that's only just begun: whatever happened with the last one's enemies is done with.</summary>
    public static void Fresh() => (armed, noticed) = (true, false);
    public static bool Fighting => now == Stage.Fighting;
    /// <summary>They're somewhere a battle can start.</summary>
    public static bool Free => CombatStage.CantStart() == "" && !CombatStage.Busy && Duel.Now == Duel.Stage.None && Vitals.Mine.Hp > 0 && !Plugin.Cond[ConditionFlag.InFlight] && !Plugin.Cond[ConditionFlag.Jumping] && !Plugin.Cond[ConditionFlag.Swimming] && !Plugin.Cond[ConditionFlag.Diving];
    /// <summary>Why the battle in front of you isn't starting, if it isn't.</summary>
    public static string Why { get; private set; } = "";
    /// <summary>You've lost it or left it, and it waits for you to say so before it starts again.</summary>
    public static bool Waiting => !armed && now == Stage.None;
    public static void Again() { armed = true; rest = null; }

    private static RpMap.Place? rest;              // where the last battle was won, until you've moved on from it
    public static void Rest(RpMap.Place at) => rest = at;
    public static void Rested() { rest = null; Resting = false; }
    /// <summary>The next battle's ready, and waits for you to walk on.</summary>
    public static bool Resting { get; private set; }

    // ---------- the battle a step is for ----------

    /// <summary>Stands them where the maker put them once you're near enough to see it, and starts when you walk up.</summary>
    public static void Watch(QuestProgress p, StepGoal g, QuestFight f, RpMap.Place at, bool settled)
    {
        Why = "";
        Resting = false;
        if (now is Stage.Coming or Stage.Asking or Stage.Fighting or Stage.Turning || !settled) return;
        if (p.Cleared.Contains(p.Step)) { Clear(); Workshop.Advance(p, p.Step + 1); return; }      // won already: never twice
        if (rest is { } r)
        {
            // two battles in a row, and you're still standing where the first one was
            var same = r.Territory == at.Territory && (g.Territory == 0 || g.Territory == r.Territory && Vector2.Distance(new(g.X, g.Z), new(r.Pos.X, r.Pos.Z)) <= Math.Max(8, g.Radius));
            if (same && Vector3.Distance(r.Pos, at.Pos) < 12) { Resting = true; return; }
            rest = null;
        }
        var anywhere = g.Territory == 0;
        if (!anywhere && (g.Territory != at.Territory || g.Ward != 0 && g.Ward != at.Ward)) { Clear(); armed = true; return; }
        var far = anywhere ? 0 : Vector2.Distance(new(g.X, g.Z), new(at.Pos.X, at.Pos.Z));
        if (far > 70) { Clear(); armed = true; return; }
        if (!armed) { if (far > 22) armed = true; else return; }
        if (now == Stage.None)
        {
            if (far > 45) return;
            var middle = anywhere ? Ahead(6) : Puppets.Floor(new Vector3(g.X, g.Y, g.Z), at.Pos.Y);
            Bring(f.Foes, middle, MathF.Atan2(at.Pos.X - middle.X, at.Pos.Z - middle.Z));
            (quest, fight, now, wild, at_) = (p, f, Stage.Standing, false, -1);
        }
        if (!noticed && far < 24) { noticed = true; Speak("seen"); }
        if (far > Math.Max(8, g.Radius)) return;
        // your party's battles are its leader's to walk into, and you're in them when they do
        if (!Crew.Starts) { Why = $"{Crew.Starter()?.Display} starts the battle."; return; }
        if (Missing() is { } who) { Why = $"{who} isn't here right now."; return; }
        if (CombatStage.CantStart() is { Length: > 0 } why) { Why = why; return; }
        if (Free) Go();
    }

    /// <summary>From nowhere: they're in front of you, and it starts.</summary>
    public static void Ambush(List<QuestFoe> foes, bool random = false, int spot = -1, int group = -1)
    {
        if (Engaged || foes.Count == 0) return;
        var at = Ahead(6);
        var me = Plugin.Ot.LocalPlayer!.Position;
        Bring(foes, at, MathF.Atan2(me.X - at.X, me.Z - at.Z));
        (quest, fight, wild, at_) = (null, null, random, group >= 0 ? -10 - group : random ? -2 : spot);
        Go();
    }

    private static void Go() { now = Stage.Coming; giveUp = DateTime.UtcNow.AddSeconds(10); }

    private static string? Missing() => people.FirstOrDefault(p => Plugin.Ot.All(o => o.GameObjectId != p.Id)).Who?.Name;

    // ---------- putting them there ----------

    private static float? Hit(Vector3 from, Vector3 way, float dist) => CombatStage.SolidAt(from, way, dist);

    private static Vector3 Ahead(float far)
    {
        var me = Plugin.Ot.LocalPlayer!;
        var way = new Vector3(MathF.Sin(me.Rotation), 0, MathF.Cos(me.Rotation));
        var ground = new Ground(Hit);
        for (var d = far; d > 1.5f; d -= 1.5f) if (ground.Walk(me.Position, me.Position + way * d) is { } p) return p;
        return me.Position + way * 1.5f;
    }

    private static void Bring(List<QuestFoe> foes, Vector3 middle, float yaw)
    {
        Clear();
        var near = Plugin.Ot.LocalPlayer!.Position.Y;
        foreach (var (f, at, way) in Puppets.Spots(foes.Take(6), Plugin.Cs.TerritoryType, middle, yaw, near))
        {
            // somebody who hasn't been put anywhere, and is really standing there, plays themselves
            if (f is { Person: true, T: 0, Role: "" } && Plugin.Ot.Where(o => o.Address != 0 && ((GameObj*)o.Address)->BaseId == f.Base && o.ObjectKind == Dalamud.Game.ClientState.Objects.Enums.ObjectKind.EventNpc && Vector3.Distance(o.Position, middle) < 25).OrderBy(o => Vector3.Distance(o.Position, middle)).FirstOrDefault() is { } real) { people.Add((f, real.GameObjectId, null)); continue; }
            if (Puppets.Make(f, at, way) is { } v) here.Add(v);
        }
    }

    private static void Send(Puppet v) { here.Remove(v); Puppets.Send(v); }

    /// <summary>All of them, straight away.</summary>
    public static void Clear()
    {
        if (now == Stage.Fighting && CombatStage.Fight != null) { (quest, fight) = (null, null); CombatStage.Stop(); }
        foreach (var v in here.ToArray()) Send(v);
        people.Clear(); said.Clear();
        (now, quest, fight, began, hurt, alone, wild, turnAt) = (Stage.None, null, null, false, false, false, false, DateTime.MaxValue);
        Why = "";
    }

    /// <summary>Every frame.</summary>
    public static void Frame()
    {
        if (now == Stage.None && here.Count == 0) return;
        if (!Plugin.Cs.IsLoggedIn || Plugin.Ot.LocalPlayer is not { } me || Plugin.Cond[ConditionFlag.BetweenAreas] || Plugin.Cs.IsGPosing && !CombatStage.Busy) { Clear(); return; }
        var dt = Math.Min(0.1f, (float)Plugin.Framework.UpdateDelta.TotalSeconds);
        foreach (var v in here.ToArray())
        {
            if (v.As is { Gone: true }) v.Want = 0;           // it got away
            if (!Puppets.Tend(v, dt)) { Send(v); continue; }
            if (v.Want == 0 && v.Seen == 0 && now is not (Stage.Fighting or Stage.Asking)) Send(v);
        }
        switch (now)
        {
            case Stage.Coming:
                if (DateTime.UtcNow > giveUp || here.Count == 0 && people.Count == 0) { var q = quest; Plugin.Log.Warning("Commsphere quest: the battle couldn't start"); if (q != null) Plugin.Chat.Print("[Commsphere] The enemies for this battle couldn't be brought in. Details are in /xllog."); Clear(); armed = false; break; }
                if (here.All(v => v.Drawn && v.Seen > 0.5f) && Free) Begin(false);
                break;
            // asking the rest of your party. If it comes to nothing, they go back to standing there
            case Stage.Asking when Duel.Now != Duel.Stage.None || CombatStage.Fight != null: giveUp = DateTime.UtcNow.AddSeconds(8); break;
            case Stage.Asking when DateTime.UtcNow > giveUp: Clear(); armed = false; break;
            case Stage.Fighting: Follow(); break;
            // whoever starts your battles starts this one too
            case Stage.Turning when DateTime.UtcNow > turnAt && turnAt != DateTime.MaxValue && !Crew.Starts && DateTime.UtcNow < turnAt.AddSeconds(20): break;
            case Stage.Turning when DateTime.UtcNow > turnAt && Free: turnAt = DateTime.MaxValue; Begin(true); break;
            case Stage.Turning when DateTime.UtcNow > turnAt.AddSeconds(20) && turnAt != DateTime.MaxValue: { var q = quest; Clear(); if (q != null) Following.Fought(q, true); break; }
        }
    }

    // ---------- the fight ----------

    private static readonly int[] Tough = [1, 2, 3, 4];        // the battle setup's own Weaker, Even match, Tougher and Boss

    private static void Begin(bool turned)
    {
        var all = here.Where(v => v.Want > 0).Select(v => (v.Who, v.Id, One: (Puppet?)v)).Concat(people.Select(p => (p.Who, p.Id, One: (Puppet?)null))).ToList();
        if (turned) all = all.Where(x => x.Who.Ally && x.Who.Betrays).ToList();
        var against = all.Count(x => turned || !x.Who.Ally);
        if (against == 0) { Clear(); return; }
        var list = new List<Fighter> { UI.BattleSetupWindow.Mine() };
        var order = fight?.Foes ?? [];
        foreach (var x in all.OrderBy(x => order.IndexOf(x.Who)))
        {
            var ours = !turned && x.Who.Ally;
            var level = ours ? 2 : Tough[Math.Clamp(x.Who.Level, 0, 3)];
            var boss = !ours && x.Who.Level == 3;
            var f = new Fighter
            {
                Name = Roles.NameOf(x.Who), Role = x.Who.Role, Ours = ours, ObjectId = x.Id, Points = [.. UI.BattleSetupWindow.PointsOf(level)], Boss = boss, Kind = Plugin.Ot.SearchById(x.Id) is { } it ? Kin.Of(it) : 0,
                HpTimes = ours ? 1 : Commsphere.Fight.FoeHp(1, against, boss) * (wild ? Wander.Lighter(against) : 1), HitTimes = ours ? 1 : Commsphere.Fight.FoeHit(1, against, boss, wild), Picture = UI.BattleSetupWindow.PictureOf(x.Id),
            };
            f.Moves.AddRange(FoeMoves.For(f));
            if (x.One is { } one) one.As = f;
            else { var i = people.FindIndex(p => p.Id == x.Id); people[i] = people[i] with { As = f }; }
            list.Add(f);
        }
        // whoever's already been beaten has nothing more to say
        foreach (var v in here) if (list.All(f => f != v.As)) v.As = null;
        for (var i = 0; i < people.Count; i++) if (list.All(f => f != people[i].As)) people[i] = people[i] with { As = null };
        said.Clear(); halved.Clear(); Roles.Begin();
        (began, hurt, alone, second) = (false, false, turned, turned);
        CombatStage.Tune = fight?.Song ?? 0;
        CombatStage.Wild = wild;
        CombatStage.Rule = wild ? 0 : fight?.Posts ?? 0;
        var with = Crew.On ? Crew.Mates().Where(m => m.Obj != null && Vector3.Distance(m.Obj.Position, Plugin.Ot.LocalPlayer!.Position) < 60).ToList() : [];
        if (with.Count > 0 && Following.Test == null && (quest == null || Crew.Shares(quest)))
        {
            (now, giveUp) = (Stage.Asking, DateTime.UtcNow.AddSeconds(8));
            var p = Following.Now;
            var scene = $"{p?.ItemId}:{p?.Step ?? 0}:{at_}:{(turned ? 1 : 0)}:{fight?.FleeHp ?? 0}:{(fight?.FleeAlone == true ? 1 : 0)}:{(fight?.LeaderOnly == true ? 1 : 0)}";
            Duel.AskParty(list.Skip(1).ToList(), wild, with.Select(m => (m.Name, m.World)).ToHashSet(), f => (Looks(f), scene));
            return;
        }
        now = Stage.Fighting;
        if (CombatStage.Start(list, private_: true)) return;
        CombatStage.Wild = false;
        Clear();
        armed = false;
    }

    /// <summary>What this one leaves. Null when it isn't a quest's battle, and then it's up to the usual.</summary>
    internal static List<(string Name, int Count)>? Spoils(Fight f)
    {
        if (now != Stage.Fighting || Following.Now is not { } p) return null;
        // somebody on your side is about to turn on you: it isn't won yet
        if (!second && fight != null && Them().Any(x => x.F is { Ours: true, Up: true } && fight.Foes[x.I].Betrays)) return [];
        var (d, slot) = Encounters.Of(Following.Step, p.Step, at_);
        if (d == null) return p.Test ? [] : null;
        return d.Mode == "" ? p.Test ? [] : Loot.Take(f) : Encounters.Take(p, d, slot);
    }

    private static int at_ = -1;                   // the spot an ambush was at, -1 when it's the step's own battle and -2 for one met on the way

    /// <summary>How somebody here looks and where they're standing, for the others to bring them in too.</summary>
    private static QuestFoe Looks(Fighter f)
    {
        var v = here.FirstOrDefault(v => v.As == f);
        var c = (v?.Who ?? people.First(p => p.As == f).Who).Clone();
        if (v != null) (c.T, c.X, c.Y, c.Z, c.Yaw, c.Lift) = (Plugin.Cs.TerritoryType, MathF.Round(v.At.X, 2), MathF.Round(v.At.Y - c.Lift, 2), MathF.Round(v.At.Z, 2), v.Yaw, c.Lift);
        else c.T = 0;                               // really there, so everybody's got them already
        return c;
    }

    /// <summary>
    /// A battle everyone's in: whoever isn't on your screen yet is brought in, and each is who they are in the list the server
    /// sent, so what they say and when they've had enough comes out the same for all of you.
    /// </summary>
    public static void Enter(List<DuelNpc> npcs, List<Fighter> as_, bool random)
    {
        var looks = npcs.Select(n => n.Look!).ToList();
        var c = npcs[0].Scene.Split(':');
        int N(int i) => c.Length == 7 && int.TryParse(c[i], out var n) ? n : 0;
        var (turned, stage, p) = (N(3) == 1, N(2) == -1, Following.Now);
        var ours = p != null && p.ItemId == c[0] && p.Step == N(1) ? p : null;
        var mine = stage && ours?.Quest!.Data.Steps[ours.Step] is { Goal.Kind: "battle", Fight: { } own } ? own : null;
        var had = here.ToList();
        here.Clear(); people.Clear();
        var near = Plugin.Ot.LocalPlayer!.Position;
        for (var i = 0; i < looks.Count; i++)
        {
            var f = looks[i];
            var v = had.Where(v => v.Looks == (f.Base, f.Person) && v.Want > 0).OrderBy(v => Vector2.Distance(new(v.At.X, v.At.Z), new(f.X, f.Z))).FirstOrDefault();
            as_[i].Name = Roles.NameOf(f);
            if (v == null && f.T == 0 && f.Person && f.Role == "" && Plugin.Ot.Where(o => o.Address != 0 && ((GameObj*)o.Address)->BaseId == f.Base && o.ObjectKind == Dalamud.Game.ClientState.Objects.Enums.ObjectKind.EventNpc).OrderBy(o => Vector3.Distance(o.Position, near)).FirstOrDefault() is { } real)
            {
                people.Add((f, real.GameObjectId, as_[i]));
                as_[i].ObjectId = real.GameObjectId;
                continue;
            }
            v ??= Puppets.Make(f, f.T == 0 ? Ahead(5) : new(f.X, f.Y + f.Lift, f.Z), f.Yaw);
            if (v == null) continue;
            had.Remove(v);
            (v.Who, v.As, v.Want) = (f, as_[i], 1);
            here.Add(v);
            as_[i].ObjectId = v.Id;
        }
        foreach (var v in had) Puppets.Send(v);
        said.Clear(); halved.Clear(); Roles.Begin();
        quest = mine != null ? ours : null;
        fight = !stage ? null : new QuestFight { Foes = looks, Lines = Lines(mine, looks), Song = mine?.Song ?? 0, FleeHp = N(4), FleeAlone = N(5) == 1, LeaderOnly = N(6) == 1 };
        (began, hurt, alone, second, wild) = (false, false, turned, turned, random);
        CombatStage.Tune = fight?.Song ?? 0;
        at_ = N(2);
        now = Stage.Fighting;
    }

    /// <summary>Its lines, each said by whoever's in the list now rather than by who was in it when it was written.</summary>
    private static List<FightLine> Lines(QuestFight? f, List<QuestFoe> looks) => f == null ? [] : f.Lines.Select(l =>
    {
        var who = f.Foes.ElementAtOrDefault(l.Who);
        var same = f.Foes.Take(l.Who).Count(x => x.Base == who?.Base && x.Name == who.Name);
        var i = who == null ? -1 : looks.Select((x, n) => (x, n)).Where(x => x.x.Base == who.Base && x.x.Name == who.Name).Select(x => (int?)x.n).ElementAtOrDefault(same) ?? -1;
        return i < 0 ? null : new FightLine { At = l.At, Who = i, Hp = l.Hp, Text = l.Text };
    }).Where(l => l != null).Select(l => l!).ToList();

    /// <summary>It was only you after all, with who you were going to ask the others along for.</summary>
    public static void Alone() { if (now == Stage.Asking) now = Stage.Fighting; }

    private static IEnumerable<(int I, Fighter F)> Them() => fight == null ? [] : fight.Foes.Select((w, i) => (i, here.FirstOrDefault(v => v.Who == w)?.As ?? people.FirstOrDefault(p => p.Who == w).As)).Where(x => x.Item2 != null).Select(x => (x.i, x.Item2!));
    // by how the quest has it, and not by which side you're on: you could be one of them
    private static bool With(int i) => fight!.Foes[i].Ally && !second;
    private static (int I, Fighter F)? Leader => Them().Where(x => !With(x.I)).Select(x => ((int, Fighter)?)x).FirstOrDefault();

    private static void Speak(string when, int? who = null, float hp = 0)
    {
        if (fight == null) return;
        for (var i = 0; i < fight.Lines.Count; i++)
        {
            var l = fight.Lines[i];
            if (l.At != when || said.Contains(i) || who is { } w && l.Who != w || when == "hp" && hp * 100 > l.Hp) continue;
            said.Add(i);
            Subtitles.Say(fight.Foes.ElementAtOrDefault(l.Who) is { } w2 ? Roles.NameOf(w2) : "", Workshop.Fill(l.Text), "");
        }
    }

    private static void Follow()
    {
        if (!began && CombatStage.Now is CombatStage.Phase.Pick or CombatStage.Phase.Theirs && !began) { began = true; if (!alone) { Speak("start"); Say("start"); } }
    }

    // ---------- a player's own words ----------

    private static readonly HashSet<int> halved = [];
    /// <summary>Everyone here who's made from a player says what they wrote for this. Somebody playing theirs in person speaks for themselves.</summary>
    private static void Say(string when) { foreach (var (i, x) in Them()) if (x is { Role: not "", Player: false }) Roles.Say(fight!.Foes[i], when); }

    /// <summary>A move's beginning.</summary>
    internal static void Moved(Blow b)
    {
        if (now != Stage.Fighting || fight == null) return;
        foreach (var (i, x) in Them())
        {
            if (x.Role == "" || x.Player || With(i)) continue;
            if (b.By == x) { if (b.Move.Kind != MoveKind.Defend) Roles.Say(fight.Foes[i], "move", b.Move.Name, b.To == x ? "" : b.To.Short); if (b.Every.Any(e => e.Down && e.To != x)) Roles.Say(fight.Foes[i], "ko", "", b.Every.First(e => e.Down).To.Short); }
            else if (b.Every.FirstOrDefault(e => e.To == x) is { } h && h.Outcome is not (Outcome.Miss or Outcome.Heal or Outcome.Defend) && !h.Down && h.Amount * 100 >= x.MaxHp * 12) Roles.Say(fight.Foes[i], "hit", "", b.By.Short);
        }
    }

    /// <summary>Somebody's look has come, or gone: whoever's only standing there is brought in again.</summary>
    internal static void Refresh() { if (now == Stage.Standing) Clear(); }

    /// <summary>A move's been played out and the next hasn't begun: somebody may have something to say about it, or have had enough.</summary>
    /// <param name="past">Before you were there: only what came of it counts.</param>
    internal static void Between(Fight f, bool past = false)
    {
        if (now != Stage.Fighting || fight == null) return;
        void Speak(string when, int? who = null, float hp = 0) { if (!past) Cast.Speak(when, who, hp); }
        void Desert(Fighter x) { if (past) f.Leave(x); else CombatStage.Desert(x, true); }
        foreach (var (i, x) in Them())
        {
            if (With(i) || x.Gone) continue;
            var left = x.Hp / (float)x.MaxHp;
            if (!hurt && left < 1) { hurt = true; Speak("hurt"); }
            if (x.Up) Speak("hp", i, left); else Speak("down", i);
            if (x is { Up: true, Role: not "", Player: false } && left <= 0.5f && halved.Add(i) && !past) Roles.Say(fight.Foes[i], "half");
        }
        if (second || Leader is not { } lead || f.Over) return;
        var rest = Them().Where(x => !With(x.I) && x.F != lead.F && x.F.Up && !x.F.Gone).ToList();
        if (!lead.F.Up && fight.LeaderOnly) { foreach (var x in rest) Desert(x.F); return; }
        if (!lead.F.Up || lead.F.Gone) return;
        var many = fight.Foes.Count(x => !x.Ally) > 1;
        if (many && !alone && rest.Count == 0) { alone = true; Speak("alone"); if (fight.FleeAlone) { Speak("flees"); Desert(lead.F); return; } }
        if (fight.FleeHp > 0 && lead.F.Hp * 100 <= lead.F.MaxHp * fight.FleeHp) { Speak("flees"); Desert(lead.F); }
    }

    /// <summary>The battle's done with, one way or another.</summary>
    internal static void Ended(bool? won)
    {
        if (now != Stage.Fighting) return;
        var q = quest;
        if (won is { } w1) Say(w1 ? "lost" : "won");
        if (won == false) { Speak("lost"); Vitals.Rest(); }      // it's there to be tried again, and nobody can do that with 1 HP
        // an ally who was only waiting for this
        if (won == true && !second && fight != null && Them().Any(x => With(x.I) && x.F.Up && fight.Foes[x.I].Betrays))
        {
            foreach (var v in here.ToArray()) if (v.As is { Up: false }) Send(v); else if (!v.Who.Betrays) v.Want = 0;
            now = Stage.Turning;
            turnAt = DateTime.UtcNow.AddSeconds(2.2);
            Speak("turns");
            return;
        }
        // whoever was beaten is gone already; the rest fade
        foreach (var v in here.ToArray()) { if (v.As is { Up: false }) { Send(v); continue; } v.Want = 0; v.As = null; }
        people.Clear(); said.Clear();
        (now, quest, fight, began, hurt, alone, wild) = (Stage.None, null, null, false, false, false, false);
        if (q == null) { if (at_ <= -10) Encounters.Over(-at_ - 10, won); return; }
        armed = won == true;
        Following.Fought(q, won);
    }
}

// ---------- who there is to pick from ----------

/// <summary>Every enemy that can be picked by name, in the player's own language, and whoever's standing about.</summary>
public static unsafe class Bestiary
{
    /// <summary>Where somebody's met: a duty and the kind of duty it is, or a zone when Duty is empty.</summary>
    public readonly record struct Place(string Duty, string Name);
    public sealed record Entry(string Name, uint NameId, uint Base, bool Person, string Group, int Look = 0, Place[]? At = null, bool Boss = false)
    {
        public Place[] Places => At ?? [];
    }
    private static volatile List<Entry>? foes, folk;
    private static bool reading, counting;

    /// <summary>Every enemy, with where it's met and the family it takes after. Read off to one side like the people: null until then.</summary>
    public static List<Entry>? Foes()
    {
        if (foes != null || counting) return foes;
        counting = true;
        Task.Run(() =>
        {
            try
            {
                var names = Plugin.Dm.GetExcelSheet<Lumina.Excel.Sheets.BNpcName>();
                var english = Plugin.Dm.GetExcelSheet<Lumina.Excel.Sheets.BNpcName>(Dalamud.Game.ClientLanguage.English);
                var bases = Plugin.Dm.GetExcelSheet<Lumina.Excel.Sheets.BNpcBase>();
                var lands = Plugin.Dm.GetExcelSheet<Lumina.Excel.Sheets.TerritoryType>();
                var places = new Dictionary<uint, Place?>();
                Place? Where(uint t)
                {
                    if (places.TryGetValue(t, out var had)) return had;
                    Place? p = null;
                    if (lands.TryGetRow(t, out var land))
                    {
                        var duty = land.ContentFinderCondition is { RowId: > 0, ValueNullable: { } d } && Cap(d.Name.ExtractText()) is { Length: > 0 } dn ? new Place(d.ContentType.ValueNullable?.Name.ExtractText() is { Length: > 0 } k ? k : "Other duties", dn) : default(Place?);
                        p = duty ?? (Cap(land.PlaceName.ValueNullable?.Name.ExtractText() ?? "") is { Length: > 0 } zone ? new Place("", zone) : null);
                    }
                    return places[t] = p;
                }
                var list = new List<Entry>();
                var looks = new Dictionary<string, int>();
                foreach (var l in File.ReadLines(Path.Combine(Plugin.Pi.AssemblyLocation.DirectoryName!, "Data", "enemies.txt")))
                {
                    if (l.StartsWith('#')) continue;
                    var c = l.Split(' ');
                    if (c.Length < 2 || !uint.TryParse(c[0], out var n) || !uint.TryParse(c[1], out var id) || !bases.TryGetRow(id, out var b)) continue;
                    if (!names.TryGetRow(n, out var row) || Up(row.Singular.ExtractText()) is not { Length: > 0 } name) continue;
                    var at = c.Skip(2).Select(t => uint.TryParse(t, out var tn) ? Where(tn) : null).Where(p => p != null).Select(p => p!.Value).Distinct().ToArray();
                    var look = looks[name] = looks.GetValueOrDefault(name) + 1;
                    list.Add(new(name, n, id, false, Kin.Called(Kin.Of(english.TryGetRow(n, out var e) ? e.Singular.ExtractText() : name, false)), look, at, b.Rank is 2 or 6));
                }
                foes = Sorted(list);
            }
            catch (Exception e) { Plugin.Log.Warning(e, "Commsphere: the list of enemies"); foes = []; }
        });
        return null;
    }

    private static string Cap(string s) => s.Trim() is { Length: > 0 } t ? char.ToUpper(t[0]) + t[1..] : "";

    private static List<Entry> Sorted(IEnumerable<Entry> l) => l.OrderBy(e => e.Name, StringComparer.CurrentCultureIgnoreCase).ToList();

    /// <summary>Everybody else in the game with a name, by race. There are tens of thousands of rows, so they're read off to one side: null until then.</summary>
    public static List<Entry>? Folk()
    {
        if (folk != null || reading) return folk;
        reading = true;
        Task.Run(() =>
        {
            try
            {
                var names = Plugin.Dm.GetExcelSheet<Lumina.Excel.Sheets.ENpcResident>();
                var looks = Plugin.Dm.GetExcelSheet<Lumina.Excel.Sheets.ENpcBase>();
                var seen = new Dictionary<string, HashSet<int>>();
                var list = new List<Entry>();
                foreach (var r in names)
                {
                    var name = Up(r.Singular.ExtractText());
                    if (name == "" || !looks.TryGetRow(r.RowId, out var b) || b.ModelChara.RowId == 0 && b.Race.RowId == 0) continue;
                    // the same person is in there once for every scene they're in: only the times they look different count
                    var look = HashCode.Combine(b.ModelChara.RowId, b.Race.RowId, b.Gender, b.Face, b.HairStyle, HashCode.Combine(b.ModelBody, b.ModelHead, b.ModelLegs, b.NpcEquip.RowId));
                    if (!seen.TryGetValue(name, out var had)) seen[name] = had = [];
                    if (had.Count >= 12 || !had.Add(look)) continue;
                    var race = b.ModelChara.RowId != 0 || b.Race.RowId == 0 ? "" : b.Race.ValueNullable?.Masculine.ExtractText() ?? "";
                    list.Add(new(name, 0, r.RowId, true, race == "" ? "Beastfolk and others" : race, had.Count));
                }
                folk = Sorted(list);
            }
            catch (Exception e) { Plugin.Log.Warning(e, "Commsphere: the list of people"); folk = []; }
        });
        return null;
    }

    private static string Up(string s) => System.Globalization.CultureInfo.CurrentCulture.TextInfo.ToTitleCase(s.Trim()).Replace("'S ", "'s ").Replace(" Of ", " of ").Replace(" The ", " the ");

    /// <summary>Anything around you that isn't a player, the nearest first.</summary>
    public static List<Entry> Near()
    {
        if (Plugin.Ot.LocalPlayer is not { } me) return [];
        return Plugin.Ot.Where(o => o is ICharacter && o.Address != 0 && o.IsTargetable).OrderBy(o => Vector3.Distance(o.Position, me.Position)).Select(Of).Where(e => e != null).Select(e => e!).DistinctBy(e => (e.Name, e.Base)).Take(60).ToList();
    }

    public static Entry? Of(IGameObject? o)
    {
        if (o is not ICharacter c || o.Address == 0 || o.Name.TextValue.Trim() == "") return null;
        var id = ((GameObj*)o.Address)->BaseId;
        return id == 0 ? null : o.ObjectKind switch
        {
            Dalamud.Game.ClientState.Objects.Enums.ObjectKind.BattleNpc when o.SubKind is 5 or 9 => new(Up(o.Name.TextValue), c.NameId, id, false, "Enemies"),
            Dalamud.Game.ClientState.Objects.Enums.ObjectKind.EventNpc => new(o.Name.TextValue, 0, id, true, "People"),
            _ => null,
        };
    }
}
