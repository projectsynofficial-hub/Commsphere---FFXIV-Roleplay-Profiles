using Dalamud.Game.ClientState.Conditions;
using Dalamud.Game.ClientState.Objects.Enums;
using Dalamud.Game.ClientState.Objects.SubKinds;

namespace Commsphere;

/// <summary>An NPC, monster or dummy in a battle, as others nearby need to find it.</summary>
public class DuelNpc
{
    public string Id { get; set; } = "";       // the game's own id for it, the same for everyone there
    public string Name { get; set; } = "";
    public int Side { get; set; }
    public bool Boss { get; set; }
    public int Kind { get; set; }
    public int[] Points { get; set; } = [];
    public QuestFoe? Look { get; set; }           // one a quest brought: it's on nobody's screen until they bring it themselves
    public long By { get; set; }                  // the player who's playing it, when they're there to
    public string Scene { get; set; } = "";       // which battle of which quest: item, step, spot, the one who turned on you, gets away at, alone, with the leader

    /// <summary>Them in the battle, the same for everyone.</summary>
    public Fighter Fighter(int players, int foes, bool wild = false)
    {
        var f = new Fighter { Name = Name, Ours = Side == 0, Boss = Boss, Kind = Kind, Role = Look?.Role ?? "", ObjectId = ulong.TryParse(Id, System.Globalization.NumberStyles.HexNumber, null, out var id) ? id : 0 };
        if (Points.Length == 6) f.Points = [.. Points];
        if (Side != 0) f.HpTimes = Fight.FoeHp(players, foes, Boss) * (wild ? Wander.Lighter(foes) : 1);
        if (Side != 0 && Look != null) f.HitTimes = Fight.FoeHit(players, foes, Boss, wild);
        return f;
    }
}

public class DuelNear { public List<string> Ids { get; set; } = []; }

public sealed partial class Api
{
    public Task<DuelState> BattleShow(long me, string place, object sheet, object npcs, bool wild) => Send<DuelState>(HttpMethod.Post, "/battles/show", new { characterId = me, place, sheet, npcs, wild });
    public Task<DuelNear> BattlesNear(long me, string place) => Send<DuelNear>(HttpMethod.Get, $"/battles/near?characterId={me}&place={Uri.EscapeDataString(place)}");
    public Task<DuelState> BattleWatch(string id, long me, int after) => Send<DuelState>(HttpMethod.Get, $"/battles/{id}?characterId={me}&after={after}&watch=1");
}

/// <summary>
/// Battles for the people standing around. Yours against NPCs is passed on as it happens, and one going on near you is played out
/// on the characters in it: the movement, the effects and the numbers, with none of the battle screen.
/// </summary>
public static class Spectate
{
    private static CombatConfig Cfg => Plugin.Config.Combat;
    private static long Me => Plugin.Session.Current?.Id ?? 0;
    private static bool Ready => Cfg.On && Me != 0 && Plugin.Session.SignedIn && !string.IsNullOrEmpty(Plugin.Config.ServerUrl) && Plugin.Cs.IsLoggedIn;

    public static string Place() => RpMap.Where() is { } w ? $"{w.World}|{w.Territory}|{w.Ward}|{w.Plot}" : "";

    // ---------- showing yours ----------

    private static string shown = "";
    private static bool showing;
    private static int sent;
    private static readonly Queue<object> waiting = [];
    private static List<Fighter> cast = [];
    private static DateTime ping;
    private static volatile bool busy;

    public static void Show(List<Fighter> who)
    {
        End(true);
        if (!Ready || !Cfg.Share) return;
        showing = true;
        cast = [.. who];
        sent = 0;
        waiting.Clear();
        ping = DateTime.UtcNow.AddSeconds(6);
        (last, handing) = (null, null);
        // anyone else in it is played from here, players on your side included
        var npcs = who.Where(f => !f.Me).Select(f => new { id = f.ObjectId.ToString("X"), name = f.Name, side = f.Ours ? 0 : 1, boss = f.Boss, kind = f.Kind, points = f.Points }).ToList();
        var mine = cast;
        var wild = CombatStage.Wild;
        Go(() => Plugin.Api.BattleShow(Me, Place(), UI.BattleSetupWindow.Sheet(), npcs, wild), s =>
        {
            if (showing && cast == mine) shown = s.Id;
            else Leave(s.Id, false);
        }, () => { if (cast == mine) showing = false; });
    }

