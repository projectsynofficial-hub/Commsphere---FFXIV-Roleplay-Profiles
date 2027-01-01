using System.Numerics;
using Dalamud.Bindings.ImGui;
using Lumina.Excel.Sheets;
using static Commsphere.UI.Blitz;

namespace Commsphere.UI;

/// <summary>
/// A zone's map in the Quest Maker. Draw the way with clicks, or walk it with Record my route on; put ambushes, messages and the
/// place itself where they belong. The wheel zooms, dragging moves it about.
/// </summary>
public sealed class QuestMap
{
    private enum Tool { None, Point, Place, Ambush, Message }

    /// <summary>Whoever's about to be put down: the next click on the map is where they stand.</summary>
    public QuestFoe? Hand { get; private set; }
    public Action<QuestFoe>? Down;
    /// <summary>A group whose circle goes wherever the next click is.</summary>
    public QuestGroup? Circle { get; set; }
    public void Ring(QuestGroup? g) { (Circle, Hand, tool) = (g, null, Tool.None); if (g is { T: > 0 } && g.T != zone) (zone, zoom) = (g.T, -1); }
    private QuestFoe? lifted;
    public void Hold(QuestFoe? f) { Hand = f; Circle = null; tool = Tool.None; if (f is { T: > 0 } && f.T != zone) (zone, zoom) = (f.T, -1); }

    private uint zone;
    private string find = "";
    private Vector2 at;                          // the middle of the view, in the map picture's own dots from its centre
    private float zoom = -1;                     // screen dots to one of those; -1 to fit everything in
    private Tool tool;
    private bool dragged;
    private int grabbed = -1;
    private static List<(uint Id, string Name)>? zones;

    // the walk being recorded
    private static List<TrailPoint>? walk;
    private static QuestStep? walkFor;
    public static bool Walking => walk != null;

    public void Forget() { zoom = -1; zone = 0; tool = Tool.None; grabbed = -1; Hand = lifted = null; Circle = null; }

    // ---------- a zone's map ----------

    public readonly record struct Sheet(uint Map, string Path, float Scale, Vector2 Off);

    public static Sheet? Of(uint territory)
    {
        if (territory == 0 || !Plugin.Dm.GetExcelSheet<TerritoryType>().TryGetRow(territory, out var t) || t.Map.ValueNullable is not { } m) return null;
        var id = m.Id.ExtractText();
        return id == "" ? null : new(m.RowId, $"ui/map/{id}/{id.Replace("/", "")}_m.tex", m.SizeFactor / 100f, new(m.OffsetX, m.OffsetY));
    }

    /// <summary>Everywhere a quest could go: the zones, towns and housing wards with a map of their own.</summary>
    private static List<(uint Id, string Name)> Zones() => zones ??= Plugin.Dm.GetExcelSheet<TerritoryType>().Where(t => t.TerritoryIntendedUse.RowId is 0 or 1 or 13 or 23 or 44 or 49 or 60 && t.Map.RowId > 0)
        .Select(t => (t.RowId, Name: t.PlaceName.ValueNullable?.Name.ExtractText() ?? "")).Where(t => t.Name != "").DistinctBy(t => t.Name).OrderBy(t => t.Name).ToList();

    private static Vector2 Dots(Sheet s, float x, float z) => (new Vector2(x, z) + s.Off) * s.Scale;
    private static Vector2 World(Sheet s, Vector2 dots) => dots / s.Scale - s.Off;

    // ---------- drawing it ----------

