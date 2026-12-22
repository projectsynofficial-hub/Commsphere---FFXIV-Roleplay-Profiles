using Dalamud.Bindings.ImGui;

namespace Commsphere.UI;

/// <summary>
/// Keeps FFXIV's own cursor over Commsphere's windows. Normally the ImGui layer swaps in the Windows
/// arrow when the mouse is over any plugin window. ImGui has one shared switch that stops that; it is
/// turned on only while the mouse is over one of our windows, and handed back the moment it leaves,
/// so other plugins' windows behave as usual.
/// </summary>
public static class GameCursor
{
    private static bool hovered;
    private static bool held;   // a press started over one of our windows (dragging or resizing it): keep the cursor until release
    private static bool ours;   // we turned the switch on (never touch it if someone else did)

    /// <summary>Call inside a window's Draw.</summary>
    public static void Mark()
    {
        var over = ImGui.IsWindowHovered(ImGuiHoveredFlags.RootAndChildWindows | ImGuiHoveredFlags.AllowWhenBlockedByPopup | ImGuiHoveredFlags.AllowWhenBlockedByActiveItem);
        if (!over)
        {
            // the resize edges reach a little outside the window; count those as ours too, or the
            // Windows resize arrow slips in there and sticks once we take the cursor back
            var m = ImGui.GetMousePos();
            var p = ImGui.GetWindowPos() - new System.Numerics.Vector2(12);
            var q = ImGui.GetWindowPos() + ImGui.GetWindowSize() + new System.Numerics.Vector2(12);
            over = m.X >= p.X && m.Y >= p.Y && m.X <= q.X && m.Y <= q.Y;
        }
        if (over)
        {
            hovered = true;
            if (ImGui.IsMouseClicked(ImGuiMouseButton.Left)) held = true;
        }
    }

    /// <summary>Once per frame, after all windows have drawn.</summary>
    public static void Apply()
    {
        var io = ImGui.GetIO();
        if (held && !ImGui.IsMouseDown(ImGuiMouseButton.Left)) held = false;
        if (held) hovered = true;
        var on = (io.ConfigFlags & ImGuiConfigFlags.NoMouseCursorChange) != 0;
        if (hovered && !on)
        {
            io.ConfigFlags |= ImGuiConfigFlags.NoMouseCursorChange;
            ours = true;
        }
        else if (!hovered && ours)
        {
            io.ConfigFlags &= ~ImGuiConfigFlags.NoMouseCursorChange;
            ours = false;
        }
        hovered = false;
    }

    public static void Dispose()
    {
        if (!ours) return;
        var io = ImGui.GetIO();
        io.ConfigFlags &= ~ImGuiConfigFlags.NoMouseCursorChange;
        ours = false;
    }
}
