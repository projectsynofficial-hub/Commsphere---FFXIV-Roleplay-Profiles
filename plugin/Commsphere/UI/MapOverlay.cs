using System.Numerics;
using Dalamud.Bindings.ImGui;
using FFXIVClientStructs.FFXIV.Client.UI;
using FFXIVClientStructs.FFXIV.Client.UI.Agent;
using FFXIVClientStructs.FFXIV.Component.GUI;
using Lumina.Excel.Sheets;
using static Commsphere.UI.Blitz;

namespace Commsphere.UI;

/// <summary>
/// The RP Map on the game's own map window, the way Total RP 3 does it: a Scan for RPers button by the map,
/// and after a scan, a sphere for each person sharing on the map you're looking at (blue, or red for 18+
/// profiles). Hover a sphere for their name and what they're up to; click it to open their profile.
/// Scanning works on any zone's map, not only the one you're in.
/// </summary>
public static class MapOverlay
{
    private static List<MapPerson> found = [];
    private static List<Stash> stashes = [];
    private static List<MapEvent> events = [];
    private static List<MemorySphere> spheres = [];
    private static uint scannedTerritory;
    private static string scannedWorld = "";
    private static DateTime scannedAt = DateTime.MinValue;
    private static bool scanning;
    private static bool spots;
    private static string note = "";

    private static readonly Vector4 IcSphere = new(0.40f, 0.92f, 0.45f, 1f);   // In Character: green, so it stands out on the blue map
    private static readonly Vector4 RedSphere = new(1f, 0.32f, 0.38f, 1f);
    private static readonly Vector4 GreySphere = new(0.62f, 0.66f, 0.72f, 1f);

    public static unsafe void Draw()
    {
        if (!Plugin.Config.MapScanButton && Following.Step == null || !Plugin.Cs.IsLoggedIn)
            return;
        var addon = Plugin.Gui.GetAddonByName<AddonAreaMap>("AreaMap");
        if (addon == null)
            return;
        var unit = (AtkUnitBase*)addon;
        if (!unit->IsVisible)
            return;
        var agent = AgentMap.Instance();
        if (agent == null)
            return;

        var territory = agent->SelectedTerritoryId;
        var mapId = agent->SelectedMapId;
        var world = RpMap.Where()?.World ?? "";
        var scale = unit->Scale;

        // where the map picture sits on screen
        var comp = addon->ComponentMap;
        if (comp == null || ((AtkComponentBase*)comp)->OwnerNode == null)
            return;
        var node = (AtkResNode*)((AtkComponentBase*)comp)->OwnerNode;
        var nodeMin = new Vector2(node->ScreenX, node->ScreenY) + ImGui.GetMainViewport().Pos;
        var nodeSize = new Vector2(node->Width, node->Height) * scale;
        var centre = nodeMin + nodeSize / 2;

        if (Plugin.Config.MapScanButton) ScanButton(nodeMin, nodeSize, scale, territory, world);


        var map = Plugin.Dm.GetExcelSheet<Map>().GetRowOrDefault(mapId);
        if (map == null)
            return;
        var sf = map.Value.SizeFactor / 100f;
        var off = new Vector2(map.Value.OffsetX, map.Value.OffsetY);
        var area = &addon->AreaMap;
        var panRaw = new Vector2(area->MapOffsetX, area->MapOffsetY);

        var mz = area->MapScale;
        Vector2 ToScreen(float x, float z)
        {
            var tex = (new Vector2(x, z) + off) * sf;      // texels from the map's centre
            // the map texture zoomed around the map's middle, then panned; MapNudge lines it up with the game's arrow
            return centre + (MapNudge + mz * (tex - panRaw)) * scale;
        }

        if (Following.Step != null)
        {
            var bg = ImGui.GetBackgroundDrawList();
            bg.PushClipRect(nodeMin, nodeMin + nodeSize, true);
            QuestOverlay.OnMap(bg, ToScreen, territory, RpMap.Where() is { } at0 && at0.Territory == territory ? at0.Ward : 0, scale);
            bg.PopClipRect();
            // it's there to be clicked, like the game's own
            if (Following.Aim() is { } aim && aim.T == territory && ToScreen(aim.X, aim.Z) is var spot && spot.X > nodeMin.X && spot.Y > nodeMin.Y && spot.X < nodeMin.X + nodeSize.X && spot.Y < nodeMin.Y + nodeSize.Y && Vector2.Distance(ImGui.GetMousePos(), spot) < 15f * scale)
            {
                var half = new Vector2(15f * scale);
                ImGui.BeginTooltip();
                ImGui.TextColored(Gold, Following.Now!.Quest!.Name);
                ImGui.TextColored(White, QuestLink.Line(Following.Now, Following.Step));
                ImGui.EndTooltip();
                ImGui.SetNextWindowPos(spot - half, ImGuiCond.Always);
                ImGui.SetNextWindowSize(half * 2, ImGuiCond.Always);
                ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, Vector2.Zero);
                ImGui.PushStyleVar(ImGuiStyleVar.WindowBorderSize, 0f);
                ImGui.PushStyleVar(ImGuiStyleVar.WindowMinSize, Vector2.One);
                var up = ImGui.Begin("##rpmapquest", ImGuiWindowFlags.NoDecoration | ImGuiWindowFlags.NoBackground | ImGuiWindowFlags.NoSavedSettings | ImGuiWindowFlags.NoFocusOnAppearing | ImGuiWindowFlags.NoNav | ImGuiWindowFlags.NoMove);
                ImGui.PopStyleVar(3);
                if (up) { GameCursor.Mark(); if (Hit("##openquest", spot - half, half * 2).Clicked) QuestCardWindow.Clicked("map"); }
                ImGui.End();
            }
        }