    public void Draw(QuestDraft q, int step, Vector2 a, Vector2 b)
    {
        var steps = q.Item.Data.Steps;
        var s = steps[step];
        on = q.Item;
        Panel(a, b, new Vector4(0, 0, 0, 0.92f));
        if (zone == 0)
            zone = new[] { s.Goal?.Territory ?? 0, s.Trail.LastOrDefault()?.T ?? 0, s.Spots.FirstOrDefault()?.T ?? 0 }
                .Concat(Enumerable.Range(0, step).Reverse().SelectMany(i => new[] { steps[i].Goal?.Territory ?? 0, steps[i].Trail.LastOrDefault()?.T ?? 0 }))
                .FirstOrDefault(t => t > 0, Plugin.Cs.TerritoryType);
        if (zoom < 0 && Of(zone) is { } first) Fit(first, s, b - a);
        var sheet = Of(zone);
        var mid = (a + b) / 2;
        Vector2 To(float x, float z) => sheet is { } sh ? mid + (Dots(sh, x, z) - at) * zoom : mid;

        // the buttons are asked first, so a click on one isn't a click on the map as well; they're drawn on top of it
        DL.ChannelsSplit(2);
        DL.ChannelsSetCurrent(1);
        Buttons(q, s, a, b);
        DL.ChannelsSetCurrent(0);
        DL.PushClipRect(a + Vector2.One, b - Vector2.One, true);
        if (sheet is { } sh2)
        {
            var half = new Vector2(1024) * zoom;
            var c = mid - at * zoom;
            try { DL.AddImage(Plugin.Tp.GetFromGame(sh2.Path).GetWrapOrEmpty().Handle, c - half, c + half, Vector2.Zero, Vector2.One, U(0.58f, 0.70f, 1f, 1)); } catch { }
            for (var k = 0; k <= 8; k++) { var o = half * (k / 4f - 1); DL.AddLine(new Vector2(c.X + o.X, c.Y - half.Y), new Vector2(c.X + o.X, c.Y + half.Y), U(0.25f, 0.56f, 0.48f, 0.35f)); DL.AddLine(new Vector2(c.X - half.X, c.Y + o.Y), new Vector2(c.X + half.X, c.Y + o.Y), U(0.25f, 0.56f, 0.48f, 0.35f)); }
        }
        else using (Use(Small)) TextCentered(mid, "This zone has no map.", Soft);

        var trail = walk != null && walkFor == s ? walk : s.Trail;
        QuestOverlay.Line(DL, trail, To, zone, 1.35f * S);
        foreach (var p in trail.Where(p => p.T == zone && (tool is Tool.Point or Tool.None) && trail.Count < 60)) DL.AddCircleFilled(To(p.X, p.Z), 3.6f * S, U(1f, 0.93f, 0.7f, 1), 12);
        if (trail.FirstOrDefault() is { } start && start.T == zone) { DL.AddCircleFilled(To(start.X, start.Z), 9 * S, U(0.01f, 0.06f, 0.2f, 1), 20); DL.AddCircleFilled(To(start.X, start.Z), 6.5f * S, U(Teal), 20); }
        if (s.Goal is { Territory: > 0 } g && g.Territory == zone)
        {
            if (sheet is { } sh3) { var r = Math.Max(3, g.Radius) * sh3.Scale * zoom; DL.AddCircleFilled(To(g.X, g.Z), r, U(Gold with { W = 0.13f }), 40); DL.AddCircle(To(g.X, g.Z), r, U(Gold with { W = 0.6f }), 40, 1.4f * S); }
            QuestOverlay.End(DL, To(g.X, g.Z), 1.2f * S, g.Kind == "battle");
        }
        for (var i = 0; i < s.Groups.Count && s.Walk == "mine"; i++)
        {
            var o = s.Groups[i];
            if (sheet is not { } sh4) break;
            var hand = o == Circle;
            if (o.T != zone && !hand) continue;
            var c = hand ? ImGui.GetMousePos() : To(o.X, o.Z);
            var r = o.Radius * sh4.Scale * zoom;
            var col = new Vector4(1f, 0.45f, 0.36f, 1);
            DL.AddCircleFilled(c, r, U(col with { W = 0.16f }), 64);
            DL.AddCircle(c, r, U(col with { W = hand ? Pulse : 0.85f }), 64, 1.8f * S);
            using (Use(Menu)) { var t = (i + 1).ToString(); Text(c - Measure(t) / 2, t, col); }
        }
        for (var i = 0; i < s.Spots.Count; i++)
        {
            var o = s.Spots[i];
            if (o.T != zone) continue;
            var c = To(o.X, o.Z);
            var col = o.Kind == "ambush" ? new Vector4(1f, 0.6f, 0.54f, 1) : Gold;
            DL.AddCircleFilled(c, 13 * S, U(0.02f, 0.12f, 0.31f, 1), 24);
            DL.AddCircle(c, 13 * S, U(col), 24, 2.2f * S);
            using (Use(Small)) { var t = ((char)('A' + i)).ToString(); Text(c - Measure(t) / 2, t, col, false); }
        }
        foreach (var (f, foe) in Placed(s))
        {
            var c = To(f.X, f.Z);
            var col = f == Hand ? Gold : foe ? f.Ally ? Teal : new Vector4(1f, 0.6f, 0.54f, 1) : Aqua;
            DL.AddTriangleFilled(c + new Vector2(MathF.Sin(f.Yaw), MathF.Cos(f.Yaw)) * 22 * S, c + new Vector2(MathF.Sin(f.Yaw + 0.6f), MathF.Cos(f.Yaw + 0.6f)) * 13 * S, c + new Vector2(MathF.Sin(f.Yaw - 0.6f), MathF.Cos(f.Yaw - 0.6f)) * 13 * S, U(col));
            DL.AddCircleFilled(c, 14 * S, U(0.02f, 0.12f, 0.31f, 1), 24);
            DL.AddCircle(c, 14 * S, U(col), 24, 2.2f * S);
            Marks.Draw(f is QuestThing sv ? Saves.Is(sv) ? Marks.Mark.SphereAqua : Marks.Mark.Key : f.Person ? Marks.Mark.Mask : Marks.Mark.Claw, c, 9 * S, corner: false);
            using (Use(Small)) TextCentered(c + new Vector2(0, 17 * S), f.Name, White);
        }
        if (Hand is { } held && !(ImGui.GetMousePos() is var mp && (mp.X < a.X || mp.Y < a.Y || mp.X > b.X || mp.Y > b.Y)))
        {
            var c = ImGui.GetMousePos();
            DL.AddCircle(c, 14 * S, U(Gold with { W = Pulse }), 24, 2.2f * S);
            Marks.Draw(held is QuestThing sh_ ? Saves.Is(sh_) ? Marks.Mark.SphereAqua : Marks.Mark.Key : held.Person ? Marks.Mark.Mask : Marks.Mark.Claw, c, 9 * S, corner: false);
            using (Use(Small)) TextCentered(c + new Vector2(0, 17 * S), held.Name, Gold);
        }
        if (RpMap.Where() is { } me && me.Territory == zone)
        {
            var c = To(me.Pos.X, me.Pos.Z);
            var yaw = Plugin.Ot.LocalPlayer?.Rotation ?? 0;
            Vector2 D(float t, float l) => new Vector2(MathF.Sin(yaw + t), MathF.Cos(yaw + t)) * l * S;
            DL.AddTriangleFilled(c + D(0, 12), c + D(2.5f, 9), c + D(-2.5f, 9), U(1, 1, 1, 1));
            DL.AddTriangleFilled(c + D(0, 9), c + D(2.5f, 6), c + D(-2.5f, 6), U(0.2f, 0.75f, 1f, 1));
        }
        DL.PopClipRect();
        DL.ChannelsMerge();
        if (sheet is { } sheet2) Mouse(s, sheet2, a, b, mid, To);
    }

