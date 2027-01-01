using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Windowing;
using static Commsphere.UI.Blitz;

namespace Commsphere.UI;

/// <summary>The Commsphere icon that stays on screen. A click opens a wheel of spheres round it: the window, your status, your profile, NPCs, and the IC / OOC light.</summary>
public sealed class Toolbar : Window
{
    private static bool open, mods, dragged, held;
    [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern short GetAsyncKeyState(int key);
    private static DateTime since;
    private static readonly float[] glow = new float[8];

    public Toolbar() : base("##CommsphereToolbar",
        ImGuiWindowFlags.NoDecoration | ImGuiWindowFlags.NoBackground | ImGuiWindowFlags.NoSavedSettings |
        ImGuiWindowFlags.NoFocusOnAppearing | ImGuiWindowFlags.NoNav | ImGuiWindowFlags.NoMove)
    {
        IsOpen = true;
        RespectCloseHotkey = false;
    }

    public override bool DrawConditions()
    {
        var cfg = Plugin.Config;
        var show = !CombatStage.Busy && cfg.ShowToolbar && Plugin.Ot.LocalPlayer != null && (!cfg.ToolbarOnlyBroadcasting || Plugin.Session.Current?.Status.Ic == 1);
        if (!show) open = false;
        return show;
    }

    private const float Icon = 56, Reach = 92, Petal = 27;
    private static float Room => (Reach * 1.95f + Petal + 130) * S;

    public override void PreDraw()
    {
        S = ImGuiHelpers.GlobalScale * Plugin.Config.ToolbarScale;
        var mid = new Vector2(Plugin.Config.ToolbarX, Plugin.Config.ToolbarY) + new Vector2(Icon / 2 * S);
        var half = open ? Room : Icon / 2 * S;
        Position = mid - new Vector2(half);
        PositionCondition = ImGuiCond.Always;
        Size = new Vector2(half * 2) / ImGuiHelpers.GlobalScale;
        SizeCondition = ImGuiCond.Always;
        ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, Vector2.Zero);
        ImGui.PushStyleVar(ImGuiStyleVar.WindowBorderSize, 0);
        ImGui.PushStyleVar(ImGuiStyleVar.WindowMinSize, Vector2.One);
    }

    public override void PostDraw() => ImGui.PopStyleVar(3);

    public override void Draw()
    {
        GameCursor.Mark();
        var cfg = Plugin.Config;
        S = ImGuiHelpers.GlobalScale * cfg.ToolbarScale;
        ImGui.SetWindowFontScale(cfg.ToolbarScale);
        var mid = new Vector2(cfg.ToolbarX, cfg.ToolbarY) + new Vector2(Icon / 2 * S);
        var took = false;
        if (open)
        {
            var vp = ImGui.GetMainViewport();
            took = Wheel(mid, vp.Pos, vp.Pos + vp.Size, (float)(DateTime.UtcNow - since).TotalSeconds);
        }
        Crest(mid);

        // a click opens and shuts it, and a drag moves it
        ImGui.SetCursorScreenPos(mid - new Vector2(Icon / 2 * S));
        var clicked = ImGui.InvisibleButton("##tb_icon", new Vector2(Icon * S));
        var active = ImGui.IsItemActive();
        if (active && !cfg.ToolbarLocked && ImGui.IsMouseDragging(ImGuiMouseButton.Left))
        {
            var d = ImGui.GetIO().MouseDelta;
            if (d != Vector2.Zero) { dragged = true; cfg.ToolbarX += (int)d.X; cfg.ToolbarY += (int)d.Y; }
        }
        if (clicked && !dragged) { if (open) Shut(); else Open(false); took = true; }
        if (!active && dragged) { dragged = false; cfg.Save(); }
        // a click anywhere else shuts it. One on the game isn't passed on to here, so the button itself is asked
        var down = (GetAsyncKeyState(1) & 0x8000) != 0 || (GetAsyncKeyState(2) & 0x8000) != 0;
        if (open && !took && !active && down && !held && !ImGui.IsAnyItemHovered()) Shut();
        held = down;
    }

    private static void Open(bool second) { (open, mods, since) = (true, second, DateTime.UtcNow); Array.Clear(glow); Sfx.Request(Sfx.Kind.Open); }
    private static void Shut() { if (!open) return; open = mods = false; Sfx.Request(Sfx.Kind.Back); }

    private static void Crest(Vector2 mid)
    {
        var over = ImGui.IsMouseHoveringRect(mid - new Vector2(Icon / 2 * S), mid + new Vector2(Icon / 2 * S), false);
        for (var i = 5; i > 0; i--) DL.AddCircleFilled(mid, (21 + i * 2.2f) * S, U(0.25f, 0.65f, 1f, over || open ? 0.085f : 0.045f), 40);
        DL.AddImage(Emblem, mid - new Vector2(25 * S), mid + new Vector2(25 * S), Vector2.Zero, Vector2.One, U(1, 1, 1, over || open ? 1 : 0.94f));
        // whether you're in character
        if (Plugin.Session.Current is not { } c) return;
        var at = mid + new Vector2(18, 17) * S;
        DL.AddCircleFilled(at, 6.5f * S, U(0.01f, 0.05f, 0.16f, 1), 20);
        DL.AddCircleFilled(at, 4.6f * S, U(c.Status.Ic == 1 ? Green : new Vector4(0.45f, 0.52f, 0.62f, 1)), 20);
        DL.AddCircle(at, 6.5f * S, U(0.75f, 0.9f, 1f, 0.9f), 20, 1.2f * S);
    }

