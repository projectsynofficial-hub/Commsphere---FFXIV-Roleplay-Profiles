using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Game.ClientState.Objects.Types;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Windowing;
using static Commsphere.UI.Blitz;
using ActionRow = Lumina.Excel.Sheets.Action;

namespace Commsphere.UI;

/// <summary>Who's fighting, your stats, what your moves do and look like, and the music.</summary>
public sealed class BattleSetupWindow : Window
{
    private sealed class Entry { public ulong Id; public string Name = ""; public bool Ours; public int Level = 2; }

    private static readonly string[] Levels = ["Small", "Weaker", "Even match", "Tougher", "Boss"];
    public static int[] PointsOf(int level) => LevelPoints[Math.Clamp(level, 0, LevelPoints.Length - 1)];
    private static readonly int[][] LevelPoints = [[3, 1, 3, 3, 2, 2], [3, 3, 3, 3, 4, 4], [5, 5, 5, 5, 5, 5], [6, 6, 6, 5, 6, 5], [16, 7, 7, 6, 6, 5]];
    private static readonly string[] StatHelp =
    [
        "How hard weapon moves hit, and some HP whatever you fight with.", "How much of a weapon hit you shrug off.", "How strong spells and heals are, and how much MP you have.", "How much of a spell you shrug off.",
        "How soon your turns come up.", "How often you land a critical, and how seldom one lands on you.", "How well you dodge weapons, shrug off ailments and get clear of the worst of a spell.", "How often you hit, how often your ailments take, and a little damage.",
    ];
    /// <summary>What to say under them: how many are left to spend, or how it works.</summary>
    public static string PointsNote => Points.WhyNot != "" ? Points.WhyNot
        : Points.Spare > 0 ? $"{Points.Spare} {(Points.Spare == 1 ? "point" : "points")} left to spend."
        : $"{Arts.Points} points, {Arts.Least} to {Arts.Highest} in each, spent however you like. Every class keeps its own.";

    /// <summary>What a stat does for you as it is, against having 5.</summary>
    public static string Worth(int stat, int n)
    {
        static string By(double part) => Math.Round(part * 100) is var x && x == 0 ? "as usual" : $"{x:+0;-0}%";
        return stat switch
        {
            0 => $"Weapon damage {By(Arts.Might(n) - 1)}, HP {By(Arts.Body(n) - 1)}",
            1 => $"Weapon damage taken {By(Arts.Guard(n) - 1)}",
            2 => $"Magic and healing {By(Arts.Might(n) - 1)}, {20 + 6 * n} MP",
            3 => $"Spell damage taken {By(Arts.Guard(n) - 1)}",
            4 => $"Turns {By(11 / Arts.Pace(n) - 1)}",
            5 => n == 5 ? "Criticals as usual" : $"Criticals {(Arts.Edge(n) - 5) * 2.5f:+0.#;-0.#}%, and {(5 - Arts.Edge(n)) * 2.5f:+0.#;-0.#}% on you",
            6 => $"You're hit {(n == 5 ? "as usual" : n > 5 ? "less often" : "more often")}, ailments too",
            _ => $"You hit {(n == 5 ? "as usual" : n > 5 ? "more often" : "less often")}, ailments too{(n > 5 ? $", damage {By(Arts.Aim(n) - 1)}" : "")}",
        };
    }

    public static string HelpFor(int stat) => StatHelp[stat];

    /// <summary>Takes a point off a stat, or puts one on.</summary>
    public static void StatStep(int stat, int by)
    {
        var can = Points.Can(stat, by);
        ImGui.PushStyleVar(ImGuiStyleVar.Alpha, can ? 1f : 0.3f);
        if (Options.SmallBtn($"{(by > 0 ? "+" : "-")}##pt{stat}{by}") && can) Points.Move(stat, by);
        ImGui.PopStyleVar();
    }

    private static readonly string[] Weights = ["Quick", "Normal", "Heavy"];

    private readonly List<Entry> others = [];
    private bool packed;                            // the other side came as a group, nobody picked them one by one
    private string note = "";
    private string search = "";
    private string songSearch = "";
    private string songFor = "";

    public BattleSetupWindow() : base("Battle###CommsphereBattle", ImGuiWindowFlags.NoCollapse)
    {
        Size = new Vector2(760, 700);
        SizeCondition = ImGuiCond.FirstUseEver;
        SizeConstraints = new WindowSizeConstraints { MinimumSize = new Vector2(640, 360), MaximumSize = new Vector2(1100, 1400) };
    }

    private static CombatConfig Cfg => Plugin.Config.Combat;

    public void Show()
    {
        note = "";
        others.RemoveAll(e => Plugin.Ot.All(x => x.GameObjectId != e.Id));
        IsOpen = true;
        nextMates = DateTime.MinValue;
        // a new target takes the last one's place; with several set up, you're building something, so they stay
        if (Plugin.Tm.Target is ICharacter t and not Dalamud.Game.ClientState.Objects.SubKinds.IPlayerCharacter && others.All(e => e.Id != t.GameObjectId) && (others.Count(e => !e.Ours) == 1 || packed)) others.RemoveAll(e => !e.Ours);
        if (others.All(e => e.Ours) && Plugin.Tm.Target is not Dalamud.Game.ClientState.Objects.SubKinds.IPlayerCharacter) Add(false);
        BringToFront();
    }

    private void Add(bool ours)
    {
        note = "";
        var t = Plugin.Tm.Target;
        if (t is not ICharacter || t.GameObjectId == Plugin.Ot.LocalPlayer?.GameObjectId) { if (IsOpen) note = "Target someone first: an NPC, a monster or a striking dummy."; return; }
        // another player has to say yes: that's asked from their right-click menu
        if (!ours && t is Dalamud.Game.ClientState.Objects.SubKinds.IPlayerCharacter) { note = "Players have to agree first. Right-click them and choose Battle."; return; }
        others.RemoveAll(e => e.Id == t.GameObjectId);
        if (others.Count >= 11) return;
        others.Add(new Entry { Id = t.GameObjectId, Name = t.Name.TextValue, Ours = ours });
        if (!ours) Pack(t);
    }

