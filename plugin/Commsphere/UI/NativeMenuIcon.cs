using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Game.Gui.ContextMenu;
using Dalamud.Game.Text;
using FFXIVClientStructs.FFXIV.Component.GUI;

namespace Commsphere.UI;

/// <summary>
/// Commsphere's lines in the game's own right-click menu, marked with the little commsphere. The game's menu only takes
/// letters as marks, so the line gets blank room there instead and the picture is drawn on it, wherever the menu is.
/// </summary>
public static unsafe class NativeMenuIcon
{
    private const string Room = "    ";
    private static readonly HashSet<string> Lines = [];
    private static DateTime opened;
    private static (Vector2 Min, Vector2 Max) edge;
    private static readonly HashSet<string> shown = [];

    /// <summary>Call as the menu opens, before adding lines.</summary>
    public static void Begin() { Lines.Clear(); opened = DateTime.UtcNow; }

    public static MenuItem Line(string label, Action act)
    {
        Lines.Add(label);
        return new MenuItem { Name = Room + label, Prefix = (SeIconChar)' ', PrefixColor = 1, OnClicked = _ => act() };
    }

    public static void Draw()
    {
        if (Lines.Count == 0) return;
        var a = Plugin.Gui.GetAddonByName<AtkUnitBase>("ContextMenu");
        if (a == null || !a->IsVisible || a->RootNode == null)
        {
            if ((DateTime.UtcNow - opened).TotalSeconds > 1) Lines.Clear();   // it's closed again
            return;
        }
        // only what's on the menu: a longer one before it leaves rows behind that are still there, out of sight, with their words in
        edge = (new Vector2(a->X, a->Y), new Vector2(a->X + a->RootNode->Width * a->Scale, a->Y + a->RootNode->Height * a->Scale));
        shown.Clear();
        try { Walk(&a->UldManager, 0); }
        catch (Exception e) { Lines.Clear(); Plugin.Log.Debug("Commsphere menu icon: " + e.Message); }
    }

    private static void Walk(AtkUldManager* m, int depth)
    {
        if (m == null || depth > 4) return;
        for (var i = 0; i < m->NodeListCount; i++)
        {
            var n = m->NodeList[i];
            if (n == null || !n->IsVisible()) continue;
            if (n->Type == NodeType.Text)
            {
                var text = Dalamud.Utility.Utf8StringExtensions.ExtractText(((AtkTextNode*)n)->NodeText);
                if (!text.StartsWith(Room) || !Lines.Contains(text.Trim())) continue;
                var s = 1f;
                for (var p = n; p != null; p = p->ParentNode) s *= p->ScaleX;
                var size = 20f * s;
                var at = new Vector2(n->ScreenX, n->ScreenY + (n->Height * s - size) / 2);
                if (at.X < edge.Min.X || at.Y < edge.Min.Y || at.X + size > edge.Max.X || at.Y + size > edge.Max.Y || n->Color.A == 0 || !shown.Add(text.Trim())) continue;
                // with the game in a window, drawing starts from the monitor's corner and not the game's
                var on = at + ImGui.GetMainViewport().Pos;
                ImGui.GetBackgroundDrawList().AddImage(Blitz.Emblem, on, on + new Vector2(size), Vector2.Zero, Vector2.One);
            }
            else if ((ushort)n->Type >= 1000 && ((AtkComponentNode*)n)->Component != null)
                Walk(&((AtkComponentNode*)n)->Component->UldManager, depth + 1);
        }
    }
}
