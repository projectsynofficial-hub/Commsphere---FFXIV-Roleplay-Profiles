using System.Numerics;
using Dalamud.Game.ClientState.Conditions;
using Dalamud.Game.ClientState.Objects.Types;
using Dalamud.Game.Text;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.Game.Character;
using FFXIVClientStructs.FFXIV.Client.Game.Control;
using CharacterBase = FFXIVClientStructs.FFXIV.Client.Graphics.Scene.CharacterBase;
using ObjectType = FFXIVClientStructs.FFXIV.Client.Graphics.Scene.ObjectType;
using GameObj = FFXIVClientStructs.FFXIV.Client.Game.Object.GameObject;
using ActionRow = Lumina.Excel.Sheets.Action;

namespace Commsphere;

/// <summary>
/// The fight as you see it: who's acting, the run up, the swing, the number, the camera and the music.
/// It only changes how characters are drawn on this screen, apart from turning you to face who you're dealing with. Nobody's position moves, and
/// everything is put back when the fight ends, you change zone, get into a real fight, or the plugin unloads.
/// </summary>
public static unsafe partial class CombatStage
{
    public enum Phase { None, Glass, Pick, Write, Act, Theirs, Won, Lost }

    // ActionTimeline rows
    private const ushort Idle = 3, BattleIdle = 34, BattleRun = 58, Sprint = 30, Hop = 59, Landed = 61, Flinch = 68, Fall = 72, Fallen = 73,
        Struck = 1875, Guard = 78, Swing = 112, ChargeLoop = 93, WindedStart = 6234, Winded = 6235, WinPose = 3779;
    private const uint CureAction = 120, FireAction = 141;

    public static Fight? Fight { get; private set; }
    public static Phase Now { get; private set; }
    public static double Age => (DateTime.UtcNow - since).TotalSeconds;
    private static DateTime since;
    private static uint zone;
    private static DateTime musicAt = DateTime.MaxValue;
    private static CombatConfig Cfg => Plugin.Config.Combat;

    // your pick, waiting on your post
    public static Move? Picked { get; private set; }
    public static Fighter? PickedTarget { get; private set; }
    private static readonly List<string> posts = [];
    private static DateTime fireAt = DateTime.MaxValue;
    public static bool Heard => posts.Count > 0 && (Posting != 2 || posts.Sum(p => p.Count(c => !char.IsWhiteSpace(c))) >= Least);

    // ---------- whether moves need writing ----------

    /// <summary>What this battle asks for: 0 nobody writes, 1 they can, 2 every move needs a post. -1 leaves it to you.</summary>
    public static int Rule = -1;
    public static int Posting => Rule < 0 ? Wild ? Cfg.PostWild : Cfg.WaitForPost ? 1 : 0 : Rule == 1 && !Cfg.WaitForPost ? 0 : Rule;
    /// <summary>A post that's asked for has to be at least this many letters.</summary>
    public const int Least = 20;
    private const double Patience = 300;          // how long a post can keep everybody else waiting
    private static Fighter? turnOf;
    private static DateTime turnAt;
    /// <summary>Seconds left to write it, when there are others waiting on you. Below zero, take as long as you like.</summary>
    public static double WriteLeft => Posting == 2 && Online && Fight?.Now?.Me == true && Now is Phase.Pick or Phase.Write && turnOf == Fight?.Now && Fight!.All.Any(f => f.Player && !f.Me && !f.Gone) ? Math.Max(0, Patience - (DateTime.UtcNow - turnAt).TotalSeconds) : -1;
    /// <summary>Time's up: they guard, and it goes on to whoever's next.</summary>
    private static void Hurry()
    {
        if (Fight?.Now is not { } f) return;
        if (WriteLeft != 0 || fireAt != DateTime.MaxValue) return;
        (Picked, PickedTarget) = (f.Moves.FirstOrDefault(m => m.Kind == MoveKind.Defend) ?? new Move("Defend", MoveKind.Defend), f);
        posts.Clear();
        fireAt = DateTime.UtcNow;
        To(Phase.Write);
        Plugin.Chat.Print("[Commsphere] Time's up, so you defended.");
    }
    public static double FiresIn => fireAt == DateTime.MaxValue ? -1 : Math.Max(0, (fireAt - DateTime.UtcNow).TotalSeconds);

    // what's on screen right now
    public sealed record Pop(Fighter On, string Text, Outcome Kind, bool Overkill, DateTime At, bool Spell, int Index = 0, int Count = 1, Ail? Ward = null);
    /// <summary>What meets the blow, so it can be seen doing it. A barrier or being unhurt comes before the rest.</summary>
    private static Ail? Ward(Blow b) => b.Outcome is not (Outcome.Hit or Outcome.Graze or Outcome.Critical) || b.Move.Kind == MoveKind.Item ? null
        : b.To.Has(Ail.Unhurt) || b.To.Has(Ail.Nul) ? Ail.Nul : b.To.Has(b.Move.Spell ? Ail.Shell : Ail.Protect) ? b.Move.Spell ? Ail.Shell : Ail.Protect : null;
    public static readonly List<Pop> Pops = [];
    /// <summary>Something that's just come over somebody, or what became of them, for the moment it can be seen arriving.</summary>
    public sealed record Mark(Fighter On, Ail? What, DateTime At);
    public static readonly List<Mark> Marks = [];
    public static DateTime Flash = DateTime.MinValue;
    public static Blow? Acting { get; private set; }

    private static DateTime curtain = DateTime.MaxValue;

    /// <summary>How long since the winners finished their pose and the screen started to fade; below zero, it hasn't yet.</summary>
    public static float Curtain => curtain == DateTime.MaxValue ? -1 : (float)(DateTime.UtcNow - curtain).TotalSeconds;

    private const double PoseAt = 0.7;            // when the winners strike it, after the last blow
    private static double poses;                  // and how long the longest of them is

    /// <summary>
    /// The pose plays right through, however long it is (a modded one may be longer), and the moment the last of your party's is
    /// over the results come. Some hold their last frame for good, so it goes by how long each one's own file says it lasts.
    /// </summary>
    private static void Posing()
    {
        if (Now != Phase.Won) { curtain = DateTime.MaxValue; poses = 0; return; }
        if (curtain != DateTime.MaxValue || Age < PoseAt + 0.5) return;
        var who = Fight!.Side(true).Where(f => f.Up).Select(Of).Where(a => a is { Human: true }).Select(a => a!).ToList();
        if (poses == 0)
        {
            poses = who.Count == 0 ? 1.5 : who.Max(a => AnimationFile.For(a.Won, a.Index, a.Build)?.Length is > 0.5f and var l ? l : 2.5f);
            poses = Math.Min(poses, 12);
        }
        if (Age < PoseAt + poses + 0.1 && who.Any(a => a.Playing(a.Won))) return;
        curtain = DateTime.UtcNow;
        Plugin.Log.Information($"Commsphere battle: results {Age - PoseAt:0.0} s after the victory pose began; the longest is {poses:0.0} s");
    }

    private static void To(Phase p) { Now = p; since = DateTime.UtcNow; }

    // ---------- starting and stopping ----------

    public static string CantStart()
    {
        if (Plugin.Ot.LocalPlayer == null) return "Log in first.";
        if (BattleStats.WhyNot is { Length: > 0 } sits) return sits;
        if (Plugin.Cond[ConditionFlag.InCombat]) return "Not while you're in a real fight.";
        if (Plugin.Cond[ConditionFlag.BoundByDuty] || Plugin.Cond[ConditionFlag.BoundByDuty56] || Plugin.Cond[ConditionFlag.BoundByDuty95]) return "Not in a duty.";
        if (Plugin.Cond[ConditionFlag.Mounted]) return "Dismount first.";
        return "";
    }

    /// <summary>How near you have to be to start a battle with somebody, from your edge to theirs.</summary>
    private const float Within = 15;

    /// <summary>Near enough to start a battle with them. If not, it says so the way the game does, with its error sound.</summary>
    public static bool CloseEnough(IGameObject? who)
    {
        if (Plugin.Ot.LocalPlayer is not { } me) return false;
        if (who != null && Vector3.Distance(me.Position, who.Position) - me.HitboxRadius - who.HitboxRadius <= Within) return true;
        Sfx.Request(Sfx.Kind.Error);
        Plugin.Toast.ShowError(Disguise.Of(who == null ? "They aren't here any more." : $"Move closer to {who.Name.TextValue} to start a battle."));
        return false;
    }

    /// <summary>With other players: moves come from them, and leaving means something.</summary>
    public static bool Online { get; private set; }

    /// <summary>It found you as you travelled: nobody's writing posts for it, and there may be something left behind.</summary>
    public static bool Wild;
    public static List<(string Name, int Count)> Spoils { get; internal set; } = [];

    /// <summary>Somebody else's, seen from outside: nothing of yours is touched and there's no battle screen.</summary>
    public static bool Watching { get; private set; }
    /// <summary>You're in one.</summary>
    public static bool Busy => Fight != null && !Watching;

    public static bool Watch(List<Fighter> who)
    {
        if (Fight != null || Plugin.Ot.LocalPlayer == null || !who.Any(f => f.Ours) || who.All(f => f.Ours)) return false;
        Watching = true;
        Online = false;
        Fight = new Fight { Shared = true };
        Fight.All.AddRange(who);
        Fight.Begin();
        layout = Number(Spectate.Id);
        zone = Plugin.Cs.TerritoryType;
        Pops.Clear(); Marks.Clear(); actors.Clear(); Pins.Clear(); beats.Clear();
        Acting = null; Calling = null;
        Unpick();
        camSaved = false;
        opened = false;
        To(Phase.Glass);
        return true;
    }

    /// <summary>A move from before you were watching: what came of it, without showing it. False if it makes no sense or it's over.</summary>
    public static bool CatchUp(Fighter? by, DuelMove d)
    {
        if (Fight == null) return false;
        if (d.Left == 2) { Spectate.Arrived(d); return true; }
        if (by == null) return false;
        if (d.Left != 0 && by.Stands) { (by.Player, by.Stands) = (false, false); return true; }
        if (d.Left != 0) return !Fight.Leave(by);
        if (d.Move.Kind == MoveKind.Switch) { if (d.O == (int)Say.Yes) Fight.Switch(by); return true; }
        if (Fight.Now != by || (Watching ? Spectate.Target(d) : Duel.Target(d)) is not { } to) return false;

        var b = Fight.Receive(d, to, Watching ? Spectate.At : Duel.At);
        Fight.LandAll(b);
        Fight.Next(b.Move);
        Fight.Entered.Clear();
        if (!Watching && !Fight.Over) Cast.Between(Fight, true);
        return !Fight.Over;
    }

    /// <summary>Everyone as they are by now: down, winded or standing.</summary>
    public static void Poses()
    {
        foreach (var f in Fight?.Field ?? [])
            if (Of(f) is { } a) { if (!f.Up) a.Pose(Fallen, Fall); else if (f.Low) a.Pose(Winded, WindedStart); }
    }

    /// <summary>A quest's own choice of music for the next one, 0 for yours.</summary>
    public static int Tune;

    /// <param name="private_">Nobody else can see who it's with, so they aren't shown it.</param>
    public static bool Start(List<Fighter> who, bool online = false, Func<bool>? replay = null, bool private_ = false)
    {
        if (Watching) Stop();
        if (Fight != null || CantStart() != "" || !who.Any(f => f.Ours) || who.All(f => f.Ours)) return false;
        Online = online;
        Fight = new Fight { Shared = true };
        Fight.All.AddRange(who);
        Fight.Begin();
        // coming in later: everything up to now happens first, unseen
        if (replay != null && !replay()) { Fight = null; Online = false; return false; }
        testing = !online;
        if (!online && Cfg.FullOverdrive && Plugin.Session.Moderator) foreach (var f in who.Where(f => f.Me)) f.Overdrive = 1;
        Open(replay != null);
        if (!online && !private_) Spectate.Show(who);
        return true;
    }

    private static bool testing;                  // it began as yours alone, so things given for testing could be used
    private static bool midway;                   // it's already going on: whoever's down is down

    /// <summary>The curtain goes up on whatever's in Fight.</summary>
    private static void Open(bool going)
    {
        var online = Online;
        Fled = null;
        midway = going;
        layout = online ? Number(Duel.State?.Id ?? "") : Random.Shared.Next(1000);
        zone = Plugin.Cs.TerritoryType;
        Pops.Clear();
        actors.Clear(); Pins.Clear();
        beats.Clear();
        Acting = null; Calling = null;
        Unpick();
        CameraSave();
        opened = false;
        if (Cfg.Glass) { UI.GlassBreak.Start(); }
        To(Phase.Glass);
        BattleScreen.Clear(true);
        readied = false;
        // quiet for the shatter, then the battle theme comes in as the pieces go
        if (Cfg.Glass) { BattleMusic.Hush(); musicAt = DateTime.UtcNow.AddSeconds(2.1); }
        else BattleMusic.Battle();
    }

    /// <summary>Somebody's joining what was only yours: from here the moves go through the server.</summary>
    public static void GoOnline() => Online = true;

    // ---------- going back ----------

    /// <summary>A battle you ran from: where it was, and how to get back into it.</summary>
    private sealed record Left(string Id, Fight? Mine, Vector3 At, uint Zone, DateTime Till, bool Wild, int Rule);
    private static Left? Fled;
    private const float Away = 30;                // further than this and you've run away
    private static DateTime nextBack;
    private static bool canBack;

    /// <summary>Whether you can still go back. Walk off, or leave it a few minutes, and that's that.</summary>
    public static bool CanReturn
    {
        get
        {
            if (Fled is not { } f || Fight != null || Duel.Now != Duel.Stage.None || Plugin.Ot.LocalPlayer is not { } me) return false;
            if (DateTime.UtcNow < nextBack) return canBack;
            nextBack = DateTime.UtcNow.AddSeconds(0.3);
            if (Plugin.Cs.TerritoryType != f.Zone || Vector3.Distance(me.Position, f.At) > Away || DateTime.UtcNow > f.Till
                || f.Mine?.All.Any(x => !x.Me && Find(x.ObjectId) is null or { IsDead: true }) == true) { Fled = null; return canBack = false; }
            return canBack = CantStart() == "";
        }
    }

    public static double ReturnLeft => Fled is { } f ? Math.Max(0, (f.Till - DateTime.UtcNow).TotalSeconds / 180) : 0;

    public static void Return()
    {
        if (!CanReturn || Fled is not { } f) return;
        if (f.Mine is not { } fight) { Fled = null; Duel.Back(f.Id); return; }
        // you come back as you are now, whatever you've drunk in the meantime; they're as you left them
        var (me, now) = (fight.All.First(x => x.Me), UI.BattleSetupWindow.Mine());
        (me.Moves, me.Bag, me.Packed, me.From) = (now.Moves, now.Bag, now.Packed, now.From);
        me.Carry();
        Fight = fight;
        Online = false;
        testing = true;
        Wild = f.Wild;
        Rule = f.Rule;
        Open(true);
    }

    private static Left? Leaving() => Fight == null || Watching || Fight.All.Any(f => f is { Me: true, Stands: true }) || Plugin.Ot.LocalPlayer is not { } me ? null
        : Online ? Duel.State is { Npcs.Count: > 0 } s && Fight.Side(true).Any(f => f.Player && !f.Me && f.Up) ? new Left(s.Id, null, me.Position, zone, DateTime.UtcNow.AddMinutes(3), Wild, Rule) : null
        : new Left("", Fight, me.Position, zone, DateTime.UtcNow.AddMinutes(3), Wild, Rule);

    /// <summary>End it and put everything back. Safe to call at any time.</summary>
    public static void Stop()
    {
        if (Fight == null && actors.Count == 0) return;
        var finished = Now is Phase.Won or Phase.Lost;
        bool? result = finished ? Now == Phase.Won : null;
        // you were the one they were up against: how it went for them is the other way about, and none of it happened to you
        var boss = Fight?.All.Any(f => f is { Me: true, Stands: true }) == true;
        if (boss) result = !result;
        Wild = false;
        Rule = -1;
        Tune = 0;
        if (Fight != null && !Watching && !boss)
            try { Vitals.After(Fight, !testing); } catch (Exception e) { Plugin.Log.Warning(e, "Commsphere battle: couldn't keep how you came out of it"); }
        Fight = null;
        if (Watching)
        {
            Watching = false;
            Now = Phase.None;
            beats.Clear(); Pops.Clear(); Marks.Clear();
            Acting = null;
            foreach (var a in actors.Values) a.Restore();
            foreach (var r in runners) r.Who.Restore();
            runners.Clear(); actors.Clear(); Pins.Clear();
            Dismiss();
            Spectate.Forget();
            return;
        }
        if (Online) { Online = false; Duel.Leave(finished); }
        else Spectate.End(finished);
        Now = Phase.None;
        musicAt = DateTime.MaxValue;
        beats.Clear();
        Pops.Clear();
        Acting = null;
        Unpick();
        foreach (var a in actors.Values) a.Restore();
        foreach (var r in runners) r.Who.Restore();
        runners.Clear(); actors.Clear(); Pins.Clear();
        Dismiss();
        Held.Free();
        Sheathe();
        CameraRestore();
        BattleScreen.Clear(false);
        BattleMusic.Stop();
        UI.GlassBreak.Stop();
        Cast.Ended(result);
    }

    // ---------- your turn ----------

    private static void Unpick() { Picked = null; PickedTarget = null; posts.Clear(); fireAt = DateTime.MaxValue; }

    public static void Pick(Move m, Fighter to)
    {
        if (Now != Phase.Pick || Fight?.Now is not { } f || !Fight.Can(f, m)) return;
        if (m.Kind == MoveKind.Switch)
        {
            Unpick();
            Calling = to;
            To(Phase.Theirs);
            Duel.Speak(f, to, Say.Ask);
            return;
        }
        if (!m.Area && !Fight.Targets(f, m).Contains(to)) return;      // somebody's drawn them off
        Picked = m;
        PickedTarget = to;
        posts.Clear();
        fireAt = Posting > 0 && f.Me ? DateTime.MaxValue : DateTime.UtcNow;
        To(Phase.Write);
    }

    public static void Change() { if (Now == Phase.Write) { Unpick(); To(Phase.Pick); } }
    public static void Go() { if (Now == Phase.Write && (Posting != 2 || Heard)) fireAt = DateTime.UtcNow; }

    /// <summary>Your side turns and runs. The screen goes dark and the fight is over, with nobody beaten.</summary>
    public static void Flee()
    {
        if (Fight?.Now is not { } who || Now is not (Phase.Pick or Phase.Write)) return;
        if (Online) who = Fight.All.First(f => f.Me);         // it may be an NPC's turn you're playing
        Unpick();
        Acting = new Blow(0, who, who, new Move("Flee", MoveKind.Special), Outcome.Defend, 0, 0, 0, false, false, "");
        To(Phase.Act);
        beats.Clear();
        beatStart = DateTime.UtcNow;
        var foes = Fight.Side(false).Select(Of).Where(a => a != null).Select(a => a!.Home).ToList();
        foreach (var f in Fight.Side(true).Where(f => f.Up && (!Online || f.Me)))
        {
            if (Of(f) is not { } a) continue;
            var away = foes.Count == 0 ? new Vector3(MathF.Sin(a.Yaw), 0, MathF.Cos(a.Yaw)) : a.Home - foes.Aggregate((x, y) => x + y) / foes.Count;
            away.Y = 0;
            away = away.LengthSquared() < 0.01f ? Vector3.UnitZ : Vector3.Normalize(away);
            On(0.15, () => { a.Face(a.Home + away * 5); a.Pose(a.Drawn ? BattleRun : Sprint); });
            During(0.2, 1.3, k => a.Move(away * 9 * k));
        }
        var line = $"[Commsphere] {who.Name} {(!Online && Fight.Side(true).Count() > 1 ? "and the others flee" : "flees")}.";
        On(0.8, () => Dark = DateTime.UtcNow);
        On(1.32, () => { Plugin.Chat.Print(Disguise.Of(line)); var back = Leaving(); Stop(); Fled = back; });
    }

    /// <summary>When the screen last went dark for a moment.</summary>
    public static DateTime Dark = DateTime.MinValue;

    /// <summary>Something said in chat. Yours sets the move off once you've stopped posting. /echo counts too, so you can test alone.</summary>
    public static void OnChat(XivChatType kind, string sender, string text)
    {
        if (Now != Phase.Write || Fight?.Now?.Me != true || text.Trim() == "") return;
        if (kind is not (XivChatType.Say or XivChatType.Yell or XivChatType.Shout or XivChatType.CustomEmote or XivChatType.Party or XivChatType.CrossParty
            or XivChatType.Alliance or XivChatType.FreeCompany or XivChatType.Echo)) return;
        var me = Plugin.Ot.LocalPlayer?.Name.TextValue ?? "";
        if (kind == XivChatType.Echo ? text.TrimStart().StartsWith('[') : me == "" || !(sender.Contains(me) || kind == XivChatType.CustomEmote && text.TrimStart().StartsWith(me))) return;
        if (kind == XivChatType.Echo && Posting == 2 && Online) return;      // the others can't see that one
        posts.Add(text.Trim());
        if (!Heard) return;                       // it asks for a little more than that
        fireAt = DateTime.UtcNow.AddSeconds(Commsphere.Fight.MoreComing(text) ? 90 : 3);
    }

    // ---------- the actors ----------

    private static readonly Dictionary<Fighter, Actor> actors = [];

    private static IGameObject? Find(ulong id) => Plugin.Ot.FirstOrDefault(o => o.GameObjectId == id);

    /// <summary>Where they're drawn right now, or null if they've gone.</summary>
    public static Vector3? At(Fighter f) => Of(f) is { } a ? a.Home + a.Shift : null;
    public static float HeightOf(Fighter f) => Of(f)?.Tall ?? 2f;
    /// <summary>The middle of their head wherever the pose has put it, and which way they face.</summary>
    public static bool HeadOf(Fighter f, out Vector3 at, out Vector3 way)
    {
        at = way = default;
        if (Of(f) is not { } a) return false;
        var (sin, cos) = MathF.SinCos(a.Yaw);
        way = new Vector3(sin, 0, cos);
        if (a.Crown is not { } h) { at = a.Home + a.Shift + new Vector3(0, a.Tall * 0.93f, 0); return true; }
        at = a.Home + a.Shift + new Vector3(h.X * cos + h.Z * sin, h.Y, h.Z * cos - h.X * sin);
        return true;
    }

