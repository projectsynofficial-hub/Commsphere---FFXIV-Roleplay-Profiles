using System.Numerics;
using FFXIVClientStructs.FFXIV.Client.Game;
using Lumina.Excel.Sheets;

namespace Commsphere;

/// <summary>
/// RP Map sharing: while "Show me on the RP Map" is on, where you are goes along with the plugin's check-in (Beat). In
/// Character you're a coloured sphere, Out of Character a grey one. Switched off, it tells the server to take you off.
/// Scanning is in UI/MapOverlay.
/// </summary>
public static class RpMap
{
    private static long sharedAs;                 // character we last put on the map (0 = none)
    private static bool busy;
    public static string StatusText { get; private set; } = "You're not on the map.";

    /// <summary>Settings changed: act now instead of at the next check-in.</summary>
    public static void Changed() => Beat.Now();

    /// <summary>Once a second: comes off the map when sharing is switched off.</summary>
    public static void Tick()
    {
        if (busy) return;
        if (Plugin.Config.MapShare && Plugin.Session.Current != null) return;
        StatusText = !Plugin.Config.MapShare ? "You're not on the map." : "Sign in first.";
        if (sharedAs == 0) return;
        var id = sharedAs;
        sharedAs = 0;
        busy = true;
        Task.Run(async () =>
        {
            try { await Plugin.Api.StopMap(id); }
            catch (Exception e) { Failed(e.Message); }
            finally { busy = false; }
        });
    }

    public static void Shared(long as_, Place w)
    {
        if (as_ != 0 || Plugin.Config.MapShare) sharedAs = as_;   // switched off while the answer was on its way: Tick takes you off
        if (!Plugin.Config.MapShare) return;
        StatusText = as_ != 0 ? $"You're on the map: {w.Zone}{(w.Ward > 0 ? $", Ward {w.Ward}" : "")}." : "This character is hidden, so it isn't on the map.";
    }

    public static void Failed(string why) => StatusText = "Couldn't reach the server: " + why;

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
