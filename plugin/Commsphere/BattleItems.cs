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
    public const int Most = 5;      // of each, per battle unless it says otherwise, so a full bag doesn't decide it

    /// <summary>One in place of an action's number, for a medicine that cures something. It travels as part of the move.</summary>
    public const uint CuresPoison = 190001, CuresDarkness = 190002, CuresSilence = 190003;

    private sealed record Drug(string Name, int Hp, int Mp = 0, int Wakes = 0, bool All = false, uint Cures = 0, int Limit = Most);

    /// <summary>
    /// The ones FFX has do what they do there, on this scale: a Potion a little, an X-Potion everything, a Mega-Potion for the whole
    /// side, a Phoenix Down half. What's left are this game's own, in between.
    /// </summary>
    private static readonly Drug[] Medicine =
    [
        new("Potion", 60), new("Hi-Potion", 120), new("X-Potion", All, Limit: 2), new("Mega-Potion", 100, All: true, Limit: 3), new("Ether", 0, 15), new("Elixir", All, All, Limit: 1), new("Phoenix Down", 0, Wakes: 50, Limit: 3),
        new("Antidote", 0, Cures: CuresPoison), new("Eye Drops", 0, Cures: CuresDarkness), new("Echo Drops", 0, Cures: CuresSilence),
        new("Max-Potion", 175), new("Super-Potion", 200), new("Hyper-Potion", 225), new("Ultra-Potion", 250),
        new("Hi-Ether", 0, 18), new("Mega-Ether", 0, 24), new("X-Ether", 0, 30), new("Max-Ether", 0, 36), new("Super-Ether", 0, 42), new("Hi-Elixir", 180, 35),
    ];

    /// <summary>Every one there is, by its English name.</summary>
    public static readonly string[] Names = [.. Medicine.Select(k => k.Name)];

    /// <summary>All of it, however much that is.</summary>
    public const int All = 999;

    private static Move Of(Drug k, string name) => new(name, MoveKind.Item) { Heals = true, FromAfar = true, Hp = k.Hp, Mp = k.Mp, Wakes = k.Wakes, Area = k.All, Base = k.Cures };

    /// <summary>A medicine's name in the language of your game.</summary>
    public static string NameOf(string item) { try { return Ids().TryGetValue(item, out var id) ? Local(id, item) : item; } catch { return item; } }

    private static Dictionary<string, uint>? ids;

    /// <summary>One kind of thing you have, how many are left, and where it's kept: a medicine's name, or its place in your Commsphere bag.</summary>
    public sealed record Stock(Move Move, int Count, string Key, BagEntry? Entry, int Limit = Most, uint Id = 0);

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
    public static List<Stock> Have(bool testing = true)
    {
        testing &= Plugin.Session.Moderator;
        var list = new List<Stock>();
        void Add(Stock s) { if (s.Move.Name != "" && s.Count > 0 && list.All(x => x.Move.Name != s.Move.Name)) list.Add(s); }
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
                Add(new(Of(k, Local(id, k.Name)), Math.Max(0, have - gone) + v.Found.GetValueOrDefault(k.Name) + (testing ? v.Given.GetValueOrDefault(k.Name) : 0), k.Name, null, k.Limit, id));
            }
        }
        catch (Exception e) { Plugin.Log.Warning(e, "Commsphere battle: couldn't look in your bags"); }

        foreach (var e in Workshop.Bag?.Results ?? [])
        {
            var p = Math.Clamp(e.Item.Data.BattlePower, 0, 2);
            var (hp, mp, wakes, hurts) = e.Item.Data.Battle switch { "hp" => (HpOf[p], 0, 0, 0), "mp" => (0, MpOf[p], 0, 0), "both" => (HpOf[p], MpOf[p], 0, 0), "wake" => (0, 0, WakeOf[p], 0), "hurt" => (0, 0, 0, HurtOf[p]), _ => default };
            // one with a few uses in it is that many
            if (hp + mp + wakes + hurts > 0) Add(new(new Move(e.Item.Name.Trim(), MoveKind.Item) { Heals = hurts == 0, FromAfar = true, Hp = hp, Mp = mp, Wakes = wakes, Hurts = hurts }, e.Item.Data.Consumable ? e.Count * Math.Max(1, e.Item.Data.Uses) - e.Spent : Math.Max(1, e.Count), "", e));
        }
        return list;
    }

    private static readonly Dictionary<uint, uint> icons = [];

    /// <summary>
    /// The medicines you have, to go in your inventory with everything else: the game's own icon, what they do here, and how many.
    /// They aren't kept on the server, so they're numbered below zero.
    /// </summary>
    public static List<BagEntry> Shelf() => !Plugin.Config.Combat.On ? [] : Have().Where(s => s.Entry == null).Select(s => new BagEntry
    {
        Id = -(long)s.Id, Count = s.Count,
        Item = new WsItem { Kind = "item", Name = s.Move.Name, Icon = IconOf(s.Id), Data = new ItemData { Category = "Battle item", Battle = s.Move.Wakes > 0 ? "wake" : s.Move is { Hp: > 0, Mp: > 0 } ? "both" : s.Move.Mp > 0 ? "mp" : s.Move.Hp > 0 ? "hp" : "cure", Description = s.Move.Does.Replace(" Your next turn comes sooner.", "") + (s.Move.Wakes > 0 ? " For use in battle." : "") } },
    }).ToList();

    /// <summary>The medicine behind one of those.</summary>
    public static Stock? Behind(BagEntry e) => e.Id >= 0 ? null : Have().FirstOrDefault(s => s.Id == -e.Id);

    private static uint IconOf(uint id)
    {
        if (icons.TryGetValue(id, out var i)) return i;
        try { i = Plugin.Dm.GetExcelSheet<ItemRow>().TryGetRow(id, out var r) ? r.Icon : 0u; } catch { i = 0; }
        return icons[id] = i;
    }

    public static void Pack(Fighter f, bool testing)
    {
        foreach (var s in Have(testing))
        {
            if (f.Moves.Any(m => m.Name == s.Move.Name)) continue;
            f.Moves.Add(s.Move);
            f.Bag[s.Move.Name] = f.Packed[s.Move.Name] = Math.Min(s.Limit, s.Count);
        }
    }

    /// <summary>So many of them have been used, for good.</summary>
    public static void Took(string name, int n, bool testing = true)
    {
        if (Have(testing).FirstOrDefault(s => s.Move.Name == name) is not { } s) return;
        if (s.Entry is not { } e)
        {
            testing &= Plugin.Session.Moderator;
            var v = Vitals.Mine;
            var free = testing ? Math.Min(n, v.Given.GetValueOrDefault(s.Key)) : 0;
            if (free > 0) v.Given[s.Key] -= free;
            n -= free;
            // what you've found goes before what you really carry
            var found = Math.Min(n, v.Found.GetValueOrDefault(s.Key));
            if (found > 0) v.Found[s.Key] -= found;
            if (n > found) v.Used[s.Key] = v.Used.GetValueOrDefault(s.Key) + n - found;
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

    // ---------- what everyone starts out with ----------

    private static readonly (string Role, uint[] Jobs, (string Item, int N)[] Kit)[] Start =
    [
        ("tank", [1, 3, 19, 21, 32, 37], [("Potion", 5), ("Hi-Potion", 2), ("Phoenix Down", 1), ("Antidote", 1)]),
        ("healer", [6, 24, 28, 33, 40], [("Potion", 3), ("Ether", 3), ("Phoenix Down", 2), ("Echo Drops", 2)]),
        ("caster", [7, 25, 26, 27, 35, 36, 42], [("Potion", 3), ("Ether", 3), ("Phoenix Down", 1), ("Echo Drops", 2)]),
        ("ranged", [5, 23, 31, 38], [("Potion", 5), ("Phoenix Down", 1), ("Antidote", 2), ("Eye Drops", 2), ("Ether", 1)]),
        ("fighter", [], [("Potion", 6), ("Phoenix Down", 1), ("Antidote", 1), ("Eye Drops", 2)]),
    ];

    /// <summary>
    /// A few things to begin with, going by what the class does: something for wounds and somebody who's down for everyone, more
    /// for MP and a lost voice for those who cast, and for their eyes for those who don't. Once for each kind of class a character plays.
    /// </summary>
    public static string Begin(Vital v, uint job)
    {
        if (!Arts.Fights(job)) return "";
        var s = Start.FirstOrDefault(x => x.Jobs.Contains(job));
        if (s.Role == null) s = Start[^1];
        if (v.Started.Contains(s.Role)) return "";
        v.Started.Add(s.Role);
        foreach (var (item, n) in s.Kit) v.Found[item] = Math.Min(99, v.Found.GetValueOrDefault(item) + n);
        return string.Join(", ", s.Kit.Select(k => $"{k.N} {NameOf(k.Item)}"));
    }

    /// <summary>What somebody's cure is for, when it's a medicine by that name. Anything else is Esuna, which is for all of them.</summary>
    public static Ail[] CuresOf(string name) => Medicine.FirstOrDefault(k => k.Cures != 0 && (k.Name == name || NameOf(k.Name) == name)) is { } k ? Of(k, k.Name).Cures : Vitals.Lasting;

    /// <summary>One of the game's medicines, by its number.</summary>
    public static Move? Known(uint item)
    {
        foreach (var k in Medicine)
            if (Ids().TryGetValue(k.Name, out var id) && id == item) return Of(k, Local(id, k.Name));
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
