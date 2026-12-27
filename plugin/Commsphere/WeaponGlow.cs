using System.Text;
using Dalamud.Game.ClientState.Conditions;
using Dalamud.Game.ClientState.Objects.SubKinds;
using Dalamud.Hooking;
using FFXIVClientStructs.FFXIV.Client.Game.Character;
using FFXIVClientStructs.FFXIV.Client.Graphics.Scene;
using Lumina.Data.Files;
using GameWeapon = FFXIVClientStructs.FFXIV.Client.Graphics.Scene.Weapon;
using ItemRow = Lumina.Excel.Sheets.Item;

namespace Commsphere;

/// <summary>One of the game's own weapon effects, by a weapon that has it.</summary>
public sealed record Glow(string Key, string Name, uint Icon, uint Kind, string KindName, int More);

/// <summary>
/// Looks only: a weapon somebody made in the Workshop can have the glow, sparks or flames of any of the game's weapons, and everyone
/// with Commsphere sees it on whatever they really hold. It's the game that loads and plays it, the way it does for a weapon that
/// comes with one: it asks which effect a weapon has as it's drawn, and for these it's told another weapon's. Nothing about how
/// they fight changes.
/// </summary>
public static unsafe class WeaponGlow
{
    private delegate nint VfxPathFn(nint self, nint buffer, nuint size, uint slot, nint category);

    private static Hook<VfxPathFn>? hook;
    private static readonly Dictionary<nint, (uint Who, string Key)> dressed = [];      // weapons as they're drawn right now, and what each has been given
    private static readonly Dictionary<(uint, int), (string Key, int Tries, DateTime At)> tried = [];
    private static string pending = "";          // the one being put on this moment
    private static DateTime next = DateTime.MinValue;

    public static string Preview = "";           // being looked at in the Workshop: on your own weapon for a while
    private static DateTime previewUntil = DateTime.MinValue;

    /// <summary>Shows one on what you're holding, without saving anything.</summary>
    public static void Try(string key) { (Preview, previewUntil) = (key, DateTime.UtcNow.AddSeconds(30)); next = DateTime.MinValue; }

    // ---------- which one somebody has ----------

    public static bool Good(string key) => Path(key) != "";

    /// <summary>A key is the weapon's model, its body and the effect: "2501-12-3".</summary>
    private static string Path(string key)
    {
        var p = key.Split('-');
        return p.Length == 3 && int.TryParse(p[0], out var w) && int.TryParse(p[1], out var b) && int.TryParse(p[2], out var v) && w is > 0 and < 10000 && b is > 0 and < 10000 && v is > 0 and < 256
            ? $"chara/weapon/w{w:D4}/obj/body/b{b:D4}/vfx/eff/vw{v:D4}.avfx" : "";
    }

    private static string Of(IPlayerCharacter who)
    {
        if (who.EntityId == Plugin.Ot.LocalPlayer?.EntityId)
        {
            if (DateTime.UtcNow < previewUntil) return Preview;
            if (Workshop.Bag is { } bag && Workshop.BagFor == Workshop.CharacterId) return bag.Results.FirstOrDefault(e => e.Slot == "weapon")?.Item.Data.Glow ?? "";
        }
        return Plugin.Cache.GetGentle(who.Name.TextValue, who.HomeWorld.Value.Name.ExtractText()) is { Found: true } p ? p.Glow : "";
    }

    // ---------- keeping them on ----------

    private static readonly ConditionFlag[] Not = [ConditionFlag.BetweenAreas, ConditionFlag.BetweenAreas51, ConditionFlag.OccupiedInCutSceneEvent, ConditionFlag.WatchingCutscene, ConditionFlag.WatchingCutscene78, ConditionFlag.CreatingCharacter];

    public static void Tick()
    {
        if (DateTime.UtcNow < next) return;
        next = DateTime.UtcNow.AddMilliseconds(400);
        if (Plugin.Ot.LocalPlayer is not { } me) { dressed.Clear(); tried.Clear(); return; }
        if (Not.Any(c => Plugin.Cond[c])) return;
        var on = Plugin.Config.WeaponGlow && !Plugin.Cond[ConditionFlag.BoundByDuty] && !Plugin.Cond[ConditionFlag.BoundByDuty56];
        if (!on && dressed.Count == 0) return;
        var here = new HashSet<nint>();
        foreach (var who in Plugin.Ot.OfType<IPlayerCharacter>())
        {
            if (who.Address == 0) continue;
            var near = System.Numerics.Vector3.DistanceSquared(who.Position, me.Position) < 45 * 45;
            var want = on && near ? Of(who) : "";
            if (want != "" && !Good(want)) want = "";
            See(who, 0, want, here);
            // the other hand too, for those who carry a pair
            See(who, 1, Pair.Contains(who.ClassJob.RowId) ? want : "", here);
        }
        foreach (var gone in dressed.Keys.Where(k => !here.Contains(k)).ToList()) dressed.Remove(gone);
    }