    private const uint Dummy = 541, OldDummy = 13078;   // striking dummies stand in rows without being together
    private static int MostTogether => Cfg.WithParty && MainWindow.Together().Count > 1 ? 5 : 3;   // on your own, more than three is a beating

    /// <summary>
    /// Out in the world enemies stand in groups, and touching one of them means the lot, as in FFX. Any joined by one of the game's
    /// lines are together however far apart they are; otherwise it's whatever's close by, nearest first.
    /// </summary>
    private unsafe void Pack(IGameObject first)
    {
        if (!Foe(first)) { Plugin.Log.Information($"Commsphere battle: {first.Name.TextValue} ({first.ObjectKind} {first.SubKind}) doesn't bring others"); return; }
        const float near = 27.5f, far = 40;
        var around = Plugin.Ot.Where(o => o.GameObjectId != first.GameObjectId && Vector3.Distance(o.Position, first.Position) < far && Foe(o)).ToList();
        var pack = new List<IGameObject> { first };
        for (var i = 0; i < pack.Count; i++)
            foreach (var o in around.Where(o => !pack.Contains(o) && (Tied(pack[i], o) || Tied(o, pack[i]))).ToList()) if (pack.Count < MostTogether) pack.Add(o);
        foreach (var o in around.Where(o => !pack.Contains(o)).OrderBy(o => Vector3.Distance(o.Position, first.Position)))
            if (pack.Count < MostTogether && Vector3.Distance(o.Position, first.Position) < near) pack.Add(o);
        // what it saw, to go by when it picks the wrong ones
        Plugin.Log.Information($"Commsphere battle: {first.Name.TextValue} brings {pack.Count - 1}; around it: " + string.Join(", ", around.OrderBy(o => Vector3.Distance(o.Position, first.Position)).Take(8)
            .Select(o => $"{o.Name.TextValue} {Vector3.Distance(o.Position, first.Position):0.0}y{(Tied(first, o) || Tied(o, first) ? " tied" : "")}{(pack.Contains(o) ? " in" : "")}")));
        packed = pack.Count > 1 && others.Count(e => !e.Ours) == 1;
        if (pack.Count == 1) return;
        // several at once are each a lighter fight, unless you say otherwise
        foreach (var o in pack)
        {
            others.RemoveAll(e => e.Id == o.GameObjectId);
            if (others.Count < 11) others.Add(new Entry { Id = o.GameObjectId, Name = o.Name.TextValue, Level = 0 });
        }

        // something you could attack
        static bool Foe(IGameObject o) => o is ICharacter { NameId: not (Dummy or OldDummy) } && o.ObjectKind == Dalamud.Game.ClientState.Objects.Enums.ObjectKind.BattleNpc && o.SubKind == 5
            && o.Address != 0 && !o.IsDead && o.IsTargetable && FFXIVClientStructs.FFXIV.Client.Game.ActionManager.CanUseActionOnTarget(142, (FFXIVClientStructs.FFXIV.Client.Game.Object.GameObject*)o.Address);

        static bool Tied(IGameObject from, IGameObject to)
        {
            foreach (var t in ((FFXIVClientStructs.FFXIV.Client.Game.Character.Character*)from.Address)->Vfx.Tethers)
                if (t.Id != 0 && (ulong)t.TargetId == to.GameObjectId) return true;
            return false;
        }
    }

    private static FightSheet MySheet()
    {
        var me = Plugin.Ot.LocalPlayer;
        var key = me == null ? "" : Configuration.Key(me.Name.TextValue, me.HomeWorld.Value.Name.ExtractText());
        if (!Cfg.Sheets.TryGetValue(key, out var s)) Cfg.Sheets[key] = s = new FightSheet();
        s.Tidy();
        return s;
    }

    private static Card? MyCard() => Plugin.Session.CardById(Plugin.Session.Current?.ActiveCard);

    private static string Job => Plugin.Ot.LocalPlayer?.ClassJob.Value.Abbreviation.ExtractText() ?? "";

    /// <summary>A job move's settings: your name for it, its menu and its looks. What it does isn't yours to set.</summary>
    private static MoveSetup Setup(FightSheet s, JobMove j)
    {
        var set = s.For(Job);
        if (!set.TryGetValue(j.Name, out var m)) set[j.Name] = m = new MoveSetup { Use = j.Default.Use, Ver = 4 };
        // set up before buffs were understood: take what's known now
        if (m.Ver < 2) (m.Use, m.Ver) = (j.Default.Use, 3);
        // what some of them do was wrong before; the rest stay as you ticked them
        if (m.Ver < 3) (m.Use, m.Ver) = (j.Changed ? j.Default.Use : m.Use, 3);
        // everything does something now, so what was left out for doing nothing comes back in
        if (m.Ver < 4) (m.Use, m.Ver) = (j.Changed || m.Use, 4);
        return m;
    }

    /// <summary>The two that aren't one of the job's own: "Attack" and "Overdrive".</summary>
    private static MoveSetup Setup(FightSheet s, string name)
    {
        var set = s.For(Job);
        if (!set.TryGetValue(name, out var m)) set[name] = m = new MoveSetup();
        return m;
    }

