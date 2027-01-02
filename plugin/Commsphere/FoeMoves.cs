using System.Text.Json;
using FFXIVClientStructs.FFXIV.Client.Game.Character;
using GameObj = FFXIVClientStructs.FFXIV.Client.Game.Object.GameObject;
using ActionRow = Lumina.Excel.Sheets.Action;

namespace Commsphere;

/// <summary>
/// What monsters and NPCs can really do. The game never says which creature has which move, so it comes from three places, the
/// surest first: what this one's been seen using near you, what's known about it (Data/foes.txt), and what others that look just
/// like it do. The rest of its kind come last, and only for what isn't down to being a different sort: the sprites are all one
/// body, but a water sprite has no business casting Thunder. People go by the weapon they're holding. With none of those, it only has its attack.
/// </summary>
public static unsafe class FoeMoves
{
    private const int Most = 5;
    private static readonly Dictionary<uint, uint[]> known = [];           // by BNpcBase
    private static readonly Dictionary<(int Type, int Model), uint[]> kin = [];
    private static readonly HashSet<(int Type, int Model)> flies = [];
    private static readonly Dictionary<int, uint[]> looks = [];            // by ModelChara: one colour of a kind
    private static readonly Dictionary<int, byte> elements = [];           // the looks that have an element of their own

    private static readonly (byte Element, System.Text.RegularExpressions.Regex Says)[] Words =
    [
        (1, new(@"\b(fire|flame|burn|wildfire|kindl|magma|lava|ember|blaz|pyr|cinder|scorch|infern|molten)")), (2, new(@"\b(ice\b|iceb|icec|icy|frost|glaci|snow|froz|freez|rime|hail|blizzard|cold|chill)")),
        (3, new(@"\b(wind|storm|gale|aero|zephyr|tornado|gust|whirl)")), (4, new(@"\b(earth|stone|rock|sand|mud|clay|soil|terra|quake|boulder)")),
        (5, new(@"\b(lightning|thunder|volt|levin|electr|spark|bolt|shock)")), (6, new(@"\b(water|seawater|aqua|tide|tidal|wave|sea\b|rain|bog|marsh|river|brin|flood|geyser)")),
    ];

    /// <summary>The element a name speaks of, 1 fire to 6 water as the game counts them; 0 for none.</summary>
    public static byte ElementOf(string name) => Words.FirstOrDefault(w => w.Says.IsMatch(name.ToLowerInvariant())).Element;

    // the plain spell of each, for a sprite or an elemental that nothing else is known about
    private static readonly uint[] Spells = [0, 966, 967, 969, 970, 968, 971];

    /// <summary>Whether something another sort of its kind does could be its own: anything with no element, or its own one.</summary>
    public static bool Fits(byte aspect, string action, byte mine)
    {
        if (aspect is >= 1 and <= 6) return aspect == mine;
        return mine == 0 || ElementOf(action) is var says && (says == 0 || says == mine);
    }

    private static bool Fits(uint action, byte mine) =>
        Plugin.Dm.GetExcelSheet<ActionRow>(Dalamud.Game.ClientLanguage.English).TryGetRow(action, out var a) && Fits(a.Aspect, a.Name.ExtractText(), mine);

    /// <summary>Its movement is made for another body altogether, so it isn't this one's.</summary>
    private static bool Foreign(uint action, int type, int model)
    {
        if (!Plugin.Dm.GetExcelSheet<ActionRow>().TryGetRow(action, out var a) || !Plugin.Dm.GetExcelSheet<Lumina.Excel.Sheets.ActionTimeline>().TryGetRow((uint)a.AnimationEnd.RowId, out var t)) return false;
        var m = System.Text.RegularExpressions.Regex.Match(t.Key.ExtractText(), @"^mon_sp/([md])(\d+)/");
        return m.Success && (m.Groups[1].Value == "m" ? 3 : 2, int.Parse(m.Groups[2].Value)) != (type, model);
    }
    private static bool loaded;

