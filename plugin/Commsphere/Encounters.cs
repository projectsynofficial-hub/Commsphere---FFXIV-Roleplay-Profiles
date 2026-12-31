using System.Numerics;
using System.Text.Json;
using Dalamud.Game.ClientState.Conditions;
using FFXIVClientStructs.FFXIV.Client.Game;

namespace Commsphere;

/// <summary>Enemies met together on the way.</summary>
public class QuestGroup
{
    public List<QuestFoe> Foes { get; set; } = [];
    public bool Local { get; set; }              // whatever lives in the zone they're in, picked as it starts
    public string Called { get; set; } = "";     // only the ones with this in their name
    public int Many { get; set; } = 3;
    public int Level { get; set; } = 1;
    public bool Again { get; set; }              // turns up as often as the step says, rather than once
    public uint T { get; set; }                  // only inside this circle; 0 = anywhere along the way
    public float X { get; set; }
    public float Z { get; set; }
    public int Radius { get; set; } = 60;
    public string Text { get; set; } = "";
    public QuestDrops Drops { get; set; } = new();
}

public class QuestDrop
{
    public string Item { get; set; } = "";       // a Workshop item's id, or a medicine by its English name
    public string ItemName { get; set; } = "";
    public int N { get; set; } = 1;
    public int Chance { get; set; } = 100;       // in hundredths; on the wheel, how much of it is theirs
    [System.Text.Json.Serialization.JsonIgnore] public bool Made => Item.StartsWith("IT-");
}

/// <summary>What a battle leaves behind.</summary>
public class QuestDrops
{
    public string Mode { get; set; } = "";       // "" the usual, none, mine
    public List<QuestDrop> Items { get; set; } = [];
    public List<QuestDrop> Wheel { get; set; } = [];
    public int Spins { get; set; } = 1;

    /// <summary>A roll of it. Which ones land is up to the dice handed in: a number under n.</summary>
    public static List<QuestDrop> Roll(QuestDrops d, Func<int, int> under)
    {
        var got = d.Items.Where(i => under(100) < i.Chance).ToList();
        var all = d.Wheel.Sum(i => i.Chance);
        for (var k = 0; all > 0 && k < d.Spins; k++) { var n = under(all); got.Add(d.Wheel.First(i => (n -= i.Chance) < 0)); }
        return got;
    }
}

public class QuestGot { public List<QuestGotOne> Got { get; set; } = []; }
public class QuestGotOne { public string Item { get; set; } = ""; public string Name { get; set; } = ""; public int N { get; set; } }

public sealed partial class Api
{
    public Task<QuestGot> QuestDrop(string id, long characterId, string slot) => Send<QuestGot>(HttpMethod.Post, $"/quests/{id}/drop", new { characterId, slot });
}

/// <summary>
/// The enemies a quest's maker has on the way. Each group is met together. The ones met once are spread along what's left of the
/// way, and the step isn't over until they've been beaten; ones with a circle are met inside it; the rest come and go.
/// </summary>
public static class Encounters
{
    private static string at = "";
    private static float walked, due = -1, inside, insideDue, from = -1;
    private static int left = -1, ring = -1;
    private static DateTime tries, giveUp, near, calm;
    private static bool asked;
    private static (List<QuestFoe> Foes, int I, string Text)? next;
    public static string Why { get; private set; } = "";
    /// <summary>One's about to start, and you're being brought to a stop for it.</summary>
    public static bool Coming => next != null;

    // quests from before there were groups had a loose list: everyone on it's met, two or three at a time
    private static (List<QuestFoe> Of, int Count, List<QuestGroup> Is) old = ([], 0, []);
    public static List<QuestGroup> Of(QuestStep s)
    {
        if (s.Groups.Count > 0 || s.WalkFoes.Count == 0) return s.Groups;
        if (!ReferenceEquals(old.Of, s.WalkFoes) || old.Count != s.WalkFoes.Count) old = (s.WalkFoes, s.WalkFoes.Count, Split(s.WalkFoes));
        return old.Is;
    }
    public static List<QuestGroup> Split(List<QuestFoe> l)
    {
        var parts = (l.Count + 2) / 3;
        var out_ = new List<QuestGroup>();
        for (int i = 0, k = 0; i < parts; i++) { var n = (l.Count - k + parts - i - 1) / (parts - i); out_.Add(new QuestGroup { Foes = l.Skip(k).Take(n).Select(f => f.Clone()).ToList() }); k += n; }
        return out_;
    }

