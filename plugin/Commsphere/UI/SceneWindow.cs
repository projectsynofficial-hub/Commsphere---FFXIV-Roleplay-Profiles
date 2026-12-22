using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Windowing;
using static Commsphere.UI.Blitz;

namespace Commsphere.UI;

/// <summary>
/// The Scene window: start a scene where you are, or join one nearby; see who's in it; roll dice
/// into chat (the same as /roll) and look back over what everyone rolled; and keep a log of the scene on this PC.
/// </summary>
public sealed class SceneWindow : Window
{
    private string title = "";
    private string dice = "1d20";
    private string label = "";

    public SceneWindow() : base("Scene###CommsphereScene", ImGuiWindowFlags.NoCollapse | ImGuiWindowFlags.NoScrollbar)
    {
        Size = new Vector2(460, 520);
        SizeCondition = ImGuiCond.FirstUseEver;
        SizeConstraints = new WindowSizeConstraints { MinimumSize = new Vector2(380, 360), MaximumSize = new Vector2(1000, 1200) };
        RespectCloseHotkey = true;
    }

    public override void OnOpen() { Scenes.WindowOpen = true; Scenes.Refresh(); }
    public override void OnClose() => Scenes.WindowOpen = false;

    public override void Draw()
    {
        GameCursor.Mark();
        S = ImGuiHelpers.GlobalScale;
        var cfg = Plugin.Config;
        Options.PushFieldStyle();
        var w = ImGui.GetContentRegionAvail().X;
        var c = Plugin.Session.Current;
        if (c == null)
        {
            ImGui.TextColored(Soft, "Link this character to Commsphere first.");
            Options.PopFieldStyle();
            return;
        }
        var cur = Scenes.Current;
        if (cur == null)
        {
            using (Use(Menu)) ImGui.TextColored(Gold, "Start a scene here");
            ImGui.TextColored(Soft, "A group roleplaying together, party or not. When it ends,\neveryone who was there gets a page about it in their Journal.");
            ImGui.SetNextItemWidth(w - 90 * S);
            ImGui.InputTextWithHint("##scenetitle", "Smugglers at the Goblet...", ref title, 60);
            ImGui.SameLine();
            if (ImGui.Button("Start")) { Scenes.Start(title.Trim() == "" ? "A scene" : title.Trim(), cfg.SceneListed); title = ""; }
            var listed = cfg.SceneListed;
            if (ImGui.Checkbox("Anyone on your data centre can find it under Tonight", ref listed)) { cfg.SceneListed = listed; cfg.Save(); }
            ImGui.Dummy(new Vector2(1, 10 * S));
            using (Use(Menu)) ImGui.TextColored(Gold, "Scenes where you are");
            if (Scenes.State.Here.Count == 0) ImGui.TextColored(Soft, "None right now.");
            foreach (var h in Scenes.State.Here)
            {
                ImGui.TextColored(White, h.Title);
                ImGui.SameLine();
                ImGui.TextColored(Soft, $"by {h.Owner}  \u00B7  {h.Count} in it");
                ImGui.SameLine(w - 60 * S);
                if (ImGui.SmallButton($"Join##{h.Id}")) Scenes.Act("join", h.Id);
            }
            if (Scenes.Note != "") ImGui.TextColored(Orange, Scenes.Note);
            Options.PopFieldStyle();
            return;
        }

        using (Use(Menu)) ImGui.TextColored(Gold, cur.Title);
        ImGui.TextColored(Soft, $"{cur.Zone}  \u00B7  started by {cur.Owner}");
        ImGui.Dummy(new Vector2(1, 4 * S));
        ImGui.TextColored(Teal, $"In the scene ({cur.Members.Count})");
        var line = string.Join(",  ", cur.Members.Select(m => m.Display + (m.Ic ? "" : " (OOC)")));
        ImGui.PushTextWrapPos(ImGui.GetCursorPosX() + w);
        ImGui.TextColored(White, line);
        ImGui.PopTextWrapPos();

        ImGui.Dummy(new Vector2(1, 8 * S));
        ImGui.TextColored(Teal, "Roll");
        ImGui.SameLine();
        ImGui.TextColored(Soft, "into your current chat channel");
        ImGui.SetNextItemWidth(90 * S);
        ImGui.InputText("##dice", ref dice, 60);
        ImGui.SameLine();
        ImGui.SetNextItemWidth(w - 200 * S);
        ImGui.InputTextWithHint("##rolllabel", "What for (Stealth, Strength...)", ref label, 40);
        ImGui.SameLine();
        if (ImGui.Button("Roll")) RollCommand.Do($"{dice} {label}".Trim());
        foreach (var q in new[] { "1d20", "1d100", "2d6", "1d6" })
        {
            if (ImGui.SmallButton(q)) RollCommand.Do($"{q} {label}");
            ImGui.SameLine();
        }
        ImGui.NewLine();
        // your profile's stats, one button each
        var stats = RollStats.Mine;
        for (var i = 0; i < stats.Count; i++)
        {
            var text = $"{stats[i].Name} {stats[i].Shown}";
            if (i > 0 && ImGui.GetItemRectMax().X + Measure(text).X + 30 * S < ImGui.GetWindowPos().X + w) ImGui.SameLine();
            if (ImGui.SmallButton($"{text}##st{i}")) RollCommand.Do(stats[i].Name);
        }

        ImGui.Dummy(new Vector2(1, 6 * S));
        var listH = ImGui.GetContentRegionAvail().Y - 74 * S;
        if (ImGui.BeginChild("##rolls", new Vector2(w, Math.Max(60 * S, listH))))
        {
            // chat rolls, plus any from people still on 1.0.0, newest first
            var rolls = Scenes.ChatRolls
                .Select(r => (r.At, r.Name, r.Roll.Label, r.Roll.Expr, r.Roll.Total, Dice: r.Roll.Dice + (r.Roll.Mod != 0 ? $" {r.Roll.Mod:+0;-0}" : ""), Col: r.Roll.Nat1 ? Orange : Gold))
                .Concat(cur.Rolls.Select(r => (At: r.Created, r.Name, r.Label, Expr: r.Spec, r.Total, Dice: "[" + string.Join(",", r.Rolls) + "]", Col: Gold)))
                .OrderByDescending(r => r.At).ToList();
            foreach (var r in rolls)
            {
                ImGui.TextColored(White, r.Name);
                ImGui.SameLine();
                ImGui.TextColored(Soft, (r.Label != "" ? r.Label + ": " : "") + r.Expr);
                ImGui.SameLine();
                ImGui.TextColored(r.Col, r.Total.ToString());
                ImGui.SameLine();
                ImGui.TextColored(Dim, r.Dice);
            }
            if (rolls.Count == 0) ImGui.TextColored(Soft, "No rolls yet.");
        }
        ImGui.EndChild();

        var log = cfg.SceneLog;
        if (ImGui.Checkbox("Keep a log of this scene (on this PC only)", ref log)) { cfg.SceneLog = log; cfg.Save(); }
        if (ImGui.Button("Open logs folder"))
        {
            try { Directory.CreateDirectory(Scenes.LogFolder); Dalamud.Utility.Util.OpenLink(Scenes.LogFolder); } catch { /* no explorer */ }
        }
        ImGui.SameLine();
        if (ImGui.Button("Leave")) Scenes.Act("leave", cur.Id);
        if (cur.Owner == c.Name)
        {
            ImGui.SameLine();
            if (ImGui.Button("End scene")) Scenes.Act("end", cur.Id);
        }
        Options.PopFieldStyle();
    }
}