    private WsItem? on;                                     // its save points are on the map whichever step is open
    private IEnumerable<(QuestFoe Who, bool Foe)> Placed(QuestStep s) => s.People.Select(f => (f, false)).Concat(s.Things.Where(t => !Saves.Is(t)).Concat(Saves.All(on)).Select(f => ((QuestFoe)f, false))).Concat((s.Goal?.Kind == "battle" ? s.Fight?.Foes ?? [] : []).Select(f => (f, true))).Where(x => x.Item1.T == zone);

    private void Fit(Sheet sh, QuestStep s, Vector2 size)
    {
        var p = s.Trail.Where(t => t.T == zone).Select(t => Dots(sh, t.X, t.Z)).Concat(s.Spots.Where(o => o.T == zone).Select(o => Dots(sh, o.X, o.Z))).ToList();
        p.AddRange(Placed(s).Select(f => Dots(sh, f.Who.X, f.Who.Z)));
        if (s.Goal is { Territory: > 0 } g && g.Territory == zone) p.Add(Dots(sh, g.X, g.Z));
        var whole = Math.Min(size.X, size.Y) / 2048f;
        if (p.Count == 0) { (at, zoom) = (RpMap.Where() is { } me && me.Territory == zone ? Dots(sh, me.Pos.X, me.Pos.Z) : Vector2.Zero, whole * (RpMap.Where()?.Territory == zone ? 2.2f : 1.15f)); return; }
        var (lo, hi) = (p.Aggregate(Vector2.Min), p.Aggregate(Vector2.Max));
        at = (lo + hi) / 2;
        var need = Vector2.Max(hi - lo, new Vector2(260)) * 1.45f;
        zoom = Math.Clamp(Math.Min(size.X / need.X, size.Y / need.Y), whole, whole * 9);
    }

