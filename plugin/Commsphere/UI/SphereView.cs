using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Game.ClientState.Conditions;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Windowing;
using static Commsphere.UI.Blitz;

namespace Commsphere.UI;

/// <summary>
/// The Journal's Spheres: moments people left at spots in the world, within reach of you, and your own. A stash
/// holds things; a sphere holds something that happened. You watch it, nothing leaves it, and you can answer it.
/// </summary>
public sealed partial class MainWindow
{
    private MemorySphere? sphereEdit;     // being written (no Id = a new one)
    private string? sphereSel;
    private static readonly string[] SphereAudiences = ["Anyone", "My FC or team", "People I have a bond with"];
    private static readonly string[] SphereAudienceKeys = ["anyone", "team", "bonds"];

    private void SphereFromMemory(MemoryPage m)
    {
        journalTab = 2;
        Story.LoadMySpheres();
        StartSphere(new MemorySphere { Title = Fit60(m.Title), Lines = [new SphereLine { Speaker = MyRpName(), Text = m.Note.Trim() == "" ? "" : m.Note.Trim()[..Math.Min(400, m.Note.Trim().Length)] }] });
    }

    private static string Fit60(string s) => s.Length <= 60 ? s : s[..60];

    private static string MyRpName()
    {
        var c = Ses.Current;
        return c == null ? "" : Ses.CardById(c.ActiveCard)?.DisplayName(c.Name) ?? c.Name;
    }

    private void StartSphere(MemorySphere s)
    {
        sphereEdit = s;
        Story.Recording = null;
        LoadMyTeams();
        if (!Workshop.MineLoaded) Workshop.LoadCreations();
    }

    private void SpheresTab(float lx, float lw, float top, Vector2 pMin, Vector2 pMax, Vector2 max)
    {
        Story.LookForSpheres();
        if (Story.MySpheres == null) Story.LoadMySpheres();
        Panel(pMin, pMax);
        var here = RpMap.Where();
        var near = Story.NearSpheres.Where(s => !SphereOverlay.Hidden(s)).OrderBy(s => here == null ? 0 : Vector3.Distance(s.Pos, here.Value.Pos)).ToList();
        var mine = Story.MySpheres ?? [];
        var y = top;

        bool Row(MemorySphere s, string right, string key)
        {
            var a = new Vector2(lx, y);
            var b = new Vector2(lx + lw, y + 44 * S);
            var (clicked, hov) = Hit($"##{key}{s.Id}", a, b - a);
            var sel = sphereSel == s.Id && sphereEdit == null;
            if (sel) PickedRow(a, b);
            if (hov) Cursor(new Vector2(a.X - 26 * S, a.Y + 22 * S));
            SphereOverlay.Orb(DL, new Vector2(a.X + 20 * S, a.Y + 22 * S), 11 * S, Cfg.SpheresPlayed.Contains(s.Id) || s.Mine, 1f);
            using (Use(Menu)) Text(new Vector2(a.X + 44 * S, a.Y + 2 * S), Fit(s.Title, lw - 120 * S), hov && !sel ? Gold : White);
            using (Use(Small))
            {
                Text(new Vector2(a.X + 44 * S, a.Y + 24 * S), Fit(s.Mine ? $"{s.Zone}{(s.Ward > 0 ? $", Ward {s.Ward}" : "")}" : $"left by {s.Display}", lw - 120 * S), Soft);
                TextRight(new Vector2(b.X - 8 * S, a.Y + 14 * S), right, Aqua);
            }
            RowLine(a.X, b.X, b.Y);
            y += 48 * S;
            if (clicked) { sphereSel = s.Id; sphereEdit = null; Story.Recording = null; Sfx.Request(Sfx.Kind.Move); }
            return clicked;
        }

        using (Use(Small)) Text(new Vector2(lx, y), "Within reach", Teal);
        y += 24 * S;
        foreach (var s in near.Take(5)) Row(s, here == null ? "" : $"{Vector3.Distance(s.Pos, here.Value.Pos):0} y", "nsp");
        if (near.Count == 0)
        {
            using (Use(Small)) y = TextWrapped(new Vector2(lx, y), $"None within {Story.Reach:0} yalms. They float where they were left, and a map Scan shows them too.", Soft, lx + lw);
            y += 8 * S;
        }
        y += 12 * S;
        using (Use(Small)) Text(new Vector2(lx, y), $"Yours ({mine.Count} of 12)", Teal);
        y += 24 * S;
        foreach (var s in mine)
        {
            if (y + 48 * S > pMax.Y) break;
            Row(s, s.Plays == 1 ? "1 play" : $"{s.Plays} plays", "msp");
        }
        if (mine.Count == 0) using (Use(Small)) Text(new Vector2(lx, y), "You haven't left any.", Soft);

        if (sphereEdit != null) { SphereEditor(pMin, pMax, max, sphereEdit, here); return; }
        var sel2 = near.FirstOrDefault(s => s.Id == sphereSel) ?? mine.FirstOrDefault(s => s.Id == sphereSel);
        if (sel2 == null)
        {
            PanelText(pMin, "", "Leave a moment where it happened. Whoever walks up can play it back, line by line, and leave a few words of their own.\n\nWrite the lines yourself, or press Record and act it out: what you say and emote goes in. Only you are recorded, nobody else.");
            Hints(pMin, max, ("N", "Leave a sphere here", () => StartSphere(new MemorySphere { Lines = [new SphereLine { Speaker = MyRpName() }] })));
            return;
        }
        SphereDetail(pMin, pMax, max, sel2, here);
    }