    /// <summary>A kind that's never on its feet: sprites, bombs, bats and the like.</summary>
    public static bool Flies(int model)
    {
        try { Load(); }
        catch (Exception e) { Plugin.Log.Debug("Commsphere: " + e.Message); }
        return Plugin.Dm.GetExcelSheet<Lumina.Excel.Sheets.ModelChara>().TryGetRow((uint)Math.Max(0, model), out var m) && flies.Contains((m.Type, m.Model));
    }

    public static List<Move> For(Fighter f)
    {
        var list = new List<Move> { Move.Attack };
        // a player brings their own
        if (Roles.For(f.Role) is { Moves.Count: > 0 } r)
        {
            var own = r.Moves.Select(m => m.Move()).ToList();
            return own.Any(m => m.Kind == MoveKind.Attack) ? own : [Move.Attack, .. own];
        }
        try
        {
            Load();
            if (Plugin.Ot.FirstOrDefault(o => o.GameObjectId == f.ObjectId) is not { Address: not 0 } o) return list;
            var body = (Character*)o.Address;
            var kindId = ((GameObj*)o.Address)->BaseId;
            var from = "nothing";
            var name = (o as Dalamud.Game.ClientState.Objects.Types.ICharacter)?.NameId ?? 0;
            void Add(IEnumerable<uint> ids, string what)
            {
                foreach (var id in ids)
                    if (list.Count <= Most && (what.EndsWith("seen doing") || Can(body, id)) && Read(id, seen.GetValueOrDefault(name)?.GetValueOrDefault(id) ?? "") is { } m && list.All(x => x.Name != m.Name)) { list.Add(m); from = what; }
            }
            void Own((uint Id, string Did)[] l, string what)
            {
                foreach (var (id, did) in l)
                    if (list.Count <= Most && (did != "" || Can(body, id, true)) && Read(id, did != "" ? did : seen.GetValueOrDefault(name)?.GetValueOrDefault(id) ?? "") is { } m && list.All(x => x.Name != m.Name)) { list.Add(m); from = what; }
            }
            var npc = o.ObjectKind == Dalamud.Game.ClientState.Objects.Enums.ObjectKind.BattleNpc;
            var lookId = body->ModelContainer.ModelCharaId;
            var hasModel = Plugin.Dm.GetExcelSheet<Lumina.Excel.Sheets.ModelChara>().TryGetRow((uint)Math.Max(0, lookId), out var model);
            var called = Plugin.Dm.GetExcelSheet<Lumina.Excel.Sheets.BNpcName>(Dalamud.Game.ClientLanguage.English).TryGetRow(name, out var row) ? row.Singular.ExtractText() : "";
            var element = ElementOf(called) is > 0 and var said ? said : elements.GetValueOrDefault(lookId);
            // exactly what this one does in the game, if that's written down: nothing's added to it that it doesn't
            if (npc)
            {
                if (name != 0 && named.TryGetValue(name, out var its)) Own(its, "its own attacks");
                if (list.Count == 1 && creatures.TryGetValue(kindId, out its)) Own(its, "its own creature's attacks");
            }
            var whole = list.Count > 1;
            if (name != 0 && seen.TryGetValue(name, out var had)) Add(had.Keys, "what it's been seen doing");
            if (npc && !whole && known.TryGetValue(kindId, out var own)) Add(own.Where(id => !hasModel || !Foreign(id, model.Type, model.Model)), "what's known about it");
            if (npc && !whole && list.Count < 3 && looks.TryGetValue(lookId, out var same)) Add(same.Where(id => element == 0 || Fits(id, element)), "others that look like it");
            if (!whole && list.Count < 3)
            {
                if (hasModel && kin.TryGetValue((model.Type, model.Model), out var like)) 
                {
                    // a kind that only ever has the one element, like bombs, has it whatever they're called
                    var mine = element != 0 ? element : like.Select(id => Plugin.Dm.GetExcelSheet<ActionRow>().TryGetRow(id, out var a) ? a.Aspect : (byte)0).Where(x => x is >= 1 and <= 6).Distinct().ToList() is [var only] ? only : (byte)0;
                    Add(like.Where(id => Fits(id, mine)), "its kind");
                }
                else if (list.Count == 1) Add(Armed(body), "its weapon");
            }
            if (npc && list.Count == 1 && element != 0 && System.Text.RegularExpressions.Regex.IsMatch(called.ToLowerInvariant(), @"\b(sprite|elemental)\b")) Add([Spells[element]], "its element");
            // the biggest is kept for when its gauge is full
            if (list.Count >= 4 && list.Where(m => !m.Friendly && m.Kind != MoveKind.Attack).OrderByDescending(m => m.Weight).ThenByDescending(m => m.Area).FirstOrDefault() is { } grand)
            {
                list.Remove(grand);
                list.Add(grand with { Kind = MoveKind.Overdrive, Cost = 0 });
            }
            Plugin.Log.Information($"Commsphere battle: {f.Name} (base {kindId}, name {name}, model {body->ModelContainer.ModelCharaId}) has {string.Join(", ", list.Skip(1).Select(m => m.Name + (m.Area ? " (all)" : "")))}, from {from}");
        }
        catch (Exception e) { Plugin.Log.Warning(e, "Commsphere battle: couldn't work out what they can do"); }
        return list;
    }