    private void Mouse(QuestStep s, Sheet sh, Vector2 a, Vector2 b, Vector2 mid, Func<float, float, Vector2> to)
    {
        ImGui.SetCursorScreenPos(a);
        var clicked = ImGui.InvisibleButton("##qmap", b - a);
        var over = ImGui.IsItemHovered();
        var m = ImGui.GetMousePos();
        var io = ImGui.GetIO();
        if (over && io.MouseWheel != 0)
        {
            var under = at + (m - mid) / zoom;
            var whole = Math.Min(b.X - a.X, b.Y - a.Y) / 2048f;
            zoom = Math.Clamp(zoom * MathF.Pow(1.18f, io.MouseWheel), whole * 0.8f, whole * 14);
            at = under - (m - mid) / zoom;
        }
        // a point of the trail can be picked up and moved
        int Near() { var best = -1; var d = 11 * S; for (var i = 0; i < s.Trail.Count; i++) if (s.Trail[i].T == zone && Vector2.Distance(to(s.Trail[i].X, s.Trail[i].Z), m) is var o && o < d) (best, d) = (i, o); return best; }
        var w = World(sh, at + (m - mid) / zoom);
        if (ImGui.IsItemActive())
        {
            if (ImGui.IsMouseClicked(ImGuiMouseButton.Left)) { dragged = false; lifted = Hand == null ? Placed(s).Select(x => x.Who).LastOrDefault(f => Vector2.Distance(to(f.X, f.Z), m) < 15 * S) : null; grabbed = lifted == null && Hand == null && tool is Tool.None or Tool.Point && walk == null ? Near() : -1; }
            if (ImGui.IsMouseDragging(ImGuiMouseButton.Left, 4))
            {
                dragged = true;
                if (lifted is { } l) (l.X, l.Z, l.Y) = (Round(w.X), Round(w.Y), 0);
                else if (grabbed >= 0 && grabbed < s.Trail.Count) (s.Trail[grabbed].X, s.Trail[grabbed].Z) = (Round(w.X), Round(w.Y));
                else at -= io.MouseDelta / zoom;
            }
        }
        if (lifted is { } was && dragged && !ImGui.IsMouseDown(ImGuiMouseButton.Left)) { lifted = null; Down?.Invoke(was); }
        if (over && (Hand != null || Circle != null) && ImGui.IsMouseClicked(ImGuiMouseButton.Right)) { Hand = null; Circle = null; return; }
        if (over && ImGui.IsMouseClicked(ImGuiMouseButton.Right) && Near() is >= 0 and var gone) { TakeOut(s.Trail, gone); return; }
        if (!clicked || dragged) return;
        if (Circle is { } ring) { (ring.T, ring.X, ring.Z) = (zone, Round(w.X), Round(w.Y)); Circle = null; Sfx.Request(Sfx.Kind.Confirm); return; }
        if (Hand is { } f)
        {
            // facing whoever's coming: back along the trail, or towards you
            var toward = s.Trail.LastOrDefault(t => t.T == zone) is { } t0 && Vector2.Distance(new(t0.X, t0.Z), w) > 1 ? new Vector2(t0.X, t0.Z) : RpMap.Where() is { } h0 && h0.Territory == zone ? new Vector2(h0.Pos.X, h0.Pos.Z) : w + Vector2.UnitY;
            (f.T, f.X, f.Y, f.Z, f.Yaw) = (zone, Round(w.X), 0, Round(w.Y), MathF.Round(MathF.Atan2(toward.X - w.X, toward.Y - w.Y), 2));
            Sfx.Request(Sfx.Kind.Confirm);
            Down?.Invoke(f);
            return;
        }
        switch (tool)
        {
            case Tool.Point when grabbed < 0 && s.Trail.Count < 200: Put(s.Trail, zone, w.X, w.Y); Sfx.Request(Sfx.Kind.Move); break;
            case Tool.Place when s.Goal is { } g:
                (g.Territory, g.X, g.Z, g.Y, g.Ward, g.Zone) = (zone, Round(w.X), Round(w.Y), 0, 0, RpMap.ZoneName(zone));
                if (RpMap.Where() is { Ward: > 0 } h && h.Territory == zone) g.Ward = h.Ward;
                tool = Tool.None; Sfx.Request(Sfx.Kind.Confirm);
                break;
            case Tool.Ambush or Tool.Message when s.Spots.Count < 8:
                s.Spots.Add(new TrailSpot { Kind = tool == Tool.Ambush ? "ambush" : "message", T = zone, X = Round(w.X), Z = Round(w.Y) });
                tool = Tool.None; Sfx.Request(Sfx.Kind.Confirm);
                Added?.Invoke(s.Spots.Count - 1);
                break;
        }
    }

