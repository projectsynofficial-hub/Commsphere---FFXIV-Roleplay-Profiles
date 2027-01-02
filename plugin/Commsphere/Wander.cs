using System.Numerics;
using Dalamud.Game.ClientState.Conditions;
using Dalamud.Game.ClientState.Objects.Enums;
using Dalamud.Game.ClientState.Objects.Types;
using FFXIVClientStructs.FFXIV.Client.Game.Object;
using GameObj = FFXIVClientStructs.FFXIV.Client.Game.Object.GameObject;

namespace Commsphere;

/// <summary>Whether something out in the world is an enemy, and which of them you can't see.</summary>
public static unsafe class Unseen
{
    private const uint Dummy = 541, OldDummy = 13078;   // striking dummies
    private static readonly Dictionary<ulong, bool> foes = [];
    private static readonly HashSet<ulong> hidden = [];
    private static uint zone;
    private static DateTime next;

    /// <summary>Something you could attack. It's asked of the game once each, while it can still be seen.</summary>
    public static bool Foe(IGameObject o)
    {
        if (o is not ICharacter { NameId: not (Dummy or OldDummy or 0) } || o.ObjectKind != Dalamud.Game.ClientState.Objects.Enums.ObjectKind.BattleNpc || o.SubKind != 5 || o.Address == 0 || o.IsDead) return false;
        if (hidden.Contains(o.GameObjectId)) return true;
        if (foes.TryGetValue(o.GameObjectId, out var f)) return f;
        if (!o.IsTargetable) return false;         // still arriving
        return foes[o.GameObjectId] = FFXIVClientStructs.FFXIV.Client.Game.ActionManager.CanUseActionOnTarget(142, (GameObj*)o.Address);
    }

    public static bool InFate(IGameObject o) => ((GameObj*)o.Address)->FateId != 0;

    /// <summary>In a duty, a cutscene or between places, everything's shown.</summary>
    private static bool Hiding => (Plugin.Config.Combat.HideFoes || Plugin.Config.OnlySphere) && Plugin.Ot.LocalPlayer != null && !Plugin.Cond[ConditionFlag.BoundByDuty] && !Plugin.Cond[ConditionFlag.BoundByDuty56] && !Plugin.Cond[ConditionFlag.BoundByDuty95]
        && !Plugin.Cond[ConditionFlag.OccupiedInCutSceneEvent] && !Plugin.Cond[ConditionFlag.WatchingCutscene] && !Plugin.Cond[ConditionFlag.BetweenAreas];

    /// <summary>One that's fighting shows itself, and so do FATE enemies and whoever's in a battle here.</summary>
    private static bool Shown(IGameObject o) => InFate(o) || o is ICharacter c && c.StatusFlags.HasFlag(StatusFlags.InCombat) || CombatStage.Fight?.All.Any(f => f.ObjectId == o.GameObjectId) == true;

    public static void Tick()
    {
        if (DateTime.UtcNow < next) return;
        next = DateTime.UtcNow.AddMilliseconds(50);
        if (zone != Plugin.Cs.TerritoryType) { zone = Plugin.Cs.TerritoryType; foes.Clear(); hidden.Clear(); who.Clear(); }
        if (!Hiding) { if (hidden.Count > 0) ShowAll(); return; }
        Strangers();
        foreach (var o in Plugin.Ot)
        {
            if (Theirs(o)) { Hide(o); continue; }
            if (!Plugin.Config.Combat.HideFoes || !Foe(o)) { if (hidden.Remove(o.GameObjectId)) See(o); continue; }
            if (Shown(o)) { if (hidden.Remove(o.GameObjectId)) See(o); continue; }
            Hide(o);
        }
    }

    private static void Hide(IGameObject o)
    {
        if (o.Address == 0) return;
        hidden.Add(o.GameObjectId);
        ((GameObj*)o.Address)->RenderFlags |= VisibilityFlags.Model | VisibilityFlags.Nameplate;
    }

    // ---------- players who aren't on Commsphere ----------

    private static readonly Dictionary<ulong, (bool Not, DateTime Until)> who = [];
    private static readonly HashSet<uint> strangers = [];      // whoever's hidden, by the id their pets have as their owner
    private static readonly HashSet<nint> along = [];          // their mounts, minions and accessories
    private static HashSet<string> with = [];
    private static DateTime asked;