    private static Actor? Of(Fighter f)
    {
        if (f.Gone) return null;           // they've left: whoever that is out there now is nothing to do with this
        if (Find(f.ObjectId) is not ICharacter o || o.Address == 0) return null;
        if (!actors.TryGetValue(f, out var a) || a.Address != o.Address)
            actors[f] = a = new Actor(o.Address, f.ObjectId);
        return a;
    }

    /// <summary>One character on the stage, and what they looked like before we touched them.</summary>
    private sealed class Actor
    {
        public readonly nint Address;
        private readonly ulong id;
        private readonly ushort oldBase;
        private readonly Vector3 oldOffset;
        private bool posed, shifted, faced;
        private float oldYaw, drawnYaw;
        private CharacterModes oldMode;
        private byte oldParam;
        private float twist;        // how far off the drawn direction came out, once measured
        private int settle;
        public Vector3 Shift;       // how far from their real spot they're drawn
        public ushort Holding;
        private float? facing;

        public Actor(nint address, ulong id)
        {
            Address = address;
            this.id = id;
            oldBase = Ch->Timeline.BaseOverride;
            var d = Go->DrawOffset;
            // SimpleHeels adds its height to whatever we ask for, so with it the starting point is zero
            oldOffset = SimpleHeels ? Vector3.Zero : new Vector3(d.X, d.Y, d.Z);
        }

        private Character* Ch => (Character*)Address;
        private GameObj* Go => (GameObj*)Address;
        /// <summary>Where they really are.</summary>
        public Vector3 Real { get { var p = Go->Position; return new Vector3(p.X, p.Y, p.Z); } }
        /// <summary>How far from there their place in the battle line is. Only how it's drawn here.</summary>
        public Vector3 Station;
        /// <summary>Their place in the battle, which every move starts from and comes back to.</summary>
        public Vector3 Home => Real + Station;
        public int Index => Go->ObjectIndex;
        public bool Npc => Find(id) is not Dalamud.Game.ClientState.Objects.SubKinds.IPlayerCharacter;
        public float Radius => Math.Clamp(Go->HitboxRadius, 0.3f, 6f);
        public float Tall => Math.Clamp(Math.Max(Go->Height, Size().Tall), 0.6f, 14f);

        /// <summary>How far out from the middle they really reach.</summary>
        public float Wide => Math.Clamp(Size().Wide, 0.35f, 9f);

        private (float Tall, float Wide) size;
        private DateTime sized;

        /// <summary>Their size as they're drawn, from where their bones are, looked at again every few seconds.</summary>
        private (float Tall, float Wide) Size()
        {
            if ((DateTime.UtcNow - sized).TotalSeconds < 4) return size;
            sized = DateTime.UtcNow;
            var body = Body;
            if ((Shift != Vector3.Zero || Acting != null) && size.Tall > 0 || body == null || body->Skeleton == null || body->Skeleton->PartialSkeletonCount == 0 || body->Skeleton->PartialSkeletons == null) return size;
            var pose = body->Skeleton->PartialSkeletons[0].GetHavokPose(0);
            if (pose == null || pose->ModelPose.Data == null || pose->ModelPose.Length is <= 1 or > 2000) return size;
            var scale = body->Skeleton->Transform.Scale;
            float high = 0, wide = 0;
            for (var i = 1; i < pose->ModelPose.Length; i++)
            {
                var b = pose->ModelPose.Data[i].Translation;
                if (!float.IsFinite(b.X + b.Y + b.Z)) continue;
                high = Math.Max(high, b.Y * scale.Y);
                wide = Math.Max(wide, new Vector2(b.X * scale.X, b.Z * scale.Z).Length());
            }
            if (!checkedFeet && high > 0.2f)
            {
                // a walker has feet, a tail or a belly down by the ground; a flier only the odd bone that isn't really part of it
                checkedFeet = true;
                var low = 0;
                for (var i = 1; i < pose->ModelPose.Length; i++) if (pose->ModelPose.Data[i].Translation.Y * scale.Y < high * 0.13f) low++;
                floats = low <= Math.Max(2, pose->ModelPose.Length / 40);
                if (!Human) Plugin.Log.Information($"Commsphere battle: {Beast} {(floats || FoeMoves.Flies(Ch->ModelContainer.ModelCharaId) ? "floats" : "walks")}: {low} of {pose->ModelPose.Length} bones are near the ground");
            }
            return size = (high * 1.08f, wide);      // the last bone isn't quite the top of the head
        }
        public float Yaw => Go->Rotation;
        private bool Free => Ch->Mode is CharacterModes.Normal or CharacterModes.AnimLock;

        /// <summary>Still in the middle of this animation.</summary>
        public bool Playing(ushort timeline) => timeline != 0 && (Ch->Timeline.TimelineSequencer.GetSlotTimeline(0) == timeline || Ch->Timeline.TimelineSequencer.GetSlotTimeline(1) == timeline);

        /// <summary>How far into this animation the game itself says they are, in its own units; null if it isn't playing.</summary>
        public float? Into(ushort timeline)
        {
            var s = &Ch->Timeline.TimelineSequencer;
            for (var i = 0u; i < 4; i++)
                if (s->GetSlotTimeline(i) == timeline && s->GetSchedulerTimeline(i) is var line && line != null) return line->CurrentTimestamp;
            return null;
        }

        public ulong Id => id;
        /// <summary>What they celebrate with.</summary>
        public ushort Won { get; private set; } = WinPose;

        private uint Job => (Find(id) as Dalamud.Game.ClientState.Objects.Types.ICharacter)?.ClassJob.RowId ?? 0;
        /// <summary>Has their victory pose to hand, a moment before it's played. False if it can't be had.</summary>
        public bool Prepare(uint win) => !Human || WinPoses.Ready(win, Index, Job, Build);
        /// <summary>Has the movement for an action to hand, whichever class it's from.</summary>
        public bool Lend(uint action)
        {
            if (!Human) return true;
            var (cast, go, _) = Animation(new Move("", MoveKind.Skill) { Action = action }, new Fighter());
            if (LoopOf(cast) is > 0 and var hold) WinPoses.Lend(hold, Index, Job, Build);
            return WinPoses.Lend(cast, Index, Job, Build) & WinPoses.Lend(go, Index, Job, Build);
        }

        public void Celebrate(uint win)
        {
            (Won, var emote) = WinPoses.For(Human ? win : 0, Job, Build);
            // an emote is held, or the ordinary stance goes over it
            if (emote) Pose(Won); else Play(Won);
        }

        public void Play(ushort timeline) { if (timeline == 0) return; Even(); Ch->Timeline.TimelineSequencer.PlayTimeline(timeline); }

        // the request that goes with an action's animation, kept for good so the game may look at it whenever it likes
        private static readonly byte* request = (byte*)System.Runtime.InteropServices.NativeMemory.AllocZeroed(0x80);

        /// <summary>
        /// An action's animation, used on someone. The effects and sounds made for whoever it's on have nowhere to go unless the
        /// request says who that is, so it's the character's own blank request with that filled in.
        /// </summary>
        public void Play(ushort timeline, Actor on, bool moves = true)
        {
            if (timeline == 0) return;
            Even();
            var s = &Ch->Timeline.TimelineSequencer;
            var blank = (byte*)s + 0x10;
            // an ordinary speed and an empty target, where they've always been; anything else and it's played the plain way
            if (*(float*)(blank + 0x24) != 1f || *(uint*)(blank + 0x38) != 0xE0000000) { Plugin.Log.Debug("Commsphere battle: no blank request to fill in"); Play(timeline); return; }
            Buffer.MemoryCopy(blank, request, 0x80, 0x60);
            *(ulong*)(request + 0x38) = on.id;
            // what sort of animation it is, which the game fills in itself for a plain one; without it there are effects but no movement
            *(uint*)(request + 0x44) = !moves ? 0u : Plugin.Dm.GetExcelSheet<Lumina.Excel.Sheets.ActionTimeline>().TryGetRow(timeline, out var row) ? row.Type : 3u;
            s->PlayTimeline(timeline, request);
        }

        /// <summary>Hold a looping pose, with an optional way into it. People sitting or mid-emote are left as they are.</summary>
        public void Pose(ushort loop, ushort intro = 0, Actor? on = null)
        {
            // only people can go down on one knee. Asked of a monster nothing happens at all, and whatever it was doing just goes on:
            // one that had run in while it was hurt kept walking on the spot
            if (loop == Winded && !Human) { Unpose(); return; }
            fell |= loop == Fallen;
            Holding = loop;
            after = 0;
            // the way into it first, played as any other movement is. The pose is only set once that's over: set together, the game
            // goes straight to the pose, and somebody knocked out is suddenly just lying there
            if (intro != 0 && Free)
            {
                (after, leading, led, leadAt) = (loop, intro, false, DateTime.UtcNow);
                Play(intro);
                return;
            }
            if (!Free) { if (on != null) Play(loop, on); else Play(intro != 0 ? intro : loop); return; }
            if (!posed) { oldMode = Ch->Mode; oldParam = Ch->ModeParam; }
            // without this the game puts the ordinary idle back over it straight away
            Ch->Mode = CharacterModes.AnimLock;
            Ch->ModeParam = 0;
            Ch->Timeline.BaseOverride = loop;
            posed = true;
            if (on != null) Play(loop, on); else Play(intro != 0 ? intro : loop);
        }

        private bool fell;                   // it's been knocked out at some point
        private DateTime downAt = DateTime.MaxValue;
        private bool faded;

        /// <summary>Every frame: an enemy that's down lies there a moment and then fades away, as they do in the game. People stay.</summary>
        public void Vanish()
        {
            if (Holding != Fallen || after != 0 || !Npc) { Appear(); return; }
            if (downAt == DateTime.MaxValue) downAt = DateTime.UtcNow;
            var k = (float)((DateTime.UtcNow - downAt).TotalSeconds - 0.6) / 1.2f;
            if (k <= 0) return;
            faded = true;
            Ch->Alpha = Math.Max(0, 1 - k);
            if (k >= 1 && Go->DrawObject != null && Go->DrawObject->IsVisible) Go->DrawObject->IsVisible = false;
        }

        /// <summary>Gone there and then, with no falling down first.</summary>
        public void Shatter()
        {
            if (!Npc) return;
            Pose(Fallen);
            downAt = DateTime.UtcNow.AddSeconds(-10);
        }

        private bool tinted;
        private float pace = 1;

        /// <summary>Washes a colour over them, 1 being as they are. The game squares what it's given.</summary>
        public void Colour(Vector3 by)
        {
            var plain = by == Vector3.One;
            if (plain && !tinted) return;
            var body = Body;
            if (body == null) return;
            tinted = !plain;
            body->Tint.X = MathF.Sqrt(by.X);
            body->Tint.Y = MathF.Sqrt(by.Y);
            body->Tint.Z = MathF.Sqrt(by.Z);
        }

        /// <summary>How fast they move while they're only standing there. What they do is timed, so that's left alone.</summary>
        public void Pace(float to)
        {
            var s = &Ch->Timeline.TimelineSequencer;
            var now = s->GetSlotTimeline(0);
            if (Holding != 0 || after != 0 || now == 0 || now != still && now != oldBase && now is not (Idle or BattleIdle)) to = 1;
            if (to == 1 && pace == 1) return;
            if (Math.Abs(s->GetSlotSpeed(0) - to) > 0.001f) s->SetSlotSpeed(0, to);
            pace = to;
        }

        private void Even()
        {
            if (pace == 1) return;
            pace = 1;
            Ch->Timeline.TimelineSequencer.SetSlotSpeed(0, 1);
        }

        /// <summary>Seen this much, 1 being solid, until they're put back.</summary>
        public void Fade(float k) { faded = true; Ch->Alpha = k; }

        private void Appear()
        {
            downAt = DateTime.MaxValue;
            if (!faded) return;
            faded = false;
            Ch->Alpha = 1;
            if (Go->DrawObject != null) Go->DrawObject->IsVisible = true;
        }

        private ushort after, leading;       // the pose that's coming, and what leads into it
        private bool led;
        private DateTime leadAt;

        /// <summary>Every frame: into the pose as soon as what leads into it has played.</summary>
        public void Lead()
        {
            if (after == 0) return;
            var on = Ch->Timeline.TimelineSequencer.GetSlotTimeline(0) == leading;
            var now = DateTime.UtcNow;
            if (on && !led) { led = true; leadAt = now; }
            var age = (now - leadAt).TotalSeconds;
            if (!led) { if (age > 0.4) Pose(after); return; }
            // It has to change over while the way in is still playing. Once that's finished the game has them stand again, so
            // somebody who'd just gone down got up for a moment before the pose came. How long it is comes from the movement
            // itself, or from last time if it stopped sooner than that
            var kind = (Human ? Build : Ch->ModelContainer.ModelCharaId, leading);
            var early = on && (Left(age) is < 0.12f || lasts.TryGetValue(kind, out var had) && age > had - 0.12);
            if (!early && on && age < 5) return;
            // only if it ran out by itself, not if something else came over it
            if (!on && age > 0.4 && Ch->Timeline.TimelineSequencer.GetSlotTimeline(0) is var next && (next == still || next == oldBase || next is 0 or Idle or BattleIdle)) lasts[kind] = (float)age;
            Plugin.Log.Information($"Commsphere battle: {leading} into {after} after {age:0.00} s, {(early ? "before it ended" : "once it was over")}");
            Pose(after);
        }

        // how long the way into a pose lasted for each kind of body, where the game cut it short
        private static readonly Dictionary<(int Body, ushort Timeline), float> lasts = [];

        /// <summary>What's left of the movement that began this long ago, in seconds; null if it can't be told.</summary>
        private float? Left(double age)
        {
            if (age < 0.35) return null;
            var body = Body;
            if (body == null || body->Skeleton == null || body->Skeleton->PartialSkeletonCount == 0 || body->Skeleton->PartialSkeletons == null) return null;
            var moving = body->Skeleton->PartialSkeletons[0].GetHavokAnimatedSkeleton(0);
            if (moving == null || moving->AnimationControls.Data == null || moving->AnimationControls.Length is <= 0 or > 64) return null;
            float? left = null;
            var near = 0.25;
            for (var i = 0; i < moving->AnimationControls.Length; i++)
            {
                var c = (FFXIVClientStructs.Havok.Animation.Playback.Control.hkaAnimationControl*)moving->AnimationControls.Data[i].Value;
                if (c == null || c->Binding.ptr == null || c->Binding.ptr->Animation.ptr == null) continue;
                // several are blended together; the one that's as old as this is the one
                var off = Math.Abs(c->LocalTime - age);
                if (off >= near) continue;
                near = off;
                left = c->Binding.ptr->Animation.ptr->Duration - c->LocalTime;
            }
            return left;
        }

        public void Unpose()
        {
            Holding = 0;
            if (after != 0) { after = 0; if (!posed) { Play(oldBase != 0 ? oldBase : Drawn ? BattleIdle : Idle); return; } }
            if (!posed) return;
            if (still != 0) { Ch->Timeline.BaseOverride = still; Play(still); return; }
            posed = false;
            Ch->Timeline.BaseOverride = oldBase;
            if (Ch->Mode == CharacterModes.AnimLock) { Ch->Mode = oldMode; Ch->ModeParam = oldParam; }
            Play(oldBase != 0 ? oldBase : Idle);
        }

        /// <summary>Back to standing, from whatever it is.</summary>
        public void Settle() { if (posed) Unpose(); else Play(oldBase != 0 ? oldBase : Drawn ? BattleIdle : Idle); }

        /// <summary>
        /// Drawn this far from their place in the line, on whatever ground is there: up a slope, down a step. Height is how far
        /// off the ground, for a leap.
        /// </summary>
        public void Move(Vector3 by)
        {
            hop = by.Y;
            Shift = OnGround(by);
            Put();
        }

        private float hop, floor;

        /// <summary>The same spot, at the height of the ground there.</summary>
        public Vector3 OnGround(Vector3 by)
        {
            if (by.X * by.X + by.Z * by.Z < 0.0004f) { floor = 0; return Vector3.Zero; }
            var at = Home;
            // from just over the last height first, so a branch or a bridge overhead isn't taken for the ground
            foreach (var over in new[] { 1.4f, 4f })
                if (Solid(new Vector3(at.X + by.X, at.Y + floor + over, at.Z + by.Z), -Vector3.UnitY, over + 4) is { } down) { floor += over - down; break; }
            return by with { Y = floor };
        }

        private void Put()
        {
            var by = Station + Shift + new Vector3(0, hop, 0);
            shifted = by != Vector3.Zero;
            drawnYaw = Yaw;
            drawnAt = Real;
            // the game reads this from where they're facing: X to the side, Z ahead
            var (sin, cos) = MathF.SinCos(Yaw + twist);
            var o = oldOffset + new Vector3(by.X * cos - by.Z * sin, by.Y, by.X * sin + by.Z * cos);
            Go->SetDrawOffset(o.X, o.Y, o.Z);
            settle = 0;
        }

        private Vector3 drawnAt;
        private bool setting;
        private Vector3? pin;
        private ushort still;       // what they stand in when nothing's happening, once pinned

        /// <summary>
        /// Drawn standing in one place from here on. The real one goes on wandering wherever the game takes it; that just isn't
        /// what's shown.
        /// </summary>
        public void Pin()
        {
            pin = Home;
            realYaw = Yaw;
            if (facing == null) { if (!faced) oldYaw = Yaw; faced = true; facing = Yaw; }
            Pins.Add(this);
            if (!Free) return;
            still = Drawn ? BattleIdle : Idle;
            if (!posed) { Pose(still); Holding = 0; }
        }

        public bool Pinned => pin != null;
        private float realYaw;     // the way the game has them facing, whatever's shown
        private int turned, moved, late, walked, modes;
        private DateTime stillAt;

        /// <summary>The game wants them facing this way. Noted for afterwards; what's shown stays as it is.</summary>
        public float Turning(float to)
        {
            if (facing is not { } f || setting) return to;
            realYaw = to;
            if (Math.Abs(MathF.IEEERemainder(to - f, MathF.Tau)) > 0.01f) turned++;
            return f;
        }

        /// <summary>The game has just moved them: put right there and then, so not even one frame shows it.</summary>
        public void Moved(bool atOnce)
        {
            if (pin is not { } spot) return;
            var off = Vector3.DistanceSquared(Home, spot) > 0.000001f;
            var yaw = facing is { } f && Math.Abs(MathF.IEEERemainder(Yaw - f, MathF.Tau)) > 0.01f;
            if (!off && !yaw && Yaw == drawnYaw) return;
            if (atOnce) moved++; else late++;
            if (yaw) realYaw = Yaw;
            Hold();
        }

        /// <summary>Keeps the real one's walking and turning on the spot from showing through.</summary>
        public void Stand()
        {
            if (pin == null || still == 0 || after != 0) return;
            if (Holding != 0 && !Human && Acting == null && Walks(Holding)) Unpose();      // nobody's moving
            if (posed && Ch->Mode == CharacterModes.Normal) { modes++; Ch->Mode = CharacterModes.AnimLock; Ch->ModeParam = 0; }
            var loop = Holding != 0 ? Holding : still;
            if (posed && Ch->Timeline.BaseOverride != loop) Ch->Timeline.BaseOverride = loop;
            if (DateTime.UtcNow < stillAt) return;
            var now = Ch->Timeline.TimelineSequencer.GetSlotTimeline(0);
            if (Holding == Fallen && posed && !Playing(Fallen) && (now == still || now == oldBase && now != 0 || now is Idle or BattleIdle || Walks(now)))
            {
                // the real one's still up and about, and the game has just shown it
                Plugin.Log.Information($"Commsphere battle: {(Human ? "someone" : Beast)} got up as {now}, back down");
                stillAt = DateTime.UtcNow.AddSeconds(0.5);
                Play(Fallen);
                return;
            }
            if (Holding != 0) return;
            if (now == still || !Walks(now)) return;
            walked++;
            stillAt = DateTime.UtcNow.AddSeconds(0.25);
            Play(still);
        }

        public void Face(Vector3 there)
        {
            var d = there - (Home + Shift);
            if (d.X * d.X + d.Z * d.Z <= 0.01f) return;
            if (!faced) oldYaw = Yaw;
            faced = true;
            facing = MathF.Atan2(d.X, d.Z);
            Hold();
        }

        /// <summary>Back to how they stood before any of this, unless they've turned themselves since.</summary>
        public void FaceAsBefore()
        {
            if (facing is { } f && Math.Abs(MathF.IEEERemainder(Yaw - f, MathF.Tau)) < 0.05f) Turn(oldYaw);
            facing = null;
        }

        /// <summary>
        /// Checks where they were really drawn against where they were meant to be, and corrects the direction if it's off
        /// (something else may be turning them).
        /// </summary>
        public void Check()
        {
            var all = Station + Shift;
            // if they've moved or turned since they were placed, that's the difference, and the direction is fine
            if (Yaw != drawnYaw || Real != drawnAt) return;
            if (!shifted || Go->DrawObject == null || ++settle < 2 || all.X * all.X + all.Z * all.Z < 0.5f) return;
            var p = Go->DrawObject->Position;
            var h = Real;
            float x = p.X - h.X, z = p.Z - h.Z;
            if (x * x + z * z < 0.25f) return;
            var off = MathF.IEEERemainder(MathF.Atan2(x, z) - MathF.Atan2(all.X, all.Z), MathF.Tau);
            if (Math.Abs(off) < 0.12f) return;
            Plugin.Log.Debug($"Commsphere battle: drawn {off:0.00} off, correcting");
            twist += off;
            Put();
        }

        public bool Drawn => Ch->IsWeaponDrawn;

        private CharacterBase* Body => Go->DrawObject != null && Go->DrawObject->GetObjectType() == ObjectType.CharacterBase ? (CharacterBase*)Go->DrawObject : null;

