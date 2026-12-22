using System.Numerics;
using FFXIVClientStructs.FFXIV.Client.Game;
using Lumina.Excel.Sheets;

namespace Commsphere;

/// <summary>
/// RP Map sharing: while "Show me on the RP Map" is on, where you are goes to the server once a minute
/// (and right away when you change zone or ward). In Character you're a coloured sphere, Out of Character
/// a grey one. Switched off, it tells the server to take you off. Scanning is in UI/MapOverlay.
/// </summary>
public static class RpMap
{
    private static long sharedAs;                 // character we last put on the map (0 = none)
    private static DateTime nextSend = DateTime.MinValue;
    private static string lastPlace = "";
    private static Vector3 lastPos;
    private static DateTime lastSent = DateTime.MinValue;
    private static bool busy;
    public static string StatusText { get; private set; } = "You're not on the map.";

    /// <summary>Settings changed: act on the next tick instead of waiting a minute.</summary>
    public static void Changed() => nextSend = DateTime.MinValue;

    /// <summary>Called once a second from the plugin's update.</summary>
    public static void Tick()
    {
        if (busy)
            return;
        var c = Plugin.Session.Current;
        var want = Plugin.Config.MapShare && c != null && Plugin.Cs.IsLoggedIn;

        if (!want)
        {
            if (sharedAs != 0)
            {
                var id = sharedAs;
                sharedAs = 0;
                lastPlace = "";
                Run(() => Plugin.Api.StopMap(id), "You're not on the map.");
            }
            else
                StatusText = !Plugin.Config.MapShare ? "You're not on the map." : "Sign in first.";
            return;
        }

        var where = Where();
        if (where == null)
            return;
        var place = $"{where.Value.World}|{where.Value.Territory}|{where.Value.Ward}|{where.Value.Plot}|{c!.Id}";
        // same place: send once a minute, or every 15 seconds while you're walking around
        var moved = Vector3.Distance(where.Value.Pos, lastPos) > 8f && (DateTime.UtcNow - lastSent).TotalSeconds >= 15;
        if (place == lastPlace && DateTime.UtcNow < nextSend && !moved)
            return;
        lastPlace = place;
        lastPos = where.Value.Pos;
        lastSent = DateTime.UtcNow;
        nextSend = DateTime.UtcNow.AddSeconds(60);
        var w = where.Value;
        var cid = c.Id;
        sharedAs = cid;
        Run(() => Plugin.Api.ShareMap(new
        {
            characterId = cid, world = w.World, territory = w.Territory, map = w.Map, zone = w.Zone,
            ward = w.Ward, plot = w.Plot, x = w.Pos.X, z = w.Pos.Z,
        }), $"You're on the map: {w.Zone}{(w.Ward > 0 ? $", Ward {w.Ward}" : "")}.");
    }

    private static void Run(Func<Task> call, string ok)
    {
        busy = true;
        Task.Run(async () =>
        {
            try
            {
                await call();
                StatusText = ok;
            }
            catch (Exception e)
            {
                StatusText = "Couldn't reach the server: " + e.Message;
                nextSend = DateTime.UtcNow.AddSeconds(30);
            }
            finally
            {
                busy = false;
            }
        });
    }

    public readonly record struct Place(string World, uint Territory, uint Map, string Zone, int Ward, int Plot, Vector3 Pos);

    /// <summary>Where the player is now, or null if not in the world yet.</summary>
    public static unsafe Place? Where()
    {
        var p = Plugin.Ot.LocalPlayer;
        if (p == null)
            return null;
        var territory = (uint)Plugin.Cs.TerritoryType;
        if (territory == 0)
            return null;
        var zone = ZoneName(territory);
        int ward = 0, plot = 0;
        try
        {
            var hm = HousingManager.Instance();
            if (hm != null)
            {
                var wd = hm->GetCurrentWard();
                if (wd >= 0) ward = wd + 1;
                var pl = hm->GetCurrentPlot();
                if (pl >= 0) plot = pl + 1;
            }
        }
        catch
        {
            // not in housing
        }
        return new Place(p.CurrentWorld.Value.Name.ExtractText(), territory, Plugin.Cs.MapId, zone, ward, plot, p.Position);
    }

    public static string ZoneName(uint territory)
    {
        try
        {
            var row = Plugin.Dm.GetExcelSheet<TerritoryType>().GetRowOrDefault(territory);
            var n = row?.PlaceName.ValueNullable?.Name.ExtractText() ?? "";
            return n != "" ? n : "Somewhere";
        }
        catch
        {
            return "Somewhere";
        }
    }

    /// <summary>Plugin closing: take us off the map.</summary>
    public static void Dispose()
    {
        if (sharedAs == 0)
            return;
        var id = sharedAs;
        sharedAs = 0;
        try
        {
            Plugin.Api.StopMap(id).Wait(1500);
        }
        catch
        {
            // the server drops us after a few minutes anyway
        }
    }
}
