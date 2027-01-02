using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility;
using static Commsphere.UI.Blitz;

namespace Commsphere.UI;

/// <summary>What the quest you're following puts on the screen: words along the bottom, a title as a step begins, the time left.</summary>
public static class QuestOverlay
{
    public static void Draw()
    {
        if (!Plugin.Cs.IsLoggedIn) return;
        Names();
        if (!CombatStage.Busy) Points(ImGui.GetBackgroundDrawList());
        var step = Following.Step;
        if (Subtitles.Now == null && Subtitles.Card == "" && step == null) return;
        S = ImGuiHelpers.GlobalScale * Plugin.Config.UiScale;
        var vp = ImGui.GetMainViewport();
        var dl = ImGui.GetBackgroundDrawList();
        var mid = vp.Pos.X + vp.Size.X / 2;

        if (Subtitles.Now is { } l)
        {
            var a = (float)Math.Clamp(Math.Min(Subtitles.Age / 0.25, (l.For - Subtitles.Age) / 0.35), 0, 1);
            // out of the way of the battle's own menus
            var y = vp.Pos.Y + vp.Size.Y * (CombatStage.Busy ? 0.15f : 0.78f);
            if (l.Who != "") { Words(dl, Blitz.Num, l.Who, mid, y, Gold with { W = a }); y += 32 * S; }
            foreach (var row in Rows(l.Text, vp.Size.X * 0.52f)) { Words(dl, Blitz.Title, row, mid, y, White with { W = a }); y += 39 * S; }
        }

        if (Subtitles.Card != "")
        {
            var t = Subtitles.CardAge;
            var a = (float)Math.Clamp(Math.Min(t / 0.6, (4.5 - t) / 0.9), 0, 1);
            var y = vp.Pos.Y + vp.Size.Y * 0.24f;
            float w;
            using (Use(Blitz.Title)) w = Math.Max(Measure(Subtitles.Card).X, 240 * S) / 2 + 50 * S;
            w *= (float)Math.Clamp(t / 0.5, 0, 1);
            Words(dl, Blitz.Title, Subtitles.Card, mid, y, White with { W = a });
            var line = y + 42 * S;
            uint C(float k) => ImGui.GetColorU32(Gold with { W = k * a });
            dl.AddRectFilledMultiColor(new Vector2(mid - w, line), new Vector2(mid, line + 2 * S), C(0), C(1), C(1), C(0));
            dl.AddRectFilledMultiColor(new Vector2(mid, line), new Vector2(mid + w, line + 2 * S), C(1), C(0), C(0), C(1));
            if (Subtitles.CardUnder != "") Words(dl, Menu, Subtitles.CardUnder, mid, line + 10 * S, LightAqua with { W = a });
        }

        if (step == null || CombatStage.Busy) return;
        var top = vp.Pos.Y + vp.Size.Y * 0.12f;
        if (Following.Left is { } left)
            Words(dl, Blitz.Title, $"{(int)left}:{(int)(left * 60 % 60):00}", mid, top, left <= 1 ? Orange : White);
        Look();
        Talkers();
        if (Things.Done > 0)
        {
            var (a, b) = (new Vector2(mid - 110 * S, vp.Pos.Y + vp.Size.Y * 0.70f), new Vector2(mid + 110 * S, vp.Pos.Y + vp.Size.Y * 0.70f + 10 * S));
            Words(dl, Menu, Things.Doing_ is { Verb.Length: > 0 } d ? d.Verb : "Examining", mid, a.Y - 30 * S, White);
            dl.AddRectFilled(a - new Vector2(2 * S), b + new Vector2(2 * S), ImGui.GetColorU32(new Vector4(0.01f, 0.05f, 0.14f, 0.85f)));
            dl.AddRectFilled(a, new Vector2(a.X + (b.X - a.X) * (float)Things.Done, b.Y), ImGui.GetColorU32(Aqua));
        }
        if (Cast.Resting && step.Goal?.Kind == "battle" && Subtitles.Now == null) Words(dl, Menu, "Walk on when you're ready for the next battle.", mid, vp.Pos.Y + vp.Size.Y * 0.72f, White);
        if (Things.Says != "") Words(dl, Menu, Things.Says, mid, vp.Pos.Y + vp.Size.Y * 0.68f, Orange);
        if (Encounters.Why != "" && Cast.Why == "") Words(dl, Menu, Encounters.Why, mid, vp.Pos.Y + vp.Size.Y * 0.72f, Orange);
        if (Cast.Why != "") Words(dl, Menu, Cast.Why, mid, vp.Pos.Y + vp.Size.Y * 0.72f, Orange);
    }