/// <summary>A quick look at an item from a chat link: icon, name in its colour, what it is and who made it.</summary>
public sealed class ItemViewWindow : Window
{
    private WsItem? item;
    private string state = "";

    public ItemViewWindow() : base("Item###CommsphereItemView", ImGuiWindowFlags.NoCollapse | ImGuiWindowFlags.AlwaysAutoResize)
    {
        RespectCloseHotkey = true;
    }

    public void ShowById(string id)
    {
        item = null;
        state = "Looking...";
        IsOpen = true;
        BringToFront();
        Task.Run(async () =>
        {
            try { item = await Plugin.Api.Item(id); state = ""; }
            catch (ApiException e) { state = e.Message; }
            catch { state = "Couldn't reach the server."; }
        });
    }

    public override void Draw()
    {
        GameCursor.Mark();
        S = ImGuiHelpers.GlobalScale;
        if (item == null) { ImGui.TextColored(Soft, state); return; }
        var p = ImGui.GetCursorScreenPos();
        var isz = 56 * S;
        if (item.Icon > 0) GameIcon(item.Icon, p, isz);
        else ImGui.GetWindowDrawList().AddRectFilled(p, p + new Vector2(isz), U(0.05f, 0.2f, 0.4f, 1));
        ImGui.SetCursorScreenPos(p + new Vector2(isz + 12 * S, 0));
        ImGui.BeginGroup();
        using (Use(Menu)) ImGui.TextColored(Workshop.QualityColour(item.Quality), item.Name);
        ImGui.TextColored(Soft, item.IsDoc ? "Document" : item.IsQuest ? "Quest" : $"{Workshop.QualityName(item.Quality)}{(item.Data.Category != "" ? "  \u00B7  " + item.Data.Category : "")}");
        if (item.Maker != "") ImGui.TextColored(Dim, $"Made by {item.Maker} @ {item.MakerWorld}");
        ImGui.EndGroup();
        ImGui.SetCursorScreenPos(new Vector2(p.X, Math.Max(ImGui.GetCursorScreenPos().Y, p.Y + isz + 8 * S)));
        ImGui.PushTextWrapPos(ImGui.GetCursorPosX() + 380 * S);
        var d = item.Data.Description.Trim();
        if (d != "") ImGui.TextColored(White, Workshop.Fill(d));
        if (item.Data.Value != "") ImGui.TextColored(Gold, "Value: " + item.Data.Value);
        ImGui.PopTextWrapPos();
        if (item.Shared && Plugin.Session.Current is { } c && ImGui.Button("Take a copy"))
        {
            var (id, cid) = (item.Id, c.Id);
            Plugin.Session.Act(api => api.ImportItem(id, cid), _ => Workshop.Load(), "It's in your bag.");
        }
    }
}
