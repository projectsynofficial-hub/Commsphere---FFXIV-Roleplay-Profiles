using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Windowing;
using static Commsphere.UI.Blitz;

namespace Commsphere.UI;

/// <summary>The first time: link your character, say who they are, choose how you like to fight, and try a short quest. Any of it can be left for later.</summary>
public sealed class SetupWindow : Window
{
    private static Configuration Cfg => Plugin.Config;
    private static Session Ses => Plugin.Session;
    private static readonly string[] Steps = ["Your character", "Your profile", "Battles", "A short quest"];
    private int at;
    private string cardFor = "", first = "", last = "", title = "", pronouns = "", about = "";

    public SetupWindow() : base("###CommsphereSetup", ImGuiWindowFlags.NoTitleBar | ImGuiWindowFlags.NoCollapse | ImGuiWindowFlags.AlwaysAutoResize | ImGuiWindowFlags.NoSavedSettings) { RespectCloseHotkey = true; }

    public void Open() { at = Ses.Current == null ? 0 : 1; cardFor = ""; IsOpen = true; BringToFront(); Sfx.Request(Sfx.Kind.Open); }

    public override void OnClose() { if (!Cfg.TutorialSeen) { Cfg.TutorialSeen = true; Cfg.Save(); } }

    public override void PreDraw()
    {
        var vp = ImGui.GetMainViewport();
        ImGui.SetNextWindowPos(vp.Pos + vp.Size * new Vector2(0.5f, 0.42f), ImGuiCond.Appearing, new Vector2(0.5f, 0.5f));
        ImGui.PushStyleColor(ImGuiCol.WindowBg, new Vector4(0.03f, 0.06f, 0.18f, 0.98f));
        ImGui.PushStyleColor(ImGuiCol.Border, new Vector4(0.55f, 0.9f, 1f, 0.6f));
        ImGui.PushStyleVar(ImGuiStyleVar.WindowRounding, 0f);
        ImGui.PushStyleVar(ImGuiStyleVar.WindowBorderSize, 1f);
    }
    public override void PostDraw() { ImGui.PopStyleVar(2); ImGui.PopStyleColor(2); }

    private static void Gap(float h = 6) => ImGui.Dummy(new Vector2(1, h * S));
    private static bool Button(string label, float w)
    {
        var p = ImGui.GetCursorScreenPos();
        var hit = Options.Plate(label, p, w * S);
        ImGui.SetCursorScreenPos(p + new Vector2((w + 12) * S, 0));
        return hit;
    }
    private static void Row(string s) { ImGui.AlignTextToFramePadding(); ImGui.TextColored(Aqua, s); ImGui.SameLine(190 * S); }

    public override void Draw()
    {
        GameCursor.Mark();
        S = ImGuiHelpers.GlobalScale;
        Fs = 1;
        Options.PushFieldStyle();
        ImGui.Dummy(new Vector2(560 * S, 1));
        // where you are in it
        var o = ImGui.GetCursorScreenPos();
        for (var i = 0; i < Steps.Length; i++)
        {
            var p = o + new Vector2((10 + i * 142) * S, 10 * S);
            if (i > 0) DL.AddLine(p - new Vector2(132 * S, 0), p - new Vector2(10 * S, 0), U(i <= at ? Gold : Soft), 1.5f * S);
            Diamond(p, i == at ? 8 : 6, i <= at ? Gold : Soft);
            using (Use(Small)) Text(p + new Vector2(-8 * S, 14 * S), Steps[i], i == at ? White : Soft);
        }
        ImGui.Dummy(new Vector2(1, 48 * S));
        switch (at) { case 0: Link(); break; case 1: Profile(); break; case 2: Battles(); break; default: Quest(); break; }
        Gap(36);
        Options.PopFieldStyle();
        ClearFs();
    }

    private void Next() { Sfx.Request(Sfx.Kind.Confirm); at++; }

    private void Link()
    {
        if (Ses.Current != null) { at = 1; return; }
        using (Use(Menu)) ImGui.TextColored(Gold, $"Link {Session.LocalCharacter()?.Name ?? "your character"}");
        ImGui.TextColored(White, "It proves they're yours, and gives them a profile.");
        Gap();
        if (Button("Link", 150)) Plugin.Main.LinkForSetup();
        if (Button("Later", 130)) IsOpen = false;
    }

    private void Profile()
    {
        if (Ses.Current is not { } c) { at = 0; return; }
        var card = Ses.CardById(c.ActiveCard);
        if (card == null) { ImGui.TextColored(Soft, "Getting your profile..."); Gap(); if (Button("Skip", 130)) Next(); return; }
        if (cardFor != card.Id)
        {
            var k = card.Characteristics;
            (cardFor, first, last, title, pronouns, about) = (card.Id, k.First, k.Last, k.Title, k.Pronouns, card.About.Text);
        }
        using (Use(Menu)) ImGui.TextColored(Gold, "Who are they?");
        Row("Name");
        ImGui.SetNextItemWidth(170 * S); ImGui.InputText("##first", ref first, 40);
        ImGui.SameLine(); ImGui.SetNextItemWidth(180 * S); ImGui.InputText("##last", ref last, 40);
        Row("Title");
        ImGui.SetNextItemWidth(360 * S); ImGui.InputTextWithHint("##title", "Sellsword, Lady, Captain", ref title, 40);
        Row("Pronouns");
        ImGui.SetNextItemWidth(170 * S); ImGui.InputText("##pro", ref pronouns, 30);
        Row("About them");
        ImGui.InputTextMultiline("##about", ref about, 2000, new Vector2(360 * S, 90 * S));
        Gap();
        if (Button("Save and go on", 180))
        {
            var k = card.Clone();
            (k.Characteristics.First, k.Characteristics.Last, k.Characteristics.Title, k.Characteristics.Pronouns, k.About.Text) = (first.Trim(), last.Trim(), title.Trim(), pronouns.Trim(), about.Trim());
            Ses.SaveCard(k);
            Next();
        }
        if (Button("Skip", 130)) Next();
    }

