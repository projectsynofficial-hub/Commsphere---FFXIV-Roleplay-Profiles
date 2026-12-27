using System.Numerics;
using Dalamud.Bindings.ImGui;
using static Commsphere.UI.Blitz;

namespace Commsphere.UI;

/// <summary>
/// Ability Synthesis, in the Workshop and from your own Abilities page: your class's actions with your name, category, movement,
/// effects and number of strikes on them. What each one does, costs and hits for comes from the action and can't be changed here.
/// </summary>
public sealed partial class MainWindow
{
    private int wsTab;              // the Workshop: 0 what you've made, 1 Ability Synthesis
    private string synth = "";      // the action being worked on, by its own name
    private int synthScroll;
    private Page? synthReturn;      // where it was opened from
    private DateTime synthPulse = DateTime.MinValue;     // it was just changed: a ripple goes out
    private string synthNote = "";

    /// <summary>Opens it on one of your class's actions, or on the first.</summary>
    private void OpenSynthesis(uint action = 0, bool overdrive = false)
    {
        synthReturn = Page == Page.Workshop ? null : Page;
        Page = Page.Workshop;
        itemsTab = 3;
        wsTab = 1;
        synthNote = "";
        var i = BattleSetupWindow.Looks().FindIndex(l => overdrive ? l.Job == null && l.Name == "Overdrive" : action != 0 && l.Job?.Id == action);
        if (i >= 0) { synth = BattleSetupWindow.Looks()[i].Name; synthScroll = Math.Max(0, i - 3); }
    }

    private float WorkshopTabs(float x0, float x1, float y)
    {
        var h = 34 * S;
        BlueBar(new Vector2(x0, y), new Vector2(x1, y + h));
        var w = (x1 - x0 - 16 * S) / 2;
        using (Use(Menu))
            foreach (var (i, t) in new[] { (0, "Items, Documents & Quests"), (1, "Ability Synthesis") })
            {
                var a = new Vector2(x0 + 8 * S + i * w, y + 5 * S);
                var b = a + new Vector2(w - 6 * S, h - 10 * S);
                var (clicked, hov) = Hit($"##wstab{i}", a, b - a);
                if (wsTab == i)
                {
                    DL.AddRectFilled(a, b, U(Gold));
                    DL.AddRect(a, b, U(1f, 0.95f, 0.7f, 1f), 0, ImDrawFlags.None, 1.2f * S);
                }
                else if (hov) DL.AddRect(a, b, U(Gold), 0, ImDrawFlags.None, 1.4f * S);
                var ts = Measure(t);
                Text((a + b) / 2 - ts / 2, t, wsTab == i ? new Vector4(0.25f, 0.14f, 0.02f, 1f) : White);
                if (clicked && wsTab != i) { wsTab = i; synthReturn = null; Sfx.Request(Sfx.Kind.Move); }
            }
        return y + h + 10 * S;
    }

    private static int KindOf(Move m) => m.Shown switch { MoveKind.Special => 1, MoveKind.White => 2, MoveKind.Black => 3, MoveKind.Overdrive => 5, MoveKind.Summon => 6, _ => 0 };

    /// <summary>The light a category gives off: steel, sea, moon, dusk, and fire for an Overdrive.</summary>
    private static Vector4 Glow(int kind) => kind switch
    {
        1 => new(0.22f, 0.92f, 0.78f, 1), 2 => new(0.86f, 0.94f, 1f, 1), 3 => new(0.66f, 0.38f, 1f, 1), 5 => new(1f, 0.55f, 0.16f, 1), 6 => new(1f, 0.52f, 0.78f, 1), _ => new(0.36f, 0.68f, 1f, 1),
    };

