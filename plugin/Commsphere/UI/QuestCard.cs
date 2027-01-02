using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Windowing;
using FFXIVClientStructs.FFXIV.Client.System.String;
using FFXIVClientStructs.FFXIV.Client.UI;
using FFXIVClientStructs.FFXIV.Client.UI.Agent;
using FFXIVClientStructs.FFXIV.Component.GUI;
using static Commsphere.UI.Blitz;

namespace Commsphere.UI;

/// <summary>
/// The quest you've clicked, beside the game's map: what it's about, what to do now, and pausing it. The game's own quests open the
/// map from the quest list the same way. It goes when the map does.
/// </summary>
public sealed unsafe class QuestCardWindow : Window
{
    private string id = "";
    private bool sawMap;
    private DateTime opened;

    public QuestCardWindow() : base("###CommsphereQuestCard", ImGuiWindowFlags.NoTitleBar | ImGuiWindowFlags.NoBackground | ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoScrollWithMouse | ImGuiWindowFlags.NoCollapse | ImGuiWindowFlags.NoResize | ImGuiWindowFlags.NoSavedSettings) { RespectCloseHotkey = true; }

    /// <summary>A click on it in the quest list, on the banner, or on the map.</summary>
    public static void Clicked(string what)
    {
        if (Following.Now is not { } p) return;
        if (what == "map") Plugin.QuestCard.Open(p, false); else Plugin.QuestCard.Open(p, true);
    }

    public void Open(QuestProgress p, bool map)
    {
        (id, sawMap, opened) = (p.ItemId, false, DateTime.UtcNow);
        if (map) ShowMap(p);
        IsOpen = true;
        BringToFront();
        Sfx.Request(Sfx.Kind.Open);
    }

    private static AtkUnitBase* Map()
    {
        var m = (AtkUnitBase*)Plugin.Gui.GetAddonByName<AddonAreaMap>("AreaMap");
        return m != null && m->IsVisible ? m : null;
    }

    /// <summary>Where the step you're on wants you. Null when it's nowhere in particular.</summary>
    private static (uint T, float X, float Z)? Spot(QuestProgress p)
    {
        if (Following.Is(p)) return Following.Aim() is { } a ? (a.T, a.X, a.Z) : null;
        return p.Done || p.Quest?.Data.Steps.ElementAtOrDefault(p.Step)?.Goal is not { Territory: > 0 } g ? null : (g.Territory, g.X, g.Z);
    }
    public static bool HasSpot(QuestProgress p) => Spot(p) != null;

    /// <summary>The game's map, on the right zone, with the place circled and the quest's name along the top.</summary>
    public static bool ShowMap(QuestProgress p)
    {
        if (Spot(p) is not { } at || QuestMap.Of(at.T) is not { Map: > 0 } sheet) return false;
        var agent = AgentMap.Instance();
        if (agent == null) return false;
        try
        {
            var radius = Math.Clamp(p.Quest?.Data.Steps.ElementAtOrDefault(p.Step)?.Goal?.Radius ?? 10, 10, 80);
            var tip = Utf8String.FromString(p.Quest?.Name ?? "");
            agent->TempMapMarkerCount = 0;
            agent->AddGatheringTempMarker(4, (int)MathF.Round(at.X), (int)MathF.Round(at.Z), 71003, radius, tip);
            agent->OpenMap(sheet.Map, at.T, p.Quest?.Name ?? "", MapType.GatheringLog);
            tip->Dtor(true);
            return true;
        }
        catch (Exception e) { Plugin.Log.Warning(e, "Commsphere quest: opening the map"); return false; }
    }

