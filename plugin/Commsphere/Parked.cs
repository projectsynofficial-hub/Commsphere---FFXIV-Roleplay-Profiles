using System.Numerics;
using Dalamud.Game.ClientState.Conditions;
using Dalamud.Game.ClientState.Objects.SubKinds;
using FFXIVClientStructs.FFXIV.Client.Game.Character;
using FFXIVClientStructs.FFXIV.Client.Game.Object;
using FFXIVClientStructs.FFXIV.Client.Game.UI;
using Lumina.Excel.Sheets;
using GameObj = FFXIVClientStructs.FFXIV.Client.Game.Object.GameObject;

namespace Commsphere;

/// <summary>A mount somebody's got off and left. Whose it is is never said.</summary>
public class ParkedMount
{
    public string Id { get; set; } = "";
    public string Who { get; set; } = "";        // a fingerprint, to match it with somebody you've seen riding it
    public uint Mount { get; set; }
    public ulong[] Gear { get; set; } = [];      // a company chocobo's barding and colour
    public float Size { get; set; } = 1;
    public float X { get; set; }
    public float Y { get; set; }
    public float Z { get; set; }
    public float Yaw { get; set; }

    internal QuestFoe? As;                       // what the copy's made from, the same one for as long as it stands
    internal Vector3? On;                        // on the ground there, once that's been looked for
}

public class ParkedReply { public List<ParkedMount> Parked { get; set; } = []; }

public sealed partial class Api
{
    public Task<ParkedReply> Parked(object what) => Send<ParkedReply>(HttpMethod.Post, "/parked", what);
}

/// <summary>
/// Your mount stays where you got off it until you leave the zone, mount up again or put it away, and people near you on Commsphere
/// see it too. The game takes the real one away, so what stands there is a copy, made on each screen by that person's own game.
/// </summary>
public static class Parking
{
    private const int Most = 10;
    private const float Far = 90;

    private static readonly List<Puppet> here = [];
    private static List<ParkedMount> others = [];
    private static ParkedMount? mine;
    private static ParkedMount? riding;          // as it was a moment ago, while you're on it
    private static DateTime rode;
    private static string place = "", minePlace = "";

    // what the server's still to be told
    private static bool tell = true;             // starts true: whatever was left from before the plugin was loaded isn't there any more
    private static DateTime look = DateTime.MaxValue, looked, wait;
    private static volatile bool busy;
    private static long toldAs;
    private static readonly Dictionary<ulong, ushort> mounts = [];

    public static bool Mine => mine != null;

    private static bool Away => !Plugin.Cs.IsLoggedIn || Plugin.Ot.LocalPlayer is null || Plugin.Cond[ConditionFlag.BetweenAreas] || Plugin.Cond[ConditionFlag.BetweenAreas51];
    private static bool Duty => Plugin.Cond[ConditionFlag.BoundByDuty] || Plugin.Cond[ConditionFlag.BoundByDuty56] || Plugin.Cond[ConditionFlag.BoundByDuty95];
    private static bool Unseen => Plugin.Cs.IsGPosing || CombatStage.Busy || Plugin.Cond[ConditionFlag.OccupiedInCutSceneEvent] || Plugin.Cond[ConditionFlag.WatchingCutscene] || Plugin.Cond[ConditionFlag.WatchingCutscene78];

    public static unsafe int Instance { get { var u = UIState.Instance(); return u == null ? 0 : (int)u->PublicInstance.InstanceId; } }

    private static string Here(RpMap.Place w) => $"{w.World}|{w.Territory}|{w.Ward}|{Instance}";

    public static void PutAway()
    {
        if (mine == null) return;
        mine = null;
        tell = true;
        wait = default;
    }

    /// <summary>Settings changed, or you've logged out.</summary>
    public static void Changed()
    {
        if (!Plugin.Config.LeaveMount) PutAway();
        if (!Plugin.Config.SeeMounts) others = []; else look = DateTime.UtcNow;
    }