    private static List<int> Met(QuestProgress p) { if (p.MetAt != p.Step) (p.MetAt, p.Met, p.Found) = (p.Step, [], []); return p.Met; }
    public static List<int> Found(QuestProgress p) { Met(p); return p.Found; }

    private static List<int> Still(QuestProgress p, QuestStep s) => Of(s).Select((g, i) => (g, i)).Where(x => !x.g.Again && x.g.T == 0 && (x.g.Local || x.g.Foes.Count > 0) && !Met(p).Contains(x.i)).Select(x => x.i).ToList();

    /// <summary>How many have to be beaten before this step can end.</summary>
    public static int Left(QuestProgress p, QuestStep s) => Plugin.Config.Combat.On && s.Walk == "mine" ? Still(p, s).Count : 0;
    /// <summary>The place itself waits until everyone on the way's been met.</summary>
    public static bool Holds(QuestProgress p) => Following.Is(p) && Following.Step is { } s && Left(p, s) > 0;

    public static void Reset() { (at, walked, due, inside, from, left, ring, next, Why) = ("", 0, -1, 0, -1, -1, -1, null, ""); (calm, asked) = (default, false); }

    /// <summary>You've clicked on something they're guarding: that brings them.</summary>
    public static void Rouse() => asked = true;

    /// <summary>One's over. Beaten, it's done with; otherwise it's met again a little further on.</summary>
    internal static void Over(int i, bool? won)
    {
        (walked, due, inside, from, left) = (0, -1, 0, -1, -1);
        asked = false;
        // beaten or run from, they give you a moment: time to heal, or to walk away
        if (won != true) { calm = DateTime.UtcNow.AddSeconds(20); if (Following.Now != null) Plugin.Chat.Print(won == false ? "[Commsphere] They've let you go, and you've got your breath back. They're still about." : "[Commsphere] You got away. They're still about."); }
        if (won != true || Following.Now is not { } p || Following.Step is not { } s || Of(s).ElementAtOrDefault(i) is not { } g) return;
        if (!g.Again && !Met(p).Contains(i)) Met(p).Add(i);
        if (!p.Test) Plugin.Config.Save();
    }

    private static readonly ConditionFlag[] Busy =
    [
        ConditionFlag.InCombat, ConditionFlag.BoundByDuty, ConditionFlag.BoundByDuty56, ConditionFlag.BoundByDuty95, ConditionFlag.BetweenAreas, ConditionFlag.BetweenAreas51, ConditionFlag.Occupied, ConditionFlag.OccupiedInEvent,
        ConditionFlag.OccupiedInQuestEvent, ConditionFlag.OccupiedInCutSceneEvent, ConditionFlag.WatchingCutscene, ConditionFlag.WatchingCutscene78, ConditionFlag.OccupiedSummoningBell, ConditionFlag.Crafting, ConditionFlag.Gathering,
        ConditionFlag.Fishing, ConditionFlag.TradeOpen, ConditionFlag.Casting, ConditionFlag.Performing, ConditionFlag.CarryingObject, ConditionFlag.RidingPillion, ConditionFlag.Unconscious, ConditionFlag.Transformed, ConditionFlag.RolePlaying,
        ConditionFlag.Swimming, ConditionFlag.Diving,
    ];
    private static unsafe void Off() => ActionManager.Instance()->UseAction(ActionType.GeneralAction, 23);
    /// <summary>An ambush has caught somebody riding: off they get. True until they have.</summary>
    public static bool Halt()
    {
        if (!Riding) return false;
        if (DateTime.UtcNow > tries) { tries = DateTime.UtcNow.AddSeconds(0.7); Off(); }
        return true;
    }
    private static bool Riding => Plugin.Cond[ConditionFlag.Mounted] || Plugin.Cond[ConditionFlag.Mounting] || Plugin.Cond[ConditionFlag.InFlight];