    private static readonly Dictionary<uint, (uint Id, string Did)[]> named = [], creatures = [];
    private static readonly Dictionary<(string, int, uint), bool> cans = [];
    private static readonly string[] Holds = ["bt_common", "bt_swd_sld", "bt_emp_emp", "bt_2sp_emp", "bt_2ax_emp", "bt_2st_emp", "bt_swd_emp", "bt_clw_clw", "bt_2bw_emp", "bt_2gn_emp", "bt_stf_sld", "bt_stf_emp", "bt_2sw_emp", "bt_bld_bld", "bt_2kt_emp", "bt_2bk_emp"];

    /// <summary>
    /// Their kind of body has a movement for it, with what they're holding. Without one there's only a number: they'd stand there while it lands. Spells
    /// are let through, since those have the casting to show.
    /// </summary>
    private static bool Can(Character* who, uint id, bool anyhow = false)
    {
        if (!Plugin.Dm.GetExcelSheet<Lumina.Excel.Sheets.ModelChara>().TryGetRow((uint)Math.Max(0, who->ModelContainer.ModelCharaId), out var m) || m.Type is not (2 or 3)) return true;
        if (!Plugin.Dm.GetExcelSheet<ActionRow>().TryGetRow(id, out var a) || a.AnimationEnd.RowId is 0 or > 60000) return false;
        if (a.ActionCategory.RowId == 2 || a.AnimationEnd.ValueNullable is not { } line || line.LoadType == 0) return true;
        var beast = $"{(m.Type == 3 ? 'm' : 'd')}{m.Model:0000}";
        int hand = m.Type == 3 ? 0 : who->DrawData.Weapon(DrawDataContainer.WeaponSlot.MainHand).ModelId.Id / 100;
        if (anyhow) hand = 0;          // it's known to do it, so whatever it's holding is right
        if (cans.TryGetValue((beast, hand, id), out var had)) return had;
        var key = line.Key.ExtractText().Replace("[SKL_ID]", beast);
        var held = hand switch { 2 => "bt_swd_sld", 3 => "bt_clw_clw", 4 => "bt_2ax_emp", 5 => "bt_2sp_emp", 6 => "bt_2bw_emp", _ => "" };
        var root = $"chara/{(m.Type == 3 ? "monster" : "demihuman")}/{beast}/animation/a";
        var in_ = m.Type == 3 ? Holds[..1] : held != "" && !anyhow ? ["bt_common", held] : Holds;
        return cans[(beast, hand, id)] = in_.Any(b => Plugin.Dm.FileExists($"{root}0001/{b}/{key}.pap") || m.Base > 1 && Plugin.Dm.FileExists($"{root}{m.Base:0000}/{b}/{key}.pap"));
    }

    /// <summary>An action from the game as a move of theirs; null if it isn't something you'd use on anybody.</summary>
    private static Move? Read(uint id, string did)
    {
        if (!Plugin.Dm.GetExcelSheet<ActionRow>().TryGetRow(id, out var a)) return null;
        var name = a.Name.ExtractText();
        if (name == "" || a.ActionCategory.RowId == 1 || a.AnimationEnd.RowId is 0 or > 60000) return null;
        return Make(id, name, a.ActionCategory.RowId, a.Cast100ms, a.Range, a.EffectRange, a.CanTargetHostile, JobMoves.Wide(a), did, a.AttackType.RowId == 5 && a.Aspect is >= 1 and <= 6);
    }

