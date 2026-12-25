using Dalamud.Game;
using ItemRow = Lumina.Excel.Sheets.Item;

namespace Commsphere;

/// <summary>
/// What's in the Item menu: the potions, ethers and so on that you're really carrying, and things from your Commsphere bag whose
/// maker gave them a use in battle. What's used stays used. The game's own can't be taken out of your real bag, so how many are
/// gone is remembered, and buying more gives you more.
/// </summary>
public static class BattleItems
{
    public const int Most = 5;      // of each, per battle, so a full bag doesn't decide it

    // the game's own medicines: HP back, MP back, and whether it wakes someone up
    private static readonly (string Name, int Hp, int Mp, bool Wakes)[] Medicine =
    [
        ("Potion", 60, 0, false), ("Hi-Potion", 90, 0, false), ("Mega-Potion", 120, 0, false), ("X-Potion", 150, 0, false), ("Max-Potion", 175, 0, false),
        ("Super-Potion", 200, 0, false), ("Hyper-Potion", 225, 0, false), ("Ultra-Potion", 250, 0, false),
        ("Ether", 0, 12, false), ("Hi-Ether", 0, 18, false), ("Mega-Ether", 0, 24, false), ("X-Ether", 0, 30, false), ("Max-Ether", 0, 36, false), ("Super-Ether", 0, 42, false),
        ("Elixir", 120, 20, false), ("Hi-Elixir", 180, 35, false), ("Phoenix Down", 0, 0, true),
    ];

    private static Dictionary<string, uint>? ids;

    /// <summary>One kind of thing you have, how many are left, and where it's kept: a medicine's name, or its place in your Commsphere bag.</summary>
    public sealed record Stock(Move Move, int Count, string Key, BagEntry? Entry);

    private static Dictionary<string, uint> Ids()
    {
        if (ids != null) return ids;
        var names = Medicine.Select(k => k.Name).ToHashSet();
        var found = new Dictionary<string, uint>();
        foreach (var r in Plugin.Dm.GetExcelSheet<ItemRow>(ClientLanguage.English))
            if (r.Name.ExtractText() is var n && names.Contains(n)) found.TryAdd(n, r.RowId);
        return ids = found;
    }

    /// <summary>Everything you could use. The ones given for testing are left out of battles against other players.</summary>
    public static List<Stock> All(bool testing = true)
    {
        var list = new List<Stock>();
        void Add(string name, int hp, int mp, int wakes, int hurts, int count, string key, BagEntry? e)
        {
            name = name.Trim();
            if (name == "" || count <= 0 || list.Any(s => s.Move.Name == name)) return;
            list.Add(new Stock(new Move(name, MoveKind.Item) { Heals = hurts == 0, FromAfar = true, Hp = hp, Mp = mp, Wakes = wakes, Hurts = hurts }, count, key, e));
        }
        try
        {
            var v = Vitals.Mine;
            foreach (var k in Medicine)
            {
                if (!Ids().TryGetValue(k.Name, out var id)) continue;
                var have = Carried(id);
                var gone = v.Used.GetValueOrDefault(k.Name);
                // sold or drunk since: there's no more to be gone than there is
                if (have > 0 && gone > have) v.Used[k.Name] = gone = have;
                Add(Local(id, k.Name), k.Hp, k.Mp, k.Wakes ? 25 : 0, 0, Math.Max(0, have - gone) + (testing ? v.Given.GetValueOrDefault(k.Name) : 0), k.Name, null);
            }
        }
        catch (Exception e) { Plugin.Log.Warning(e, "Commsphere battle: couldn't look in your bags"); }

        foreach (var e in Workshop.Bag?.Results ?? [])
        {
            var p = Math.Clamp(e.Item.Data.BattlePower, 0, 2);
            var (hp, mp, wakes, hurts) = e.Item.Data.Battle switch { "hp" => (HpOf[p], 0, 0, 0), "mp" => (0, MpOf[p], 0, 0), "both" => (HpOf[p], MpOf[p], 0, 0), "wake" => (0, 0, WakeOf[p], 0), "hurt" => (0, 0, 0, HurtOf[p]), _ => default };
            // one with a few uses in it is that many
            if (hp + mp + wakes + hurts > 0) Add(e.Item.Name, hp, mp, wakes, hurts, e.Item.Data.Consumable ? e.Count * Math.Max(1, e.Item.Data.Uses) - e.Spent : Math.Max(1, e.Count), "", e);
        }
        return list;
    }

    public static void Pack(Fighter f, bool testing)
    {
        foreach (var s in All(testing))
        {
            if (f.Moves.Any(m => m.Name == s.Move.Name)) continue;
            f.Moves.Add(s.Move);
            f.Bag[s.Move.Name] = f.Packed[s.Move.Name] = Math.Min(Most, s.Count);
        }
    }

    /// <summary>So many of them have been used, for good.</summary>
    public static void Took(string name, int n, bool testing = true)
    {
        if (All(testing).FirstOrDefault(s => s.Move.Name == name) is not { } s) return;
        if (s.Entry is not { } e)
        {
            var v = Vitals.Mine;
            var free = testing ? Math.Min(n, v.Given.GetValueOrDefault(s.Key)) : 0;
            if (free > 0) v.Given[s.Key] -= free;
            if (n > free) v.Used[s.Key] = v.Used.GetValueOrDefault(s.Key) + n - free;
            return;
        }
        // its maker decided whether it's used up
        if (!e.Item.Data.Consumable) return;
        e.Spent += n;
        for (; e.Spent >= Math.Max(1, e.Item.Data.Uses); e.Spent -= Math.Max(1, e.Item.Data.Uses)) e.Count--;
        var id = e.Id;
        Task.Run(async () =>
        {
            try { for (var i = 0; i < n; i++) await Plugin.Api.UseItem(id, []); }
            catch (Exception x) { Plugin.Log.Warning(x, "Commsphere battle: couldn't take an item out of your bag"); }
            await Plugin.Framework.RunOnFrameworkThread(() => Workshop.Load());
        });
    }

    /// <summary>One of the game's medicines, by its number.</summary>
    public static Move? Known(uint item)
    {
        foreach (var k in Medicine)
            if (Ids().TryGetValue(k.Name, out var id) && id == item) return new Move(Local(id, k.Name), MoveKind.Item) { Heals = true, FromAfar = true, Hp = k.Hp, Mp = k.Mp, Wakes = k.Wakes ? 25 : 0 };
        return null;
    }

    public static readonly int[] HpOf = [60, 120, 200], MpOf = [12, 24, 40], WakeOf = [25, 50, 100], HurtOf = [40, 70, 105];

    private static string Local(uint id, string name) => Plugin.Dm.GetExcelSheet<ItemRow>().TryGetRow(id, out var r) && r.Name.ExtractText() is { Length: > 0 } n ? n : name;

    private static unsafe int Carried(uint id)
    {
        var bags = FFXIVClientStructs.FFXIV.Client.Game.InventoryManager.Instance();
        return bags == null ? 0 : bags->GetInventoryItemCount(id) + bags->GetInventoryItemCount(id, true);
    }
}