    private static DuelState? last;
    private static Action? handing;

    /// <summary>Yours, that people are watching: hands it over to be played together, then does what's asked.</summary>
    public static bool HandOver(Action then) { if (!showing || shown == "") return false; handing = then; return true; }

    /// <summary>They're in the battle you're watching.</summary>
    public static bool Fighting(ulong id) => CombatStage.Watching && watched?.Npcs.Count > 0 && people.Values.Any(f => f.ObjectId == id && !f.Gone);

    public static void Sent(Blow b)
    {
        if (!showing) return;
        waiting.Enqueue(DuelMove.From(b, cast.IndexOf, cast.IndexOf(b.By)));
    }

    public static void End(bool finished)
    {
        if (shown != "") Leave(shown, finished);
        shown = "";
        showing = false;
        waiting.Clear();
        cast = [];
    }

    private static void Leave(string id, bool done)
    {
        var me = Me;
        if (me != 0) Task.Run(async () => { try { await Plugin.Api.BattleLeave(id, me, done); } catch (Exception e) { Plugin.Log.Debug("Commsphere battle: " + e.Message); } });
    }

    // ---------- watching others' ----------

    private static DuelState? watched;
    private static readonly Dictionary<long, Fighter> people = [];
    private static readonly List<Fighter> order = [];
    private static readonly Queue<DuelMove> moves = [];
    private static readonly HashSet<string> seen = [];
    private static int applied, empty;
    private static DateTime nextLook, nextPoll, quiet;

    private static void Go<T>(Func<Task<T>> ask, Action<T> then, Action? failed = null)
    {
        busy = true;
        Task<T> asked;                       // put together on the game's thread, like Duel's
        try { asked = ask(); }
        catch (Exception e) { asked = Task.FromException<T>(e); }
        Task.Run(async () =>
        {
            Action after;
            try { var r = await asked; after = () => then(r); }
            catch (Exception e) { Plugin.Log.Debug("Commsphere battles nearby: " + e.Message); after = () => failed?.Invoke(); }
            // free again only once what came back has been dealt with, or the next look would ask for the same thing twice
            await Plugin.Framework.RunOnFrameworkThread(() => { busy = false; after(); });
        });
    }

    public static void Tick()
    {
        var t = DateTime.UtcNow;
        if (!Ready) { if (CombatStage.Watching) CombatStage.Stop(); return; }
        if (showing && !busy && shown != "")
        {
            // somebody's been let in, so from here it's one everyone plays together
            if (handing != null)
            {
                var (to, id, me) = (handing, shown, cast.FirstOrDefault(f => f.Me));
                handing = null;
                if (me == null || last == null || CombatStage.Fight == null) return;
                (shown, showing) = ("", false);
                Duel.Adopt(last, cast, sent, [.. waiting]);
                waiting.Clear();
                cast = [];
                to();
                return;
            }
            // still here, while you write, and is anyone asking to join?
            if (t > ping)
            {
                ping = t.AddSeconds(5);
                Go(() => Plugin.Api.Battle(shown, Me, 100000), s => { last = s; Duel.Heard(s); });
            }
            else if (waiting.TryPeek(out var mv))
            {
                var n = sent + 1;
                Go(() => Plugin.Api.BattleMove(shown, Me, n, mv), _ => { sent = n; if (waiting.Count > 0) waiting.Dequeue(); }, () => End(false));
            }
            return;
        }
        if (watched is { } w)
        {
            if (!CombatStage.Watching) { Forget(); return; }
            if (busy || t < nextPoll) return;
            nextPoll = t.AddSeconds(1.5);
            Go(() => Plugin.Api.BattleWatch(w.Id, Me, applied), s =>
            {
                if (watched?.Id != s.Id) return;
                Take(s);
                if (s.Moves.Count > 0 || s.Status == "on") quiet = DateTime.UtcNow;
            });
            // over, and everything there was to see has been
            if (moves.Count == 0 && (t - quiet).TotalSeconds > 12) CombatStage.Stop();
            return;
        }
        if (!Cfg.Watch || busy || t < nextLook || CombatStage.Fight != null || Duel.Now != Duel.Stage.None || Plugin.Cond[ConditionFlag.InCombat] || Plugin.Cond[ConditionFlag.BoundByDuty]) return;
        nextLook = t.AddSeconds(5);
        if (!Somebody()) { empty = 0; return; }
        nextLook = t.AddSeconds(Math.Min(30, 6 + empty++ * 2));
        Go(() => Plugin.Api.BattlesNear(Me, Place()), near =>
        {
            if (near.Ids.FirstOrDefault(x => !seen.Contains(x)) is not { } id || CombatStage.Fight != null) return;
            Go(() => Plugin.Api.BattleWatch(id, Me, 0), Begin);
        });
    }