        var fresh = scannedTerritory == territory && scannedWorld == world && (DateTime.UtcNow - scannedAt).TotalMinutes < 5;
        if (!fresh || (found.Count == 0 && stashes.Count == 0 && events.Count == 0 && spheres.Count == 0))
            return;

        // spheres grow and shrink with the map's zoom, like the game's own markers (within limits, so they stay clickable)
        var r = Math.Clamp(5f * mz, 3.5f, 9f) * scale;

        // which people go on this picture
        var here = RpMap.Where();
        var myWard = here != null && here.Value.Territory == territory ? here.Value.Ward : 0;
        var dl = ImGui.GetBackgroundDrawList();
        dl.PushClipRect(nodeMin, nodeMin + nodeSize, true);
        var mouse = ImGui.GetMousePos();
        var myName = Plugin.Ot.LocalPlayer?.Name.TextValue ?? "";
        var myHome = Plugin.Ot.LocalPlayer?.HomeWorld.Value.Name.ExtractText() ?? "";
        MapPerson? hovered = null;
        Vector2 hoveredAt = default;
        foreach (var p in found)
        {
            if (p.X == null || p.Z == null) continue;
            if (p.Map != 0 && mapId != 0 && p.Map != mapId) continue;
            if (myWard > 0 && p.Ward != myWard) continue;
            if (Plugin.Config.MapHideAdult && p.Adult) continue;
            // your own sphere follows you live; everyone else is where they last told the server
            var mine = here != null && here.Value.Territory == territory && p.Name == myName && p.HomeWorld == myHome;
            var at = mine ? ToScreen(here!.Value.Pos.X, here.Value.Pos.Z) : ToScreen(p.X.Value, p.Z.Value);
            if (at.X < nodeMin.X || at.Y < nodeMin.Y || at.X > nodeMin.X + nodeSize.X || at.Y > nodeMin.Y + nodeSize.Y) continue;
            Sphere(dl, at, r, !p.Ic ? GreySphere : p.Adult ? RedSphere : IcSphere);
            if (p.Lfrp) dl.AddCircle(at, r + 2.5f * scale, ImGui.GetColorU32(Gold), 20, 2f * scale);   // looking for RP: a gold ring
            if (Vector2.Distance(mouse, at) < r + 3f * scale) { hovered = p; hoveredAt = at; }
        }
        // stashes people have left: little gold boxes
        Stash? hoveredStash = null;
        Vector2 stashAt = default;
        if (Plugin.Config.MapShowStashes)
        {
            foreach (var st in stashes)
            {
                if (st.X == null || st.Z == null) continue;
                if (st.Map != 0 && mapId != 0 && st.Map != mapId) continue;
                if (myWard > 0 && st.Ward != myWard) continue;
                var at = ToScreen(st.X.Value, st.Z.Value);
                if (at.X < nodeMin.X || at.Y < nodeMin.Y || at.X > nodeMin.X + nodeSize.X || at.Y > nodeMin.Y + nodeSize.Y) continue;
                var h = r * 0.9f;
                dl.AddRectFilled(at - new Vector2(h + 1.5f * scale), at + new Vector2(h + 1.5f * scale), ImGui.GetColorU32(new Vector4(0.15f, 0.08f, 0.02f, 1f)), 2f * scale);
                dl.AddRectFilled(at - new Vector2(h), at + new Vector2(h), ImGui.GetColorU32(st.Mine ? Teal : Gold), 2f * scale);
                dl.AddLine(at - new Vector2(h, h * 0.2f), at + new Vector2(h, -h * 0.2f), ImGui.GetColorU32(new Vector4(0.3f, 0.16f, 0.03f, 1f)), 1.2f * scale);
                if (Vector2.Distance(mouse, at) < h + 3f * scale) { hoveredStash = st; stashAt = at; }
            }
        }