    private static readonly HashSet<uint> Pair = [2, 20, 29, 30, 38, 41];

    private static void See(IPlayerCharacter who, int hand, string want, HashSet<nint> here)
    {
        var chr = (Character*)who.Address;
        var weapon = (GameWeapon*)chr->DrawData.Weapon((DrawDataContainer.WeaponSlot)hand).DrawData.DrawObject;
        if (weapon == null) return;
        here.Add((nint)weapon);
        var has = dressed.TryGetValue((nint)weapon, out var d) && d.Who == who.EntityId ? d.Key : dressed.ContainsKey((nint)weapon) ? "?" : "";
        if (has == want) return;
        // not while it's still loading (those two are what's still on its way), nor in the thick of a battle
        if (weapon->ModelSetId == 0 || chr->DrawData.Weapon((DrawDataContainer.WeaponSlot)hand).ModelId.Id == 0 || chr->CharacterData.TransformationId != 0 || weapon->Models == null || weapon->SlotCount < 1 || weapon->Models[0] == null || weapon->HasModelInSlotLoaded != 0 || weapon->HasModelFilesInSlotLoaded != 0 || CombatStage.Busy) return;
        var t = tried.GetValueOrDefault((who.EntityId, hand));
        if (t.Key == want && t.Tries >= 3 && DateTime.UtcNow - t.At < TimeSpan.FromMinutes(2)) return;
        tried[(who.EntityId, hand)] = (want, t.Key == want ? t.Tries + 1 : 1, DateTime.UtcNow);
        try { here.Add(Put(chr, hand, weapon, who.EntityId, want)); }
        catch (Exception e) { Plugin.Log.Warning(e, "Commsphere: weapon effect"); }
    }

    /// <summary>
    /// Has the game draw the same weapon again, and answers it when it asks for the effect. It's asked for the weapon they really have
    /// out, never the one that shows: Glamourer listens for this, and puts its own look back on in the same breath. Told the look as if
    /// it were the weapon, it would take it for a change of gear and let go of the glamour.
    /// </summary>
    private static nint Put(Character* chr, int hand, GameWeapon* weapon, uint who, string key)
    {
        if (key != "" && hook == null)
        {
            hook = Plugin.Hooks.HookFromAddress<VfxPathFn>((nint)weapon->VirtualTable->ResolveVfxPath, OnPath);
            hook.Enable();
        }
        var same = chr->DrawData.Weapon((DrawDataContainer.WeaponSlot)hand).ModelId;
        dressed.Remove((nint)weapon);
        pending = key;
        try { chr->DrawData.LoadWeapon((DrawDataContainer.WeaponSlot)hand, same, 1, 0, 1, 0, false); }
        finally { pending = ""; }
        var now = (nint)chr->DrawData.Weapon((DrawDataContainer.WeaponSlot)hand).DrawData.DrawObject;
        if (now != 0 && key != "") dressed[now] = (who, key);
        return now;
    }

    private static int answered;

    private static nint OnPath(nint self, nint buffer, nuint size, uint slot, nint category)
    {
        try
        {
            // it can ask while the weapon's being made, before anyone knows where it is, or a little later
            var key = pending != "" ? pending : dressed.TryGetValue(self, out var d) ? d.Key : "";
            if (slot == 0 && key != "" && buffer != 0 && category != 0 && Path(key) is { Length: > 0 } path && (nuint)path.Length + 1 <= size)
            {
                var to = new Span<byte>((void*)buffer, path.Length + 1);
                Encoding.ASCII.GetBytes(path, to);
                to[path.Length] = 0;
                *(ulong*)category = 4;       // which of the game's files it's among: the ones for characters
                if (answered++ < 5) Plugin.Log.Information($"Commsphere: weapon effect {path}");
                return buffer;
            }
        }
        catch (Exception e) { if (answered++ < 5) Plugin.Log.Warning(e, "Commsphere: weapon effect"); }
        return hook!.Original(self, buffer, size, slot, category);
    }