    public static void Out()
    {
        // signing off has already told the server
        (mine, riding, others, place, minePlace, toldAs, tell) = (null, null, [], "", "", 0, true);
        look = DateTime.MaxValue;
        mounts.Clear();
        Clear();
    }

    public static void Clear()
    {
        foreach (var v in here) Puppets.Send(v);
        here.Clear();
    }

    /// <summary>What a check-in or a look around brought back.</summary>
    public static void Arrived(string asked, List<ParkedMount>? list)
    {
        if (list == null || asked != place || !Plugin.Config.SeeMounts) return;
        looked = DateTime.UtcNow;
        // the ones already standing stay as they are
        others = list.Select(p => others.FirstOrDefault(o => o.Id == p.Id) ?? p).ToList();
    }

    public static string Place => place;

    /// <summary>Every frame.</summary>
    public static void Frame()
    {
        if (Away) { riding = null; if (here.Count > 0) Clear(); return; }
        var me = Plugin.Ot.LocalPlayer!;
        Ride(me);
        if (Unseen) { if (here.Count > 0) Clear(); return; }

        var want = new List<ParkedMount>();
        if (mine != null) want.Add(mine);
        if (Plugin.Config.SeeMounts) want.AddRange(others);
        want = want.Where(p => Vector3.DistanceSquared(new(p.X, p.Y, p.Z), me.Position) < Far * Far).OrderBy(p => p == mine ? 0 : Vector3.DistanceSquared(new(p.X, p.Y, p.Z), me.Position)).Take(Most).ToList();
        var dt = Math.Min(0.1f, (float)Plugin.Framework.UpdateDelta.TotalSeconds);
        foreach (var v in here.ToArray())
        {
            var i = want.FindIndex(p => ReferenceEquals(p.As, v.Who));
            v.Want = i >= 0 ? 1 : 0;
            if (i >= 0) want.RemoveAt(i);
            if (Puppets.Tend(v, dt) && (i >= 0 || v.Drawn && v.Seen > 0)) continue;
            Puppets.Send(v);
            here.Remove(v);
        }
        if (want.Count == 0 || here.Count >= Most || DateTime.UtcNow < next) return;
        var w = want[0];
        next = DateTime.UtcNow.AddSeconds(0.12);
        w.As ??= new QuestFoe { Name = "a parked mount", Base = w.Mount };
        w.On ??= Puppets.Floor(new Vector3(w.X, w.Y == 0 ? 0.001f : w.Y, w.Z), w.Y);
        if (Puppets.MakeMount(w, w.On.Value) is { } made) here.Add(made); else next = DateTime.UtcNow.AddSeconds(3);
    }

    private static DateTime next;

    /// <summary>Remembers the mount you're on as it is each frame, so that it can be put back exactly there when you get off.</summary>
    private static unsafe void Ride(IPlayerCharacter me)
    {
        var c = (Character*)me.Address;
        var on = Plugin.Cond[ConditionFlag.Mounted] && !Plugin.Cond[ConditionFlag.RidingPillion] ? c->Mount.MountObject : null;
        if (on != null && c->Mount.MountId > 0)
        {
            PutAway();       // you're on it, or on another
            var o = (GameObj*)on;
            var big = o->DrawObject != null ? o->DrawObject->Scale.X : o->Scale;
            var gear = new ulong[5];
            if (c->Mount.MountId == 1) for (var i = 0; i < 5; i++) gear[i] = on->DrawData.EquipmentModelIds[i].Value;
            riding = new ParkedMount { Who = MountLooks.Mark(me.Name.TextValue, me.HomeWorld.ValueNullable?.Name.ExtractText() ?? ""), Mount = c->Mount.MountId, Gear = c->Mount.MountId == 1 ? gear : [], Size = big is > 0.3f and < 3 ? big : 1, X = me.Position.X, Y = me.Position.Y, Z = me.Position.Z, Yaw = me.Rotation };
            rode = DateTime.UtcNow;
            return;
        }
        if (riding == null || Plugin.Cond[ConditionFlag.Mounted] || Plugin.Cond[ConditionFlag.Mounting71]) return;
        var left = riding;
        riding = null;
        if (!Plugin.Config.LeaveMount || Duty || me.CurrentHp == 0 || (DateTime.UtcNow - rode).TotalSeconds > 1.5 || Plugin.Cond[ConditionFlag.Swimming] || Plugin.Cond[ConditionFlag.Diving] || RpMap.Where() is not { } w) return;
        // got off in the air: there's nothing for it to stand on
        var ground = Puppets.Floor(new Vector3(left.X, left.Y == 0 ? 0.001f : left.Y, left.Z), left.Y);
        if (Math.Abs(ground.Y - left.Y) > 3) return;
        left.On = ground;
        left.Y = ground.Y;
        (mine, minePlace, tell, wait) = (left, Here(w), true, default);
    }