    /// <summary>A new spot's been put down.</summary>
    public Action<int>? Added;

    private static float Round(float v) => MathF.Round(v, 1);

    internal static void Put(List<TrailPoint> t, uint zone, float x, float z) =>
        t.Add(new TrailPoint { T = zone, X = Round(x), Z = Round(z), Zone = t.Count == 0 || t[^1].T != zone ? RpMap.ZoneName(zone) : "" });

    /// <summary>The name of the zone goes along to whichever's first in it now.</summary>
    internal static void TakeOut(List<TrailPoint> t, int i)
    {
        if (t[i].Zone != "" && i + 1 < t.Count && t[i + 1].T == t[i].T) t[i + 1].Zone = t[i].Zone;
        t.RemoveAt(i);
    }

    // ---------- what you can do ----------

    private void Buttons(QuestDraft q, QuestStep s, Vector2 a, Vector2 b)
    {
        var name = Zones().FirstOrDefault(z => z.Id == zone).Name ?? RpMap.ZoneName(zone);
        if (Pill("qzone", name == "" ? "Pick a zone" : name, a + new Vector2(12, 12) * S, out var r)) { find = ""; ImGui.OpenPopup("qzones"); }
        if (RpMap.Where() is { } me && me.Territory != zone && Pill("qhere", "Where I am", new Vector2(r + 8 * S, a.Y + 12 * S), out _)) { zone = me.Territory; zoom = -1; }
        if (ImGui.BeginPopup("qzones"))
        {
            ImGui.SetNextItemWidth(260 * S);
            ImGui.InputTextWithHint("##qzf", "Type to find", ref find, 40);
            if (ImGui.BeginChild("##qzl", new Vector2(260 * S, 300 * S)))
                foreach (var z in Zones().Where(z => z.Name.Contains(find, StringComparison.CurrentCultureIgnoreCase)))
                    if (ImGui.Selectable($"{z.Name}##{z.Id}", z.Id == zone)) { zone = z.Id; zoom = -1; ImGui.CloseCurrentPopup(); }
            ImGui.EndChild();
            ImGui.EndPopup();
        }

        var rec = walk != null && walkFor == s;
        var label = rec ? "Stop recording" : "Record my route";
        float w;
        using (Use(Small)) w = Measure(label).X + 22 * S;
        if (Pill("qrec", label, new Vector2(b.X - w - 12 * S, a.Y + 12 * S), out _, rec)) { if (rec) Stop(); else Start(s); }

        var x = a.X + 12 * S;
        var y = b.Y - 40 * S;
        void One(string label2, Tool t) { if (Pill("qt" + t, label2, new Vector2(x, y), out var e, tool == t)) { Hand = null; tool = tool == t ? Tool.None : t; } x = e + 8 * S; }
        if (s.Goal?.Kind is "place" or "search" or "battle")
        {
            One(s.Goal.Kind == "battle" ? "Put the battle here" : "Put the place here", Tool.Place);
            if (Pill("qstand", "Where I'm standing", new Vector2(x, y), out var e1) && RpMap.Where() is { } h)
            {
                (s.Goal.Territory, s.Goal.X, s.Goal.Y, s.Goal.Z, s.Goal.Ward, s.Goal.Zone) = (h.Territory, Round(h.Pos.X), Round(h.Pos.Y), Round(h.Pos.Z), h.Ward, h.Zone);
                (zone, zoom) = (h.Territory, -1);
            }
            x = e1 + 8 * S;
            if (s.Goal is { Kind: "battle", Territory: > 0 } && Pill("qany", "Anywhere", new Vector2(x, y), out e1)) (s.Goal.Territory, s.Goal.Zone) = (0, "");
            if (s.Goal.Kind == "battle" && s.Goal.Territory > 0) x = e1 + 8 * S;
        }
        // the ones for the trail go on a line of their own when there isn't room
        if (x > a.X + 12 * S) { x = a.X + 12 * S; y -= 34 * S; }
        One("+ Trail", Tool.Point);
        One("+ Ambush", Tool.Ambush);
        One("+ Message", Tool.Message);
        if (s.Trail.Count > 0 && walk == null)
        {
            if (Pill("qundo", "Undo", new Vector2(x, y), out var e2)) TakeOut(s.Trail, s.Trail.Count - 1);
            if (Pill("qclear", "Clear trail", new Vector2(e2 + 8 * S, y), out _)) Confirm.Ask("Clear the trail?", "Spots and the place stay.", "Clear", () => s.Trail.Clear());
        }
        var says = Circle != null ? "Click the middle of the circle. Right-click to leave it." : Hand is QuestThing th ? (Saves.Is(th) ? "Click where the save point goes." : "Click where it goes.") + " Right-click to leave it." : Hand is { } hd ? $"Click where {hd.Name} stands. Right-click to leave it." : tool switch { Tool.Point => "Click along the way. Drag a point to move it, right-click to take it out.", Tool.Place => "Click where it is.", Tool.Ambush => "Click where they jump out.", Tool.Message => "Click where they see it.", _ => rec ? "Walk the way you want them to go." : "" };
        if (says != "") using (Use(Small)) { var sz = Measure(says); var p = new Vector2(a.X + 12 * S, y - 28 * S); DL.AddRectFilled(p - new Vector2(6, 3) * S, p + sz + new Vector2(6, 4) * S, U(0.01f, 0.05f, 0.16f, 0.85f)); Text(p, says, White); }
    }