    private void SphereDetail(Vector2 pMin, Vector2 pMax, Vector2 max, MemorySphere s, RpMap.Place? here)
    {
        var x = pMin.X + 30 * S;
        var right = pMax.X - 30 * S;
        SphereOverlay.Orb(DL, new Vector2(x + 34 * S, pMin.Y + 58 * S), 32 * S, false, 1f);
        using (Use(Blitz.Title)) Text(new Vector2(x + 84 * S, pMin.Y + 24 * S), Fit(s.Title, right - x - 90 * S), Gold);
        using (Use(Small)) Text(new Vector2(x + 84 * S, pMin.Y + 62 * S), $"Left by {s.Display}, {Day(s.Created)}", Soft);
        VioletLine(x - 4 * S, right, pMin.Y + 106 * S);
        var y = pMin.Y + 124 * S;
        void Fact(string k, string v)
        {
            if (v == "") return;
            using (Use(Small)) Text(new Vector2(x, y + 3 * S), k, Teal);
            using (Use(Menu)) Text(new Vector2(x + 120 * S, y), Fit(v, right - x - 130 * S), White);
            y += 30 * S;
        }
        Fact("Where", $"{s.Zone}{(s.Ward > 0 ? $", Ward {s.Ward}" : "")}{(s.Plot > 0 ? $", Plot {s.Plot}" : "")}, {s.World}");
        Fact("For", s.Audience switch { "team" => s.TeamName == "" ? "their FC or team" : s.TeamName, "bonds" => $"people {(s.Mine ? "you have" : "they have")} a bond with", _ => "anyone" });
        if (s.KeyName != "") Fact("Needs", $"{s.KeyName} in your bag");
        if (s.HiddenScan) Fact("Hidden", "only found by walking up to it");
        if (s.Mature) Fact("Rating", "18+");
        Fact("Replies", s.Replies.ToString());
        if (s.Mine)
        {
            y += 8 * S;
            foreach (var l in s.Lines)
            {
                if (y > pMax.Y - 60 * S) { using (Use(Small)) Text(new Vector2(x, y), "...", Soft); break; }
                using (Use(Small)) Text(new Vector2(x, y + 2 * S), Fit(l.Speaker, 112 * S), Gold);
                y = TextWrapped(new Vector2(x + 120 * S, y), l.Text, White, right) + 6 * S;
            }
        }
        var inReach = here != null && Vector3.Distance(s.Pos, here.Value.Pos) <= Story.Reach && here.Value.Territory == s.Territory;
        var hints = new List<(string, string, Action)>();
        if (inReach || s.Mine) hints.Add(("P", "Play", () => Story.Play(s)));
        if (s.Mine)
        {
            hints.Add(("E", "Edit", () => StartSphere(s.Clone())));
            hints.Add(("D", "Take it back", () => Confirm.Ask($"Take back \"{s.Title}\"?", "It disappears from the world, with every reply people left in it.", "Take it back",
                () => Ses.Act(api => api.TakeBackSphere(s.Id), _ => { sphereSel = null; Story.SpheresChanged(); }, "The sphere is gone."))));
        }
        hints.Add(("N", "Leave a sphere here", () => StartSphere(new MemorySphere { Lines = [new SphereLine { Speaker = MyRpName() }] })));
        Hints(pMin, max, hints.ToArray());
    }