        // memory spheres: a deep blue orb with a gold rim (pale once you've played it)
        MemorySphere? hoveredSphere = null;
        foreach (var sp in spheres)
        {
            if (sp.Map != 0 && mapId != 0 && sp.Map != mapId) continue;
            if (myWard > 0 && sp.Ward != myWard) continue;
            if (SphereOverlay.Hidden(sp)) continue;
            var at = ToScreen(sp.X, sp.Z);
            if (at.X < nodeMin.X || at.Y < nodeMin.Y || at.X > nodeMin.X + nodeSize.X || at.Y > nodeMin.Y + nodeSize.Y) continue;
            SphereOverlay.Orb(dl, at, r, sp.Mine || Plugin.Config.SpheresPlayed.Contains(sp.Id), 1f);
            if (Vector2.Distance(mouse, at) < r + 3f * scale) hoveredSphere = sp;
        }
        if (hoveredSphere != null && hovered == null && hoveredStash == null)
        {
            ImGui.BeginTooltip();
            ImGui.TextColored(Gold, hoveredSphere.Title);
            ImGui.TextColored(Soft, hoveredSphere.Mine ? "Your memory sphere" : Disguise.Of($"A memory sphere left by {hoveredSphere.Display}"));
            if (hoveredSphere.Ward > 0) ImGui.TextUnformatted($"Ward {hoveredSphere.Ward}{(hoveredSphere.Plot > 0 ? $", Plot {hoveredSphere.Plot}" : "")}");
            if (hoveredSphere.KeyName != "") ImGui.TextUnformatted($"Needs {hoveredSphere.KeyName}");
            ImGui.EndTooltip();
        }