        /// <summary>A person, rather than a monster or a dummy.</summary>
        public bool Human => Body != null && Body->GetModelType() == CharacterBase.ModelType.Human;

        /// <summary>What the game calls this kind of creature in its files: m0025. Empty for people.</summary>
        public string Beast
        {
            get
            {
                if (beast != null) return beast;
                beast = "";
                if (!Human && Plugin.Dm.GetExcelSheet<Lumina.Excel.Sheets.ModelChara>().TryGetRow((uint)Math.Max(0, Ch->ModelContainer.ModelCharaId), out var m) && m.Type is 2 or 3 && m.Model != 0) beast = $"{(m.Type == 3 ? 'm' : 'd')}{m.Model:0000}";
                return beast;
            }
        }
        private string? beast;

        /// <summary>It never leaves the spot, or turns on it.</summary>
        public bool Rooted { get { if (rooted is { } r) return r; try { r = !Human && FoeMoves.Rooted(Ch->ModelContainer.ModelCharaId, Ch->NameId); } catch { r = false; } rooted = r; return r; } }
        private bool? rooted;

        /// <summary>The movement it goes about with, seen from others of its kind if they've been about.</summary>
        public ushort Gait => FoeMoves.Gait(Ch->ModelContainer.ModelCharaId);

        /// <summary>Its feet, if it has any, never touch the ground.</summary>
        public bool Floats { get { Size(); return !Human && (floats || FoeMoves.Flies(Ch->ModelContainer.ModelCharaId)); } }
        private bool floats, checkedFeet;

        /// <summary>Which of the game's bodies they have, as its files number them (0201 is a Midlander woman). 0 for anything that isn't a person.</summary>
        public ushort Build => Human ? ((FFXIVClientStructs.FFXIV.Client.Graphics.Scene.Human*)Go->DrawObject)->RaceSexId : (ushort)0;

        private bool armed;

        /// <summary>
        /// Weapon out, for people other than you. It's only how they're drawn here (their own game decides what everyone else sees);
        /// yours is drawn with the game's own command.
        /// </summary>
        public void Arm(bool on)
        {
            if (on == armed || on && (Drawn || !Human && !Beast.StartsWith('d') || !Free)) return;
            armed = on;
            if (on) Ch->Timeline.Flags3 |= 0x40; else Ch->Timeline.Flags3 &= 0xBF;
            if (on && still != 0) { still = BattleIdle; if (Holding == 0) Ch->Timeline.BaseOverride = still; }
            Play(on ? (ushort)1 : (ushort)2);
        }

        /// <summary>Where some of their bones are, measured from the body: whether they're really moving shows in these.</summary>
        public Vector3[] Bones()
        {
            var body = Body;
            if (body == null || body->Skeleton == null || body->Skeleton->PartialSkeletonCount == 0 || body->Skeleton->PartialSkeletons == null) return [];
            var pose = body->Skeleton->PartialSkeletons[0].GetHavokPose(0);
            if (pose == null || pose->ModelPose.Data == null || pose->ModelPose.Length is <= 0 or > 2000) return [];
            var step = Math.Max(1, pose->ModelPose.Length / 40);
            var at = new List<Vector3>();
            for (var i = 0; i < pose->ModelPose.Length; i += step) { var t = pose->ModelPose.Data[i].Translation; at.Add(new(t.X, t.Y, t.Z)); }
            return [.. at];
        }

        /// <summary>Where the hands are, measured from the body, so running and turning don't count.</summary>
        public bool Hands(out Vector3 right, out Vector3 left)
        {
            right = left = default;
            var body = Body;
            if (body == null || body->Skeleton == null || body->Skeleton->PartialSkeletonCount == 0 || body->Skeleton->PartialSkeletons == null) return false;
            var pose = body->Skeleton->PartialSkeletons[0].GetHavokPose(0);
            if (pose == null || pose->Skeleton == null || pose->ModelPose.Data == null || pose->Skeleton->Bones.Data == null) return false;
            var count = Math.Min(pose->ModelPose.Length, pose->Skeleton->Bones.Length);
            if (count is <= 0 or > 2000) return false;
            if (handsFor != (nint)pose->Skeleton)
            {
                handsFor = (nint)pose->Skeleton;
                handR = handL = -1;
                for (var i = 0; i < count; i++)
                {
                    var n = (byte*)((ulong)pose->Skeleton->Bones.Data[i].Name.StringAndFlag & ~1UL);
                    if (n == null || n[0] != 'j' || n[1] != '_' || n[2] != 't' || n[3] != 'e' || n[4] != '_' || n[6] != 0) continue;
                    if (n[5] == 'r') handR = i; else if (n[5] == 'l') handL = i;
                }
            }
            if (handR < 0 || handL < 0 || handR >= count || handL >= count) return false;
            var r = pose->ModelPose.Data[handR].Translation;
            var l = pose->ModelPose.Data[handL].Translation;
            right = new Vector3(r.X, r.Y, r.Z);
            left = new Vector3(l.X, l.Y, l.Z);
            return float.IsFinite(right.X + right.Y + right.Z + left.X + left.Y + left.Z);
        }

        /// <summary>
        /// How far the animation itself has taken them from where they're standing: up in a jump, forward in a dash. Taken from
        /// their hips, which a crouch or a flip hardly moves.
        /// </summary>
        public Vector3 Away
        {
            get
            {
                var body = Body;
                if (!Human || body->Skeleton == null || body->Skeleton->PartialSkeletonCount == 0 || body->Skeleton->PartialSkeletons == null) return Vector3.Zero;
                var pose = body->Skeleton->PartialSkeletons[0].GetHavokPose(0);
                if (pose == null || pose->Skeleton == null || pose->ModelPose.Data == null || pose->Skeleton->Bones.Data == null) return Vector3.Zero;
                var count = Math.Min(pose->ModelPose.Length, pose->Skeleton->Bones.Length);
                if (count is <= 0 or > 2000) return Vector3.Zero;
                if (hipsFor != (nint)pose->Skeleton)
                {
                    hipsFor = (nint)pose->Skeleton;
                    hips = -1;
                    for (var i = 0; i < count && hips < 0; i++)
                    {
                        var n = (byte*)((ulong)pose->Skeleton->Bones.Data[i].Name.StringAndFlag & ~1UL);
                        if (n != null && n[0] == 'j' && n[1] == '_' && n[2] == 'k' && n[3] == 'o' && n[4] == 's' && n[5] == 'i' && n[6] == 0) hips = i;
                    }
                }
                if (hips < 0 || hips >= count) return Vector3.Zero;
                var at = pose->ModelPose.Data[hips].Translation;
                var scale = body->Skeleton->Transform.Scale;
                float x = at.X * scale.X, y = Math.Max(0, at.Y * scale.Y - Tall * 0.6f), z = at.Z * scale.Z;
                if (!float.IsFinite(x + y + z) || Math.Abs(x) + y + Math.Abs(z) > 40) return Vector3.Zero;
                var far = MathF.Sqrt(x * x + z * z);
                var k = far < 0.5f ? 0 : (far - 0.5f) / far;        // a step or a lean isn't going anywhere
                var (sin, cos) = MathF.SinCos(Yaw);
                return new Vector3((x * cos + z * sin) * k, y, (z * cos - x * sin) * k);
            }
        }

        /// <summary>The head bone, measured from their feet; nothing for a thing without one.</summary>
        public Vector3? Crown
        {
            get
            {
                var body = Body;
                if (body == null || body->Skeleton == null || body->Skeleton->PartialSkeletonCount == 0 || body->Skeleton->PartialSkeletons == null) return null;
                var pose = body->Skeleton->PartialSkeletons[0].GetHavokPose(0);
                if (pose == null || pose->Skeleton == null || pose->ModelPose.Data == null || pose->Skeleton->Bones.Data == null) return null;
                var count = Math.Min(pose->ModelPose.Length, pose->Skeleton->Bones.Length);
                if (count is <= 0 or > 2000) return null;
                if (crownFor != (nint)pose->Skeleton)
                {
                    crownFor = (nint)pose->Skeleton;
                    crown = -1;
                    for (var i = 0; i < count && crown < 0; i++)
                    {
                        var n = (byte*)((ulong)pose->Skeleton->Bones.Data[i].Name.StringAndFlag & ~1UL);
                        if (n != null && n[0] == 'j' && n[1] == '_' && n[2] == 'k' && n[3] == 'a' && n[4] == 'o' && n[5] == 0) crown = i;
                    }
                }
                if (crown < 0 || crown >= count) return null;
                var at = pose->ModelPose.Data[crown].Translation;
                var scale = body->Skeleton->Transform.Scale;
                var p = new Vector3(at.X * scale.X, at.Y * scale.Y, at.Z * scale.Z);
                if (!float.IsFinite(p.X + p.Y + p.Z) || p.Length() > 40) return null;
                return Human ? p + new Vector3(0, 0.045f * Tall, 0) : p;       // the bone's at the jaw
            }
        }

        private nint crownFor;
        private int crown = -1;
        private nint hipsFor;
        private int hips = -1;

        private nint handsFor;
        private int handR = -1, handL = -1;

        /// <summary>Kept up each frame, since other people's facing keeps arriving from the game.</summary>
        public void Hold()
        {
            if (facing is { } f && Math.Abs(MathF.IEEERemainder(Yaw - f, MathF.Tau)) > 0.01f) Turn(f);
            if (pin is { } spot && Vector3.DistanceSquared(Home, spot) > 0.000001f) { Station = spot - Real; Put(); }     // they've wandered
            else if (shifted && Yaw != drawnYaw) Put();      // they turned by themselves, and where they're drawn turns with them
        }

        /// <summary>Free to turn on their own, without being turned back.</summary>
        public void Release() => facing = null;

        private void Turn(float yaw)
        {
            setting = true;
            try { Go->SetRotation(yaw); } finally { setting = false; }
            if (shifted) Put();       // where they're drawn goes by which way they face
        }

        public void Restore()
        {
            if (pin != null)
            {
                Pins.Remove(this);
                BattleTrace.Say($"stood still {id:X}: turns {turned}, moves {moved}, late {late}, walks {walked}, modes {modes}, mode {(Find(id) is { } x && x.Address == Address ? Ch->Mode : 0)}");
                if (faced) oldYaw = realYaw;
            }
            // the object may have gone, or its slot been reused, since
            if (Find(id) is not { } o || o.Address != Address) return;
            try
            {
                Even();
                Colour(Vector3.One);
                Station = Vector3.Zero;
                pin = null; still = 0;
                if (shifted) Move(Vector3.Zero);
                FaceAsBefore();
                var drawAgain = fell && (!Human || faded);
                Unpose();
                Appear();
                Arm(false);
                // a monster's death fades it right away, and that stays: it has to be drawn afresh to be seen again
                if (drawAgain) { Go->DisableDraw(); Go->EnableDraw(); }
            }
            catch (Exception e) { Plugin.Log.Warning(e, "Commsphere battle: couldn't put a character back"); }
        }
    }

    // ---------- the game's own characters, kept still ----------

    /// <summary>
    /// The real ones go on walking about and turning, and are drawn some way from where they really are, so a turn the game makes
    /// after they've been placed would swing them round for a frame. These catch it as it happens. Only what's drawn here.
    /// </summary>
    private static class Pins
    {
        private delegate void TurnFn(GameObj* o, float yaw);
        private delegate void MoveFn(GameObj* o, float x, float y, float z);
        private delegate void UpdateFn(GameObj* o);
        private static Dalamud.Hooking.Hook<TurnFn>? turn;
        private static Dalamud.Hooking.Hook<MoveFn>? move;
        private static readonly Dictionary<nint, Dalamud.Hooking.Hook<UpdateFn>> update = [];
        private static readonly Dictionary<nint, Actor> held = [];
        private static bool bad, busy;

        public static void Add(Actor a)
        {
            held[a.Address] = a;
            if (bad) return;
            try
            {
                turn ??= Plugin.Hooks.HookFromAddress<TurnFn>((nint)GameObj.Addresses.SetRotation.Value, OnTurn);
                move ??= Plugin.Hooks.HookFromAddress<MoveFn>((nint)GameObj.Addresses.SetPosition.Value, OnMove);
                turn.Enable(); move.Enable();
                // each kind of character has its own
                var at = (*(nint**)a.Address)[36];
                if (!update.TryGetValue(at, out var u))
                {
                    Dalamud.Hooking.Hook<UpdateFn>? own = null;
                    own = Plugin.Hooks.HookFromAddress<UpdateFn>(at, o => { own!.Original(o); After((nint)o, false); });
                    update[at] = u = own;
                }
                u.Enable();
            }
            catch (Exception e) { bad = true; Off(); Plugin.Log.Warning(e, "Commsphere battle: opponents may twitch while they wander"); }
        }

        public static void Remove(Actor a) { if (held.TryGetValue(a.Address, out var x) && x == a) held.Remove(a.Address); if (held.Count == 0) Off(); }
        public static void Clear() { held.Clear(); Off(); }

        /// <summary>Once more, as late as there is before the picture's drawn.</summary>
        public static void Last() { foreach (var a in held.Values.ToArray()) After(a.Address, false); }

        private static void OnTurn(GameObj* o, float yaw)
        {
            if (held.TryGetValue((nint)o, out var a)) yaw = a.Turning(yaw);
            turn!.Original(o, yaw);
        }

        private static void OnMove(GameObj* o, float x, float y, float z)
        {
            move!.Original(o, x, y, z);
            After((nint)o, true);
        }

        private static void After(nint o, bool atOnce)
        {
            if (busy || !held.TryGetValue(o, out var a)) return;
            busy = true;
            try { a.Moved(atOnce); }
            catch (Exception e) { held.Remove(o); Plugin.Log.Warning(e, "Commsphere battle: couldn't keep someone still"); }
            finally { busy = false; }
        }

        private static void Off()
        {
            try { turn?.Disable(); move?.Disable(); foreach (var u in update.Values) u.Disable(); } catch { }
        }

        public static void Dispose()
        {
            Clear();
            turn?.Dispose(); move?.Dispose(); foreach (var u in update.Values) u.Dispose();
            turn = null; move = null; update.Clear();
        }
    }

    private static readonly Dictionary<ushort, bool> walks = [];

    /// <summary>One of the game's animations for walking, running or turning on the spot.</summary>
    public static bool Walks(ushort timeline)
    {
        if (timeline == 0) return false;
        if (walks.TryGetValue(timeline, out var known)) return known;
        var key = Plugin.Dm.GetExcelSheet<Lumina.Excel.Sheets.ActionTimeline>().TryGetRow(timeline, out var row) ? row.Key.ExtractText() : "";
        var name = key[(key.LastIndexOf('/') + 1)..];
        return walks[timeline] = (key.StartsWith("normal/") || key.StartsWith("battle/")) && (name.Contains("move") || name.Contains("walk") || name.Contains("run") || name.Contains("turn"));
    }

    private static bool SimpleHeels
    {
        get { try { return Plugin.Pi.InstalledPlugins.Any(p => p.InternalName == "SimpleHeels" && p.IsLoaded); } catch { return false; } }
    }

    // ---------- a move, played out ----------

    // things that happen at a time, and things that run between two times (0 to 1)
    private sealed record Beat(double From, double To, Action<float> Do) { public bool Done; }
    private static readonly List<Beat> beats = [];
    private static DateTime beatStart;

    private static void On(double t, Action a) => beats.Add(new Beat(t, t, _ => a()));
    private static void During(double a, double b, Action<float> f) => beats.Add(new Beat(a, b, f));
    private static float Loud => Watching ? 0.4f : 1;
    private static double Clock => (DateTime.UtcNow - beatStart).TotalSeconds;

    /// <summary>Once this is so, but no sooner than t and no later than `most` after it.</summary>
    private static void When(double t, double most, Func<bool> so, Action then)
    {
        var done = false;
        beats.Add(new Beat(t, t + most, k => { if (done || k < 1 && !so()) return; done = true; then(); }));
    }

    private static float Smooth(float t) => t * t * (3 - 2 * t);

    private static (ushort Cast, ushort Go, ushort Hit) Animation(Move m, Fighter by)
    {
        var id = m.Action != 0 ? m.Action : m.Kind switch { MoveKind.White => CureAction, MoveKind.Black => FireAction, _ => m.Friendly ? CureAction : by.Me ? Opener() : 0 };
        // an emote instead: no cast, and nothing for the target
        if (id >= Commsphere.Move.Emote)
            return Plugin.Dm.GetExcelSheet<Lumina.Excel.Sheets.Emote>().TryGetRow(id - Commsphere.Move.Emote, out var e) && e.ActionTimeline.Count > 0 && Row(e.ActionTimeline[0].RowId) is > 0 and var em ? ((ushort)0, em, (ushort)0) : ((ushort)0, Swing, (ushort)0);
        if (id == 0 || !Plugin.Dm.GetExcelSheet<ActionRow>().TryGetRow(id, out var a)) return (0, Swing, Struck);
        ushort cast = 0;
        try { if (a.AnimationStart.RowId != 0) cast = Row(a.AnimationStart.Value.Name.RowId); } catch { }
        var go = Row((uint)a.AnimationEnd.RowId);
        return (cast, go == 0 ? Swing : go, Row(a.ActionTimelineHit.RowId));
        static ushort Row(uint r) => r is > 0 and < ushort.MaxValue ? (ushort)r : (ushort)0;
    }

    private static readonly HashSet<(string, ushort)> stiff = [], told_ = [];
    private static readonly ushort[] Plain = [Swing, 113, 114, 121, 124, 127];
    /// <summary>That movement, or if this creature turned out not to have it, the first plain attack it might.</summary>
    private static ushort Moving(Actor who, ushort go) => who.Beast == "" || !stiff.Contains((who.Beast, go)) ? go : Plain.FirstOrDefault(x => !stiff.Contains((who.Beast, x))) is > 0 and var x ? x : go;

    private static readonly Dictionary<ushort, ushort> loops = [];

    /// <summary>What's held after the start of a cast: the row after it, magic_blk_start then magic_blk_loop. 0 if it hasn't one.</summary>
    private static ushort LoopOf(ushort start)
    {
        if (loops.TryGetValue(start, out var had)) return had;
        ushort found = 0;
        try
        {
            var sheet = Plugin.Dm.GetExcelSheet<Lumina.Excel.Sheets.ActionTimeline>();
            if (sheet.TryGetRow(start, out var a) && a.Key.ExtractText() is var key && key.EndsWith("_start") && sheet.TryGetRow(start + 1u, out var b) && b.Key.ExtractText() == key[..^6] + "_loop") found = (ushort)(start + 1);
        }
        catch { }
        return loops[start] = found;
    }

    /// <summary>How far a move reaches, from the action it is: its range, and if it strikes all around you, how far out.</summary>
    private static (float Range, float Circle) Reach(Move m, Fighter by)
    {
        var id = m.Kind == MoveKind.Item ? 0 : m.Base != 0 ? m.Base : m.Kind == MoveKind.Attack && by.Me ? Opener() : m.Action;
        if (id == 0 || !Plugin.Dm.GetExcelSheet<ActionRow>().TryGetRow(id, out var a)) return (25, 0);
        return (a.Range > 0 ? a.Range : 25, a.Range == 0 && !a.CanTargetHostile && a.EffectRange is > 0 and <= 15 ? a.EffectRange : 0);
    }

    private static (uint Job, uint Action) opener;

    /// <summary>Your job's first weaponskill, so a plain attack is a real swing of your own weapon. 0 for jobs that have none.</summary>
    public static uint PlainAttack => Opener();

    private static uint Opener()
    {
        if (Plugin.Ot.LocalPlayer is not { } me) return 0;
        var job = me.ClassJob.RowId;
        if (opener.Job == job) return opener.Action;
        uint best = 0, level = uint.MaxValue, parent = 0;
        try
        {
            parent = me.ClassJob.Value.ClassJobParent.RowId;
            foreach (var a in Plugin.Dm.GetExcelSheet<ActionRow>())
            {
                if (!a.IsPlayerAction || a.ActionCategory.RowId != 3 || a.ClassJobLevel == 0 || a.ClassJobLevel >= level || a.AnimationEnd.RowId is 0 or > 60000) continue;
                if (a.ClassJob.RowId != job && a.ClassJob.RowId != parent) continue;
                (best, level) = (a.RowId, a.ClassJobLevel);
            }
        }
        catch (Exception e) { Plugin.Log.Debug("Commsphere battle: " + e.Message); }
        opener = (job, best);
        return best;
    }