    /// <summary>Every frame while a step with its maker's own enemies is being followed.</summary>
    public static void Tick(Vector3 me, float step)
    {
        Why = "";
        if (Following.Now is not { } p || Following.Step is not { } s || s.Walk != "mine") { if (at != "") Reset(); return; }
        var key = $"{p.ItemId}:{p.Step}:{Plugin.Cs.TerritoryType}";
        if (key != at) { Reset(); at = key; }
        if (CombatStage.Fight != null || CombatStage.Busy || Duel.Now != Duel.Stage.None || Cast.Engaged || !Crew.Starts || Plugin.Talk.IsOpen || Busy.Any(b => Plugin.Cond[b])) return;

        if (next is { } n)
        {
            if (Riding)
            {
                // the game's own way of getting off; from the air it takes you down first
                if (DateTime.UtcNow > giveUp) { next = null; walked = 0; from = -1; left = -1; return; }
                if (DateTime.UtcNow > tries) { tries = DateTime.UtcNow.AddSeconds(0.7); Off(); }
                return;
            }
            if (!Cast.Free) { Why = CombatStage.CantStart(); if (DateTime.UtcNow > giveUp.AddSeconds(20)) next = null; return; }
            next = null;
            if (n.Text.Trim() != "") Subtitles.Say("", Workshop.Fill(n.Text), p.Quest!.Name);
            Cast.Ambush(n.Foes, true, group: n.I);
            return;
        }

        if (s.OnFoot && Riding) { if (Left(p, s) is > 0 and var w && Close(s, me)) Why = "Get off your mount. There are enemies about."; return; }
        if (step is > 0 and < 6) walked += step;
        var groups = Of(s);
        if (asked && Still(p, s) is { Count: > 0 } them) { asked = false; calm = default; Bring(p, s, them[0]); return; }
        asked = false;
        // after one you didn't win, nobody comes until it's been a moment and you're on the move again
        if (calm != default) { if (DateTime.UtcNow < calm) { walked = 0; return; } if (walked < 15) return; calm = default; walked = 0; from = -1; left = -1; near = default; }

        // inside a circle
        var i = groups.FindIndex(g => g.T == Plugin.Cs.TerritoryType && Vector2.Distance(new(g.X, g.Z), new(me.X, me.Z)) <= g.Radius && (g.Again || !Met(p).Contains(groups.IndexOf(g))));
        if (i != ring) (ring, inside, insideDue) = (i, 0, groups.ElementAtOrDefault(i) is { } r ? Math.Min(r.Radius, 40) * (0.3f + Random.Shared.NextSingle() * 0.7f) : 0);
        if (i >= 0)
        {
            if (step is > 0 and < 6) inside += step;
            if (inside >= insideDue) { Bring(p, s, i); return; }
        }

        // the ones that have to be met, spread over what's left of the way
        var still = Still(p, s);
        if (still.Count > 0)
        {
            if (Remaining(s, me) is { } rest)
            {
                if (left != still.Count || from < 0) (left, from, walked) = (still.Count, rest, 0);
                var gap = from / (still.Count + 1);
                // near the end there's no more putting it off
                if (rest <= from - gap && walked > Math.Min(12, gap) || rest < 25 && walked > 6) { Bring(p, s, still[0]); return; }
                if (Close(s, me)) { if (near == default) near = DateTime.UtcNow; if ((DateTime.UtcNow - near).TotalSeconds > 2.5) { near = default; Bring(p, s, still[0]); return; } } else near = default;
            }
            else if (s.Goal is not { Territory: > 0 })
            {
                if (due < 0) (due, walked) = (40 + Random.Shared.NextSingle() * 60, 0);
                if (walked >= due) { Bring(p, s, still[0]); return; }
            }
        }

        // and the ones that come and go
        var often = groups.Select((g, k) => (g, k)).Where(x => x.g.Again && x.g.T == 0 && (x.g.Local || x.g.Foes.Count > 0)).Select(x => x.k).ToList();
        if (often.Count == 0 || still.Count > 0 && s.Goal is not { Territory: > 0 } || Safe()) return;
        if (due < 0) (due, walked) = (Wander.Due(s.WalkOften, Random.Shared.NextDouble()), 0);
        if (walked >= due) Bring(p, s, often[Random.Shared.Next(often.Count)]);
    }

