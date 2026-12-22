using System.Numerics;
using Dalamud.Bindings.ImGui;
using static Commsphere.UI.Blitz;

namespace Commsphere.UI;

/// <summary>
/// One "are you sure?" box in the middle of the window, for anything that deletes or can't be undone.
/// It says exactly what will happen and has plain buttons: no hidden Ctrl-clicks, no "I understand" ticks.
/// </summary>
public static class Confirm
{
    private static string title = "", body = "", yes = "", alt = "", no = "Cancel";
    private static bool danger, pending;
    private static Action? onYes, onAlt;

    /// <summary>Ask first. yes runs on the main button; alt (optional) is a second, safe button.</summary>
    public static void Ask(string title, string body, string yes, Action onYes, bool danger = true,
                           string alt = "", Action? onAlt = null, string no = "Cancel")
    {
        Confirm.title = title; Confirm.body = body; Confirm.yes = yes; Confirm.onYes = onYes; Confirm.danger = danger;
        Confirm.alt = alt; Confirm.onAlt = onAlt; Confirm.no = no;
        pending = true;
    }

    /// <summary>Call once per frame at the end of the main window's Draw.</summary>
    public static void Draw(Vector2 min, Vector2 max)
    {
        const string id = "##commsphereConfirm";
        if (pending) { ImGui.OpenPopup(id); pending = false; Sfx.Request(Sfx.Kind.Open); }
        ImGui.SetNextWindowPos((min + max) / 2, ImGuiCond.Always, new Vector2(0.5f, 0.5f));
        ImGui.PushStyleColor(ImGuiCol.PopupBg, new Vector4(0.02f, 0.07f, 0.18f, 0.97f));
        ImGui.PushStyleColor(ImGuiCol.Border, new Vector4(0.55f, 0.9f, 1f, 0.6f));
        ImGui.PushStyleColor(ImGuiCol.ModalWindowDimBg, new Vector4(0f, 0.02f, 0.06f, 0.6f));
        if (ImGui.BeginPopupModal(id, ImGuiWindowFlags.NoTitleBar | ImGuiWindowFlags.NoMove | ImGuiWindowFlags.AlwaysAutoResize | ImGuiWindowFlags.NoSavedSettings))
        {
            var w = 520 * S;
            var p = ImGui.GetCursorScreenPos() + new Vector2(14 * S, 10 * S);
            using (Use(Menu)) Text(p, title, danger ? new Vector4(1f, 0.55f, 0.5f, 1f) : Gold);
            ImGui.SetCursorScreenPos(p + new Vector2(0, 40 * S));
            WrapAt(p.X + w - 28 * S);
            UText(White, body);
            ImGui.PopTextWrapPos();

            var by = ImGui.GetCursorScreenPos().Y + 18 * S;
            var bx = p.X;
            var close = false;
            if (Options.Plate(yes, new Vector2(bx, by), 190 * S, danger))
            {
                if (!danger) Sfx.Request(Sfx.Kind.Confirm);
                onYes?.Invoke();
                close = true;
            }
            bx += Math.Max(190 * S, 0) + 12 * S;
            if (alt != "")
            {
                if (Options.Plate(alt, new Vector2(bx, by), 170 * S))
                {
                    onAlt?.Invoke();
                    close = true;
                }
                bx += 182 * S;
            }
            if (Options.Plate(no, new Vector2(bx, by), 130 * S) || ImGui.IsKeyPressed(ImGuiKey.Escape))
            {
                Sfx.Request(Sfx.Kind.Back);
                close = true;
            }
            ImGui.SetCursorScreenPos(new Vector2(p.X - 14 * S, by + 32 * S));
            ImGui.Dummy(new Vector2(w, 14 * S));
            if (close)
            {
                onYes = onAlt = null;
                ImGui.CloseCurrentPopup();
            }
            ImGui.EndPopup();
        }
        ImGui.PopStyleColor(3);
    }

    /// <summary>True while the box is up (Esc then belongs to it, not to the window).</summary>
    public static bool IsOpen => pending || ImGui.IsPopupOpen("##commsphereConfirm");
}