    /// <summary>You, as you'd walk into a battle: your numbers, your moves and what's in your bags.</summary>
    public static Fighter Mine(bool online = false)
    {
        var me = Plugin.Ot.LocalPlayer!;
        var sheet = MySheet();
        var card = MyCard();
        var mine = new Fighter { Name = card?.DisplayName(me.Name.TextValue) ?? me.Name.TextValue, Me = true, Ours = true, ObjectId = me.GameObjectId, Job = me.ClassJob.RowId, Picture = Plugin.Session.Current is { } sc ? ImageCache.PortraitUrl(sc.Status, card) : "" };
        mine.Win = Setup(sheet, "Victory pose").Action;
        mine.Song = Cfg.VictorySong;
        var hit = Setup(sheet, "Attack");
        mine.Moves.Add(Move.Attack with { Action = hit.Action, Effects = hit.Effects, Hits = hit.Hits });
        // everything else is one of your job's actions, under your name for it
        foreach (var j in JobMoves.Mine())
            if (Setup(sheet, j) is { Use: true } set && Move.From(j, set) is var m && mine.Moves.All(x => x.Name != m.Name)) mine.Moves.Add(m);
        // your own Overdrive; with none at all there'd be nothing to fill the gauge for
        var own = Setup(sheet, "Overdrive");
        if (own.Use || mine.Moves.All(m => m.Kind != MoveKind.Overdrive))
        {
            // unless you've picked a look, it's the grandest thing your job has learned
            var grand = JobMoves.Mine().Where(j => j.Default is { Heals: false, Shields: false, Boosts: false }).OrderByDescending(j => j.Default.Weight).ThenByDescending(j => j.Level).FirstOrDefault()?.Id ?? 0;
            mine.Moves.Add(new Move(own.Called.Trim() is { Length: > 0 } od ? od : "Overdrive", MoveKind.Overdrive) { Area = JobMoves.Wide(own.Action != 0 ? own.Action : grand), Action = own.Action != 0 ? own.Action : grand, Effects = own.Effects, Hits = own.Hits });
        }
        // if your profile describes one of these by name, that's shown with it
        foreach (var a in card?.Characteristics.Abilities ?? [])
            if (a.Text.Trim() != "" && mine.Moves.FindIndex(m => m.Name.Equals(a.Name.Trim(), StringComparison.OrdinalIgnoreCase)) is >= 0 and var at) mine.Moves[at] = mine.Moves[at] with { Text = a.Text.Trim() };
        BattleItems.Pack(mine, !online);
        mine.From = Vitals.Now(Vitals.Mine);
        mine.Plus = Points.Plus(mine.Job);
        mine.Frame = Cfg.Frames.GetValueOrDefault(mine.Picture);
        return mine;
    }

    /// <summary>One of your class's actions as you have it set up, by its number in the game. None if you've left it out.</summary>
    public static Move? OwnMove(uint action) =>
        JobMoves.Mine().FirstOrDefault(j => j.Id == action) is { } j && Setup(MySheet(), j) is { Use: true } set ? Move.From(j, set) : null;

    /// <summary>Every one of them that heals outside a battle.</summary>
    public static List<Move> Healing()
    {
        var sheet = MySheet();
        return JobMoves.Mine().Select(j => (J: j, Set: Setup(sheet, j))).Where(x => x.Set.Use).Select(x => Move.From(x.J, x.Set)).Where(Vitals.Outside).ToList();
    }

    /// <summary>What you've renamed, put under another menu or left out, so your profile lists your moves the way you have them.</summary>
    public static Dictionary<string, string> Own()
    {
        var all = new Dictionary<string, string>();
        var sheet = MySheet();
        if (Plugin.Ot.LocalPlayer?.ClassJob.RowId != BattleStats.Job) return MyCard()?.Characteristics.Moves ?? all;
        foreach (var j in JobMoves.Mine())
        {
            if (!sheet.For(Job).TryGetValue(j.Name, out var m)) continue;
            m = Setup(sheet, j);
            if (!m.Use) all[j.Id.ToString()] = "-";
            else if (m.Called.Trim() != "" || m.Group >= 0) all[j.Id.ToString()] = $"{m.Group}:{m.Called.Trim()}";
        }
        if (sheet.For(Job).TryGetValue("Overdrive", out var od) && od.Called.Trim() != "") all["od"] = "4:" + od.Called.Trim();
        return all;
    }

    /// <summary>What the others need to know about you before a battle.</summary>
    public static object Sheet() => new { n = MyCard()?.DisplayName(Plugin.Ot.LocalPlayer?.Name.TextValue ?? "") ?? "", p = new[] { 5, 5, 5, 5, 5, 5 }, r = Fight.Rules + 100 * (Plugin.Ot.LocalPlayer?.ClassJob.RowId ?? 0), w = Setup(MySheet(), "Victory pose").Action, v = Cfg.VictorySong, c = Vitals.Now(Vitals.Mine), q = Points.Sent(Plugin.Ot.LocalPlayer?.ClassJob.RowId ?? 0) };

    private bool Begin()
    {
        note = CombatStage.CantStart();
        if (note != "") return false;
        var list = new List<Fighter>();
        list.Add(Mine());
        foreach (var e in others)
        {
            if (Plugin.Ot.All(x => x.GameObjectId != e.Id)) { note = $"{e.Name} isn't here any more."; return false; }
            var f = new Fighter { Name = e.Name, Ours = e.Ours, ObjectId = e.Id, Points = [.. LevelPoints[e.Ours ? 2 : e.Level]], Boss = !e.Ours && e.Level == 4, Kind = Plugin.Ot.SearchById(e.Id) is { } it ? Kin.Of(it) : 0, HpTimes = e.Ours ? 1 : Fight.FoeHp(1, others.Count(x => !x.Ours), e.Level == 4), Picture = PictureOf(e.Id) };
            f.Moves.AddRange(FoeMoves.For(f));
            list.Add(f);
        }
        if (list.All(f => f.Ours)) { note = "Add someone to fight."; return false; }
        Plugin.Config.Save();
        var me = Plugin.Ot.LocalPlayer!.Position;
        if (!CombatStage.CloseEnough(Plugin.Ot.Where(o => list.Any(f => !f.Ours && f.ObjectId == o.GameObjectId)).OrderBy(o => Vector3.Distance(o.Position, me)).FirstOrDefault())) { note = "Move closer to start."; return false; }
        // with a party it's always them that's asked, even before the list's had time to say who can come
        if (!Cfg.WithParty || MainWindow.Together().Count <= 1 || matesAsked && !Together) return CombatStage.Start(list);
        // whoever's coming plays themselves
        list.RemoveAll(f => f.Me || mates.Any(m => m.Ready && Plugin.Ot.FirstOrDefault(o => o.GameObjectId == f.ObjectId) is Dalamud.Game.ClientState.Objects.SubKinds.IPlayerCharacter p && p.Name.TextValue == m.Name));
        Duel.AskParty(list);
        return true;
    }

    // ---------- your party ----------

    private List<DuelMate> mates = [];
    private DateTime nextMates = DateTime.MinValue;
    private string matesNote = "";
    private bool matesAsked;

    /// <summary>It'll be you and whoever says yes, rather than only you.</summary>
    private bool Together => Cfg.WithParty && mates.Any(m => m.Ready);

