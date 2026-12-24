using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Game.ClientState.Objects.SubKinds;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Windowing;
using static Commsphere.UI.Blitz;

namespace Commsphere.UI;

/// <summary>
/// The hover card (TRP3's tooltip): mouse over a Commsphere player and a small card follows the cursor
/// with their name, title, IC/OOC, race and job, Currently and OOC note. It never takes clicks.
/// </summary>
public sealed class HoverCard : Window
{
    private string name = "", world = "";
    private const float W = 300;

    public HoverCard() : base("##CommsphereHover",
        ImGuiWindowFlags.NoDecoration | ImGuiWindowFlags.NoBackground | ImGuiWindowFlags.NoSavedSettings | ImGuiWindowFlags.NoInputs |
        ImGuiWindowFlags.NoFocusOnAppearing | ImGuiWindowFlags.NoNav | ImGuiWindowFlags.NoMove | ImGuiWindowFlags.AlwaysAutoResize)
    {
        IsOpen = true;
        RespectCloseHotkey = false;
    }

    public override bool DrawConditions()
    {
        var cfg = Plugin.Config;
        if (!cfg.HoverCard || string.IsNullOrEmpty(cfg.ServerUrl))
            return false;
        if ((Plugin.Tm.MouseOverTarget ?? Plugin.Tm.MouseOverNameplateTarget) is not IPlayerCharacter pc)
            return false;
        // the target card already shows the person you've targeted
        if (cfg.ShowTargetCard && Plugin.Tm.Target is IPlayerCharacter t && t.GameObjectId == pc.GameObjectId)
            return false;
        try
        {
            name = pc.Name.TextValue;
            world = pc.HomeWorld.Value.Name.ExtractText();
        }
        catch
        {
            return false;
        }
        if (cfg.Ignored.Contains(Configuration.Key(name, world)))
            return false;
        var p = Plugin.Cache.GetGentle(name, world);
        return p is { Found: true, Card: not null } && (!cfg.HoverOnlyIc || p.Status.Ic == 1);
    }

    public override void PreDraw()
    {
        // beside the cursor, flipped to stay on screen
        var m = ImGui.GetIO().MousePos;
        var disp = ImGui.GetIO().DisplaySize;
        var w = W * ImGuiHelpers.GlobalScale;
        var x = m.X + 28 * ImGuiHelpers.GlobalScale;
        if (x + w > disp.X) x = m.X - w - 16 * ImGuiHelpers.GlobalScale;
        var y = Math.Min(m.Y + 20 * ImGuiHelpers.GlobalScale, disp.Y - 220 * ImGuiHelpers.GlobalScale);
        Position = new Vector2(x, y);
        PositionCondition = ImGuiCond.Always;
    }

    public override void Draw()
    {
        var p = Plugin.Cache.Get(name, world);
        if (p?.Card == null)
            return;
        S = ImGuiHelpers.GlobalScale;
        var hidden = MainWindow.IsMatureHidden(Configuration.Key(name, world), p.Card);
        var pos = ImGui.GetCursorScreenPos();
        var size = DrawCard(pos, p.Name, p.World, p.Status, p.Card, hidden);
        ImGui.SetCursorScreenPos(pos);
        ImGui.Dummy(size);
    }

    private static Vector2 DrawCard(Vector2 pos, string name, string world, Status status, Card card, bool hidden)
    {
        var w = W * S;
        var pad = 10 * S;
        var c = card.Characteristics;
        var textW = w - 2 * pad;

        var title = string.Join("  \u00B7  ", new[] { c.Title, c.FullTitle }.Where(t => t.Trim() != ""));
        var sub = string.Join("  \u00B7  ", new[] { c.Race, c.Job, c.Pronouns }.Where(t => t.Trim() != ""));
        var playing = hidden ? "" : Clip(status.Currently.Trim(), 180);
        var ooc = hidden ? "" : Clip(status.Ooc.Trim(), 120);
        float playH = 0, oocH = 0;
        using (Use(Small))
        {
            if (playing != "") playH = ImGui.CalcTextSize(playing, false, textW).Y + 20 * S;
            if (ooc != "") oocH = ImGui.CalcTextSize(ooc, false, textW - 36 * S).Y + 4 * S;
        }
        var h = 34 * S + (title != "" ? 18 * S : 0) + (sub != "" ? 20 * S : 0) + 8 * S + playH + oocH + 6 * S;

        var min = pos;
        var max = pos + new Vector2(w, h);
        DL.AddRectFilledMultiColor(min, max, U(0.03f, 0.13f, 0.34f, 0.94f), U(0.02f, 0.09f, 0.25f, 0.94f), U(0.01f, 0.05f, 0.16f, 0.94f), U(0.02f, 0.08f, 0.22f, 0.94f));
        DL.AddRect(min, max, U(0.45f, 0.9f, 1f, 0.6f), 0, ImDrawFlags.None, 1.2f * S);
        Brackets(min - new Vector2(2 * S), max + new Vector2(2 * S));

        // IC / OOC tag
        var on = status.Ic == 1;
        var tag = on ? "IC" : "OOC";
        Vector2 ts;
        using (Use(Small)) ts = Measure(tag);
        var col = on ? Green : Soft;
        var tp = new Vector2(max.X - pad - ts.X - 10 * S, min.Y + 9 * S);
        DL.AddRect(tp, tp + ts + new Vector2(10, 4) * S, U(col), 0, ImDrawFlags.None, 1f * S);
        using (Use(Small)) Text(tp + new Vector2(5, 2) * S, tag, col);

        var y = min.Y + 7 * S;
        using (Use(Menu))
            Text(new Vector2(min.X + pad, y), Fit(card.DisplayName(name), tp.X - 8 * S - min.X - pad), Legible(FromHex(c.NameColor, White)));
        y += 27 * S;
        using (Use(Small))
        {
            if (title != "") { Text(new Vector2(min.X + pad, y), Fit(title, textW), Gold); y += 18 * S; }
            if (sub != "") { Text(new Vector2(min.X + pad, y), Fit(sub, textW), Teal); y += 20 * S; }
        }
        VioletLine(min.X + pad, max.X - pad, y + 2 * S);
        y += 8 * S;
        using (Use(Small))
        {
            if (playing != "")
            {
                Text(new Vector2(min.X + pad, y), "CURRENTLY", Gold);
                y = TextWrapped(new Vector2(min.X + pad, y + 16 * S), playing, White, max.X - pad) + 4 * S;
            }
            if (ooc != "")
            {
                Text(new Vector2(min.X + pad, y), "OOC", Teal);
                TextWrapped(new Vector2(min.X + pad + 36 * S, y), ooc, Soft, max.X - pad);
            }
            else if (playing == "" && hidden)
                Text(new Vector2(min.X + pad, y), "Mature profile: open it to read.", Soft);
        }
        return max - min;
    }

    private static string Clip(string s, int n) => s.Length <= n ? s : s[..(n - 1)].TrimEnd() + "\u2026";
}