    private static void Perform(Blow b)
    {
        Acting = b;
        To(Phase.Act);
        if (!Watching) Cast.Moved(b);
        beats.Clear();
        beatStart = DateTime.UtcNow;
        var me = Of(b.By);
        var it = Of(b.To);
        if (me == null || it == null) { On(0.4, () => { foreach (var x in b.Every) Connect(x, null, 0); }); On(1.4, EndMove); return; }
        var m = b.Move;

        if (m.Kind == MoveKind.Defend)
        {
            On(0.15, () => { me.Play(Guard); Connect(b, me, 0); });
            On(1.1, EndMove);
            return;
        }

        // somebody else's move is only known now
        if (me.Human && m.Kind != MoveKind.Item && m.Action is > 0 and < Commsphere.Move.Emote) me.Lend(m.Action);
        var (cast, go, hit) = m.Kind == MoveKind.Item ? ((ushort)0, me.Drawn ? (ushort)91 : (ushort)85, m.Hurts > 0 ? Struck : Animation(new Move("", MoveKind.White), b.By).Hit) : Animation(m, b.By);
        if (b.To != b.By && !me.Rooted) me.Face(it.Home);
        if (!m.Friendly) foreach (var x in b.Every) if (x.To != b.By && x.To.Up && Of(x.To) is { Rooted: false } h) h.Face(me.Home);
        // a beacon has no arm to swing: a plain attack of its is whatever else it does, only weaker
        if (me.Rooted && m.Kind == MoveKind.Attack && m.Action == 0 && b.By.Moves.FirstOrDefault(x => x is { Action: > 0, Friendly: false, Boosts: false }) is { } like) (cast, go, hit) = Animation(like, b.By);
        // whoever this calls up does the work
        if (Guests.For(m.Base) is { } guest && m.Kind != MoveKind.Item) { Call(b, me, it, guest, cast, go); return; }
        // what a gem's left their Ruins as has a look of its own
        if (Gems.Look(b.By, m) is var rite && rite != m.Action && m.Effects == 0)
        {
            m = m with { Action = rite };
            if (me.Human) me.Lend(rite);
            (cast, go, hit) = Animation(m, b.By);
        }
        // a dash of their own, just to be hard to pin down
        if (m.Evades && b.To == b.By && me.Human && m.Effects == 0 && JobMoves.Moves(m.Action) != JobMoves.Way.None)
        {
            var foes = Fight!.Side(!b.By.Ours).Where(x => x.Up).Select(Of).Where(a => a != null).Select(a => a!.Home).ToList();
            var from = foes.Count == 0 ? -new Vector3(MathF.Sin(me.Yaw), 0, MathF.Cos(me.Yaw)) : me.Home - foes.Aggregate(Vector3.Zero, (x, y) => x + y) / foes.Count;
            CameraCast(me, it, false, false);
            On(0.3, () => Connect(b, me, 0));
            On(Step(me, m.Action, from, 0.3) + 0.4, EndMove);
            return;
        }
        var many = b.Also.Count > 0;
        var gap = it.Home - me.Home;
        var far = new Vector2(gap.X, gap.Z).Length();
        var big = m.Weight == 2 || m.Kind == MoveKind.Overdrive;
        // borrowed effects bring their own timing: the blows land when they do
        var fx = m.Effects != 0 ? Animation(m with { Action = m.Effects }, b.By) : default;
        var emote = m.Action >= Commsphere.Move.Emote;
        var file = AnimationFile.For(fx.Go != 0 ? fx.Go : go, me.Index, me.Build, me.Beast);
        if (fx.Go != 0) hit = fx.Hit;
        if (!me.Human && !me.Rooted && fx.Go == 0 && Moving(me, go) is var better && better != go) { go = better; file = AnimationFile.For(go, me.Index, me.Build, me.Beast); }
        // an emote keeps its own time, however long it is, unless it's a short one that doesn't say and the effects do
        double lasts = 0;
        if (emote && me.Human && AnimationFile.For(go, me.Index, me.Build) is { } own)
        {
            lasts = Math.Min(own.Length, 40);
            if (fx.Go == 0 || file is not { Hits.Length: > 0 } || !own.Guess || own.Length > file.Length + 1) file = own;
        }
        // the ones that carry you: in at the target, or back away from it
        var way = m.Effects == 0 ? JobMoves.Moves(m.Action) : JobMoves.Way.None;
        var dash = way == JobMoves.Way.Dash && b.To != b.By;
        var afar = m.FromAfar && !dash;
        double began = 0;
        var od = m.Kind == MoveKind.Overdrive;
        taken = false;
        // as close as it has to be and no closer: arm's length for a swing, inside the circle for one that hits all around, and
        // for anything with a range, only until they're within it. One that carries them forward starts that much further back.
        var (range, circle) = Reach(m, b.By);
        var moves = b.By.Me ? Cfg.Lunges : lunges;
        var lunge = m.FromAfar || dash ? 0 : moves.GetValueOrDefault(b.By.Me ? go.ToString() : b.By.Name + go);
        var stop = far - it.Radius - (afar ? range : Math.Max(0.9f, circle - 0.5f) + lunge);
        // something thrown along a path of its own needs them exactly where that path ends, nearer or further
        var thrown = me.Human && !dash && file is { Room: > 0 } && b.To != b.By && !m.Friendly && far > 0.1f;
        var front = it.Radius * 0.5f;
        if (thrown) stop = far - front - file!.Room;
        // something that goes out to them and back, over and over, only needs a bit of space to be seen doing it
        var passes = me.Human && !dash && !thrown && file is { Homes: true, Hits.Length: > 1 } && b.To != b.By && !m.Friendly && far > 0.1f;
        if (passes) stop = far < 7 ? far - 9 : far > 14 ? far - 12 : 0;
        if (stop < 0) stop = thrown || passes || lunge > 0 && stop < -0.5f ? -Clear(me.Home, gap with { Y = 0 } / -far, -stop) : 0;
        var near = b.To == b.By || me.Rooted || Math.Abs(stop) <= 0.2f || m.Friendly && afar && stop > 40 || Math.Abs(gap.Y) >= 8 || far > 60;
        var there = near ? Vector3.Zero : gap with { Y = 0 } * (stop / far);
        var run = near ? 0 : dash ? Math.Clamp(stop / 38, 0.2, 0.42) : stop < 0 ? Math.Clamp(-stop / 11, 0.42, 0.8) : me.Floats ? Math.Clamp(stop / 6.5, 0.7, 2.6) : Math.Clamp(stop / 9, 0.4, 2.2);
        // and it lands when it gets there from wherever they ended up
        if (thrown && EffectPath.Hits(file!.Flight, Math.Min(far - (near ? 0 : stop) - front, file.Room) - 0.05f) is { Length: > 0 } lands) file = file with { Hits = lands };
        var had = me.Holding;
        (Vector3, Vector3)? rest = me.Hands(out var restR, out var restL) ? (restR, restL) : null;     // standing ready, before the run
        double t = 0.05;

        if (afar || b.To == b.By)
        {
            // from where they stand: gather it, let it go, and it lands on the target
            if (run > 0) { CameraRush(me, it, false, there); Run(); On(t, () => { if (od) Announce(me, it); else CameraCast(me, it, true, false); }); }
            else if (od) Announce(me, it);
            else CameraCast(me, it, big || cast != 0, false);
            if (cast != 0) Gather(t, t + 1.5);
            else if (big) On(t, () => me.Play(ChargeLoop));
            t += cast != 0 || big ? 1.5 : 0.3;
            On(t, () => { Swinging(); if (many) CameraAll(); else if (!od) CameraRelease(me, it); if (b.Outcome == Outcome.Critical) Flash = DateTime.UtcNow.AddSeconds(0.35); });
            if (!od && !many) Film(t, file is { Hits.Length: > 0 } ? file.Hits[^1] : 0);
            // a kindness shows its number with its last flourish; an attack with each blow
            var at = lasts > 0 && m.Friendly ? [file!.Hits[^1]] : m.Friendly || m.Kind == MoveKind.Item ? [Math.Clamp(file?.Peak ?? 0.45f, 0.3f, 2.5f)]
                : m.Hits > 0 || file is { Hits.Length: > 0 } ? new StrikeTiming { At = file?.Hits ?? [0.45f] }.Take(m.Hits) : [0.45f];
            StrikeAll(b, hit, at, t);
            if (od) Direct(b, me, it, t, at, Math.Max(file?.Length ?? 2, (float)lasts), thrown || passes);
            Keep(t, at[^1]);
            var stay = Math.Max(at[^1] + 0.9, 1.7);
            t += stay;
            // a long one plays right through, with whatever effects and sound it has
            When(t, Math.Clamp(Math.Max(file?.Length ?? 3, lasts) - stay, 0.2, 40), () => !Busy(), Return);
        }
        else
        {
            if (big) { if (od) Announce(me, it); else CameraCast(me, it, true, true); On(t, () => me.Play(ChargeLoop)); t += od ? 1.5 : 0.9; if (!od || run > 0) On(t, () => CameraRush(me, it, true, there)); }
            else CameraRush(me, it, false, there);
            if (dash) Dash(); else if (run > 0) Run();
            On(t + 0.01, () => { Swinging(); if (many) CameraAll(); else if (!od) CameraImpact(me, it); if (b.Outcome == Outcome.Critical) Flash = DateTime.UtcNow.AddSeconds(0.2); });
            var blows = file is { Hits.Length: > 0 } ? new StrikeTiming { At = file.Hits }.Take(m.Hits) : null;
            if (od) Direct(b, me, it, t, blows ?? [0.45f], Math.Max(file?.Length ?? 2, (float)lasts), thrown || passes);
            else if (!many) Film(t, file is { Hits.Length: > 0 } ? file.Hits[^1] : 0);
            if (blows != null) Keep(t, blows[^1]);
            var struck = t + (blows?[^1] ?? 0.45);
            t += Blows(b, me, it, go, hit, t + 0.01, rest, file);
            if (way == JobMoves.Way.Back && run > 0)
            {
                // the blow springs them back again, so there's nothing left to do afterwards
                During(struck + 0.05, struck + 0.45, k => me.Move(there * (1 - Smooth(k)) + new Vector3(0, 0.6f * MathF.Sin(MathF.PI * k), 0)));
                On(struck + 0.46, () => me.Move(Vector3.Zero));
                run = 0;
            }
            // the rest of the swing, its effects and its sound get to finish before the hop back, within reason
            When(t, Math.Max(1.5, lasts), () => !Busy(), Return);
        }

        // Something that flies doesn't go in a straight line: it lifts, swings out to one side and eases in, wings going
        void Drift(double from, Vector3 a, Vector3 z)
        {
            var way = z - a;
            var out_ = way.Length() < 0.1f ? Vector3.Zero : new Vector3(-way.Z, 0, way.X) / way.Length() * Math.Min(1.7f, way.Length() * 0.17f) * Side();
            On(from, () => me.Pose(me.Gait));
            During(from, from + run, k =>
            {
                var swell = MathF.Sin(MathF.PI * k);
                me.Move(a + way * Smooth(k) + out_ * swell + new Vector3(0, swell * (0.4f + 0.13f * MathF.Sin(k * (float)run * 5.5f)), 0));
            });
        }

        // The game's own dashes: there in a flash, and the big jumps come down as the blow lands
        void Dash()
        {
            if (run <= 0) return;
            var lands = file is { Hits.Length: > 0 } ? file.Hits[0] : 0.4;
            var from = t + (lands > 0.7 ? lands * 0.35 : 0.03);
            Slide(from, Math.Max(from + run, lands > 0.7 ? t + lands : 0));
        }

        // Raising their hands to cast is a short movement of its own, and then the game has them hold it for as long as the cast lasts.
        // Without the hold they'd be back to standing about before it goes off, and have to start all over again
        void Gather(double from, double to)
        {
            On(from, () => me.Play(cast, it));
            if (LoopOf(cast) is not (> 0 and var hold)) return;
            var held = false;
            var begun = false;
            var len = AnimationFile.For(cast, me.Index, me.Build)?.Length ?? 0;
            During(from + 0.1, to - 0.02, _ =>
            {
                if (held && me.Playing(hold)) return;
                var on = me.Playing(cast);
                begun |= on;
                // a moment before the end, so there's no gap for the ordinary stance to show through
                if (on && (len < 0.3f || Clock - from < len - 0.07)) return;
                if (!on && !begun && Clock - from < 0.5) return;       // still loading
                held = true;
                me.Play(hold, it);
            });
        }

        void Slide(double from, double to)
        {
            During(from, to, k => me.Move(there * Smooth(k)));
            On(to + 0.01, () => me.Move(there));
        }

        void Run()
        {
            if (me.Floats)
            {
                Drift(t, Vector3.Zero, there);
                t += run + 0.01;
                On(t, () => { me.Move(there); if (had != 0) me.Pose(had); else me.Unpose(); });
                t += 0.01;
                return;
            }
            if (stop < 0)
            {
                // too close for it: a leap back, still facing them
                var from = t;
                On(from, () => me.Play(Hop));
                During(from, from + run, k => me.Move(there * Smooth(k) + new Vector3(0, 1.1f * MathF.Sin(MathF.PI * k), 0)));
                On(from + run + 0.01, () => { me.Move(there); me.Play(Landed); });
                t += run + 0.35;
                return;
            }
            On(t, () => me.Pose(!me.Human ? me.Gait : me.Drawn ? BattleRun : Sprint));
            During(t, t + run, k => me.Move(there * k));
            t += run;
            On(t, () => { me.Move(there); if (had != 0) me.Pose(had); else me.Unpose(); });
            t += 0.01;
        }

        void Swinging()
        {
            began = Clock;
            if (!m.FromAfar && !dash && !thrown && !passes && me.Human && !m.Friendly && b.To != b.By) On(Clock + (file is { Hits.Length: > 0 } ? file.Hits[0] : 0.4), Learn);
            // An emote is held as a stance is, or the ordinary idle goes over it. If it sends something at a target it's told who; if
            // what it sends has a path of its own it isn't, since some of those lose what they're showing when there's one.
            if (emote && (fx.Go == 0 || file is { Homes: true } or { Room: > 0 }))
            {
                me.Pose(go, 0, file is { Room: > 0 } ? null : it);
                return;
            }
            if (fx.Go == 0) { me.Play(go, it); if (!me.Human && !me.Rooted && b.To != b.By) Watch(go, 0); return; }
            // the movement goes underneath, held as a stance is, and the other one's effects and sounds on top without its movement
            me.Pose(go);
            me.Play(fx.Go, it, false);
        }

        // Not every creature has every movement, and one without just stands there while the blow lands. So its bones are watched: if
        // nothing's stirred, it does one of its plain attacks instead, everything waits for that, and it's remembered for next time
        void Watch(ushort what, int tries)
        {
            var from = Clock;
            Vector3[]? was = null;
            float most = 0;
            var done = false;
            During(from, from + 0.75, _ =>
            {
                if (done) return;
                var now = me.Bones();
                if (now.Length == 0) return;
                if (was == null || was.Length != now.Length) { was = now; return; }
                for (var i = 0; i < now.Length; i++) most = Math.Max(most, Vector3.Distance(now[i], was[i]));
                if (most > 0.12f) { done = true; if (told_.Add((me.Beast, what))) Plugin.Log.Information($"Commsphere battle: {me.Beast} moves for {what}"); return; }
                var into = me.Playing(what);
                if (Clock - from < (into ? 0.35 : 0.6)) return;
                done = true;
                stiff.Add((me.Beast, what));
                var next = Moving(me, what);
                Plugin.Log.Information($"Commsphere battle: {me.Beast} has nothing for {what}{(into ? "" : ", it never began")}{(next == what ? "" : $": trying {next}")}, weapon {(me.Drawn ? "out" : "away")}");
                if (next == what || tries > 3) return;
                beatStart = beatStart.AddSeconds(Clock - from);
                (go, began) = (next, Clock);
                me.Play(next, it);
                On(Clock + 0.01, () => Watch(next, tries + 1));
            });
        }

        // The game can take a moment to load an animation before it starts, and everything here is timed from when it was asked for.
        // So once it's going, its own clock is what counts: if it's behind, everything still to come waits for it.
        void Keep(double from, float until)
        {
            if (fx.Go != 0 && lasts == 0) return;       // the timing isn't this animation's own
            (double At, float Into)? first = null;
            var unit = 0f;
            var told = false;
            During(from, from + until + 0.05, _ =>
            {
                if (began == 0 || me.Into(go) is not { } into) return;
                var now = Clock;
                if (first is not { } f || into < f.Into) { first = (now, into); return; }
                if (unit == 0)
                {
                    if (now - f.At < 0.12) return;
                    var rate = (into - f.Into) / (now - f.At);
                    if (rate is > 22 and < 38) unit = 30; else if (rate is > 0.75 and < 1.25) unit = 1;     // frames, or seconds
                    else { first = (now, into); return; }
                }
                var behind = now - began - into / unit;
                if (Math.Abs(behind) is < 0.025 or > 3) return;
                beatStart = beatStart.AddSeconds(behind);
                if (!told) { told = true; BattleTrace.Say($"{b.Move.Name} ({go}) started {behind:0.000} s after it was asked for"); }
            });
        }

        bool Busy() => lasts > 0 ? Clock - began < lasts - 0.1 : me.Playing(fx.Go != 0 ? fx.Go : go);

        // how far the animation itself has carried them forward by the time it lands, for next time
        void Learn()
        {
            if (!me.Hands(out var r, out var l)) return;
            var by = Math.Min(r.Z, l.Z) - 0.6f;
            by = by < 0.8f ? 0 : Math.Min(by, 12);
            var key = b.By.Me ? go.ToString() : b.By.Name + go;
            if (Math.Abs(by - moves.GetValueOrDefault(key)) < 0.4f) return;
            if (by == 0) moves.Remove(key); else moves[key] = by;
            BattleTrace.Say($"{b.Move.Name} ({go}) carries them {by:0.0} forward");
            if (b.By.Me) Plugin.Config.Save();
        }

        // a long one gets more than one view: around whoever's doing it as it builds, then both of them for the blow
        void Film(double from, float strike)
        {
            if (strike < 3.5f) return;
            var hits = file!.Hits;
            var last = 0.0;
            for (var i = 0; i < hits.Length; i++)
            {
                for (var at = last + 2.4; at < hits[i] - 2; at += 2.8) On(from + at, () => CameraCast(me, it, true, true));
                if (it != me && (i == 0 || hits[i] - hits[i - 1] > 1.5)) On(from + Math.Max(0.1, hits[i] - 0.9), () => CameraClash(me, it));
                last = hits[i];
            }
        }

        void Return()
        {
            var n = Clock;
            // some emotes never end by themselves
            if (emote || fx.Go != 0) { if (had != 0) me.Pose(had); else me.Settle(); }
            if (run > 0 && !me.Human)
            {
                // back the way it came: a flier drifts, anything else turns round and goes
                if (me.Floats) Drift(n, there, Vector3.Zero);
                else
                {
                    On(n, () => { me.Face(me.Home); me.Pose(me.Gait); });
                    During(n, n + run, k => me.Move(there * (1 - k)));
                }
                n += run + 0.01;
                On(n, () => { me.Move(Vector3.Zero); if (had != 0) me.Pose(had); else me.Unpose(); Ready(b.By); });
            }
            else if (run > 0)
            {
                me.Play(Hop);
                During(n, n + 0.42, k => me.Move(there * (1 - Smooth(k)) + new Vector3(0, 0.9f * MathF.Sin(MathF.PI * k), 0)));
                On(n + 0.43, () => { me.Move(Vector3.Zero); me.Play(Landed); });
                n += 0.43;
            }
            On(n + 0.35, Over);
        }

        void Over() => On(Clock + (b.Every.Any(x => x.Down) ? 1.6 : b.Every.Any(x => x.Outcome == Outcome.Miss) ? 0.25 : 0), () =>
        {
            foreach (var x in b.Every) if (x.To == b.By && x.Outcome == Outcome.Heal && me.Holding != 0) Stand(b.By, me);
            Ready(b.By);
            foreach (var x in b.Every) Ready(x.To);
            EndMove();
        });
    }

    /// <summary>How far they can go that way, up to this: no walls, and ground to stand on.</summary>
    private static float Clear(Vector3 from, Vector3 way, float want)
    {
        if (Solid(from + new Vector3(0, 1, 0), way, want + 0.6f) is { } wall) want = Math.Max(0, Math.Min(want, wall - 0.6f));
        for (; want > 0.5f; want -= 0.7f)
            if (Solid(from + way * want + new Vector3(0, 2.5f, 0), -Vector3.UnitY, 5) != null) return want;
        return 0;
    }

    private static readonly Dictionary<string, float> lunges = [];

    // what's been learned about other people's animations, this session
    private static readonly Dictionary<string, StrikeTiming> others = [];

    private static readonly Dictionary<uint, (int Hits, DateTime At)> seenAt = [];

    /// <summary>How many times a move of yours was seen to strike; 0 if it hasn't been watched yet.</summary>
    public static int Seen(uint action)
    {
        if (action == 0) action = Opener();
        var emote = action >= Commsphere.Move.Emote;
        ActionRow a = default;
        if (!emote && !Plugin.Dm.GetExcelSheet<ActionRow>().TryGetRow(action, out a)) return 0;
        if (seenAt.TryGetValue(action, out var had) && (DateTime.UtcNow - had.At).TotalSeconds < 10) return had.Hits;     // asked for every row, every frame
        var me = Plugin.Ot.LocalPlayer;
        var timeline = !emote ? (ushort)a.AnimationEnd.RowId : Plugin.Dm.GetExcelSheet<Lumina.Excel.Sheets.Emote>().TryGetRow(action - Commsphere.Move.Emote, out var e) && e.ActionTimeline.Count > 0 ? (ushort)e.ActionTimeline[0].RowId : (ushort)0;
        var hits = me == null ? 0 : AnimationFile.For(timeline, me.ObjectIndex, new Actor(me.Address, me.GameObjectId).Build)?.Hits.Length ?? 0;
        if (!emote && hits == 0 && Cfg.Swings.TryGetValue(((uint)a.AnimationEnd.RowId).ToString(), out var k)) hits = k.At.Length;
        seenAt[action] = (hits, DateTime.UtcNow);
        return hits;
    }

    /// <summary>
    /// A swing up close: every blow in the animation lands as it connects. The first time an animation is used it's watched and
    /// answered as it goes; after that its timing is known, and it's still watched, so a changed animation is picked up.
    /// Returns how long to stay there.
    /// </summary>
    private static double Blows(Blow b, Actor me, Actor it, ushort go, ushort hit, double t, (Vector3, Vector3)? rest, AnimationTimes? file)
    {
        // its own file says exactly when each blow lands
        if (file is { Hits.Length: > 0 })
        {
            var when = new StrikeTiming { At = file.Hits }.Take(b.Move.Hits);
            StrikeAll(b, hit, when, t);
            return Math.Clamp(Math.Max(file.Free, when[^1] + 0.35), 0.7, 40);
        }
        var name = b.By.Me ? go.ToString() : b.By.Name + go;
        var known = (b.By.Me ? Cfg.Swings : others).GetValueOrDefault(name);
        if (!me.Human) known = new StrikeTiming { At = [0.32f], Power = [1], End = 1 };
        var eye = new StrikeFinder { Rest = rest };
        double stay;
        if (known is { At.Length: > 0 } || b.Move.Hits > 0)
        {
            var at = (known ?? new StrikeTiming()).Take(b.Move.Hits);
            StrikeAll(b, hit, at, t);
            stay = Math.Clamp(Math.Max(known?.End ?? 1, at[^1] + 0.35), 0.7, 3.5);
            During(t, t + stay + 0.15, _ => { if (me.Hands(out var r, out var l)) eye.Add((float)((DateTime.UtcNow - beatStart).TotalSeconds - t), r, l); });
        }
        else
        {
            stay = 1.7;
            var seen = 0;
            void Landed() { seen++; foreach (var x in b.Every) if (seen == 1) Connect(x, Of(x.To), hit); else if (x.Outcome != Outcome.Miss && Of(x.To) is { } h) Touch(x, h, hit, 0, seen, seen + 1); }
            During(t, t + stay, _ => { if (me.Hands(out var r, out var l) && eye.Add((float)((DateTime.UtcNow - beatStart).TotalSeconds - t), r, l)) Landed(); });
            On(t + 0.8, () => { if (seen == 0) Landed(); });
        }
        On(t + stay + 0.12, () =>
        {
            if (eye.Samples < 12) return;
            var found = eye.Result();
            if (found.At.Length == 0) return;
            Plugin.Log.Information($"Commsphere battle: {b.Move.Name} strikes {found.At.Length} times, at {string.Join(", ", found.At.Select(x => x.ToString("0.00")))}, over by {found.End:0.00}{(found.Back > 0 ? $", back into stance at {found.Back:0.00}" : "")}");
            (b.By.Me ? Cfg.Swings : others)[name] = found;
            if (b.By.Me && known?.At.Length != found.At.Length) Plugin.Config.Save();
        });
        return stay + 0.05;
    }