    public static Move? Make(uint id, string name, uint category, int cast, int range, int reach, bool hostile, bool wide, string did, bool magic = false)
    {
        var heals = did == "h";
        var boosts = did == "b";
        if (did == "" && !hostile && !wide) return null;                 // on itself and nobody else: a stance, or something for show
        var spell = category == 2;
        var weight = cast >= 40 ? 2 : 1;
        return new Move(char.ToUpperInvariant(name[0]) + name[1..], heals ? MoveKind.White : spell ? MoveKind.Black : category == 3 ? MoveKind.Skill : MoveKind.Special)
        {
            Weight = boosts ? 1 : weight, Cost = weight == 2 ? 7 : 4, Heals = heals, Boosts = boosts, SelfOnly = boosts,
            Area = wide && !boosts, FromAfar = heals || boosts || spell || range > 5 || range == 0 && reach > 15, Action = id, Base = id, Casts = spell || magic || heals,
        };
    }

    // ---------- people ----------

    private static Dictionary<ushort, uint>? weapons;

    /// <summary>What somebody holding that would know: the first few things its job learns.</summary>
    private static IEnumerable<uint> Armed(Character* who)
    {
        if (weapons == null)
        {
            weapons = [];
            foreach (var i in Plugin.Dm.GetExcelSheet<Lumina.Excel.Sheets.Item>())
                if (i.ModelMain != 0 && i.EquipSlotCategory.RowId is 1 or 13 && i.ClassJobUse.RowId != 0) weapons.TryAdd((ushort)i.ModelMain, i.ClassJobUse.RowId);
        }
        var held = who->DrawData.Weapon(DrawDataContainer.WeaponSlot.MainHand).ModelId.Id;
        if (held == 0 || !weapons.TryGetValue(held, out var job)) return [];
        var parent = Plugin.Dm.GetExcelSheet<Lumina.Excel.Sheets.ClassJob>().TryGetRow(job, out var j) ? j.ClassJobParent.RowId : job;
        return Plugin.Dm.GetExcelSheet<ActionRow>().Where(a => a.IsPlayerAction && !a.IsPvP && a.ClassJobLevel > 1 && (a.ClassJob.RowId == job || a.ClassJob.RowId == parent) && a.ActionCategory.RowId is 2 or 3 && (a.CanTargetHostile || a.EffectRange is > 0 and <= 10) && !a.CanTargetParty)
            .OrderBy(a => a.ClassJobLevel).Select(a => a.RowId).Take(Most).ToList();
    }

    // ---------- what's known ----------

