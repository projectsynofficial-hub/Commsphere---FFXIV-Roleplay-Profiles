using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Game.ClientState.Objects.SubKinds;
using static Commsphere.UI.Blitz;

namespace Commsphere.UI;

/// <summary>
/// Nearby Signals: players around you who are on Commsphere, with their On Air light.
/// Only asks the server while this tab is open (every 20 seconds), to keep traffic low.
/// </summary>
public sealed partial class MainWindow
{
    private sealed class NearbyPlayer
    {
        public string Name = "";
        public string World = "";
        public float Distance;
        public bool Found;
        public int Ic;
        public bool Lfrp;
    }

    private const float NearbyRange = 60f;      // yalms
    private readonly Dictionary<string, VersionResult> nearbyKnown = [];
    private DateTime nearbyAsked = DateTime.MinValue;
    private bool nearbyLoading, nearbyOnAirOnly;
    private List<NearbyPlayer> nearby = [];
    private DateTime nearbyScanned = DateTime.MinValue;

    private static string NearKey(string name, string world) => $"{name.Trim().ToLowerInvariant()}@{world.Trim().ToLowerInvariant()}";

    private void ScanNearby()
    {
        var me = Plugin.Ot.LocalPlayer;
        if (me == null)
        {
            nearby = [];
            return;
        }
        var list = new List<NearbyPlayer>();
        var seen = new HashSet<string>();
        foreach (var o in Plugin.Ot)
        {
            if (o is not IPlayerCharacter pc || pc.GameObjectId == me.GameObjectId)
                continue;
            float d;
            string name, world;
            try
            {
                d = Vector3.Distance(me.Position, pc.Position);
                name = pc.Name.TextValue;
                world = pc.HomeWorld.Value.Name.ExtractText();
            }
            catch
            {
                continue;
            }
            if (d > NearbyRange || name == "" || world == "" || !seen.Add(NearKey(name, world)))
                continue;
            var k = NearKey(name, world);
            var known = nearbyKnown.GetValueOrDefault(k);
            list.Add(new NearbyPlayer { Name = name, World = world, Distance = d, Found = known?.Found ?? false, Ic = known?.Ic ?? 0, Lfrp = known?.Lfrp ?? false });
        }
        // people looking for RP first, then closest
        nearby = list.OrderByDescending(p => p.Lfrp).ThenBy(p => p.Distance).ToList();
    }

    private void AskNearby()
    {
        if (nearbyLoading || string.IsNullOrEmpty(Cfg.ServerUrl))
            return;
        var ask = nearby.Where(p => !Cfg.Ignored.Contains(Configuration.Key(p.Name, p.World))).Take(48).Select(p => (p.Name, p.World)).ToList();
        nearbyAsked = DateTime.UtcNow;
        if (ask.Count == 0)
            return;
        nearbyLoading = true;
        Task.Run(async () =>
        {
            try
            {
                var res = await Plugin.Api.Versions(ask);
                await Plugin.Framework.RunOnFrameworkThread(() =>
                {
                    foreach (var r in res.Results)
                        nearbyKnown[r.Key] = r;
                });
            }
            catch (Exception e)
            {
                Plugin.Log.Debug("Commsphere nearby: " + e.Message);
            }
            finally
            {
                nearbyLoading = false;
            }
        });
    }

    private void NearbyTab(float lx, float lw, float top, Vector2 pMin, Vector2 pMax, Vector2 max)
    {
        if ((DateTime.UtcNow - nearbyScanned).TotalSeconds > 1)
        {
            nearbyScanned = DateTime.UtcNow;
            ScanNearby();
        }
        if ((DateTime.UtcNow - nearbyAsked).TotalSeconds > 20)
            AskNearby();

        var on = nearby.Where(p => p.Found && (!nearbyOnAirOnly || p.Ic == 1) && !Cfg.Ignored.Contains(Configuration.Key(p.Name, p.World))).ToList();
        using (Use(Small))
            Text(new Vector2(lx + 14 * S, top - 4 * S),
                $"{on.Count} on Commsphere within {NearbyRange:0} yalms  \u00B7  {nearby.Count} players around", Soft);

        var listH = FillList(top + 56 * S, pMax, 314 * S, 6);
        ColumnHeader(lx, lw, top + 30 * S, "Player", "Distance", "IC");
        RowLine(lx, lx + lw, top + 50 * S);
        ImGui.SetCursorScreenPos(new Vector2(lx - 40 * S, top + 56 * S));
        Options.PushFieldStyle();
        if (ImGui.BeginChild("##nearlist", new Vector2(lw + 40 * S, listH)))
        {
            ImGui.SetWindowFontScale(Blitz.Fs);
            var y = ImGui.GetCursorScreenPos().Y;
            foreach (var p in on)
            {
                var k = Configuration.Key(p.Name, p.World);
                var display = Cfg.Directory.TryGetValue(k, out var seen) ? seen.Display : p.Name;
                var sel = viewing != null && Configuration.Key(viewing.Value.Name, viewing.Value.World) == k;
                if (ListRow($"##near{k}", lx, lw, y, sel, Short(display, 22), White, $"{p.Distance:0}y", Soft, p.Lfrp ? "LFRP" : p.Ic == 1 ? "IC" : "-", p.Ic == 1 || p.Lfrp ? Green : Soft))
                    ShowPlayerHere(p.Name, p.World);
                var (nn, nw) = (p.Name, p.World);
                RightClickMenu(new Vector2(lx, y), new Vector2(lx + lw, y + 38 * S), display, () => ProfileMenu(nn, nw));
                y += 40 * S;
            }
            if (on.Count == 0)
                using (Use(Small))
                    Text(new Vector2(lx + 14 * S, y + 10 * S),
                        Plugin.Ot.LocalPlayer == null ? "Log in to a character first." : nearbyLoading ? "Scanning..." : "No signals nearby. Try a busier spot!", Soft);
            ImGui.SetCursorScreenPos(new Vector2(lx, y));
            ImGui.Dummy(new Vector2(1, 1));
        }
        ImGui.EndChild();
        Options.PopFieldStyle();

        var ty = top + 56 * S + listH + 16 * S;
        if (TickBox("##nearonair", "In Character only", nearbyOnAirOnly, new Vector2(lx, ty), lw))
            nearbyOnAirOnly = !nearbyOnAirOnly;

        if (viewing == null)
        {
            Panel(pMin, pMax);
            PanelText(pMin, "Nearby Players",
                "Commsphere players around you, closest first. The list refreshes while this tab is open. Pick someone to read their profile.");
            Hints(pMin, max, ("F", "Scan now", () => { ScanNearby(); AskNearby(); }));
            return;
        }
        ViewingPanel(pMin, pMax, max);
    }
}
