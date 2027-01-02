using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Windowing;
using static Commsphere.UI.Blitz;

namespace Commsphere.UI;

/// <summary>
/// Being in somebody's quest: who's asking, what you'll look like and say, and who gets to see it. It also asks before a quest's
/// mods are downloaded, and whether to keep them once it's over.
/// </summary>
public sealed class PartsWindow : Window
{
    private static Configuration Cfg => Plugin.Config;
    private bool list;                           // your parts, rather than a question
    private List<QuestRole> mine = [];
    private string asks = "bonds", note = "", open = "";
    private bool loading, sending;
    private RoleEdit? edit;
    private bool always;

    private sealed class RoleEdit
    {
        public string Shown = "";
        public int Scope, Mods;
        public bool Adult, Live = true;
        public RoleLook? Look;
        public List<RoleMove>? Moves;
        public List<RoleLine> Lines = [];
        public bool Resend;                      // what you're wearing goes up again
    }

    private static readonly string[] ScopeKeys = ["quest", "bonds", "fc", "all"];
    private static readonly string[] ScopeNames = ["Whoever can play it now", "My bonds", "My Free Company", "Everyone"];
    private static readonly string[] ModNames = ["Nobody, leave my mods out", "Whoever can play it now", "My bonds", "My Free Company", "Everyone"];
    public static readonly string[] AskKeys = ["anyone", "fc", "bonds", "nobody"];
    public static readonly string[] AskNames = ["Anyone", "My Free Company", "My bonds", "Nobody"];
    private static readonly (string At, string Name)[] When = [("start", "The battle begins"), ("move", "They use a move"), ("hit", "They take a big hit"), ("half", "They're at half HP"), ("ko", "They knock somebody out"), ("won", "They win"), ("lost", "They're beaten")];

    public PartsWindow() : base("###CommsphereParts", ImGuiWindowFlags.NoTitleBar | ImGuiWindowFlags.NoCollapse | ImGuiWindowFlags.NoSavedSettings) { RespectCloseHotkey = true; }

    /// <summary>There's something to ask.</summary>
    public void Open() { list = false; always = false; IsOpen = true; BringToFront(); Sfx.Request(Sfx.Kind.Open); }
    public void List() { list = true; IsOpen = true; BringToFront(); Load(); Sfx.Request(Sfx.Kind.Open); }

    public override void OnClose()
    {
        if (list) return;
        // closing it isn't a yes
        if (Roles.Asks != null) Roles.Answer(false);
        Roles.Tidied(false);
    }

    private bool Question => !list && (Roles.Asks != null || Roles.Tidy != null);

    public override void PreDraw()
    {
        if (!list && !Question) IsOpen = false;
        var vp = ImGui.GetMainViewport();
        ImGui.SetNextWindowPos(vp.Pos + vp.Size * new Vector2(0.5f, 0.42f), ImGuiCond.Appearing, new Vector2(0.5f, 0.5f));
        Flags = ImGuiWindowFlags.NoTitleBar | ImGuiWindowFlags.NoCollapse | ImGuiWindowFlags.NoSavedSettings | (list ? 0 : ImGuiWindowFlags.AlwaysAutoResize);
        if (list) ImGui.SetNextWindowSize(new Vector2(680, 640) * ImGuiHelpers.GlobalScale, ImGuiCond.Appearing);
        ImGui.PushStyleColor(ImGuiCol.WindowBg, new Vector4(0.03f, 0.06f, 0.18f, 0.97f));
        ImGui.PushStyleColor(ImGuiCol.Border, new Vector4(0.55f, 0.9f, 1f, 0.6f));
        ImGui.PushStyleVar(ImGuiStyleVar.WindowRounding, 0f);
        ImGui.PushStyleVar(ImGuiStyleVar.WindowBorderSize, 1f);
    }

    public override void PostDraw() { ImGui.PopStyleVar(2); ImGui.PopStyleColor(2); }

    private static void Title(string s) { using (Use(Menu)) ImGui.TextColored(Gold, s); ImGui.Dummy(new Vector2(1, 2 * S)); }
    private static void Gap(float h = 6) => ImGui.Dummy(new Vector2(1, h * S));
    private static bool Button(string label, float w, bool danger = false)
    {
        var p = ImGui.GetCursorScreenPos();
        var hit = Options.Plate(label, p, w * S, danger);
        ImGui.SetCursorScreenPos(p + new Vector2((w + 12) * S, 0));
        return hit;
    }
    private static void EndButtons() => ImGui.Dummy(new Vector2(1, 36 * S));
    public static string Size(long b) => b >= 1048576 ? $"{b / 1048576.0:0.#} MB" : $"{Math.Max(1, b / 1024)} KB";