    /// <summary>Everyone's weapon back as it was. On the game's own thread.</summary>
    public static void Dispose()
    {
        try
        {
            if (dressed.Count > 0)
                foreach (var who in Plugin.Ot.OfType<IPlayerCharacter>())
                    for (var hand = 0; hand < 2; hand++)
                    {
                        var chr = (Character*)who.Address;
                        if (chr == null) continue;
                        var w = (GameWeapon*)chr->DrawData.Weapon((DrawDataContainer.WeaponSlot)hand).DrawData.DrawObject;
                        if (w != null && dressed.ContainsKey((nint)w)) Put(chr, hand, w, who.EntityId, "");
                    }
        }
        catch (Exception e) { Plugin.Log.Warning(e, "Commsphere: putting weapons back"); }
        dressed.Clear();
        hook?.Dispose();
        hook = null;
    }

    // ---------- all there are ----------

    private static List<Glow>? all;
    private static Dictionary<ushort, uint> kinds = [];
    private static bool looking;

    /// <summary>Every weapon effect in the game, each by the name of a weapon that has it. Null while they're being gathered.</summary>
    public static List<Glow>? All
    {
        get
        {
            if (all == null && !looking) { looking = true; Task.Run(Gather); }
            return all;
        }
    }

    public static string NameOf(string key) => All?.FirstOrDefault(g => g.Key == key)?.Name ?? (key == "" ? "None" : "...");

    /// <summary>The kind of weapon you're holding, or 0.</summary>
    public static uint MyKind
    {
        get
        {
            if (Plugin.Ot.LocalPlayer is not { Address: not 0 } me) return 0;
            var w = (GameWeapon*)((Character*)me.Address)->DrawData.Weapon(DrawDataContainer.WeaponSlot.MainHand).DrawData.DrawObject;
            return w == null ? 0 : kinds.GetValueOrDefault(w->ModelSetId);
        }
    }

    private static void Gather()
    {
        try
        {
            var found = new Dictionary<string, (ItemRow Row, int N)>();
            var files = new Dictionary<(ushort, ushort), ImcFile?>();
            var of = new Dictionary<ushort, uint>();
            foreach (var r in Plugin.Dm.GetExcelSheet<ItemRow>())
            {
                if (r.ModelMain == 0 || r.EquipSlotCategory.ValueNullable is not { } worn || worn.MainHand != 1) continue;
                ushort set = (ushort)r.ModelMain, body = (ushort)(r.ModelMain >> 16), variant = (ushort)(r.ModelMain >> 32);
                if (set == 0 || body == 0) continue;
                of.TryAdd(set, r.ItemUICategory.RowId);
                if (!files.TryGetValue((set, body), out var imc))
                {
                    try { imc = Plugin.Dm.GetFile<ImcFile>($"chara/weapon/w{set:D4}/obj/body/b{body:D4}/b{body:D4}.imc"); } catch { imc = null; }
                    files[(set, body)] = imc;
                }
                if (imc?.GetParts() is not { Length: > 0 } parts) continue;
                var v = variant > 0 && variant <= parts[0].Variants.Length ? parts[0].Variants[variant - 1].VfxId : parts[0].DefaultVariant.VfxId;
                var name = r.Name.ExtractText();
                if (v == 0 || name == "") continue;
                var key = $"{set}-{body}-{v}";
                if (found.TryGetValue(key, out var had)) { found[key] = (had.Row, had.N + 1); continue; }
                if (Plugin.Dm.FileExists(Path(key))) found[key] = (r, 0);
            }
            kinds = of;
            all = [.. found.Select(f => new Glow(f.Key, f.Value.Row.Name.ExtractText(), f.Value.Row.Icon, f.Value.Row.ItemUICategory.RowId, f.Value.Row.ItemUICategory.ValueNullable?.Name.ExtractText() ?? "", f.Value.N)).OrderBy(g => g.Name, StringComparer.OrdinalIgnoreCase)];
            Plugin.Log.Information($"Commsphere: {all.Count} weapon effects");
        }
        catch (Exception e) { Plugin.Log.Warning(e, "Commsphere: couldn't gather the weapon effects"); all = []; }
    }
}