    /// <summary>Who in your party could come, and what's stopping the others.</summary>
    private bool Party(float w)
    {
        if (MainWindow.Together().Count <= 1) { mates = []; matesAsked = false; return false; }
        if (DateTime.UtcNow > nextMates)
        {
            nextMates = DateTime.UtcNow.AddSeconds(8);
            Duel.LookParty(l => { (mates, matesNote, matesAsked) = (l, "", true); }, e => matesNote = e);
        }
        var with = Cfg.WithParty;
        var changed = ImGui.Checkbox("Fight with your party", ref with);
        if (changed) Cfg.WithParty = with;
        if (!with) return changed;
        if (matesNote != "") ImGui.TextColored(Orange, matesNote);
        else if (!matesAsked) ImGui.TextColored(Soft, "Looking...");
        foreach (var m in mates)
        {
            ImGui.TextColored(m.Ready ? White : Soft, "   " + Disguise.Of(m.Display == "" ? m.Name : m.Display));
            ImGui.SameLine(260 * S);
            ImGui.TextColored(m.Ready ? Gold : Soft, m.Ready ? "Will be asked" : m.Why);
        }
        if (mates.Count(m => m.Ready) >= Fight.Front) ImGui.TextColored(Soft, "Three fight at a time. The others wait to be switched in.");
        return changed;
    }

    /// <summary>Someone's Commsphere picture, if they have a profile you can see.</summary>
    public static string PictureOf(ulong id)
    {
        try
        {
            if (Plugin.Ot.FirstOrDefault(x => x.GameObjectId == id) is not Dalamud.Game.ClientState.Objects.SubKinds.IPlayerCharacter p) return "";
            string name = p.Name.TextValue, world = p.HomeWorld.Value.Name.ExtractText();
            return Plugin.Cache.Get(name, world) is { Found: true } prof && !MainWindow.IsMatureHidden(Configuration.Key(name, world), prof.Card) ? ImageCache.PortraitUrl(prof.Status, prof.Card) : "";
        }
        catch { return ""; }
    }

    public override void Draw()
    {
        GameCursor.Mark();
        S = ImGuiHelpers.GlobalScale;
        Fs = 1;
        Options.PushFieldStyle();
        if (CombatStage.Busy)
        {
            ImGui.TextColored(Soft, "A battle is going on.");
            if (Options.Btn("Call it off")) CombatStage.Stop();
        }
        else Body();
        Options.PopFieldStyle();
        ClearFs();
    }

    private static void Head(string s)
    {
        ImGui.Dummy(new Vector2(1, 6 * S));
        using (Use(Menu)) ImGui.TextColored(Gold, s);
    }

    private void Body()
    {
        var save = false;
        var w = ImGui.GetContentRegionAvail().X;
        ImGui.TextColored(Soft, "Against NPCs, monsters and striking dummies.");
        ImGui.SameLine(0, 12 * S);
        if (Options.SmallBtn("Help##setup")) Plugin.Tutorial.Open("fight");

        Head("Your side");
        ImGui.TextColored(White, Disguise.Of(MyCard()?.DisplayName(Plugin.Ot.LocalPlayer?.Name.TextValue ?? "") ?? Plugin.Ot.LocalPlayer?.Name.TextValue ?? "You"));
        save |= Party(w);
        People(true, w);
        if (Options.Btn("Add your target##ours")) Add(true);
        Head("Other side");
        People(false, w);
        if (Options.Btn("Add your target##theirs")) Add(false);

        ImGui.Dummy(new Vector2(1, 8 * S));
        if (Options.Btn(Together ? "Ask your party" : "Start the battle", new Vector2(200 * S, 34 * S)) && Begin()) IsOpen = false;
        if (note != "") { ImGui.SameLine(); ImGui.TextColored(Orange, note); }

        var sheet = MySheet();
        var mineIs = new Characteristics { Kit = Kit.Battle, Class = BattleStats.Job, Plus = Points.Plus(BattleStats.Job) };
        var (hp, mp) = BattleStats.Pools(mineIs);
        Head("Your stats");
        ImGui.TextColored(Soft, "Your class starts you off, and the points are yours to spend. Battles only ever use these.\nDuring one, point at anyone to see theirs.");
        ImGui.TextColored(White, "HP"); ImGui.SameLine(110 * S); ImGui.TextColored(Gold, $"{Vitals.Of(Vitals.Mine.Hp, hp)} / {hp}");
        ImGui.SameLine(220 * S); ImGui.TextColored(White, "MP"); ImGui.SameLine(330 * S); ImGui.TextColored(Gold, $"{Vitals.Of(Vitals.Mine.Mp, mp)} / {mp}");
        ImGui.TextColored(White, "Overdrive"); ImGui.SameLine(110 * S); ImGui.TextColored(Gold, $"{Vitals.Mine.Od / 10}%");
        if (Vitals.Mine.Ails.Count > 0) { ImGui.SameLine(220 * S); ImGui.TextColored(Orange, string.Join(", ", Vitals.Mine.Ails.Select(a => $"{a.Key} ({Math.Max(1, Math.Ceiling((a.Value - DateTime.UtcNow).TotalMinutes)):0} min)"))); }
        ImGui.TextColored(Soft, "These carry over from battle to battle and come back slowly in between. To be quicker, heal with your abilities or items, or target an aetheryte beside you.");
        var eight = Points.Stats;
        for (var i = 0; i < eight.Length; i++)
        {
            var x = i % 2 * 290 * S;
            if (i % 2 == 1) ImGui.SameLine(x);
            ImGui.TextColored(White, Labels.StatPresets[i]);
            if (ImGui.IsItemHovered()) ImGui.SetTooltip(StatHelp[i]);
            ImGui.SameLine(x + 130 * S);
            StatStep(i, -1);
            ImGui.SameLine(x + 164 * S);
            ImGui.TextColored(Points.Differs(i) ? Aqua : Gold, eight[i].ToString());
            if (ImGui.IsItemHovered()) ImGui.SetTooltip(Worth(i, eight[i]));
            ImGui.SameLine(x + 194 * S);
            StatStep(i, 1);
        }

        ImGui.TextColored(Points.Spare > 0 ? Orange : Soft, PointsNote);
        ImGui.SameLine(0, 12 * S);
        if (Options.SmallBtn("Clear##points")) Points.Clear();
        if (Points.Changed) { ImGui.SameLine(0, 8 * S); if (Options.SmallBtn("Class's own##points")) Points.Reset(); }

        if (BattleItems.Have() is { Count: > 0 } items)
        {
            Head("Your items");
            for (var i = 0; i < items.Count; i++)
            {
                if (i % 2 == 1) ImGui.SameLine(330 * S);
                ImGui.TextColored(Gold, $"{items[i].Count}x"); ImGui.SameLine(0, 6 * S); ImGui.TextColored(White, items[i].Move.Name); ImGui.SameLine(0, 8 * S); ImGui.TextColored(Soft, items[i].Move.Hurts > 0 ? $"{items[i].Move.Hurts} damage" : items[i].Move.Gives);
            }
        }

        Portrait(ref save);
        var job = JobMoves.Mine();
        var jobName = Plugin.Ot.LocalPlayer?.ClassJob.Value.Name.ExtractText() ?? "";
        Head($"Your moves  \u00B7  {(jobName == "" ? "" : char.ToUpperInvariant(jobName[0]) + jobName[1..])}");
        ImGui.TextColored(Soft, "Your job's actions. What each one does is fixed. The name, the menu it's under and how it looks\nare yours. Every job keeps its own setup.");
        save |= MoveRow(sheet, "Attack", "Medium damage to an enemy.", w);
        foreach (var j in job) save |= MoveRow(sheet, j.Name, "", w, j);
        save |= MoveRow(sheet, "Overdrive", new Move("", MoveKind.Overdrive).Does, w);
        VictoryRow(Setup(sheet, "Victory pose"), w);
        if (job.Count == 0) ImGui.TextColored(Soft, "This job has no combat actions.");
        AnimPicker(ref save);

        Head("Music");
        save |= Song("Battle", "battle", Cfg.BattleSongs.Count == 0 ? "The game's boss themes, at random" : string.Join(", ", Cfg.BattleSongs.Select(x => ThemeSong.NameOf(x))));
        save |= Song("Defeat", "defeat", Cfg.DefeatSong == 0 ? "Silence" : ThemeSong.NameOf(Cfg.DefeatSong));
        if (Options.Btn("Open the battle music folder"))
            try { Directory.CreateDirectory(BattleMusic.Folder); System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(BattleMusic.Folder) { UseShellExecute = true }); }
            catch (Exception e) { note = e.Message; }
        ImGui.TextColored(Soft, "Your own files play instead: battle, victory or defeat at the start\nof the name, like battle 2.mp3. Several battle files play at random.\nSounds too: glass, hit, critical and miss.");
        foreach (var (label, key) in new[] { ("Glass", "glass"), ("Hit", "hit"), ("Critical", "critical"), ("Miss", "miss") })
        {
            if (Options.SmallBtn($"Hear {label.ToLowerInvariant()}")) Sfx.PlayBuiltIn(key);
            ImGui.SameLine();
        }
        ImGui.NewLine();
        SongPicker(ref save);

