using System.Numerics;
using Dalamud.Bindings.ImGui;
using static Commsphere.UI.Blitz;

namespace Commsphere.UI;

/// <summary>A save point's light, and what it asks. Drawn from where things are in the world, so it sits on the ground and turns with the camera.</summary>
public static class SaveSphere
{
    private const float High = 0.82f, Round = 0.36f;        // how high its middle is, and how big

    private static uint Col(float r, float g, float b, float a) => ImGui.GetColorU32(new Vector4(r, g, b, Math.Clamp(a, 0, 1)));

    /// <param name="ball">The sphere itself is drawn. Otherwise there's a model there and it only wants the light.</param>
    /// <param name="age">Since it was touched, or a lot if it hasn't been.</param>
    public static void Draw(ImDrawListPtr dl, Vector3 at, float size, bool ball, double time, double age, float seen, Func<Vector3, Vector2?> to)
    {
        if (seen <= 0.01f) return;
        var t = (float)time;
        // touched, it folds away into the floor, and comes back when the light's gone
        var gone = age < Saves.Rises + 0.2 ? (float)Math.Clamp(age / 0.3, 0, 1) : (float)Math.Clamp(1 - (age - Saves.Rises - 0.2) / 0.4, 0, 1);
        // a real model's left as it is until it's touched
        if (ball) { Floor(dl, at, size, t, seen * (1 - gone * 0.4f), to); Ball(dl, at, size, t, seen, gone, to); }
        if (age < Saves.Rises) Light(dl, at, size, (float)(age / Saves.Rises), t, seen, to);
    }

    private static void Floor(ImDrawListPtr dl, Vector3 at, float size, float t, float seen, Func<Vector3, Vector2?> to)
    {
        void Ring(float r, float wide, float a, float from, float span)
        {
            const int n = 40;
            Vector2? last = null;
            for (var i = 0; i <= n; i++)
            {
                var q = from + span * i / n;
                var p = to(at + new Vector3(MathF.Cos(q) * r, 0.03f, MathF.Sin(q) * r) * size);
                if (last is { } l && p is { } w) dl.AddLine(l, w, Col(0.55f, 0.88f, 1f, a * seen), wide * S);
                last = p;
            }
        }
        var beat = 0.8f + 0.2f * MathF.Sin(t * 2.2f);
        Ring(0.52f, 6, 0.10f * beat, 0, MathF.Tau);
        Ring(0.52f, 1.6f, 0.55f * beat, 0, MathF.Tau);
        // three short sweeps going round one way and three the other
        for (var i = 0; i < 3; i++) { Ring(0.62f, 2.4f, 0.6f * beat, t * 0.7f + i * MathF.Tau / 3, 1.1f); Ring(0.42f, 1.8f, 0.45f * beat, -t * 0.9f + i * MathF.Tau / 3, 0.8f); }
    }

