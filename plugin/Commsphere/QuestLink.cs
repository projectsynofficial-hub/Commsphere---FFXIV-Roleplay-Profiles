using System.Globalization;
using System.Numerics;
using FFXIVClientStructs.FFXIV.Client.UI.Agent;

namespace Commsphere;

/// <summary>
/// The quest you're following, for Blitz HUD to put at the top of the quest list and point its arrow at. Without the HUD the place
/// is marked on the game's own minimap instead.
/// </summary>
public static unsafe class QuestLink
{
    // its name, what to do now, "territory|map|x|z|radius" or nothing, "1" when the HUD shows it, our icon's picture, and what to call it
    private const string Shared = "Blitz.Quest";
    private const uint Icon = 71003;               // the game's own "go here" for the story
    private static string[]? board;
    private static DateTime next;
    private static (short X, short Y)? put;

    public static void Init()
    {
        // the HUD says when it's been clicked there: "title", "objective" or "banner"
        try { Plugin.Pi.GetIpcProvider<string, object?>(Gate).RegisterAction(what => Plugin.Framework.RunOnFrameworkThread(() => UI.QuestCardWindow.Clicked(what))); }
        catch (Exception e) { Plugin.Log.Debug("Commsphere: quests for the HUD: " + e.Message); }
        try { board = Plugin.Pi.GetOrCreateData(Shared, () => new string[6]); board[4] = Path.Combine(Plugin.Pi.AssemblyLocation.DirectoryName!, "Images", "emblem.png"); board[5] = "Current Roleplay Quest"; Say("", "", ""); }
        catch (Exception e) { Plugin.Log.Debug("Commsphere: quests for the HUD: " + e.Message); }
    }

    private const string Gate = "Commsphere.Quest";
    public static void Dispose()
    {
        try { Plugin.Pi.GetIpcProvider<string, object?>(Gate).UnregisterAction(); } catch { }
        try { Mark(null); } catch { }
        if (board == null) return;
        Say("", "", "");
        board = null;
        try { Plugin.Pi.RelinquishData(Shared); } catch { }
    }

    private static void Say(string name, string now, string at) { if (board is { } b) (b[2], b[1], b[0]) = (at, now, name); }

    public static void Tick()
    {
        if (DateTime.UtcNow < next) return;
        next = DateTime.UtcNow.AddMilliseconds(300);
        if (Following.Now is not { } p || Following.Step is not { } s || !Plugin.Cs.IsLoggedIn) { Say("", "", ""); Mark(null); return; }
        var aim = Following.Aim();
        var at = "";
        if (aim is { } a) at = string.Create(CultureInfo.InvariantCulture, $"{a.T}|{UI.QuestMap.Of(a.T)?.Map ?? 0}|{a.X:0.0}|{a.Z:0.0}|{s.Goal?.Radius ?? 10}");
        Say(p.Quest!.Name, Line(p, s), at);
        Mark(board is { } b && b[3] == "1" || aim is not { } m || m.T != Plugin.Cs.TerritoryType ? null : new Vector3(m.X, m.Y, m.Z));
    }

    /// <summary>The step in a line, the way the game's own list has it.</summary>
    public static string Line(QuestProgress p, QuestStep s)
    {
        var l = s.Title.Trim() != "" ? Workshop.Fill(s.Title) : Workshop.GoalText(s.Goal);
        if (s.Goal?.Kind == "search" && Things.Goal(s) is { Need: > 1 } g) l += $" {g.Which.Count(Encounters.Found(p).Contains)}/{g.Need}";
        return l;
    }

    private static void Mark(Vector3? where)
    {
        var map = AgentMap.Instance();
        if (map == null) return;
        var all = map->MiniMapMarkers;
        // ours goes when the place changes; the game clears the list itself now and then, and then it's put back
        if (put is { } was)
        {
            var there = false;
            for (var i = 0; i < map->MiniMapMarkerCount && i < all.Length; i++)
            {
                ref var m = ref all[i].MapMarker;
                if (m.IconId != Icon || m.X != was.X || m.Y != was.Y) continue;
                if (where is { } w && (short)(w.X * 16) == was.X && (short)(w.Z * 16) == was.Y) { there = true; continue; }
                m.IconId = 0;
            }
            if (there) return;
            put = null;
        }
        if (where is not { } at) return;
        if (map->MiniMapMarkerCount >= all.Length || !map->AddMiniMapMarker(at, Icon)) return;
        var last = all[map->MiniMapMarkerCount - 1].MapMarker;
        put = (last.X, last.Y);
    }
}