    private void SphereEditor(Vector2 pMin, Vector2 pMax, Vector2 max, MemorySphere d, RpMap.Place? here)
    {
        using (Use(Blitz.Title)) Text(pMin + new Vector2(30, 18) * S, d.Id == "" ? "New sphere" : "Edit sphere", White);
        var recording = Story.Recording != null;
        if (recording)
        {
            var on = (int)(ImGui.GetTime() * 2) % 2 == 0;
            using (Use(Menu)) TextRight(new Vector2(pMax.X - 40 * S, pMin.Y + 26 * S), "Recording what you say and emote", on ? Red : Red with { W = 0.55f });
        }
        VioletLine(pMin.X + 26 * S, pMax.X - 26 * S, pMin.Y + 60 * S);
        ImGui.SetCursorScreenPos(new Vector2(pMin.X + 10 * S, pMin.Y + 68 * S));
        Options.PushFieldStyle();
        if (ImGui.BeginChild("##sphedit", new Vector2(pMax.X - pMin.X - 20 * S, pMax.Y - pMin.Y - 78 * S)))
        {
            ImGui.SetWindowFontScale(Blitz.Fs);
            var x0 = pMin.X + 30 * S;
            var x1 = pMax.X - 40 * S;
            var y = ImGui.GetCursorScreenPos().Y + 4 * S;
            using (Use(Small)) Text(new Vector2(x0, y), "Title", Teal);
            ImGui.SetCursorScreenPos(new Vector2(x0, y + 18 * S));
            ImGui.SetNextItemWidth(x1 - x0);
            var title = d.Title;
            if (ImGui.InputTextWithHint("##sptitle", "The night before the finals", ref title, 60)) d.Title = title;
            y += 58 * S;

            using (Use(Small)) Text(new Vector2(x0, y), $"What it plays ({d.Lines.Count} of {Story.MaxLines} lines). Leave who's speaking empty for narration.", Teal);
            y += 22 * S;
            var drop = -1;
            for (var i = 0; i < d.Lines.Count; i++)
            {
                var l = d.Lines[i];
                ImGui.PushID($"spl{i}");
                ImGui.SetCursorScreenPos(new Vector2(x0, y));
                ImGui.SetNextItemWidth(150 * S);
                var sp = l.Speaker;
                if (ImGui.InputTextWithHint("##who", "Who", ref sp, 40)) l.Speaker = sp;
                ImGui.SetCursorScreenPos(new Vector2(x0 + 158 * S, y));
                ImGui.SetNextItemWidth(x1 - x0 - 158 * S - 40 * S);
                var tx = l.Text;
                if (ImGui.InputTextWithHint("##said", "What they say", ref tx, 400)) l.Text = tx;
                ImGui.SetCursorScreenPos(new Vector2(x1 - 32 * S, y));
                if (Options.Btn("X")) drop = i;
                ImGui.PopID();
                y += 36 * S;
            }
            if (drop >= 0) d.Lines.RemoveAt(drop);
            y += 4 * S;
            if (d.Lines.Count < Story.MaxLines && Options.Plate("+ Line", new Vector2(x0, y), 110 * S))
                d.Lines.Add(new SphereLine { Speaker = d.Lines.LastOrDefault()?.Speaker ?? MyRpName() });
            if (Options.Plate(recording ? "Stop recording" : "Record", new Vector2(x0 + 122 * S, y), 150 * S, recording))
            {
                if (recording) Story.Recording = null;
                else
                {
                    d.Lines.RemoveAll(l => l.Text.Trim() == "");
                    Story.Recording = d.Lines;
                }
                Sfx.Request(recording ? Sfx.Kind.OffAir : Sfx.Kind.OnAir);
            }
            y += 50 * S;

            using (Use(Small)) Text(new Vector2(x0, y), "Who can find it", Teal);
            ImGui.SetCursorScreenPos(new Vector2(x0, y + 18 * S));
            var half = (x1 - x0 - 20 * S) / 2;
            var aud = Math.Max(0, Array.IndexOf(SphereAudienceKeys, d.Audience));
            Options.Dropdown("##spaud", "Who can find it", ref aud, SphereAudiences, half);
            d.Audience = SphereAudienceKeys[aud];
            if (d.Audience == "team")
            {
                using (Use(Small)) Text(new Vector2(x0 + half + 20 * S, y), "Which", Teal);
                ImGui.SetCursorScreenPos(new Vector2(x0 + half + 20 * S, y + 18 * S));
                if (joinedTeams.Count == 0) ImGui.TextColored(Orange, "You aren't in an FC or team here.");
                else
                {
                    var ti = Math.Max(0, joinedTeams.FindIndex(t => t.Id == d.TeamId));
                    Options.Dropdown("##spteam", "Which", ref ti, joinedTeams.Select(t => t.Name).ToArray(), half);
                    d.TeamId = joinedTeams[Math.Clamp(ti, 0, joinedTeams.Count - 1)].Id;
                }
            }
            y += 60 * S;
            using (Use(Small)) Text(new Vector2(x0, y), "Needs an item to play", Teal);
            ImGui.SetCursorScreenPos(new Vector2(x0, y + 18 * S));
            var things = Workshop.Mine.Where(i => !i.IsQuest).ToList();
            var ki = things.FindIndex(i => i.Id == d.KeyItem) + 1;
            Options.Dropdown("##spkey", "Needs an item", ref ki, new[] { "No" }.Concat(things.Select(i => i.Name)).ToArray(), half);
            d.KeyItem = ki > 0 && ki <= things.Count ? things[ki - 1].Id : "";
            y += 58 * S;
            if (TickBox("##sphid", "Hidden: only found by walking up to it", d.HiddenScan, new Vector2(x0, y), 420 * S)) d.HiddenScan = !d.HiddenScan;
            y += 32 * S;
            if (TickBox("##sp18", "18+", d.Mature, new Vector2(x0, y), 120 * S)) d.Mature = !d.Mature;
            y += 40 * S;
            ImGui.SetCursorScreenPos(new Vector2(x0, y));
            ImGui.Dummy(new Vector2(1, 1));
        }
        ImGui.EndChild();
        Options.PopFieldStyle();

        var place = here == null ? "" : here.Value.Zone;
        Hints(pMin, max,
            ("S", d.Id == "" ? "Leave it here" : "Save", () =>
            {
                if (Ses.Current is not { } c) return;
                if (d.Lines.All(l => l.Text.Trim() == "")) { Ses.Note("Write at least one line.", true); return; }
                if (d.Audience == "team" && d.TeamId == "") { Ses.Note("Pick an FC or team.", true); return; }
                Story.Recording = null;
                void Done() { sphereEdit = null; sphereSel = null; Story.SpheresChanged(); }
                if (d.Id != "") Ses.Act(api => api.EditSphere(d), _ => Done(), "Saved.");
                else if (here is { } p) Ses.Act(api => api.LeaveSphere(d, c.Id, p), _ => Done(), $"Left in {place}.");
                else Ses.Note("Step into the world first.", true);
            }),
            ("P", "Preview", () => Plugin.Talk.PlayMemory(d.Title == "" ? "A memory" : d.Title, d.Lines.Where(l => l.Text.Trim() != "").ToList(), () => { })),
            ("B", "Cancel", () => { sphereEdit = null; Story.Recording = null; }));
    }
}