        // board events happening around now, pinned here: a gold star
        MapEvent? hoveredEvent = null;
        foreach (var ev in events)
        {
            if (ev.X == null || ev.Z == null) continue;
            if (ev.Map != 0 && mapId != 0 && ev.Map != mapId) continue;
            if (myWard > 0 && ev.Ward != myWard) continue;
            if (Plugin.Config.MapHideAdult && ev.Mature) continue;
            var at = ToScreen(ev.X.Value, ev.Z.Value);
            if (at.X < nodeMin.X || at.Y < nodeMin.Y || at.X > nodeMin.X + nodeSize.X || at.Y > nodeMin.Y + nodeSize.Y) continue;
            var R = r * 1.6f;
            for (var k = 0; k < 5; k++)
            {
                var a0 = -MathF.PI / 2 + k * 2 * MathF.PI / 5;
                var a1 = a0 + MathF.PI / 5;
                var a2 = a0 - MathF.PI / 5;
                var tip = at + new Vector2(MathF.Cos(a0), MathF.Sin(a0)) * R;
                var l = at + new Vector2(MathF.Cos(a1), MathF.Sin(a1)) * R * 0.45f;
                var rr = at + new Vector2(MathF.Cos(a2), MathF.Sin(a2)) * R * 0.45f;
                dl.AddTriangleFilled(tip, l, rr, ImGui.GetColorU32(Gold));
            }
            dl.AddCircleFilled(at, R * 0.45f, ImGui.GetColorU32(Gold), 12);
            if (Vector2.Distance(mouse, at) < R + 2f * scale) hoveredEvent = ev;
        }
        if (hoveredEvent != null && hovered == null)
        {
            ImGui.BeginTooltip();
            ImGui.TextColored(Gold, hoveredEvent.Title);
            ImGui.TextColored(Soft, $"Event by {hoveredEvent.Host}");
            if (hoveredEvent.Starts is { } st)
            {
                var local = DateTimeOffset.FromUnixTimeMilliseconds(st).ToLocalTime();
                ImGui.TextUnformatted(local > DateTimeOffset.Now ? $"Starts {local:t}" : $"Started {local:t}");
            }
            if (hoveredEvent.Location != "") ImGui.TextUnformatted(hoveredEvent.Location);
            ImGui.EndTooltip();
        }

        if (Plugin.Config.MapShowSelf && here != null && here.Value.Territory == territory)
        {
            var me = ToScreen(here.Value.Pos.X, here.Value.Pos.Z);
            dl.AddCircle(me, r + 3f * scale, ImGui.GetColorU32(Gold), 20, 2f);
        }
        dl.PopClipRect();

        if (hovered == null && hoveredStash != null)
        {
            ImGui.BeginTooltip();
            ImGui.TextColored(Gold, hoveredStash.Name);
            ImGui.TextColored(Soft, hoveredStash.Mine ? "Your stash" : Disguise.Of($"Left by {hoveredStash.Owner}"));
            if (hoveredStash.Ward > 0) ImGui.TextUnformatted($"Ward {hoveredStash.Ward}{(hoveredStash.Plot > 0 ? $", Plot {hoveredStash.Plot}" : "")}");
            ImGui.TextUnformatted($"{hoveredStash.Count ?? 0} thing{(hoveredStash.Count == 1 ? "" : "s")} inside");
            ImGui.TextColored(Soft, "Walk up to it, then open it from Commsphere, Items, Stashes.");
            ImGui.EndTooltip();
        }