    private readonly record struct Node(string Label, Marks.Mark Mark, Vector4 Tint, Action Do, bool Stays = false);

    private static List<Node> Nodes()
    {
        var ses = Plugin.Session;
        var aqua = new Vector4(0.45f, 0.85f, 1f, 1);
        if (mods) return
        [
            new("Battle", Marks.Mark.Sword, new(1f, 0.55f, 0.45f, 1), Plugin.OpenFight),
            new("Moderation", Marks.Mark.Shield, new(0.80f, 0.62f, 1f, 1), () => { Plugin.Main.Page = Page.Moderation; Plugin.Main.IsOpen = true; }),
        ];
        var c = ses.Current;
        var ic = c?.Status.Ic == 1;
        var l = new List<Node>
        {
            new("Open", Marks.Mark.None, aqua, () => { Plugin.Main.IsOpen = !Plugin.Main.IsOpen; }),
            new("Status", Marks.Mark.Feather, aqua, () => { Plugin.Main.Page = Page.Broadcast; Plugin.Main.IsOpen = true; }),
            new("Profile", Marks.Mark.Book, aqua, Profiles),
            new("NPC", Marks.Mark.Mask, aqua, () => Plugin.Npc.IsOpen = !Plugin.Npc.IsOpen),
            new(c == null ? "Not linked" : ic ? "In Character" : "Out of Character", Marks.Mark.Corner, c != null && ic ? Green : new(0.62f, 0.68f, 0.78f, 1), () => { if (c != null) Plugin.SetOnAir(!ic); else Plugin.Main.IsOpen = true; }, c != null),
        };
        if (ses.Moderator && Plugin.Config.ModBattle) l.Add(new("Mods", Marks.Mark.Shield, new(0.80f, 0.62f, 1f, 1), () => Open(true), true));
        return l;
    }

    private static void Profiles()
    {
        var (ses, at) = (Plugin.Session, ImGui.GetMousePos());
        if (ses.Current is not { } c || ses.Me == null) { Plugin.Main.IsOpen = true; return; }
        Plugin.Menu.Open("Use a profile", [new("No profile", () => ses.Wear(c, null)), .. ses.Me.Cards.Select(card => new MainWindow.MenuItem((card.Id == c.ActiveCard ? "\u2022 " : "") + Disguise.Of(card.Label), () => ses.Wear(c, card.Id)))], at);
    }

