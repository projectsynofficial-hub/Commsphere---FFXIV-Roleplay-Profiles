namespace Commsphere;

/// <summary>
/// The points in your battle stats, to move from one to another. Every class starts from its own, each keeps what you've done with it,
/// and the total never changes. What you're part way through waits here: it counts once every point's been placed.
/// </summary>
public static class Points
{
    private static readonly int[] now = new int[8];
    private static uint job;

    private static int[] Kept(uint j) => Vitals.Mine.Moved.TryGetValue(j.ToString(), out var m) && Arts.Fair(j, m) ? m : new int[8];

    private static void Look()
    {
        if (job == BattleStats.Job && Spare != 0) return;
        job = BattleStats.Job;
        Kept(job).CopyTo(now, 0);
    }

    /// <summary>Taken from somewhere, and not given to anything yet.</summary>
    public static int Spare => -now.Sum();

    /// <summary>What stops it, or "".</summary>
    public static string WhyNot => CombatStage.Busy || Duel.Now != Duel.Stage.None ? "Not during a battle." : BattleStats.Job == 0 ? "Change to a class that fights first." : "";

    /// <summary>The eight as they'd be, with anything a moderator's added.</summary>
    public static int[] Stats
    {
        get
        {
            Look();
            var plus = Vitals.Mine.Plus is { Length: 10 } p ? (int[])p.Clone() : new int[10];
            for (var i = 0; i < 8; i++) plus[i + 2] += now[i];
            return Arts.Of(job).With(plus).InOrder;
        }
    }

    public static int At(int stat) { Look(); return now[stat]; }
    public static bool Changed { get { Look(); return now.Any(n => n != 0); } }

    public static bool Can(int stat, int by)
    {
        Look();
        if (WhyNot != "" || by > 0 && Spare <= 0) return false;
        var to = now[stat] + by;
        // no more taken from the rest than can be moved in all
        var taken = 0;
        for (var i = 0; i < 8; i++) taken += Math.Max(0, -(i == stat ? to : now[i]));
        return taken <= Arts.Pool && Math.Abs(to) <= Arts.Most && Arts.Of(job).InOrder[stat] + to is >= Arts.Least and <= Arts.Highest;
    }

    public static void Move(int stat, int by)
    {
        if (!Can(stat, by)) return;
        now[stat] += by;
        if (Spare == 0) Keep();
    }

    public static void Reset()
    {
        if (WhyNot != "") return;
        Look();
        Array.Clear(now);
        Keep();
    }

    private static void Keep()
    {
        if (now.All(n => n == 0)) Vitals.Mine.Moved.Remove(job.ToString());
        else Vitals.Mine.Moved[job.ToString()] = (int[])now.Clone();
        Plugin.Config.Save();
    }

    /// <summary>What's changed about a class's stats for you, the way Arts.Of takes it.</summary>
    public static int[] Plus(uint j)
    {
        var mod = Vitals.Mine.Plus;
        var moved = Kept(j);
        if (moved.All(n => n == 0)) return mod;
        return [.. mod.Length == 10 ? mod : new int[10], .. moved];
    }

    /// <summary>Just the points you've moved, for the server to hand to everyone in the battle.</summary>
    public static int[] Sent(uint j) => Kept(j) is var m && m.Any(n => n != 0) ? m : [];
}