    /// <summary>The same blows on everyone it's for.</summary>
    private static void StrikeAll(Blow b, ushort hit, float[] at, double t)
    {
        foreach (var x in b.Every)
            if (Of(x.To) is { } a) Strikes(x, a, hit, at, t);
            else On(t + at[^1], () => Connect(x, null, hit));
    }

    /// <summary>The one that's heard, when several are hit at once: the first it didn't miss.</summary>
    private static bool Loudest(Blow b) => Acting is not { Also.Count: > 0 } all || (all.Every.FirstOrDefault(x => x.Outcome != Outcome.Miss) ?? all) == b;

    /// <summary>Lands each blow at its time. The damage is shared between them and taken off with the last.</summary>
    private static void Strikes(Blow b, Actor it, ushort hit, float[] at, double t)
    {
        // a miss is a miss once; they're already moving as the first swing comes
        if (b.Outcome == Outcome.Miss) { On(t + Math.Max(0, at[0] - 0.12), () => Connect(b, it, hit)); return; }
        if (b.Outcome is Outcome.Heal or Outcome.Defend) { On(t + at[0], () => Connect(b, it, hit)); return; }
        var parts = StrikeFinder.Split(b.Amount, at.Length);
        for (var i = 0; i < at.Length; i++)
        {
            var k = i;
            if (k < at.Length - 1) On(t + at[k], () => Touch(b, it, hit, parts[k], k, at.Length));
            else On(t + at[k], () => Connect(b, it, hit, parts[k], k, at.Length));
        }
    }

    private static void Show() { foreach (var a in actors.Values) Show(a); }

    /// <summary>
    /// What's on somebody that shows in the way they look and stand, as in FFX: quicker or slower on their feet, stock still, red with
    /// rage. Provoked or threatened they flush red or go dark as it takes, and then look themselves again.
    /// </summary>
    private static void Show(Actor a)
    {
        var f = actors.FirstOrDefault(x => x.Value == a).Key;
        if (f == null) return;
        a.Pace(!f.Up ? 1 : f.Has(Ail.Threaten) ? 0 : f.Has(Ail.Haste) ? 1.7f : f.Has(Ail.Slow) ? 0.45f : 1);
        var tone = f.Up && f.Has(Ail.Berserk) ? new Vector3(1.5f, 0.42f, 0.38f) : Vector3.One;
        foreach (var m in Marks)
        {
            if (m.On != f || m.What is not (Ail.Provoke or Ail.Threaten)) continue;
            var t = (float)(DateTime.UtcNow - m.At).TotalSeconds;
            var k = Math.Clamp(t / 0.3f, 0, 1) * Math.Clamp((2.2f - t) / 0.7f, 0, 1);
            tone = Vector3.Lerp(tone, m.What == Ail.Provoke ? new Vector3(1.7f, 0.30f, 0.24f) : new Vector3(0.26f, 0.17f, 0.32f), k);
        }
        a.Colour(tone);
    }

    /// <summary>One blow of several, before the last.</summary>
    private static void Touch(Blow b, Actor it, ushort hit, int amount, int index, int count)
    {
        if (Fight == null) return;
        Pops.Add(new Pop(b.To, amount > 0 ? amount.ToString() : "", b.Outcome, false, DateTime.UtcNow, b.Move.Spell, index, count, Ward(b)));
        if (Loudest(b)) Sfx.PlayBuiltIn(b.Outcome == Outcome.Critical ? "critical" : "hit", (b.Outcome == Outcome.Graze ? 0.5f : 0.85f) * Loud);
        it.Play(hit);
        if (it.Holding == 0) it.Play(b.To.Defending ? Guard : Flinch);
    }

    private static void Connect(Blow b, Actor? it, ushort hit, int part = -1, int index = 0, int count = 1)
    {
        if (Fight == null) return;
        var low = b.To.Low;
        var out_ = !b.To.Up;
        var ward = Ward(b);
        var wore = Fight.Field.ToDictionary(f => f, f => f.On.Keys.ToHashSet());
        Fight.Land(b);
        foreach (var (f, before) in wore) foreach (var s in f.On.Keys) if (!before.Contains(s)) Marks.Add(new Mark(f, s, DateTime.UtcNow));
        // turned to stone, an enemy goes to pieces where it stands
        if (b.Down && !b.To.Ours && b.Move.Fx?.Has("pet") == true && b.Outcome == Outcome.Hit) { Marks.Add(new Mark(b.To, null, DateTime.UtcNow)); it?.Shatter(); }
        var text = b.Outcome switch { Outcome.Miss => "MISS", Outcome.Defend => "", Outcome.Heal when b.Amount == 0 && b.Gain > 0 => b.Gain.ToString(), _ => (part >= 0 ? part : b.Amount).ToString() };
        if (text != "") Pops.Add(new Pop(b.To, text, b.Outcome, b.Overkill, DateTime.UtcNow, b.Move.Spell, index, count, ward));
        if (b.Outcome is Outcome.Hit or Outcome.Graze or Outcome.Critical && Loudest(b)) Sfx.PlayBuiltIn(b.Outcome == Outcome.Critical || b.Overkill || b.Move.Kind == MoveKind.Overdrive ? "critical" : "hit", (b.Outcome == Outcome.Graze ? 0.55f : 1) * Loud);
        if (!b.Part) Tell(b);
        if (it == null) return;
        switch (b.Outcome)
        {
            case Outcome.Miss:
            {
                if (Loudest(b)) Sfx.PlayBuiltIn("miss", Loud);
                var away = Of(b.By) is { } by ? it.Home - (by.Home + by.Shift) : Vector3.UnitZ;
                away.Y = 0;
                away = away.LengthSquared() < 0.001f ? Vector3.UnitZ : Vector3.Normalize(away);
                var t0 = (DateTime.UtcNow - beatStart).TotalSeconds;
                // someone who's dashing about dodges with the dash
                if (b.To.Evasive && it.Human && JobMoves.Moves(b.To.Dash) != JobMoves.Way.None) { Step(it, b.To.Dash, away, t0); break; }
                if (it.Human && !low)
                {
                    // they spring back out of reach, land, and jog up to their place again
                    var back = away * 2.1f;
                    var had = it.Holding;
                    it.Play(Hop);
                    During(t0, t0 + 0.34, k => it.Move(back * Smooth(k) + new Vector3(0, 0.55f * MathF.Sin(MathF.PI * k), 0)));
                    On(t0 + 0.35, () => { it.Move(back); it.Play(Landed); });
                    On(t0 + 0.72, () => it.Pose(it.Drawn ? (ushort)50 : (ushort)22));
                    During(t0 + 0.72, t0 + 1.16, k => it.Move(back * (1 - k)));
                    On(t0 + 1.17, () => { it.Move(Vector3.Zero); if (had != 0) it.Pose(had); else it.Unpose(); });
                }
                else
                {
                    // a dummy or a monster has no leap to use, so it sways aside
                    During(t0, t0 + 0.18, k => it.Move(away * 1.1f * Smooth(k)));
                    During(t0 + 0.5, t0 + 0.8, k => it.Move(away * 1.1f * (1 - Smooth(k))));
                    On(t0 + 0.81, () => it.Move(Vector3.Zero));
                }
                break;
            }
            case Outcome.Defend:
                if (b.To != b.By && hit != 0 && hit != Struck) it.Play(hit);
                break;
            case Outcome.Heal:
                // on yourself it would cut your own animation short, so that waits until it's over
                if (b.To == b.By) break;
                if (hit != Struck) it.Play(hit);      // the plain one is a flinch
                if (out_ || low && !b.To.Low) Stand(b.To, it);
                break;
            default:
                it.Play(hit);
                if (b.Down) it.Pose(Fallen, Fall);
                else if (!low && b.To.Low && it.Human) it.Pose(Winded, WindedStart);
                else if (!b.To.Low || !it.Human) it.Play(b.To.Defending ? Guard : Flinch);
                break;
        }
    }

    /// <summary>
    /// Their own dash, once, on the spot and facing whoever it is: they're drawn where they stand all the way through. Says when
    /// it's over.
    /// </summary>
    private static double Step(Actor a, uint action, Vector3 away, double t)
    {
        var go = Animation(new Move("", MoveKind.Special) { Action = action }, new Fighter()).Go;
        away.Y = 0;
        away = away.LengthSquared() < 0.001f ? Vector3.UnitZ : Vector3.Normalize(away);
        var lasts = Math.Clamp(AnimationFile.For(go, a.Index, a.Build)?.Length ?? 0.9f, 0.6f, 1.4f);
        On(t, () => { a.Face(a.Home - away * 5); a.Play(go); });
        return t + lasts;
    }

    /// <summary>The line in your chat: what was tried, what came of it, and the rolls.</summary>
    private static void Tell(Blow b)
    {
        if (b.Also.Count > 0)
        {
            string One(Blow x) => x.To.Name + " " + x.Outcome switch
            {
                Outcome.Defend => "",
                Outcome.Heal => $"{x.Amount} HP back",
                Outcome.Miss => "miss",
                _ => $"{x.Amount}{(x.Outcome == Outcome.Critical ? " critical" : x.Outcome == Outcome.Graze ? " graze" : "")}{(x.Overkill ? ", Overkill!" : "")}{(x.Down ? ", knocked out" : "")}",
            };
            var what = b.Outcome != Outcome.Defend ? "" : b.Move.Evades ? " (much harder to hit until their next turn)" : $" ({b.Result})";
            if (!Watching) Plugin.Chat.Print(Disguise.Of($"[Commsphere] {b.By.Name} uses {b.Move.Name}{what}: {string.Join("; ", b.Every.Select(x => One(x).Trim()))}."));
            return;
        }
        var rolls = b.RollA == 0 || b.Move.Spell && b.Outcome != Outcome.Critical ? "" : $" ({b.RollA}+{b.By.Stats.Accuracy + 6} vs {b.RollB}+{b.To.Stats.Evasion + (b.To.Evasive ? Fighter.Nimble : 0)})";
        var line = b.Outcome switch
        {
            Outcome.Defend when b.Move.Evades => $"{b.By.Name} uses {b.Move.Name}{(b.To == b.By ? "" : " on " + b.To.Name)}: much harder to hit until their next turn.",
            Outcome.Defend when b.Move.Kind == MoveKind.Defend => $"{b.By.Name} defends.",
            Outcome.Defend => $"{b.By.Name} uses {b.Move.Name}{(b.To == b.By ? "" : " on " + b.To.Name)}: {b.Result}{(b.Move.Fx?.Has("scn") == true ? $", {b.To.Hp}/{b.To.MaxHp} HP and {b.To.Mp}/{b.To.MaxMp} MP" : "")}.",
            Outcome.Heal => $"{b.By.Name} uses {b.Move.Name} on {(b.To == b.By ? "themself" : b.To.Name)}: {(b.Move.Wakes > 0 ? "back on their feet" : b.Gain > 0 && b.Amount > 0 ? $"{b.Amount} HP and {b.Gain} MP back" : b.Gain > 0 ? $"{b.Gain} MP back" : $"{b.Amount} HP back")}.",
            Outcome.Miss => $"{b.By.Name} tries {b.Move.Name} on {b.To.Name}: miss{rolls}.",
            _ => $"{b.By.Name} tries {b.Move.Name} on {b.To.Name}: {(b.Outcome == Outcome.Critical ? "critical, " : b.Outcome == Outcome.Graze ? "a graze, " : "")}{b.Amount} damage{rolls}.{(b.Overkill ? " Overkill!" : "")}{(b.Down ? $" {b.To.Name} is knocked out." : "")}",
        };
        if (!Watching) Plugin.Chat.Print(Disguise.Of("[Commsphere] " + line));
    }

    private static void Stand(Fighter f, Actor a)
    {
        if (f.Low) a.Pose(Winded, WindedStart);
        else a.Unpose();
    }

