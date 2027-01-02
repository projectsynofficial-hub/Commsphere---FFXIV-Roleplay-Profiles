using System.Numerics;
using Dalamud.Bindings.ImGui;
using FFXIVClientStructs.FFXIV.Component.GUI;
using static Commsphere.UI.Blitz;

namespace Commsphere.UI;

/// <summary>
/// The battle screen, laid out where Final Fantasy X puts things: help in a band at the top, turn order in a tall frame on
/// the right, three commands at a time low on the left, your side's HP, MP and Overdrive low on the right, and numbers over
/// people's heads. Everything is placed in 1920 x 1080 pixels and scaled. While a move plays, the menus step aside.
/// </summary>
public static class BattleHud
{
    private static float u = 1;                 // 1 at 1080 lines
    private static Vector2 o, screen;
    private static string group = "";           // the open list of moves ("" = the first menu)
    private static bool sub;                    // the side menu, off the strip: Defend, Switch, Escape
    private static Move? aiming;                // picked a move, choosing who
    private static Move? pointed;               // the one under the cursor
    private static string groupHelp = "";
    public static bool ListOpen => CombatStage.Now == CombatStage.Phase.Pick && group != "" && aiming == null;
    private static Fighter? pointedAt;
    private static int scroll;
    private static int row;                     // the chosen row: there's always one, as with a controller
    private static string menuKey = "";
    private static CombatStage.Phase was;

    // lettering: light grey, a touch darker towards the foot of each letter
    private static readonly Vector4 InkTop = new(0.93f, 0.94f, 0.93f, 1), InkLow = new(0.72f, 0.74f, 0.75f, 1);
    private static readonly Vector4 HpTop = new(0.45f, 0.93f, 0.68f, 1), HpLow = new(0.16f, 0.62f, 0.42f, 1);
    private static readonly Vector4 MpTop = new(0.80f, 0.62f, 1f, 1), MpLow = new(0.52f, 0.32f, 0.82f, 1);
    private static readonly Vector4 Amber = new(1f, 0.80f, 0.22f, 1), AmberLow = new(0.93f, 0.52f, 0.08f, 1);
    private static readonly Vector4 Ko = new(1f, 0.42f, 0.38f, 1), KoLow = new(0.80f, 0.16f, 0.14f, 1);
    private static readonly Vector4 None = new(0, 0, 0, 0);

    /// <summary>A spot measured from the left edge, or the right, of a 1920 x 1080 screen.</summary>
    private static Vector2 L(float x, float y) => o + new Vector2(x * u, y * u + (screen.Y - 1080 * u));
    private static Vector2 R(float x, float y) => o + new Vector2(screen.X - (1920 - x) * u, y * u + (screen.Y - 1080 * u));
    private static Vector4 A(Vector4 c, float a) => c with { W = c.W * a };

    public static void Draw()
    {
        var fight = CombatStage.Fight;
        var vp = ImGui.GetMainViewport();
        o = vp.Pos; screen = vp.Size;
        // fleeing: dark for a moment, over the end of the battle
        var night = (float)(DateTime.UtcNow - CombatStage.Dark).TotalSeconds;
        if (night is >= 0 and < 1.2f) ImGui.GetForegroundDrawList().AddRectFilled(o, o + screen, U(0, 0, 0, Math.Clamp(night < 0.75f ? night / 0.45f : 1 - (night - 0.75f) / 0.45f, 0, 1)));
        u = Math.Clamp(screen.Y / 1080f, 0.6f, 3f);
        if (fight == null) { group = ""; aiming = null; if (CombatStage.CanReturn) { S = u; GoBack(); } return; }
        S = u;
        // somebody else's: just the blows and the numbers
        if (CombatStage.Watching) { Layer("##battleback", Numbers); return; }
        var phase = CombatStage.Now;
        if (phase != was)
        {
            if (phase == CombatStage.Phase.Pick) { group = ""; sub = false; aiming = null; scroll = 0; pointed = null; }
            was = phase;
        }

        if (phase != CombatStage.Phase.Glass)
        {
            var over = phase is CombatStage.Phase.Won or CombatStage.Phase.Lost;
            var since = Since();
            var results = over && since > (phase == CombatStage.Phase.Won ? 3.2f : 3.0f);
            pointing = null;
            Layer("##battleback", () =>
            {
                if (phase == CombatStage.Phase.Won) Won(since);
                if (phase == CombatStage.Phase.Lost) Lost(since);
                if (phase is CombatStage.Phase.Pick or CombatStage.Phase.Write or CombatStage.Phase.Theirs) TurnOrder(fight);
                if (!results && phase != CombatStage.Phase.Lost) Party(fight);
                if (!over) Help(fight, phase);
                var aims = Aim(phase);
                // whoever the mouse is on, or else whoever a move's being aimed at
                if (!over && pointing != null) Info(pointing, pointing.Short);
                else if (aims.Count == 1) Info(aims[0]);
                foreach (var t in aims) TargetCursor(t);
                Ailments(fight);
                Arriving();
                Numbers();
                Flash();
            });
            if (phase == CombatStage.Phase.Pick) Commands(fight);
            else if (phase == CombatStage.Phase.Write) Writing();
            if (CombatStage.Calling is { } called) Called(fight, called);
            if (phase is CombatStage.Phase.Pick or CombatStage.Phase.Write) Since(fight);
            if (results) Results(fight, phase == CombatStage.Phase.Won);
            if (!over && Duel.Knock is { } k) AtTheDoor(k);
        }
        GlassBreak.Draw(o, screen);
    }

    /// <summary>Somebody wants to join. It's up to you, whoever's turn it is.</summary>
    private static void AtTheDoor(DuelPerson who)
    {
        var size = new Vector2(620, 128) * u;
        Area("##battledoor", o + new Vector2((screen.X - size.X) / 2, 190 * u), size, () =>
        {
            var w = ImGui.GetWindowPos();
            Bar(w, w + size, (0, None), (0.12f, new Vector4(0.05f, 0.05f, 0.12f, 0.88f)), (0.88f, new Vector4(0.05f, 0.05f, 0.12f, 0.88f)), (1, None));
            Bar(w, w + new Vector2(size.X, 2 * u), (0, None), (0.5f, new Vector4(0.62f, 0.72f, 0.92f, 0.9f)), (1, None));
            Put(w + new Vector2(310, 14) * u, Disguise.Of($"{(who.Display == "" ? who.Name : who.Display)} wants to join"), 28, new Look { Align = 0.5f, Fit = 560 * u });
            foreach (var (i, label) in new[] { (0, "Let Them In"), (1, "Not Now") })
            {
                var c = w + new Vector2(175 + i * 270, 88) * u;
                var (click, hov) = Hit($"##bdoor{i}", c - new Vector2(125, 24) * u, new Vector2(250, 48) * u);
                Plate(c, 125 * u, label, 0, hov);
                if (click) { Sfx.Request(i == 0 ? Sfx.Kind.Confirm : Sfx.Kind.Back); Duel.Admit(i == 0); }
            }
        });
    }

    /// <summary>You've fled, but you haven't run off yet.</summary>
    private static void GoBack()
    {
        var size = new Vector2(460, 74) * u;
        Area("##battleback2", o + new Vector2((screen.X - size.X) / 2, screen.Y - 300 * u), size, () =>
        {
            var w = ImGui.GetWindowPos();
            var c = w + new Vector2(230, 28) * u;
            var (click, hov) = Hit("##breturn", c - new Vector2(210, 26) * u, new Vector2(420, 52) * u);
            Plate(c, 210 * u, "Return to Battle", 0, hov);
            var k = (float)CombatStage.ReturnLeft;
            DL.AddRectFilled(w + new Vector2(100, 62) * u, w + new Vector2(360, 66) * u, U(0.05f, 0.05f, 0.1f, 0.7f));
            DL.AddRectFilled(w + new Vector2(100, 62) * u, w + new Vector2(100 + 260 * k, 66) * u, U(1f, 0.78f, 0.25f, 0.9f));
            if (click) { Sfx.Request(Sfx.Kind.Confirm); CombatStage.Return(); }
        });
    }

    private static Fighter? pointing;             // whose name or turn the mouse is on
    private static void Over(Fighter f, Vector2 a, Vector2 b)
    {
        var m = ImGui.GetMousePos();
        if (m.X >= a.X && m.X <= b.X && m.Y >= a.Y && m.Y <= b.Y) pointing = f;
    }

    /// <summary>Who's being pointed at, if anyone.</summary>
    private static List<Fighter> Aim(CombatStage.Phase phase)
    {
        var (m, one) = phase == CombatStage.Phase.Write ? (CombatStage.Picked, CombatStage.PickedTarget) : phase == CombatStage.Phase.Pick && aiming != null ? (aiming, pointedAt) : (null, null);
        if (one == null) return [];
        return m is { Area: true } && CombatStage.Fight is { Now: { } by } fight ? fight.Targets(by, m).ToList() : [one];
    }

    private static string AllOf(Move m) => m.Friendly ? "All Allies" : "All Enemies";

    // ---------- windows ----------

    private const ImGuiWindowFlags Bare = ImGuiWindowFlags.NoDecoration | ImGuiWindowFlags.NoBackground | ImGuiWindowFlags.NoSavedSettings |
        ImGuiWindowFlags.NoFocusOnAppearing | ImGuiWindowFlags.NoNav | ImGuiWindowFlags.NoMove | ImGuiWindowFlags.NoScrollWithMouse;

    private static void Layer(string id, Action draw) => Area(id, o, screen, draw, Bare | ImGuiWindowFlags.NoInputs | ImGuiWindowFlags.NoBringToFrontOnFocus);