/// <summary>Spheres in the world itself: a small glowing orb where each one was left. Up close, click it to play.</summary>
public static class SphereOverlay
{
    private const float Sight = 45f;

    public static bool Hidden(MemorySphere s) =>
        s.Mature && Plugin.Config.MatureFilter && !s.Mine || Plugin.Config.Ignored.Contains(Configuration.Key(s.Owner, s.OwnerWorld));

    public static void Draw()
    {
        if (!Plugin.Config.ShowSpheres || !Plugin.Cs.IsLoggedIn || Story.ZoneSpheres.Count == 0) return;
        var c = Plugin.Cond;
        if (c[ConditionFlag.InCombat] || c[ConditionFlag.OccupiedInCutSceneEvent] || c[ConditionFlag.WatchingCutscene] || c[ConditionFlag.WatchingCutscene78]
            || c[ConditionFlag.BetweenAreas] || c[ConditionFlag.BetweenAreas51] || c[ConditionFlag.BoundByDuty] || Plugin.Talk.IsOpen) return;
        var me = Plugin.Ot.LocalPlayer;
        if (me == null || Plugin.Cs.TerritoryType == 0) return;
        var seen = Story.ZoneSpheres.Where(s => s.Territory == Plugin.Cs.TerritoryType && !Hidden(s))
            .Select(s => (S: s, D: Vector3.Distance(me.Position, s.Pos))).Where(t => t.D < Sight).OrderByDescending(t => t.D).ToList();
        if (seen.Count == 0) return;
        var ward = RpMap.Where()?.Ward ?? 0;
        var dl = ImGui.GetBackgroundDrawList();
        var k = ImGuiHelpers.GlobalScale;
        foreach (var (s, d) in seen)
        {
            if (s.Ward != ward) continue;
            var bob = MathF.Sin((float)ImGui.GetTime() * 1.4f + s.X) * 0.06f;
            if (!Plugin.Gui.WorldToScreen(s.Pos + new Vector3(0, 1.25f + bob, 0), out var at)) continue;
            var r = Math.Clamp(190f / Math.Max(d, 1f), 5f, 24f) * k;
            var played = s.Mine || Plugin.Config.SpheresPlayed.Contains(s.Id);
            var fade = Math.Clamp((Sight - d) / 12f, 0f, 1f);
            Orb(dl, at, r, played, fade);
            if (d > Story.Reach) continue;

            // within reach: its title, and it can be clicked
            ImGui.SetNextWindowPos(at - new Vector2(r * 1.5f), ImGuiCond.Always);
            ImGui.SetNextWindowSize(new Vector2(r * 3f), ImGuiCond.Always);
            ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, Vector2.Zero);
            ImGui.PushStyleVar(ImGuiStyleVar.WindowMinSize, Vector2.One);
            var open = ImGui.Begin($"##sphere{s.Id}", ImGuiWindowFlags.NoDecoration | ImGuiWindowFlags.NoBackground | ImGuiWindowFlags.NoSavedSettings |
                                                   ImGuiWindowFlags.NoFocusOnAppearing | ImGuiWindowFlags.NoNav | ImGuiWindowFlags.NoMove | ImGuiWindowFlags.NoBringToFrontOnFocus);
            ImGui.PopStyleVar(2);
            var hov = false;
            if (open)
            {
                if (ImGui.InvisibleButton("##play", new Vector2(r * 3f))) { Sfx.Request(Sfx.Kind.Confirm); Story.Play(s); }
                hov = ImGui.IsItemHovered();
            }
            ImGui.End();
            var t = Disguise.Of(s.Title);
            var ts = ImGui.CalcTextSize(t);
            var tp = new Vector2(at.X - ts.X / 2, at.Y + r * 1.5f + 4 * k);
            dl.AddText(tp + new Vector2(1, 1), ImGui.GetColorU32(new Vector4(0, 0.03f, 0.1f, 0.9f)), t);
            dl.AddText(tp, ImGui.GetColorU32(hov ? Gold : White), t);
            if (hov)
            {
                var by = s.KeyName != "" && !s.Mine ? $"{Disguise.Of(s.Display)}  (needs {s.KeyName})" : Disguise.Of(s.Display);
                var bs = ImGui.CalcTextSize(by);
                dl.AddText(new Vector2(at.X - bs.X / 2 + 1, tp.Y + ts.Y + 1), ImGui.GetColorU32(new Vector4(0, 0.03f, 0.1f, 0.9f)), by);
                dl.AddText(new Vector2(at.X - bs.X / 2, tp.Y + ts.Y), ImGui.GetColorU32(Soft), by);
            }
        }
    }

    /// <summary>A memory sphere: glass with a slow swirl of light in it. One you haven't played glows gold at the rim.</summary>
    public static void Orb(ImDrawListPtr dl, Vector2 c, float r, bool played, float fade)
    {
        uint Col(float x, float y, float z, float a) => ImGui.GetColorU32(new Vector4(x, y, z, a * fade));
        var t = (float)ImGui.GetTime();
        for (var i = 3; i >= 1; i--) dl.AddCircleFilled(c, r * (1f + i * 0.17f), played ? Col(0.45f, 0.75f, 1f, 0.07f) : Col(0.7f, 0.85f, 1f, 0.1f), 28);
        dl.AddCircleFilled(c, r, Col(0.05f, 0.09f, 0.3f, 0.93f), 28);
        dl.AddCircleFilled(c + new Vector2(0, r * 0.22f), r * 0.74f, Col(0.2f, 0.35f, 0.85f, 0.55f), 24);
        for (var i = 0; i < 3; i++)
        {
            var a = t * 0.9f + i * 2.1f;
            var p = c + new Vector2(MathF.Cos(a) * r * 0.45f, MathF.Sin(a * 1.3f) * r * 0.35f);
            dl.AddCircleFilled(p, r * 0.27f, Col(0.55f, 0.9f, 1f, 0.3f), 14);
        }
        dl.AddCircleFilled(c - new Vector2(r * 0.34f, r * 0.4f), r * 0.2f, Col(1, 1, 1, 0.85f), 12);
        var pulse = 0.7f + 0.3f * MathF.Sin(t * 2.4f);
        dl.AddCircle(c, r, played ? Col(0.6f, 0.85f, 1f, 0.75f) : Col(1f, 0.8f, 0.35f, pulse), 28, Math.Max(1.2f, r * 0.08f));
    }
}

