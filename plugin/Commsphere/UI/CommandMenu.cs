using System.Numerics;
using Dalamud.Bindings.ImGui;
using static Commsphere.UI.Blitz;

namespace Commsphere.UI;

/// <summary>
/// The right-click command menu, Blitzball style: a compact navy box with a bright edge and corner brackets,
/// a gold heading with whose menu it is, and the options in the menu font with the pointer on the one under
/// the mouse. Opens where you right-click; clicking outside or Esc closes it.
/// </summary>
public sealed partial class MainWindow
{
    public readonly record struct MenuItem(string Label, Action Do, bool Danger = false, bool Gap = false, bool Off = false);   // Off: shown, but can't be picked

    /// <summary>Right-click on this rect (in the current window) opens the menu with these items.</summary>
    private void RightClickMenu(Vector2 a, Vector2 b, string title, Func<List<MenuItem>> items)
    {
        if (!ImGui.IsWindowHovered(ImGuiHoveredFlags.AllowWhenBlockedByActiveItem)) return;
        if (!ImGui.IsMouseHoveringRect(a, b) || !ImGui.IsMouseClicked(ImGuiMouseButton.Right)) return;
        Plugin.Menu.Open(title, items(), ImGui.GetMousePos());
    }

    /// <summary>Your own profile: preview its sections, then the things you do with it.</summary>
    private List<MenuItem> CardMenu(Card card)
    {
        var c = Ses.Current;
        var list = new List<MenuItem>();
        foreach (var section in CardPanel.OwnSections)
            list.Add(new MenuItem(CardPanel.ShowNames[(int)section], () => { selCard = card.Id; show = section; }));
        list.Add(new MenuItem("Edit profile", () => edit.Open(card), Gap: true));
        if (c != null && c.ActiveCard != card.Id)
            list.Add(new MenuItem($"Use on {c.Name.Split(' ')[0]}", () => Ses.Wear(c, card.Id)));
        list.Add(new MenuItem("Duplicate", () => Ses.DuplicateCard(card, made => selCard = made.Id)));
        list.Add(new MenuItem("Copy code", () => { ImGui.SetClipboardText(Session.Export(card)); Ses.Note("Profile code copied. Paste it to share or back up."); }));
        list.Add(new MenuItem("Delete", () => Confirm.Ask($"Delete \"{card.Label}\"?",
            "This profile is deleted for good. Copy its code first if you might want it back.",
            "Delete profile", () => { Ses.DeleteCard(card.Id); selCard = null; }), Danger: true));
        return list;
    }

    /// <summary>The sections of someone's profile, as menu items that open it full window on that section.</summary>
    private List<MenuItem> ProfileMenu(string name, string world, bool pets = true, bool notes = true)
    {
        var list = new List<MenuItem>();
        for (var i = 0; i < CardPanel.ShowNames.Length; i++)
        {
            var section = (Show)i;
            if (section == Show.Pets && !pets) continue;
            if (section == Show.Notes && !notes) continue;
            list.Add(new MenuItem(CardPanel.ShowNames[i], () => { viewing = (name, world); show = section; CardPanel.PetFocus = null; }));
        }
        if (Ses.Current is { } c && !(c.Name == name && c.World == world) && Plugin.Cache.GetGentle(name, world) is { Found: true, Card: not null })
            list.Add(new MenuItem("Give Item", () => GiveTo(name, world), Gap: true));
        list.AddRange(GameMenu.For(name, world));
        return list;
    }
}

/// <summary>
/// The right-click command menu as its own small Dalamud window, so Esc closes just the menu (and never
/// reaches the game) and it can sit over anything, even past the edge of the main window.
/// </summary>
public sealed class CommandMenuWindow : Dalamud.Interface.Windowing.Window
{
    private string title = "";
    private List<MainWindow.MenuItem> items = [];
    private Vector2 at;
    private int openedFrame;
    private bool above;            // it opens upwards, clear of the button

    public CommandMenuWindow() : base("##commsphere_cmdmenu",
        ImGuiWindowFlags.NoDecoration | ImGuiWindowFlags.NoBackground | ImGuiWindowFlags.NoSavedSettings | ImGuiWindowFlags.NoMove | ImGuiWindowFlags.NoNav)
    {
        RespectCloseHotkey = true;
        IsOpen = false;
    }

    public void Open(string title, List<MainWindow.MenuItem> items, Vector2 at, bool above = false)
    {
        this.above = above;
        this.title = title;
        this.items = items;
        this.at = at;
        openedFrame = ImGui.GetFrameCount();
        IsOpen = true;
        BringToFront();
        Sfx.Request(Sfx.Kind.Open);
    }

    public override void OnClose() => items = [];

    private const float RowH = 25;   // close to the game's own right-click menu

    // sized and placed from its contents every frame
    private Vector2 BoxSize()
    {
        float w, headH;
        using (Use(Small)) w = items.Count == 0 ? 100 * S : items.Max(i => Measure(i.Label).X) + 58 * S;
        using (Use(Small))
        {
            w = Math.Max(w, Measure(title).X + 40 * S);
            headH = title != "" ? Measure(title).Y + 14 * S : 6 * S;
        }
        return new Vector2(w, headH + items.Count * RowH * S + items.Skip(1).Count(i => i.Gap) * 9 * S + 10 * S);
    }