    /// <summary>The wheel, opened towards wherever there's room for it. True when something on it was clicked.</summary>
    private static bool Wheel(Vector2 mid, Vector2 low, Vector2 high, float age) => Wheel(mid, low, high, age, Nodes());
    private static bool Wheel(Vector2 mid, Vector2 low, Vector2 high, float age, List<Node> nodes)
    {
        var need = (Reach + Petal + 34) * S;
        var (left, right, up, down) = (mid.X - low.X < need, high.X - mid.X < need, mid.Y - low.Y < need, high.Y - mid.Y < need);
        var toward = new Vector2((left ? 1 : 0) - (right ? 1 : 0), (up ? 1 : 0) - (down ? 1 : 0));
        var corner = toward.X != 0 && toward.Y != 0;
        var whole = toward == Vector2.Zero;
        var n = nodes.Count;
        var reach = (corner ? Reach * (n > 4 ? 1.9f : 1.25f) : whole ? Reach : Reach * 1.22f) * S;
        // all the way round, half of it at an edge, a quarter in a corner
        var aim = whole ? -MathF.PI / 2 : MathF.Atan2(toward.Y, toward.X);
        var span = whole ? MathF.Tau : corner ? MathF.PI * 0.54f : MathF.PI * 0.98f;
        var k = 1 - MathF.Pow(1 - Math.Clamp(age / 0.22f, 0, 1), 3);
        var t = (float)ImGui.GetTime();
        float Turn(int i) => whole ? aim + span * i / n : n == 1 ? aim : aim - span / 2 + span * i / (n - 1);

        // dark water under it, and the rings it sits on
        for (var i = 10; i > 0; i--) DL.AddCircleFilled(mid, (reach + 40 * S) * k * i / 10f, U(0.01f, 0.05f, 0.18f, 0.075f * k), 64);
        for (var i = 0; i < 3; i++)
        {
            var q = t * 0.25f * (i == 1 ? -1 : 1) + i * 2.1f;
            DL.PathArcTo(mid, (reach - (i - 1) * 9 * S) * k, whole ? q : aim - span / 2 - 0.1f, whole ? q + MathF.Tau * 0.82f : aim + span / 2 + 0.1f, 64);
            DL.PathStroke(i == 1 ? U(0.62f, 0.92f, 1f, 0.42f * k) : U(0.62f, 0.45f, 1f, 0.30f * k), ImDrawFlags.None, (i == 1 ? 2f : 1.2f) * S);
        }
        var took = false;
        for (var i = 0; i < n; i++)
        {
            var node = nodes[i];
            var own = Math.Clamp(age / 0.22f - i * 0.10f, 0, 1);
            own = 1 - MathF.Pow(1 - own, 3);
            var q = Turn(i) - (1 - own) * 0.7f;
            var way = new Vector2(MathF.Cos(q), MathF.Sin(q));
            var at = mid + way * reach * own;
            var hit = false;
            var hov = false;
            if (age > 0.1f) (hit, hov) = Hit($"##tbw{i}", at - new Vector2(Petal * S), new Vector2(Petal * 2 * S));
            glow[i] += Math.Clamp((hov ? 1 : 0) - glow[i], -0.14f, 0.14f);
            var g = glow[i];
            DL.AddLine(mid + way * 28 * S, at - way * Petal * S, U(Vector4.Lerp(new(0.45f, 0.75f, 1f, 0.35f), Gold, g) with { W = (0.35f + 0.5f * g) * own }), (1.4f + g) * S);
            Ball(at, (Petal + 3.5f * g) * S, node, g, own);
            using (Use(Small))
            {
                var w = Measure(node.Label);
                // beside it where there's a side to be on, or else over or under it
                var side = MathF.Abs(way.X) > 0.55f;
                var p = side ? new Vector2(way.X > 0 ? at.X + (Petal + 9) * S : at.X - (Petal + 9) * S - w.X, at.Y - w.Y / 2) : new Vector2(at.X - w.X / 2, way.Y < 0 ? at.Y - (Petal + 7) * S - w.Y : at.Y + (Petal + 6) * S);
                if (corner && !side && i % 2 == 1) p.Y += (way.Y < 0 ? -24 : 24) * S;      // close together up here, so every other one stands off
                p.X = Math.Clamp(p.X, low.X + 4, high.X - w.X - 4);
                DL.AddRectFilled(p - new Vector2(7, 2) * S, p + w + new Vector2(7, 3) * S, U(0.01f, 0.05f, 0.18f, (0.62f + 0.25f * g) * own), 9 * S);
                Text(p, node.Label, Vector4.Lerp(White, Gold, g) with { W = own });
            }
            if (!hit) continue;
            took = true;
            if (!node.Stays) open = mods = false;
            node.Do();
        }
        return took;
    }

    private static void Ball(Vector2 c, float r, Node node, float g, float a)
    {
        var tint = node.Tint;
        for (var i = 4; i > 0; i--) DL.AddCircleFilled(c, r + i * (2 + 2 * g) * S, U(tint.X, tint.Y, tint.Z, (0.05f + 0.08f * g) * a), 36);
        DL.AddCircleFilled(c, r, U(0.03f, 0.10f, 0.32f, 0.97f * a), 44);
        for (var i = 1; i <= 8; i++) DL.AddCircleFilled(c + new Vector2(-0.10f, -0.16f) * r * i / 8f, r * (1 - i * 0.11f), U(0.16f + tint.X * 0.10f, 0.36f + tint.Y * 0.14f, 0.80f + tint.Z * 0.12f, 0.085f * a), 36);
        DL.AddCircle(c, r, U(Vector4.Lerp(new(0.72f, 0.92f, 1f, 1), Gold, g) with { W = a }), 44, (1.8f + g) * S);
        DL.AddCircle(c, r - 4 * S, U(tint.X, tint.Y, tint.Z, 0.45f * a), 40, 1 * S);
        if (node.Mark == Marks.Mark.None) DL.AddImage(Emblem, c - new Vector2(r * 0.72f), c + new Vector2(r * 0.72f), Vector2.Zero, Vector2.One, U(1, 1, 1, a));
        else if (node.Mark == Marks.Mark.Corner)
        {
            // the light itself
            for (var i = 5; i > 0; i--) DL.AddCircleFilled(c, r * (0.24f + i * 0.07f), U(tint.X, tint.Y, tint.Z, 0.10f * a), 30);
            DL.AddCircleFilled(c, r * 0.30f, U(tint with { W = a }), 30);
            DL.AddCircleFilled(c - new Vector2(r * 0.09f, r * 0.10f), r * 0.10f, U(1, 1, 1, 0.75f * a), 16);
        }
        else Marks.Draw(node.Mark, c, r * 0.58f, a, corner: false);
        // where the light catches the glass
        DL.PathArcTo(c, r * 0.80f, MathF.PI * 1.12f, MathF.PI * 1.62f, 16);
        DL.PathStroke(U(1, 1, 1, 0.38f * a), ImDrawFlags.None, 2.2f * S);
    }
}
