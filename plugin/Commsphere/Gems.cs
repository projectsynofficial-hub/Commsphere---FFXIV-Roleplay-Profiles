namespace Commsphere;

/// <summary>
/// An arcanist's and a summoner's gems, by the game's own rules. Carbuncle has to be out. Aethercharge, and what it grows into,
/// readies the three of them; each comes once, strikes and goes. It leaves the next few Ruins changed: Ruby's are slow and very
/// strong, Topaz's are over in a moment, and Emerald's come in a string of quick ones.
/// </summary>
public static class Gems
{
    public const uint Carbuncle = 25798, Eos = 17215;
    private static readonly HashSet<uint> Charges = [25800, 3581, 7427], Ruins = [163, 172, 3579, 16511, 25826];

    /// <summary>1 ruby, 2 topaz, 3 emerald, whichever shape it comes in; 0 for anything else.</summary>
    public static int Gem(uint action) => action switch { 25802 or 25805 or 25838 => 1, 25803 or 25806 or 25839 => 2, 25804 or 25807 or 25840 => 3, _ => 0 };
    public static bool Charge(uint action) => Charges.Contains(action);
    public static bool Ruin(uint action) => Ruins.Contains(action);
    /// <summary>Somebody who stays by your side once called.</summary>
    public static bool Stays(uint action) => action is Carbuncle or Eos;

    private static readonly string[] Names = ["", "Ruby", "Topaz", "Emerald"];
    private static int Lasts(int gem) => gem == 1 ? 2 : 4;
    private static float Hits(int gem) => gem switch { 1 => 1.7f, 2 => 1.05f, 3 => 0.75f, _ => 1 };

    public static float Power(Fighter f, Move m) => f.Tuned != 0 && Ruin(m.Base) ? Hits(f.Tuned) : 1;

    /// <summary>How long it takes to recover from, for this one at this moment.</summary>
    public static int Rank(Fighter? f, Move m) => f == null || f.Tuned == 0 || !Ruin(m.Base) || m.Kind == MoveKind.Overdrive ? m.Rank : f.Tuned switch { 1 => 4, 2 => 2, _ => 1 };

    /// <summary>What's stopping them, in a few words. Empty if nothing is.</summary>
    public static string Needs(Fighter f, Move m)
    {
        var gem = Gem(m.Base);
        if (gem == 0 && !Charge(m.Base)) return "";
        if (f.Pet != Carbuncle) return "Needs Carbuncle out.";
        return gem == 0 || (f.Gems & 1 << gem) != 0 ? "" : $"Needs {Names[gem]}: use Aethercharge first.";
    }

    /// <summary>Their turn's done: what it called up, readied or used.</summary>
    public static void Used(Fighter f, Move m)
    {
        if (Stays(m.Base)) f.Pet = m.Base;
        if (Charge(m.Base)) f.Gems = 1 << 1 | 1 << 2 | 1 << 3;
        if (Gem(m.Base) is > 0 and var g) { f.Gems &= ~(1 << g); (f.Tuned, f.Stacks) = (g, Lasts(g)); }
        else if (f.Tuned != 0 && Ruin(m.Base) && --f.Stacks <= 0) f.Tuned = 0;
    }

    public static string Says(uint action) => Gem(action) switch
    {
        1 => " Your next 2 Ruins hit very hard and take longer to recover from. Needs Carbuncle out and Aethercharge.",
        2 => " Your next 4 Ruins are over in a moment. Needs Carbuncle out and Aethercharge.",
        3 => " Your next 4 Ruins are light and very quick, one after another. Needs Carbuncle out and Aethercharge.",
        _ => action == Carbuncle ? " Carbuncle stays by your side." : Charge(action) ? " Readies Ruby, Topaz and Emerald, once each. Needs Carbuncle out." : "",
    };

    /// <summary>For beside their name: the gem they're in tune with and how many Ruins are left in it.</summary>
    public static string Tag(Fighter f) => f.Tuned == 0 ? "" : $"{(f.Tuned == 1 ? "RUB" : f.Tuned == 2 ? "TOP" : "EME")}{f.Stacks}";

    /// <summary>The look of a Ruin while they're in tune: a summoner's own rites.</summary>
    public static uint Look(Fighter f, Move m) => f.Tuned == 0 || !Ruin(m.Base) || m.Action != m.Base || f.Job != 27 ? m.Action
        : m.Area ? (uint)(25826 + f.Tuned) : (uint)(25822 + f.Tuned);
}