    public override void PreDraw()
    {
        S = Plugin.Config.UiScale * Dalamud.Interface.Utility.ImGuiHelpers.GlobalScale;
        var size = BoxSize();
        var vp = ImGui.GetMainViewport();
        var pos = new Vector2(Math.Min(at.X, vp.Pos.X + vp.Size.X - size.X - 12), Math.Min(above ? Math.Max(vp.Pos.Y + 12, at.Y - size.Y) : at.Y, vp.Pos.Y + vp.Size.Y - size.Y - 12));
        Position = pos - new Vector2(8 * S);
        PositionCondition = ImGuiCond.Always;
        Size = (size + new Vector2(16 * S)) / Dalamud.Interface.Utility.ImGuiHelpers.GlobalScale;
        SizeCondition = ImGuiCond.Always;
        ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, Vector2.Zero);
        ImGui.PushStyleVar(ImGuiStyleVar.WindowBorderSize, 0f);
    }

    public override void PostDraw() => ImGui.PopStyleVar(2);

    public override void Draw()
    {
        if (items.Count == 0) { IsOpen = false; return; }
        S = Plugin.Config.UiScale * Dalamud.Interface.Utility.ImGuiHelpers.GlobalScale;
        ImGui.SetWindowFontScale(Plugin.Config.UiScale);
        GameCursor.Mark();
        var size = BoxSize();
        var a = ImGui.GetWindowPos() + new Vector2(8 * S);
        var b = a + size;
        var dl = ImGui.GetWindowDrawList();

        // navy glass with a bright aqua edge, a violet line inside it, and corner brackets
        dl.AddRectFilledMultiColor(a, b, U(0.07f, 0.2f, 0.5f, 0.97f), U(0.05f, 0.15f, 0.42f, 0.97f), U(0.02f, 0.07f, 0.22f, 0.97f), U(0.03f, 0.1f, 0.3f, 0.97f));
        dl.AddRect(a, b, U(0.62f, 0.92f, 1f, 1f), 0, ImDrawFlags.None, 2f * S);
        dl.AddRect(a + new Vector2(4 * S), b - new Vector2(4 * S), U(0.62f, 0.45f, 1f, 0.6f), 0, ImDrawFlags.None, 1f);
        Brackets(a - new Vector2(4 * S), b + new Vector2(4 * S));

        var y = a.Y + 6 * S;
        if (title != "")
        {
            using (Use(Small))
            {
                var ts = Measure(title);
                Text(new Vector2(a.X + 16 * S, y + 2 * S), title, Gold);
                dl.AddLine(new Vector2(a.X + 12 * S, y + ts.Y + 7 * S), new Vector2(b.X - 12 * S, y + ts.Y + 7 * S), U(0.62f, 0.92f, 1f, 0.45f), 1f);
                y += ts.Y + 14 * S;
            }
        }

        Action? chosen = null;
        var rowH = RowH * S;
        using (Use(Small))
        {
            foreach (var item in items)
            {
                if (item.Gap && item != items[0])   // a fine line between the groups
                {
                    dl.AddLine(new Vector2(a.X + 12 * S, y + 4 * S), new Vector2(b.X - 12 * S, y + 4 * S), U(0.62f, 0.92f, 1f, 0.3f), 1f);
                    y += 9 * S;
                }
                var ra = new Vector2(a.X + 8 * S, y);
                var rb = new Vector2(b.X - 8 * S, y + rowH);
                var (clicked, hov) = Hit($"##cm{item.Label}", ra, rb - ra);
                if (item.Off) hov = clicked = false;
                if (hov)
                    dl.AddRectFilledMultiColor(ra, rb, U(0.36f, 0.2f, 0.85f, 0.85f), U(0.36f, 0.2f, 0.85f, 0.25f), U(0.36f, 0.2f, 0.85f, 0.25f), U(0.36f, 0.2f, 0.85f, 0.85f));
                var col = item.Off ? Dim with { W = 0.45f } : item.Danger ? (hov ? new Vector4(1f, 0.6f, 0.6f, 1f) : Red) : hov ? White : new Vector4(0.85f, 0.93f, 1f, 0.95f);
                var ls = Measure(item.Label);
                Text(new Vector2(ra.X + 26 * S, y + (rowH - ls.Y) / 2), item.Label, col);
                if (hov) Cursor(new Vector2(ra.X - 6 * S, y + rowH / 2));
                // left-click picks it (on the press, read straight from the mouse: the hover is what we trust here)
                if (clicked || (hov && ImGui.IsMouseClicked(ImGuiMouseButton.Left))) chosen = item.Do;
                y += rowH;
            }
        }

        if (chosen != null)
        {
            IsOpen = false;
            Sfx.Request(Sfx.Kind.Confirm);
            chosen();
            return;
        }
        // a click anywhere else closes it (not on the frame it opened)
        if (ImGui.GetFrameCount() > openedFrame + 1 && (ImGui.IsMouseClicked(ImGuiMouseButton.Left) || ImGui.IsMouseClicked(ImGuiMouseButton.Right)) && !ImGui.IsMouseHoveringRect(a, b))
        {
            IsOpen = false;
            Sfx.Request(Sfx.Kind.Back);
        }
    }
}
