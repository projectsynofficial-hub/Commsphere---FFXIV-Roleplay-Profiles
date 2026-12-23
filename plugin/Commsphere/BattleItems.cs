using Dalamud.Game;
using ItemRow = Lumina.Excel.Sheets.Item;

namespace Commsphere;

/// <summary>
/// What's in the Item menu: the potions, ethers and so on that you're really carrying, and things from your Commsphere bag whose
/// maker gave them a use in battle. Using one in a battle doesn't take it out of either bag.
/// </summary>
public static class BattleItems
{
    public const int Most = 5;      // of each, per battle, so a full bag doesn't decide it

    // the game's own medicines: HP back, MP back, and whether it wakes someone up
    private static readonly (string Name, int Hp, int Mp, bool Wakes)[] Known =
    [
        ("Potion", 60, 0, false), ("Hi-Potion", 90, 0, false), ("Mega-Potion", 120, 0, false), ("X-Potion", 150, 0, false), ("Max-Potion", 175, 0, false),
        ("Super-Potion", 200, 0, false), ("Hyper-Potion", 225, 0, false), ("Ultra-Potion", 250, 0, false),
        ("Ether", 0, 12, false), ("Hi-Ether", 0, 18, false), ("Mega-Ether", 0, 24, false), ("X-Ether", 0, 30, false), ("Max-Ether", 0, 36, false), ("Super-Ether", 0, 42, false),
        ("Elixir", 120, 20, false), ("Hi-Elixir", 180, 35, false), ("Phoenix Down", 0, 0, true),
    ];

    private static Dictionary<string, uint>? ids;

    public static void Pack(Fighter f)
    {
        try
        {
            if (ids == null)
            {
                var names = Known.Select(k => k.Name).ToHashSet();
                ids = [];
                foreach (var r in Plugin.Dm.GetExcelSheet<ItemRow>(ClientLanguage.English))
                    if (r.Name.ExtractText() is var n && names.Contains(n)) ids.TryAdd(n, r.RowId);
            }
            foreach (var k in Known)
                if (ids.TryGetValue(k.Name, out var id) && Carried(id) is > 0 and var count) Add(f, Local(id, k.Name), k.Hp, k.Mp, k.Wakes ? 25 : 0, 0, count);
        }
        catch (Exception e) { Plugin.Log.Warning(e, "Commsphere battle: couldn't look in your bags"); }

        foreach (var e in Workshop.Bag?.Results ?? [])
        {
            var p = Math.Clamp(e.Item.Data.BattlePower, 0, 2);
            var n = Math.Max(1, e.Count);
            switch (e.Item.Data.Battle)
            {
                case "hp": Add(f, e.Item.Name, HpOf[p], 0, 0, 0, n); break;
                case "mp": Add(f, e.Item.Name, 0, MpOf[p], 0, 0, n); break;
                case "both": Add(f, e.Item.Name, HpOf[p], MpOf[p], 0, 0, n); break;
                case "wake": Add(f, e.Item.Name, 0, 0, WakeOf[p], 0, n); break;
                case "hurt": Add(f, e.Item.Name, 0, 0, 0, HurtOf[p], n); break;
            }
        }
    }

    public static readonly int[] HpOf = [60, 120, 200], MpOf = [12, 24, 40], WakeOf = [25, 50, 100], HurtOf = [40, 70, 105];

    private static void Add(Fighter f, string name, int hp, int mp, int wakes, int hurts, int count)
    {
        name = name.Trim();
        if (name == "" || f.Moves.Any(m => m.Name == name)) return;
        f.Moves.Add(new Move(name, MoveKind.Item) { Heals = hurts == 0, FromAfar = true, Hp = hp, Mp = mp, Wakes = wakes, Hurts = hurts });
        f.Bag[name] = Math.Min(Most, count);
    }

    private static string Local(uint id, string name) => Plugin.Dm.GetExcelSheet<ItemRow>().TryGetRow(id, out var r) && r.Name.ExtractText() is { Length: > 0 } n ? n : name;

    private static unsafe int Carried(uint id)
    {
        var bags = FFXIVClientStructs.FFXIV.Client.Game.InventoryManager.Instance();
        return bags == null ? 0 : bags->GetInventoryItemCount(id) + bags->GetInventoryItemCount(id, true);
    }
}