    public override void Draw()
    {
        GameCursor.Mark();
        S = ImGuiHelpers.GlobalScale;
        Fs = 1;
        Options.PushFieldStyle();
        if (list) Parts();
        else if (Roles.Asks is { } a) Ask(a);
        else if (Roles.Tidy is { } t) Tidy(t);
        Options.PopFieldStyle();
        ClearFs();
    }

    private static void Ask(Roles.Offer a)
    {
        ImGui.Dummy(new Vector2(470 * S, 1));
        Title("This quest has modded characters");
        foreach (var r in a.Who)
        {
            ImGui.TextColored(White, "   " + Disguise.Of(r.Shown == "" ? "Somebody" : r.Shown));
            ImGui.SameLine(300 * S);
            ImGui.TextColored(Soft, Size(r.Pack!.Bytes) + (r.Pack.Adult ? ", revealing" : ""));
        }
        Gap(4);
        ImGui.TextColored(Soft, "Without them, they're in their normal look.\nYou can change this from the quest in your Journal.");
        Gap();
        if (Button($"Download {Size(a.Bytes)}", 210)) { Sfx.Request(Sfx.Kind.Confirm); Roles.Answer(true); }
        if (Button("Play without mods", 190)) { Sfx.Request(Sfx.Kind.Back); Roles.Answer(false); }
        EndButtons();
    }

    private void Tidy((string Item, string Name, long Bytes) t)
    {
        ImGui.Dummy(new Vector2(440 * S, 1));
        Title("Delete this quest's mods?");
        ImGui.TextColored(White, $"{t.Name}: {Size(t.Bytes)}");
        ImGui.Checkbox("Always delete them when I finish", ref always);
        Gap();
        void Done(bool gone) { if (always) { Cfg.RoleModsDrop = gone; Cfg.Save(); } Roles.Tidied(gone); }
        if (Button("Delete", 150)) { Sfx.Request(Sfx.Kind.Confirm); Done(true); }
        if (Button("Keep", 130)) { Sfx.Request(Sfx.Kind.Back); always = false; Done(false); }
        EndButtons();
    }

    // ---------- your parts ----------

    private void Go<T>(Func<Task<T>> ask, Action<T> then)
    {
        loading = true;
        note = "";
        Task.Run(async () =>
        {
            Action after;
            try { var r = await ask(); after = () => then(r); }
            catch (ApiException e) { after = () => note = e.Message; }
            catch (Exception e) { Plugin.Log.Warning(e, "Commsphere quest: parts"); after = () => note = "That didn't work. Details are in /xllog."; }
            await Plugin.Framework.RunOnFrameworkThread(() => { loading = false; after(); });
        });
    }

    private void Load()
    {
        if (Plugin.Session.Current is not { } c) { note = "Sign in first."; return; }
        Go(() => Plugin.Api.MyRoles(c.Id), r => { (mine, asks) = (r.Results, r.Asks); if (mine.All(m => m.Id != open)) (open, edit) = ("", null); });
    }

    private void Parts()
    {
        Title("Your parts in quests");
        var at = Math.Max(0, Array.IndexOf(AskKeys, asks));
        ImGui.AlignTextToFramePadding();
        ImGui.TextColored(White, "Who can ask you");
        ImGui.SameLine(170 * S);
        if (Options.Dropdown("##asks", "Who can ask you", ref at, AskNames, 200 * S) && Plugin.Session.Current is { } c) { asks = AskKeys[at]; var say = asks; Go(() => Plugin.Api.RoleAsks(c.Id, say), _ => { }); }
        ImGui.SameLine();
        if (Options.SmallBtn("Refresh")) Load();
        ImGui.SameLine();
        if (Options.SmallBtn("Close")) IsOpen = false;
        if (note != "") ImGui.TextColored(Orange, note);
        else if (sending) ImGui.TextColored(Aqua, "Sending your mods. This can take a few minutes, and you can carry on playing.");
        Gap(4);
        if (!ImGui.BeginChild("##parts", new Vector2(0, 0))) { ImGui.EndChild(); return; }
        if (mine.Count == 0) ImGui.TextColored(Soft, loading ? "Looking..." : "Nobody's asked you to be in a quest yet.");
        foreach (var r in mine.ToList())
        {
            ImGui.PushID(r.Id);
            using (Use(Menu)) ImGui.TextColored(r.State == "asked" ? Gold : LightAqua, $"{r.Title}, in {r.Quest}");
            ImGui.TextColored(Soft, Disguise.Of($"{r.Maker} @ {r.MakerWorld}") + (r.State == "asked" ? " wants you to be one of its enemies." : r.Gone ? ". The quest's been deleted." : $". {(r.Pack != null ? $"With your mods, {Size(r.Pack.Bytes)}." : "Without your mods.")}"));
            if (r.State == "asked" && r.Note != "") { WrapAt(ImGui.GetCursorScreenPos().X + 620 * S); UText(White, $"\"{r.Note}\""); ImGui.PopTextWrapPos(); }
            if (r.Wider) { WrapAt(ImGui.GetCursorScreenPos().X + 620 * S); UText(Orange, "Its maker has opened it to more people since you agreed, so nobody new sees you. Open it and save to say yes to that, or leave it."); ImGui.PopTextWrapPos(); }
            if (open != r.Id)
            {
                if (Options.SmallBtn(r.State == "asked" ? "Yes, set it up" : "Open")) Begin(r);
                ImGui.SameLine();
                if (r.State == "asked") { if (Options.SmallBtn("No thanks")) Go(() => Plugin.Api.SaveRole(r.Id, new { yes = false }), _ => Load()); }
                else if (Options.SmallBtn("Take it back")) Go(() => Plugin.Api.DropRole(r.Id), _ => { Cfg.RolePosts.Remove(r.Id); Cfg.Save(); Load(); });
            }
            else if (edit is { } e) Edit(r, e);
            Gap(4); ImGui.Separator(); Gap(4);
            ImGui.PopID();
        }
        ImGui.EndChild();
    }