    public override void PreDraw()
    {
        var s = ImGuiHelpers.GlobalScale;
        var size = new Vector2(400, 480) * s;
        ImGui.SetNextWindowSize(size);
        var vp = ImGui.GetMainViewport();
        var map = Map();
        if (map != null)
        {
            sawMap = true;
            // on whichever side of the map there's room
            var (a, w) = (new Vector2(map->X, map->Y) + vp.Pos, map->GetScaledWidth(true));
            var right = a.X + w + 4 * s;
            var x = right + size.X <= vp.Pos.X + vp.Size.X ? right : a.X - size.X - 4 * s >= vp.Pos.X ? a.X - size.X - 4 * s : vp.Pos.X + vp.Size.X - size.X;
            ImGui.SetNextWindowPos(new Vector2(x, Math.Clamp(a.Y + 8 * s, vp.Pos.Y, Math.Max(vp.Pos.Y, vp.Pos.Y + vp.Size.Y - size.Y))));
        }
        else
        {
            if (sawMap && (DateTime.UtcNow - opened).TotalSeconds > 0.6) IsOpen = false;      // put away along with the map
            ImGui.SetNextWindowPos(vp.Pos + new Vector2(vp.Size.X - size.X - 380 * s, 120 * s), ImGuiCond.Appearing);
        }
        ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, Vector2.Zero);
    }
    public override void PostDraw() => ImGui.PopStyleVar();

    public override void Draw()
    {
        GameCursor.Mark();
        S = ImGuiHelpers.GlobalScale;
        Fs = 1;
        if (Workshop.Progress(id) is not { Quest: { } it } p) { IsOpen = false; return; }
        var min = ImGui.GetWindowPos();
        var max = min + ImGui.GetWindowSize();
        Backdrop(min, max);
        WindowFrame(min, max);
        var (x, r) = (min.X + 24 * S, max.X - 24 * S);

        // its name, and the way out
        var cx = new Vector2(max.X - 40 * S, min.Y + 18 * S);
        var (close, hov) = Hit("##qcclose", cx, new Vector2(22 * S));
        DL.AddLine(cx + new Vector2(5 * S), cx + new Vector2(17 * S), U(hov ? Gold : White), 2f * S);
        DL.AddLine(cx + new Vector2(17 * S, 5 * S), cx + new Vector2(5 * S, 17 * S), U(hov ? Gold : White), 2f * S);
        if (close) { IsOpen = false; Sfx.Request(Sfx.Kind.Back); }
        var nx = x;
        if (it.Icon > 0) { GameIcon(it.Icon, new Vector2(x, min.Y + 16 * S), 34 * S); nx += 44 * S; }
        using (Use(Menu)) Text(new Vector2(nx, min.Y + 16 * S), Fit(it.Name, cx.X - nx - 8 * S), Gold);
        var runs = Workshop.Runs(p);
        using (Use(Small))
        {
            Text(new Vector2(nx, min.Y + 38 * S), it.Maker == "" ? "" : Fit(Disguise.Of($"by {it.Maker}"), r - nx - 120 * S), Soft);
            TextRight(new Vector2(r, min.Y + 44 * S), State(p), p.Done ? Green : Following.Is(p) ? Aqua : Orange);
        }
        VioletLine(x, r, min.Y + 62 * S);

        var foot = max.Y - 104 * S;
        ImGui.SetCursorScreenPos(new Vector2(x, min.Y + 72 * S));
        if (Blitz.BeginChild("##qcbody", new Vector2(r - x, foot - min.Y - 78 * S)))
        {
            ImGui.PushTextWrapPos(ImGui.GetContentRegionAvail().X - 6 * S);
            using (Use(Small))
            {
                if (runs > 0) UText(Green, Workshop.RunsText(p));
                if (!p.Done && it.Data.Steps.ElementAtOrDefault(p.Step) is { } st)
                {
                    using (Use(Menu)) UText(White, Workshop.Fill(st.Title != "" ? st.Title : $"Step {p.Step + 1}"));
                    if (Workshop.GoalText(st.Goal) is { Length: > 0 } goal) UText(Aqua, goal);
                    if (st.Text != "") Markup(Cues.Shape(st.Text, it), White);
                    if (Following.Is(p) && Following.Left is { } mins) UText(Orange, $"{Math.Ceiling(mins):0} min left.");
                    if (st.Hint != "") UText(Teal, "Hint: " + Workshop.Fill(st.Hint));
                    ImGui.Dummy(new Vector2(1, 6 * S));
                }
                if (it.Data.Summary != "") UText(Soft, Workshop.Fill(it.Data.Summary));
                if (Workshop.RewardText(it.Data) is { Length: > 0 } rw) UText(Gold, "Reward: " + Workshop.Fill(rw));
            }
            ImGui.PopTextWrapPos();
        }
        Blitz.EndChild();

        // the two rows of buttons
        var half = (r - x - 10 * S) / 2;
        var (b1, b2) = (new Vector2(x, foot + 6 * S), new Vector2(x, foot + 48 * S));
        if (p.Done) { if (Options.Plate("Play again", b1, half)) { Workshop.StartOver(p); Following.Follow(p); } }
        else if (Crew.Shares(p) && Crew.Leader is { You: false } who) using (Use(Small)) Text(b1 + new Vector2(0, 8 * S), Fit($"{Disguise.Of(who.Display)} leads it", half), Soft);
        else if (Following.Is(p)) { if (Options.Plate(p.Test ? "Stop testing" : "Pause quest", b1, half)) Workshop.Pause(p); }
        else if (Options.Plate("Resume quest", b1, half)) Following.Follow(p);
        if (Options.Plate("Journal", b1 + new Vector2(half + 10 * S, 0), half)) Plugin.Main.OpenJournal(p.ItemId);
        var left = b2;
        if (Spot(p) != null) { if (Options.Plate("Show on map", left, half)) ShowMap(p); left.X += half + 10 * S; }
        if (!p.Done && Following.Is(p) && it.Data.Steps.ElementAtOrDefault(p.Step)?.Dialogue.Count > 0 && Options.Plate("Talk", left, half)) Plugin.Talk.Play(p, it, p.Step);
        ClearFs();
    }

    public static string State(QuestProgress p) => p.Done ? "Completed" : !Following.Is(p) ? "Paused" : p.Test ? "Testing" : $"Step {p.Step + 1} of {p.Quest?.Data.Steps.Count}";
}
