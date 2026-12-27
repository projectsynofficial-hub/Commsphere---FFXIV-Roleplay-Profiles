namespace Commsphere;

/// <summary>
/// Your battle stats: 40 points to spend on eight of them, 1 to 10 each, however you like. Every class starts out with its own
/// spread and keeps what you've made of it. What each point's worth is in Arts, which is what keeps any one way of spending them
/// from being the only one.
/// </summary>
public static class Points
{
    private static int[]? Kept(uint j) => Vitals.Mine.Built.TryGetValue(j.ToString(), out var b) && Arts.Fair(j, b) ? b : null;

    private static uint Job => BattleStats.Job;
    private static int[] Own => Arts.Of(Job).InOrder;
    private static int[] Now => Kept(Job) ?? Own;

    /// <summary>Not spent on anything yet.</summary>
    public static int Spare => Arts.Points - Now.Sum();

    /// <summary>What stops them being changed, or "".</summary>
    public static string WhyNot => CombatStage.Busy || Duel.Now != Duel.Stage.None ? "Not during a battle." : Job == 0 ? "Change to a class that fights first." : "";

    /// <summary>The eight as they are, with anything a moderator's added.</summary>
    public static int[] Stats => Arts.Of(Job, Plus(Job)).InOrder;

    /// <summary>It isn't what the class starts with.</summary>
    public static bool Differs(int stat) => Now[stat] != Own[stat];
    public static bool Changed => Kept(Job) != null;

    public static bool Can(int stat, int by) => WhyNot == "" && (by < 0 || Spare >= by) && Now[stat] + by is >= Arts.Least and <= Arts.Highest;

    public static void Move(int stat, int by)
    {
        if (!Can(stat, by)) return;
        var b = (int[])Now.Clone();
        b[stat] += by;
        Keep(b);
    }

    /// <summary>Takes everything back to 1, to spend from nothing.</summary>
    public static void Clear() { if (WhyNot == "") Keep([1, 1, 1, 1, 1, 1, 1, 1]); }

    /// <summary>Back to what the class starts with.</summary>
    public static void Reset() { if (WhyNot == "") Keep(Own); }

    private static void Keep(int[] b)
    {
        if (b.SequenceEqual(Own)) Vitals.Mine.Built.Remove(Job.ToString());
        else Vitals.Mine.Built[Job.ToString()] = b;
        Plugin.Config.Save();
    }

    /// <summary>What's different about a class's stats for you, the way Arts.Of takes it.</summary>
    public static int[] Plus(uint j)
    {
        var mod = Vitals.Mine.Plus;
        return Kept(j) is { } b ? [.. mod.Length == 10 ? mod : new int[10], .. b] : mod;
    }

    /// <summary>Just what you've chosen, for the server to hand to everyone in the battle.</summary>
    public static int[] Sent(uint j) => Kept(j) ?? [];
}