    private void SynthesisTab(float x0, float x1, float y, float bottom, Vector2 max)
    {
        var all = BattleSetupWindow.Looks();
        if (all.Count <= 2)
        {
            Panel(new Vector2(x0, y), new Vector2(x1, bottom));
            using (Use(Menu)) TextWrapped(new Vector2(x0 + 24 * S, y + 20 * S), "This class has no combat actions. Change to one that does.", Soft, x1 - 24 * S);
            return;
        }
        var lx1 = x0 + Math.Min(420 * S, (x1 - x0) * 0.36f);
        var at = Math.Max(0, all.FindIndex(l => l.Name == synth));
        SynthList(all, ref at, x0, lx1, y, bottom);

        var it = all[at];
        var m = it.Set;
        var kind = KindOf(it.Move);
        var glow = Glow(kind);
        var (rx0, t) = (lx1 + 26 * S, (float)ImGui.GetTime());

        // its name, along a blue bar that runs out into the water
        var h = 54 * S;
        DL.AddRectFilledMultiColor(new Vector2(rx0, y), new Vector2(x1, y + h), U(BarTop), U(BarTop with { W = 0 }), U(BarBottom with { W = 0 }), U(BarBottom));
        DL.AddRectFilledMultiColor(new Vector2(rx0, y), new Vector2(x1, y + 1.5f * S), U(BarEdge), U(BarEdge with { W = 0 }), U(BarEdge with { W = 0 }), U(BarEdge));
        DL.AddRectFilledMultiColor(new Vector2(rx0, y + h - 2 * S), new Vector2(x1, y + h), U(Gold), U(Gold with { W = 0 }), U(Gold with { W = 0 }), U(Gold));
        KindMark(new Vector2(rx0 + 30 * S, y + h / 2), 12 * S, kind);
        using (Use(Blitz.Title))
        {
            var n = Fit(it.Move.Name, x1 - rx0 - 220 * S);
            Text(new Vector2(rx0 + 56 * S, y + (h - Measure(n).Y) / 2), n, White);
        }
        // and its cost in the round badge
        var bc = new Vector2(x1 - 34 * S, y + h / 2);
        DL.AddCircleFilled(bc, 27 * S, U(0.60f, 0.62f, 0.70f, 1f), 36);
        DL.AddCircleFilled(bc, 25 * S, U(0.04f, 0.04f, 0.08f, 1f), 36);
        DL.AddCircle(bc, 21 * S, U(1, 1, 1, 0.14f), 36, 1.2f * S);
        using (Use(Menu)) { var c = kind == 5 ? "\u2014" : it.Move.Cost.ToString(); Text(bc - Measure(c) / 2, c, White); }
        using (Use(Small)) Text(new Vector2(bc.X - 36 * S - Measure("MP").X, y + (h - Measure("MP").Y) / 2), "MP", new Vector4(0.82f, 0.64f, 1f, 1f));

        // what it is underneath, which stays as it is
        const string fixedNote = "What you change here is how it looks and reads. Its effect, MP cost, damage and chance to hit all stay the same.";
        var wide = x1 - rx0 - 40 * S;
        float Tall(string s) { using (Use(Small)) return MathF.Ceiling(Measure(s).X / wide + 0.12f) * Measure("Ag").Y * 1.2f; }
        var note = kind == 5 && it.Job != null ? "As an Overdrive it uses the gauge instead of MP, and an attack hits harder. The rest is only how it looks and reads." : fixedNote;
        if (synthNote != "") note = synthNote;
        var foot = 34 * S + Tall(it.Move.Does) + Tall(note) + 16 * S;
        var fy = bottom - foot;
        DL.AddRectFilledMultiColor(new Vector2(rx0, fy), new Vector2(x1, bottom), U(0.01f, 0.05f, 0.16f, 0.92f), U(0.01f, 0.05f, 0.16f, 0.72f), U(0.01f, 0.05f, 0.16f, 0.72f), U(0.01f, 0.05f, 0.16f, 0.92f));
        VioletLine(rx0, x1, fy);
        using (Use(Small))
        {
            Text(new Vector2(rx0 + 20 * S, fy + 11 * S), it.Job != null ? $"BASE ABILITY  \u00B7  {it.Name}" : it.Name.ToUpperInvariant(), Gold);
            TextWrapped(new Vector2(rx0 + 20 * S, fy + 34 * S), it.Move.Does, White, x1 - 20 * S);
            TextWrapped(new Vector2(rx0 + 20 * S, fy + 34 * S + Tall(it.Move.Does) + 3 * S), note, synthNote != "" ? Orange : Teal, x1 - 20 * S);
        }

        // the sphere, with a node for everything about it that's yours to change
        var mid = new Vector2((rx0 + x1) / 2, (y + h + fy) / 2);
        var room = fy - y - h;
        var r = Math.Clamp(Math.Min(room * 0.27f, (x1 - rx0) * 0.135f), 46 * S, 130 * S);
        var orbit = r * 1.34f;
        Water(mid, r, orbit, glow, kind, t);

        void Changed() { synthPulse = DateTime.UtcNow; synthNote = ""; Plugin.Config.Save(); }
        var plain = it.Name == "Attack";
        var usual = it.Job == null ? 0 : BattleSetupWindow.Usual(it.Job);
        var group = it.Job == null ? 4 : m.Group is >= 0 and <= 5 ? m.Group : usual;
        var seen = CombatStage.Seen(m.Effects != 0 ? m.Effects : m.Action != 0 ? m.Action : it.Job?.Id ?? 0);
        var hits = Math.Clamp(m.Hits, 0, 8);
        string Times(int n) => n == 0 ? seen > 0 ? $"Automatic ({seen})" : "Automatic" : n == 1 ? "1 hit" : $"{n} hits";

        var pw = Math.Min(340 * S, mid.X - orbit - 34 * S - rx0);
        var gap = Math.Min(112 * S, room * 0.29f);
        Node(0, -1, -1, "NAME", plain ? "Attack" : it.Move.Name, m.Called.Trim() != "", !plain, "The name you and everyone in your battles see.", (a, b) =>
            OpenQuick(a, b, "Name", [new QuickField("Name", m.Called, 32, it.Name)], f => { m.Called = f[0].Value.Trim(); Changed(); }));
        Node(1, -1, 0, "CATEGORY", plain ? "Attack" : BattleSetupWindow.Groups[group], m.Group >= 0, it.Job != null, "The battle menu it's kept under.", (a, b) =>
            OpenQuick(a, b, "Category", null, null, BattleSetupWindow.Groups.Select((g, i) => new QuickPick(g, () => { m.Group = i == usual ? -1 : i; Changed(); }, On: i == group, Right: i == usual ? "usual" : "")).ToList()));
        Node(2, -1, 1, "HITS", Times(hits), hits > 0, true, "How many times it's seen to strike. The damage is shared between them.", (a, b) =>
            OpenQuick(a, b, "Hits", null, null, Enumerable.Range(0, 9).Select(n => new QuickPick(Times(n), () => { m.Hits = n; Changed(); }, On: n == hits)).ToList()));
        Node(3, 1, -1, "ANIMATION", BattleSetupWindow.LookOf(m.Action, plain ? "Your weapon's own" : it.Job != null ? it.Name : "Your grandest"), m.Action != 0, true, "The movement: any class's action, or an emote.", (_, _) => Plugin.BattleSetup.Pick(m, it.Move.Name, false));
        Node(4, 1, 0, "VFX & SOUND", BattleSetupWindow.LookOf(m.Effects, "Same as animation"), m.Effects != 0, true, "The effects and sounds: its own, or any other action's.", (_, _) => Plugin.BattleSetup.Pick(m, it.Move.Name, true));
        Node(5, 1, 1, "BATTLE MENU", plain || m.Use ? "Shown" : "Left out", !plain && !m.Use, !plain, "Whether you can pick it in a battle.", (_, _) => { m.Use = !m.Use; Changed(); Sfx.Request(Sfx.Kind.Confirm); });

        var picked = false;
        Options.PushFieldStyle();
        Plugin.BattleSetup.Picker(ref picked);
        Options.PopFieldStyle();
        if (picked) Changed();
        QuickPopup();

        Hints(new Vector2(x0, 0), max,
            ("T", "Try it", () => { synthPulse = DateTime.UtcNow; synthNote = CombatStage.Try(0, m.Action != 0 ? m.Action : it.Move.Action) ? "" : "Can't play it right now."; }),
            ("Z", "Reset", () => { (m.Called, m.Group, m.Action, m.Effects, m.Hits) = ("", -1, 0, 0, 0); Changed(); }),
            ("B", "Battle setup", () => Plugin.BattleSetup.Show()));

        // one thing you can change: a node on the ring, a line out from it, and what it's set to
        void Node(int id, int side, int row, string label, string value, bool lit, bool can, string help, Action<Vector2, Vector2> open)
        {
            var ang = row * 0.72f;
            var n = mid + new Vector2(side * MathF.Cos(ang), MathF.Sin(ang)) * orbit;
            var inner = mid.X + side * (orbit + 34 * S);
            var py = mid.Y + row * gap;
            var a = new Vector2(side < 0 ? inner - pw : inner, py - 19 * S);
            var b = a + new Vector2(pw, 38 * S);
            var hov = false;
            if (can)
            {
                var (click, over) = Hit($"##synode{id}", a - new Vector2(0, 24 * S), b - a + new Vector2(0, 24 * S));
                hov = over;
                if (click) open(a, b);
                if (over) itemsHelp = help;
            }
            var col = lit ? Gold : hov ? White : new Vector4(0.45f, 0.75f, 1f, can ? 0.75f : 0.3f);
            // the line, and a spark running along it once it's lit
            var end = new Vector2(inner, py);
            var bend = new Vector2(n.X + (end.X - n.X) * 0.45f, py);
            DL.AddLine(n, bend, U(col with { W = col.W * 0.25f }), 6 * S); DL.AddLine(bend, end, U(col with { W = col.W * 0.25f }), 6 * S);
            DL.AddLine(n, bend, U(col), 1.8f * S); DL.AddLine(bend, end, U(col), 1.8f * S);
            if (lit)
            {
                var k = (t * 0.5f + id * 0.17f) % 1;
                var spark = k < 0.5f ? Vector2.Lerp(n, bend, k * 2) : Vector2.Lerp(bend, end, k * 2 - 1);
                DL.AddCircleFilled(spark, 6 * S, U(Gold with { W = 0.3f }), 14); DL.AddCircleFilled(spark, 2.6f * S, U(1, 1, 0.85f, 1f), 10);
            }
            // the node: dark until you've made it your own
            var nr = (hov ? 14 : 12) * S;
            for (var i = 3; i > 0; i--) DL.AddCircleFilled(n, nr + i * 4 * S, U(col with { W = (lit ? 0.13f : 0.05f) * (hov ? 1.8f : 1) }), 24);
            DL.AddCircleFilled(n, nr, U(0.75f, 0.82f, 0.95f, can ? 1f : 0.5f), 24);
            DL.AddCircleFilled(n, nr - 2 * S, U(0.03f, 0.08f, 0.24f, 1f), 24);
            if (lit) { DL.AddCircleFilled(n, nr - 5 * S, U(Gold), 20); DL.AddCircleFilled(n - new Vector2(1.6f, 1.8f) * S, 2.2f * S, U(1, 1, 0.9f, 1f), 10); }
            else DL.AddCircle(n, nr - 5.5f * S, U(col with { W = col.W * 0.6f }), 20, 1.2f * S);

            // the plate, solid beside the sphere and fading away from it
            var k1 = can ? hov ? 1f : 0.88f : 0.35f;
            Vector4 top = new(0.46f, 0.32f, 0.90f, k1), low = new(0.21f, 0.12f, 0.52f, k1), rim = hov ? Gold with { W = 1 } : new Vector4(0.82f, 0.78f, 1f, 0.85f * k1);
            void Band(float ya, float yb, Vector4 u, Vector4 d)
            {
                var (l, rr) = side < 0 ? (0f, 1f) : (1f, 0f);
                DL.AddRectFilledMultiColor(new Vector2(a.X, ya), new Vector2(b.X, yb), U(u with { W = u.W * l }), U(u with { W = u.W * rr }), U(d with { W = d.W * rr }), U(d with { W = d.W * l }));
            }
            Band(a.Y, b.Y, top, low);
            Band(a.Y, a.Y + 1.6f * S, rim, rim);
            Band(b.Y - 1.6f * S, b.Y, rim, rim);
            DL.AddRectFilled(new Vector2(inner - 2 * S, a.Y - 3 * S), new Vector2(inner + 2 * S, b.Y + 3 * S), U(col with { W = 1 }));
            using (Use(Small))
            {
                var ls = Measure(label);
                Text(new Vector2(side < 0 ? b.X - 14 * S - ls.X : a.X + 14 * S, a.Y - ls.Y - 3 * S), label, lit ? Gold : new Vector4(0.62f, 0.88f, 1f, can ? 1f : 0.45f));
            }
            using (Use(Menu))
            {
                var v = Fit(value, pw - 40 * S);
                var vs = Measure(v);
                Text(new Vector2(side < 0 ? b.X - 14 * S - vs.X : a.X + 14 * S, py - vs.Y / 2), v, hov ? Gold : can ? White : Soft with { W = 0.6f });
            }
        }
    }

