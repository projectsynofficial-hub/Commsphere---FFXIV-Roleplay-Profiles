namespace Commsphere;

/// <summary>Something a moderator's given somebody.</summary>
public class Grant
{
    public long Id { get; set; }
    public string Item { get; set; } = "";         // a battle item, and how many (fewer than none: taken away)
    public int Count { get; set; }
    public string Bag { get; set; } = "";          // something from the Workshop, which is in their bag already
    public int? Hp { get; set; }                   // in thousandths, like Vital's
    public int? Mp { get; set; }
    public int? Od { get; set; }
    public bool Clear { get; set; }                // every ailment gone, before any new ones
    public Dictionary<string, int>? Ails { get; set; }
    public int[]? Plus { get; set; }               // the lasting change to their stats; empty is none
}

public class GrantAbout
{
    public string Name { get; set; } = "";
    public string World { get; set; } = "";
    public int[] Plus { get; set; } = [];
    public int Waiting { get; set; }               // given, but they haven't been on to get it yet
}

public sealed partial class Api
{
    public Task<GrantAbout> AdminPerson(string name, string world) => Send<GrantAbout>(HttpMethod.Get, $"/admin/person?name={Uri.EscapeDataString(name)}&world={Uri.EscapeDataString(world)}");
    public Task<GrantAbout> AdminGrant(object what) => Send<GrantAbout>(HttpMethod.Post, "/admin/grant", what);
}

/// <summary>
/// What moderators give reaches the person here, at their next check-in. HP, MP and battle items are kept on each player's own PC, so
/// it's put in on theirs, and the server's told next time that it has been.
/// </summary>
public static class Grants
{
    public static void Take(long character, List<Grant> list)
    {
        if (list.Count == 0 || Plugin.Session.Current?.Id != character || Plugin.Ot.LocalPlayer == null) return;
        // a battle puts its own numbers back when it ends: it's left until then, and they'll come again
        if (CombatStage.Busy || Duel.Now != Duel.Stage.None) return;
        var v = Vitals.Mine;
        var said = new List<string>();
        var bag = false;
        foreach (var g in list.OrderBy(g => g.Id))
        {
            if (g.Id <= v.Granted) continue;
            v.Granted = g.Id;
            if (Apply(v, g) is { Length: > 0 } s) said.Add(s);
            bag |= g.Bag != "";
        }
        if (said.Count == 0) return;
        Plugin.Config.Save();
        if (bag) Workshop.Load();
        Plugin.Chat.Print($"[Commsphere] From a moderator: {string.Join("; ", said)}.");
    }

    /// <summary>Puts it in, and says what it was.</summary>
    public static string Apply(Vital v, Grant g)
    {
        if (g.Bag != "") return $"{g.Count} {g.Bag}, in your Inventory";
        if (g.Item != "")
        {
            var name = BattleItems.NameOf(g.Item);
            var had = v.Found.GetValueOrDefault(g.Item);
            v.Found[g.Item] = Math.Clamp(had + g.Count, 0, 99);
            var by = v.Found[g.Item] - had;
            return by > 0 ? $"{by} {name}" : by < 0 ? $"{-by} {name} taken away" : "";
        }
        if (g.Plus != null)
        {
            v.Plus = g.Plus.Length == 10 ? g.Plus : [];
            return v.Plus.Length == 0 ? "your battle stats are back to your class's own" : "your battle stats have changed";
        }
        var did = new List<string>();
        if (g.Clear && v.Ails.Count > 0) { v.Ails.Clear(); did.Add("ailments cured"); }
        if (g.Hp is { } hp) { v.Hp = Math.Clamp(hp, 1, 1000); did.Add($"HP {Pct(v.Hp)}"); }
        if (g.Mp is { } mp) { v.Mp = Math.Clamp(mp, 0, 1000); did.Add($"MP {Pct(v.Mp)}"); }
        if (g.Od is { } od) { v.Od = Math.Clamp(od, 0, 1000); did.Add($"Overdrive {Pct(v.Od)}"); }
        foreach (var (k, turns) in g.Ails ?? [])
        {
            if (!Vitals.Lasting.Any(a => a.ToString() == k)) continue;
            v.Ails[k] = DateTime.UtcNow.AddMinutes(turns);
            if (k == nameof(Ail.Poison)) v.Bitten = DateTime.UtcNow;
            did.Add(k);
        }
        return string.Join(", ", did);
        static string Pct(int part) => $"{part / 10}%";
    }
}