    private static bool Pill(string id, string s, Vector2 p, out float right, bool on = false) => MainWindow.MapPill(id, s, p, out right, on);

    // ---------- walking it ----------

    private void Start(QuestStep s)
    {
        if (RpMap.Where() is not { } h) return;
        (walk, walkFor) = (new List<TrailPoint>(s.Trail), s);
        (zone, zoom) = (h.Territory, -1);
        tool = Tool.None;
        Put(walk, h.Territory, h.Pos.X, h.Pos.Z);
        Sfx.Request(Sfx.Kind.Confirm);
        Plugin.Chat.Print("[Commsphere] Recording your route. You can close this window while you walk it, then come back and press Stop recording.");
    }

    public static void Stop()
    {
        if (walk == null || walkFor == null) return;
        var t = Trails.Tidy(walk);
        // too long for one step's trail: a little straighter until it fits
        for (var k = 2.5f; t.Count > 200 && k < 40; k *= 1.5f) t = Trails.Tidy(walk, k);
        for (var i = 0; i < t.Count; i++) t[i].Zone = i == 0 || t[i - 1].T != t[i].T ? RpMap.ZoneName(t[i].T) : "";
        walkFor.Trail = t;
        // where you end up is the place, if it hasn't got one yet
        if (walkFor.Goal is { Territory: 0, Kind: "place" or "search" or "battle" } g && RpMap.Where() is { } h) (g.Territory, g.X, g.Y, g.Z, g.Ward, g.Zone) = (h.Territory, Round(h.Pos.X), Round(h.Pos.Y), Round(h.Pos.Z), h.Ward, h.Zone);
        (walk, walkFor) = (null, null);
        Sfx.Request(Sfx.Kind.Confirm);
    }

    /// <summary>Ten times a second while it's on: another point each time you've gone a little further.</summary>
    public static void Tick()
    {
        if (walk == null || RpMap.Where() is not { } h || Plugin.Cond[Dalamud.Game.ClientState.Conditions.ConditionFlag.BetweenAreas]) return;
        var l = walk[^1];
        if (l.T == h.Territory && Vector2.Distance(new(l.X, l.Z), new(h.Pos.X, h.Pos.Z)) < 2) return;
        Put(walk, h.Territory, h.Pos.X, h.Pos.Z);
        if (walk.Count > 6000) Stop();
    }
}