    /// <summary>Your abilities down the side, on the same bars as your Abilities page, with the game's pointer at the one you're on.</summary>
    private void SynthList(List<(string Name, JobMove? Job, MoveSetup Set, Move Move)> all, ref int at, float x0, float x1, float y, float bottom)
    {
        var pitch = 43 * S;
        var size = new Vector2(x1 - x0 - 16 * S, 32 * S);
        var top = y + 6 * S;
        var rows = (int)Math.Max(1, (bottom - top) / pitch);
        if (ImGui.IsMouseHoveringRect(new Vector2(x0, y), new Vector2(x1, bottom)) && ImGui.IsWindowHovered()) synthScroll -= (int)ImGui.GetIO().MouseWheel * 2;
        synthScroll = Math.Clamp(synthScroll, 0, Math.Max(0, all.Count - rows));
        for (var i = synthScroll; i < all.Count && i < synthScroll + rows; i++)
        {
            var l = all[i];
            var p = new Vector2(x0, top + (i - synthScroll) * pitch);
            var (click, hov) = Hit($"##syn{l.Name}", p, size);
            var used = l.Name == "Attack" || l.Set.Use;
            if (i == at) DL.AddRectFilledMultiColor(p, p + size, U(Gold with { W = 0 }), U(Gold with { W = 0.45f * Pulse }), U(Gold with { W = 0.45f * Pulse }), U(Gold with { W = 0 }));
            StatBar(p, size, l.Move.Name, l.Move.Cost > 0 ? l.Move.Cost.ToString() : "", hov || i == at, KindOf(l.Move), used ? 1 : 0.4f);
            // a small gold light on the ones you've made your own
            if (l.Set.Called.Trim() != "" || l.Set.Group >= 0 || l.Set.Action != 0 || l.Set.Effects != 0 || l.Set.Hits > 0)
            {
                var c = new Vector2(p.X + size.X - 14 * S, p.Y + size.Y / 2);
                DL.AddCircleFilled(c, 8 * S, U(Gold with { W = 0.2f }), 16); DL.AddCircleFilled(c, 4 * S, U(Gold), 14);
            }
            if (i == at) Cursor(new Vector2(p.X + 8 * S + 3 * S * MathF.Sin((float)ImGui.GetTime() * 4), p.Y + size.Y / 2));
            if (hov) itemsHelp = l.Move.Does;
            if (click && at != i) { (synth, synthNote, at) = (l.Name, "", i); synthPulse = DateTime.UtcNow; Sfx.Request(Sfx.Kind.Move); }
        }
        if (all.Count <= rows) return;
        var (ta, tb) = (new Vector2(x1 - 7 * S, top), new Vector2(x1 - 3 * S, top + rows * pitch - 11 * S));
        DL.AddRectFilled(ta, tb, U(0.02f, 0.10f, 0.28f, 0.8f), 2 * S);
        var len = (tb.Y - ta.Y) * rows / all.Count;
        var off = (tb.Y - ta.Y - len) * synthScroll / Math.Max(1, all.Count - rows);
        DL.AddRectFilled(ta + new Vector2(0, off), new Vector2(tb.X, ta.Y + off + len), U(Aqua), 2 * S);
    }