    private static void Load()
    {
        if (loaded) return;
        loaded = true;
        var bad = Learn(File.ReadLines(Path.Combine(Plugin.Pi.AssemblyLocation.DirectoryName ?? "", "Data", "foes.txt")));
        Plugin.Log.Information($"Commsphere battle: attacks for {named.Count} enemies by name, {creatures.Count + known.Count} creatures and {kin.Count} kinds{(bad > 0 ? $". {bad} lines couldn't be read" : "")}");
    }

    /// <summary>One line that's wrong is only that line's loss. How many were.</summary>
    public static int Learn(IEnumerable<string> lines)
    {
        var bad = 0;
        foreach (var line in lines)
        {
            if (line.Length == 0 || line[0] == '#' || line.IndexOf(':') is not (> 0 and var at)) continue;
            try
            {
                var (head, l) = (line[..at], line[(at + 1)..].Trim().Split(','));
                // which are for itself, and which a cure
                (uint, string) One(string x) => (uint.Parse(x.TrimEnd('b', 'h')), x[^1] is 'b' or 'h' ? x[^1..] : "");
                uint[] Ids() => l.Select(x => One(x).Item1).ToArray();
                // 4813:1,2,3 is a creature, m25:1,2,3 all of a kind and d1015:1,2,3 the same for the ones that wear things
                if (head == "fly") foreach (var x in l) flies.Add((x[0] == 'm' ? 3 : 2, int.Parse(x[1..])));
                else if (head == "still") foreach (var x in l) { if (x[0] == 'n') rootedNames.Add(uint.Parse(x[1..])); else rooted.Add((x[0] == 'm' ? 3 : 2, int.Parse(x[1..]))); }
                else if (head == "el") foreach (var x in l) { var eq = x.IndexOf('='); elements[int.Parse(x[..eq])] = byte.Parse(x[(eq + 1)..]); }
                else if (char.IsDigit(head[0])) known[uint.Parse(head)] = Ids();
                else if (head[0] == 'n') named[uint.Parse(head[1..])] = l.Select(One).ToArray();
                else if (head[0] == 'b') creatures[uint.Parse(head[1..])] = l.Select(One).ToArray();
                else if (head[0] == 'v') looks[int.Parse(head[1..])] = Ids();
                else kin[(head[0] == 'm' ? 3 : 2, int.Parse(head[1..]))] = Ids();
            }
            catch (FormatException) { bad++; }
            catch (OverflowException) { bad++; }
        }
        return bad;
    }

    private static readonly HashSet<(int, int)> rooted = [];
    private static readonly HashSet<uint> rootedNames = [];
    /// <summary>It's built or grown where it stands: beacons, turrets, crystals and the like. Those never go anywhere.</summary>
    public static bool Rooted(int model, uint name)
    {
        Load();
        return rootedNames.Contains(name) || Plugin.Dm.GetExcelSheet<Lumina.Excel.Sheets.ModelChara>().TryGetRow((uint)Math.Max(0, model), out var m) && rooted.Contains((m.Type, m.Model));
    }

    // ---------- watching ----------

    private delegate void ReceiveFn(uint caster, Character* who, System.Numerics.Vector3* at, ActionEffectHandler.Header* header, ActionEffectHandler.TargetEffects* effects, FFXIVClientStructs.FFXIV.Client.Game.Object.GameObjectId* targets);
    private static Dalamud.Hooking.Hook<ReceiveFn>? receive;
    private static Dictionary<uint, Dictionary<uint, string>> seen = [];   // name -> action -> d, h or b
    private static bool changed;
    private static DateTime nextSave;
    private static string SeenFile => Path.Combine(Plugin.Pi.ConfigDirectory.FullName, "monsters.json");

    public static void Start()
    {
        try { if (File.Exists(SeenFile)) seen = JsonSerializer.Deserialize<Dictionary<uint, Dictionary<uint, string>>>(File.ReadAllText(SeenFile)) ?? []; }
        catch (Exception e) { Plugin.Log.Warning(e, "Commsphere: couldn't read what monsters have been seen doing"); }
        try
        {
            receive = Plugin.Hooks.HookFromAddress<ReceiveFn>((nint)ActionEffectHandler.Addresses.Receive.Value, OnReceive);
            receive.Enable();
        }
        catch (Exception e) { Plugin.Log.Warning(e, "Commsphere: can't watch what monsters do"); }
    }

    private static void OnReceive(uint caster, Character* who, System.Numerics.Vector3* at, ActionEffectHandler.Header* header, ActionEffectHandler.TargetEffects* effects, FFXIVClientStructs.FFXIV.Client.Game.Object.GameObjectId* targets)
    {
        try { if (Plugin.Config.Combat.On && who != null && header != null) See(who, header, effects); }
        catch (Exception e) { Plugin.Log.Debug("Commsphere: " + e.Message); }
        try { if (Plugin.Config.Combat.On && who != null && header != null && targets != null) Mine(who, header, targets); }
        catch (Exception e) { Plugin.Log.Debug("Commsphere: " + e.Message); }
        receive!.Original(caster, who, at, header, effects, targets);
    }

    /// <summary>Something you've used, or another player has used on you: healing counts between battles too.</summary>
    private static void Mine(Character* who, ActionEffectHandler.Header* header, FFXIVClientStructs.FFXIV.Client.Game.Object.GameObjectId* targets)
    {
        if (header->ActionType is not (1 or 2) || CombatStage.Fight != null || Plugin.Ot.LocalPlayer is not { } me) return;
        var on = new List<ulong>();
        for (var i = 0; i < Math.Min((int)header->NumTargets, 32); i++) on.Add(targets[i].Id);
        if ((nint)who == me.Address) Vitals.Did(header->ActionId, header->ActionType == 2, on);
        else if (on.Contains(me.GameObjectId) && ((GameObj*)who)->ObjectKind == FFXIVClientStructs.FFXIV.Client.Game.Object.ObjectKind.Pc) Duel.Healed();
    }

    private static void See(Character* who, ActionEffectHandler.Header* header, ActionEffectHandler.TargetEffects* effects)
    {
        if (header->ActionType != 1 || ((GameObj*)who)->ObjectKind != FFXIVClientStructs.FFXIV.Client.Game.Object.ObjectKind.BattleNpc || ((GameObj*)who)->SubKind is not (5 or 9) || who->NameId == 0) return;
        var name = who->NameId;
        var id = header->ActionId;
        if (seen.TryGetValue(name, out var had) && had.ContainsKey(id) || !Plugin.Dm.GetExcelSheet<ActionRow>().TryGetRow(id, out var a) || a.ActionCategory.RowId == 1 || a.Name.ExtractText() == "") return;
        // the first thing it does says what it's for
        var did = "";
        if (header->NumTargets > 0 && effects != null)
            foreach (var e in new ReadOnlySpan<ActionEffectHandler.Effect>(effects, 8))
            {
                did = e.Type switch { 3 or 5 or 6 => "d", 4 => "h", 14 or 15 when !a.CanTargetHostile && !JobMoves.Wide(a) => "b", _ => "" };
                if (did != "") break;
            }
        if (did == "" && !a.CanTargetHostile && !JobMoves.Wide(a)) return;
        if (had == null) seen[name] = had = [];
        if (had.Count >= 12) return;
        had[id] = did;
        changed = true;
    }

    private static readonly Dictionary<int, ushort> gaits = [];
    private static DateTime nextLook;

    /// <summary>How that kind of creature gets about: what it was last seen doing on the move, or the game's ordinary run.</summary>
    public static ushort Gait(int model) => gaits.TryGetValue(model, out var g) ? g : (ushort)22;

    /// <summary>What everything about you moves with, so it moves the same way in a battle.</summary>
    private static void Watch()
    {
        foreach (var o in Plugin.Ot)
        {
            if (o.ObjectKind != Dalamud.Game.ClientState.Objects.Enums.ObjectKind.BattleNpc || o.Address == 0) continue;
            var c = (Character*)o.Address;
            var now = c->Timeline.TimelineSequencer.GetSlotTimeline(0);
            if (now == 0 || !CombatStage.Walks(now) || Sideways(now)) continue;
            gaits[c->ModelContainer.ModelCharaId] = now;
        }
    }

    private static readonly Dictionary<ushort, bool> sideways = [];

    /// <summary>A turn on the spot, or a step to the side or back.</summary>
    private static bool Sideways(ushort timeline)
    {
        if (sideways.TryGetValue(timeline, out var s)) return s;
        var key = Plugin.Dm.GetExcelSheet<Lumina.Excel.Sheets.ActionTimeline>().TryGetRow(timeline, out var row) ? row.Key.ExtractText() : "";
        return sideways[timeline] = key.Contains("turn") || key.Contains("start") || key.Contains("stop") || key.EndsWith("_l") || key.EndsWith("_r") || key.EndsWith("_b");
    }

    public static void Tick()
    {
        if (Plugin.Config.Combat.On && CombatStage.Fight == null && DateTime.UtcNow > nextLook) { nextLook = DateTime.UtcNow.AddSeconds(1); Watch(); }
        if (!changed || DateTime.UtcNow < nextSave) return;
        nextSave = DateTime.UtcNow.AddSeconds(30);
        Save();
    }

    private static void Save()
    {
        if (!changed) return;
        changed = false;
        try { Directory.CreateDirectory(Plugin.Pi.ConfigDirectory.FullName); File.WriteAllText(SeenFile, JsonSerializer.Serialize(seen)); }
        catch (Exception e) { Plugin.Log.Debug("Commsphere: " + e.Message); }
    }

    public static void Dispose() { receive?.Dispose(); receive = null; Save(); }
}