        Head("Options");
        bool a1 = Cfg.WaitForPost, a2 = Cfg.TheirsAuto, a3 = Cfg.Camera, a4 = Cfg.Glass, a5 = Cfg.Music;
        if (ImGui.Checkbox("Your move waits for your post (/echo works for testing)", ref a1)) { Cfg.WaitForPost = a1; save = true; }
        if (ImGui.Checkbox("The other side picks its own moves", ref a2)) { Cfg.TheirsAuto = a2; save = true; }
        if (ImGui.Checkbox("Battle camera", ref a3)) { Cfg.Camera = a3; save = true; }
        if (ImGui.Checkbox("Screen shatters at the start", ref a4)) { Cfg.Glass = a4; save = true; }
        var a6 = Cfg.ClearScreen;
        if (ImGui.Checkbox("Hide everything but the chat during a battle", ref a6)) { Cfg.ClearScreen = a6; save = true; }
        if (ImGui.Checkbox("Battle music", ref a5)) { Cfg.Music = a5; save = true; }
        var a8 = Cfg.HideName;
        if (ImGui.Checkbox("Hide my name (for recording, only on your screen)", ref a8)) { Cfg.HideName = a8; save = true; Disguise.Tick(true); }
        if (Cfg.HideName || Cfg.HideEveryone)
        {
            ImGui.SameLine();
            ImGui.SetNextItemWidth(130 * S);
            var shown = Cfg.HideNameAs;
            if (ImGui.InputTextWithHint("##hideas", "Shown as", ref shown, 24)) { Cfg.HideNameAs = shown; save = true; Disguise.Tick(true); }
        }
        var a9 = Cfg.HideEveryone;
        if (ImGui.Checkbox("Hide everyone's name, world and Free Company (for recording, only on your screen)", ref a9)) { Cfg.HideEveryone = a9; save = true; Disguise.Tick(true); }
        if (Cfg.MenuX >= 0 && Options.Btn("Put the battle menu back")) { Cfg.MenuX = Cfg.MenuY = -1; save = true; }