    /// <summary>Someone here has their weapon out and isn't in a real fight: worth asking whether there's a battle on.</summary>
    private static unsafe bool Somebody()
    {
        if (Plugin.Ot.LocalPlayer is not { } me) return false;
        foreach (var p in Plugin.Ot.OfType<IPlayerCharacter>())
            if (p.GameObjectId != me.GameObjectId && p.Address != 0 && !p.StatusFlags.HasFlag(StatusFlags.InCombat) && System.Numerics.Vector3.Distance(p.Position, me.Position) < 50
                && ((FFXIVClientStructs.FFXIV.Client.Game.Character.Character*)p.Address)->IsWeaponDrawn) return true;
        return false;
    }

    private static void Begin(DuelState s)
    {
        seen.Add(s.Id);
        if (s.Status != "on" || CombatStage.Fight != null || Duel.Now != Duel.Stage.None || s.People.Any(p => p.Began && p.Rules != Fight.Rules)) return;
        Forget();
        foreach (var p in s.People.Where(p => p.Began))
        {
            var o = Duel.Here(p.Name, p.World);
            var f = new Fighter { Name = p.Display, Ours = p.Side == 0, ObjectId = o?.GameObjectId ?? 0, Player = true, Win = p.Win, Song = p.Song, Job = p.Job, From = p.Carried, Plus = p.Plus };
            order.Add(f);
            people[p.Id] = f;
        }
        foreach (var n in s.Npcs) order.Add(n.Fighter(people.Count, s.Npcs.Count(x => x.Side != 0), s.Wild));
        // nobody to see on one side: it's too far off, so look again later
        bool Seen(bool side) => order.Any(f => f.Ours == side && Plugin.Ot.Any(o => o.GameObjectId == f.ObjectId));
        if (!Seen(true) || !Seen(false)) { Forget(); seen.Remove(s.Id); return; }
        watched = s;
        applied = 0;
        quiet = DateTime.UtcNow;
        if (!CombatStage.Watch([.. order])) { Forget(); return; }
        // whatever happened before you got here has happened
        Take(s);
        while (moves.TryDequeue(out var m)) if (!CombatStage.CatchUp(By(m), m)) { CombatStage.Stop(); return; }
        CombatStage.Poses();
    }

    private static void Take(DuelState s)
    {
        watched = s;
        foreach (var m in s.Moves.Where(m => m.N > applied).OrderBy(m => m.N)) { applied = m.N; moves.Enqueue(m); }
    }

    private static Fighter? By(DuelMove m) => m.Left == 0 && watched?.Npcs.Count > 0 ? m.B >= 0 && m.B < order.Count ? order[m.B] : null : people.GetValueOrDefault(m.By);

    /// <summary>Somebody's come in, or back.</summary>
    public static void Arrived(DuelMove m)
    {
        if (watched?.People.FirstOrDefault(p => p.Id == m.By) is not { } p || CombatStage.Fight == null) return;
        if (!people.TryGetValue(p.Id, out var f))
        {
            people[p.Id] = f = new Fighter { Name = p.Display, Ours = p.Side == 0, ObjectId = Duel.Here(p.Name, p.World)?.GameObjectId ?? 0, Player = true, Win = m.Vic, Song = m.Sng, Job = (uint)Math.Max(0, m.Rul / 100), Plus = m.Plu };
            order.Add(f);
        }
        CombatStage.Fight.Arrive(f, m.Car, m.Cnt);
    }

    public static (Fighter? By, DuelMove Move)? Next() => moves.TryDequeue(out var m) ? (By(m), m) : null;
    public static string Id => watched?.Id ?? "";
    public static Fighter? At(int i) => i >= 0 && i < order.Count ? order[i] : null;
    public static Fighter? Target(DuelMove m) => m.T >= 0 && m.T < order.Count ? order[m.T] : null;

    public static void Forget() { watched = null; people.Clear(); order.Clear(); moves.Clear(); applied = 0; }
}