    private static unsafe bool Safe() { var t = FFXIVClientStructs.FFXIV.Client.Game.UI.TerritoryInfo.Instance(); return t != null && t->InSanctuary; }

    private static bool Close(QuestStep s, Vector3 me) => s.Goal is { Territory: > 0 } g && g.Territory == Plugin.Cs.TerritoryType && Vector2.Distance(new(g.X, g.Z), new(me.X, me.Z)) <= Math.Max(8, g.Radius);

    /// <summary>Yalms still to go: along the trail if there is one here, else straight there. Null in another zone, or in town.</summary>
    private static float? Remaining(QuestStep s, Vector3 me)
    {
        if (s.Goal is not { Territory: > 0 } g || g.Territory != Plugin.Cs.TerritoryType || Safe() && !Close(s, me)) return null;
        var here = Vector2.Distance(new(g.X, g.Z), new(me.X, me.Z));
        if (Trails.Along(s.Trail, g.Territory, me.X, me.Z) is not { } k) return here;
        float all = 0;
        for (var i = 0; i + 1 < s.Trail.Count; i++) if (s.Trail[i].T == g.Territory && s.Trail[i + 1].T == g.Territory) all += Vector2.Distance(new(s.Trail[i].X, s.Trail[i].Z), new(s.Trail[i + 1].X, s.Trail[i + 1].Z));
        return Math.Max(here, all * (1 - k));
    }

    private static int battles;
    private static void Bring(QuestProgress p, QuestStep s, int i)
    {
        var g = Of(s)[i];
        (walked, inside, due, insideDue) = (0, 0, -1, Wander.Between[Math.Clamp(s.WalkOften, 0, 2)] * 0.6f);
        var foes = Who(g);
        if (foes == null) return;                                   // still reading the list of enemies
        if (foes.Count == 0) { Plugin.Log.Information($"Commsphere quest: nobody lives here for group {i + 1}"); if (!g.Again) Over(i, true); return; }
        var here = RpMap.Where();
        var more = Trails.Harder(s.Pace, here is { } h ? Trails.Along(s.Trail, h.Territory, h.Pos.X, h.Pos.Z) ?? 0 : 0, battles++);
        foreach (var f in foes) f.Level = Math.Min(3, f.Level + more);
        next = (foes, i, g.Text);
        (tries, giveUp) = (default, DateTime.UtcNow.AddSeconds(15));
        if (Riding) Sfx.Request(Sfx.Kind.Confirm);
        Plugin.Log.Information($"Commsphere quest: group {i + 1} of step {p.Step + 1}: {string.Join(", ", foes.Select(f => f.Name))}{(Riding ? ", stopping your mount first" : "")}");
    }

    /// <summary>Who's in it. For the ones that live here, one's picked and the others are its own kind if there are any.</summary>
    public static List<QuestFoe>? Who(QuestGroup g)
    {
        if (!g.Local) return g.Foes.Select(f => f.Clone()).ToList();
        if (Bestiary.Foes() is not { } all) return null;
        var zone = RpMap.ZoneName(Plugin.Cs.TerritoryType);
        return Locals(all, zone, g.Called, g.Many, Random.Shared.Next).Select(e => new QuestFoe { Name = e.Name, Base = e.Base, NameId = e.NameId, Level = g.Level }).ToList();
    }