    /// <summary>Everybody else near you the server's said isn't on Commsphere. Until it's answered they're shown, and so is anyone you're with.</summary>
    private static void Strangers()
    {
        strangers.Clear(); along.Clear();
        if (!Plugin.Config.OnlySphere) { who.Clear(); return; }
        var now = DateTime.UtcNow;
        if (now > asked) { asked = now.AddSeconds(1); with = UI.MainWindow.Together().Select(m => Configuration.Key(m.Name, m.World)).ToHashSet(); }
        var me = Plugin.Ot.LocalPlayer?.GameObjectId ?? 0;
        foreach (var o in Plugin.Ot)
        {
            if (o is not Dalamud.Game.ClientState.Objects.SubKinds.IPlayerCharacter p || p.ObjectIndex >= 200 || p.GameObjectId == me || p.Address == 0) continue;
            if (!who.TryGetValue(p.GameObjectId, out var w) || now > w.Until)
            {
                var (name, world) = (p.Name.TextValue, p.HomeWorld.ValueNullable?.Name.ExtractText() ?? "");
                w = (!with.Contains(Configuration.Key(name, world)) && Plugin.Cache.GetGentle(name, world) is { Found: false }, now.AddSeconds(1));
                who[p.GameObjectId] = w;
            }
            if (!w.Not || CombatStage.Fight?.All.Any(f => f.ObjectId == p.GameObjectId) == true) continue;
            strangers.Add(p.EntityId);
            var c = (FFXIVClientStructs.FFXIV.Client.Game.Character.Character*)p.Address;
            along.Add((nint)c->Mount.MountObject);
            along.Add((nint)c->CompanionData.CompanionObject);
            along.Add((nint)c->OrnamentData.OrnamentObject);
        }
        along.Remove(0);
    }

    private static bool Theirs(IGameObject o) => strangers.Count > 0 && o.Address != 0 && (along.Contains(o.Address)
        || o is Dalamud.Game.ClientState.Objects.SubKinds.IPlayerCharacter && o.ObjectIndex < 200 && strangers.Contains(o.EntityId)
        || o.ObjectKind == Dalamud.Game.ClientState.Objects.Enums.ObjectKind.BattleNpc && strangers.Contains(o.OwnerId));

    private static void See(IGameObject o) { if (o.Address != 0) ((GameObj*)o.Address)->RenderFlags &= ~(VisibilityFlags.Model | VisibilityFlags.Nameplate); }

    public static void ShowAll()
    {
        foreach (var o in Plugin.Ot) if (hidden.Contains(o.GameObjectId)) See(o);
        hidden.Clear();
    }
}

/// <summary>
/// Random battles, as in FFX: walk far enough where enemies live and some of them find you. On foot only, never in town, in a
/// duty or while you're busy, and none while you're down to your last HP.
/// </summary>
public static unsafe class Wander
{
    private static CombatConfig Cfg => Plugin.Config.Combat;
    public static readonly string[] Often = ["Rarely", "Normal", "Often"];
    /// <summary>Yalms on foot between them, on average: about a minute's run, half that, and a quarter of a minute.</summary>
    public static readonly float[] Between = [360, 200, 100];

    private static Vector3 last;
    private static float walked, due = -1;
    private static uint zone;
    private static bool was, forced;

    /// <summary>For testing: one straight away, if there's anything about.</summary>
    public static void Now() => forced = true;

    /// <summary>How far until the next one. Never straight away, and never the same twice.</summary>
    public static float Due(int often, double roll) => Between[Math.Clamp(often, 0, 2)] * (0.5f + (float)roll);

    private static readonly ConditionFlag[] Busy =
    [
        ConditionFlag.InCombat, ConditionFlag.Mounted, ConditionFlag.Mounting, ConditionFlag.InFlight, ConditionFlag.Swimming, ConditionFlag.Diving, ConditionFlag.Jumping, ConditionFlag.BoundByDuty,
        ConditionFlag.BoundByDuty56, ConditionFlag.BoundByDuty95, ConditionFlag.BetweenAreas, ConditionFlag.BetweenAreas51, ConditionFlag.Occupied, ConditionFlag.OccupiedInEvent, ConditionFlag.OccupiedInQuestEvent, ConditionFlag.OccupiedInCutSceneEvent,
        ConditionFlag.WatchingCutscene, ConditionFlag.WatchingCutscene78, ConditionFlag.OccupiedSummoningBell, ConditionFlag.Crafting, ConditionFlag.Gathering, ConditionFlag.Fishing, ConditionFlag.TradeOpen, ConditionFlag.Casting,
        ConditionFlag.Performing, ConditionFlag.CarryingObject, ConditionFlag.RidingPillion, ConditionFlag.Unconscious, ConditionFlag.Transformed, ConditionFlag.RolePlaying,
    ];