        if (hovered != null)
        {
            dl.AddCircle(hoveredAt, r + 3f * scale, ImGui.GetColorU32(Gold), 20, 2f);
            ImGui.BeginTooltip();
            ImGui.TextColored(FromHex(hovered.Color, White), Disguise.Of(hovered.Display));
            ImGui.TextColored(Soft, Disguise.Of($"{hovered.Name} @ {hovered.HomeWorld}"));
            ImGui.TextColored(hovered.Ic ? Green : Soft, hovered.Ic ? "In Character" : "Out of Character");
            if (hovered.Lfrp) ImGui.TextColored(Gold, "Looking for RP");
            if (hovered.Adult) ImGui.TextColored(RedSphere, "18+ profile");
            if (hovered.Ward > 0) ImGui.TextUnformatted($"Ward {hovered.Ward}{(hovered.Plot > 0 ? $", Plot {hovered.Plot}" : "")}");
            if (hovered.Currently != "")
            {
                ImGui.PushTextWrapPos(ImGui.GetFontSize() * 20);
                ImGui.TextUnformatted("Currently: " + hovered.Currently);
                ImGui.PopTextWrapPos();
            }
            ImGui.TextColored(Soft, "Click to open their profile.");
            ImGui.EndTooltip();
            // the map is the game's, and a click only reaches us over a window of our own: so there's a small unseen one on the sphere
            var half = new Vector2(r + 4f * scale);
            ImGui.SetNextWindowPos(hoveredAt - half, ImGuiCond.Always);
            ImGui.SetNextWindowSize(half * 2, ImGuiCond.Always);
            ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, Vector2.Zero);
            ImGui.PushStyleVar(ImGuiStyleVar.WindowBorderSize, 0f);
            ImGui.PushStyleVar(ImGuiStyleVar.WindowMinSize, Vector2.One);
            var over = ImGui.Begin("##rpmapsphere", ImGuiWindowFlags.NoDecoration | ImGuiWindowFlags.NoBackground | ImGuiWindowFlags.NoSavedSettings |
                                                   ImGuiWindowFlags.NoFocusOnAppearing | ImGuiWindowFlags.NoNav | ImGuiWindowFlags.NoMove);
            ImGui.PopStyleVar(3);
            if (over)
            {
                GameCursor.Mark();
                if (Hit("##open", hoveredAt - half, half * 2).Clicked)
                {
                    Sfx.Request(Sfx.Kind.Open);
                    Plugin.Main.ShowPlayer(hovered.Name, hovered.HomeWorld);
                }
            }
            ImGui.End();
        }
    }

    // a small glassy ball: dark rim, coloured body, bright highlight
    private static void Sphere(ImDrawListPtr dl, Vector2 c, float r, Vector4 col)
    {
        dl.AddCircleFilled(c, r + 1.5f, ImGui.GetColorU32(new Vector4(0.02f, 0.05f, 0.12f, 0.9f)), 20);
        dl.AddCircleFilled(c, r, ImGui.GetColorU32(col with { W = 0.95f }), 20);
        dl.AddCircleFilled(c + new Vector2(0, r * 0.25f), r * 0.7f, ImGui.GetColorU32((col * 0.7f) with { W = 0.6f }), 16);
        dl.AddCircleFilled(c - new Vector2(r * 0.3f, r * 0.35f), r * 0.32f, ImGui.GetColorU32(new Vector4(1, 1, 1, 0.85f)), 12);
    }

    // Checked in game against the player's arrow at several zoom levels: without it the maths lands about this
    // far up-left of the arrow, whatever the zoom, so everything is pushed this much down-right (unscaled pixels).
    private static readonly Vector2 MapNudge = new(5, 19);

    /// <summary>
    /// The scan control, tucked into the map picture's bottom-right corner: the Commsphere orb with a SCAN plate
    /// beside it. The orb pulses while scanning, and wears a gold count once a scan has found people.
    /// </summary>
    private static void ScanButton(Vector2 mapMin, Vector2 mapSize, float scale, uint territory, string world)
    {
        var fresh = scannedTerritory == territory && scannedWorld == world && (DateTime.UtcNow - scannedAt).TotalMinutes < 5;
        var count = fresh ? found.Count(p => !(Plugin.Config.MapHideAdult && p.Adult)) : -1;

        var k = scale;
        var orb = 40f * k;
        var plateH = 26f * k;
        var label = scanning ? "SCANNING" : "SCAN";
        var textSize = ImGui.CalcTextSize(label);
        var plateW = textSize.X + 30f * k;
        var size = new Vector2(orb * 0.55f + plateW, orb);
        // left of the game's round resize handle in that corner, and up off the frame
        var pos = mapMin + mapSize - size - new Vector2(46, 18) * k;
        var noteSize = note != "" ? ImGui.CalcTextSize(note) + new Vector2(16, 8) : Vector2.Zero;
        // the caption sits above the button, right-aligned with it
        // a margin all round, so the pulse rings and badge aren't clipped at the window's edge
        var pad = new Vector2(16, 16) * k;
        var winMin = new Vector2(Math.Min(pos.X, pos.X + size.X - noteSize.X), pos.Y - (note != "" ? noteSize.Y + 6 : 0)) - pad;
        var winMax = pos + size + pad;

        ImGui.SetNextWindowPos(winMin, ImGuiCond.Always);
        ImGui.SetNextWindowSize(winMax - winMin, ImGuiCond.Always);
        ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, Vector2.Zero);
        ImGui.PushStyleVar(ImGuiStyleVar.WindowBorderSize, 0f);
        var open = ImGui.Begin("##rpmapscan", ImGuiWindowFlags.NoDecoration | ImGuiWindowFlags.NoBackground | ImGuiWindowFlags.NoSavedSettings |
                                        ImGuiWindowFlags.NoFocusOnAppearing | ImGuiWindowFlags.NoNav | ImGuiWindowFlags.NoMove);
        ImGui.PopStyleVar(2);
        if (open)
        {
            var dl = ImGui.GetWindowDrawList();
            dl.PushClipRect(winMin, winMax, false);
            ImGui.SetCursorScreenPos(pos);
            var clicked = ImGui.InvisibleButton("##scan", size);
            var hov = ImGui.IsItemHovered();
            if (clicked && !scanning)
                Scan(territory, world);
            if (hov)
                ImGui.SetTooltip("Scan this map for Commsphere players.");

            var oc = pos + new Vector2(orb / 2, orb / 2);
            // the plate: violet glass with an aqua edge, coming out from behind the orb
            var p0 = new Vector2(pos.X + orb * 0.55f, oc.Y - plateH / 2);
            var p1 = new Vector2(pos.X + size.X, oc.Y + plateH / 2);
            dl.AddRectFilledMultiColor(p0, p1,
                ImGui.GetColorU32(new Vector4(0.30f, 0.16f, 0.78f, 0.95f)), ImGui.GetColorU32(new Vector4(0.16f, 0.08f, 0.45f, 0.95f)),
                ImGui.GetColorU32(new Vector4(0.10f, 0.05f, 0.30f, 0.95f)), ImGui.GetColorU32(new Vector4(0.22f, 0.12f, 0.60f, 0.95f)));
            dl.AddRect(p0, p1, ImGui.GetColorU32(hov ? Gold : new Vector4(0.55f, 0.95f, 1f, 0.9f)), 0, ImDrawFlags.None, 1.5f * k);
            dl.AddLine(new Vector2(p0.X, p1.Y + 2 * k), new Vector2(p1.X, p1.Y + 2 * k), ImGui.GetColorU32(new Vector4(0.62f, 0.45f, 1f, 0.8f)), 1.5f * k);
            var tp = new Vector2(p0.X + orb * 0.45f + (p1.X - p0.X - orb * 0.45f - textSize.X) / 2, oc.Y - textSize.Y / 2);
            dl.AddText(tp + new Vector2(1, 1), ImGui.GetColorU32(new Vector4(0, 0, 0, 0.7f)), label);
            dl.AddText(tp, ImGui.GetColorU32(hov ? White : Gold), label);

            // the orb, pulsing while it scans
            if (scanning || hov)
            {
                var t = (float)(DateTime.UtcNow.TimeOfDay.TotalSeconds % 1.2 / 1.2);
                var r = orb / 2 + (scanning ? t * 14f * k : 3f * k);
                var a = scanning ? 1f - t : 0.6f;
                dl.AddCircle(oc, r, ImGui.GetColorU32(new Vector4(0.55f, 0.95f, 1f, 0.8f * a)), 32, 2f * k);
            }
            dl.AddCircleFilled(oc, orb / 2, ImGui.GetColorU32(new Vector4(0.02f, 0.06f, 0.16f, 0.9f)), 32);
            dl.AddImage(Emblem, oc - new Vector2(orb / 2), oc + new Vector2(orb / 2), Vector2.Zero, Vector2.One, ImGui.GetColorU32(new Vector4(1, 1, 1, 1)));

            // what the last scan found
            if (count >= 0)
            {
                var badge = count.ToString();
                var bs = ImGui.CalcTextSize(badge);
                var bc = new Vector2(pos.X + orb - 4 * k, pos.Y + 6 * k);
                var br = Math.Max(bs.X, bs.Y) / 2 + 4 * k;
                dl.AddCircleFilled(bc, br, ImGui.GetColorU32(count > 0 ? Gold : new Vector4(0.45f, 0.5f, 0.6f, 1f)), 20);
                dl.AddCircle(bc, br, ImGui.GetColorU32(new Vector4(0.25f, 0.15f, 0f, 1f)), 20, 1.2f * k);
                dl.AddText(bc - bs / 2, ImGui.GetColorU32(new Vector4(0.1f, 0.05f, 0f, 1f)), badge);
            }

            if (note != "")
            {
                var n0 = new Vector2(pos.X + size.X - noteSize.X, pos.Y - noteSize.Y - 6);
                dl.AddRectFilled(n0, n0 + noteSize, ImGui.GetColorU32(new Vector4(0.02f, 0.06f, 0.16f, 0.85f)));
                dl.AddRect(n0, n0 + noteSize, ImGui.GetColorU32(new Vector4(0.45f, 0.9f, 1f, 0.5f)));
                dl.AddText(n0 + new Vector2(8, 4), ImGui.GetColorU32(White), note);
            }
            dl.PopClipRect();
        }
        ImGui.End();
    }

    private static void Scan(uint territory, string world)
    {
        if (territory == 0 || world == "")
            return;
        if (string.IsNullOrEmpty(Plugin.Config.ServerUrl))
        {
            note = "Add the server in Commsphere Settings first.";
            return;
        }
        scanning = true;
        note = "";
        Task.Run(async () =>
        {
            try
            {
                var r = await Plugin.Api.Map(world, territory);
                found = r.People;
                events = r.Events;
                try
                {
                    stashes = Plugin.Config.MapShowStashes && !string.IsNullOrEmpty(Plugin.Config.Token)
                        ? (await Plugin.Api.ZoneStashes(world, territory)).Results : [];
                }
                catch
                {
                    stashes = [];
                }
                try { spheres = Plugin.Config.ShowSpheres && !string.IsNullOrEmpty(Plugin.Config.Token) ? (await Plugin.Api.ZoneSpheres(world, territory)).Results : []; }
                catch { spheres = []; }
                spots = r.Spots;
                scannedTerritory = territory;
                scannedWorld = world;
                scannedAt = DateTime.UtcNow;
                var shown = found.Count(p => !(Plugin.Config.MapHideAdult && p.Adult));
                note = shown == 0 && stashes.Count > 0 ? $"Nobody's sharing in {RpMap.ZoneName(territory)} right now, but there {(stashes.Count == 1 ? "is a stash" : $"are {stashes.Count} stashes")}."
                    : shown == 0 ? $"Nobody's sharing in {RpMap.ZoneName(territory)} on {world} right now."
                    : !spots ? "Sign in to Commsphere to see where they are."
                    : "";
                Sfx.Request(Sfx.Kind.Confirm);
            }
            catch (Exception e)
            {
                note = "Scan failed: " + e.Message;
                Sfx.Request(Sfx.Kind.Error);
            }
            finally
            {
                scanning = false;
            }
        });
    }
}