    private static readonly Dictionary<QuestThing, (float Seen, DateTime Next, bool Clear)> sight = [];
    /// <summary>The save points: their light, and the sphere itself for anybody without a model of one. Not through walls.</summary>
    public static void Points(ImDrawListPtr dl)
    {
        if (Plugin.Ot.LocalPlayer is not { } me) return;
        S = ImGuiHelpers.GlobalScale * Plugin.Config.UiScale;
        foreach (var t in Things.Saving)
        {
            var at = Things.Spot(t, me.Position.Y);
            var (seen, next, clear) = sight.GetValueOrDefault(t);
            if (DateTime.UtcNow > next) (clear, next) = (CombatStage.InSight(at + new Vector3(0, 0.8f * t.Size, 0)), DateTime.UtcNow.AddSeconds(0.12));
            var far = Vector3.Distance(at, me.Position);
            seen += Math.Clamp((clear ? Math.Clamp((60 - far) / 15, 0, 1) : 0) - seen, -0.12f, 0.12f);
            sight[t] = (seen, next, clear);
            SaveSphere.Draw(dl, at, t.Size, Things.Drawn(t), ImGui.GetTime(), Saves.Lit == t ? Saves.Age : 99, seen, v => Plugin.Gui.WorldToScreen(v, out var p) ? p : null);
        }
        if (sight.Count > 60) sight.Clear();
    }