    private void Begin(QuestRole r)
    {
        open = r.Id;
        edit = new RoleEdit
        {
            Shown = r.Shown != "" ? r.Shown : Plugin.Session.Current is { } c && Plugin.Session.Me?.Cards.FirstOrDefault(k => k.Id == c.ActiveCard) is { } card ? card.DisplayName(c.Name) : "",
            Scope = Math.Max(0, Array.IndexOf(ScopeKeys, r.Scope)), Mods = Array.IndexOf(ScopeKeys, r.ModScope) + 1, Adult = r.Adult, Live = r.Live, Lines = [.. r.Lines],
        };
        if (!r.Ready) Snap(edit);
    }

    private void Snap(RoleEdit e)
    {
        e.Look = Roles.Mine();
        e.Moves = e.Look == null ? null : Roles.Moves();
        e.Resend = true;
        note = e.Look == null ? "You couldn't be seen properly just then. Stand still somewhere, with your own body showing, and try again." : "";
    }

    private void Edit(QuestRole r, RoleEdit e)
    {
        void Row(string s) { ImGui.AlignTextToFramePadding(); ImGui.TextColored(Aqua, s); ImGui.SameLine(190 * S); }
        Gap(2);
        Row("They're called");
        ImGui.SetNextItemWidth(260 * S);
        ImGui.InputText("##shown", ref e.Shown, 40);
        Row("How you look");
        var job = e.Look != null && Plugin.Dm.GetExcelSheet<Lumina.Excel.Sheets.ClassJob>().TryGetRow((uint)e.Look.Job, out var j) ? j.Name.ExtractText() : "";
        ImGui.TextColored(White, e.Look != null ? $"As you are now{(job != "" ? $", {job}, {e.Moves?.Count ?? 0} moves" : "")}" : "As you were when you last set it");
        ImGui.SameLine();
        if (Options.SmallBtn("Use how I look now")) Snap(e);
        Row("Who sees you");
        Options.Dropdown("##scope", "Who sees you", ref e.Scope, ScopeNames, 260 * S);
        Row("Who gets your mods");
        Options.Dropdown("##mods", "Who gets your mods", ref e.Mods, ModNames, 260 * S);
        if (e.Mods > 0)
        {
            ImGui.SetCursorPosX(ImGui.GetCursorPosX() + 180 * S);
            ImGui.TextColored(Soft, r.Pack != null && !e.Resend ? $"{Size(r.Pack.Bytes)} sent already." : "The files you're wearing get sent, up to 95 MB. They're asked before\nthey download them. Leave out anything that can't be shared.");
            ImGui.SetCursorPosX(ImGui.GetCursorPosX() + 180 * S);
            ImGui.Checkbox("It's revealing", ref e.Adult);
        }
        Row("When you're there");
        ImGui.Checkbox("Play it yourself if you're in the group", ref e.Live);
        Gap();
        ImGui.TextColored(Aqua, "What they say");
        ImGui.SameLine();
        ImGui.TextColored(Soft, "{target} is whoever they're going for. A few for each moment take turns.");
        for (var i = 0; i < e.Lines.Count; i++)
        {
            var l = e.Lines[i];
            ImGui.PushID(i);
            var w = Math.Max(0, Array.FindIndex(When, x => x.At == l.At));
            if (Options.Dropdown("##when", "When", ref w, When.Select(x => x.Name).ToArray(), 190 * S)) l.At = When[w].At;
            if (l.At == "move")
            {
                ImGui.SameLine();
                string[] names = ["Any move", .. (e.Moves ?? r.Moves).Select(m => m.N)];
                var n = Math.Max(0, Array.FindIndex(names, x => x == l.Move));
                if (Options.Dropdown("##move", "Which move", ref n, names, 190 * S)) l.Move = n == 0 ? "" : names[n];
            }
            ImGui.SameLine();
            var gone = Options.SmallBtn("x");
            var t = l.Text;
            if (ImGui.InputTextMultiline("##text", ref t, 400, new Vector2(600 * S, 44 * S))) l.Text = t;
            ImGui.PopID();
            if (gone) { e.Lines.RemoveAt(i); break; }
        }
        if (e.Lines.Count < 80 && Options.SmallBtn("+ Post")) e.Lines.Add(new RoleLine { At = When.Select(w => w.At).FirstOrDefault(w => e.Lines.All(l => l.At != w)) ?? "move" });
        if (Cfg.RolePosts.GetValueOrDefault(r.Id) is { Count: > 0 } said)
        {
            Gap();
            ImGui.TextColored(Aqua, "From when you played it yourself");
            for (var i = said.Count - 1; i >= 0; i--)
            {
                ImGui.PushID($"s{i}");
                var add = Options.SmallBtn("Keep");
                ImGui.SameLine();
                var no = Options.SmallBtn("x");
                ImGui.SameLine();
                ImGui.TextColored(Soft, said[i].Move);
                WrapAt(ImGui.GetCursorScreenPos().X + 600 * S); UText(White, said[i].Text); ImGui.PopTextWrapPos();
                ImGui.PopID();
                if (add && e.Lines.Count < 80) e.Lines.Add(said[i]);
                if (add || no) { said.RemoveAt(i); Cfg.Save(); }
            }
        }
        Gap();
        if (Button(r.State == "asked" ? "Yes, put me in" : "Save", 190) && !loading && !sending) Save(r, e);
        if (Button("Cancel", 130)) (open, edit) = ("", null);
        EndButtons();
    }