    private static void EndMove()
    {
        if (Fight == null || Acting is not { } b) return;
        Fight.Next(b.Move);
        Welcome();
        var ticks = Fight.Ticks.ToList();
        var wait = 0.0;
        foreach (var t in ticks)
        {
            var it = Of(t.Who);
            var heals = t.What == Ail.Regen;
            if (t.Amount > 0) Pops.Add(new Pop(t.Who, t.Amount.ToString(), heals ? Outcome.Heal : Outcome.Hit, false, DateTime.UtcNow, true));
            else Pops.Add(new Pop(t.Who, t.What == Ail.Sleep ? "ASLEEP" : "STOPPED", Outcome.Miss, false, DateTime.UtcNow, false));
            wait = Math.Max(wait, t.Down ? 1.6 : heals ? 0.2 : 0.8);
            if (t.Down) it?.Pose(Fallen, Fall);
            else if (!heals && t.Amount > 0 && it?.Holding == 0) it.Play(Flinch);
            if (!Watching && !heals) Plugin.Chat.Print(Disguise.Of("[Commsphere] " + (t.Amount == 0 ? $"{t.Who.Name} {(t.What == Ail.Sleep ? "is asleep" : "can't move")}." : $"{t.Who.Name} takes {t.Amount} from {(t.What == Ail.Counter ? "the counterattack" : t.What == Ail.Doom ? "it all" : "poison")}{(t.Down ? " and is knocked out" : "")}.")));
        }
        void Go()
        {
            if (Fight == null) return;
            Acting = null;
            if (!Watching && !Fight.Over) Cast.Between(Fight);
            if (Fight.Over) Finish(); else NextTurn();
        }
        if (wait == 0) Go(); else On(Clock + wait, Go);
    }

    /// <summary>Whoever's just come in takes their place in the line, or waits behind it.</summary>
    private static void Welcome()
    {
        foreach (var f in Fight!.Entered.ToList())
        {
            if (!Watching) Plugin.Chat.Print(Disguise.Of($"[Commsphere] {(f.Me ? "You join" : f.Name + " joins")} the battle{(f.Benched ? ", and will be called in" : "")}."));
            if (f.Benched) continue;
            if (Of(f) is { Holding: not 0 } a) a.Unpose();
            LineUp(!f.Me);
        }
        Fight.Entered.Clear();
    }

    // ---------- three at a time ----------

    /// <summary>Calling someone in, their answer, or thinking better of it.</summary>
    public enum Say { Ask, Yes, No, Never }

    /// <summary>Who's been asked to switch in and hasn't answered. The turn waits for them.</summary>
    public static Fighter? Calling { get; private set; }

    /// <summary>It's you who's being called in.</summary>
    public static bool Called => Calling?.Me == true;

    /// <summary>You asked, and can still take it back.</summary>
    public static bool CanUncall => Calling != null && Fight?.Now?.Me == true;

    public static void AnswerCall(bool yes)
    {
        if (Fight?.Now is { } from && Calling is { Me: true } me) Duel.Speak(me, from, yes ? Say.Yes : Say.No);
    }

    public static void Uncall()
    {
        if (CanUncall) Duel.Speak(Fight!.Now!, Calling!, Say.Never);
    }

    /// <summary>
    /// Any of those, once the server has it in order. Nothing's done before then, not even for whoever said it: taking it back and
    /// saying yes can cross, and everyone has to agree which came first.
    /// </summary>
    private static void Said(Fighter by, Fighter? to, Say what)
    {
        if (Fight?.Now is not { } turn || to == null) return;
        switch (what)
        {
            case Say.Ask when by == turn && to.Benched && to.Up && !to.Gone:
                Calling = to;
                if (Now != Phase.Theirs) { Unpick(); To(Phase.Theirs); }
                if (to.Me) Sfx.Request(Sfx.Kind.Open);
                break;
            case Say.Ask when by == turn:                   // they'd just gone
                NextTurn();
                break;
            case Say.Yes when by == Calling:
                Trade(by);
                break;
            case Say.No when by == Calling:
                if (!Watching) Plugin.Chat.Print(Disguise.Of($"[Commsphere] {by.Name} stays back."));
                NextTurn();
                break;
            case Say.Never when by == turn && Calling != null:
                NextTurn();
                break;
        }
    }

    /// <summary>The one whose turn it is steps back, and the one they called takes the turn.</summary>
    private static void Trade(Fighter come)
    {
        if (Fight?.Now is not { } go || !Fight.Switch(come)) return;
        Calling = null;
        Unpick();
        Acting = null;
        To(Phase.Act);
        beats.Clear();
        beatStart = DateTime.UtcNow;
        Sfx.Request(Sfx.Kind.Confirm);
        if (!Watching) Plugin.Chat.Print(Disguise.Of($"[Commsphere] {come.Name} switches in for {go.Name}."));
        if (!go.Me && Of(go) is { } old) { old.Restore(); actors.Remove(go); }
        // their place in the line goes with the turn. You're never moved, so if it's you coming in, the line forms up around you;
        // and if you're the one stepping back, whoever's in for you stands just ahead
        LineUp(!come.Me, go.Me ? come : null);
        On(0.9, NextTurn);
    }

    private static void NextTurn()
    {
        Unpick();
        Calling = null;
        if (Watching) { To(Phase.Theirs); return; }
        To(Online && !Duel.Runs(Fight!.Now) ? Fight!.Now!.Me ? Phase.Pick : Phase.Theirs : Fight!.Now!.Ours || !Cfg.TheirsAuto ? Phase.Pick : Phase.Theirs);
        CameraField();
        if (Now == Phase.Pick) Sfx.Request(Sfx.Kind.Open);
    }

    /// <summary>Something another player did, when it's their turn.</summary>
    private static void Heed(Fighter by, DuelMove d)
    {
        if (d.Left != 0) { Went(by); return; }
        if (d.Move.Kind == MoveKind.Switch) { Said(by, Watching ? Spectate.Target(d) : Duel.Target(d), (Say)d.O); return; }
        if (Fight!.Now != by || (Watching ? Spectate.Target(d) : Duel.Target(d)) is not { } to)
        {
            if (Watching) { Stop(); return; }
            Plugin.Log.Warning($"Commsphere battle: got {by.Name}'s {d.M} (number {d.N}) on {Fight.Now?.Name}'s turn");
            Plugin.Chat.Print("[Commsphere] The battle got out of step with the others and was called off.");
            Stop();
            return;
        }
        Perform(Fight.Receive(d, to, Watching ? Spectate.At : Duel.At));
    }

    /// <summary>Another player fled or dropped out: they go down as gone, and it carries on without them.</summary>
    private static void Went(Fighter f)
    {
        if (f.Me) { Plugin.Chat.Print("[Commsphere] You dropped out of the battle."); Stop(); return; }
        // whoever was playing one of a quest's own has gone: it carries on without them
        if (f.Stands)
        {
            (f.Player, f.Stands) = (false, false);
            if (Fight!.Now == f) NextTurn();
            return;
        }
        if (!Watching) Plugin.Chat.Print(Disguise.Of($"[Commsphere] {f.Name} fled."));
        var theirs = Fight!.Now == f || Calling == f;
        if (theirs) Calling = null;
        var aimed = PickedTarget == f;
        RunOff(f);
        if (Fight.Leave(f)) { Finish(); return; }
        // and if they were playing the NPCs, somebody else is now
        if (theirs || aimed || Now == Phase.Theirs && Duel.Runs(Fight.Now)) NextTurn();
    }

    /// <summary>An enemy that's had enough. It's out of it, and if it was the last the battle's won.</summary>
    internal static void Desert(Fighter f, bool say)
    {
        if (Fight == null || f.Gone) return;
        if (say) Plugin.Chat.Print(Disguise.Of($"[Commsphere] {f.Name} gets away."));
        RunOff(f);
        Fight.Leave(f);
    }

    /// <summary>Somebody turning and running for it, and the way they went.</summary>
    private sealed record Runner(Actor Who, Vector3 Way, DateTime At);
    private static readonly List<Runner> runners = [];

    /// <summary>They turn, run and are gone from the line, as in FFX. Nobody who's left lies there as if they'd been beaten.</summary>
    private static void RunOff(Fighter f)
    {
        if (Of(f) is not { } a) return;
        actors.Remove(f);
        var foes = Fight!.Side(!f.Ours).Where(x => x.Up).Select(Of).Where(x => x != null).Select(x => x!.Home).ToList();
        var way = foes.Count == 0 ? -new Vector3(MathF.Sin(a.Yaw), 0, MathF.Cos(a.Yaw)) : a.Home - foes.Aggregate(Vector3.Zero, (x, y) => x + y) / foes.Count;
        way.Y = 0;
        if (!f.Up || f.Benched || !a.Human || way.LengthSquared() < 0.01f) { a.Restore(); return; }
        way = Vector3.Normalize(way);
        a.Unpose();
        a.Face(a.Home + way * 10);
        a.Pose(a.Drawn ? BattleRun : Sprint);
        runners.Add(new Runner(a, way, DateTime.UtcNow));
    }

    /// <summary>Every frame: a few strides, fading as they go, and then they're back to being wherever they really are.</summary>
    private static void Running()
    {
        foreach (var r in runners.ToArray())
        {
            var k = (float)(DateTime.UtcNow - r.At).TotalSeconds / 1.3f;
            if (Find(r.Who.Id) is not { } o || o.Address != r.Who.Address) { runners.Remove(r); continue; }
            if (k >= 1) { runners.Remove(r); r.Who.Restore(); continue; }
            r.Who.Hold();
            r.Who.Move(r.Way * k * 8.5f);
            r.Who.Fade(1 - Math.Clamp((k - 0.45f) / 0.5f, 0, 1));
        }
    }

    private static void Finish()
    {
        var won = Fight!.Won;
        Spoils = !won || Watching || Fight.All.Any(f => f is { Me: true, Stands: true }) ? [] : Cast.Spoils(Fight) ?? (Wild || Loot.Worth(Fight) ? Loot.Take(Fight) : []);
        To(won ? Phase.Won : Phase.Lost);
        beats.Clear();
        beatStart = DateTime.UtcNow;
        if (won || Watching)
            foreach (var f in Fight!.Side(won).Where(f => f.Up))
            {
                if (Of(f) is not { Human: true } a) continue;
                a.Prepare(f.Win);
                // the game may have put it away since; the pose is done with it in hand
                if (f.Win is >= Commsphere.Move.Emote and < WinPoses.Class || a.Drawn) continue;
                if (!f.Me) a.Arm(true); else { drewMine = true; RpTag.Send("/battlemode on"); }
            }
        if (Watching)
        {
            On(PoseAt, () => Celebrate(won));
            return;
        }
        if (won)
        {
            On(PoseAt, () =>
            {
                Celebrate(true);
                BattleMusic.Victory(Theme());
                CameraWin();
            });
        }
        else
        {
            On(0.7, BattleMusic.Defeat);
            On(0.9, CameraLose);
        }
    }

    /// <summary>
    /// Which victory theme it is: one of those your side have picked, at random. Everyone works it out from the battle itself, so
    /// it's the same one for all of you. 0 if nobody's picked any.
    /// </summary>
    private static (int Song, bool Mine) Theme()
    {
        if (Fight == null) return default;
        if (!Online) return (Cfg.VictorySong, true);
        var picks = Fight.All.Where(f => f is { Player: true, Gone: false } && f.Ours == Fight.All.FirstOrDefault(x => x.Me)?.Ours && f.Song > 0).ToList();
        if (picks.Count == 0) return (0, true);
        var one = Duel.InOrder(picks)[Number("theme" + Duel.State?.Id) % picks.Count];
        return (one.Song, one.Me);
    }

    private static void Celebrate(bool side)
    {
        foreach (var f in Fight!.Side(side).Where(f => f.Up)) if (Of(f) is { } a) { a.Unpose(); a.Celebrate(f.Win); }
    }

    private static bool readied;

    /// <summary>
    /// Everything borrowed from another class is found at the start.
    /// </summary>
    private static void Readying()
    {
        if (readied) return;
        readied = true;
        foreach (var f in Fight!.All)
            if (Of(f) is { Human: true } a)
                foreach (var m in f.Moves) if (m.Action is > 0 and < Commsphere.Move.Emote) a.Lend(m.Action);
    }

    /// <summary>Something being shown to you outside a battle, and how far your hands have moved since it started.</summary>
    private sealed class Trial
    {
        public required Actor Who;
        public uint Win, Action;
        public DateTime At, End = DateTime.MaxValue;
        public ushort Playing;
        public Vector3 Low = new(99), High = new(-99);
    }

    private static Trial? trying;

    /// <summary>A victory pose, or one of your moves, on you right now to see it. Only on your screen. False if it can't be had.</summary>
    public static bool Try(uint win, uint action = 0)
    {
        if (Fight != null || Plugin.Ot.LocalPlayer is not { } me) return false;
        trying?.Who.Unpose();
        trying = null;
        var a = new Actor(me.Address, me.GameObjectId);
        var t = new Trial { Who = a, Win = win, Action = action, At = DateTime.UtcNow.AddSeconds(0.35) };
        if (action != 0) { if (!a.Lend(action)) return false; }
        else if (!a.Prepare(win)) return false;
        // these are done weapon in hand, so it comes out first, as it does for the real thing
        if (!a.Drawn && (action != 0 ? action : win) is var what && (what < Commsphere.Move.Emote || what >= WinPoses.Class))
        {
            if (!outToTry) RpTag.Send("/battlemode on");
            outToTry = true;
            t.At = DateTime.UtcNow.AddSeconds(1.3);
        }
        trying = t;
        return true;
    }

    private static bool outToTry;

    /// <summary>The weapon goes away again after a try, if it was only out for that. A battle that's begun keeps it.</summary>
    private static void TriedOut()
    {
        if (!outToTry || trying != null) return;
        outToTry = false;
        if (Fight != null) { drewMine = true; return; }
        if (Plugin.Cs.IsLoggedIn && !Plugin.Cond[ConditionFlag.InCombat]) RpTag.Send("/battlemode off");
    }

    private static void Trying()
    {
        if (Fight != null) WinPoses.Hold();
        WinPoses.Tick();
        TriedOut();
        if (trying is not { } t) return;
        if (Fight != null || Find(t.Who.Id) is not { } o || o.Address != t.Who.Address) { trying = null; return; }
        var now = DateTime.UtcNow;
        if (t.End == DateTime.MaxValue)
        {
            if (now < t.At) return;
            if (t.Action == 0) { t.Who.Celebrate(t.Win); t.Playing = t.Who.Won; }
            else
            {
                t.Playing = Animation(new Move("", MoveKind.Skill) { Action = t.Action }, new Fighter()).Go;
                if (t.Action >= Commsphere.Move.Emote) t.Who.Pose(t.Playing); else t.Who.Play(t.Playing);
            }
            t.End = now.AddSeconds(Math.Clamp(AnimationFile.For(t.Playing, t.Who.Index, t.Who.Build)?.Length ?? 4, 1.5, 12));
        }
        else if (now > t.End)
        {
            // what the game was asked for is no proof: whether they moved is
            var far = t.High.X < t.Low.X ? 0 : Vector3.Distance(t.High, t.Low);
            Plugin.Log.Information($"Commsphere battle: tried {(t.Action != 0 ? t.Action : t.Win)} (animation {t.Playing}) with c{t.Who.Build:0000}: weapon {(t.Who.Drawn ? "out" : "away")}, hands moved over {far:0.00} yalms{(far < 0.25f ? ", so it didn't show" : "")}");
            t.Who.Unpose();
            trying = null;
        }
        else if (t.Who.Hands(out var r, out var l)) { t.Low = Vector3.Min(t.Low, r); t.High = Vector3.Max(t.High, r); }
    }

    // ---------- every frame ----------

    private static Vector3 lastSpot;

    /// <summary>A movement key is down (and you're not typing).</summary>
    private static bool Walking
    {
        get
        {
            if (Held.Still) return false;          // you aren't going anywhere
            try { return !Dalamud.Bindings.ImGui.ImGui.GetIO().WantTextInput && !BattleScreen.Typing && MoveKeys.Any(k => Plugin.Keys[k]); }
            catch { return false; }
        }
    }

    private static DateTime escSeen = DateTime.MinValue;
    private static bool escOurs;

    /// <summary>Esc backs out of a battle menu, and the game doesn't hear it. At the first menu, or while you're typing, it's the game's as usual.</summary>
    private static void Escape()
    {
        const Dalamud.Game.ClientState.Keys.VirtualKey esc = Dalamud.Game.ClientState.Keys.VirtualKey.ESCAPE;
        try
        {
            if (!Plugin.Keys[esc]) return;
            var fresh = (DateTime.UtcNow - escSeen).TotalSeconds > 0.2;      // holding it isn't pressing it again
            escSeen = DateTime.UtcNow;
            if (fresh) escOurs = !Dalamud.Bindings.ImGui.ImGui.GetIO().WantTextInput && !BattleScreen.Typing && UI.BattleHud.Back();
            if (escOurs) Plugin.Keys[esc] = false;
        }
        catch { }
    }

    private static readonly Dalamud.Game.ClientState.Keys.VirtualKey[] MoveKeys =
        [Dalamud.Game.ClientState.Keys.VirtualKey.W, Dalamud.Game.ClientState.Keys.VirtualKey.A, Dalamud.Game.ClientState.Keys.VirtualKey.S, Dalamud.Game.ClientState.Keys.VirtualKey.D, Dalamud.Game.ClientState.Keys.VirtualKey.SPACE];

    private static void Play()
    {
        var t = (DateTime.UtcNow - beatStart).TotalSeconds;
        foreach (var b in beats.ToArray())
        {
            if (b.Done || t < b.From || Fight == null) continue;
            if (t >= b.To) b.Done = true;
            b.Do(b.To <= b.From ? 1 : (float)Math.Clamp((t - b.From) / (b.To - b.From), 0, 1));
        }
    }

    /// <summary>Every frame of a battle you're only watching.</summary>
    private static void Look()
    {
        if (!Plugin.Cs.IsLoggedIn || Plugin.Ot.LocalPlayer == null || Plugin.Cs.TerritoryType != zone || Plugin.Cond[ConditionFlag.BetweenAreas] || Plugin.Cond[ConditionFlag.BoundByDuty]) { Stop(); return; }
        Play();
        if (Fight == null) return;
        foreach (var a in actors.Values) { a.Check(); a.Hold(); a.Lead(); a.Stand(); a.Vanish(); }
        Running();
        Attend();
        Show();
        Pops.RemoveAll(p => (DateTime.UtcNow - p.At).TotalSeconds > 1.6); Marks.RemoveAll(m => (DateTime.UtcNow - m.At).TotalSeconds > 2.4);
        if (!opened) { opened = true; LineUp(); }
        Weapons();
        if (Now == Phase.Glass && Age > 0.7) To(Phase.Theirs);
        if (Now is Phase.Won or Phase.Lost && Age > 6) { Stop(); return; }
        if (Now != Phase.Theirs || Spectate.Next() is not { } said) return;
        if (said.Move.Left == 2) { Spectate.Arrived(said.Move); return; }
        if (said.By == null) { Stop(); return; }
        Heed(said.By, said.Move);
    }

    public static void Tick()
    {
        try { Trying(); } catch (Exception e) { trying = null; Plugin.Log.Warning(e, "Commsphere battle: trying a victory pose"); }
        if (Fight == null) return;
        if (Watching) { try { Look(); } catch (Exception e) { Plugin.Log.Error(e, "Commsphere battle nearby"); Stop(); } return; }
        try
        {
            if (!Plugin.Cs.IsLoggedIn || Plugin.Ot.LocalPlayer is not { } me || Plugin.Cs.TerritoryType != zone || Plugin.Cond[ConditionFlag.InCombat] ||
                Plugin.Cond[ConditionFlag.BetweenAreas] || Plugin.Cond[ConditionFlag.Mounted] || !Online && Fight.All.Any(f => Find(f.ObjectId) == null))
            {
                if (Plugin.Cs.IsLoggedIn) Plugin.Chat.Print("[Commsphere] The fight was called off.");
                Stop();
                return;
            }

            // walking ends a held pose, so you're never stuck kneeling
            var moved = Vector3.DistanceSquared(me.Position, lastSpot) > 0.0004f || Walking;
            lastSpot = me.Position;
            if (moved && (Now is Phase.Pick or Phase.Write or Phase.Theirs) && Fight.All.FirstOrDefault(f => f.Me) is { } mine && Of(mine) is { Holding: not 0 } ma) ma.Unpose();

            Escape();
            Play();
            if (Fight == null) return;
            foreach (var a in actors.Values)
            {
                a.Check();
                // you can turn and walk while it isn't anybody's move
                if (a.Address == me.Address && Now is not (Phase.Act or Phase.Glass)) a.Release();
                a.Hold();
                a.Lead();
                a.Stand();
                a.Vanish();
                Show(a);
            }
            Pops.RemoveAll(p => (DateTime.UtcNow - p.At).TotalSeconds > 1.6); Marks.RemoveAll(m => (DateTime.UtcNow - m.At).TotalSeconds > 2.4);
            Running();
            Held.Tick();
            Attend();
            CameraTick();
            Posing();
            if (DateTime.UtcNow >= musicAt) { musicAt = DateTime.MaxValue; BattleMusic.Battle(); }
            Readying();
            if (Now == Phase.Glass && Age > 0.6 && !opened) { opened = true; LineUp(); CameraOpen(); if (midway) Poses(); }
            if (Now != Phase.Glass || Age > 0.6) Weapons();
            if (Now != Phase.Glass || Age > 0.6) BattleScreen.Tick();     // after the shatter has its picture of the screen

            if (Online) Duel.Arrivals();
            if (Now is not (Phase.Pick or Phase.Write)) turnOf = null; else if (turnOf != Fight.Now) (turnOf, turnAt) = (Fight.Now, DateTime.UtcNow);
            Hurry();
            if (Online && (Now is Phase.Pick or Phase.Write || Now == Phase.Theirs && Duel.Runs(Fight.Now)) && Duel.Gone() is { } gone) Went(gone);
            if (Fight == null) return;

            switch (Now)
            {
                case Phase.Glass when Age > (Cfg.Glass ? 2.9 : 0.4):
                    // whoever's still hurt from the last one looks it
                    foreach (var f in Fight.Field.Where(f => f.Low)) if (Of(f) is { Human: true, Holding: 0 } hurt) hurt.Pose(Winded, WindedStart);
                    NextTurn();
                    break;
                case Phase.Write when DateTime.UtcNow >= fireAt && (!Online || Duel.Settled) && Picked is { } m && PickedTarget is { } to:
                    if (Fight.Now is { Me: true, Stands: true } part && posts.Count > 0) Roles.Wrote(part.Role, m.Name, string.Join(" ", posts));
                    var blow = Fight.Roll(m, to, string.Join("\n", posts));
                    Unpick();
                    if (Online) Duel.Sent(blow); else Spectate.Sent(blow);
                    Perform(blow);
                    break;
                case Phase.Theirs when Online && !Duel.Runs(Fight.Now):
                    if (Duel.Next() is { } said) Heed(said.By, said.Move);
                    break;
                case Phase.Theirs when Age > 1.1 && (!Online || Duel.Settled):
                    var (mv, tgt) = Fight.Choose();
                    var theirs = Fight.Roll(mv, tgt);
                    if (Online) Duel.Sent(theirs); else Spectate.Sent(theirs);
                    Perform(theirs);
                    break;
            }
        }
        catch (Exception e)
        {
            Plugin.Log.Error(e, "Commsphere battle stopped");
            Plugin.Chat.Print("[Commsphere] The fight hit a problem and was called off. Details are in /xllog.");
            Stop();
        }
    }

    // ---------- the battle line ----------

    /// <summary>Turns someone to face the other side, ready.</summary>
    private static void Ready(Fighter f)
    {
        if (Fight == null || !f.Up || Of(f) is not { } a) return;
        var foes = Fight.Side(!f.Ours).Where(x => x.Up).Select(Of).Where(x => x != null).Select(x => x!.Home).ToList();
        if (foes.Count > 0) a.Face(foes.OrderBy(p => Vector3.DistanceSquared(p, a.Home)).First());
    }

    private static Vector3 lineTo;                       // the way your side's line faces
    private static int layout;                           // which of the other side's formations this battle has

    /// <summary>The same number from the same battle on everyone's screen.</summary>
    private static int Number(string id) => id.Aggregate(17, (h, c) => unchecked(h * 31 + c)) & 0x7FFFFFF;

    // As in FFX: your three always stand the same way, well apart with the middle one a step back, and enemies have several
    // ways to stand, at different distances rather than in a row. Across and away, the most central first
    private static readonly (float X, float Z)[][][] Layouts =
    [
        [[(0, 0)], [(-0.5f, 0.3f)], [(0.5f, 0.3f)]],
        [[(-0.6f, 0), (0.6f, 0)], [(-0.6f, 0), (0.6f, 0.8f)], [(0.6f, 0), (-0.6f, 0.8f)]],
        [[(0, 0.9f), (-0.8f, 0), (0.8f, 0)], [(0, 0), (-0.9f, 0.8f), (0.9f, 0.8f)], [(0, 0.5f), (-1.1f, 0), (1, 1.1f)], [(0, 0.5f), (1.1f, 0), (-1, 1.1f)]],
        [[(-0.55f, 0), (0.55f, 0), (-1.2f, 0.95f), (1.2f, 0.95f)], [(-0.6f, 0.95f), (0.6f, 0.95f), (-1.3f, 0), (1.3f, 0)], [(0, 0), (0, 1.5f), (-1.1f, 0.75f), (1.1f, 0.75f)], [(-0.6f, 0), (0.6f, 0.2f), (-0.5f, 1.05f), (0.8f, 1.25f)]],
        [[(0, 0), (-1.1f, 0.15f), (1.1f, 0.15f), (-0.6f, 1.1f), (0.6f, 1.1f)], [(0, 1), (-0.6f, 0), (0.6f, 0), (-1.3f, 0.9f), (1.3f, 0.9f)], [(0, 0.7f), (-1, 0), (1, 0), (-0.95f, 1.4f), (0.95f, 1.4f)]],
    ];

    /// <summary>
    /// Everyone in their places, the same on every screen: whoever started it in the middle, next to join on the left, then the
    /// right, and the other side across from them. Where it all stands goes by where you are, since you're never moved.
    /// </summary>
    /// <param name="keep">Where the line was before, rather than from where you're standing now.</param>
    /// <param name="forward">Someone who'd be standing on top of you.</param>
    private static void LineUp(bool keep = false, Fighter? forward = null)
    {
        if (Fight == null) return;
        var mine = Fight.Field.FirstOrDefault(f => f.Me) ?? Fight.Field.FirstOrDefault(f => f.Ours && Of(f) != null);     // from outside, whoever's battle it is
        if (mine == null || Of(mine) is not { } me) return;
        var foes = Fight.Side(false).OrderByDescending(f => f.Boss).ThenBy(f => f.Place).ToList();
        var here = foes.Select(Of).Where(a => a != null).Select(a => a!).ToList();
        if (here.Count == 0) return;
        if (!keep || lineTo == default)
        {
            var d = here.Select(a => a.Real).Aggregate((x, y) => x + y) / here.Count - me.Real;
            d.Y = 0;
            lineTo = d.LengthSquared() < 0.3f ? new Vector3(MathF.Sin(me.Yaw), 0, MathF.Cos(me.Yaw)) : Vector3.Normalize(d);
        }

        // as far apart as the biggest of them need
        var spots = Layout(foes.Count, layout);
        var wide = foes.Select(f => Of(f)?.Wide ?? 0.5f).ToArray();
        var unit = Spread(spots, wide);
        var gap = 6f + Math.Min(4, wide.Max() * 0.5f);

        // everyone who isn't you, the other side first, and somewhere that has room for them
        var who = foes.Select((f, i) => (A: Of(f), Foe: i, Place: 0, More: 0f))
            .Concat(Fight.Side(true).Where(f => f != mine && !f.Me).Select(f => (A: Of(f), Foe: -1, f.Place, More: f == forward ? 1.6f : 0))).Where(x => x.A != null).ToArray();
        var ground = new Ground(Solid);
        var began = System.Diagnostics.Stopwatch.StartNew();
        var (way, at) = ground.Choose(me.Real, lineTo, (to, near) =>
        {
            var mid = me.Real - Ours(mine.Place, to);
            return who.Select(x => mid + (x.Foe >= 0 ? Theirs(x.Foe, to, near) : Ours(x.Place, to) * near + to * x.More + Ours(mine.Place, to) * (1 - near))).ToArray();
        }, who.Select(x => new Ground.Body(x.A!.Wide, x.A.Tall)).ToArray(), !keep);
        lineTo = way;
        for (var i = 0; i < who.Length; i++)
        {
            var a = who[i].A!;
            // nowhere at all takes them: as close in front as there's ground, rather than in a wall or left where they were
            var spot = at[i] ?? Enumerable.Range(1, 5).Select(k => ground.Walk(me.Real, me.Real + lineTo * (6.5f - k) + Right(lineTo) * (i % 2 == 0 ? i : -i) * 0.8f)).FirstOrDefault(p => p != null);
            if (spot is not { } to) { if (Vector3.Distance(a.Real, me.Real) <= 20) continue; to = me.Real + lineTo * 2.5f; }
            a.Station = to - a.Real;
            a.Move(Vector3.Zero);
        }
        if (at.Any(p => p == null) || began.ElapsedMilliseconds > 15) Plugin.Log.Information($"Commsphere battle: {at.Count(p => p != null)} of {at.Length} places had room, found in {began.ElapsedMilliseconds} ms");
        // everyone but you is held there, other players too: when they turned to a friend to heal them, the turn swung them round to the
        // far side of the line, and anyone shuffling about would put it out of shape
        foreach (var f in Fight.Field) if (!f.Me && Of(f) is { } a) a.Pin();
        foreach (var f in Fight.Field) Ready(f);

        static Vector3 Ours(int place, Vector3 to) { var (x, z) = Rank(place); return Right(to) * x + to * z; }
        // their left is your right
        Vector3 Theirs(int i, Vector3 to, float near) => to * (gap * near + wide[i] + spots[i].Z * unit * near) - Right(to) * spots[i].X * unit * Math.Max(near, 0.8f);

        static Vector3 Right(Vector3 facing) => new(-facing.Z, 0, facing.X);
    }

    /// <summary>One of your side's places: how far to the right of the middle, and how far ahead.</summary>
    public static (float X, float Z) Rank(int place)
    {
        var at = place % 2 == 1 ? -(place + 1) / 2 : place / 2;
        return (at * 3.2f, at % 2 == 0 ? -0.9f : 0);
    }

    public static (float X, float Z)[] Layout(int count, int which)
    {
        if (count == 0) return [];
        if (count <= Layouts.Length) { var all = Layouts[count - 1]; return all[which % all.Length]; }
        // more than that stand in rows of four
        return Enumerable.Range(0, count).Select(i => (X: i % 4 * 0.9f - Math.Min(3, count - 1 - i / 4 * 4) * 0.45f + i / 4 % 2 * 0.2f, Z: i / 4 * 0.95f)).ToArray();
    }

    /// <summary>How many yalms a layout's unit is, so nobody's inside anybody.</summary>
    public static float Spread((float X, float Z)[] spots, float[] wide)
    {
        var unit = 3f;
        for (var i = 0; i < spots.Length; i++)
            for (var j = 0; j < i; j++)
                unit = Math.Max(unit, (wide[i] + wide[j] + 0.8f) / Math.Max(0.1f, new Vector2(spots[i].X - spots[j].X, spots[i].Z + wide[i] / unit - spots[j].Z - wide[j] / unit).Length()));
        return Math.Min(unit, 14);
    }

    // ---------- weapons ----------

    private static bool drewMine;
    private static DateTime nextDraw = DateTime.MinValue;

    /// <summary>
    /// Everyone's weapon comes out. Yours with the game's own /battlemode, so people around you see it as well; it's drawn again
    /// if the game puts it away while you're writing.
    /// </summary>
    private static void Weapons()
    {
        if (DateTime.UtcNow < nextDraw || Fight == null || Now is not (Phase.Glass or Phase.Pick or Phase.Write or Phase.Theirs)) return;
        nextDraw = DateTime.UtcNow.AddSeconds(2.5);
        foreach (var f in Fight.Field)
        {
            if (Of(f) is not { } a || a.Holding != 0) continue;
            if (!f.Me) a.Arm(true);
            else if (!a.Drawn) { drewMine = true; RpTag.Send("/battlemode on"); }
        }
    }

    private static void Sheathe()
    {
        nextDraw = DateTime.MinValue;
        if (!drewMine) return;
        drewMine = false;
        if (Plugin.Cs.IsLoggedIn && !Plugin.Cond[ConditionFlag.InCombat]) RpTag.Send("/battlemode off");
    }

    // ---------- the camera ----------

    // How FFX films a battle, from going through its boss fights second by second: a still, wide view of the field while
    // you choose, that now and then changes to another; hard cuts, never a glide, when somebody acts; a low view up at whoever
    // is casting, against the sky; then a cut to the target from behind them, from the caster's side or from high above as it
    // lands; run-ups from behind the runner or side on; big moves get a close look first. Which one you get is chance, and
    // never the same one twice running.

    /// <summary>One set-up: what it looks at (followed as it moves), from which way round, how high, how far, and a slow drift.</summary>
    private sealed record Shot(string Name, Func<Vector3> Focus, float H, float V, float D, float TurnBy = 0, float RiseBy = 0, float BackBy = 0);

    private static bool camSaved, opened;
    private static bool taken;                       // you've moved the camera yourself since this move began
    private static float camH, camV, camD;           // where you had it
    private static float lastH, lastV;               // where we left it, to notice you turning it yourself
    private static Shot? shot;
    private static DateTime shotAt;
    private static string lastShot = "";
    private static int fieldFor;                     // turns the present view of the field has left
    private static Vector3? pivot;
    private static float lift, liftWant;
    private static Vector3 look;                     // what it's really pointed at: the focus, followed smoothly. NaN straight after a cut
    private static float near;                       // how far back it's really got to, with whatever's in the way
    private static double tight;                     // for how long that's been much too close
    private static DateTime freeSince, rescued;
    private static readonly Vector3 Nowhere = new(float.NaN);

    private static FFXIVClientStructs.FFXIV.Client.Game.Camera* Cam => CameraManager.Instance() == null ? null : CameraManager.Instance()->Camera;

    // the game's camera always circles you; this lets it circle any spot instead
    private delegate void PivotFn(FFXIVClientStructs.FFXIV.Client.Game.Camera* cam, GameObj* who, Vector3* at, byte swap);
    private static Dalamud.Hooking.Hook<PivotFn>? pivotHook;
    private static bool pivotBad;

    private static void PivotOver(FFXIVClientStructs.FFXIV.Client.Game.Camera* cam, GameObj* who, Vector3* at, byte swap)
    {
        pivotHook!.Original(cam, who, at, swap);
        Pins.Last();
        if (pivot is not { } p || at == null || pivotBad || cam != Cam) return;
        // if what came back isn't near the person it's about, this isn't the function it used to be: leave it alone
        if (who != null && Vector3.Distance(*at, new Vector3(who->Position.X, who->Position.Y, who->Position.Z)) > 12) { pivotBad = true; return; }
        *at = p;
    }

    private static void CameraSave()
    {
        camSaved = false; shot = null; pivot = null; lastShot = ""; fieldFor = 0;
        if (!Cfg.Camera || Cam == null) return;
        camH = Cam->DirH; camV = Cam->DirV; camD = Cam->Distance;
        camSaved = true;
        if (pivotBad) return;
        try
        {
            pivotHook ??= Plugin.Hooks.HookFromAddress<PivotFn>((*(nint**)Cam)[16], PivotOver);
            pivotHook.Enable();
        }
        catch (Exception e) { pivotBad = true; Plugin.Log.Warning(e, "Commsphere battle: the camera will stay on you"); }
    }

    public static void Dispose() { Stop(); if (trying is { } t && Find(t.Who.Id) is { } o && o.Address == t.Who.Address) t.Who.Unpose(); trying = null; WinPoses.Dispose(); Pins.Dispose(); Held.Dispose(); pivotHook?.Dispose(); pivotHook = null; }

    private static float Side() => Random.Shared.Next(2) == 0 ? 1 : -1;
    private static bool Chance(int inHundred) => Random.Shared.Next(100) < inHundred;
    private static Vector3 Chest(Actor a) => a.Home + a.Shift + a.Away + new Vector3(0, a.Tall * 0.62f, 0);
    private static float Line(Vector3 from, Vector3 to) => MathF.Atan2(to.X - from.X, to.Z - from.Z);
    private static float Flat(Vector3 a, Vector3 b) => new Vector2(a.X - b.X, a.Z - b.Z).Length();

    private static List<Figure> Bodies() => Fight == null ? [] : Fight.All.Select((f, i) => (f, i)).Where(x => x.f.Up && !x.f.Benched && Of(x.f) != null).Select(x => ToBody(x.i, Of(x.f)!)).ToList();
    private static Figure ToBody(int i, Actor a) => new(i, a.Home + a.Shift + a.Away, a.Tall, a.Wide);

    private static float? Solid(Vector3 from, Vector3 way, float dist)
    {
        try { return FFXIVClientStructs.FFXIV.Common.Component.BGCollision.BGCollisionModule.RaycastMaterialFilter(from, way, out var h, dist) ? Vector3.Distance(from, new Vector3(h.Point.X, h.Point.Y, h.Point.Z)) : null; }
        catch { return null; }
    }

    /// <summary>Nothing solid between the camera and there.</summary>
    internal static bool InSight(Vector3 at)
    {
        try
        {
            if (Cam == null) return true;
            var o = Cam->CameraBase.SceneCamera.Object.Position;
            var from = new Vector3(o.X, o.Y, o.Z);
            var way = at - from;
            var d = way.Length();
            return d < 0.5f || Solid(from, way / d, d - 0.3f) == null;
        }
        catch { return true; }
    }

    internal static float? SolidAt(Vector3 from, Vector3 way, float dist) => Solid(from, way, dist);

    private static bool Cut(Actor[] about, params Shot[] any) => Cut(about, null, Vector3.Zero, any);
    private static bool inOrder;                     // the first good one, rather than any

    /// <summary>
    /// Cuts to one of these at random, not the last one used. Each is checked first (see <see cref="BattleView"/>), for where
    /// they stand now, for how it'll have drifted, and if someone's about to run, for the way there and where they'll end up.
    /// </summary>
    private static bool Cut(Actor[] about, Actor? runs, Vector3 there, params Shot[] any)
    {
        if (!camSaved || pivotBad || Cam == null || Fight == null) return false;
        var screen = Dalamud.Bindings.ImGui.ImGui.GetMainViewport().Size;
        var view = new BattleView(Solid, Math.Clamp(Cam->FoV, 0.4f, 1.3f), screen.X / Math.Max(1, screen.Y));
        var most = Math.Min(Cam->MaxDistance, 18f);
        var was = runs?.Shift ?? Vector3.Zero;
        foreach (var s in (inOrder ? any.OrderBy(x => x.Name == lastShot) : any.OrderBy(x => (x.Name == lastShot ? 1f : 0) + Random.Shared.NextSingle() * 0.99f)))
        {
            float v = s.V, d = Math.Clamp(s.D, Cam->MinDistance, most);
            var good = true;
            try
            {
                for (var round = 0; round < 2 && good; round++)        // twice: raising it for one place can upset another
                    foreach (var k in runs == null ? [0f] : new[] { 0f, 0.5f, 1f })
                        foreach (var t in s.TurnBy == 0 && s.BackBy <= 0 ? [0f] : new[] { 0f, 2f })
                        {
                            if (runs != null) runs.Shift = runs.OnGround(was with { Y = 0 } + there * k);
                            var all = Bodies();
                            var seen = all.Where(b => Fight.All[b.Id] is var f && about.Any(a => Of(f)?.Address == a.Address)).ToList();
                            if (view.Settle(s.Focus(), s.H + s.TurnBy * t, v, d + Math.Max(0, s.BackBy) * t, most, seen, all) is not { } fix) { good = false; break; }
                            v = fix.V; d = Math.Max(d, fix.D - Math.Max(0, s.BackBy) * t);
                        }
            }
            finally { if (runs != null) runs.Shift = was; }
            if (!good) continue;
            // a push in stops where it was checked
            Show(s with { V = v, D = d - (s.BackBy < 0 ? s.BackBy * 2.2f : 0) });
            return true;
        }
        // Nothing fits as it was meant, which is how it goes indoors and up against a cliff. So the same views again, turned to
        // wherever there's room and from closer in
        foreach (var s in any)
        {
            if (view.Find(s.Focus(), s.H, s.V, Math.Clamp(s.D, Cam->MinDistance, most), Math.Max(1.6f, Cam->MinDistance), Seen(), Bodies()) is not { } fix) continue;
            if (runs != null)
            {
                bool still;
                try { runs.Shift = runs.OnGround(was with { Y = 0 } + there); still = view.Good(s.Focus(), fix.H, fix.V, fix.D, Seen(), Bodies(), true) == BattleView.Verdict.Yes; }
                finally { runs.Shift = was; }
                if (!still) continue;
            }
            Show(s with { H = fix.H, V = fix.V, D = fix.D, TurnBy = s.TurnBy * 0.4f, RiseBy = 0, BackBy = Math.Min(0, s.BackBy) * 0.5f });
            return true;
        }
        return false;

        List<Figure> Seen() => Bodies().Where(b => Fight!.All[b.Id] is var f && about.Any(a => Of(f)?.Address == a.Address)).ToList();
    }

    private static void Show(Shot s)
    {
        shot = s;
        shotAt = DateTime.UtcNow;
        lastShot = s.Name;
        lift = liftWant = 0;
        look = Nowhere;
        near = float.NaN;
        tight = 0;
        Film();
    }

    /// <summary>It's only just cut to something, and another straight away would be a flicker.</summary>
    private static bool Recent => shot != null && (DateTime.UtcNow - shotAt).TotalSeconds < 0.8;

    /// <summary>Whoever's gathering a move: up at them from low in front, from the side, or over their shoulder.</summary>
    private static void CameraCast(Actor by, Actor to, bool slow, bool always)
    {
        if (!always && !Chance(slow ? 90 : 65)) return;
        var line = by.Address == to.Address ? by.Yaw : Line(by.Home, to.Home);
        float q = Side(), tall = by.Tall;
        var low = new Shot("low", () => Chest(by), line + q * 0.55f, 0.10f, 1.6f + tall * 1.05f, q * 0.06f);
        var front = new Shot("front", () => Chest(by), line + q * 0.3f, 0, 1.4f + tall * 1.0f, -q * 0.05f);
        var side = new Shot("profile", () => Chest(by), line + q * 1.25f, 0, 1.9f + tall * 0.95f, 0, 0, -0.12f);
        var over = new Shot("shoulder", () => Chest(by) + new Vector3(MathF.Sin(line), 0, MathF.Cos(line)) * 1.2f, line + MathF.PI + q * 0.45f, -0.10f, 2.6f + tall, 0, 0, -0.1f);
        var high = new Shot("above", () => Chest(by), line + q * 0.8f, -0.75f, 3.2f + tall * 1.2f, q * 0.06f);
        if (always) Cut([by], low, front); else Cut([by], low, low with { Name = "low 2", H = line - q * 0.8f, V = 0.04f }, side, over, high);
    }

    // How FFX films an overdrive, from stepping through Tidus's, Wakka's and Auron's half a second at a time: a high three-quarter
    // view while they gather it; then in tight and low, head and shoulders against the sky, pushing in or coming slowly round; hard
    // cuts every second and a half to two and a half, from low to straight above to behind; over their shoulder as it's let go;
    // the target from in front, held still, while the hits land; and for the last, a white flash and a low wide view of whoever
    // took it, held until it's over.

    private static void First(Actor[] about, params Shot[] any)
    {
        if (taken || Fight == null) return;
        inOrder = true;
        try { Cut(about, any); } finally { inOrder = false; }
    }

    private static float Toward(Actor by, Actor to) => by.Address == to.Address ? by.Yaw : Line(by.Home + by.Shift, to.Home + to.Shift);

    private static void Announce(Actor by, Actor to)
    {
        float line = Toward(by, to), q = Side(), tall = by.Tall;
        First([by], new Shot("announce", () => Chest(by), line + q * 0.7f, -0.55f, 1.9f + tall * 1.05f, q * 0.05f, 0, -0.18f), new Shot("announce 2", () => Chest(by), line - q * 0.6f, -0.42f, 2f + tall * 1.1f, 0, 0, -0.15f));
    }

    /// <summary>Close on whoever's doing it. These are meant to crop, so only what's in the way is checked.</summary>
    private static void Hero(Actor by, Actor to, int which, float q)
    {
        float line = Toward(by, to), tall = by.Tall;
        Vector3 Face() => by.Home + by.Shift + by.Away + new Vector3(0, tall * 0.74f, 0);
        Shot low = new("hero low", Face, line + q * 0.5f, 0.17f, 1.0f + tall * 0.75f, q * 0.11f),
            side = new("hero side", Face, line + q * 1.35f, 0.05f, 1.1f + tall * 0.8f, 0, 0, -0.16f),
            above = new("hero above", () => Chest(by), line + q * 2.2f, -1.2f, 2.4f + tall * 1.2f, q * 0.16f),
            behind = new("hero behind", Face, line + MathF.PI - q * 0.55f, 0.10f, 1.5f + tall * 0.95f, -q * 0.08f),
            whole = new("hero whole", () => Chest(by), line - q * 0.8f, 0.10f, 2.0f + tall * 1.3f, -q * 0.09f);
        First([], (which % 5) switch { 0 => [low, side, whole], 1 => [above, side, low], 2 => [side, low, whole], 3 => [whole, low, side], _ => [behind, low, side] });
    }

    /// <summary>Past whoever's doing it, to whoever it's for.</summary>
    private static void Shoulder(Actor by, Actor to, float q)
    {
        float line = Toward(by, to), gap = Flat(by.Home + by.Shift, to.Home), size = to.Tall + to.Radius;
        Vector3 Past() => Vector3.Lerp(Chest(by), Chest(to), 0.6f);
        var back = gap * 0.6f + 2.1f + by.Tall * 0.5f;
        // up in the air: from behind and above, down past them
        if (by.Away.Y > 0.8f)
        {
            Shot From(string name, float h, float v, float more) => new(name, () => Vector3.Lerp(Chest(by), Chest(to), 0.45f), line + MathF.PI + h, v, gap * 0.5f + 3 + by.Tall * 0.6f + more);
            First([by, to], From("in the air", q * 0.4f, -0.12f, 0), From("in the air 2", -q * 0.6f, 0.02f, 0.5f), From("in the air 3", q * 1.0f, -0.05f, 1.5f), From("in the air 4", q * 1.4f, 0, 3));
            if (shot is { Name: var got } && got.StartsWith("in the air")) return;
        }
        First([to], new Shot("past them", Past, line + MathF.PI + q * 0.26f, 0.03f, back), new Shot("past them 2", Past, line + MathF.PI - q * 0.42f, -0.05f, back + 0.4f),
            new Shot("struck", () => Chest(to), line + MathF.PI + q * 0.6f, -0.26f, 2.6f + size * 1.1f), new Shot("past them high", Past, line + MathF.PI + q * 0.5f, -0.35f, back + 1));
    }

    private static void CameraStruck(Actor by, Actor to, float q)
    {
        float line = Toward(by, to), size = to.Tall + to.Radius;
        First([to], new Shot("struck", () => Chest(to), line + MathF.PI + q * 0.55f, -0.3f, 2.4f + size * 1.1f, 0, 0, 0.08f), new Shot("struck 2", () => Chest(to), line + MathF.PI - q * 0.8f, -0.12f, 2.6f + size * 1.1f), Wide("wide", 1.3f * q, -0.14f));
    }

    private static void Both(Actor by, Actor to, float q)
    {
        float line = Toward(by, to), gap = Flat(by.Home + by.Shift, to.Home), size = to.Tall * 0.8f + to.Radius;
        Vector3 Between() => Vector3.Lerp(Chest(by), Chest(to), 0.55f);
        var d = 2.6f + size + Math.Max(0, gap - 2) * 0.72f;
        First([by, to], new Shot("side on", Between, line + q * 1.4f, 0.05f, d), new Shot("side on 2", Between, line - q * 1.15f, -0.08f, d + 0.5f), new Shot("struck", () => Chest(to), line + MathF.PI + q * 0.6f, -0.26f, 2.6f + (to.Tall + to.Radius) * 1.1f));
    }

    private static void Aftermath(Actor by, Actor to, float q)
    {
        float line = Toward(by, to), size = to.Tall + to.Radius;
        Vector3 At() => to.Home + to.Shift + new Vector3(0, to.Tall * 0.5f, 0);
        First([to], new Shot("aftermath", At, line + MathF.PI + q * 1.0f, 0.09f, 3.0f + size * 1.25f, q * 0.04f, 0, 0.16f), new Shot("aftermath 2", At, line + MathF.PI - q * 0.8f, -0.02f, 3.2f + size * 1.25f, 0, 0, 0.16f), Wide("wide", 1.3f * q, -0.14f));
    }

    /// <summary>The whole of an overdrive from when they move, planned around when it lands.</summary>
    private static void Direct(Blow b, Actor me, Actor it, double from, float[] at, float length, bool thrown)
    {
        if (!Cfg.Camera) return;
        float q = Side(), free = 0, cut = -9;
        var turn = Random.Shared.Next(2) * 2;           // starts low or from the side
        var alone = it == me || it.Address == me.Address;
        void Close(float a, float z)
        {
            if (z - a < 0.8f) return;
            var n = Math.Max(1, (int)MathF.Round((z - a) / 2.1f));
            for (var i = 0; i < n; i++)
            {
                var w = turn++;
                if (w % 2 == 0) q = -q;
                var side = q;
                cut = a + (z - a) * i / n;
                On(from + cut + 0.02, () => Hero(me, it, w, side));
            }
        }
        if (alone) { Close(0, Math.Max(length, 1)); return; }
        for (var i = 0; i < at.Length; i++)
        {
            var last = i == at.Length - 1;
            var to = Math.Max(0, at[i] - (last ? 0.4f : 0.6f));
            Close(free, to);
            if (to - cut >= 0.75f && (i == 0 || to >= free - 0.2f || last && at[i] - at[0] > 1.2f))
            {
                var side = q;
                var how = b.Move.Friendly ? 1 : last || i == 0 ? thrown || i == 0 ? 0 : 2 : i % 2 == 1 ? 1 : 2;
                cut = to;
                On(from + to + 0.02, () => { if (how == 0) Shoulder(me, it, side); else if (how == 1) CameraStruck(me, it, side); else Both(me, it, side); });
            }
            free = at[i] + 0.8f;
            if (!last) continue;
            var end = q;
            if (b.Outcome is not (Outcome.Miss or Outcome.Heal or Outcome.Defend)) On(from + at[i], () => Flash = DateTime.UtcNow.AddSeconds(0.3));
            On(from + at[i] + 0.4, () => { if (b.Also.Count > 0) CameraAll(); else Aftermath(me, it, end); });
        }
    }

    /// <summary>It's let go: cut to who it's for.</summary>
    private static void CameraRelease(Actor by, Actor to)
    {
        if (!camSaved || Recent || by.Address == to.Address && shot != null || !Chance(shot != null ? 88 : 30)) return;
        var line = Line(by.Home, to.Home);
        float q = Side(), size = to.Tall + to.Radius;
        Cut([to], new Shot("receive", () => Chest(to), line + q * 0.5f, -0.28f, 2.8f + size * 1.1f),
            new Shot("target", () => Chest(to), line + MathF.PI + q * 0.55f, 0, 2.6f + size * 1.1f, q * 0.03f),
            new Shot("target side", () => Chest(to), line + q * 1.35f, -0.03f, 2.6f + size * 1.1f),
            new Shot("overhead", () => to.Home + new Vector3(0, to.Tall * 0.4f, 0), line + q * 0.6f, -1.2f, 4.5f + size * 1.3f, q * 0.08f),
            Wide("wide", 1.3f * q, -0.14f));
    }

    /// <summary>Someone runs in: from behind them, alongside, from behind who they're running at, or just the field as it was.</summary>
    private static void CameraRush(Actor by, Actor to, bool always, Vector3 there)
    {
        if (!always && !Chance(70)) return;
        var line = Line(by.Home, to.Home);
        float q = Side(), gap = Flat(by.Home, to.Home), size = to.Tall + to.Radius;
        Cut([by, to], by, there, new Shot("chase", () => Chest(by) + new Vector3(0, 0.1f, 0), line + MathF.PI + q * 0.5f, -0.08f, 2.6f + by.Tall * 0.9f + to.Tall * 0.25f),
            new Shot("alongside", () => Vector3.Lerp(Chest(by), Chest(to), 0.45f), line + q * 1.4f, -0.04f, 3.2f + gap * 0.45f + to.Tall * 0.5f),
            new Shot("incoming", () => Vector3.Lerp(Chest(to), Chest(by), 0.25f), line + q * 0.4f, -0.12f, 2.6f + size),
            new Shot("low field", () => Vector3.Lerp(Chest(by), Chest(to), 0.6f) , line + q * 1.05f, 0.02f, 3.4f + gap * 0.4f + to.Tall * 0.5f),
            new Shot("above", () => Vector3.Lerp(by.Home + by.Shift, to.Home, 0.6f), line + q * 0.9f, -0.85f, 5f + gap * 0.4f + size * 0.6f));
    }

    /// <summary>It's for a whole side, so all of them are in view as it lands.</summary>
    private static void CameraAll()
    {
        if (!camSaved || Fight == null) return;
        var q = Side();
        Cut(Everyone(), Wide("all", q * 1.25f, -0.2f), Wide("all behind", MathF.PI - q * 0.5f, -0.12f, 0.1f), Wide("all high", q * 1.9f, -0.5f));
    }

    /// <summary>The swing itself, sometimes from closer in.</summary>
    private static void CameraImpact(Actor by, Actor to)
    {
        if (shot != null && !Recent && Chance(45)) CameraClash(by, to);
    }

    private static void CameraClash(Actor by, Actor to)
    {
        if (!camSaved || shot == null) return;
        var line = Line(by.Home, to.Home);
        float q = Side(), size = to.Tall * 0.8f + to.Radius + Math.Max(0, Flat(by.Home + by.Shift, to.Home) - 3) * 0.75f;
        Vector3 Between() => Vector3.Lerp(Chest(by), Chest(to), 0.5f);
        Cut([by, to], new Shot("clash", Between, line + q * 1.3f, 0, 2.6f + size, q * 0.10f),
            new Shot("clash behind", Between, line + MathF.PI + q * 0.8f, -0.06f, 2.8f + size),
            new Shot("clash high", Between, line + q * 1.0f, -0.5f, 3.0f + size));
    }

    /// <summary>Everyone in view, from this far round from the line between the two sides.</summary>
    private static Shot Wide(string name, float round, float v, float near = 0, float push = 0)
    {
        var ours = Middle(true);
        var theirs = Middle(false);
        var line = Line(ours, theirs);
        var spread = Flat(ours, theirs);
        var tall = 2f;
        foreach (var f in Fight!.Field)
            if (Of(f) is { } a) { tall = Math.Max(tall, a.Tall); spread = Math.Max(spread, Flat(a.Home, (ours + theirs) / 2) * 1.7f); }
        var mid = Vector3.Lerp(ours, theirs, 0.5f - near) + new Vector3(0, Math.Max(1.1f, tall * 0.45f), 0);
        return new Shot(name, () => mid, line + round, v, 4.2f + spread * 0.75f + tall * 0.7f + push, 0, 0, push > 0 ? -push / 2.2f : 0);
    }

    private static Actor[] Everyone() => Fight!.Field.Where(f => f.Up).Select(Of).Where(a => a != null).Select(a => a!).ToArray();

    private static Vector3 Middle(bool side)
    {
        var all = Fight!.Side(side).Select(Of).Where(a => a != null).Select(a => a!.Home).ToList();
        return all.Count == 0 ? Vector3.Zero : all.Aggregate((x, y) => x + y) / all.Count;
    }

    /// <summary>As the glass clears: closing in on the field.</summary>
    private static void CameraOpen()
    {
        if (!camSaved || Fight == null) return;
        var q = Side();
        if (Cut(Everyone(), Wide("open side", q * 1.2f, -0.16f, 0, 4), Wide("open behind", MathF.PI - q * 0.5f, -0.10f, 0.1f, 4), Wide("open high", q * 2.0f, -0.6f, 0, 5))) fieldFor = 2;
    }

    /// <summary>
    /// Between moves: your own view most of the time, and one of the field's now and then, kept for a few turns. If you turn the
    /// camera or walk, it's yours again.
    /// </summary>
    private static void CameraField()
    {
        if (!camSaved || Fight == null) return;
        if (--fieldFor > 0 && field != null && Cut(Everyone(), field)) return;
        field = null;
        if (Chance(45))
        {
            var q = Side();
            if (Cut(Everyone(), Wide("field side", q * 1.35f, -0.14f), Wide("field behind", MathF.PI - q * 0.55f, -0.06f, 0.12f), Wide("field low", q * 1.0f, -0.03f), Wide("field high", q * 2.1f, -0.55f), Wide("field behind low", MathF.PI + q * 0.45f, -0.03f, 0.2f)))
            {
                field = shot;
                fieldFor = Random.Shared.Next(2, 5);
                return;
            }
        }
        CameraHome();
    }

    private static Shot? field;

    private static void CameraHome()
    {
        shot = null; pivot = null;
        if (!camSaved || Cam == null) return;
        Cam->DirH = lastH = camH;
        Cam->DirV = lastV = camV;
        Cam->Distance = Cam->InterpDistance = Math.Clamp(camD, Cam->MinDistance, Cam->MaxDistance);
    }

    private static void CameraWin()
    {
        if (Fight?.Side(true).Where(f => f.Up).OrderByDescending(f => f.Me).Select(Of).FirstOrDefault(a => a != null) is not { } a) return;
        var q = Side();
        Cut([a], new Shot("win", () => Chest(a), a.Yaw + q * 0.35f, 0.05f, 1.6f + a.Tall * 0.95f, -q * 0.12f),
            new Shot("win far", () => Chest(a), a.Yaw - q * 0.6f, 0, 3.6f + a.Tall, q * 0.10f, 0, -0.55f));
    }

    private static void CameraLose()
    {
        if (Fight == null) return;
        var mid = Middle(true) + new Vector3(0, 0.6f, 0);
        var from = Cam == null ? 0 : Cam->DirH;
        Cut([], new Shot("lose", () => mid, from, -0.45f, 5, 0.09f, -0.12f, 0.8f));
    }

    private static float Wrap(float a) { a %= MathF.Tau; return a > MathF.PI ? a - MathF.Tau : a < -MathF.PI ? a + MathF.Tau : a; }

    private static void Film()
    {
        if (shot is not { } s || Cam == null) return;
        var t = (float)(DateTime.UtcNow - shotAt).TotalSeconds;
        var focus = s.Focus();
        var dt = Math.Min(0.1f, (float)Plugin.Framework.UpdateDelta.TotalSeconds);
        // Followed rather than stuck to: a breath, a footstep or a bump in the ground is a drift and not a twitch, while somebody
        // running is kept up with. Height is gentler still, unless it's a jump
        if (float.IsNaN(look.X) || Vector3.DistanceSquared(look, focus) > 200) look = focus;
        else
        {
            var off = focus - look;
            var pull = Ease(6 + 10 * Math.Clamp(new Vector2(off.X, off.Z).Length() - 0.25f, 0, 1), dt);
            look += new Vector3(off.X * pull, off.Y * Ease(4 + 14 * Math.Clamp(Math.Abs(off.Y) - 0.35f, 0, 1), dt), off.Z * pull);
        }
        var h = s.H + s.TurnBy * Math.Min(t, 8);
        var v = s.V + s.RiseBy * Math.Min(t, 6);
        var d = Math.Clamp(s.D + s.BackBy * Math.Min(t, s.BackBy < 0 ? 2.2f : 6), Cam->MinDistance, Cam->MaxDistance);
        // if the ground comes up under it, it rises and stays up, rather than fighting the game over it
        if (liftWant - lift < 0.02f && Solid(look + BattleView.Way(h, v - lift) * (float.IsNaN(near) ? d : near), -Vector3.UnitY, 0.4f) != null) liftWant = lift + 0.08f;
        lift += (liftWant - lift) * Ease(5, dt) * 0.6f;
        v -= lift;
        // Whatever's come between, it moves in ahead of the game doing it, and only eases out again once it's been clear a while.
        // Going in and out with every pillar is what makes a camera seem to snag on things
        var room = Math.Min(d, BattleView.Clear(Solid, look, h, v, d));
        if (float.IsNaN(near)) near = room;
        else if (room < near - 0.02f) { near += (room - near) * Ease(near - room > 1.5f ? 26 : 14, dt); freeSince = DateTime.UtcNow; }
        else if ((DateTime.UtcNow - freeSince).TotalSeconds > 0.35) near += (room - near) * Ease(2, dt);
        tight = near < Math.Max(1.5f, d * 0.55f) ? tight + dt : 0;
        pivot = look;
        Cam->DirH = lastH = Wrap(h);
        Cam->DirV = lastV = Math.Clamp(v, Cam->DirVMin, Cam->DirVMax);
        Cam->Distance = Cam->InterpDistance = put = Math.Clamp(near, Cam->MinDistance, Cam->MaxDistance);
    }

    private static float put;                        // how far back it was put last time
    private static float Ease(float rate, float dt) => 1 - MathF.Exp(-rate * dt);

    /// <summary>
    /// If the game brought it in closer than it was put, there's something there after all: that's how close it is, then, and it
    /// goes on from there. Measured from what it was pointed at, so following somebody quickly doesn't look like being in the way.
    /// </summary>
    private static void Heed()
    {
        if (pivot is not { } p || float.IsNaN(near) || DateTime.UtcNow < shotAt.AddSeconds(0.1)) return;
        var got = Vector3.Distance(*(Vector3*)((byte*)Cam + 0x60), p);
        if (got < put - 0.3f && got > 0.3f) { near = got; freeSince = DateTime.UtcNow; }
    }

    /// <summary>Boxed in for too long: another way round where there's room, or your own view if there's none.</summary>
    private static bool Rescue()
    {
        if (shot is not { } s || Fight == null || (DateTime.UtcNow - rescued).TotalSeconds < 1) return false;
        rescued = DateTime.UtcNow;
        var screen = Dalamud.Bindings.ImGui.ImGui.GetMainViewport().Size;
        var view = new BattleView(Solid, Math.Clamp(Cam->FoV, 0.4f, 1.3f), screen.X / Math.Max(1, screen.Y));
        if (view.Find(s.Focus(), lastH, s.V, s.D, Math.Max(1.6f, Cam->MinDistance), [], Bodies()) is not { } fix) return false;
        Show(s with { H = fix.H, V = fix.V, D = fix.D, TurnBy = 0, RiseBy = 0, BackBy = 0 });
        return true;
    }

    private static void CameraTick()
    {
        if (!camSaved || Cam == null) return;
        var choosing = Now is Phase.Pick or Phase.Write or Phase.Theirs;
        if (shot == null)
        {
            if (choosing) { camH = Cam->DirH; camV = Cam->DirV; camD = Cam->Distance; }     // your view, wherever you've put it
            return;
        }
        // you turned it, or started walking: it's yours
        var turned = Math.Abs(Wrap(Cam->DirH - lastH)) > 0.02f || Math.Abs(Cam->DirV - lastV) > 0.02f;
        if (turned || choosing && Walking)
        {
            if (turned) { camH = Cam->DirH; camV = Cam->DirV; taken = true; }
            fieldFor = 0; field = null;
            CameraHome();
            return;
        }
        Heed();
        if (tight > 0.4 && !Rescue() && tight > 0.9)
        {
            Plugin.Log.Debug($"Commsphere battle: no room for the {shot.Name} view");
            fieldFor = 0; field = null;
            CameraHome();
            return;
        }
        Film();
    }

    private static void CameraRestore()
    {
        CameraHome();
        camSaved = false;
        field = null;
        try { pivotHook?.Disable(); } catch { }
    }
}

/// <summary>
/// Battle, victory and defeat music. Your own files win if there are any (battle*.mp3, victory*.mp3, defeat*.mp3 in the battle
/// music folder), then the tracks you picked, then a few of the game's own battle themes.
/// </summary>
public static class BattleMusic
{
    private static readonly int[] Bosses = [309, 312, 470, 695, 882, 20084];
    public const int GameFanfare = 20237;
    private const int Silence = 270;
    private static bool ours;
    private static bool viaOrch;

    public static string Folder => Path.Combine(Plugin.Pi.GetPluginConfigDirectory(), "Battle music");

    /// <summary>A file of yours whose name starts with this, picked at random if there are several.</summary>
    public static string? File(string start)
    {
        try
        {
            if (!Directory.Exists(Folder)) return null;
            var all = Directory.GetFiles(Folder).Where(f => Path.GetExtension(f).ToLowerInvariant() is ".mp3" or ".wav" or ".ogg" or ".aiff").ToList();
            all = all.Where(f => Path.GetFileName(f).StartsWith(start, StringComparison.OrdinalIgnoreCase)).ToList();
            return all.Count == 0 ? null : all[Random.Shared.Next(all.Count)];
        }
        catch { return null; }
    }

    public static void Battle()
    {
        if (CombatStage.Tune > 0) { Play(null, CombatStage.Tune, true); return; }
        var picks = Plugin.Config.Combat.BattleSongs;
        Play(File("battle"), picks.Count > 0 ? picks[Random.Shared.Next(picks.Count)] : Bosses[Random.Shared.Next(Bosses.Length)], true);
    }

    /// <summary>The zone's music stops.</summary>
    public static void Hush() { if (Plugin.Config.Combat.Music) Track(Silence); }

    /// <summary>A file of your own goes with your own pick; when it's somebody else's theme, theirs is what plays.</summary>
    public static void Victory((int Song, bool Mine) t) => Play(t.Mine ? File("victory") : null, t.Song > 0 ? t.Song : GameFanfare, false);

    /// <summary>To hear one while you're choosing.</summary>
    public static void Hear(int song) => Play(null, song > 0 ? song : GameFanfare, false);

    /// <summary>The game's own, for anybody without Orchestrion: the fanfares and what plays when something's won.</summary>
    public static readonly (int Id, string Name)[] Fanfares =
    [
        (GameFanfare, "Victory Fanfare"), (18, "Victory, A Realm Reborn"), (20, "Duty Complete 1"), (21, "Duty Complete 2"), (22, "Duty Complete 3"), (23, "Duty Complete 4"),
        (258, "Chocobo Racing, 1st Place"), (259, "Chocobo Racing, 2nd Place"), (642, "Air Force One, Won"),
    ];

    public static string NameOf(int song) => song <= 0 ? "Victory Fanfare" : Fanfares.FirstOrDefault(f => f.Id == song).Name ?? ThemeSong.NameOf(song);

    public static void Defeat() => Play(File("defeat"), Plugin.Config.Combat.DefeatSong, false);

    private static void Play(string? file, int track, bool loop)
    {
        if (!Plugin.Config.Combat.Music) return;
        Sfx.StopMusic();
        if (file != null && Sfx.PlayMusic(file, loop)) { Track(Silence); return; }
        if (track > 0) Track(track); else if (ours) Track(Silence);
    }

    private static unsafe void Track(int id)
    {
        try
        {
            viaOrch = ThemeSong.Orchestrion;
            if (viaOrch) Plugin.Pi.GetIpcSubscriber<int, bool>("Orch.PlaySong").InvokeFunc(id);
            else BGMSystem.SetBGM((ushort)id, 0);
            ours = true;
        }
        catch (Exception e) { Plugin.Log.Debug("Commsphere battle music: " + e.Message); }
    }

    public static unsafe void Stop()
    {
        Sfx.StopMusic();
        if (!ours) return;
        ours = false;
        try
        {
            if (viaOrch) Plugin.Pi.GetIpcSubscriber<int, bool>("Orch.PlaySong").InvokeFunc(0);
            else if (BGMSystem.Instance() != null) BGMSystem.Instance()->ResetBGM(0);
        }
        catch (Exception e) { Plugin.Log.Debug("Commsphere battle music: " + e.Message); }
    }
}

/// <summary>
/// Clears the screen for a battle: the game's hotbars, map, quest list and the rest are put away, all but the chat, and Blitz
/// HUD is told to step aside too. Everything comes back when it ends.
/// </summary>
public static unsafe class BattleScreen
{
    // Blitz HUD reads this: [0] is 1 while a battle is on screen
    private const string Shared = "Blitz.Battle";
    private static float[]? flag;
    private static bool on;
    private static readonly HashSet<string> hidden = [];

    private static readonly string[] Parts =
    [
        "_ActionBar", "_ActionBar01", "_ActionBar02", "_ActionBar03", "_ActionBar04", "_ActionBar05", "_ActionBar06", "_ActionBar07", "_ActionBar08", "_ActionBar09",
        "_ActionBarEx", "_ActionCross", "_ActionDoubleCrossL", "_ActionDoubleCrossR", "_NaviMap", "_ToDoList", "_ParameterWidget", "_PartyList", "_AllianceList1", "_AllianceList2",
        "_TargetInfo", "_TargetInfoMainTarget", "_TargetInfoBuffDebuff", "_TargetInfoCastBar", "_FocusTargetInfo", "_TargetCursor", "_TargetCursorGround", "_MainCommand", "_MainCross",
        "_Money", "_Exp", "_DTR", "ScenarioTree", "_Status", "_StatusCustom0", "_StatusCustom1", "_StatusCustom2", "_StatusCustom3", "_LimitBreak", "_EnemyList", "_BagWidget", "_CastBar", "NamePlate",
        // the job gauges, by the game's own names for them (RRP Reaper, RDB Viper, GFF Sage, RPM Pictomancer, XBM Beastmaster)
        .. "PLD WAR DRK GNB WHM SCH ACN AST GFF MNK DRG NIN SAM RRP RDB BRD MCH DNC BLM SMN RDM RPM XBM".Split(' ').SelectMany(j => new[] { $"JobHud{j}0", $"JobHud{j}1" }),
        "JobHudNIN1v70",
    ];

    private static readonly string[] ChatParts = ["ChatLog", "ChatLogPanel_0", "ChatLogPanel_1", "ChatLogPanel_2", "ChatLogPanel_3"];

    public static bool Typing
    {
        get
        {
            try { var m = FFXIVClientStructs.FFXIV.Client.UI.RaptureAtkModule.Instance(); return m != null && m->IsTextInputActive(); }
            catch { return false; }
        }
    }

    public static void Init()
    {
        // some parts (job gauges) show themselves again on every update, so they're also caught just before they're drawn
        try { Plugin.Life.RegisterListener(Dalamud.Game.Addon.Lifecycle.AddonEvent.PreDraw, Parts, BeforeDraw); }
        catch (Exception e) { Plugin.Log.Debug("Commsphere battle: " + e.Message); }
        try { flag = Plugin.Pi.GetOrCreateData(Shared, () => new float[1]); flag[0] = 0; }
        catch (Exception e) { Plugin.Log.Debug("Commsphere battle: can't reach Blitz HUD: " + e.Message); }
    }

    private static bool away;       // things have been put away (not yet while the shatter takes its picture)

    private static void BeforeDraw(Dalamud.Game.Addon.Lifecycle.AddonEvent when, Dalamud.Game.Addon.Lifecycle.AddonArgTypes.AddonArgs args)
    {
        if (on && away) PutAway(args.AddonName);
    }

    public static void Dispose()
    {
        try { Plugin.Life.UnregisterListener(BeforeDraw); } catch { }
        if (flag == null) return;
        flag[0] = 0;
        flag = null;
        try { Plugin.Pi.RelinquishData(Shared); } catch { }
    }

    public static void Clear(bool now)
    {
        on = now && Plugin.Config.Combat.ClearScreen;
        away = false;
        if (on) return;                 // Tick puts things away, once the shatter has taken its picture
        if (flag != null) flag[0] = 0;
        foreach (var name in hidden) if (Root(name) is var r && r != null) r->ToggleVisibility(true);
        hidden.Clear();
        if (chatWas is { } c && Chat() is var chat && chat != null) chat->SetPosition(c.X, c.Y);
        chatWas = null;
    }

    // the game's own chat box, moved between the commands and your side's HP (Blitz HUD moves its own chat the same way)
    private static (short X, short Y)? chatWas;

    private static FFXIVClientStructs.FFXIV.Component.GUI.AtkUnitBase* Chat() => Plugin.Gui.GetAddonByName<FFXIVClientStructs.FFXIV.Component.GUI.AtkUnitBase>("ChatLog");

    private static void MoveChat()
    {
        var a = Chat();
        if (chatWas != null || a == null || !a->IsVisible || a->RootNode == null) return;
        chatWas = (a->X, a->Y);
        var size = Dalamud.Bindings.ImGui.ImGui.GetMainViewport().Size;
        var u = Math.Clamp(size.Y / 1080f, 0.6f, 3f);
        float w = a->RootNode->Width * a->Scale, h = a->RootNode->Height * a->Scale;
        float left = 590 * u, right = size.X - 672 * u;
        // a wide one doesn't fit there and can't be resized from here, so it goes above the commands
        if (w <= right - left) a->SetPosition((short)((left + right - w) / 2), (short)(size.Y - 14 * u - h));
        else a->SetPosition((short)(60 * u), (short)Math.Max(150 * u, size.Y - 330 * u - h));
    }

    private static FFXIVClientStructs.FFXIV.Component.GUI.AtkResNode* Root(string name)
    {
        var a = Plugin.Gui.GetAddonByName<FFXIVClientStructs.FFXIV.Component.GUI.AtkUnitBase>(name);
        return a == null ? null : a->RootNode;
    }

    private static void PutAway(string name)
    {
        var r = Root(name);
        if (r == null || !r->IsVisible()) return;
        r->ToggleVisibility(false);
        hidden.Add(name);           // only what was showing gets put back
    }

    /// <summary>The game brings parts back by itself now and then, so they're checked every frame.</summary>
    public static void Tick()
    {
        if (!on) return;
        // 2: the battle's over and the results are up, so the chat goes too
        var over = CombatStage.Now is CombatStage.Phase.Won or CombatStage.Phase.Lost;
        // and while a two-column list is open, since that's where the chat sits
        if (flag != null) flag[0] = over || UI.BattleHud.ListOpen ? 2 : 1;
        MoveChat();
        away = true;
        foreach (var name in Parts) PutAway(name);
        if (over) foreach (var name in ChatParts) PutAway(name);
    }
}