    /// <summary>What there is to look at. Within reach its name's over it, and a click on it, left or right, is a click on the thing itself.</summary>
    private static void Look()
    {
        var n = 0;
        foreach (var (t, at, far) in Things.Near())
        {
            if (Saves.Is(t)) { Whole(t, at, far); continue; }
            if (!Plugin.Gui.WorldToScreen(at + new Vector3(0, 0.45f, 0), out var p)) continue;
            var r = Math.Clamp(190f / Math.Max(3, far), 18, 46) * S;
            var hov = false;
            if (far < 12)
            {
                ImGui.SetNextWindowPos(p - new Vector2(r));
                ImGui.SetNextWindowSize(new Vector2(r * 2));
                ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, Vector2.Zero);
                ImGui.PushStyleVar(ImGuiStyleVar.WindowMinSize, Vector2.One);
                if (ImGui.Begin($"##questthing{n++}", ImGuiWindowFlags.NoDecoration | ImGuiWindowFlags.NoBackground | ImGuiWindowFlags.NoSavedSettings | ImGuiWindowFlags.NoMove | ImGuiWindowFlags.NoNav | ImGuiWindowFlags.NoFocusOnAppearing | ImGuiWindowFlags.NoBringToFrontOnFocus))
                {
                    var hit = ImGui.InvisibleButton("##it", new Vector2(r * 2), ImGuiButtonFlags.MouseButtonLeft | ImGuiButtonFlags.MouseButtonRight);
                    hov = ImGui.IsItemHovered();
                    if (hov) ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
                    if (hit) Things.Click(t);
                }
                ImGui.End();
                ImGui.PopStyleVar(2);
            }
            var dl = ImGui.GetBackgroundDrawList();
            if (Things.Bare(t)) Glint(dl, p, r * 0.5f);
            if (far > 12 && !hov) continue;
            var name = t.Name.Trim() != "" ? Workshop.Fill(t.Name) : t.Verb.Trim() != "" ? t.Verb : "Examine";
            Words(dl, Menu, name, p.X, p.Y - r - 24 * S, (hov ? Gold : LightAqua) with { W = Math.Clamp((13 - far) / 3, hov ? 1 : 0, 1) });
            if (hov && t.Name.Trim() != "") Words(dl, Small, t.Verb.Trim() != "" ? t.Verb : "Examine", p.X, p.Y + r * 0.7f, White);
        }
    }

    /// <summary>Whoever's got something to say. They're clicked anywhere on them.</summary>
    private static void Talkers()
    {
        if (Plugin.Ot.LocalPlayer is not { } me || Following.Now == null || MainWindow.Editing != null && Following.Test == null || Stand.Hand != null || CombatStage.Busy || Cast.Engaged || Plugin.Talk.IsOpen) return;
        foreach (var v in Stand.Here)
        {
            var far = Vector3.Distance(v.At, me.Position);
            if (far > 9 || v.Seen < 0.5f || !Following.Talks(v.Who)) continue;
            var tall = Puppets.Top(v);
            if (!Plugin.Gui.WorldToScreen(v.At, out var feet) || !Plugin.Gui.WorldToScreen(v.At + new Vector3(0, tall, 0), out var head) || feet.Y - head.Y < 8) continue;
            var half = Math.Max(16 * S, (feet.Y - head.Y) * 0.22f);
            var (a, size) = (new Vector2((feet.X + head.X) / 2 - half, head.Y), new Vector2(half * 2, feet.Y - head.Y));
            ImGui.SetNextWindowPos(a);
            ImGui.SetNextWindowSize(size);
            ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, Vector2.Zero);
            ImGui.PushStyleVar(ImGuiStyleVar.WindowMinSize, Vector2.One);
            var hov = false;
            if (ImGui.Begin($"##talker{v.Slot}", ImGuiWindowFlags.NoDecoration | ImGuiWindowFlags.NoBackground | ImGuiWindowFlags.NoSavedSettings | ImGuiWindowFlags.NoMove | ImGuiWindowFlags.NoNav | ImGuiWindowFlags.NoFocusOnAppearing | ImGuiWindowFlags.NoBringToFrontOnFocus))
            {
                var hit = ImGui.InvisibleButton("##it", size, ImGuiButtonFlags.MouseButtonLeft | ImGuiButtonFlags.MouseButtonRight);
                hov = ImGui.IsItemHovered();
                if (hov) ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
                if (hit) Following.Chat(v.Who);
            }
            ImGui.End();
            ImGui.PopStyleVar(2);
            // under their name, which is over their head already
            Words(ImGui.GetBackgroundDrawList(), Small, "Talk", head.X, head.Y - 2 * S, hov ? Gold : White);
        }
    }

    /// <summary>A save point's clicked anywhere on it: the place to click is as big as it is on screen.</summary>
    private static void Whole(QuestThing t, Vector3 at, float far)
    {
        var (a, b) = (new Vector2(float.MaxValue), new Vector2(float.MinValue));
        foreach (var c in Things.Corners(t, at.Y)) { if (!Plugin.Gui.WorldToScreen(c, out var s, out _)) return; (a, b) = (Vector2.Min(a, s), Vector2.Max(b, s)); }
        var vp = ImGui.GetMainViewport();
        var (x, y) = (Vector2.Max(a, vp.Pos), Vector2.Min(b, vp.Pos + vp.Size));
        var hov = false;
        if (far < 16 && !SaveMenu.Open && y.X - x.X > 4 && y.Y - x.Y > 4)
        {
            ImGui.SetNextWindowPos(x);
            ImGui.SetNextWindowSize(y - x);
            ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, Vector2.Zero);
            ImGui.PushStyleVar(ImGuiStyleVar.WindowMinSize, Vector2.One);
            if (ImGui.Begin($"##savespot{System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(t)}", ImGuiWindowFlags.NoDecoration | ImGuiWindowFlags.NoBackground | ImGuiWindowFlags.NoSavedSettings | ImGuiWindowFlags.NoMove | ImGuiWindowFlags.NoNav | ImGuiWindowFlags.NoFocusOnAppearing | ImGuiWindowFlags.NoBringToFrontOnFocus))
            {
                var hit = ImGui.InvisibleButton("##it", y - x, ImGuiButtonFlags.MouseButtonLeft | ImGuiButtonFlags.MouseButtonRight);
                hov = ImGui.IsItemHovered();
                if (hov) ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
                if (hit) Things.Click(t);
            }
            ImGui.End();
            ImGui.PopStyleVar(2);
        }
        if (t.Name.Trim() != "" && far < 13) Words(ImGui.GetBackgroundDrawList(), Menu, Workshop.Fill(t.Name), (a.X + b.X) / 2, a.Y - 28 * S, (hov ? Gold : LightAqua) with { W = Math.Clamp((13 - far) / 3, hov ? 1 : 0, 1) });
    }

    /// <summary>A twinkle, where the game has nothing of its own to show.</summary>
    private static void Glint(ImDrawListPtr dl, Vector2 p, float r)
    {
        var t = (float)(ImGui.GetTime() % 1.8 / 1.8);
        for (var i = 0; i < 3; i++)
        {
            var k = (t + i / 3f) % 1;
            var c = p + new Vector2(MathF.Sin(i * 2.4f + 1) * r * 0.7f, MathF.Cos(i * 1.9f) * r * 0.5f);
            var (a, b) = (MathF.Sin(k * MathF.PI), r * 0.75f * MathF.Sin(k * MathF.PI));
            var col = ImGui.GetColorU32(new Vector4(1f, 0.95f, 0.72f, a));
            dl.AddCircleFilled(c, b * 0.55f, ImGui.GetColorU32(new Vector4(1f, 0.8f, 0.35f, 0.28f * a)), 16);
            dl.AddQuadFilled(c + new Vector2(0, -b), c + new Vector2(b * 0.16f, 0), c + new Vector2(0, b), c + new Vector2(-b * 0.16f, 0), col);
            dl.AddQuadFilled(c + new Vector2(-b, 0), c + new Vector2(0, -b * 0.16f), c + new Vector2(b, 0), c + new Vector2(0, b * 0.16f), col);
        }
    }

    /// <summary>Whoever a quest's put in the world has their name over them, and whoever's being put there says how.</summary>
    private static void Names()
    {
        if (CombatStage.Busy || Stand.Here.Count + Cast.Here.Count == 0 && Stand.Hand == null) return;
        S = ImGuiHelpers.GlobalScale * Plugin.Config.UiScale;
        var dl = ImGui.GetBackgroundDrawList();
        var me = Plugin.Ot.LocalPlayer?.Position ?? default;
        foreach (var v in Stand.Here.Concat(Cast.Here))
        {
            var far = Vector3.Distance(v.At, me);
            if (v.Seen < 0.5f || far > 45 || !Plugin.Gui.WorldToScreen(v.At + new Vector3(0, Puppets.Top(v) + 0.22f, 0), out var p)) continue;
            Words(dl, Menu, v.Who.Name, p.X, p.Y - 26 * S, (v.Who == Stand.Hand ? Gold : v.Who.Person ? LightAqua : new Vector4(1f, 0.75f, 0.7f, 1)) with { W = Math.Clamp((45 - far) / 12, 0, 1) });
        }
        if (Stand.Hand is not { } h) return;
        var vp = ImGui.GetMainViewport();
        if (Stand.Set) { Beside(h, vp.Pos, vp.Size); return; }
        Words(dl, Blitz.Title, h is QuestThing ? $"Click where {(h.Name == "" ? "it" : h.Name)} goes" : $"Click where {h.Name} stands", vp.Pos.X + vp.Size.X / 2, vp.Pos.Y + vp.Size.Y * 0.12f, White);
        Words(dl, Menu, "Right-click to cancel", vp.Pos.X + vp.Size.X / 2, vp.Pos.Y + vp.Size.Y * 0.12f + 42 * S, Soft);
    }

    /// <summary>Buttons beside whoever's just been put down. Turning and raising go on for as long as they're held.</summary>
    private static void Beside(QuestFoe h, Vector2 vp, Vector2 size)
    {
        var box = new Vector2(286, 208) * S;
        var at = vp + new Vector2((size.X - box.X) / 2, size.Y * 0.6f);
        if (Stand.Here.FirstOrDefault(v => v.Who == h) is { } v && Plugin.Gui.WorldToScreen(v.At + new Vector3(0, 1.1f - h.Lift, 0), out var p)) at = p + new Vector2(90 * S, -box.Y / 2);
        at = Vector2.Clamp(at, vp + new Vector2(10 * S), vp + size - box - new Vector2(10 * S));
        ImGui.SetNextWindowPos(at);
        ImGui.SetNextWindowSize(box);
        ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, Vector2.Zero);
        if (ImGui.Begin("##queststand", ImGuiWindowFlags.NoDecoration | ImGuiWindowFlags.NoBackground | ImGuiWindowFlags.NoSavedSettings | ImGuiWindowFlags.NoMove | ImGuiWindowFlags.NoNav | ImGuiWindowFlags.NoFocusOnAppearing))
        {
            DL.AddRectFilledMultiColor(at, at + box, U(0.03f, 0.12f, 0.32f, 0.94f), U(0.03f, 0.12f, 0.32f, 0.94f), U(0.01f, 0.04f, 0.14f, 0.96f), U(0.01f, 0.04f, 0.14f, 0.96f));
            DL.AddRect(at, at + box, U(0.6f, 0.92f, 1f, 0.95f), 0, ImDrawFlags.None, 1.6f * S);
            using (Use(Menu)) Text(at + new Vector2(14, 9) * S, Fit(h.Name, box.X - 28 * S), Gold);
            var dt = Math.Min(0.1f, ImGui.GetIO().DeltaTime);
            Row("Facing", $"{(int)MathF.Round((h.Yaw * 180 / MathF.PI % 360 + 360) % 360)}\u00B0", 40, true, k => Stand.Turn(k * dt * 1.8f), "Face me", Stand.FaceMe);
            Row("Height", $"{h.Lift:+0.0;-0.0;0}", 98, false, k => Stand.Raise(k * dt * 1.2f), "Ground", Stand.Ground);
            if (Press("smove", "Move", new Vector2(14, 164), 78)) Stand.Again();
            if (Press("scancel", "Cancel", new Vector2(100, 164), 78)) Stand.Done(false);
            if (Press("sdone", "Done", new Vector2(186, 164), 86, true)) Stand.Done(true);
        }
        ImGui.End();
        ImGui.PopStyleVar();

        void Row(string name, string now, float y, bool across, Action<float> go, string reset, Action zero)
        {
            using (Use(Small)) { Text(at + new Vector2(14, y) * S, name, Teal); TextRight(at + new Vector2(178, y) * S, now, White); }
            for (var i = 0; i < 2; i++)
            {
                var a = at + new Vector2(14 + i * 86, y + 19) * S;
                var s1 = new Vector2(78, 30) * S;
                ImGui.SetCursorScreenPos(a);
                ImGui.InvisibleButton($"##{name}{i}", s1);
                var (hov, held) = (ImGui.IsItemHovered(), ImGui.IsItemActive());
                VioletBox(a, a + s1);
                if (hov || held) DL.AddRect(a, a + s1, U(Gold), 0, ImDrawFlags.None, 1.5f * S);
                var c = a + s1 / 2;
                var w = i == 0 ? -1 : 1;                 // left and lower first, then right and higher
                var col = U(held ? White : Gold);
                if (across) DL.AddTriangleFilled(c + new Vector2(7 * w, 0) * S, c + new Vector2(-5 * w, -8) * S, c + new Vector2(-5 * w, 8) * S, col);
                else DL.AddTriangleFilled(c + new Vector2(0, -7 * w) * S, c + new Vector2(-8, 5 * w) * S, c + new Vector2(8, 5 * w) * S, col);
                if (held) go(w);
            }
            if (Press(name + "z", reset, new Vector2(186, y + 19), 86)) zero();
        }

        bool Press(string id, string label, Vector2 o, float w, bool main = false)
        {
            var (a, s1) = (at + o * S, new Vector2(w, 30) * S);
            var (click, hov) = Hit("##" + id, a, s1);
            VioletBox(a, a + s1);
            if (hov || main) DL.AddRect(a, a + s1, U(Gold), 0, ImDrawFlags.None, (hov ? 1.8f : 1.1f) * S);
            using (Use(Small)) Text(a + (s1 - Measure(label)) / 2, label, hov ? White : Gold);
            return click;
        }
    }

    private static void Words(ImDrawListPtr dl, Dalamud.Interface.ManagedFontAtlas.IFontHandle? f, string s, float mid, float y, Vector4 col)
    {
        s = Disguise.Of(s);
        using (Use(f))
        {
            var p = new Vector2(mid - ImGui.CalcTextSize(s).X / 2, y);
            var dark = ImGui.GetColorU32(new Vector4(0, 0.02f, 0.08f, 0.8f * col.W));
            for (var i = 0; i < 8; i++) { var (sin, cos) = MathF.SinCos(i * MathF.PI / 4); dl.AddText(p + new Vector2(cos, sin) * 1.6f * S, dark, s); }
            dl.AddText(p, ImGui.GetColorU32(col), s);
        }
    }

    /// <summary>Broken where it fits, and into lines of about the same length rather than one long and one word.</summary>
    public static List<string> Rows(string s, float most)
    {
        using (Use(Blitz.Title))
        {
            var all = ImGui.CalcTextSize(s).X;
            var want = all <= most ? most : Math.Min(most, all / MathF.Ceiling(all / most) * 1.12f);
            var rows = new List<string>();
            var row = "";
            foreach (var w in s.Split(new[] { ' ', '\n' }, StringSplitOptions.RemoveEmptyEntries))
            {
                var longer = row == "" ? w : row + " " + w;
                if (row != "" && ImGui.CalcTextSize(longer).X > want) { rows.Add(row); row = w; } else row = longer;
            }
            if (row != "") rows.Add(row);
            return rows;
        }
    }

    // ---------- on the game's own map ----------

    /// <summary>The trail of the quest you're following, on whichever zone's map is open: gold ahead of you, dim behind.</summary>
    public static void OnMap(ImDrawListPtr dl, Func<float, float, Vector2> to, uint territory, int ward, float scale)
    {
        if (Following.Step is not { } s) return;
        var here = RpMap.Where();
        var done = here is { } h && h.Territory == territory ? Trails.Along(s.Trail, territory, h.Pos.X, h.Pos.Z) : null;
        Line(dl, s.Trail, to, territory, scale, done);
        if (Following.Aim() is { } g && g.T == territory && (s.Goal is not { Ward: > 0 } w || ward == 0 || w.Ward == ward)) Here(dl, to(g.X, g.Z), scale);
    }

    /// <summary>Where your quest is: Commsphere's own mark, with FFX's red pointer over it and a ring going out.</summary>
    private static void Here(ImDrawListPtr dl, Vector2 at, float scale)
    {
        var t = (float)(ImGui.GetTime() % 1.4 / 1.4);
        dl.AddCircle(at, (12 + 14 * t) * scale, ImGui.GetColorU32(new Vector4(1f, 0.55f, 0.85f, 1 - t)), 32, 2f * scale);
        var r = 12f * scale;
        dl.AddImage(Emblem, at - new Vector2(r), at + new Vector2(r));
        var tip = at - new Vector2(0, (14 + 2.5f * MathF.Sin(t * MathF.Tau)) * scale);
        var (l, m) = (tip + new Vector2(-7.5f, -17) * scale, tip + new Vector2(7.5f, -17) * scale);
        dl.AddTriangleFilled(tip + new Vector2(0, 2) * scale, l + new Vector2(-2, -1.5f) * scale, m + new Vector2(2, -1.5f) * scale, ImGui.GetColorU32(new Vector4(0.12f, 0.02f, 0.04f, 0.9f)));
        dl.AddTriangleFilled(tip, l, m, ImGui.GetColorU32(new Vector4(0.92f, 0.30f, 0.24f, 1f)));
    }

    public static void End(ImDrawListPtr dl, Vector2 at, float scale, bool fight)
    {
        var t = (float)(ImGui.GetTime() % 1.6 / 1.6);
        var col = fight ? new Vector4(1f, 0.45f, 0.36f, 1f) : Gold;
        dl.AddCircle(at, (9 + 9 * t) * scale, ImGui.GetColorU32(col with { W = 1 - t }), 28, 2f * scale);
        dl.AddCircleFilled(at, 8.5f * scale, ImGui.GetColorU32(new Vector4(0.02f, 0.05f, 0.16f, 1f)), 24);
        dl.AddCircleFilled(at, 6.5f * scale, ImGui.GetColorU32(col), 24);
    }

    /// <summary>A dotted line with a dark edge, the dots evenly spaced however the points are.</summary>
    public static void Line(ImDrawListPtr dl, List<TrailPoint> p, Func<float, float, Vector2> to, uint territory, float scale, float? done = null)
    {
        float all = 0, at = 0, carry = 0;
        for (var i = 0; i + 1 < p.Count; i++) if (p[i].T == p[i + 1].T) all += Vector2.Distance(new(p[i].X, p[i].Z), new(p[i + 1].X, p[i + 1].Z));
        var dark = ImGui.GetColorU32(new Vector4(0.01f, 0.05f, 0.18f, 0.9f));
        for (var i = 0; i + 1 < p.Count; i++)
            if (p[i].T == territory && p[i + 1].T == territory) { dl.AddLine(to(p[i].X, p[i].Z), to(p[i + 1].X, p[i + 1].Z), dark, 7f * scale); dl.AddCircleFilled(to(p[i + 1].X, p[i + 1].Z), 3.5f * scale, dark, 12); }
        for (var i = 0; i + 1 < p.Count; i++)
        {
            if (p[i].T != p[i + 1].T) continue;
            var real = Vector2.Distance(new(p[i].X, p[i].Z), new(p[i + 1].X, p[i + 1].Z));
            if (p[i].T == territory)
            {
                var (a, b) = (to(p[i].X, p[i].Z), to(p[i + 1].X, p[i + 1].Z));
                var len = Vector2.Distance(a, b);
                var gap = 8f * scale;
                var d = carry;
                for (; d < len && len > 0.01f; d += gap)
                {
                    var k = d / len;
                    var past = done is { } f && all > 0 && (at + real * k) / all < f;
                    dl.AddCircleFilled(Vector2.Lerp(a, b, k), 2.2f * scale, ImGui.GetColorU32(past ? new Vector4(0.45f, 0.55f, 0.75f, 0.9f) : new Vector4(1f, 0.84f, 0.42f, 1f)), 10);
                }
                carry = d - len;
            }
            at += real;
        }
    }
}