    private void Save(QuestRole r, RoleEdit e)
    {
        if (e.Shown.Trim() == "") { note = "Give them a name."; return; }
        if (!r.Ready && e.Look == null) { Snap(e); if (e.Look == null) return; }
        var lines = e.Lines.Where(l => l.Text.Trim() != "").ToList();
        var mods = e.Mods == 0 ? "" : ScopeKeys[e.Mods - 1];
        var send = e.Mods > 0 && (e.Resend || r.Pack == null);
        // read while it's still you standing there as you were
        var worn = send ? Roles.Worn() : null;
        if (send && worn == null) { note = "Penumbra didn't answer, so your mods can't be read. Leave them out, or try again."; return; }
        Go(() => Plugin.Api.SaveRole(r.Id, new { yes = true, look = e.Look, moves = e.Moves, lines, shown = e.Shown.Trim(), scope = ScopeKeys[e.Scope], modScope = mods, adult = e.Adult, live = e.Live }), _ =>
        {
            (open, edit) = ("", null);
            Sfx.Request(Sfx.Kind.Confirm);
            Roles.Again();
            if (worn is { } w) Send(r.Id, w.Worn, w.Changes);
            else if (mods == "" && r.Pack != null) Go(() => Plugin.Api.DropPack(r.Id), _ => Load());
            else Load();
        });
    }

    private void Send(string id, Dictionary<string, HashSet<string>> worn, string changes)
    {
        sending = true;
        Task.Run(async () =>
        {
            var says = "";
            try
            {
                if (Roles.Pack(worn, changes) is not { } p) says = "You aren't wearing any mods, so there was nothing to send.";
                else
                    try { await Plugin.Api.SendPack(id, p.File); Plugin.Log.Information($"Commsphere quest: sent {p.Count} files of mods"); }
                    finally { try { File.Delete(p.File); } catch { } }
            }
            catch (ApiException e) { says = e.Message; }
            catch (Exception e) { Plugin.Log.Warning(e, "Commsphere quest: sending mods"); says = "Your mods couldn't be sent. Details are in /xllog."; }
            await Plugin.Framework.RunOnFrameworkThread(() => { sending = false; Load(); note = says; Plugin.Chat.Print("[Commsphere] " + (says != "" ? says : "Your mods are sent.")); Roles.Again(); });
        });
    }
}