    /// <summary>A sphere of water with the category's light in it, rings turning round it, and a ripple when something changes.</summary>
    private void Water(Vector2 c, float r, float orbit, Vector4 glow, int kind, float t)
    {
        // light spilling out
        for (var i = 0; i < 12; i++) DL.AddCircleFilled(c, r * (1.95f - i * 0.075f), U(glow with { W = 0.016f }), 48);
        // the rings: one still, for the nodes, and two of marks turning opposite ways
        DL.AddCircle(c, orbit, U(0.55f, 0.85f, 1f, 0.55f), 64, 1.6f * S);
        DL.AddCircle(c, orbit + 7 * S, U(0.55f, 0.85f, 1f, 0.18f), 64, 1f * S);
        Marks(orbit - 12 * S, 48, 5 * S, t * 0.10f, 0.45f, 4);
        Marks(orbit * 1.22f, 72, 4 * S, -t * 0.06f, 0.22f, 6);
        void Marks(float rad, int n, float len, float turn, float w, int big)
        {
            for (var i = 0; i < n; i++)
            {
                var (s, k) = MathF.SinCos(i * MathF.Tau / n + turn);
                var d = new Vector2(k, s);
                DL.AddLine(c + d * rad, c + d * (rad + (i % big == 0 ? len * 1.9f : len)), U(0.65f, 0.90f, 1f, i % big == 0 ? w * 1.6f : w), 1.3f * S);
            }
        }

        // the water, darker at the edge and lit from above
        const int deep = 30;
        for (var i = 0; i < deep; i++)
        {
            var k = i / (deep - 1f);
            var body = Vector4.Lerp(new Vector4(0.02f, 0.20f, 0.46f, 1), Vector4.Lerp(new Vector4(0.16f, 0.72f, 0.95f, 1), glow, 0.5f), k);
            DL.AddCircleFilled(c + new Vector2(-0.10f, -0.14f) * r * k, r * (1 - k * 0.80f), U(body with { W = i == 0 ? 0.92f : 0.16f }), 56);
        }
        // currents
        for (var j = -2; j <= 2; j++)
        {
            Vector2? last = null;
            for (var i = 0; i <= 28; i++)
            {
                var u = i / 14f - 1;
                var v = j * 0.32f + 0.07f * MathF.Sin(u * 4.2f + t * 1.1f + j * 1.7f) + 0.10f * u * u * j;
                var q = new Vector2(u, v);
                if (q.Length() > 0.95f) { last = null; continue; }
                var here = c + q * r;
                if (last is { } was) DL.AddLine(was, here, U(1, 1, 1, 0.13f * (1 - q.Length() * 0.6f)), 2.2f * S);
                last = here;
            }
        }
        // bubbles, rising and swaying
        for (var i = 0; i < 11; i++)
        {
            var life = (t * (0.10f + i % 4 * 0.025f) + i * 0.137f) % 1;
            var q = new Vector2(MathF.Sin(i * 2.4f) * 0.62f + 0.04f * MathF.Sin(t * 2 + i), 0.80f - life * 1.6f);
            if (q.Length() > 0.88f) continue;
            var br = (1.8f + i % 4 * 1.3f) * S;
            var w = MathF.Sin(life * MathF.PI);
            DL.AddCircle(c + q * r, br, U(1, 1, 1, 0.55f * w), 14, 1.1f * S);
            DL.AddCircleFilled(c + q * r - new Vector2(br * 0.35f), br * 0.3f, U(1, 1, 1, 0.7f * w), 8);
        }
        // its mark, in the middle of the light
        for (var i = 5; i > 0; i--) DL.AddCircleFilled(c, r * 0.13f * i * (0.92f + 0.08f * Pulse), U(glow with { W = 0.10f }), 32);
        KindMark(c, r * 0.20f, kind);
        // the skin of it
        DL.AddCircle(c, r, U(0.80f, 0.96f, 1f, 0.95f), 64, 2.4f * S);
        DL.AddCircle(c, r - 4 * S, U(0.60f, 0.90f, 1f, 0.28f), 64, 3 * S);
        for (var i = 0; i < 5; i++) DL.AddCircleFilled(c + new Vector2(-0.44f, -0.52f) * r, r * (0.20f - i * 0.035f), U(1, 1, 1, 0.10f + i * 0.05f), 24);
        DL.AddCircleFilled(c + new Vector2(0.50f, 0.56f) * r, r * 0.05f, U(1, 1, 1, 0.35f), 16);

        var age = (float)(DateTime.UtcNow - synthPulse).TotalSeconds;
        if (age is < 0 or > 1) return;
        for (var i = 0; i < 3; i++)
        {
            var k = age * 1.3f - i * 0.15f;
            if (k is > 0 and < 1) DL.AddCircle(c, r * (1 + k * 0.95f), U(glow with { W = 0.8f * (1 - k) }), 64, (4 - 3 * k) * S);
        }
    }
}