    private static void Area(string id, Vector2 pos, Vector2 size, Action draw, ImGuiWindowFlags flags = Bare)
    {
        ImGui.SetNextWindowPos(pos);
        ImGui.SetNextWindowSize(size);
        ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, Vector2.Zero);
        ImGui.PushStyleVar(ImGuiStyleVar.WindowBorderSize, 0f);
        if (ImGui.Begin(id, flags))
        {
            if ((flags & ImGuiWindowFlags.NoInputs) == 0) GameCursor.Mark();
            draw();
        }
        ImGui.End();
        ImGui.PopStyleVar(2);
    }

    // ---------- lettering ----------

    private struct Look()
    {
        public Vector4 Top = InkTop, Low = InkLow;
        public float Align;         // 0 left, 0.5 centred, 1 right
        public float Fit;           // the widest it may be, in screen pixels; 0 = any
        public float Wide = 1;      // stretched sideways
        public float Lean;          // slanted to the right
        public float Edge = 2.2f;   // the dark outline
        public bool Big;
        public bool Shrink;         // too long: smaller letters rather than cutting it off
        public float Fade = 1;
    }

    /// <summary>
    /// The battle screen's lettering: outlined in black and shaded from top to foot. `p` is the top of the line; `px` its
    /// height at 1080 lines. The letters are drawn as usual, then stretched, slanted and coloured where they stand.
    /// </summary>
    private static float Put(Vector2 p, string s, float px, Look k)
    {
        s = Disguise.Of(s);
        if (s == "") return 0;
        using (Use(k.Big ? Big : Battle))
        {
            ImGui.SetWindowFontScale(1);
            var baseSize = Math.Max(1, ImGui.GetFontSize());
            ImGui.SetWindowFontScale(px * u / baseSize);
            if (k.Shrink && k.Fit > 0 && Measure(s).X * k.Wide is var full && full > k.Fit)
                ImGui.SetWindowFontScale(px * u * Math.Max(0.6f, k.Fit / full) / baseSize);
            if (k.Fit > 0) s = Fit(s, k.Fit / k.Wide);
            var m = Measure(s);
            var w = m.X * k.Wide;
            p.X -= w * k.Align;
            p = new Vector2(MathF.Round(p.X), MathF.Round(p.Y));
            var first = DL.VtxBuffer.Size;
            var dark = U(0.05f, 0.05f, 0.07f, k.Fade);
            var e = Math.Max(1, k.Edge * u);
            for (var i = 0; i < 8; i++)
            {
                var (sin, cos) = MathF.SinCos(i * MathF.PI / 4);
                DL.AddText(p + new Vector2(cos * e, sin * e), dark, s);
            }
            var ink = DL.VtxBuffer.Size;
            DL.AddText(p, U(k.Top with { W = k.Fade }), s);
            var v = DL.VtxBuffer.AsSpan();
            for (var i = first; i < v.Length; i++)
            {
                var at = v[i].Pos;
                if (i >= ink) v[i].Col = U(Vector4.Lerp(k.Top, k.Low, Math.Clamp((at.Y - p.Y) / m.Y * 1.5f - 0.3f, 0, 1)) with { W = k.Fade });
                v[i].Pos = new Vector2(p.X + (at.X - p.X) * k.Wide + (p.Y + m.Y * 0.8f - at.Y) * k.Lean, at.Y);
            }
            ImGui.SetWindowFontScale(1);
            return w;
        }
    }

    // ---------- shapes ----------

    /// <summary>A flat bar coloured from left to right through any number of stops.</summary>
    private static void Bar(Vector2 a, Vector2 b, params (float At, Vector4 Col)[] stops)
    {
        for (var i = 0; i + 1 < stops.Length; i++)
        {
            float x0 = MathF.Round(a.X + (b.X - a.X) * stops[i].At), x1 = MathF.Round(a.X + (b.X - a.X) * stops[i + 1].At);
            uint l = U(stops[i].Col), r = U(stops[i + 1].Col);
            DL.AddRectFilledMultiColor(new Vector2(x0, a.Y), new Vector2(x1, b.Y), l, r, r, l);
        }
    }

    /// <summary>The thin grey double frame, with its smoky violet glass.</summary>
    private static void Frame(Vector2 a, Vector2 b, bool lit = false)
    {
        DL.AddRectFilled(a, b, U(0.36f, 0.36f, 0.50f, 0.62f));
        var e = Math.Max(1, 1.5f * u);
        DL.AddRect(a, b, U(0.16f, 0.16f, 0.20f, 0.95f), 0, ImDrawFlags.None, e);
        DL.AddRect(a + new Vector2(e), b - new Vector2(e), lit ? U(1f, 0.75f, 0.2f, 1) : U(0.62f, 0.62f, 0.70f, 0.95f), 0, ImDrawFlags.None, e);
        DL.AddRect(a + new Vector2(3 * e), b - new Vector2(3 * e), U(0.18f, 0.18f, 0.24f, 0.8f), 0, ImDrawFlags.None, e);
    }

    /// <summary>The dark dial that sits at the start of a heading: rings, tick marks and a fine upright line.</summary>
    private static void Dial(Vector2 c)
    {
        DL.AddLine(c - new Vector2(0, 44 * u), c + new Vector2(0, 40 * u), U(0.05f, 0.05f, 0.07f, 0.7f), 1.2f * u);
        DL.AddCircleFilled(c, 29 * u, U(0.04f, 0.04f, 0.05f, 0.82f), 40);
        for (var i = 0; i < 36; i++)
        {
            var (sin, cos) = MathF.SinCos(i * MathF.Tau / 36);
            var d = new Vector2(cos, sin);
            DL.AddLine(c + d * 24 * u, c + d * (i % 3 == 0 ? 29 : 27) * u, U(0.55f, 0.56f, 0.58f, 0.75f), 1.1f * u);
        }
        DL.AddCircle(c, 23 * u, U(0.55f, 0.56f, 0.58f, 0.7f), 40, 1.2f * u);
        DL.AddCircle(c, 17 * u, U(0.45f, 0.46f, 0.48f, 0.7f), 36, 1.6f * u);
        DL.AddCircle(c, 11 * u, U(0.45f, 0.46f, 0.48f, 0.55f), 28, 1.2f * u);
    }

    /// <summary>A black heading strip with a dial at its start, and an orange tab at its end if it has a word there.</summary>
    private static void Strip(Vector2 dial, float x1, string name, string tab, bool lit = false)
    {
        var a = dial + new Vector2(6 * u, -13 * u);
        var b = new Vector2(x1, dial.Y + 13 * u);
        var black = new Vector4(0.05f, 0.05f, 0.06f, 0.88f);
        if (tab == "") Bar(a, b, (0, black), (0.55f, A(black, 0.9f)), (1, None));
        else
        {
            Bar(a, b, (0, black), (0.62f, black), (0.86f, lit ? new Vector4(0.98f, 0.62f, 0.12f, 0.95f) : new Vector4(0.62f, 0.38f, 0.10f, 0.92f)), (1, new Vector4(0.98f, 0.60f, 0.10f, 0.95f)));
            // the tab ends in a point, down and to the right
            DL.AddTriangleFilled(new Vector2(b.X, a.Y), b, new Vector2(b.X + 17 * u, b.Y), U(1f, 0.62f, 0.10f, 1));
            DL.AddLine(new Vector2(b.X, a.Y), new Vector2(b.X + 17 * u, b.Y), U(0.08f, 0.06f, 0.04f, 1), 1.8f * u);
        }
        DL.AddLine(a, new Vector2(tab == "" ? a.X + (b.X - a.X) * 0.7f : b.X, a.Y), U(0.60f, 0.60f, 0.62f, 0.75f), 1.2f * u);
        DL.AddLine(new Vector2(a.X, b.Y), new Vector2(tab == "" ? a.X + (b.X - a.X) * 0.7f : b.X + 17 * u, b.Y), U(0.05f, 0.05f, 0.06f, 0.9f), 1.8f * u);
        Dial(dial);
        Put(new Vector2(dial.X - 9 * u, dial.Y - 13 * u), name, 23, new Look { Wide = 1.1f, Fit = x1 - dial.X - (tab == "" ? 0 : 100 * u) });
        if (tab != "") Put(new Vector2(b.X - 4 * u, dial.Y - 12 * u), tab, 24, new Look { Align = 1, Wide = 1.12f, Top = lit ? White : InkTop });
    }

    /// <summary>The menu pointer: a silver spike out of a glowing amber disc.</summary>
    private static void Hand(Vector2 tip)
    {
        var c = tip - new Vector2(46 * u, 0);
        for (var i = 4; i >= 1; i--) DL.AddCircleFilled(c, (15 + i * 2.4f) * u, U(1f, 0.66f, 0.05f, 0.13f), 28);
        DL.AddCircleFilled(c, 16 * u, U(0.95f, 0.56f, 0.02f, 1), 28);
        DL.AddCircleFilled(c + new Vector2(-2, -2) * u, 12 * u, U(1f, 0.78f, 0.16f, 1), 28);
        DL.AddTriangleFilled(c + new Vector2(-10, -9) * u, c + new Vector2(2, 0) * u, c + new Vector2(-6, 11) * u, U(0.35f, 0.22f, 0.02f, 1));
        Spike(tip, c + new Vector2(-3 * u, 0), 14 * u);
    }

    private static void Spike(Vector2 tip, Vector2 back, float half)
    {
        var d = Vector2.Normalize(tip - back);
        var n = new Vector2(-d.Y, d.X);
        if (n.Y > 0) n = -n;                       // n points up the screen, so the light side is the top
        Vector2 a = back + n * half, b = back - n * half;
        DL.AddTriangleFilled(a + (n - d) * 2.5f * u, b - (n + d) * 2.5f * u, tip + d * 5 * u, U(0.05f, 0.05f, 0.06f, 1));
        DL.AddTriangleFilled(a, tip, back, U(0.93f, 0.93f, 0.95f, 1));
        DL.AddTriangleFilled(b, tip, back, U(0.58f, 0.58f, 0.62f, 1));
    }

    private static void Scroller(Vector2 a, Vector2 b, float from, float to)
    {
        DL.AddRectFilled(a, b, U(0.05f, 0.05f, 0.07f, 0.92f));
        var h = b.Y - a.Y;
        DL.AddRectFilledMultiColor(new Vector2(a.X + 1.5f * u, a.Y + h * from), new Vector2(b.X - 1.5f * u, a.Y + h * to), U(0.50f, 0.48f, 0.66f, 1), U(0.72f, 0.70f, 0.88f, 1), U(0.72f, 0.70f, 0.88f, 1), U(0.50f, 0.48f, 0.66f, 1));
    }

    // ---------- the band at the top ----------

    private static void Help(Fight fight, CombatStage.Phase phase)
    {
        string text;
        var named = false;                          // a move being used: just its name, in the middle
        if (phase == CombatStage.Phase.Act)
        {
            if (CombatStage.Acting is not { Move.Kind: not MoveKind.Attack } b) return;
            text = b.Move.Name;
            named = true;
        }
        else if (phase == CombatStage.Phase.Write)
            text = CombatStage.Heard ? CombatStage.FiresIn > 5 ? "More to come." : (CombatStage.Picked is { Area: true } pm ? AllOf(pm) : CombatStage.PickedTarget?.Short ?? "") : $"Write what you try to do, then send it.{(CombatStage.Posting == 2 ? " This battle needs a post." : "")}{(CombatStage.WriteLeft is >= 0 and < 120 and var wl ? $" {(int)wl / 60}:{(int)wl % 60:00} left." : "")}";
        else if (phase == CombatStage.Phase.Pick && aiming != null) text = aiming.Area ? AllOf(aiming) : pointedAt?.Short ?? "Choose a target.";
        else if (phase == CombatStage.Phase.Pick && pointed is { } m) text = About(m);
        else text = phase == CombatStage.Phase.Pick && groupHelp != "" ? groupHelp : CombatStage.Calling is { } call ? call.Me ? $"{fight.Now?.Short} wants to switch with you." : $"Waiting for {call.Short} to answer." : $"{fight.Now?.Short}'s turn.";
        if (text == "") return;
        var a = o + new Vector2(148 * u, 97 * u);
        if (named)
        {
            // a move's name is across the middle, on a band the width of the screen
            var c = o + new Vector2(screen.X - 230 * u, 147 * u);
            Bar(a, c, (0, new Vector4(0.13f, 0.11f, 0.14f, 0.86f)), (0.28f, new Vector4(0.16f, 0.15f, 0.27f, 0.80f)), (0.62f, new Vector4(0.27f, 0.26f, 0.50f, 0.55f)), (1, new Vector4(0.36f, 0.36f, 0.62f, 0)));
            Bar(a, a with { Y = a.Y + Math.Max(1, 1.6f * u), X = c.X }, (0, new Vector4(0.03f, 0.03f, 0.05f, 0.9f)), (0.6f, new Vector4(0.05f, 0.05f, 0.1f, 0.7f)), (1, None));
            Bar(new Vector2(a.X, c.Y), c + new Vector2(0, Math.Max(1, 1.6f * u)), (0, new Vector4(0.55f, 0.55f, 0.72f, 0.7f)), (0.6f, new Vector4(0.55f, 0.55f, 0.75f, 0.4f)), (1, None));
            Put(new Vector2(o.X + screen.X / 2, a.Y + 10 * u), text, 29, new Look { Align = 0.5f });
            return;
        }
        HelpBar(a, text);
    }

    /// <summary>
    /// The HELP band. Measured from the game: it starts 7.7% in, is dark slate rather than violet, and has faded away by two thirds
    /// of the way across. The same length however wide your screen is, and longer only when the words need it.
    /// </summary>
    private static void HelpBar(Vector2 a, string text)
    {
        var words = 0f;
        using (Use(Battle)) { ImGui.SetWindowFontScale(1); words = Measure(Disguise.Of(text)).X * 27 * u / Math.Max(1, ImGui.GetFontSize()); }
        var c = new Vector2(Math.Min(a.X + Math.Max(1180 * u, words + 330 * u), o.X + screen.X - 310 * u), a.Y + 50 * u);
        Bar(a, c, (0, new Vector4(0.13f, 0.12f, 0.17f, 0.84f)), (0.35f, new Vector4(0.15f, 0.14f, 0.23f, 0.74f)), (0.68f, new Vector4(0.20f, 0.19f, 0.32f, 0.42f)), (1, new Vector4(0.24f, 0.23f, 0.38f, 0)));
        Bar(a, a with { Y = a.Y + Math.Max(1, 1.6f * u), X = c.X }, (0, new Vector4(0.03f, 0.03f, 0.05f, 0.9f)), (0.6f, new Vector4(0.05f, 0.05f, 0.1f, 0.5f)), (1, None));
        Bar(new Vector2(a.X, c.Y), c + new Vector2(0, Math.Max(1, 1.6f * u)), (0, new Vector4(0.50f, 0.50f, 0.64f, 0.6f)), (0.6f, new Vector4(0.50f, 0.50f, 0.66f, 0.28f)), (1, None));
        Put(a + new Vector2(2 * u, -21 * u), "HELP", 21, new Look { Wide = 1.28f, Edge = 1.6f });
        Put(a + new Vector2(90 * u, 11 * u), text, 27, new Look { Fit = c.X - a.X - 130 * u, Shrink = true });
    }

    private static string About(Move m)
    {
        if (CombatStage.Fight?.Now is { } who && Gems.Needs(who, m) is { Length: > 0 } first) return first;
        return m.Text == "" ? m.Does : m.Does + "  " + m.Text.Replace('\n', ' ');
    }

    // ---------- turn order ----------

    private static void TurnOrder(Fight fight)
    {
        // pointing at a move shows the order it would leave, and picking it keeps that
        var rank = (pointed ?? CombatStage.Picked ?? aiming ?? CombatStage.Acting?.Move) is { } next ? Gems.Rank(fight.Now, next) : 3;
        var up = (screen.Y - 1080 * u);             // R() is measured from the foot of the screen; this frame hangs from the top
        Vector2 T(float x, float y) => R(x, y) - new Vector2(0, up);
        Vector2 a = T(1637, 187), b = T(1778, 488);
        Frame(a, b);
        Scroller(T(1643, 193), T(1651, 482), 0, 0.37f);
        var target = Aim(CombatStage.Now);
        Slide(fight, fight.ComingAt(9, rank));
        DL.PushClipRect(T(1610, 190), T(1776, 484), true);
        // whoever's choosing goes over the rest, since it's their tile that's being moved about
        foreach (var t in tiles.OrderBy(t => t.Who == fight.Now).ThenBy(t => Math.Abs(t.Goal - t.Slot)))
        {
            if (t.Slot is < -1 or > 6.2f) continue;
            var y = 193 + t.Slot * 48.2f;
            // the wait, as a violet block that pushes the tile along; past a full block it starts to darken
            var off = 41 * Math.Clamp(t.Wait, 0, 1);
            var x = 1658 + off;
            if (off > 0.2f)
            {
                DL.AddRectFilled(T(1658, y), T(x, y + 45), U(0.74f, 0.47f, 0.93f, 1));
                var deep = Math.Clamp(t.Wait - 1, 0, 1);
                if (deep > 0) DL.AddRectFilled(T(1658, y), T(1658 + 41 * deep, y + 45), U(0.60f, 0.19f, 0.84f, 1));
            }
            if (t.Slot > 0.1f) DL.AddLine(T(1657, y - 2), T(1771, y - 2), U(0.74f, 0.55f, 0.90f, 0.75f), 1.2f * u);
            Tile(t.Who, T(x, y), T(x + 70, y + 45));
            if (target.Contains(t.Who)) { var tip = T(1654, y + 22); DL.AddCircleFilled(tip - new Vector2(38 * u, 0), 10 * u, t.Who.Ours ? U(0.25f, 0.9f, 0.3f, 1) : U(0.85f, 0.12f, 0.10f, 1), 20); Spike(tip, tip - new Vector2(38 * u, 0), 10 * u); }
        }
        DL.PopClipRect();
        // whose turn it is
        Vector2 p0 = T(1750, 218), p1 = T(1769, 202), p2 = T(1769, 234);
        DL.AddTriangleFilled(p0 - new Vector2(4 * u, 0), p1 + new Vector2(2, -4) * u, p2 + new Vector2(2, 4) * u, U(0.10f, 0.07f, 0.02f, 1));
        DL.AddTriangleFilled(p0, p1, T(1769, 218), U(1f, 0.85f, 0.40f, 1));
        DL.AddTriangleFilled(p0, T(1769, 218), p2, U(0.93f, 0.58f, 0.08f, 1));
        DL.AddTriangleFilled(T(1697, 497), T(1719, 497), T(1708, 507), U(0.12f, 0.12f, 0.14f, 0.85f));
    }

    /// <summary>One turn in the list: whose, which of theirs it is, and where its tile is and is going.</summary>
    private sealed class Turn { public required Fighter Who; public int Which; public float Slot, Goal, Wait, WaitGoal; }

    private static readonly List<Turn> tiles = [];
    private static Fight? tilesFor;
    private static DateTime slid;

    /// <summary>Moves the tiles towards where they belong now, so a change of order is seen happening.</summary>
    private static void Slide(Fight fight, List<(Fighter Who, float Wait)> list)
    {
        var now = DateTime.UtcNow;
        var dt = (float)Math.Clamp((now - slid).TotalSeconds, 0, 0.1);
        slid = now;
        var fresh = tilesFor != fight;
        if (fresh) { tiles.Clear(); tilesFor = fight; }
        foreach (var t in tiles) t.Goal = t.Which < t.Who.Turns ? -1.1f : 7;       // had: off the top. Not in the list any more: off the bottom
        var nth = new Dictionary<Fighter, int>();
        for (var i = 0; i < list.Count; i++)
        {
            var (who, wait) = list[i];
            var which = who.Turns + nth.GetValueOrDefault(who);
            nth[who] = nth.GetValueOrDefault(who) + 1;
            var t = tiles.Find(t => t.Who == who && t.Which == which);
            if (t == null) tiles.Add(t = new Turn { Who = who, Which = which, Slot = fresh ? i : Math.Max(i, 6.5f), Wait = wait / 60 });
            t.Goal = i;
            t.WaitGoal = i == 0 ? 0 : wait / 60;
        }
        var k = 1 - MathF.Exp(-dt * 11);
        foreach (var t in tiles)
        {
            t.Slot += (t.Goal - t.Slot) * k;
            t.Wait += (t.WaitGoal - t.Wait) * k;
            if (Math.Abs(t.Goal - t.Slot) < 0.004f) t.Slot = t.Goal;
        }
        tiles.RemoveAll(t => t.Slot is < -1.05f or > 6.9f && t.Goal is < 0 or 7);
    }

    /// <summary>Someone in the turn order: a close-up of their eyes from their picture if they have one, else a nameplate, red for the other side and blue for yours.</summary>
    private static void Tile(Fighter f, Vector2 a, Vector2 b)
    {
        Over(f, a, b);
        var tex = f.Picture == "" ? null : ImageCache.GetFace(f.Picture, (int)MathF.Round(70 * u), (int)MathF.Round(45 * u), f.Frame);
        if (tex != null) DL.AddImage(tex.Handle, a, b, Vector2.Zero, Vector2.One);
        else
        {
            var (hi, lo) = f.Ours ? (new Vector4(0.36f, 0.26f, 0.95f, 1), new Vector4(0.10f, 0.05f, 0.42f, 1)) : (new Vector4(0.62f, 0.05f, 0.03f, 1), new Vector4(0.24f, 0.01f, 0.01f, 1));
            var mid = (a.Y + b.Y) / 2;
            DL.AddRectFilledMultiColor(a, b with { Y = mid }, U(lo), U(lo), U(hi), U(hi));
            DL.AddRectFilledMultiColor(a with { Y = mid }, b, U(hi), U(hi), U(lo), U(lo));
            var c = (a.X + b.X) / 2;
            var room = b.X - a.X - 6 * u;
            var words = f.Short.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            var gold = new Look { Top = new(1f, 0.93f, 0.45f, 1), Low = new(0.95f, 0.60f, 0.10f, 1), Align = 0.5f, Fit = room, Edge = 1.6f, Shrink = true };
            var silver = gold with { Top = new(0.95f, 0.95f, 0.96f, 1), Low = new(0.55f, 0.55f, 0.58f, 1) };
            if (f.Boss) Put(new Vector2(c, a.Y + 11 * u), "Boss", 24, gold);
            else if (words.Length < 2) Put(new Vector2(c, a.Y + 14 * u), f.Short, 17, silver);
            else { Put(new Vector2(c, a.Y + 5 * u), words[0], 17, silver); Put(new Vector2(c, a.Y + 23 * u), string.Join(' ', words[1..]), 17, gold); }
        }
        DL.AddRect(a, b, U(0.04f, 0.03f, 0.05f, 1), 0, ImDrawFlags.None, 1.8f * u);
    }

    // ---------- your side ----------

    private static void Party(Fight fight)
    {
        var list = fight.Side(true).ToList();
        // three rows sit where the game puts them; more grow upwards from the same foot
        var bench = fight.Bench(true).ToList();
        if (bench.Count > 0) Put(R(1256, 838f - Math.Max(0, list.Count - 3) * 52.5f - 30), "Waiting: " + string.Join(", ", bench.Select(f => f.Short)), 20, new Look { Fit = 520 * u, Edge = 1.6f, Top = new(0.80f, 0.82f, 0.90f, 1), Low = new(0.62f, 0.64f, 0.76f, 1) });
        var y = 838f - Math.Max(0, list.Count - 3) * 52.5f;
        foreach (var f in list)
        {
            Over(f, R(1240, y), R(1890, y + 50));
            if (fight.Now == f && CombatStage.Now is not (CombatStage.Phase.Won or CombatStage.Phase.Lost))
            {
                Vector2 a = R(1180, y), b = R(1870, y + 48);
                Bar(a, b, (0, None), (0.10f, new Vector4(0.13f, 0.26f, 0.62f, 0.78f)), (0.55f, new Vector4(0.24f, 0.22f, 0.62f, 0.78f)), (0.86f, new Vector4(0.44f, 0.18f, 0.66f, 0.82f)), (1, None));
                Bar(a, b with { Y = a.Y + Math.Max(1, 1.4f * u) }, (0, None), (0.12f, new Vector4(0.60f, 0.68f, 0.95f, 0.7f)), (0.85f, new Vector4(0.75f, 0.6f, 0.95f, 0.6f)), (1, None));
                Bar(a with { Y = b.Y }, b + new Vector2(0, Math.Max(1, 1.6f * u)), (0, None), (0.12f, new Vector4(0.06f, 0.06f, 0.16f, 0.8f)), (0.85f, new Vector4(0.06f, 0.06f, 0.16f, 0.7f)), (1, None));
            }
            var ink = !f.Up ? new Look { Top = Ko, Low = KoLow } : f.Low ? new Look { Top = Amber, Low = AmberLow } : new Look();
            Put(R(1256, y + 4), f.Short, 27, (!f.Up ? ink : new Look()) with { Fit = 224 * u, Wide = 0.96f });
            Put(R(1497, y + 6), "HP", 26, new Look { Top = HpTop, Low = HpLow, Wide = 0.98f });
            Put(R(1635, y + 4), f.Hp.ToString(), 27, ink with { Align = 1, Wide = 0.92f });
            Put(R(1660, y + 6), "MP", 26, new Look { Top = MpTop, Low = MpLow, Wide = 0.98f });
            Put(R(1783, y + 4), f.Mp.ToString(), 27, new Look { Align = 1, Wide = 0.92f });
            // what's on them, in threes: good ones cool, bad ones warm
            var tags = Tags(f);
            for (var i = 0; i < Math.Min(tags.Count, 9); i++)
                Put(R(1793 + i % 3 * 42, y + 2 + i / 3 * 16), tags[i].Text, 15, new Look { Top = tags[i].Bad ? new(1f, 0.72f, 0.62f, 1) : Aqua, Low = tags[i].Bad ? new(0.92f, 0.36f, 0.30f, 1) : new(0.3f, 0.6f, 0.8f, 1), Edge = 1.4f });
            Gauge(R(1255, y + 33), R(1782, y + 44), f.Overdrive);
            y += 52.5f;
        }
    }

    /// <summary>Overdrive: yellow running to orange as it fills, then solid red-orange once it's ready.</summary>
    private static void Gauge(Vector2 a, Vector2 b, float k)
    {
        DL.AddRectFilled(a, b, U(0.05f, 0.04f, 0.05f, 1));
        var e = Math.Max(1, 2.6f * u);
        Vector2 p = a + new Vector2(e), q = b - new Vector2(e);
        var x = p.X + (q.X - p.X) * Math.Clamp(k, 0, 1);
        if (k >= 1)
        {
            var glow = 0.92f + 0.08f * MathF.Sin((float)ImGui.GetTime() * 6);
            DL.AddRectFilled(p, q, U(1f * glow, 0.36f * glow, 0.02f, 1));
        }
        else if (k > 0)
            DL.AddRectFilledMultiColor(p, q with { X = x }, U(1f, 0.84f, 0.16f, 1), U(1f, 0.84f - 0.40f * k, 0.12f, 1), U(1f, 0.84f - 0.40f * k, 0.12f, 1), U(1f, 0.84f, 0.16f, 1));
    }

    // ---------- the enemy you're pointing at ----------

    private static void Info(Fighter f, string title = "Info")
    {
        var d = o + new Vector2(93 * u, 225 * u);
        Frame(o + new Vector2(95 * u, 242 * u), o + new Vector2(480 * u, 456 * u));
        Vector2 a = o + new Vector2(110 * u, 250 * u), b = o + new Vector2(466 * u, 286 * u);
        Bar(a, b, (0, None), (0.15f, new Vector4(0.16f, 0.26f, 0.60f, 0.8f)), (0.6f, new Vector4(0.36f, 0.16f, 0.62f, 0.85f)), (1, new Vector4(0.40f, 0.14f, 0.60f, 0.8f)));
        Put(o + new Vector2(136 * u, 255 * u), "HP", 26, new Look { Top = HpTop, Low = HpLow, Wide = 1.1f });
        Put(o + new Vector2(320 * u, 254 * u), f.Hp + " /", 27, new Look { Align = 1, Wide = 1.06f, Top = f.Low ? Amber : InkTop, Low = f.Low ? AmberLow : InkLow });
        Put(o + new Vector2(452 * u, 254 * u), f.MaxHp.ToString(), 27, new Look { Align = 1, Wide = 1.06f });
        Put(o + new Vector2(136 * u, 295 * u), "MP", 26, new Look { Top = MpTop, Low = MpLow, Wide = 1.1f });
        Put(o + new Vector2(452 * u, 294 * u), f.Mp.ToString(), 27, new Look { Align = 1, Wide = 1.06f });
        Gauge(o + new Vector2(114 * u, 327 * u), o + new Vector2(462 * u, 337 * u), f.Overdrive);
        // the stats this battle is using, whatever their profile says
        var n = f.Stats.InOrder;
        for (var i = 0; i < n.Length; i++)
        {
            var (left, right) = i % 2 == 0 ? (116, 262) : (278, 456);
            var y = 346 + i / 2 * 26;
            Put(o + new Vector2(left, y) * u, Labels.StatPresets[i], 19, new Look { Fit = (right - left - 20) * u, Shrink = true, Edge = 1.6f });
            Put(o + new Vector2(right, y) * u, n[i].ToString(), 20, new Look { Align = 1, Edge = 1.6f, Top = new(1f, 0.93f, 0.45f, 1), Low = new(0.95f, 0.66f, 0.16f, 1) });
        }
        Strip(d, o.X + 420 * u, title, "");
    }

    /// <summary>The spike that points at them from the side: red-backed for the other side, green for your own.</summary>
    private static void TargetCursor(Fighter f)
    {
        if (!Head(f, 0.78f, out var p)) return;
        p.X += (34 + 5 * MathF.Sin((float)ImGui.GetTime() * 6)) * u;
        var c = p + new Vector2(44 * u, 0);
        var (r, g, b) = f.Ours ? (0.20f, 0.85f, 0.25f) : (0.88f, 0.12f, 0.08f);
        for (var i = 3; i >= 1; i--) DL.AddCircleFilled(c, (13 + i * 2.2f) * u, U(r, g, b, 0.14f), 24);
        DL.AddCircleFilled(c, 14 * u, U(r, g, b, 1), 24);
        DL.AddCircleFilled(c + new Vector2(3, -4) * u, 5 * u, U(1, 1, 1, 0.35f), 16);
        Spike(p, c - new Vector2(2 * u, 0), 13 * u);
    }

    // ---------- commands ----------

    private static readonly Vector2 MenuSize = new(500, 262);

    private static unsafe Vector2 MenuSpot(Vector2 size)
    {
        var cfg = Plugin.Config.Combat;
        // every list opens in the same place, one column or two, so nothing moves out from under the cursor
        var p = L(93, 768);
        // nudged only a little from where it goes by itself, it goes there
        if (cfg.MenuX >= 0 && Vector2.Distance(new Vector2(cfg.MenuX, cfg.MenuY), p) > 45 * u) return Keep(new Vector2(cfg.MenuX, cfg.MenuY), size);
        // you need your chat box to post, so the menu sits above it when they'd overlap
        try
        {
            var chat = Plugin.Gui.GetAddonByName<AtkUnitBase>("ChatLog");
            if (chat != null && chat->IsVisible && chat->RootNode != null)
            {
                Vector2 a = o + new Vector2(chat->X, chat->Y), b = a + new Vector2(chat->RootNode->Width, chat->RootNode->Height) * chat->Scale;
                if (p.X < b.X && p.X + MenuSize.X * u > a.X && p.Y < b.Y && p.Y + size.Y > a.Y) p.Y = a.Y - size.Y - 6 * u;
            }
        }
        catch { }
        return Keep(p, size);
    }

    /// <summary>Esc: one step back through the menus. False at the first one, where there's nothing to back out of.</summary>
    public static bool Back()
    {
        if (CombatStage.Now == CombatStage.Phase.Write) CombatStage.Change();
        else if (CombatStage.Now != CombatStage.Phase.Pick) return false;
        else if (aiming != null) aiming = null;
        else if (group != "") group = "";
        else if (sub) sub = false;
        else return false;
        scroll = 0;
        Sfx.Request(Sfx.Kind.Back);
        return true;
    }

    private static Vector2 Keep(Vector2 p, Vector2 size) => new(Math.Clamp(p.X, o.X, Math.Max(o.X, o.X + screen.X - size.X)), Math.Clamp(p.Y, o.Y, Math.Max(o.Y, o.Y + screen.Y - size.Y)));

    private sealed record Line(string Label, string Right, bool Can, Action Do, Move? Move = null, Fighter? Who = null, string Help = "");

    private static void Commands(Fight fight)
    {
        var f = fight.Now;
        if (f == null) return;
        var lines = new List<Line>();
        string foot = "Commands", tab = sub ? "MAIN" : "SUB";
        var wide = false;
        Action? back = null, side = null;
        if (aiming is { } m)
        {
            foot = m.Name; tab = "BACK";
            back = () => { aiming = null; scroll = 0; };
            if (m.Area) { if (fight.Targets(f, m).FirstOrDefault() is { } all) lines.Add(new Line(AllOf(m), "", true, () => { var mv = aiming!; aiming = null; CombatStage.Pick(mv, all); }, m, all)); }
            else foreach (var t in fight.Targets(f, m)) lines.Add(new Line(m.Kind == MoveKind.Switch ? $"{t.Short}  {t.Hp} HP" : t.Short, "", true, () => { var mv = aiming!; aiming = null; CombatStage.Pick(mv, t); }, m, t));
        }
        else if (group != "")
        {
            foot = Short(group); tab = "BACK";
            back = () => { group = ""; scroll = 0; };
            // summons are names down one column, with a box above for the one you're on
            wide = group != "Summon";
            foreach (var x in f.Moves.Where(x => group == "Overdrive" ? x.Kind == MoveKind.Overdrive : GroupOf(x) == group)) lines.Add(wide ? MoveLine(fight, f, x) : MoveLine(fight, f, x) with { Label = Guests.NameOf(x.Name), Right = "" });
        }
        else if (sub)
        {
            back = () => { sub = false; scroll = 0; };
            lines.Add(MoveLine(fight, f, Move.Defend));
            if (f.Me && fight.Can(f, Move.Switch)) lines.Add(MoveLine(fight, f, Move.Switch));
            lines.Add(new Line("Escape", "", true, CombatStage.Flee, Help: "Escape from battle."));
        }
        else
        {
            // FFX's order
            lines.Add(MoveLine(fight, f, f.Moves.FirstOrDefault(x => x.Kind == MoveKind.Attack) ?? Move.Attack));
            foreach (var g in Lists.Where(g => f.Moves.Any(x => GroupOf(x) == g))) lines.Add(new Line(Short(g), "", true, () => { group = g; scroll = 0; }, Help: g switch { "White Magic" => "Cast white magic spells.", "Black Magic" => "Cast black magic spells.", "Special" => "Use special abilities.", "Item" => "Use an item.", "Summon" => "Summon an aeon.", _ => "Use skills." }));
            side = () => { sub = true; scroll = 0; };
        }
        var ods = back == null && f.Overdrive >= 1 ? f.Moves.Where(x => x.Kind == MoveKind.Overdrive).ToList() : [];
        // one goes straight to choosing who; several open a list first
        Menu(lines, foot, tab, wide, back, ods.Count == 0 ? null : ods.Count == 1 ? MoveLine(fight, f, ods[0]) : new Line("Overdrive", "", true, () => { group = "Overdrive"; scroll = 0; }, Help: "Choose an Overdrive."), side);
        if (group == "Summon" && aiming == null && pointed is { } called) Called(f, called);

        // choosing who: from the list, or by clicking them. The list wins where somebody's standing behind it
        Vector2 spot = MenuSpot(MenuSize * u), size = MenuSize * u, mouse = ImGui.GetMousePos();
        var over = mouse.X >= spot.X && mouse.Y >= spot.Y && mouse.X <= spot.X + size.X && mouse.Y <= spot.Y + size.Y;
        if (aiming != null && !over && RightClick()) { Sfx.Request(Sfx.Kind.Back); back?.Invoke(); }
        if (aiming is { } move && !over)
            foreach (var t in fight.Targets(f, move).ToList())
            {
                if (!Head(t, 0.55f, out var p)) continue;
                // as big as they look from here
                var tall = Head(t, 1, out var up) && Head(t, 0, out var down) ? Math.Clamp(Vector2.Distance(up, down), 190 * u, 560 * u) : 190 * u;
                var half = new Vector2(tall * 0.29f, tall * 0.5f);
                Area($"##battlehit{t.ObjectId}{t.Name}", p - half, half * 2, () =>
                {
                    var (click, hov) = Hit("##it", p - half, half * 2);
                    if (hov && !move.Area) pointedAt = t;
                    if (click) { Sfx.Request(Sfx.Kind.Confirm); aiming = null; CombatStage.Pick(move, move.Area ? pointedAt ?? t : t); }
                });
            }
    }

    /// <summary>Everything that opens a list, in the order FFX has them.</summary>
    private static readonly string[] Lists = ["Summon", "Skill", "Special", "White Magic", "Black Magic", "Item"];

    /// <summary>As the menu writes them.</summary>
    private static string Short(string g) => g switch { "White Magic" => "Wht Magic", "Black Magic" => "Blk Magic", _ => g };

    /// <summary>Over the list of summons: who you're pointing at, and what calling them takes.</summary>
    private static void Called(Fighter f, Move m)
    {
        var size = new Vector2(330, 104) * u;
        var at = MenuSpot(MenuSize * u) + new Vector2(100, -76) * u;
        Area("##battleaeon", at, size, () =>
        {
            Vector2 P(float x, float y) => at + new Vector2(x, y) * u;
            Vector2 a = P(4, 4), b = P(326, 100);
            DL.AddRectFilledMultiColor(a, b, U(0.20f, 0.18f, 0.30f, 0.74f), U(0.30f, 0.26f, 0.38f, 0.66f), U(0.30f, 0.26f, 0.38f, 0.66f), U(0.20f, 0.18f, 0.30f, 0.74f));
            DL.AddRect(a, b, U(0.07f, 0.07f, 0.12f, 0.95f), 0, ImDrawFlags.None, 3.4f * u);
            DL.AddRect(a, b, U(0.70f, 0.70f, 0.84f, 0.9f), 0, ImDrawFlags.None, 1.3f * u);
            Put(P(165, 14), Guests.NameOf(m.Name), 29, new Look { Align = 0.5f, Fit = 290 * u });
            Bar(P(22, 52), P(308, 84), (0, new Vector4(0.18f, 0.20f, 0.52f, 0.2f)), (0.4f, new Vector4(0.24f, 0.20f, 0.62f, 0.9f)), (1, new Vector4(0.42f, 0.16f, 0.62f, 0.9f)));
            var why = Gems.Needs(f, m) is { Length: > 0 } needs ? needs.Split(':')[0].TrimEnd('.') : f.Pet == m.Base && Gems.Stays(m.Base) ? "Already here" : "";
            if (why != "") Put(P(165, 55), why, 24, new Look { Align = 0.5f, Fit = 270 * u, Top = new(1f, 0.86f, 0.55f, 1), Low = new(0.95f, 0.70f, 0.35f, 1) });
            else
            {
                Put(P(40, 55), "MP", 25, new Look { Top = new(0.86f, 0.70f, 1f, 1), Low = new(0.66f, 0.44f, 0.94f, 1) });
                Put(P(292, 55), m.Cost > 0 ? $"{m.Cost} / {f.Mp}" : "Free", 25, new Look { Align = 1 });
            }
        }, Bare | ImGuiWindowFlags.NoInputs);
    }

    private static string GroupOf(Move m) => m.Shown switch { MoveKind.Skill => "Skill", MoveKind.Special => "Special", MoveKind.White => "White Magic", MoveKind.Black => "Black Magic", MoveKind.Item => "Item", MoveKind.Summon => "Summon", _ => "" };

    private static Line MoveLine(Fight fight, Fighter f, Move m) => new(m.Name, m.Kind == MoveKind.Item ? f.Bag.GetValueOrDefault(m.Name).ToString() : m.Cost > 0 ? m.Cost.ToString() : "", fight.Can(f, m), () =>
    {
        var who = fight.Targets(f, m).ToList();
        if (m.Kind == MoveKind.Defend) CombatStage.Pick(m, f);      // everything else asks who, even when there's only one
        else { aiming = m; pointedAt = who.FirstOrDefault(); scroll = 0; }
    }, m);

    /// <summary>Three rows at a time over a dark strip, one column wide or two, with a slim scroll bar.</summary>
    private static void Menu(List<Line> lines, string foot, string tab, bool wide, Action? back, Line? overdrive, Action? side = null)
    {
        const int most = 3;
        var cols = wide ? 2 : 1;
        var rows = (lines.Count + cols - 1) / cols;
        scroll = Math.Clamp(scroll, 0, Math.Max(0, rows - most));
        if (menuKey != foot + tab) { menuKey = foot + tab; row = 0; }
        row = Math.Clamp(row, scroll * cols, Math.Max(scroll * cols, Math.Min(lines.Count, (scroll + most) * cols) - 1));
        var size = new Vector2(wide ? 930 : MenuSize.X, MenuSize.Y) * u;
        // two columns start where the one does
        Area("##battlemenu", MenuSpot(size), size, () =>
        {
            var w = ImGui.GetWindowPos();
            Vector2 P(float x, float y) => w + new Vector2(x, y) * u;
            Line? act = null;
            var hot = overdrive != null;
            var odHover = false;
            if (overdrive != null)
            {
                // slides out over the top once it's ready
                Vector2 a = P(24, 8), b = P(330, 35);
                var (click, hov) = Hit("##bmod", a, b - a);
                Bar(P(52, 8), b, (0, new Vector4(0.80f, 0.42f, 0.22f, 0.95f)), (0.35f, new Vector4(0.45f, 0.26f, 0.18f, 0.9f)), (1, None));
                DL.AddTriangleFilled(P(24, 8), P(52, 8), P(52, 35), U(0.86f, 0.46f, 0.25f, 1));
                DL.AddLine(P(24, 8), P(52, 35), U(0.08f, 0.05f, 0.04f, 1), 2 * u);
                DL.AddLine(P(24, 8), P(260, 8), U(0.98f, 0.80f, 0.62f, 0.8f), 1.2f * u);
                var beat = hov ? 1 : 0.86f + 0.14f * MathF.Sin((float)ImGui.GetTime() * 5);
                Put(P(60, 9), "OVERDRIVE", 24, new Look { Wide = 1.22f, Lean = 0.22f, Top = new(1f, 0.92f * beat, 0.62f * beat, 1), Low = new(0.96f, 0.62f * beat, 0.20f, 1) });
                odHover = hov;
                if (hov) Hand(P(26, 21));
                if (click) act = overdrive;
            }
            // rows with nothing in them are still glass
            for (var i = lines.Count; wide && i < most * cols; i++)
            {
                Vector2 a = P(48 + i % cols * 440, 42 + i / cols * 52.5f), b = a + new Vector2(392, 46) * u;
                Bar(a, b, (0, None), (0.14f, new Vector4(0.26f, 0.29f, 0.54f, 0.38f)), (0.5f, new Vector4(0.29f, 0.28f, 0.58f, 0.46f)), (1, new Vector4(0.31f, 0.29f, 0.56f, 0.48f)));
            }
            float len = wide ? 392 : 430;
            Vector2 Spot(int i) => new(48f + i % cols * 440, 42 + (i / cols - scroll) * 52.5f + (wide ? 0 : Math.Max(0, most - rows) * 52.5f));   // two columns fill from the top, one sits on the strip
            int from = scroll * cols, to = Math.Min(lines.Count, (scroll + most) * cols);
            // the chosen row is settled before any are drawn. Found on the way down it left the hand on the old one for a frame,
            // which was a twitch every time the list moved under the mouse
            if (ImGui.IsWindowHovered())
            {
                var mouse = ImGui.GetMousePos();
                for (var i = from; i < to; i++)
                {
                    Vector2 s = Spot(i), a = P(s.X, s.Y), b = P(s.X + len, s.Y + 46);
                    if (mouse.X < a.X || mouse.Y < a.Y || mouse.X >= b.X || mouse.Y >= b.Y) continue;
                    row = i;
                    if (lines[i].Who is { } who) pointedAt = who;
                }
            }
            for (var i = from; i < to; i++)
            {
                var l = lines[i];
                var (x, y) = (Spot(i).X, Spot(i).Y);
                Vector2 a = P(x, y), b = P(x + len, y + 46);
                var (click, hov) = Hit($"##bm{i}", a, b - a);
                if (l.Who != null) { hov = l.Who == pointedAt; } else hov = row == i && !odHover;
                // dusk blue glass, fading in from the left; it warms towards the right when an Overdrive is waiting
                var end = hot ? new Vector4(0.72f, 0.60f, 0.42f, hov ? 0.70f : 0.52f) : hov ? new Vector4(0.42f, 0.18f, 0.72f, 0.86f) : new Vector4(0.31f, 0.29f, 0.56f, 0.70f);
                if (hov) Bar(a, b, (0, None), (0.10f, new Vector4(0.24f, 0.28f, 0.66f, 0.72f)), (0.5f, new Vector4(0.29f, 0.24f, 0.74f, 0.84f)), (1, end));
                else Bar(a, b, (0, None), (0.14f, new Vector4(0.26f, 0.29f, 0.54f, 0.55f)), (0.5f, new Vector4(0.29f, 0.28f, 0.58f, 0.68f)), (1, end));
                var line = Math.Max(1, 1.5f * u);
                Bar(a, b with { Y = a.Y + line }, (0, None), (0.12f, new Vector4(0.62f, 0.72f, 0.82f, 0.75f)), (1, new Vector4(0.62f, 0.66f, 0.80f, 0.7f)));
                Bar(a with { Y = b.Y - line }, b, (0, None), (0.12f, new Vector4(0.10f, 0.12f, 0.26f, 0.7f)), (1, new Vector4(0.10f, 0.10f, 0.24f, 0.7f)));
                var ink = l.Can ? new Look() : new Look { Top = new(0.60f, 0.61f, 0.64f, 1), Low = new(0.42f, 0.43f, 0.47f, 1) };
                if (wide)
                {
                    if (l.Move is { } kind) Marks.Draw(Marks.Of(kind), P(x + 34, y + 22), 13 * u);
                    Put(P(x + 52, y + 8), l.Label, 28, ink with { Fit = (len - 110) * u, Wide = 0.96f });
                    Put(P(x + len - 14, y + 8), l.Right, 28, ink with { Align = 1 });
                }
                else Put(P(x + len / 2 + 14, y + 7), l.Label, 30, ink with { Align = 0.5f, Fit = (len - 60) * u });
                if (hov)
                {
                    if (l.Who == null) { pointed = l.Move; groupHelp = l.Help; }
                    Hand(P(x + (wide ? 18 : 22), y + 23));
                }
                if (click) { if (l.Can) act = l; else Sfx.Request(Sfx.Kind.Error); }
            }
            if (odHover) { pointed = overdrive!.Move; groupHelp = overdrive.Help; }
            if (rows > most)
            {
                var sx = wide ? 443 : 482;
                Scroller(P(sx, 42), P(sx + 9, 193), scroll / (float)rows, (scroll + most) / (float)rows);
                if (ImGui.IsWindowHovered()) scroll -= (int)ImGui.GetIO().MouseWheel;
            }
            Footer(w, foot, tab, back ?? side, back == null);
            if (back != null && ImGui.IsWindowHovered() && ImGui.IsMouseClicked(ImGuiMouseButton.Right)) { Sfx.Request(Sfx.Kind.Back); back(); }
            if (act != null) { Sfx.Request(Sfx.Kind.Confirm); act.Do(); }
        });
    }

    private static Vector2? rightAt;
    private static bool rightWas;
    private static nint gameWindow;

    [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern short GetAsyncKeyState(int key);
    [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern nint GetForegroundWindow();

    private static bool RightHeld()
    {
        try
        {
            if (gameWindow == 0) { using var game = System.Diagnostics.Process.GetCurrentProcess(); gameWindow = game.MainWindowHandle; }
            return GetForegroundWindow() == gameWindow && (GetAsyncKeyState(2) & 0x8000) != 0;
        }
        catch { return false; }
    }

    /// <summary>A right click anywhere, and not the button held to turn the camera.</summary>
    private static bool RightClick()
    {
        // straight from Windows: over the game itself, clicks never get as far as a plugin's windows
        var at = ImGui.GetMousePos();
        var held = RightHeld();
        if (held && !rightWas) rightAt = at;
        rightWas = held;
        if (rightAt is not { } from || held) return false;
        rightAt = null;
        return Vector2.Distance(from, at) < 8 * u;
    }

    private static bool dragging;

    /// <summary>The strip under the commands. Drag it to move the menu; its tab goes back when there's somewhere to go back to.</summary>
    private static void Footer(Vector2 w, string name, string tab, Action? back, bool aside = false)
    {
        var dial = w + new Vector2(60, 210) * u;
        Hit("##bmdrag", w + new Vector2(30, 192) * u, new Vector2(340, 40) * u);
        // a real pull, not a click that slipped
        if (ImGui.IsItemActive() && (dragging || ImGui.IsMouseDragging(ImGuiMouseButton.Left, 18 * u)))
        {
            var cfg = Plugin.Config.Combat;
            if (!dragging) { cfg.MenuX = w.X; cfg.MenuY = w.Y; }      // from where it is now
            cfg.MenuX += ImGui.GetIO().MouseDelta.X; cfg.MenuY += ImGui.GetIO().MouseDelta.Y;
            dragging = true;
        }
        else if (dragging) { dragging = false; Plugin.Config.Save(); }
        var hov = false;
        if (back != null)
        {
            (var click, hov) = Hit("##bmback", w + new Vector2(375, 194) * u, new Vector2(118, 32) * u);
            if (click) { Sfx.Request(aside ? Sfx.Kind.Move : Sfx.Kind.Back); back(); }
        }
        Strip(dial, w.X + 470 * u, name, tab, hov);
    }

    /// <summary>Your move is chosen and waiting on your post.</summary>
    private static void Writing()
    {
        if (CombatStage.Picked is not { } m) return;
        pointed = null;
        var size = MenuSize * u;
        Area("##battlemenu", MenuSpot(size), size, () =>
        {
            var w = ImGui.GetWindowPos();
            Vector2 a = w + new Vector2(48, 147) * u, b = w + new Vector2(478, 193) * u;
            var may = CombatStage.Posting != 2 || CombatStage.Heard;
            var (go, hov) = may ? Hit("##bmgo", a, b - a) : (false, false);
            if (may) Bar(a, b, (0, None), (0.12f, new Vector4(0.24f, 0.28f, 0.62f, 0.7f)), (0.5f, new Vector4(0.29f, 0.25f, 0.70f, hov ? 0.85f : 0.68f)), (1, hov ? new Vector4(0.42f, 0.18f, 0.72f, 0.86f) : new Vector4(0.31f, 0.29f, 0.56f, 0.70f)));
            if (may) Bar(a, b with { Y = a.Y + Math.Max(1, 1.5f * u) }, (0, None), (0.12f, new Vector4(0.62f, 0.72f, 0.82f, 0.75f)), (1, new Vector4(0.62f, 0.66f, 0.80f, 0.7f)));
            Put(new Vector2((a.X + b.X) / 2 + 14 * u, a.Y + 7 * u), !may ? "Waiting for Your Post" : CombatStage.Heard ? "Go Now" : "Go Without a Post", 30, new Look { Align = 0.5f });
            if (hov) Hand(w + new Vector2(70, 170) * u);
            // the pause after your post, running down
            if (CombatStage.FiresIn is >= 0 and var left) Gauge(w + new Vector2(96, 130) * u, w + new Vector2(478, 140) * u, Math.Min(0.999f, (float)left / 3));
            Footer(w, m.Name, "BACK", CombatStage.Change);
            if (ImGui.IsWindowHovered() && ImGui.IsMouseClicked(ImGuiMouseButton.Right)) CombatStage.Change();
            if (go) { Sfx.Request(Sfx.Kind.Confirm); CombatStage.Go(); }
        });
    }

    /// <summary>Somebody's been asked to switch in. If it's you, it's up to you; if you asked, you can take it back.</summary>
    private static void Called(Fight fight, Fighter who)
    {
        var mine = who.Me;
        if (!mine && !CombatStage.CanUncall) return;
        var size = MenuSize * u;
        Area("##battlemenu", MenuSpot(size), size, () =>
        {
            var w = ImGui.GetWindowPos();
            var rows = mine ? new (string Label, Action Do)[] { ("Switch In", () => CombatStage.AnswerCall(true)), ("Stay Back", () => CombatStage.AnswerCall(false)) } : [("Never Mind", CombatStage.Uncall)];
            for (var i = 0; i < rows.Length; i++)
            {
                var y = 42 + (3 - rows.Length + i) * 52.5f;
                Vector2 a = w + new Vector2(48, y) * u, b = w + new Vector2(478, y + 46) * u;
                var (click, hov) = Hit($"##bmcall{i}", a, b - a);
                Bar(a, b, (0, None), (0.12f, new Vector4(0.24f, 0.28f, 0.62f, 0.7f)), (0.5f, new Vector4(0.29f, 0.25f, 0.70f, hov ? 0.85f : 0.68f)), (1, hov ? new Vector4(0.42f, 0.18f, 0.72f, 0.86f) : new Vector4(0.31f, 0.29f, 0.56f, 0.70f)));
                Bar(a, b with { Y = a.Y + Math.Max(1, 1.5f * u) }, (0, None), (0.12f, new Vector4(0.62f, 0.72f, 0.82f, 0.75f)), (1, new Vector4(0.62f, 0.66f, 0.80f, 0.7f)));
                Put(new Vector2((a.X + b.X) / 2 + 14 * u, a.Y + 7 * u), rows[i].Label, 30, new Look { Align = 0.5f });
                if (hov) Hand(w + new Vector2(70, y + 23) * u);
                if (click) { Sfx.Request(i == 0 && mine ? Sfx.Kind.Confirm : Sfx.Kind.Back); rows[i].Do(); }
            }
            Footer(w, mine ? $"Switch with {fight.Now?.Short}" : $"Calling {who.Short}", "", null);
        });
    }

    // ---------- since your last turn ----------

    private static readonly HashSet<int> ticked = [];

    private static void Since(Fight fight)
    {
        if (fight.Now is not { } me) return;
        var (mine, all) = fight.SinceTurn(me);
        var heard = all.Count(b => b.By != me);
        // between the turn order and your side's HP, clear of the chat; fewer when a big party's HP reaches up
        var since = all.Where(b => b.By != me).TakeLast(fight.Side(true).Count() > 3 ? 2 : 4).ToList();
        if (mine == null && since.Count == 0) return;
        if (fight.Log.Count <= 1) ticked.Clear();
        const float rh = 55;
        var size = new Vector2(460, 58 + (mine != null ? 40 : 0) + since.Count * rh + 10) * u;
        Area("##battlesince", R(1378, 516), size, () =>
        {
            var w = ImGui.GetWindowPos();
            Vector2 P(float x, float y) => w + new Vector2(x, y) * u;
            var y = 58f;
            if (mine != null)
            {
                Put(P(46, y), $"Your {mine.Move.Name}: {(mine.Also.Count > 0 ? Whole(mine, me) : mine.Result)}", 23, new Look { Fit = 400 * u, Top = mine.Outcome == Outcome.Miss ? InkTop : Amber, Low = mine.Outcome == Outcome.Miss ? InkLow : AmberLow });
                y += 38;
            }
            foreach (var b in since)
            {
                Vector2 a = P(36, y), c = P(450, y + rh - 5);
                var (click, hov) = Hit($"##bs{b.Number}", a, c - a);
                if (click && !ticked.Remove(b.Number)) ticked.Add(b.Number);
                var fade = ticked.Contains(b.Number) ? 0.5f : 1;
                Frame(a, c, hov);
                Bar(P(44, y + 26), P(442, y + rh - 10), (0, None), (0.15f, new Vector4(0.16f, 0.26f, 0.60f, 0.75f)), (0.6f, new Vector4(0.34f, 0.17f, 0.62f, 0.8f)), (1, new Vector4(0.40f, 0.14f, 0.60f, 0.75f)));
                Put(P(50, y + 3), $"{b.By.Short}: {b.Move.Name}", 22, new Look { Fit = 385 * u, Fade = fade });
                var on = b.To == me ? "you" : b.To == b.By ? "" : b.To.Short;
                var (t0, t1) = b.Outcome switch { Outcome.Heal => (HpTop, HpLow), Outcome.Miss or Outcome.Defend => (InkTop, InkLow), _ => b.To == me ? (Amber, AmberLow) : (InkTop, InkLow) };
                Put(P(64, y + 26), b.Also.Count > 0 ? Whole(b, me) : b.Result + (on != "" && b.Outcome != Outcome.Defend ? $" on {on}" : "") + (b.Down ? ", knocked out" : ""), 21, new Look { Fit = 370 * u, Top = t0, Low = t1, Fade = fade });
                if (hov && b.Post != "") ImGui.SetTooltip(b.Post);
                y += rh;
            }
            Strip(P(33, 31), P(440, 0).X, since.Count > 0 ? $"Since Your Turn ({heard})" : "Your Last Turn", "");
        });
    }

    /// <summary>What a move for a whole side did, shortly: what you took and how many others, or what it came to.</summary>
    private static string Whole(Blow b, Fighter me)
    {
        if (b.Outcome == Outcome.Defend) return b.Result + ", everyone";
        var down = b.Every.Count(x => x.Down);
        var end = down > 0 ? $", {down} KO" : "";
        var more = b.Every.Count(x => x.To != me && x.Outcome != Outcome.Miss);
        return b.Every.FirstOrDefault(x => x.To == me) is { } mine
            ? (mine.Outcome == Outcome.Miss ? "Missed you" : $"{mine.Amount} on you") + (more > 0 ? $", {more} more {(b.Outcome == Outcome.Heal ? "healed" : "hit")}" : "") + end
            : $"{b.Every.Sum(x => x.Amount)} in all, {more} of {b.Also.Count + 1} {(b.Outcome == Outcome.Heal ? "healed" : "hit")}{end}";
    }

    // ---------- over their heads ----------

    private static List<(string Text, bool Bad)> Tags(Fighter f)
    {
        var list = new List<(string, bool)>();
        if (f.Defending) list.Add(("DEF", false));
        if (f.Evasive) list.Add(("EVA", false));
        if (f.Covers || f.Covering != null) list.Add(("GRD", false));
        if (f.Tuned != 0) list.Add((Gems.Tag(f), false));
        foreach (var s in f.On.Keys) list.Add((Arts.Tag(s), Arts.Bad(s) || s == Ail.Berserk));
        return list;
    }

    /// <summary>
    /// What's on somebody, over their head, for the ones FFX shows: dots in a white bubble for Silence, Zs for Sleep, a black cloud
    /// for Darkness, green bubbles for Poison, a red glow for Berserk, and Doom's number. The others it doesn't show, so nor does
    /// this; an enemy has their letters under it instead, since they've no row of their own.
    /// </summary>
    private static void Ailments(Fight fight)
    {
        var t = (float)ImGui.GetTime();
        foreach (var f in fight.Field)
        {
            if (!f.Up || !CombatStage.HeadOf(f, out var at, out var way) || !Plugin.Gui.WorldToScreen(at, out var head) || !Head(f, 0.55f, out var mid)) continue;
            // in the world with them, so they're bigger up close; a giant's are no more than half as big again
            var m = Math.Clamp(CombatStage.HeightOf(f), 1.2f, 2.7f);
            if (!Plugin.Gui.WorldToScreen(at - new Vector3(0, m, 0), out var under)) continue;
            var tall = Math.Clamp(Vector2.Distance(head, under), 70 * u, 900 * u);
            // Darkness hangs in front of the face, so which side it's on goes by which way they look
            if (!Plugin.Gui.WorldToScreen(at + way * m * 0.16f, out var face)) face = head;
            Ailing(f, head, face, mid, tall, t);
        }
    }

    public static void Ailing(Fighter f, Vector2 head, Vector2 face, Vector2 mid, float tall, float t)
    {
        // measured off FFX against how tall whoever has it is standing
        Vector2 By(float x, float y) => head + new Vector2(x, y) * tall;
        void Glow(Vector2 at, float r, Vector4 col, int steps = 6)
        {
            for (var i = steps; i > 0; i--) DL.AddCircleFilled(at, r * i / steps, U(A(col, col.W * 1.7f / steps)), 24);
        }
        if (f.Has(Ail.Regen))
            for (var i = 0; i < 4; i++)
            {
                // a violet glint here and there about them, down to the ground, drawn out thin sideways; one or two at a time
                var k = (t * 0.7f + i * 0.29f) % 1 / 0.6f;
                if (k >= 1) continue;
                var turn = MathF.Floor(t * 0.7f + i * 0.29f);
                var at = mid + new Vector2(MathF.Sin(i * 2.1f + turn * 1.7f) * 0.30f, MathF.Cos(i * 3.3f + turn * 2.9f) * 0.46f) * tall;
                var on = MathF.Sin(k * MathF.PI);
                Glow(at, 0.055f * tall * on, new Vector4(0.86f, 0.42f, 1f, 0.34f * on));
                Ray(at, new Vector2(0.13f * tall * on, 0), 0.0045f * tall, new Vector4(0.95f, 0.55f, 1f, 0.85f * on));
                Ray(at, new Vector2(0, 0.075f * tall * on), 0.0045f * tall, new Vector4(0.95f, 0.55f, 1f, 0.75f * on));
                DL.AddCircleFilled(at, 0.010f * tall * on, U(new Vector4(1f, 0.90f, 1f, on)), 12);
            }
        if (f.Has(Ail.Nul))
        {
            // a ball of light going round them at the waist with its own trail behind it, as FFX's Nul spells have
            for (var i = 7; i >= 0; i--)
            {
                var (y, x) = MathF.SinCos(t * 2.2f - i * 0.13f);
                var at = mid + new Vector2(x * 0.30f, 0.02f + y * 0.07f) * tall;
                var near = (0.80f + 0.20f * y) * (1 - i / 8f);
                Glow(at, (0.085f - i * 0.006f) * tall, new Vector4(0.36f, 0.80f, 1f, 0.42f * near));
                if (i == 0) Glow(at, 0.034f * tall, new Vector4(0.90f, 0.98f, 1f, 0.95f * near));
            }
        }
        if (f.Has(Ail.Poison))
        {
            // a green blob on top of the head that bursts into a ring of eight drops, which opens out and thins away
            var k = t * 0.8f % 1 * 1.15f;
            var c = By(0, -0.135f);
            if (k < 0.17f)
            {
                var on = Math.Min(1, k / 0.07f);
                Glow(c, 0.045f * tall, new Vector4(0.10f, 0.85f, 0.35f, 0.50f * on));
                DL.AddCircleFilled(c, 0.022f * tall, U(new Vector4(0.24f, 0.92f, 0.45f, 0.95f * on)), 18);
                DL.AddCircleFilled(c - new Vector2(0.004f, 0.005f) * tall, 0.010f * tall, U(new Vector4(0.70f, 1f, 0.78f, 0.95f * on)), 12);
            }
            else if (k < 1)
            {
                var open = (k - 0.17f) / 0.83f;
                var on = Math.Clamp((1 - open) * 1.7f, 0, 1);
                var ring = (0.040f + 0.056f * open) * tall;
                for (var i = 0; i < 8; i++)
                {
                    var (s, x) = MathF.SinCos(i * MathF.PI / 4 + 0.39f);
                    var at = c + new Vector2(x, s) * ring;
                    var r = (0.0170f - 0.0060f * open) * tall;
                    Glow(at, r * 2, new Vector4(0.10f, 0.85f, 0.35f, 0.34f * on));
                    DL.AddCircleFilled(at, r, U(new Vector4(0.20f, 0.90f, 0.42f, 0.92f * on)), 16);
                    DL.AddCircleFilled(at - new Vector2(0.2f, 0.25f) * r, r * 0.42f, U(new Vector4(0.66f, 1f, 0.74f, 0.90f * on)), 12);
                }
            }
            for (var i = 0; i < 6; i++)
            {
                var g = (t * 0.6f + i * 0.167f) % 1;
                var at = By(0.02f + 0.15f * g + 0.02f * MathF.Sin(i * 2.4f), -0.10f - 0.09f * MathF.Sin(g * 2.6f) + 0.045f * MathF.Sin(i * 1.9f));
                var r = (0.007f + i % 3 * 0.003f) * tall;
                Glow(at, r * 2, new Vector4(0.10f, 0.85f, 0.35f, 0.25f * MathF.Sin(g * MathF.PI)));
                DL.AddCircleFilled(at, r, U(new Vector4(0.28f, 0.92f, 0.46f, 0.70f * MathF.Sin(g * MathF.PI))), 12);
            }
        }
        if (f.Has(Ail.Darkness))
        {
            // one soft black smudge over the eyes, thick in the middle and gone by the edge, never quite still
            for (var i = 0; i < 7; i++)
            {
                var at = face + new Vector2(MathF.Sin(i * 2.4f + t * 0.9f) * 0.022f, MathF.Cos(i * 1.7f + t * 0.7f) * 0.030f) * tall;
                Glow(at, (0.105f + 0.018f * MathF.Sin(i * 1.3f + t * 1.4f)) * tall, new Vector4(0.01f, 0.01f, 0.02f, 0.34f), 9);
            }
        }
        if (f.Has(Ail.Silence))
        {
            // level with the head and to its right: a white bubble with soft edges, no tail, three small dots coming one by one
            var c = By(0.30f, 0.01f);
            var k = tall * 0.0043f;
            Bubble(4.0f, 0.12f); Bubble(2.4f, 0.28f); Bubble(1.0f, 0.55f); Bubble(0, 1);
            for (var i = 0; i < 3; i++)
            {
                var on = Math.Clamp(t * 2.2f % 4.4f - i, 0, 1);
                for (var r = 4; r >= 1; r--) DL.AddCircleFilled(c + new Vector2((i - 1) * 12.5f, 0) * k, r * 1.05f * k, U(new Vector4(0.05f, 0.05f, 0.07f, on * (r == 1 ? 0.80f : 0.30f))), 14);
            }
            void Bubble(float more, float a)
            {
                // squarer than an oval, rounder than a box
                Vector2 At(int i)
                {
                    var (y, x) = MathF.SinCos(i * MathF.Tau / 40);
                    return c + new Vector2(MathF.Sign(x) * MathF.Pow(MathF.Abs(x), 0.68f) * (22 + more), MathF.Sign(y) * MathF.Pow(MathF.Abs(y), 0.68f) * (14 + more)) * k;
                }
                // in one piece: put together from slices, the join between each two showed as a faint line
                for (var i = 0; i < 40; i++) DL.PathLineTo(At(i));
                DL.PathFillConvex(U(new Vector4(1, 1, 1, a)));
            }
        }
        if (f.Has(Ail.Sleep))
        {
            // a big Z and a smaller one going up to the left, with three dots between them and the head
            var k = MathF.Sin(t * 1.8f) * 0.010f;
            Zed(By(-0.47f, -0.12f + k), 0.115f * tall, 0.135f * tall);
            Zed(By(-0.345f, -0.035f + k * 0.7f), 0.090f * tall, 0.105f * tall);
            for (var i = 0; i < 3; i++)
            {
                var at = By(-0.325f + i * 0.050f, 0.070f + i * 0.026f + k * 0.4f);
                Glow(at, 0.022f * tall, new Vector4(1, 1, 1, 0.22f));
                DL.AddCircleFilled(at, (0.0125f - i * 0.0015f) * tall, U(White), 14);
            }
            void Zed(Vector2 at, float w, float h)
            {
                // two bars and a slant, the bars heavier than the slant, leaning a little
                foreach (var (more, a) in new[] { (0.012f * tall, 0.16f), (0.006f * tall, 0.30f), (0f, 1f) })
                {
                    var col = U(new Vector4(1, 1, 1, a));
                    float x = w / 2 + more, y = h / 2 + more, bar = h * 0.24f + more * 2, lean = w * 0.06f;
                    Vector2 P(float px, float py) => at + new Vector2(px - lean * py / (h / 2), py);
                    DL.AddQuadFilled(P(-x, -y), P(x, -y), P(x, -y + bar), P(-x, -y + bar), col);
                    DL.AddQuadFilled(P(-x, y - bar), P(x, y - bar), P(x, y), P(-x, y), col);
                    DL.AddQuadFilled(P(x - w * 0.36f, -y + bar), P(x, -y + bar), P(-x + w * 0.36f, y - bar), P(-x, y - bar), col);
                }
            }
        }
        var p = By(0, -0.10f);
        if (f.On.TryGetValue(Ail.Doom, out var left)) Put(By(0, -0.29f), left.ToString(), Math.Clamp(tall * 0.17f / u, 26, 60), new Look { Align = 0.5f, Edge = 2.6f, Top = new(1f, 0.76f, 0.76f, 1), Low = new(0.94f, 0.42f, 0.44f, 1) });
        if (f.Ours) return;
        var tags = Tags(f);
        for (var i = 0; i < tags.Count; i++)
            Put(p + new Vector2((i - (tags.Count - 1) / 2f) * 38, f.Has(Ail.Doom) || f.Has(Ail.Sleep) ? -72 : -44) * u, tags[i].Text, 16, new Look { Align = 0.5f, Edge = 1.6f, Top = tags[i].Bad ? new(1f, 0.72f, 0.62f, 1) : Aqua, Low = tags[i].Bad ? new(0.92f, 0.36f, 0.30f, 1) : new(0.3f, 0.6f, 0.8f, 1) });
    }

    private static bool Head(Fighter f, float part, out Vector2 at)
    {
        at = default;
        return CombatStage.At(f) is { } p && Plugin.Gui.WorldToScreen(p + new Vector3(0, CombatStage.HeightOf(f) * part, 0), out at);
    }

    private static void Numbers()
    {
        foreach (var n in CombatStage.Pops)
            if ((n.Kind is Outcome.Hit or Outcome.Graze or Outcome.Critical) && Head(n.On, 0.55f, out var hit))
            {
                // as big as they look from here
                var tall = Head(n.On, 1, out var top) && Head(n.On, 0, out var foot) ? Math.Clamp(Vector2.Distance(top, foot), 90 * u, 700 * u) : 260 * u;
                if (n.Ward is { } ward && Head(n.On, 0.5f, out var body)) Warded(body, tall, ward, (float)(DateTime.UtcNow - n.At).TotalSeconds);
                // blows after the first land in different places
                hit += new Vector2(MathF.Sin(n.Index * 2.4f) * 0.11f, MathF.Cos(n.Index * 1.7f) * 0.10f - 0.04f) * (n.Index == 0 ? 0 : tall);
                Strike(hit, tall, n.Kind, n.Overkill, (float)(DateTime.UtcNow - n.At).TotalSeconds, n.At.Millisecond + n.Index * 331, !n.Spell);
            }
        foreach (var n in CombatStage.Pops)
            if (n.Text != "" && Head(n.On, 0.62f, out var p)) Number(p + new Vector2((n.Index - (n.Count - 1) / 2f) * 96, n.Index % 2 * -26) * u, n.Text, n.Kind, n.Overkill, (float)(DateTime.UtcNow - n.At).TotalSeconds);
    }

    /// <summary>A line of light through a point, thickest there and tapering off both ways.</summary>
    private static void Ray(Vector2 c, Vector2 d, float w, Vector4 col)
    {
        if (d.Length() < 1) return;
        var side = Vector2.Normalize(new Vector2(-d.Y, d.X)) * w;
        DL.AddQuadFilled(c - d, c + side, c + d, c - side, U(col));
        DL.AddQuadFilled(c - d * 0.7f, c + side * 2.6f, c + d * 0.7f, c - side * 2.6f, U(A(col, col.W * 0.25f)));
    }

    /// <summary>What's just come over somebody, seen arriving.</summary>
    private static void Arriving()
    {
        foreach (var m in CombatStage.Marks)
        {
            if (!Head(m.On, 0.5f, out var c)) continue;
            var tall = Head(m.On, 1, out var top) && Head(m.On, 0, out var foot) ? Math.Clamp(Vector2.Distance(top, foot), 90 * u, 700 * u) : 260 * u;
            Arrive(c, tall, m.What, (float)(DateTime.UtcNow - m.At).TotalSeconds);
        }
    }

    /// <summary>
    /// How each one comes, as FFX has it: Haste is orange rings and a racing clock face, Slow a yellow one winding down, Shell an
    /// orange cage closing round them, Protect blue hexagons edged in gold, Regen pink light rising, a break a burst in its own
    /// colour, being provoked a puff of steam. Nothing at all is somebody turned to stone going to pieces.
    /// </summary>
    public static void Arrive(Vector2 c, float tall, Ail? what, float t)
    {
        var r = tall * 0.56f;
        float K(float life) => t >= life ? 0 : Math.Min(1, t / 0.15f) * Math.Min(1, (life - t) / 0.35f);
        switch (what)
        {
            case null:
            {
                if (t > 1.1f) return;
                var white = Math.Clamp(1 - t / 0.25f, 0, 1);
                for (var i = 5; i > 0; i--) DL.AddCircleFilled(c, r * 0.24f * i, U(new Vector4(0.95f, 0.95f, 0.97f, 0.24f * white)), 40);
                var rng = new Random(4711);
                float Next() => (float)rng.NextDouble();
                for (var i = 0; i < 46; i++)
                {
                    // from all over the body, thrown a little way and falling to the ground
                    var from = new Vector2((Next() - 0.5f) * r * 0.8f, (Next() - 0.5f) * tall * 0.9f);
                    var v = new Vector2(from.X * 2.6f + (Next() - 0.5f) * r, -r * (0.2f + 0.9f * Next()));
                    var at = c + from + v * t + new Vector2(0, 3.4f * r * t * t);
                    var ground = c.Y + tall * 0.5f;
                    if (at.Y > ground) at.Y = ground;
                    var size = tall * (0.018f + 0.045f * Next());
                    float turn = Next() * 6 + t * (Next() - 0.5f) * 14, shade = 0.42f + 0.42f * Next(), fade = Math.Clamp((1.1f - t) / 0.4f, 0, 1);
                    Vector2 P(float a, float s) => at + new Vector2(MathF.Cos(turn + a), MathF.Sin(turn + a)) * size * s;
                    DL.AddQuadFilled(P(0, 1), P(1.4f, 0.7f), P(2.9f, 1.1f), P(4.6f, 0.8f), U(new Vector4(shade, shade, shade * 1.03f, fade)));
                    DL.AddTriangleFilled(P(0, 1), P(1.4f, 0.7f), P(2.9f, 1.1f), U(new Vector4(shade * 1.25f, shade * 1.25f, shade * 1.28f, 0.7f * fade)));
                }
                return;
            }
            case Ail.Haste or Ail.Slow:
            {
                var fast = what == Ail.Haste;
                var k = K(1.35f);
                if (k <= 0) return;
                var gold = fast ? new Vector4(1f, 0.58f, 0.16f, 1) : new Vector4(0.98f, 0.92f, 0.22f, 1);
                var face = r * (fast ? 0.86f + 0.10f * t : 1.0f - 0.14f * t);
                for (var i = 4; i > 0; i--) DL.AddCircleFilled(c, face * 0.24f * i, U(A(gold, 0.055f * k)), 40);
                Hoop(c, face, face, 0, gold, k);
                Hoop(c, face * 0.80f, face * 0.80f, 0, gold, 0.6f * k);
                for (var i = 0; i < 12; i++)
                {
                    var (s, x) = MathF.SinCos(i * MathF.PI / 6 + (fast ? t * 1.6f : -t * 0.25f));
                    var d = new Vector2(x, s);
                    DL.AddLine(c + d * face * 0.82f, c + d * face * (i % 3 == 0 ? 0.62f : 0.73f), U(A(gold, 0.9f * k)), (i % 3 == 0 ? 4 : 2.4f) * u);
                }
                Hand(fast ? t * 13 : t * (1.5f - t * 0.5f), 0.70f);
                Hand(fast ? t * 2.2f : t * 0.25f, 0.46f);
                // a pair of rings lying round them, one each way
                if (fast) { Hoop(c, r * 1.25f, r * 0.30f, 0.14f, gold, 0.9f * k); Hoop(c, r * 1.12f, r * 0.24f, -0.12f, gold, 0.6f * k); }
                return;
                void Hand(float a, float len) => DL.AddLine(c, c + new Vector2(MathF.Sin(a), -MathF.Cos(a)) * face * len, U(A(Vector4.Lerp(gold, White, 0.5f), k)), 4.5f * u);
            }
            case Ail.Shell:
            {
                var k = K(1.2f);
                if (k <= 0) return;
                var hot = new Vector4(1f, 0.42f, 0.16f, 1);
                // ribs coming down from over the head and up from under the feet, nearly meeting
                var reach = 1.30f * Math.Min(1, t / 0.45f);
                for (var i = 0; i < 9; i++)
                {
                    var side = MathF.Sin((i - 4) / 4.6f * MathF.PI / 2);
                    foreach (var end in new[] { -1, 1 })
                    {
                        var was = c + new Vector2(0, end * r);
                        for (var n = 1; n <= 9; n++)
                        {
                            var (s, x) = MathF.SinCos(n / 9f * reach);
                            var at = c + new Vector2(side * s * r * 0.92f, end * x * r);
                            var a = k * (1 - 0.55f * n / 9f);
                            DL.AddLine(was, at, U(A(hot, 0.30f * a)), 10 * u);
                            DL.AddLine(was, at, U(A(Vector4.Lerp(hot, new Vector4(1f, 0.85f, 0.5f, 1), 0.45f), 0.95f * a)), 3.4f * u);
                            was = at;
                        }
                    }
                }
                return;
            }
            case Ail.Protect:
            {
                var k = K(1.2f);
                if (k <= 0) return;
                var size = r * 0.27f * (1 + 0.06f * t);
                float wide = size * MathF.Sqrt(3), high = size * 1.5f;
                for (var row = -4; row <= 4; row++)
                    for (var col = -4; col <= 4; col++)
                    {
                        var at = new Vector2((col + (row & 1) * 0.5f) * wide, row * high);
                        var far = at.Length() / r;
                        if (far > 1.0f) continue;
                        var a = k * Math.Clamp((t - (1 - far) * 0.2f) / 0.1f, 0, 1);
                        for (var i = 0; i < 6; i++) DL.PathLineTo(Corner(i));
                        DL.PathFillConvex(U(new Vector4(0.34f, 0.58f, 0.92f, 0.34f * a)));
                        for (var i = 0; i < 6; i++)
                        {
                            Vector2 p = Corner(i), q = Corner(i + 1);
                            DL.AddLine(p, q, U(new Vector4(0.98f, 0.72f, 0.20f, 0.9f * a)), 2.8f * u);
                        }
                        Vector2 Corner(int i) { var (s, x) = MathF.SinCos(MathF.PI / 6 + i * MathF.PI / 3); return c + at + new Vector2(x, s) * size * 0.98f; }
                    }
                Hoop(c, r * 1.12f, r * 1.12f, 0, new Vector4(0.62f, 0.88f, 1f, 1), 0.8f * k);
                return;
            }
            case Ail.Regen:
            {
                var k = K(1.2f);
                if (k <= 0) return;
                var pink = new Vector4(1f, 0.72f, 0.90f, 1);
                var foot = c.Y + tall * 0.5f;
                for (var i = 0; i < 26; i++)
                {
                    var x = c.X + MathF.Sin(i * 2.4f) * r * 0.42f;
                    var up = (t * (1.1f + i % 5 * 0.16f) + i * 0.13f) % 1;
                    var len = tall * (0.30f + i % 4 * 0.10f);
                    var y = foot - up * tall * 1.15f;
                    var w = (2 + i % 3 * 2.2f) * u;
                    uint none = U(A(pink, 0)), lit = U(A(Vector4.Lerp(pink, White, 0.4f), 0.60f * k * (1 - up * 0.6f)));
                    DL.AddRectFilledMultiColor(new Vector2(x - w, y - len), new Vector2(x + w, y), none, none, lit, lit);
                    DL.AddRectFilledMultiColor(new Vector2(x - w, y), new Vector2(x + w, y + len * 0.35f), lit, lit, none, none);
                }
                var ring = Math.Clamp((t - 0.35f) / 0.45f, 0, 1);
                if (ring is > 0 and < 1) DL.AddCircle(c + new Vector2(0, tall * 0.08f), r * (0.35f + 0.55f * ring), U(A(pink, 0.8f * (1 - ring))), 56, (1 - ring) * 9 * u + 1);
                return;
            }
            case Ail.PowerBreak or Ail.MagicBreak or Ail.ArmorBreak or Ail.MentalBreak:
            {
                if (t > 0.75f) return;
                var x = t / 0.75f;
                var fade = MathF.Pow(1 - x, 1.4f);
                var col = what switch { Ail.PowerBreak => new Vector4(1f, 0.48f, 0.18f, 1), Ail.MagicBreak => new Vector4(0.70f, 0.38f, 1f, 1), Ail.MentalBreak => new Vector4(0.36f, 0.95f, 0.86f, 1), _ => new Vector4(0.36f, 0.62f, 1f, 1) };
                var grown = r * (0.45f + 0.75f * MathF.Pow(x, 0.45f));
                for (var i = 5; i > 0; i--) DL.AddCircleFilled(c, grown * 0.2f * i, U(A(Vector4.Lerp(col, White, 0.55f), 0.13f * fade)), 48);
                DL.AddCircle(c, grown, U(A(col, 0.45f * fade)), 64, r * 0.16f);
                DL.AddCircle(c, grown, U(A(Vector4.Lerp(col, White, 0.6f), 0.9f * fade)), 64, r * 0.035f);
                for (var i = 0; i < 14; i++)
                {
                    var (s, k) = MathF.SinCos(i * 0.4488f + i % 3 * 0.2f);
                    var d = new Vector2(k, s);
                    DL.AddLine(c + d * grown * 0.75f, c + d * grown * (1.05f + i % 3 * 0.12f), U(A(Vector4.Lerp(col, White, 0.5f), 0.8f * fade)), 2.6f * u);
                }
                return;
            }
            case Ail.Provoke:
            {
                // steam off the top of the head
                var from = c - new Vector2(0, tall * 0.46f);
                for (var i = 0; i < 16; i++)
                {
                    var age = t - i * 0.075f;
                    if (age is <= 0 or >= 1.0f) continue;
                    var at = from + new Vector2(MathF.Sin(i * 2.7f) * r * (0.10f + 0.30f * age), -age * r * 0.85f);
                    for (var n = 3; n > 0; n--) DL.AddCircleFilled(at, r * (0.05f + 0.16f * age) * n / 2.4f, U(new Vector4(0.96f, 0.96f, 0.98f, 0.17f * MathF.Sin(age * MathF.PI))), 18);
                }
                return;
            }
        }
    }

    /// <summary>A glowing ring, round or lying down.</summary>
    private static void Hoop(Vector2 c, float wide, float high, float lean, Vector4 col, float a)
    {
        var (s, k) = MathF.SinCos(lean);
        Vector2 At(int i) { var (y, x) = MathF.SinCos(i * MathF.Tau / 56); return c + new Vector2(x * wide * k - y * high * s, x * wide * s + y * high * k); }
        for (var i = 0; i < 56; i++)
        {
            Vector2 p = At(i), q = At(i + 1);
            DL.AddLine(p, q, U(A(col, 0.28f * a)), 9 * u);
            DL.AddLine(p, q, U(A(Vector4.Lerp(col, White, 0.45f), 0.9f * a)), 2.6f * u);
        }
    }

    /// <summary>
    /// What was protecting them, seen as the blow meets it, as in FFX: Protect is blue hexagons over the body, Shell a bubble of
    /// gold rings, a barrier a pale sphere.
    /// </summary>
    public static void Warded(Vector2 c, float tall, Ail by, float t)
    {
        const float life = 0.7f;
        if (t >= life) return;
        var fade = MathF.Pow(1 - t / life, 1.3f);
        var r = tall * 0.56f;
        if (by == Ail.Protect)
        {
            var s = r * 0.235f;
            float wide = s * MathF.Sqrt(3), high = s * 1.5f;
            for (var row = -5; row <= 5; row++)
                for (var col = -5; col <= 5; col++)
                {
                    var at = new Vector2((col + (row & 1) * 0.5f) * wide, row * high);
                    var far = MathF.Sqrt(at.X * at.X * 1.9f + at.Y * at.Y) / r;
                    if (far > 1.02f) continue;
                    // it spreads from the middle, a little unevenly
                    var lit = Math.Clamp((t - far * 0.10f) / 0.05f, 0, 1) * (0.75f + 0.25f * MathF.Sin(row * 2.3f + col * 4.1f + t * 9));
                    var a = fade * lit * (1.05f - far * 0.45f);
                    Hex(c + at, s * 0.95f, 0.62f * a, true);
                    Hex(c + at, s * 0.95f, 0.95f * a, false);
                }
            return;
        }
        if (by == Ail.Shell)
        {
            // a golden shell standing on the ground around them: orange down the sides and near white over the top, thinner ones
            // inside it, a clear bubble riding a little above, and the spell burning out against it by the head
            var big = r * 1.18f * (0.86f + 0.14f * Math.Min(1, t / 0.10f));
            var mid = new Vector2(c.X, c.Y + tall * 0.5f - big * 1.02f);
            Vector4 deep = new(1f, 0.55f, 0.12f, 1), pale = new(1f, 0.95f, 0.62f, 1);
            for (var i = 6; i >= 1; i--) DL.AddCircleFilled(mid, big * 0.155f * i, U(A(new Vector4(1f, 0.78f, 0.30f, 1), 0.055f * fade)), 48);
            Shell(1.00f, 1f, 0.105f); Shell(0.88f, 0.55f, 0.050f); Shell(0.79f, 0.40f, 0.032f);
            DL.AddCircleFilled(mid - new Vector2(0, big * 0.17f), big * 1.08f, U(new Vector4(1f, 1f, 0.92f, 0.05f * fade)), 64);
            DL.AddCircle(mid - new Vector2(0, big * 0.17f), big * 1.08f, U(new Vector4(1f, 1f, 0.92f, 0.28f * fade)), 64, 2.2f * u);
            var hot = mid - new Vector2(0, big * 0.36f);
            var flare = MathF.Pow(1 - t / life, 2) * Math.Min(1, t / 0.04f);
            for (var i = 9; i >= 1; i--) DL.AddCircleFilled(hot, big * 0.075f * i, U(new Vector4(1f, 0.93f - i * 0.02f, 0.80f - i * 0.045f, 0.34f * flare)), 40);
            for (var i = 0; i < 10; i++)
            {
                var (s, x) = MathF.SinCos(i * 2.4f);
                var at = hot + new Vector2(x, s * 0.7f - 0.2f) * big * (0.30f + 0.55f * t + i % 3 * 0.10f);
                DL.AddCircleFilled(at, big * 0.016f * (1 + i % 2), U(new Vector4(1f, 0.97f, 0.80f, 0.9f * flare)), 10);
            }
            return;
            void Shell(float size, float a, float thick)
            {
                // soft at both edges and nearly white down the middle of the band
                foreach (var (half, lit, white) in new[] { (1.00f, 0.16f, 0f), (0.72f, 0.24f, 0.1f), (0.45f, 0.38f, 0.3f), (0.20f, 0.70f, 0.65f) })
                    for (var i = 0; i < 72; i++)
                    {
                        Vector2 At(int n, float side) { var (y, x) = MathF.SinCos(n * MathF.Tau / 72); return mid + new Vector2(x * 0.97f, y) * big * (size + thick * half * side); }
                        var top = Math.Clamp(0.5f - MathF.Sin(i * MathF.Tau / 72) * 0.6f, 0, 1);      // paler toward the top
                        DL.AddQuadFilled(At(i, -1), At(i + 1, -1), At(i + 1, 1), At(i, 1), U(A(Vector4.Lerp(Vector4.Lerp(deep, pale, top), White, white), lit * a * fade)));
                    }
            }
        }
        var tone = new Vector4(0.72f, 0.92f, 1f, 1);
        var grow = 0.82f + 0.18f * Math.Min(1, t / 0.12f);
        for (var i = 6; i >= 1; i--) DL.AddCircleFilled(c, r * grow * 0.15f * i, U(A(Vector4.Lerp(tone, White, 0.25f), 0.06f * fade)), 48);
        DL.AddCircle(c, r * grow * 0.94f, U(A(tone, 0.30f * fade)), 64, r * 0.085f);
        DL.AddCircle(c, r * grow * 0.94f, U(A(Vector4.Lerp(tone, White, 0.55f), 0.85f * fade)), 64, r * 0.028f);
        DL.AddCircle(c, r * grow * 1.10f, U(A(Vector4.Lerp(tone, White, 0.6f), 0.35f * fade)), 64, 2 * u);

        void Hex(Vector2 at, float size, float a, bool full)
        {
            if (full)
            {
                for (var i = 0; i < 6; i++) DL.PathLineTo(Corner(i));
                DL.PathFillConvex(U(new Vector4(0.10f, 0.52f, 1f, a)));
                return;
            }
            for (var i = 0; i < 6; i++)
            {
                Vector2 p = Corner(i), q = Corner(i + 1);
                DL.AddLine(p, q, U(new Vector4(0.55f, 0.88f, 1f, a)), 2.2f * u);
            }
            Vector2 Corner(int i) { var (y, x) = MathF.SinCos(MathF.PI / 6 + i * MathF.PI / 3); return at + new Vector2(x, y) * size; }
        }
    }

    /// <summary>
    /// The blow landing: a cut of light across them, a burst behind it and sparks thrown off. A graze is a thin nick; a critical
    /// is two crossing cuts in gold.
    /// </summary>
    public static void Strike(Vector2 c, float tall, Outcome kind, bool over, float t, int seed, bool blade = true)
    {
        const float life = 0.42f;
        if (t >= life) return;
        var big = kind == Outcome.Critical || over;
        var r = tall * (kind == Outcome.Graze ? 0.26f : big ? 0.62f : 0.46f);
        var warm = big ? new Vector4(1f, 0.80f, 0.36f, 1) : new Vector4(0.62f, 0.84f, 1f, 1);
        var rng = new Random(seed);
        var lean = -0.75f + (float)rng.NextDouble() * 0.5f;

        // a soft flash, then long spikes that shrink back
        var flash = Math.Clamp(1 - t / 0.14f, 0, 1);
        for (var i = 5; i >= 1; i--) DL.AddCircleFilled(c, r * (0.14f + 0.11f * i) * (0.7f + t * 2), U(A(warm, 0.13f * flash)), 40);
        if (kind != Outcome.Graze)
        {
            var spike = Math.Clamp(1 - t / 0.24f, 0, 1);
            for (var i = 0; i < (big ? 14 : 10) && spike > 0; i++)
            {
                var (s, k) = MathF.SinCos((float)rng.NextDouble() * MathF.Tau);
                var d = new Vector2(k, s);
                var n = new Vector2(-s, k) * r * 0.035f * spike;
                var len = r * (0.45f + 0.75f * (float)rng.NextDouble()) * (0.6f + Math.Min(1, t / 0.06f) * 0.4f);
                DL.AddTriangleFilled(c + n, c - n, c + d * len, U(A(Vector4.Lerp(warm, White, 0.45f), 0.85f * spike)));
            }
            var ring = t / 0.3f;
            if (ring < 1) DL.AddCircle(c, r * (0.25f + 0.85f * ring), U(A(warm, 0.55f * (1 - ring))), 48, (1 - ring) * 7 * u + 1);
        }

        if (blade) Cut(lean);
        if (blade && big) Cut(lean + 1.45f);

        // sparks: thrown out, then falling
        for (var i = 0; i < (kind == Outcome.Graze ? 7 : big ? 26 : 16); i++)
        {
            var a = (float)rng.NextDouble() * MathF.Tau;
            var v = r * (1.2f + 2.6f * (float)rng.NextDouble());
            Vector2 At(float x) => c + new Vector2(MathF.Cos(a) * v * x, MathF.Sin(a) * v * x + 3.2f * r * x * x);
            var fade = 1 - t / life;
            DL.AddLine(At(Math.Max(0, t - 0.035f)), At(t), U(A(i % 3 == 0 ? White : new Vector4(1f, 0.82f, 0.45f, 1), fade)), (2.6f * fade + 0.6f) * u);
        }

        void Cut(float angle)
        {
            // sweeps across in a few frames, then thins to nothing
            var grow = Math.Min(1, t / 0.07f);
            var thin = t < 0.07f ? 1 : Math.Clamp(1 - (t - 0.07f) / 0.22f, 0, 1);
            if (thin <= 0) return;
            var (s, k) = MathF.SinCos(angle);
            var d = new Vector2(k, s);
            var n = new Vector2(-s, k);
            Vector2 from = c - d * r * 1.25f, to = from + d * r * 2.5f * grow;
            Blade(r * 0.17f * thin, A(warm, 0.5f * thin));
            Blade(r * 0.10f * thin, A(Vector4.Lerp(warm, White, 0.6f), 0.85f * thin));
            Blade(r * 0.045f * thin, A(White, thin));
            void Blade(float half, Vector4 col)
            {
                // a crescent: pointed ends, bowed to one side
                const int steps = 14;
                for (var i = 0; i < steps; i++)
                {
                    float p0 = i / (float)steps, p1 = (i + 1) / (float)steps;
                    float w0 = MathF.Sin(p0 * MathF.PI) * half, w1 = MathF.Sin(p1 * MathF.PI) * half;
                    Vector2 q0 = Vector2.Lerp(from, to, p0) + n * MathF.Sin(p0 * MathF.PI) * r * 0.16f, q1 = Vector2.Lerp(from, to, p1) + n * MathF.Sin(p1 * MathF.PI) * r * 0.16f;
                    DL.AddQuadFilled(q0 - n * w0, q1 - n * w1, q1 + n * w1, q0 + n * w0, U(col));
                }
            }
        }
    }

    /// <summary>
    /// A number the way the game shows one: digits land one at a time from the right, each with a hop, hold for about a second,
    /// then go. Overkill rises out from behind it in orange.
    /// </summary>
    public static void Number(Vector2 p, string text, Outcome kind, bool over, float t)
    {
        const float hold = 1.05f, gone = 0.15f;
        var fade = t < hold ? 1 : 1 - (t - hold) / gone;
        if (fade <= 0) return;
        var px = kind == Outcome.Miss ? 50f : 60f;
        if (over && t < 1.0f)
        {
            var k = Math.Min(1, t / 0.16f);
            Put(new Vector2(p.X, p.Y - (px * 0.55f + 46 * k) * u), "OVERKILL", 40 * (0.7f + 0.3f * k), new Look
                { Align = 0.5f, Big = true, Wide = 1.15f, Lean = 0.16f, Edge = 3, Top = new(1f, 0.86f, 0.36f, 1), Low = new(1f, 0.45f, 0.04f, 1), Fade = t < 0.75f ? 1 : 1 - (t - 0.75f) / 0.25f });
        }
        float full;
        using (Use(Big))
        {
            ImGui.SetWindowFontScale(1);
            ImGui.SetWindowFontScale(px * u / Math.Max(1, ImGui.GetFontSize()));
            full = Measure(text).X;
            ImGui.SetWindowFontScale(1);
        }
        var look = new Look { Big = true, Edge = 3.4f, Fade = fade, Top = kind == Outcome.Heal ? new(0.62f, 1f, 0.72f, 1) : new(0.98f, 0.98f, 0.98f, 1), Low = kind == Outcome.Heal ? new(0.20f, 0.72f, 0.38f, 1) : new(0.66f, 0.66f, 0.68f, 1) };
        var gap = 2 * u;
        var x = p.X - (full + gap * (text.Length - 1)) / 2;
        for (var i = 0; i < text.Length; i++)
        {
            var born = kind == Outcome.Miss ? 0 : (text.Length - 1 - i) * 0.035f;
            var k = t - born;
            // two shrinking hops
            var hop = k is < 0 or >= 0.34f ? 0 : k < 0.20f ? MathF.Sin(MathF.PI * k / 0.20f) * 34 : MathF.Sin(MathF.PI * (k - 0.20f) / 0.14f) * 10;
            var w = Put(new Vector2(x, p.Y - (px / 2 + hop) * u), text[i].ToString(), px, k < 0 ? look with { Fade = 0 } : look);
            x += w + gap;
        }
    }

    /// <summary>A critical turns the screen white for a third of a second.</summary>
    private static void Flash()
    {
        var t = (float)(DateTime.UtcNow - CombatStage.Flash).TotalSeconds;
        if (t is >= 0 and < 0.33f) DL.AddRectFilled(o, o + screen, U(1, 1, 1, 0.9f * (1 - t / 0.33f)));
    }

    // ---------- the end ----------

    /// <summary>The clock for the end of a battle. When you've won it holds just short of the fade until the pose is done.</summary>
    private static float Since() => CombatStage.Now != CombatStage.Phase.Won ? (float)CombatStage.Age : CombatStage.Curtain < 0 ? Math.Min(2.6f, (float)CombatStage.Age) : 2.7f + CombatStage.Curtain;

    /// <summary>The winner holds their pose, then it fades through dark into the lavender results.</summary>
    private static void Won(float t)
    {
        if (t < 2.7f) return;
        DL.AddRectFilled(o, o + screen, U(0, 0, 0, Math.Min(1, (t - 2.7f) / 0.4f)));
        if (t < 3.1f) return;
        var k = Math.Min(1, (t - 3.1f) / 0.4f);
        uint a = U(0.25f, 0.22f, 0.46f, k), b = U(0.45f, 0.46f, 0.68f, k), c = U(0.44f, 0.51f, 0.70f, k), d = U(0.33f, 0.31f, 0.56f, k);
        DL.AddRectFilledMultiColor(o, o + screen, a, b, c, d);
        // large faint wheels in opposite corners, half off the screen
        foreach (var (at, r) in new[] { (o + new Vector2(screen.X - 150 * u, 40 * u), 330f), (o + new Vector2(210 * u, screen.Y - 60 * u), 360f) })
        {
            foreach (var (part, wide) in new[] { (1f, 3f), (0.93f, 8f), (0.72f, 2f), (0.52f, 6f), (0.36f, 2f) }) DL.AddCircle(at, r * part * u, U(0.20f, 0.19f, 0.40f, 0.16f * k), 90, wide * u);
            for (var i = 0; i < 48; i++)
            {
                var (sin, cos) = MathF.SinCos(i * MathF.Tau / 48);
                DL.AddLine(at + new Vector2(cos, sin) * r * 0.74f * u, at + new Vector2(cos, sin) * r * (i % 4 == 0 ? 0.92f : 0.80f) * u, U(0.20f, 0.19f, 0.40f, 0.14f * k), 2 * u);
            }
        }
        DL.AddRect(o + new Vector2(8 * u), o + screen - new Vector2(8 * u), U(0.68f, 0.70f, 0.88f, 0.55f * k), 0, ImDrawFlags.None, 2 * u);
    }

    private static void Lost(float t)
    {
        var k = Math.Clamp((t - 0.6f) / 2.2f, 0, 1);
        uint high = U(0.12f, 0.16f, 0.26f, 0.72f * k), low = U(0.03f, 0.04f, 0.09f, 0.90f * k);
        DL.AddRectFilledMultiColor(o, o + screen, high, high, low, low);
        if (t < 1.4f) return;
        var s = Math.Min(1, (t - 1.4f) / 0.9f);
        s = 1 - (1 - s) * (1 - s);
        var y = o.Y + screen.Y * 0.36f;
        // drops into place as it fades in, gold over violet
        Put(new Vector2(o.X + screen.X / 2, y - (1 - s) * 40 * u), "Defeat", 104, new Look { Align = 0.5f, Big = true, Wide = 1.12f, Edge = 4.5f, Fade = s, Top = new(1f, 0.90f, 0.55f, 1), Low = new(0.46f, 0.28f, 0.80f, 1) });
    }

    /// <summary>A black plate that fades out at both ends.</summary>
    private static void Plate(Vector2 centre, float half, string text, float lean, bool lit = false)
    {
        Vector2 a = centre - new Vector2(half, 23 * u), b = centre + new Vector2(half, 23 * u);
        var black = new Vector4(0.06f, 0.06f, 0.07f, 0.96f);
        Bar(a, b, (0, None), (0.22f, black), (0.78f, black), (1, None));
        Bar(a, b with { Y = a.Y + Math.Max(1, 1.5f * u) }, (0, None), (0.25f, new Vector4(0.75f, 0.75f, 0.80f, 0.8f)), (0.75f, new Vector4(0.75f, 0.75f, 0.80f, 0.8f)), (1, None));
        Bar(a with { Y = b.Y }, b + new Vector2(0, Math.Max(1, 1.5f * u)), (0, None), (0.25f, new Vector4(0.75f, 0.75f, 0.80f, 0.7f)), (0.75f, new Vector4(0.75f, 0.75f, 0.80f, 0.7f)), (1, None));
        Put(new Vector2(centre.X, a.Y + 9 * u), text, 29, new Look { Align = 0.5f, Lean = lean, Wide = 1.05f, Top = lit ? Amber : InkTop, Low = lit ? AmberLow : InkLow });
    }

    private static void Results(Fight fight, bool won)
    {
        var list = fight.All.Where(f => f.Ours).ToList();     // everyone who was in it, waiting or not
        var rowH = Math.Min(90, 640f / Math.Max(1, list.Count));
        var x0 = (screen.X - 1530 * u) / 2;
        var top = won ? 280 : Math.Min(560, 920 - list.Count * rowH);
        Area("##battleresults", o, screen, () =>
        {
            Vector2 P(float x, float y) => o + new Vector2(x0 + x * u, y * u);
            if (won)
            {
                HelpBar(o + new Vector2(148 * u, 97 * u), "Victory!");
                Plate(new Vector2(o.X + screen.X / 2, o.Y + 216 * u), 350 * u, "Battle Results", 0.2f);
            }
            for (var i = 0; i < list.Count; i++)
            {
                var f = list[i];
                // each row slides in from the left, one after another
                var t = Math.Clamp((Since() - (won ? 3.3f : 3.0f) - i * 0.1f) / 0.25f, 0, 1);
                var dx = -(1 - t) * (1 - t) * 1700;
                var y = top + i * rowH;
                Row(f, dx, y);
            }
            // what they left behind
            if (won && CombatStage.Spoils is { Count: > 0 } spoils && Since() > 3.6f)
            {
                var sy = top + list.Count * rowH + 40;
                Plate(new Vector2(P(210, 0).X, o.Y + (sy + 20) * u), 200 * u, "Items", 0.1f);
                for (var i = 0; i < spoils.Count && sy + 100 + i * 46 < 920; i++)
                {
                    Put(P(60, sy + 64 + i * 46), spoils[i].Name, 30, new Look { Fit = 420 * u });
                    Put(P(560, sy + 64 + i * 46), "x" + spoils[i].Count, 30, new Look { Align = 1 });
                }
            }

            void Row(Fighter f, float dx, float y)
            {
                var mine = fight.Log.Where(b => b.By == f).SelectMany(b => b.Every).ToList();
                var healed = mine.Where(b => b.Outcome == Outcome.Heal).Sum(b => b.Amount);
                var hits = mine.Where(b => b.Outcome is Outcome.Hit or Outcome.Graze or Outcome.Critical).ToList();
                var tries = hits.Count + mine.Count(b => b.Outcome == Outcome.Miss);
                Vector2 Q(float x, float v) => P(x + dx, y + v);
                const float h = 60, end = 1500;
                // silver bar with a rounded end
                DL.AddCircleFilled(Q(end, h / 2), (h / 2 + 2) * u, U(0.16f, 0.16f, 0.24f, 1), 36);
                DL.AddRectFilled(Q(-3, -3), Q(end, h + 3), U(0.16f, 0.16f, 0.24f, 1));
                DL.AddCircleFilled(Q(end, h / 2), h / 2 * u, U(0.76f, 0.77f, 0.85f, 1), 36);
                DL.AddRectFilledMultiColor(Q(0, 0), Q(end, h * 0.55f), U(0.94f, 0.94f, 0.98f, 1), U(0.84f, 0.85f, 0.92f, 1), U(0.76f, 0.77f, 0.86f, 1), U(0.88f, 0.88f, 0.95f, 1));
                DL.AddRectFilledMultiColor(Q(0, h * 0.55f), Q(end, h), U(0.88f, 0.88f, 0.95f, 1), U(0.76f, 0.77f, 0.86f, 1), U(0.66f, 0.67f, 0.78f, 1), U(0.78f, 0.78f, 0.88f, 1));
                // violet nameplate, cut on the slant
                uint v0 = U(0.20f, 0.15f, 0.52f, 1), v1 = U(0.38f, 0.29f, 0.74f, 1);
                DL.AddTriangleFilled(Q(448, 0), Q(448, h), Q(506, h), U(0.52f, 0.53f, 0.66f, 1));
                DL.AddTriangleFilled(Q(430, 0), Q(430, h), Q(484, h), v1);
                DL.AddRectFilledMultiColor(Q(0, 0), Q(431, h), v0, v1, v1, v0);
                DL.AddLine(Q(0, 1), Q(430, 1), U(0.70f, 0.66f, 0.98f, 0.8f), 2 * u);
                Put(Q(160, 14), f.Short, 30, new Look { Fit = 250 * u, Top = f.Up ? InkTop : Ko, Low = f.Up ? InkLow : KoLow });
                // damage
                var orange = new Look { Top = new(1f, 0.72f, 0.20f, 1), Low = new(0.92f, 0.42f, 0.04f, 1), Wide = 1.12f };
                Put(Q(650, 27), hits.Sum(x => x.Amount).ToString(), 28, new Look { Align = 1 });
                Put(Q(660, 26), "DMG", 28, orange);
                // how many landed
                Put(Q(880, 27), $"{hits.Count} / {tries}", 28, new Look { Align = 1 });
                Put(Q(890, 26), "HIT", 28, orange);
                // overkills, in the round dial
                var c = Q(1090, h / 2);
                Put(Q(1050, 26), "O.KILL", 24, orange with { Align = 1, Wide = 1 });
                Vector2 la = Q(1100, 3), lb = Q(1480, 28);
                Bar(la, lb, (0, new Vector4(0.05f, 0.05f, 0.07f, 1)), (0.45f, new Vector4(0.05f, 0.05f, 0.07f, 0.95f)), (1, None));
                DL.AddCircleFilled(c, 33 * u, U(0.05f, 0.05f, 0.06f, 1), 40);
                DL.AddCircle(c, 28 * u, U(0.42f, 0.42f, 0.46f, 1), 40, 2.4f * u);
                DL.AddCircleFilled(c, 24 * u, U(0.17f, 0.17f, 0.19f, 1), 40);
                Put(c - new Vector2(0, 15 * u), mine.Count(x => x.Overkill).ToString(), 29, new Look { Align = 0.5f });
                // someone who mostly healed is remembered for that
                var kind = healed > hits.Sum(x => x.Amount);
                Put(Q(1150, 3), kind ? "Healed" : "Best Hit", 22, new Look { Edge = 1.6f, Wide = 1.06f });
                Put(Q(1400, 30), (kind ? healed : hits.Count == 0 ? 0 : hits.Max(x => x.Amount)).ToString(), 27, new Look { Align = 1 });
                Put(Q(1410, 29), kind ? "HP" : "DMG", 27, orange);
            }
        }, Bare | ImGuiWindowFlags.NoInputs);
        // Only the button takes clicks. When the whole screen did, a press that began just before all this came up could be let go of
        // over it, and the game never heard
        var done = won ? new Vector2(o.X + screen.X - 500 * u, o.Y + 950 * u) : new Vector2(o.X + screen.X / 2, o.Y + Math.Min(990, top + list.Count * rowH + 60) * u);
        Area("##battledone", done - new Vector2(350, 34) * u, new Vector2(700, 68) * u, () =>
        {
            var (click, hov) = Hit("##bdone", done - new Vector2(260, 26) * u, new Vector2(520, 52) * u);
            Plate(done, 340 * u, "Finish", 0, hov);
            if (!click) return;
            Sfx.Request(Sfx.Kind.Confirm);
            CombatStage.Stop();
        });
    }
}