/// <summary>After a sphere has played: what others said to it, and room for your own few words.</summary>
public sealed class SphereWindow : Window
{
    private MemorySphere? sphere;
    private string text = "";
    private string report = "";

    public SphereWindow() : base("Memory Sphere###CommsphereSphere", ImGuiWindowFlags.NoCollapse)
    {
        Size = new Vector2(460, 420);
        SizeCondition = ImGuiCond.FirstUseEver;
        SizeConstraints = new WindowSizeConstraints { MinimumSize = new Vector2(360, 280), MaximumSize = new Vector2(900, 1000) };
        RespectCloseHotkey = true;
    }

    public void Show(MemorySphere s) { sphere = s; text = ""; report = ""; IsOpen = true; BringToFront(); }

    public override void Draw()
    {
        GameCursor.Mark();
        S = ImGuiHelpers.GlobalScale;
        if (sphere is not { } s) { IsOpen = false; return; }
        Options.PushFieldStyle();
        var w = ImGui.GetContentRegionAvail().X;
        using (Use(Menu)) ImGui.TextColored(Gold, s.Title);
        ImGui.TextColored(Soft, Disguise.Of($"Left by {s.Display} in {s.Zone}"));
        ImGui.Dummy(new Vector2(1, 4 * S));
        if (ImGui.BeginChild("##said", new Vector2(w, Math.Max(60 * S, ImGui.GetContentRegionAvail().Y - 112 * S))))
        {
            ImGui.PushTextWrapPos(ImGui.GetCursorPosX() + w - 20 * S);
            foreach (var r in s.Said)
            {
                ImGui.TextColored(Aqua, Disguise.Of(r.Display));
                ImGui.SameLine();
                ImGui.TextColored(Dim, DateTimeOffset.FromUnixTimeMilliseconds(r.Created).ToLocalTime().ToString("d MMM"));
                if (r.Mine || s.Mine)
                {
                    ImGui.SameLine();
                    if (Options.SmallBtn($"Remove##{r.Id}"))
                        Plugin.Session.Act(api => api.RemoveReply(s.Id, r.Id), _ => s.Said.Remove(r), "Removed.");
                }
                UText(White, r.Text);
                ImGui.Dummy(new Vector2(1, 6 * S));
            }
            if (s.Said.Count == 0) ImGui.TextColored(Soft, "Nobody has answered it yet.");
            ImGui.PopTextWrapPos();
        }
        ImGui.EndChild();
        ImGui.InputTextMultiline("##reply", ref text, 300, new Vector2(w, 54 * S));
        if (Options.Btn("Leave a reply") && text.Trim().Length >= 2 && Plugin.Session.Current is { } c && RpMap.Where() is { } p)
        {
            var t = text.Trim();
            Plugin.Session.Act(api => api.ReplySphere(s.Id, c.Id, p, t), full => { sphere = full; text = ""; }, "Left in the sphere.");
        }
        ImGui.SameLine();
        if (Options.Btn("Play again")) { IsOpen = false; Plugin.Talk.PlayMemory(s.Title, s.Lines, () => Show(s)); }
        if (!s.Mine)
        {
            ImGui.SameLine();
            if (Options.Btn("Report")) ImGui.OpenPopup("spherereport");
        }
        if (ImGui.BeginPopup("spherereport"))
        {
            Options.VioletTitle("Report this sphere");
            ImGui.InputTextMultiline("##spreason", ref report, 500, new Vector2(420 * S, 80 * S));
            if (Options.Btn("Send report") && report.Trim().Length >= 3)
            {
                var why = report.Trim();
                Plugin.Session.Act(api => api.ReportSphere(s, why), null, "Report sent. Thank you.");
                ImGui.CloseCurrentPopup();
            }
            ImGui.EndPopup();
        }
        if (Plugin.Session.MessageIsError) ImGui.TextColored(Red, Plugin.Session.Message);
        Options.PopFieldStyle();
    }
}