        if (!Plugin.Session.Moderator) { if (save) Plugin.Config.Save(); return; }
        Head("Testing");
        ImGui.TextColored(Soft, "Only moderators see this. Everything here is for you alone: to give things to others, use Moderation, Tools. Test items and a full overdrive aren't used against other players.");
        var a7 = Cfg.FullOverdrive;
        if (ImGui.Checkbox("Start with a full overdrive", ref a7)) { Cfg.FullOverdrive = a7; save = true; }
        var v = Vitals.Mine;
        foreach (var (label, item) in new[] { ("5 Potions", "Potion"), ("5 Hi-Potions", "Hi-Potion"), ("5 Ethers", "Ether"), ("5 Phoenix Downs", "Phoenix Down"), ("5 Antidotes", "Antidote") })
        {
            if (Options.SmallBtn($"{label}##give")) { v.Given[item] = Math.Min(99, v.Given.GetValueOrDefault(item) + 5); save = true; }
            ImGui.SameLine();
        }
        if (Options.SmallBtn("Take them back")) { v.Given.Clear(); save = true; }
        if (v.Given.Any(g => g.Value > 0)) ImGui.TextColored(Soft, "You have: " + string.Join(", ", v.Given.Where(g => g.Value > 0).Select(g => $"{g.Value} {g.Key}")));
        if (Options.SmallBtn("Halve my HP and MP")) { (v.Hp, v.Mp) = (Math.Max(1, v.Hp / 2), v.Mp / 2); save = true; }
        ImGui.SameLine();
        if (Options.SmallBtn("Poison me")) { v.Ails[nameof(Ail.Poison)] = DateTime.UtcNow.AddMinutes(3); v.Bitten = DateTime.UtcNow; save = true; }
        ImGui.SameLine();
        if (Options.SmallBtn("Random battle now")) Wander.Now();
        ImGui.SameLine();
        if (Options.SmallBtn("Fill my overdrive")) { v.Od = 1000; save = true; }
        ImGui.SameLine();
        if (Options.SmallBtn("Restore everything")) { Vitals.Restore(v); v.Used.Clear(); save = true; }
        if (save) Plugin.Config.Save();
    }

    /// <summary>The close-up of you in the turn order: found by itself, or framed by hand.</summary>
    private static void Portrait(ref bool save)
    {
        if (Plugin.Session.Current is not { } c) return;
        var url = ImageCache.PortraitUrl(c.Status, MyCard());
        if (url == "") return;
        Head("Your turn order picture");
        var size = new Vector2(140, 90) * S;
        var frame = Cfg.Frames.GetValueOrDefault(url);
        var p = ImGui.GetCursorScreenPos();
        DL.AddRectFilled(p, p + size, U(0.46f, 0.49f, 0.63f, 1));
        if (frame is { Length: 3 })
        {
            // straight from the whole picture while you move it about
            if (ImageCache.Get(url) is { Width: > 0, Height: > 0 } full)
            {
                var half = new Vector2(frame[2], frame[2] * full.Width * 45f / 70f / full.Height) / 2;
                var mid = new Vector2(frame[0], frame[1]);
                DL.AddImage(full.Handle, p, p + size, mid - half, mid + half);
            }
        }
        else if (ImageCache.GetFace(url, 140, 90) is { } auto) DL.AddImage(auto.Handle, p, p + size, Vector2.Zero, Vector2.One);
        DL.AddRect(p, p + size, U(0.04f, 0.03f, 0.05f, 1), 0, ImDrawFlags.None, 2 * S);
        ImGui.Dummy(size);
        ImGui.SameLine();
        ImGui.BeginGroup();
        if (frame is not { Length: 3 })
        {
            if (Options.Btn("Frame it myself")) { Cfg.Frames[url] = [.. ImageCache.Framed.GetValueOrDefault(url) ?? [0.5f, 0.25f, 0.5f]]; save = true; }
        }
        else
        {
            save |= Slide("Zoom", ref frame[2], 0.05f, 1f) | Slide("Across", ref frame[0], 0f, 1f) | Slide("Down", ref frame[1], 0f, 1f);
            if (Options.SmallBtn("Automatic")) { Cfg.Frames.Remove(url); save = true; }
        }
        ImGui.EndGroup();

        static bool Slide(string label, ref float v, float lo, float hi)
        {
            ImGui.SetNextItemWidth(200 * S);
            var changed = ImGui.SliderFloat(label, ref v, lo, hi, "");
            return changed;
        }
    }

    private void People(bool ours, float w)
    {
        foreach (var e in others.Where(e => e.Ours == ours).ToList())
        {
            ImGui.PushID(e.Id.ToString());
            ImGui.TextColored(White, e.Name);
            if (!ours) { ImGui.SameLine(w - 220 * S); Options.Dropdown("##lvl", "How tough", ref e.Level, Levels, 130 * S); }
            ImGui.SameLine(w - 70 * S);
            if (Options.SmallBtn("Remove")) { others.Remove(e); packed = false; }
            ImGui.PopID();
        }
    }

    internal static readonly string[] Groups = ["Skill", "Special", "White Magic", "Black Magic", "Overdrive", "Summon"];     // the first four as on your profile
    /// <summary>The menu one of a class's actions is under until somebody moves it.</summary>
    internal static int Usual(JobMove j) => Guests.Summons(j.Id) ? 5 : j.Kind switch { MoveKind.Special => 1, MoveKind.White => 2, MoveKind.Black => 3, _ => 0 };
    internal static readonly string[] HitCounts = ["Hits: auto", "1 hit", "2 hits", "3 hits", "4 hits", "5 hits", "6 hits", "7 hits", "8 hits"];

    /// <summary>One move: on or off, your name for it, its menu, its looks; and underneath, what it is and does.</summary>
    private bool MoveRow(FightSheet sheet, string name, string does, float w, JobMove? job = null)
    {
        var m = job != null ? Setup(sheet, job) : Setup(sheet, name);
        var save = false;
        ImGui.PushID(name);
        if (name == "Attack") { ImGui.Dummy(new Vector2(ImGui.GetFrameHeight())); }
        else
        {
            var use = m.Use;
            if (ImGui.Checkbox("##use", ref use)) { m.Use = use; save = true; }
            if (ImGui.IsItemHovered()) ImGui.SetTooltip("In your battle menu");
        }
        ImGui.SameLine();
        var x = ImGui.GetCursorPosX();
        if (name == "Attack") ImGui.TextColored(White, name);
        else
        {
            ImGui.SetNextItemWidth(w * 0.26f);
            var called = m.Called;
            if (ImGui.InputTextWithHint("##called", name, ref called, 32)) m.Called = called;
            if (ImGui.IsItemDeactivatedAfterEdit()) save = true;
            if (ImGui.IsItemHovered()) ImGui.SetTooltip("Your name for it");
        }
        ImGui.SameLine(w * 0.33f);
        if (job != null)
        {
            var g = m.Group is >= 0 and <= 5 ? m.Group : Usual(job);
            if (Options.Dropdown("##group", "The menu it's under", ref g, Groups, w * 0.16f)) { m.Group = g; save = true; }
        }
        ImGui.SameLine(w * 0.51f);
        if (Options.SmallBtn($"{Fit(m.Action == 0 ? "Animation" : LookName(m.Action), w * 0.15f)}##an")) { pickFor = m; pickName = name; pickEffects = pickVictory = pickMain = false; search = ""; openAnim = true; }
        if (ImGui.IsItemHovered()) ImGui.SetTooltip("The movement: any action, or an emote");
        ImGui.SameLine(w * 0.69f);
        if (Options.SmallBtn($"{Fit(m.Effects == 0 ? "Effects" : LookName(m.Effects), w * 0.14f)}##fx")) { pickFor = m; pickName = name; pickEffects = true; pickVictory = pickMain = false; search = ""; openAnim = true; }
        if (ImGui.IsItemHovered()) ImGui.SetTooltip("The VFX and sounds: its own, or another action's");
        ImGui.SameLine(w * 0.86f);
        var seen = CombatStage.Seen(m.Effects != 0 ? m.Effects : m.Action != 0 ? m.Action : job?.Id ?? 0);
        var counts = HitCounts;
        if (seen > 0) { counts = [.. HitCounts]; counts[0] = $"Auto ({seen})"; }
        var hits = Math.Clamp(m.Hits, 0, 8);
        if (Options.Dropdown("##hits", "How many times it's seen to strike. The damage is the same.", ref hits, counts, w * 0.13f)) { m.Hits = hits; save = true; }

        var (what, cost) = job == null ? (does, 0) : Move.From(job, m) is var mv ? (mv.Does, mv.Cost) : ("", 0);
        ImGui.SetCursorPosX(x);
        ImGui.TextColored(m.Use ? Soft : Soft with { W = 0.5f }, (job != null && m.Called.Trim() != "" ? name + ": " : "") + what + (cost > 0 ? $"  {cost} MP." : ""));
        ImGui.PopID();
        return save;
    }

    private string poseNote = "";

    private void VictoryRow(MoveSetup m, float w)
    {
        ImGui.Dummy(new Vector2(ImGui.GetFrameHeight()));
        ImGui.SameLine();
        var x = ImGui.GetCursorPosX();
        ImGui.TextColored(White, "Victory pose");
        ImGui.SameLine(w * 0.51f);
        if (Options.SmallBtn($"{Fit(WinPoses.NameOf(m.Action), w * 0.24f)}##victory")) { pickFor = m; pickName = "Victory pose"; pickEffects = pickMain = false; pickVictory = true; search = ""; poseNote = ""; openAnim = true; }
        ImGui.SameLine(w * 0.78f);
        if (Options.SmallBtn("Try it##victory")) poseNote = CombatStage.Try(m.Action) ? "" : m.Action >= WinPoses.Class && !WinPoses.Penumbra ? "Another class's movements need Penumbra." : "Can't play it right now.";
        ImGui.SetCursorPosX(x);
        ImGui.TextColored(poseNote != "" ? Orange : Soft, poseNote != "" ? poseNote : "Any class's victory pose, or an emote.");
    }

    // ---------- picking the animation ----------

    private bool openAnim, openSong;
    private static List<(uint Id, string Name, string Job)>? actions;

    private static string LookName(uint id) => id >= Move.Emote ? Cues.EmoteList().FirstOrDefault(e => e.Id == id - Move.Emote).Name ?? "Emote" : Actions().FirstOrDefault(a => a.Id == id).Name ?? $"#{id}";

    private static List<(uint Id, string Name, string Job)> Actions()
    {
        if (actions != null) return actions;
        actions = [];
        foreach (var a in Plugin.Dm.GetExcelSheet<ActionRow>())
        {
            try
            {
                if (!a.IsPlayerAction || a.AnimationEnd.RowId is 0 or > 60000) continue;
                var n = a.Name.ExtractText();
                if (n != "") actions.Add((a.RowId, n, a.ClassJob.ValueNullable?.Abbreviation.ExtractText() ?? ""));
            }
            catch { }
        }
        actions = actions.OrderBy(a => a.Name, StringComparer.OrdinalIgnoreCase).ToList();
        return actions;
    }

    private MoveSetup? pickFor;
    private string pickName = "";
    private bool pickEffects, pickEmotes, pickVictory;

    /// <summary>Everything about you that can be given another look: your plain attack, your class's actions and your Overdrive.</summary>
    public static List<(string Name, JobMove? Job, MoveSetup Set, Move Move)> Looks()
    {
        if (Plugin.Ot.LocalPlayer == null) return [];
        var sheet = MySheet();
        var (hit, own) = (Setup(sheet, "Attack"), Setup(sheet, "Overdrive"));
        return
        [
            ("Attack", null, hit, Move.Attack with { Action = hit.Action }),
            .. JobMoves.Mine().Select(j => (j.Name, (JobMove?)j, Set: Setup(sheet, j))).Select(x => (x.Name, x.Item2, x.Set, Move.From(x.Item2!, x.Set))),
            ("Overdrive", null, own, new Move(own.Called.Trim() is { Length: > 0 } n ? n : "Overdrive", MoveKind.Overdrive) { Action = own.Action }),
        ];
    }

    internal static string LookOf(uint id, string none) => id == 0 ? none : LookName(id);

    private bool pickMain;          // it was asked for from the main window, so that's where it opens

    internal void Pick(MoveSetup m, string name, bool effects) => (pickFor, pickName, pickEffects, pickVictory, search, openAnim, pickMain) = (m, name, effects, false, "", true, true);

    internal void Picker(ref bool save) { if (pickMain) Choose(ref save); }

    private void AnimPicker(ref bool save) { if (!pickMain) Choose(ref save); }

    private void Choose(ref bool save)
    {
        if (openAnim) { ImGui.OpenPopup("##animpick"); openAnim = false; pickEmotes = !pickEffects && pickFor?.Action is >= Move.Emote and < WinPoses.Class; }
        ImGui.SetNextWindowSize(new Vector2(320, 380) * S);
        if (!ImGui.BeginPopup("##animpick")) return;
        if (pickFor is not { } m) { ImGui.EndPopup(); return; }
        Options.VioletTitle(pickVictory ? pickName : $"{pickName}: {(pickEffects ? "effects" : "animation")}");
        if (!pickEffects)
        {
            if (ImGui.RadioButton(pickVictory ? "Classes" : "Actions", !pickEmotes)) pickEmotes = false;
            ImGui.SameLine();
            if (ImGui.RadioButton("Emotes", pickEmotes)) pickEmotes = true;
        }
        ImGui.SetNextItemWidth(-1);
        if (ImGui.IsWindowAppearing()) ImGui.SetKeyboardFocusHere();
        ImGui.InputTextWithHint("##animsearch", pickEmotes && !pickEffects ? "Search your emotes" : pickVictory ? "Search classes" : "Search actions, or a job like SAM", ref search, 40);
        var now = pickEffects ? m.Effects : m.Action;
        uint? chosen = null;
        if (ImGui.BeginChild("##animlist", new Vector2(0, 0)))
        {
            if (ImGui.Selectable(pickEffects ? "The animation's own" : pickVictory ? "Your class's own" : "The usual one", now == 0)) chosen = 0;
            var q = search.Trim();
            if (pickEmotes && !pickEffects)
            {
                foreach (var (id, name) in Cues.EmoteList())
                    if ((q == "" || name.Contains(q, StringComparison.OrdinalIgnoreCase)) && Known(id) && ImGui.Selectable($"{name}##e{id}", now == Move.Emote + id)) chosen = Move.Emote + id;
            }
            else if (pickVictory)
            {
                foreach (var (job, name) in WinPoses.Classes())
                    if ((q == "" || name.Contains(q, StringComparison.OrdinalIgnoreCase)) && ImGui.Selectable($"{name}##w{job}", now == WinPoses.Class + job)) chosen = WinPoses.Class + job;
            }
            else
                foreach (var (id, name, job) in Actions())
                {
                    if (q != "" && !name.Contains(q, StringComparison.OrdinalIgnoreCase) && !job.Equals(q, StringComparison.OrdinalIgnoreCase)) continue;
                    if (ImGui.Selectable($"{name}{(job != "" ? $"  ({job})" : "")}##{id}", now == id)) chosen = id;
                }
        }
        ImGui.EndChild();
        if (chosen is { } c)
        {
            if (pickEffects) m.Effects = c; else m.Action = c;
            save = true;
            // shown on you as you pick it
            if (!pickEffects && (pickVictory || c != 0))
            {
                var shown = pickVictory ? CombatStage.Try(c) : CombatStage.Try(0, c);
                poseNote = shown ? "" : WinPoses.Penumbra ? "Can't play it right now." : "Another class's movements need Penumbra.";
            }
            ImGui.CloseCurrentPopup();
        }
        ImGui.EndPopup();
    }

    private static unsafe bool Known(uint emote)
    {
        var u = FFXIVClientStructs.FFXIV.Client.Game.UI.UIState.Instance();
        return u == null || u->IsEmoteUnlocked((ushort)emote);
    }

    // ---------- picking tracks ----------

    private bool Song(string label, string which, string now)
    {
        var changed = false;
        ImGui.TextColored(White, label);
        ImGui.SameLine(90 * S);
        ImGui.TextColored(Soft, now);
        if (!ThemeSong.Orchestrion && which != "victory") return false;
        ImGui.SameLine();
        if (Options.SmallBtn($"Pick##{which}")) { songFor = which; songSearch = ""; openSong = true; songMain = false; }
        if (which == "battle" ? Cfg.BattleSongs.Count > 0 : which == "victory" ? Cfg.VictorySong != 0 : Cfg.DefeatSong != 0)
        {
            ImGui.SameLine();
            if (Options.SmallBtn($"Clear##{which}"))
            {
                if (which == "battle") Cfg.BattleSongs.Clear(); else if (which == "victory") Cfg.VictorySong = 0; else Cfg.DefeatSong = 0;
                changed = true;
            }
        }
        return changed;
    }

    private bool songMain;

    /// <summary>Choosing a victory theme from Settings.</summary>
    internal void PickVictory() => (songFor, songSearch, openSong, songMain) = ("victory", "", true, true);
    internal void VictoryPicker(ref bool save) { if (songMain) Songs(ref save); }
    private void SongPicker(ref bool save) { if (!songMain) Songs(ref save); }

    private void Songs(ref bool save)
    {
        if (openSong) { ImGui.OpenPopup("##battlesong"); openSong = false; }
        ImGui.SetNextWindowSize(new Vector2(360, 360) * S);
        if (!ImGui.BeginPopup("##battlesong")) { songMain = false; return; }
        ImGui.SetNextItemWidth(-1);
        if (ImGui.IsWindowAppearing()) ImGui.SetKeyboardFocusHere();
        ImGui.InputTextWithHint("##songsearch", "Search songs or places", ref songSearch, 80);
        if (ImGui.BeginChild("##songlist", new Vector2(0, 0)))
        {
            var q = songSearch.Trim();
            if (songFor == "victory")
                foreach (var (id, name) in BattleMusic.Fanfares)
                {
                    if (q != "" && !name.Contains(q, StringComparison.OrdinalIgnoreCase)) continue;
                    if (!ImGui.Selectable($"{name}##own{id}", Cfg.VictorySong == id || id == BattleMusic.GameFanfare && Cfg.VictorySong == 0)) continue;
                    (Cfg.VictorySong, save) = (id, true);
                    ImGui.CloseCurrentPopup();
                }
            foreach (var t in ThemeSong.Tracks())
            {
                if (q != "" && !t.Name.Contains(q, StringComparison.OrdinalIgnoreCase) && !t.Where.Contains(q, StringComparison.OrdinalIgnoreCase)) continue;
                var on = songFor switch { "battle" => Cfg.BattleSongs.Contains(t.Id), "victory" => Cfg.VictorySong == t.Id, _ => Cfg.DefeatSong == t.Id };
                if (!ImGui.Selectable($"{t.Name}##{t.Id}", on)) continue;
                save = true;
                // several battle tracks can be on at once, so that list stays open
                if (songFor == "battle") { if (!Cfg.BattleSongs.Remove(t.Id)) Cfg.BattleSongs.Add(t.Id); }
                else { if (songFor == "victory") Cfg.VictorySong = t.Id; else Cfg.DefeatSong = t.Id; ImGui.CloseCurrentPopup(); }
            }
        }
        ImGui.EndChild();
        ImGui.EndPopup();
    }
}
