using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Windowing;
using static Commsphere.UI.Blitz;

namespace Commsphere.UI;

/// <summary>
/// NPC speech (TRP3's "NPC speeches"): voice an NPC during a scene. The line goes out as an emote,
/// so everyone around can read it: "Alex Ward | Guard says: "Halt!"". Commsphere players see just the NPC
/// talking: "Guard says: "Halt!"". Open with /sphere npc or the toolbar's NPC button.
/// </summary>
public sealed class NpcWindow : Window
{
    private static readonly string[] Verbs = ["says", "yells", "whispers", "asks", "does something (emote)"];
    private string line = "";

    public NpcWindow() : base("NPC Speech##CommsphereNpc", ImGuiWindowFlags.NoCollapse | ImGuiWindowFlags.NoScrollbar)
    {
        Size = new Vector2(520, 330);
        SizeCondition = ImGuiCond.FirstUseEver;
        SizeConstraints = new WindowSizeConstraints { MinimumSize = new Vector2(440, 300), MaximumSize = new Vector2(1000, 700) };
    }

    public override void Draw()
    {
        GameCursor.Mark();
        S = ImGuiHelpers.GlobalScale;
        var cfg = Plugin.Config;
        var min = ImGui.GetCursorScreenPos();
        var w = ImGui.GetContentRegionAvail().X;
        Options.PushFieldStyle();

        using (Use(Small)) Text(min, "NPC name", Teal);
        ImGui.SetCursorScreenPos(min + new Vector2(0, 18 * S));
        ImGui.SetNextItemWidth(w * 0.55f);
        var n = cfg.NpcName;
        if (ImGui.InputTextWithHint("##npcname", "The guard, Old Marta, A voice...", ref n, 40)) { cfg.NpcName = n; cfg.Save(); }

        var vx = min.X + w * 0.55f + 12 * S;
        using (Use(Small)) Text(new Vector2(vx, min.Y), "How", Teal);
        ImGui.SetCursorScreenPos(new Vector2(vx, min.Y + 18 * S));
        var v = cfg.NpcVerb;
        Options.Dropdown("##npcverb", "How", ref v, Verbs, w - (vx - min.X));
        if (v != cfg.NpcVerb) { cfg.NpcVerb = v; cfg.Save(); }

        var y = min.Y + 58 * S;
        using (Use(Small)) Text(new Vector2(min.X, y), cfg.NpcVerb == 4 ? "What they do" : "What they say", Teal);
        ImGui.SetCursorScreenPos(new Vector2(min.X, y + 18 * S));
        ImGui.InputTextMultiline("##npcline", ref line, 400, new Vector2(w, 70 * S));
        y += 98 * S;

        var msg = Message(cfg.NpcName, cfg.NpcVerb, line);
        var me = Plugin.Ot.LocalPlayer?.Name.TextValue ?? "You";
        using (Use(Small))
        {
            Text(new Vector2(min.X, y), "Commsphere players see:", Soft);
            y = TextWrapped(new Vector2(min.X, y + 18 * S), msg == "" ? "..." : msg[ChatNames.NpcMark.Length..], White, min.X + w) + 6 * S;
            Text(new Vector2(min.X, y), "Everyone else sees:", Soft);
            y = TextWrapped(new Vector2(min.X, y + 18 * S), msg == "" ? "..." : $"{me} {msg}", Soft, min.X + w) + 12 * S;
        }
        Options.PopFieldStyle();

        var ok = msg != "" && System.Text.Encoding.UTF8.GetByteCount(msg) <= 440;
        if (ok && Options.Plate("Send as an emote", new Vector2(min.X, y), 200 * S))
        {
            var cmd = "/em " + msg;
            Plugin.Framework.RunOnFrameworkThread(() =>
            {
                if (!RpTag.Send(cmd)) Plugin.Session.Note("Couldn't send that. Try again in a moment.", true);
            });
            Sfx.Request(Sfx.Kind.Confirm);
            line = "";
        }
        if (!ok && msg != "")
            using (Use(Small)) Text(new Vector2(min.X, y + 8 * S), "That's too long for one chat line. Shorten it a little.", Orange);
        ImGui.SetCursorScreenPos(new Vector2(min.X, y + 40 * S));
        ImGui.Dummy(new Vector2(1, 1));
    }

    /// <summary>"| Guard says: "Halt!"" (the mark lets Commsphere show it as the NPC speaking).</summary>
    public static string Message(string npc, int verb, string text)
    {
        npc = npc.Replace("\n", " ").Trim();
        text = text.Replace("\r", "").Replace("\n", " ").Trim();
        if (npc == "" || text == "")
            return "";
        if (verb == 4)
            return $"{ChatNames.NpcMark}{npc} {text}";
        var said = text.StartsWith('"') ? text : $"\"{text}\"";
        return $"{ChatNames.NpcMark}{npc} {Verbs[Math.Clamp(verb, 0, 3)]}: {said}";
    }
}