    private static void Ball(ImDrawListPtr dl, Vector3 at, float size, float t, float seen, float gone, Func<Vector3, Vector2?> to)
    {
        var mid = at + new Vector3(0, High * (1 - gone * 0.9f) + 0.04f * MathF.Sin(t * 1.3f) * (1 - gone), 0) * size;
        if (to(mid) is not { } c || to(mid + new Vector3(0, Round * size, 0)) is not { } top) return;
        var r = Vector2.Distance(c, top) * (1 - gone);
        var a = seen * (1 - gone);
        if (r < 1.5f || a < 0.02f) return;
        // its glow, a lot of thin layers so there's no edge to it
        for (var i = 12; i > 0; i--) dl.AddCircleFilled(c, r * (1 + i * 0.085f), Col(0.30f, 0.70f, 1f, 0.028f * a), 40);
        // deep at the rim, white towards the light in the middle of it
        dl.AddCircleFilled(c, r, Col(0.10f, 0.42f, 0.78f, 0.62f * a), 48);
        for (var i = 1; i <= 14; i++)
        {
            var k = i / 14f;
            dl.AddCircleFilled(c + new Vector2(-0.10f, -0.13f) * r * k, r * (1 - k * 0.93f), Col(0.25f + k * 0.7f, 0.66f + k * 0.34f, 0.93f + k * 0.07f, 0.13f * a), 40);
        }
        // currents turning over inside it: loops round the ball, each tipped its own way, bright on this side and faint on the far one
        for (var j = 0; j < 7; j++)
        {
            var (tip, turn, lat) = (0.5f + j * 0.83f, t * (0.55f + 0.13f * j) * (j % 2 == 0 ? 1 : -1) + j * 2.1f, MathF.Sin(j * 1.7f) * 0.55f);
            var (rr, y) = (MathF.Sqrt(1 - lat * lat), lat);
            Vector2? last = null;
            const int n = 26;
            for (var i = 0; i <= n; i++)
            {
                var q = turn + i / (float)n * 3.6f;
                var v = new Vector3(MathF.Cos(q) * rr, y + 0.07f * MathF.Sin(q * 3 + j), MathF.Sin(q) * rr);
                v = Vector3.Transform(v, Quaternion.CreateFromYawPitchRoll(tip * 1.9f, tip, 0));
                var p = c + new Vector2(v.X, -v.Y) * r * 0.93f;
                var fade = MathF.Sin(MathF.PI * i / n) * (0.35f + 0.65f * Math.Clamp(v.Z * 0.5f + 0.5f, 0, 1));
                if (last is { } l) { dl.AddLine(l, p, Col(0.80f, 0.97f, 1f, 0.16f * fade * a), r * 0.17f); dl.AddLine(l, p, Col(0.95f, 1f, 1f, 0.55f * fade * a), Math.Max(1, r * 0.045f)); }
                last = p;
            }
        }
        for (var i = 0; i < 6; i++) dl.AddCircle(c, r * (1 - i * 0.022f), Col(0.75f, 0.95f, 1f, (0.42f - i * 0.065f) * a), 48, Math.Max(1, r * 0.03f));
        dl.AddCircleFilled(c + new Vector2(-0.34f, -0.40f) * r, r * 0.13f, Col(1, 1, 1, 0.55f * a), 20);
    }

    // The light: thin sheets of it standing on the floor, drawing in to a line as they fade
    private static void Light(ImDrawListPtr dl, Vector3 at, float size, float k, float t, float seen, Func<Vector3, Vector2?> to)
    {
        var up = MathF.Min(1, k / 0.16f);
        var a = seen * up * (1 - MathF.Pow(Math.Clamp((k - 0.2f) / 0.8f, 0, 1), 1.4f));
        var wide = 0.5f * (1 - 0.72f * MathF.Pow(k, 0.8f)) * size;
        var tall = (0.6f + 2.9f * (1 - MathF.Pow(1 - up, 3))) * size;
        for (var i = 0; i < 18; i++)
        {
            var q = i * 2.39996f;
            var r = wide * MathF.Sqrt((i + 0.5f) / 18f);
            var foot = at + new Vector3(MathF.Cos(q) * r, 0, MathF.Sin(q) * r);
            if (to(foot) is not { } b || to(foot + new Vector3(0, tall * (0.72f + 0.28f * MathF.Sin(i * 5.1f)), 0)) is not { } h || to(foot + new Vector3(0, 1, 0)) is not { } one) continue;
            var w = Math.Max(1, Vector2.Distance(b, one) * (0.016f + 0.022f * MathF.Abs(MathF.Sin(i * 3.3f))));
            var glow = a * (0.45f + 0.4f * MathF.Sin(t * 7 + i * 1.9f));
            var m = Vector2.Lerp(b, h, 0.35f);
            dl.AddCircleFilled(b, w * 1.5f, Col(0.72f, 0.94f, 1f, 0.10f * glow), 14); Sheet(dl, b, m, w * 2.6f, 0.04f * glow, 0.17f * glow); Sheet(dl, m, h, w * 2.6f, 0.17f * glow, 0);
            Sheet(dl, b, m, w, 0.12f * glow, 0.50f * glow); Sheet(dl, m, h, w, 0.50f * glow, 0);
        }
        // a flash where it stood, and motes going up with it
        if (to(at + new Vector3(0, 0.1f, 0)) is { } f && to(at + new Vector3(0, 0.6f, 0)) is { } f2)
        {
            var fr = Vector2.Distance(f, f2) * (0.8f + k * 1.4f);
            var fa = seen * MathF.Max(0, 1 - k * 3.2f);
            for (var i = 8; i > 0 && fa > 0; i--) dl.AddCircleFilled(f, fr * i / 8f, Col(0.72f, 0.94f, 1f, 0.09f * fa), 36);
        }
        for (var i = 0; i < 16; i++)
        {
            var life = k * 1.7f - i * 0.045f;
            if (life is <= 0 or >= 1) continue;
            var q = i * 2.4f + life * 2.2f;
            if (to(at + new Vector3(MathF.Cos(q) * wide * 1.15f, life * tall * 0.75f, MathF.Sin(q) * wide * 1.15f)) is { } p) { var ma = seen * MathF.Sin(MathF.PI * life); dl.AddCircleFilled(p, 4.5f * S, Col(0.5f, 0.85f, 1f, 0.22f * ma), 12); dl.AddCircleFilled(p, 1.7f * S, Col(0.95f, 1f, 1f, 0.9f * ma), 10); }
        }
    }

