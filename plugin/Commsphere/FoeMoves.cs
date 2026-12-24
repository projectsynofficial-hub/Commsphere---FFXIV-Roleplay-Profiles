using System.Text.Json;
using FFXIVClientStructs.FFXIV.Client.Game.Character;
using GameObj = FFXIVClientStructs.FFXIV.Client.Game.Object.GameObject;
using ActionRow = Lumina.Excel.Sheets.Action;

namespace Commsphere;

/// <summary>
/// What monsters and NPCs can really do. The game never says which creature has which move, so it comes from three places, the
/// surest first: what this one's been seen using near you, what's known about it (Data/foes.txt), and what others of its kind
/// do. People go by the weapon they're holding. With none of those, it only has its attack.
/// </summary>
public static unsafe class FoeMoves
{
    private const int Most = 5;
    private static readonly Dictionary<uint, uint[]> known = [];           // by BNpcBase
    private static readonly Dictionary<(int Type, int Model), uint[]> kin = [];
    private static readonly HashSet<(int Type, int Model)> flies = [];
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
                    if (list.Count <= Most && Read(id, seen.GetValueOrDefault(name)?.GetValueOrDefault(id) ?? "") is { } m && list.All(x => x.Name != m.Name)) { list.Add(m); from = what; }
            }
            if (name != 0 && seen.TryGetValue(name, out var had)) Add(had.Keys, "what it's been seen doing");
            var npc = o.ObjectKind == Dalamud.Game.ClientState.Objects.Enums.ObjectKind.BattleNpc;
            if (npc && known.TryGetValue(kindId, out var own)) Add(own, "what's known about it");
            if (list.Count < 3)
            {
                if (Plugin.Dm.GetExcelSheet<Lumina.Excel.Sheets.ModelChara>().TryGetRow((uint)Math.Max(0, body->ModelContainer.ModelCharaId), out var model) && kin.TryGetValue((model.Type, model.Model), out var like)) Add(like, "its kind");
                else if (list.Count == 1) Add(Armed(body), "its weapon");
            }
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

    /// <summary>An action from the game as a move of theirs; null if it isn't something you'd use on anybody.</summary>
    private static Move? Read(uint id, string did)
    {
        if (!Plugin.Dm.GetExcelSheet<ActionRow>().TryGetRow(id, out var a)) return null;
        var name = a.Name.ExtractText();
        if (name == "" || a.ActionCategory.RowId == 1 || a.AnimationEnd.RowId is 0 or > 60000) return null;
        return Make(id, name, a.ActionCategory.RowId, a.Cast100ms, a.Range, a.EffectRange, a.CanTargetHostile, JobMoves.Wide(a), did);
    }

    public static Move? Make(uint id, string name, uint category, int cast, int range, int reach, bool hostile, bool wide, string did)
    {
        var heals = did == "h";
        var boosts = did == "b";
        if (did == "" && !hostile && !wide) return null;                 // on itself and nobody else: a stance, or something for show
        var spell = category == 2;
        var weight = cast >= 40 ? 2 : 1;
        return new Move(char.ToUpperInvariant(name[0]) + name[1..], heals ? MoveKind.White : spell ? MoveKind.Black : category == 3 ? MoveKind.Skill : MoveKind.Special)
        {
            Weight = boosts ? 1 : weight, Cost = weight == 2 ? 7 : 4, Heals = heals, Boosts = boosts, SelfOnly = boosts,
            Area = wide && !boosts, FromAfar = heals || boosts || spell || range > 5 || range == 0 && reach > 15, Action = id, Base = id,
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
        foreach (var line in File.ReadLines(Path.Combine(Plugin.Pi.AssemblyLocation.DirectoryName ?? "", "Data", "foes.txt")))
        {
            // 4813:1,2,3 is a creature, m25:1,2,3 all of a kind and d1015:1,2,3 the same for the ones that wear things
            if (line.StartsWith("fly:")) { foreach (var x in line[4..].Split(',')) flies.Add((x[0] == 'm' ? 3 : 2, int.Parse(x[1..]))); continue; }
            if (line.Length == 0 || line[0] == '#' || line.IndexOf(':') is not (> 0 and var at)) continue;
            var ids = line[(at + 1)..].Split(',').Select(uint.Parse).ToArray();
            if (char.IsDigit(line[0])) known[uint.Parse(line[..at])] = ids;
            else kin[(line[0] == 'm' ? 3 : 2, int.Parse(line[1..at]))] = ids;
        }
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
        receive!.Original(caster, who, at, header, effects, targets);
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