    private static bool Safe()
    {
        var t = FFXIVClientStructs.FFXIV.Client.Game.UI.TerritoryInfo.Instance();
        return t != null && t->InSanctuary;
    }

    /// <summary>In a party it's whoever leads it that battles find, and everyone's in them.</summary>
    private static (int Size, bool Leader) Party()
    {
        if (FFXIVClientStructs.FFXIV.Client.UI.Info.InfoProxyCrossRealm.IsCrossRealmParty())
            return (FFXIVClientStructs.FFXIV.Client.UI.Info.InfoProxyCrossRealm.GetPartyMemberCount(), FFXIVClientStructs.FFXIV.Client.UI.Info.InfoProxyCrossRealm.IsLocalPlayerPartyLeader());
        var p = Plugin.Party;
        return p.Length < 2 ? (1, true) : (p.Length, p[(int)p.PartyLeaderIndex]?.EntityId == Plugin.Ot.LocalPlayer?.EntityId);
    }

    /// <summary>Whoever leads the party you're in, when that isn't you.</summary>
    internal static UI.MainWindow.Member? Leader()
    {
        var with = UI.MainWindow.Together();
        if (with.Count < 2) return null;
        if (FFXIVClientStructs.FFXIV.Client.UI.Info.InfoProxyCrossRealm.IsCrossRealmParty())
        {
            var n = FFXIVClientStructs.FFXIV.Client.UI.Info.InfoProxyCrossRealm.GetPartyMemberCount();
            for (uint i = 0; i < n; i++)
            {
                var m = FFXIVClientStructs.FFXIV.Client.UI.Info.InfoProxyCrossRealm.GetGroupMember(i);
                if (m != null && m->IsPartyLeader) return with.Skip(1).FirstOrDefault(x => x.Name == m->NameString);
            }
            return null;
        }
        var p = Plugin.Party;
        if (p.Length < 2 || p[(int)p.PartyLeaderIndex] is not { } l) return null;
        return with.Skip(1).FirstOrDefault(x => x.Name == l.Name.TextValue && x.World == l.World.Value.Name.ExtractText());
    }

    /// <summary>You're the one leading a party.</summary>
    public static bool Leads => Party() is { Size: > 1, Leader: true };

    public static void Tick()
    {
        // the quest being followed can leave them out, or bring its own
        var walk = Following.Walk;
        var own = walk == "mine" && !forced;
        if (own && Cfg.On && Plugin.Ot.LocalPlayer is { } us)
        {
            // the maker's own, whatever the player's set for themselves
            var at = us.Position;
            var by = Vector2.Distance(new(at.X, at.Z), new(last.X, last.Z));
            (last, due) = (at, -1);
            Encounters.Tick(at, by);
            return;
        }
        if (!Cfg.On || walk == "none" && !forced || !Cfg.Random && !forced || Plugin.Ot.LocalPlayer is not { } me) { due = -1; return; }
        var here = me.Position;
        var step = Vector2.Distance(new(here.X, here.Z), new(last.X, last.Z));
        last = here;
        // straight after a battle, or somewhere new, it starts over
        var now = CombatStage.Fight != null;
        if (was != now || zone != Plugin.Cs.TerritoryType || due < 0) { was = now; forced = false; zone = Plugin.Cs.TerritoryType; walked = 0; due = Due(Cfg.RandomOften, System.Random.Shared.NextDouble()); return; }
        if (now || !forced && step is 0 or > 3 || Duel.Now != Duel.Stage.None || Busy.Any(b => Plugin.Cond[b]) || Vitals.Mine.Hp <= 3 || BattleStats.Job == 0 || me.ClassJob.RowId != BattleStats.Job || Safe()) return;
        var (size, leader) = Party();
        if (!leader && !forced) return;
        walked += step;
        if (walked < due && !forced) return;
        forced = false;
        walked = due - 20;                    // nobody about? A bit further on, then
        if (About(here, size) is not { Count: > 0 } foes) return;
        CombatStage.Rule = -1;
        if (size > 1) { Duel.AskParty(foes, true); return; }
        CombatStage.Wild = true;
        if (!CombatStage.Start([UI.BattleSetupWindow.Mine(), .. foes])) CombatStage.Wild = false;
    }