    public static List<Bestiary.Entry> Locals(List<Bestiary.Entry> all, string zone, string called, int many, Func<int, int> under)
    {
        var here = all.Where(e => !e.Boss && e.Places.Any(p => p.Duty == "" && p.Name.Equals(zone, StringComparison.CurrentCultureIgnoreCase)) && e.Name.Contains(called, StringComparison.CurrentCultureIgnoreCase)).ToList();
        if (here.Count == 0) return [];
        var first = here[under(here.Count)];
        // "Amalj'aa Archer" goes with an Amalj'aa Lancer, and otherwise a rat goes with rats
        var head = first.Name.Split(' ')[0];
        var with = here.Where(e => head.Length > 3 && e.Name.StartsWith(head + " ")).ToList();
        if (with.Count < 2) with = here.Where(e => e.Name == first.Name).ToList();
        return Enumerable.Range(0, many).Select(k => k == 0 ? first : with[under(with.Count)]).ToList();
    }

    // ---------- what they leave ----------

    /// <summary>What this battle leaves, if its maker says, and which one it is.</summary>
    internal static (QuestDrops? Drops, string Slot) Of(QuestStep? s, int step, int at)
    {
        if (s == null) return (null, "");
        if (at <= -10) return (Of(s).ElementAtOrDefault(-at - 10)?.Drops, $"{step}:g{-at - 10}");
        return at == -1 ? (s.Fight?.Drops, $"{step}:f") : at >= 0 ? (s.Spots.ElementAtOrDefault(at)?.Drops, $"{step}:s{at}") : (null, "");
    }

    /// <summary>
    /// Yours, once it's won. Medicines are rolled here; as soon as there's something from a Workshop among them the server rolls the
    /// lot, since only it can put those in your bag.
    /// </summary>
    internal static List<(string Name, int Count)> Take(QuestProgress p, QuestDrops d, string slot)
    {
        if (d.Mode == "none") return [];
        if (p.Test || !d.Items.Concat(d.Wheel).Any(i => i.Made))
        {
            var got = QuestDrops.Roll(d, Random.Shared.Next).Select(i => (i.Item, Name: i.Made ? i.ItemName : BattleItems.NameOf(i.Item), i.N)).ToList();
            if (p.Test) { Plugin.Chat.Print("[Commsphere] They'd leave " + (got.Count == 0 ? "nothing" : Say(got.Select(g => (g.Name, g.N)))) + ". Nothing's handed out in a test."); return Together(got.Select(g => (g.Name, g.N))); }
            return Keep(got.Select(g => (g.Item, g.Name, g.N)).ToList());
        }
        var (id, who) = (p.ItemId, p.CharacterId);
        Task.Run(async () =>
        {
            List<(string, string, int)> got;
            try { got = (await Plugin.Api.QuestDrop(id, who, slot)).Got.Select(g => (g.Item, g.Name, g.N)).ToList(); }
            catch (Exception e)
            {
                Plugin.Log.Information("Commsphere quest: what they left: " + e.Message);
                got = QuestDrops.Roll(d, Random.Shared.Next).Where(i => !i.Made).Select(i => (i.Item, i.Item, i.N)).ToList();
            }
            await Plugin.Framework.RunOnFrameworkThread(() => { CombatStage.Spoils = Keep(got.Select(g => (g.Item1, g.Item1.StartsWith("IT-") ? g.Item2 : BattleItems.NameOf(g.Item1), g.Item3)).ToList()); if (got.Any(g => g.Item1.StartsWith("IT-"))) Workshop.Load(); });
        });
        return [];
    }

    private static List<(string Name, int Count)> Together(IEnumerable<(string Name, int N)> l) => l.GroupBy(x => x.Name).Select(g => (g.Key, g.Sum(x => x.N))).ToList();
    private static string Say(IEnumerable<(string Name, int N)> l) => string.Join(", ", Together(l).Select(x => x.Count > 1 ? $"{x.Count} {x.Name}" : x.Name));

    private static List<(string Name, int Count)> Keep(List<(string Item, string Name, int N)> got)
    {
        if (got.Count == 0) return [];
        var v = Vitals.Mine;
        foreach (var g in got.Where(g => !g.Item.StartsWith("IT-"))) v.Found[g.Item] = Math.Min(Loot.Most, v.Found.GetValueOrDefault(g.Item) + g.N);
        Plugin.Config.Save();
        Plugin.Chat.Print("[Commsphere] You found " + Say(got.Select(g => (g.Name, g.N))) + ".");
        return Together(got.Select(g => (g.Name, g.N)));
    }
}