    /// <summary>Once a second: who's getting on and off around you, and whatever there is to say to the server.</summary>
    public static void Tick()
    {
        if (Away || RpMap.Where() is not { } w) return;
        var now = Here(w);
        if (now != place)
        {
            (place, others) = (now, []);
            mounts.Clear();
            looked = DateTime.UtcNow;      // the check-in for a new place brings them
        }
        // out of the zone, or somewhere it can't stand: it's gone. Teleporting about inside the zone leaves it where it was
        if (mine != null && (minePlace != now || Duty)) PutAway();

        if (Plugin.Config.SeeMounts && !Duty) Watch();
        if (!Duty && (Plugin.Config.SeeMounts || Plugin.Config.LeaveMount)) MountLooks.Tick();
        if (busy || DateTime.UtcNow < wait || Plugin.Session.Current is not { } c || string.IsNullOrEmpty(Plugin.Config.Token)) return;
        if (toldAs != c.Id) (toldAs, tell) = (c.Id, true);
        var see = Plugin.Config.SeeMounts && !Duty;
        var due = see && DateTime.UtcNow >= look && (DateTime.UtcNow - looked).TotalSeconds > 3;
        if (!tell && !due) return;
        var say = tell;
        var it = mine;
        (tell, busy) = (false, true);
        if (due) look = DateTime.MaxValue;
        var ask = new
        {
            characterId = c.Id, world = w.World, territory = w.Territory, ward = w.Ward, instance = Instance, look = see,
            put = say && it != null ? new { mount = it.Mount, gear = it.Gear, size = it.Size, x = it.X, y = it.Y, z = it.Z, yaw = it.Yaw } : null,
            gone = say && it == null,
        };
        Task.Run(async () =>
        {
            try
            {
                var r = await Plugin.Api.Parked(ask);
                await Plugin.Framework.RunOnFrameworkThread(() => { if (see) Arrived(now, r.Parked); });
            }
            catch (Exception e)
            {
                Plugin.Log.Debug("Commsphere: parked mounts: " + e.Message);
                await Plugin.Framework.RunOnFrameworkThread(() => { tell |= say; wait = DateTime.UtcNow.AddSeconds(e is ApiException { Status: 404 } ? 300 : 20); });
            }
            finally { busy = false; }
        });
    }

    /// <summary>Somebody on Commsphere getting on or off nearby is when there's something new to see, so that's when it asks.</summary>
    private static unsafe void Watch()
    {
        var me = Plugin.Ot.LocalPlayer!.GameObjectId;
        var seen = new HashSet<ulong>();
        foreach (var p in Plugin.Ot.OfType<IPlayerCharacter>())
        {
            if (p.GameObjectId == me || p.Address == 0) continue;
            seen.Add(p.GameObjectId);
            var on = ((Character*)p.Address)->Mount.MountId;
            var had = mounts.TryGetValue(p.GameObjectId, out var was);
            mounts[p.GameObjectId] = on;
            if (!had || was == on) continue;
            if (Plugin.Cache.GetGentle(p.Name.TextValue, p.HomeWorld.ValueNullable?.Name.ExtractText() ?? "") is { Found: true } && look == DateTime.MaxValue) look = DateTime.UtcNow.AddSeconds(2.5);
        }
        foreach (var gone in mounts.Keys.Where(k => !seen.Contains(k)).ToList()) mounts.Remove(gone);
    }
}
