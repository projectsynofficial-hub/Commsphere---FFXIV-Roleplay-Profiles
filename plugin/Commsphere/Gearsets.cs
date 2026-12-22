using System.Text;
using FFXIVClientStructs.FFXIV.Client.UI.Misc;

namespace Commsphere;

/// <summary>
/// A profile per gearset (TRP3's automation for outfits): switch to your bartender gearset and your
/// bartender profile goes on. Set it up in Profiles, Customization, Automation. Checked once a second;
/// only acts when the gearset changes, so a profile you pick by hand stays on.
/// </summary>
public static class Gearsets
{
    private static int last = -2;

    public readonly record struct Set(int Index, string Name);

    public static unsafe int Current()
    {
        try
        {
            var m = RaptureGearsetModule.Instance();
            return m == null ? -1 : m->CurrentGearsetIndex;
        }
        catch
        {
            return -1;
        }
    }

    /// <summary>Your saved gearsets: number and name.</summary>
    public static unsafe List<Set> All()
    {
        var list = new List<Set>();
        try
        {
            var m = RaptureGearsetModule.Instance();
            if (m == null) return list;
            for (var i = 0; i < 100; i++)
            {
                if (!m->IsValidGearset(i)) continue;
                var e = m->GetGearset(i);
                if (e == null) continue;
                var p = (byte*)e + 1;    // the name: 48 bytes from offset 1, zero-terminated
                var n = 0;
                while (n < 47 && p[n] != 0) n++;
                list.Add(new Set(i, Encoding.UTF8.GetString(p, n)));
            }
        }
        catch
        {
            // not logged in yet
        }
        return list;
    }

    public static void Tick()
    {
        var cur = Current();
        if (cur == last) return;
        var first = last == -2;
        last = cur;
        if (first || cur < 0) return;
        var c = Plugin.Session.Current;
        if (c == null || Plugin.Session.Busy) { last = -3; return; }   // try again next second
        if (Plugin.Config.GearsetCards.TryGetValue(cur, out var cardId) && c.ActiveCard != cardId && Plugin.Session.CardById(cardId) != null)
            Plugin.Session.Wear(c, cardId);
    }
}