    private void Battles()
    {
        var b = Cfg.Combat;
        var save = false;
        using (Use(Menu)) ImGui.TextColored(Gold, "How do you like to fight?");
        var job = Plugin.Ot.LocalPlayer?.ClassJob.ValueNullable?.Name.ExtractText() ?? "";
        ImGui.TextColored(White, $"Battles take turns, like Final Fantasy X. Your moves are your class's own{(job != "" ? $", so right now you're a {job}" : "")}.");
        Gap();
        var on = b.On;
        Row("RP battles");
        if (ImGui.Checkbox("##on", ref on)) { b.On = on; save = true; }
        if (on)
        {
            var (rand, wild, vs) = (b.Random, b.PostWild, b.PostVs);
            Row("Random battles");
            if (ImGui.Checkbox("Enemies find me as I travel", ref rand)) { b.Random = rand; save = true; }
            if (rand) { Row("Posting in those"); if (Options.Dropdown("##pw", "Posting", ref wild, CombatConfig.Posting, 200 * S)) { b.PostWild = wild; save = true; } }
            Row("Posting with players");
            if (Options.Dropdown("##pv", "Posting", ref vs, CombatConfig.Posting, 200 * S)) { b.PostVs = vs; save = true; }
        }
        if (save) Cfg.Save();
        Gap();
        if (Button("Go on", 150)) Next();
    }

    private void Quest()
    {
        using (Use(Menu)) ImGui.TextColored(Gold, "Try a short quest?");
        ImGui.TextColored(White, "Two minutes, right where you are: a wave, a save point and one easy battle.");
        if (CombatStage.CantStart() is { Length: > 0 } why) ImGui.TextColored(Orange, why);
        Gap();
        if (Button("Start it", 150))
        {
            Sfx.Request(Sfx.Kind.Confirm);
            IsOpen = false;
            Plugin.Main.IsOpen = false;
            Following.TryOut(Starter(), 0);
        }
        if (Button("Done", 130)) IsOpen = false;
    }

    /// <summary>A quest that's only here, made where you're standing. Nothing about it is kept.</summary>
    private static WsItem Starter()
    {
        var me = Plugin.Ot.LocalPlayer!;
        var (x, z) = (me.Position.X + MathF.Sin(me.Rotation) * 3.5f, me.Position.Z + MathF.Cos(me.Rotation) * 3.5f);
        var wave = Plugin.Dm.GetExcelSheet<Lumina.Excel.Sheets.Emote>().FirstOrDefault(e => e.TextCommand.ValueNullable?.Command.ExtractText() == "/wave").RowId;
        var foe = new QuestFoe { Name = "Practice Ladybug", Level = 0 };
        var names = Plugin.Dm.GetExcelSheet<Lumina.Excel.Sheets.BNpcName>(Dalamud.Game.ClientLanguage.English);
        foreach (var l in File.ReadLines(Path.Combine(Plugin.Pi.AssemblyLocation.DirectoryName!, "Data", "enemies.txt")))
        {
            var c = l.Split(' ');
            if (l.StartsWith('#') || c.Length < 2 || !uint.TryParse(c[0], out var n) || !uint.TryParse(c[1], out var id)) continue;
            if (foe.Base == 0) (foe.Base, foe.NameId, foe.Name) = (id, n, "Practice Foe");
            if (!names.TryGetRow(n, out var row) || !row.Singular.ExtractText().Equals("little ladybug", StringComparison.OrdinalIgnoreCase)) continue;
            (foe.Base, foe.NameId, foe.Name) = (id, n, "Practice Ladybug");
            break;
        }
        var q = new WsItem { Kind = "quest", Name = "First Steps" };
        q.Data.Summary = "A quick look at how quests and battles go.";
        q.Data.Steps =
        [
            new QuestStep { Title = "Wave hello", Card = true, Text = "Quests can ask for an emote, a place, an item or a few words.", Goal = new StepGoal { Kind = "emote", Emote = (int)wave }, After = "That's how steps finish: do what they ask and the next one starts." },
            new QuestStep
            {
                Title = "Win the battle", Text = "Pick a move, then who it's for.",
                Goal = new StepGoal { Kind = "battle" },
                Things = [new QuestThing { Act = "save", Look = "orb", Extra = true, Seconds = 0, T = Plugin.Cs.TerritoryType, X = MathF.Round(x, 2), Y = MathF.Round(me.Position.Y, 2), Z = MathF.Round(z, 2) }],
                Fight = new QuestFight { Foes = [foe], Posts = 1, Lines = [new FightLine { At = "start", Text = "It wiggles its wings at you." }] },
                After = "You did it. The save sphere gives back HP and MP whenever you touch it.",
            },
            new QuestStep { Title = "Wave goodbye", Text = "One more wave and that's the quest.", Goal = new StepGoal { Kind = "emote", Emote = (int)wave } },
        ];
        return q;
    }
}