    // straight up, near enough, so the soft ends can be the kind of box that fades from one end to the other
    private static void Sheet(ImDrawListPtr dl, Vector2 foot, Vector2 head, float w, float af, float ah)
    {
        if (foot.Y - head.Y < 1) return;
        var x = (foot.X + head.X) / 2;
        var (h, f) = (Col(0.74f, 0.90f, 1f, ah), Col(0.80f, 0.95f, 1f, af));
        dl.AddRectFilledMultiColor(new Vector2(x - w / 2, head.Y), new Vector2(x + w / 2, foot.Y), h, h, f, f);
    }

    // ---------- what it asks ----------

    private static int pick;
    public static void Ask()
    {
        if (!Saves.Asking || Following.Now is not { Quest: { } q } p) { pick = 0; return; }
        S = Dalamud.Interface.Utility.ImGuiHelpers.GlobalScale * Plugin.Config.UiScale;
        var vp = ImGui.GetMainViewport();
        var size = new Vector2(330, 178) * S;
        var pos = vp.Pos + new Vector2(vp.Size.X / 2 - size.X / 2, vp.Size.Y * 0.56f);
        ImGui.SetNextWindowPos(pos);
        ImGui.SetNextWindowSize(size);
        ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, Vector2.Zero);
        if (ImGui.Begin("##savepoint", ImGuiWindowFlags.NoDecoration | ImGuiWindowFlags.NoBackground | ImGuiWindowFlags.NoSavedSettings | ImGuiWindowFlags.NoMove | ImGuiWindowFlags.NoNav | ImGuiWindowFlags.NoFocusOnAppearing)) Box(ImGui.GetWindowDrawList(), pos, size, p, q);
        ImGui.End();
        ImGui.PopStyleVar();
    }

    public static void Box(ImDrawListPtr dl, Vector2 pos, Vector2 size, QuestProgress p, WsItem q)
    {
        Panel(pos, pos + size);
        var x = pos.X + 22 * S;
        using (Use(Menu)) Text(new Vector2(x, pos.Y + 14 * S), "Save point", Gold);
        using (Use(Small))
        {
            Text(new Vector2(x, pos.Y + 42 * S), Fit($"{Workshop.Fill(q.Name)}, stage {p.Step + 1} of {q.Data.Steps.Count}", size.X - 44 * S), White);
            Text(new Vector2(x, pos.Y + 62 * S), p.Saved is { } was ? $"Your last save was at stage {was.Step + 1}." : "You haven't saved in this quest yet.", Soft);
        }
        string[] says = ["Save", "Cancel"];
        for (var i = 0; i < 2; i++)
        {
            var (a, b) = (new Vector2(x, pos.Y + (90 + i * 36) * S), new Vector2(pos.X + size.X - 22 * S, pos.Y + (122 + i * 36) * S));
            ImGui.SetCursorScreenPos(a);
            var hit = ImGui.InvisibleButton($"##save{i}", b - a);
            if (ImGui.IsItemHovered() && pick != i) { pick = i; Sfx.Request(Sfx.Kind.Move); }
            if (pick == i) PickedRow(a, b); else RowLine(a.X, b.X, b.Y);
            using (Use(Menu)) Text(new Vector2(a.X + 14 * S, a.Y + 5 * S), says[i], pick == i ? White : LightAqua);
            if (!hit) continue;
            if (i == 0) Saves.Save(); else { Sfx.Request(Sfx.Kind.Back); Saves.Close(); }
        }
    }
}