    /// <summary>One to three of whatever lives around here, the likeliest being the nearest.</summary>
    private static List<Fighter> About(Vector3 here, int size)
    {
        var about = Plugin.Ot.Where(o => Unseen.Foe(o) && !Unseen.InFate(o) && Vector3.Distance(o.Position, here) < 45 && Math.Abs(o.Position.Y - here.Y) < 15
            && o is ICharacter c && !c.StatusFlags.HasFlag(StatusFlags.InCombat)).OrderBy(o => Vector3.Distance(o.Position, here)).Take(8).ToList();
        if (about.Count == 0) return [];
        var first = about[System.Random.Shared.Next(Math.Min(3, about.Count))];
        var many = System.Random.Shared.Next(1, 4 + Math.Clamp(size - 1, 0, 2));       // a party can take on more
        var who = about.OrderBy(o => o == first ? 0 : Vector3.Distance(o.Position, first.Position)).Take(many).ToList();
        return who.Select(o =>
        {
            var f = Make(who.Count);
            (f.Name, f.ObjectId, f.Kind) = (o.Name.TextValue, o.GameObjectId, Kin.Of(o));
            f.Moves.AddRange(FoeMoves.For(f));
            return f;
        }).ToList();
    }

    /// <summary>They're a lighter fight than one you pick, since there'll be another along and nothing resets in between.</summary>
    public static Fighter Make(int of) => new() { Points = of == 1 ? [4, 1, 1, 3, 3, 3] : [3, 1, 1, 3, 2, 2], HpTimes = Fight.FoeHp(1, of, false) * Lighter(of) };
    public static float Lighter(int of) => of == 1 ? 0.25f : 0.35f;
}

/// <summary>What enemies leave behind. As in FFX there's a common and a rare, seven to one, and an Overkill gets you twice as many.</summary>
public static class Loot
{
    public const int Most = 99;

    private static readonly (string Item, int Weight)[] Common = [("Potion", 50), ("Ether", 14), ("Antidote", 12), ("Eye Drops", 12), ("Echo Drops", 12)];
    private static readonly (string Item, int Weight)[] Rare = [("Hi-Potion", 40), ("Phoenix Down", 28), ("Mega-Potion", 16), ("X-Potion", 12), ("Elixir", 4)];

    /// <summary>How likely each of them is to leave something, in hundredths.</summary>
    public static int Chance(int foes) => foes <= 1 ? 60 : 35;

    /// <summary>One you picked yourself is worth something too, if it was a real enemy: not a striking dummy, and nobody from a town.</summary>
    public static bool Worth(Fight fight) => fight.All.All(f => f.Ours || !f.Player) && fight.All.Any(f => !f.Ours && !f.Up && Plugin.Ot.SearchById(f.ObjectId) is { } o && Unseen.Foe(o));

    /// <summary>What one person finds. Everyone who was in it rolls for themselves, and nobody who saw it through leaves with nothing.</summary>
    public static Dictionary<string, int> Roll(Fight fight, Func<int, int> roll)
    {
        var got = new Dictionary<string, int>();
        var foes = fight.All.Where(f => !f.Ours && !f.Up && !f.Gone).ToList();
        foreach (var f in foes)
        {
            if (roll(100) > Chance(foes.Count)) continue;
            var from = roll(8) == 8 ? Rare : Common;
            var n = roll(from.Sum(x => x.Weight));
            var item = from.First(x => (n -= x.Weight) <= 0).Item;
            got[item] = got.GetValueOrDefault(item) + (fight.Log.Any(b => b.Every.Any(x => x.To == f && x.Down && x.Overkill)) ? 2 : 1);
        }
        if (got.Count == 0 && foes.Count > 0)
        {
            var n = roll(Common.Sum(x => x.Weight));
            got[Common.First(x => (n -= x.Weight) <= 0).Item] = 1;
        }
        return got;
    }

    /// <summary>What you came away with, already in your bag: names as your game has them.</summary>
    public static List<(string Name, int Count)> Take(Fight fight)
    {
        var v = Vitals.Mine;
        var list = new List<(string, int)>();
        foreach (var (item, n) in Roll(fight, x => Random.Shared.Next(1, x + 1)))
        {
            var had = v.Found.GetValueOrDefault(item);
            v.Found[item] = Math.Min(Most, had + n);
            list.Add((BattleItems.NameOf(item), n));
        }
        Plugin.Log.Information($"Commsphere battle: found {(list.Count == 0 ? "nothing" : string.Join(", ", list.Select(x => $"{x.Item2} {x.Item1}")))}");
        if (list.Count == 0) return list;
        Plugin.Config.Save();
        Plugin.Chat.Print("[Commsphere] You found " + string.Join(", ", list.Select(x => x.Item2 > 1 ? $"{x.Item2} {x.Item1}" : x.Item1)) + ".");
        return list;
    }
}
