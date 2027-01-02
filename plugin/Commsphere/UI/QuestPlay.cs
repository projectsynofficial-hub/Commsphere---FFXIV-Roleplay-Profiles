using System.Numerics;
using Dalamud.Bindings.ImGui;
using static Commsphere.UI.Blitz;

namespace Commsphere.UI;

/// <summary>The Quest Maker's lists: the quests you've made, the enemies you've kept, and everybody's quests to pick from.</summary>
public sealed partial class MainWindow
{
    private readonly QuestMap view = new();
    internal static void Recording() => QuestMap.Tick();
    internal static bool MapPill(string id, string s, Vector2 p, out float right, bool on) => Pill(id, s, p, out right, on);

    // ---------- yours ----------

    private string? mineSel;
    private int mineScroll;
    private (string Id, List<QuestNote>? List) notesFor = ("", null);

    private static string WhoSays(ListedQuest? l) => l?.Who switch { "party" => "Your party", "people" => "People you picked", "bonds" => "Your bonds", "fc" => "Your Free Company", "code" => "Anyone with the code", "all" => "Everyone", _ => "Only you" };

    private void MyQuestsTab(float x0, float x1, float y, float bottom, Vector2 max)
    {
        drafts ??= QuestDraft.All();
        if (!Workshop.MineLoaded) LoadMyQuests();
        void Open((string Key, WsItem Item, QuestDraft? Draft, ListedQuest? Listed) r) { if (r.Draft != null) OpenDraft(r.Draft); else OpenQuest(r.Item); }
        // the ones that only live here first, then the rest as the server has them
        var rows = drafts.Where(d => d.Item.Id == "").Select(d => (Key: d.Key, d.Item, Draft: (QuestDraft?)d, Listed: (ListedQuest?)null))
            .Concat(Workshop.Mine.Where(m => m.IsQuest).Select(m => (Key: m.Id, Item: m, Draft: drafts.FirstOrDefault(d => d.Key == m.Id && d.Dirty), Listed: mineListed.FirstOrDefault(l => l.Item.Id == m.Id)))).ToList();
        if (mineSel == null || rows.All(r => r.Key != mineSel)) mineSel = rows.FirstOrDefault().Key;
        var lx = x0 + (x1 - x0) * 0.46f;
        var rh = 58 * S;
        var fit = Math.Max(1, (int)((bottom - y) / rh));
        if (ImGui.IsMouseHoveringRect(new Vector2(x0, y), new Vector2(lx, bottom))) mineScroll -= (int)ImGui.GetIO().MouseWheel;
        mineScroll = Math.Clamp(mineScroll, 0, Math.Max(0, rows.Count - fit));
        if (rows.Count == 0) using (Use(Menu)) Text(new Vector2(x0 + 8 * S, y + 8 * S), Workshop.MineLoaded ? "No quests yet." : "Loading...", Soft);
        foreach (var r in rows.Skip(mineScroll).Take(fit))
        {
            var (a, b) = (new Vector2(x0, y), new Vector2(lx, y + rh - 5 * S));
            var (clicked, hov) = Hit($"##mq{r.Key}", a, b - a);
            if (r.Key == mineSel) PickedRow(a, b); else if (hov) GlowBar(a, b); else RowLine(a.X, b.X, b.Y);
            if (r.Item.Icon > 0) GameIcon(r.Item.Icon, a + new Vector2(8, 7) * S, 38 * S); else Marks.Draw(Marks.Mark.Scroll, a + new Vector2(27, 26) * S, 17 * S, corner: false);
            using (Use(Menu)) Text(new Vector2(a.X + 58 * S, a.Y + 4 * S), Fit(r.Draft?.Item.Name is { Length: > 0 } n ? n : r.Item.Name == "" ? "(no title)" : r.Item.Name, lx - a.X - 190 * S), r.Key == mineSel ? White : LightAqua);
            using (Use(Small))
            {
                Text(new Vector2(a.X + 58 * S, a.Y + 30 * S), (r.Draft?.Item ?? r.Item).Data.Steps.Count is 0 ? "No steps yet" : $"{Many((r.Draft?.Item ?? r.Item).Data.Steps.Count, "step")}{(r.Listed is { Ended: > 0 } e ? $", finished by {e.Ended}" : "")}", (r.Draft?.Item ?? r.Item).Data.Steps.Count == 0 ? Orange : Soft);
                TextRight(new Vector2(lx - 8 * S, a.Y + 8 * S), r.Draft != null ? r.Item.Id == "" ? "Not saved yet" : "Unsaved changes" : WhoSays(r.Listed), r.Draft != null ? Orange : r.Listed?.Who is null or "me" ? Soft : Aqua);
                if (r.Listed?.Fresh > 0) TextRight(new Vector2(lx - 8 * S, a.Y + 30 * S), Many(r.Listed.Fresh, "new comment"), Gold);
            }
            if (clicked) mineSel = r.Key;
            var row = r;
            RightClickMenu(a, b, r.Item.Name == "" ? "(no title)" : r.Item.Name, () =>
            {
                var l = Ways(row.Draft?.Item ?? row.Item, row.Draft == null ? row.Listed : null, out _);
                l.Add(new("Edit quest", () => Open(row), Gap: true));
                if (row.Item.Id != "") l.Add(new("Make a copy", () => Ses.Act(api => api.CopyQuest(row.Item.Id, Ses.Current!.Id, ""), _ => LoadMyQuests(), "Copied.")));
                if (row.Listed is { Code: not "" } c) l.Add(new("Copy code", () => { ImGui.SetClipboardText(c.Code); Ses.Note("Code copied."); }));
                l.Add(new("Delete", () => AskDrop(row.Draft ?? new QuestDraft { Key = row.Key, Item = row.Item }), Danger: true, Gap: true));
                return l;
            });
            y += rh;
        }

        var pick = rows.FirstOrDefault(r => r.Key == mineSel);
        var (c, d) = (new Vector2(lx + 24 * S, bandMax.Y + 14 * S), new Vector2(x1, bottom));
        Panel(c, d);
        if (pick.Item != null)
        {
            var it = pick.Draft?.Item ?? pick.Item;
            using (Use(Blitz.Title)) Text(c + new Vector2(24, 12) * S, Fit(it.Name == "" ? "(no title)" : it.Name, d.X - c.X - 48 * S), Gold);
            VioletLine(c.X + 20 * S, d.X - 20 * S, c.Y + 52 * S);
            if (notesFor.Id != pick.Key) { notesFor = (pick.Key, null); if (pick.Listed != null) LoadNotes(pick.Key); }
            if (it.Data.Steps.Count > 0) PlayBar(it, pick.Draft == null ? pick.Listed : null, c, d);
            Scroll("##mineone", c + new Vector2(22 * S, 64 * S), d - new Vector2(12 * S, (it.Data.Steps.Count > 0 ? BarH + 6 : 10) * S), (x, yy, r) =>
            {
                using (Use(Small))
                {
                    if (it.Data.Summary != "") using (Use(Body)) yy = TextWrapped(new Vector2(x, yy), it.Data.Summary, White, r) + 16 * S;
                    if (pick.Listed?.From is { Length: > 0 } from) { Text(new Vector2(x, yy), $"A copy of {from}.", Soft); yy += 24 * S; }
                    if (pick.Listed is { Who: "code", Code: not "" } l) { Text(new Vector2(x, yy), "Code", Soft); using (Use(Menu)) Text(new Vector2(x + 60 * S, yy - 3 * S), l.Code, Gold); if (Pill("mcc", "Copy", new Vector2(x + 210 * S, yy - 4 * S), out _)) { ImGui.SetClipboardText(l.Code); Ses.Note("Code copied."); } yy += 34 * S; }
                    for (var i = 0; i < it.Data.Steps.Count; i++) { var s = it.Data.Steps[i]; Marks.Draw(StepMark(s), new Vector2(x + 14 * S, yy + 15 * S), 13 * S, corner: false); using (Use(Menu)) Text(new Vector2(x + 40 * S, yy + 3 * S), Fit($"{i + 1}. {(s.Title == "" ? "(untitled)" : s.Title)}", r - x - 42 * S), White); yy += 36 * S; }
                    if (notesFor.List is { Count: > 0 } notes)
                    {
                        yy += 10 * S;
                        using (Use(Menu)) Text(new Vector2(x, yy), "Comments", Aqua);
                        yy += 30 * S;
                        foreach (var n in notes) { Text(new Vector2(x, yy), $"{n.Name}, {Day(n.Created)}", Teal); yy = TextWrapped(new Vector2(x, yy + 20 * S), n.Text, White, r) + 12 * S; }
                    }
                }
                return yy;
            });
        }
        Hints(new Vector2(x0, 0), max, ("N", "New quest", () => OpenQuest(new WsItem { Kind = "quest", Name = "", Data = new ItemData { Category = "Quest" } })));
        if (pick.Item == null) return;
        // changing it is under its panel, and playing it is inside
        var hints = new List<(string, string, Action)> { ("E", "Edit quest", () => Open(pick)) };
        if (pick.Item.Id != "") hints.Add(("C", "Make a copy", () => Ses.Act(api => api.CopyQuest(pick.Item.Id, Ses.Current!.Id, ""), _ => LoadMyQuests(), "Copied.")));
        hints.Add(("D", "Delete", () => AskDrop(pick.Draft ?? new QuestDraft { Key = pick.Key, Item = pick.Item })));
        Hints(new Vector2(c.X, 0), max, hints.ToArray());
    }

    private void LoadNotes(string id) => Task.Run(async () =>
    {
        try { var r = await Plugin.Api.QuestNotes(id); await Plugin.Framework.RunOnFrameworkThread(() => { if (notesFor.Id == id) notesFor = (id, r.Results); }); }
        catch (Exception e) { Plugin.Log.Debug("Commsphere quest comments: " + e.Message); }
    });

    // ---------- your enemies ----------

    private int enemySel;

    private void MyEnemiesTab(float x0, float x1, float y, float bottom, Vector2 max)
    {
        var mid = x0 + (x1 - x0) * 0.42f;
        var (a, b) = (new Vector2(x0, y), new Vector2(mid - 12 * S, bottom));
        Panel(a, b);
        Heading(a, b, "Add an enemy");
        Options.PushFieldStyle();
        ImGui.SetCursorScreenPos(a + new Vector2(20 * S, 56 * S));
        if (foeFrom == 3) foeFrom = 0;
        if (FoeList("mine", new Vector2(b.X - a.X - 40 * S, b.Y - a.Y - 66 * S)) is { } got) { Cfg.MyEnemies.Add(got); enemySel = Cfg.MyEnemies.Count - 1; Cfg.Save(); }
        Options.PopFieldStyle();
        var (c, d) = (new Vector2(mid + 12 * S, bandMax.Y + 14 * S), new Vector2(x1, bottom));
        Panel(c, d);
        Heading(c, d, "My enemies");
        Scroll("##myfoes", c + new Vector2(20 * S, 54 * S), d - new Vector2(10 * S, 8 * S), (x, yy, r) =>
        {
            if (Cfg.MyEnemies.Count == 0) using (Use(Small)) Text(new Vector2(x, yy + 4 * S), "None yet. Pick one on the left, then give it a name and a size of its own.", Soft);
            for (var i = 0; i < Cfg.MyEnemies.Count; i++)
            {
                var f = Cfg.MyEnemies[i];
                var (p, q) = (new Vector2(x, yy), new Vector2(r, yy + 38 * S));
                var (clicked, hov) = Hit($"##me{i}", p, new Vector2(q.X - p.X - 36 * S, 38 * S));
                if (enemySel == i) PickedRow(p, q); else if (hov) GlowBar(p, q); else RowLine(p.X, q.X, q.Y);
                Marks.Draw(f.Level == 3 ? Marks.Mark.Overdrive : f.Person ? Marks.Mark.Mask : Marks.Mark.Claw, new Vector2(p.X + 20 * S, p.Y + 19 * S), 12 * S, corner: false);
                using (Use(Small)) { Blitz.TextScale(Blitz.Fs); Text(new Vector2(p.X + 42 * S, p.Y + 9 * S), Fit(f.Name, r - x - 200 * S), White); Blitz.TextScale(Blitz.Fs); }
                using (Use(Small)) TextRight(new Vector2(r - 44 * S, p.Y + 11 * S), QuestFoe.Levels[Math.Clamp(f.Level, 0, 3)], Gold);
                if (Pill($"mex{i}", "x", new Vector2(r - 28 * S, yy + 5 * S), out _)) { Cfg.MyEnemies.RemoveAt(i); Cfg.Save(); break; }
                if (clicked) enemySel = i;
                yy += 42 * S;
                if (enemySel != i) continue;
                yy += 6 * S;
                var was = (f.Name, f.Level, f.Size);
                f.Name = Field($"men{i}", f.Name, 60, new Vector2(x + 20 * S, yy), (r - x) * 0.45f);
                f.Level = Seg($"mel{i}", QuestFoe.Levels, f.Level, new Vector2(x + 30 * S + (r - x) * 0.45f, yy), r - x - 30 * S - (r - x) * 0.45f, 29 * S); yy += 38 * S;
                if (!f.Person)
                {
                    using (Use(Small)) Text(new Vector2(x + 20 * S, yy + 6 * S), "Size", Soft);
                    ImGui.SetCursorScreenPos(new Vector2(x + 70 * S, yy));
                    ImGui.SetNextItemWidth(r - x - 70 * S);
                    var z = f.Size; if (ImGui.SliderFloat($"##mes{i}", ref z, 0.3f, 4f, "%.1fx")) f.Size = MathF.Round(z, 1);
                    yy += 40 * S;
                }
                if (was != (f.Name, f.Level, f.Size)) keepFoes = true;
                if (keepFoes && !ImGui.GetIO().WantTextInput) { keepFoes = false; Cfg.Save(); }
            }
            return yy;
        });
    }

    private bool keepFoes;

    // ---------- playing ----------

    private List<ListedQuest>? play;
    private string playFind = "", playCode = "";
    private int playKind, playLen, playSort, playScroll;
    private bool playFresh, playMore, playLoading;
    private string? playSel;
    private DateTime playTyped = DateTime.MaxValue;
    private string viaCode = "";

    private static readonly string[] LenNames = ["Any", "Short", "Medium", "Long"];
    private static readonly string[] LenKeys = ["", "short", "medium", "long"];

    private void LoadPlay(bool more = false)
    {
        if (playLoading) return;
        playLoading = true;
        playTyped = DateTime.MaxValue;
        var skip = more ? play?.Count ?? 0 : 0;
        var q = $"q={Uri.EscapeDataString(playFind.Trim())}&kind={Uri.EscapeDataString(playKind > 0 ? QuestKinds[playKind - 1] : "")}&len={LenKeys[playLen]}&sort={(playSort == 1 ? "played" : playSort == 2 ? "length" : "")}&fresh={(playFresh ? 1 : 0)}&adult={(Cfg.BoardHideMature ? 0 : 1)}&offset={skip}";
        Task.Run(async () =>
        {
            try { var r = await Plugin.Api.Quests(q); await Plugin.Framework.RunOnFrameworkThread(() => { play = skip > 0 ? [.. play ?? [], .. r.Results] : r.Results; playMore = r.More; if (skip == 0) playScroll = 0; }); }
            catch (Exception e) { await Plugin.Framework.RunOnFrameworkThread(() => { play ??= []; Ses.Note(e.Message, true); }); }
            finally { playLoading = false; }
        });
    }

    private static string TimeOf(int m) => m < 60 ? $"{m} min" : m % 60 == 0 ? $"{m / 60} hr" : $"{m / 60} hr {m % 60} min";

    private void PlayTab(float x0, float x1, float y, float bottom, Vector2 max)
    {
        if (play == null && !playLoading) LoadPlay();
        var lx = x0 + (x1 - x0) * 0.55f;
        Options.PushFieldStyle();
        var find = Field("pf", playFind, 40, new Vector2(x0, y), 210 * S, "Search");
        if (find != playFind) { playFind = find; playTyped = DateTime.UtcNow.AddSeconds(0.6); }
        if (DateTime.UtcNow > playTyped) LoadPlay();
        ImGui.SetCursorScreenPos(new Vector2(x0 + 218 * S, y));
        if (Options.Dropdown("##pk", "Kind", ref playKind, ["Every kind", .. QuestKinds], 140 * S)) LoadPlay();
        ImGui.SetCursorScreenPos(new Vector2(x0 + 366 * S, y));
        if (Options.Dropdown("##ps", "Order", ref playSort, ["Newest", "Most finished", "Shortest"], 130 * S)) LoadPlay();
        playCode = Field("pc", playCode, 20, new Vector2(x0 + 504 * S, y), 110 * S, "Have a code?");
        if (Pill("pcg", "Go", new Vector2(x0 + 620 * S, y), out _) && playCode.Trim() != "")
        {
            var code = playCode.Trim();
            // a group's own code: you go in with them
            if (code.StartsWith("G-", StringComparison.OrdinalIgnoreCase)) { Crew.ByCode(code); playCode = ""; }
            else
            Ses.Act(api => api.QuestByCode(code), r => { viaCode = code; play ??= []; play.RemoveAll(p => p.Item.Id == r.Item.Id); play.Insert(0, r); playSel = r.Item.Id; playScroll = 0; playCode = ""; });
        }
        Options.PopFieldStyle();
        y += 36 * S;
        var len = Seg("plen", LenNames, playLen, new Vector2(x0, y), 330 * S, 27 * S);
        if (len != playLen) { playLen = len; LoadPlay(); }
        if (TickBox("##pfresh", "Not finished by me", playFresh, new Vector2(x0 + 346 * S, y), 200 * S)) { playFresh = !playFresh; LoadPlay(); }
        y += 40 * S;

        var list = (play ?? []).Where(p => !Cfg.Ignored.Contains(Configuration.Key(p.Item.Maker, p.Item.MakerWorld))).ToList();
        if (playSel == null || list.All(p => p.Item.Id != playSel)) playSel = list.FirstOrDefault()?.Item.Id;
        using (Use(Small)) { Text(new Vector2(x0 + 10 * S, y), "Quest", Teal); Text(new Vector2(lx - 210 * S, y), "Time", Teal); Text(new Vector2(lx - 110 * S, y), "Finished by", Teal); }
        y += 22 * S;
        var rh = 58 * S;
        var fit = Math.Max(1, (int)((bottom - y) / rh));
        if (ImGui.IsMouseHoveringRect(new Vector2(x0, y), new Vector2(lx, bottom))) playScroll -= (int)ImGui.GetIO().MouseWheel;
        playScroll = Math.Clamp(playScroll, 0, Math.Max(0, list.Count - fit));
        if (playMore && playScroll + fit >= list.Count && !playLoading) LoadPlay(true);
        if (list.Count == 0) using (Use(Menu)) Text(new Vector2(x0 + 8 * S, y + 8 * S), playLoading ? "Loading..." : "Nothing here yet.", Soft);
        foreach (var p in list.Skip(playScroll).Take(fit))
        {
            var (a, b) = (new Vector2(x0, y), new Vector2(lx, y + rh - 5 * S));
            var (clicked, hov) = Hit($"##pq{p.Item.Id}", a, b - a);
            if (p.Item.Id == playSel) PickedRow(a, b); else if (hov) GlowBar(a, b); else RowLine(a.X, b.X, b.Y);
            if (p.Item.Icon > 0) GameIcon(p.Item.Icon, a + new Vector2(8, 7) * S, 38 * S); else Marks.Draw(p.Card.Bosses > 0 ? Marks.Mark.Overdrive : p.Card.Fights > 0 ? Marks.Mark.Sword : Marks.Mark.Scroll, a + new Vector2(27, 26) * S, 17 * S, corner: false);
            using (Use(Menu)) Text(new Vector2(a.X + 58 * S, a.Y + 4 * S), Fit(p.Item.Name, lx - a.X - (p.Item.Mine && p.Who != "all" ? 440 : 280) * S), p.Item.Id == playSel ? White : LightAqua);
            using (Use(Small))
            {
                var ran = Workshop.Runs(p.Item.Id);
                var was = ran > 0 ? Workshop.Times(ran) : Workshop.Progress(p.Item.Id) is { Done: false, Test: false } going ? Following.Is(going) ? "Active" : "Paused" : "";
                if (was != "") { Text(new Vector2(a.X + 58 * S, a.Y + 30 * S), was, ran > 0 ? Green : Orange); }
                else Text(new Vector2(a.X + 58 * S, a.Y + 30 * S), Fit(string.Join(", ", p.Kinds.Concat([Many(p.Card.Steps, "step"), p.Card.Bosses > 0 ? Many(p.Card.Bosses, "boss", "bosses") : "", p.Adult ? "18+" : ""]).Where(s => s != "")), lx - a.X - 280 * S), Soft);
                Text(new Vector2(lx - 210 * S, a.Y + 17 * S), TimeOf(p.Card.Minutes), White);
                if (p.Item.Mine && p.Who != "all") TextRight(new Vector2(lx - 220 * S, a.Y + 8 * S), $"Yours, {WhoSays(p).ToLowerInvariant()}", Aqua);
                Text(new Vector2(lx - 110 * S, a.Y + 17 * S), !p.Finished ? "Still testing" : p.Ended == 0 ? "New" : p.Ended.ToString("N0"), !p.Finished ? Orange : Aqua);
            }
            if (clicked) playSel = p.Item.Id;
            var row = p;
            RightClickMenu(a, b, p.Item.Name, () => Ways(row.Item, row, out _));
            y += rh;
        }

        var (c, d) = (new Vector2(lx + 24 * S, bandMax.Y + 14 * S), new Vector2(x1, bottom));
        Panel(c, d);
        if (list.FirstOrDefault(p => p.Item.Id == playSel) is not { } one) { Hints(new Vector2(x0, 0), max, ("F", "Refresh", () => LoadPlay())); return; }
        PlayCard(one, c, d - new Vector2(0, BarH * S));
        PlayBar(one.Item, one, c, d);
        Hints(new Vector2(x0, 0), max, ("F", "Refresh", () => LoadPlay()));
        var hints = new List<(string, string, Action)>();
        if (one.Copies) hints.Add(("C", "Make my own copy", () => Ses.Act(api => api.CopyQuest(one.Item.Id, Ses.Current!.Id, viaCode), _ => { OpenQuests(0); }, "Copied. It's yours to change now.")));
        if (!one.Item.Mine) hints.Add(("R", "Report", () => { reportItem = one.Item; reportText = ""; pendingPopup = "itemreport"; }));
        Hints(new Vector2(c.X, 0), max, hints.ToArray());
        if (pendingPopup != null) { ImGui.OpenPopup(pendingPopup); pendingPopup = null; }
        ItemReportPopup();
    }

    private void PlayCard(ListedQuest q, Vector2 a, Vector2 b)
    {
        var k = q.Card;
        using (Use(Blitz.Title)) Text(a + new Vector2(24, 12) * S, Fit(q.Item.Name, b.X - a.X - 48 * S), Gold);
        using (Use(Small)) Text(a + new Vector2(26, 46) * S, q.Item.Maker == "" ? "Its maker's kept their name off it" : $"by {q.Item.Maker} @ {q.Item.MakerWorld}", Soft);
        VioletLine(a.X + 20 * S, b.X - 20 * S, a.Y + 70 * S);
        var x = a.X + 24 * S;
        var r = b.X - 24 * S;
        float y;
        using (Use(Body)) y = TextWrapped(new Vector2(x, a.Y + 84 * S), k.About, White, r) + 12 * S;
        if (Workshop.Runs(q.Item.Id) is > 0 and var ran) using (Use(Small)) { Text(new Vector2(x, y - 4 * S), Workshop.Times(ran), Green); y += 22 * S; }
        void Fact(Marks.Mark m, string s) { if (s == "") return; Marks.Draw(m, new Vector2(x + 12 * S, y + 11 * S), 11 * S, corner: false); using (Use(Small)) Text(new Vector2(x + 34 * S, y + 3 * S), Fit(s, r - x - 36 * S), LightAqua); y += 28 * S; }
        Fact(Marks.Mark.Map, string.Join(", ", k.Zones));
        Fact(Marks.Mark.Sword, k.Fights == 0 ? "No battles of its own" : $"{Many(k.Fights, "battle")}{(k.Bosses > 0 ? $", {Many(k.Bosses, "boss", "bosses")}" : k.Hardest >= 0 ? $", {QuestFoe.Levels[Math.Clamp(k.Hardest, 0, 3)].ToLowerInvariant()} at the hardest" : "")}{(k.Posts > 0 ? k.Posts == k.Fights ? ", posts required" : $", posts required in {k.Posts}" : "")}");
        Fact(Marks.Mark.Coin, string.Join(", ", k.Rewards.Append(k.Reward.Trim()).Where(s => s != "")));
        y += 6 * S;
        // the first stretch of the way, so there's something to picture
        var (m0, m1) = (new Vector2(x, y), new Vector2(r, b.Y - 18 * S));
        if (m1.Y - m0.Y < 90 * S || k.Trail.Count < 2) return;
        var zone = k.Trail[0].T;
        if (QuestMap.Of(zone) is not { } sh) return;
        var pts = k.Trail.Where(p => p.T == zone).Select(p => (new Vector2(p.X, p.Z) + sh.Off) * sh.Scale).ToList();
        var (lo, hi) = (pts.Aggregate(Vector2.Min), pts.Aggregate(Vector2.Max));
        var need = Vector2.Max(hi - lo, new Vector2(240)) * 1.5f;
        var size = m1 - m0;
        var zoom = Math.Min(size.X / need.X, size.Y / need.Y);
        var c = (m0 + m1) / 2 - (lo + hi) / 2 * zoom;
        DL.AddRectFilled(m0, m1, U(0, 0, 0, 0.9f));
        DL.PushClipRect(m0, m1, true);
        try { DL.AddImage(Plugin.Tp.GetFromGame(sh.Path).GetWrapOrEmpty().Handle, c - new Vector2(1024 * zoom), c + new Vector2(1024 * zoom), Vector2.Zero, Vector2.One, U(0.58f, 0.70f, 1f, 1)); } catch { }
        Vector2 To(float px, float pz) => c + (new Vector2(px, pz) + sh.Off) * sh.Scale * zoom;
        QuestOverlay.Line(DL, k.Trail, To, zone, 1.2f * S);
        var end = k.Trail.Last(p => p.T == zone);
        QuestOverlay.End(DL, To(end.X, end.Z), 1.1f * S, false);
        DL.PopClipRect();
        DL.AddRect(m0, m1, U(0.45f, 0.75f, 0.95f, 0.5f), 0, ImDrawFlags.None, 1.2f * S);
    }

    // ---------- starting, pausing and coming back ----------

    private const float BarH = 112;

    /// <summary>What can be done with a quest from where you've got to in it, the main thing first. Without a listing it's one that's still being made, so it's tried out.</summary>
    private List<MenuItem> Ways(WsItem it, ListedQuest? up, out QuestProgress? p)
    {
        p = Workshop.Progress(it.Id);
        if (Following.Test is { Done: false } t && (it.Id != "" ? t.ItemId == it.Id : t.ItemId == "test" && t.Quest?.Name == it.Name)) p = t;
        else if (p is { Test: true }) p = null;
        var q = p;
        var l = new List<MenuItem>();
        var led = q != null && Crew.Shares(q) && !Crew.Lead;
        if (q is { Done: false })
        {
            if (Following.Is(q) && led) l.Add(new("Open in Journal", () => OpenJournal(q.ItemId)));
            else if (Following.Is(q)) l.Add(new(q.Test ? "Stop testing" : "Pause", () => Workshop.Pause(q)));
            if (q.Test && up != null) l.Add(new("Start it for real", () => StartQuest(up)));
            else l.Add(new("Resume", () => { Following.StopTest(); Following.Follow(q); }));
            if (QuestCardWindow.HasSpot(q)) l.Add(new("Show on map", () => Plugin.QuestCard.Open(q, true)));
        }
        else l.Add(new(q != null ? "Play again" : up != null ? "Start the quest" : "Try it out", () => { if (up != null) StartQuest(up); else if (q != null) { Workshop.StartOver(q); Following.Follow(q); } else Following.TryOut(it, 0); }));
        var first = l.Count;
        if (q != null && !led) l.Add(new("Open in Journal", () => OpenJournal(q.ItemId), Gap: true));
        if (q is { Done: false } && !led) l.Add(new("Start over", () => Confirm.Ask($"Start {it.Name} over?", "You go back to the beginning. Your saves are kept.", "Start over", () => { if (q.Test) { Following.TryOut(it, 0); return; } Following.StopTest(); Workshop.StartOver(q); if (!Following.Is(q)) Following.Follow(q); }), Gap: l.Count == first));
        if (!led && it.Id != "" && new QuestProgress { CharacterId = Workshop.CharacterId, ItemId = it.Id }.Files().Count > 0) l.Add(new("Load a save", () => PickSave(it, up, q), Gap: l.Count == first));
        return l;
    }

    /// <summary>The foot of a quest's panel: where you are in it, and what you can do about it.</summary>
    private void PlayBar(WsItem it, ListedQuest? up, Vector2 a, Vector2 b)
    {
        var ways = Ways(it, up, out var p);
        var (x, y) = (a.X + 24 * S, b.Y - BarH * S);
        VioletLine(a.X + 20 * S, b.X - 20 * S, y);
        y += 9 * S;
        var steps = p?.Quest?.Data.Steps ?? [];
        var (says, col) = p == null ? (up == null ? "Trying it out is just for you. Save it first to play it with your party." : Wander.Leads && Cfg.QuestShare ? "You haven't played this yet. Your party comes with you when you start." : "You haven't played this yet.", Soft)
            : p.Done ? (Workshop.Times(Math.Max(1, Workshop.Runs(p))), Green)
            : ($"{(!Following.Is(p) ? "Paused" : p.Test ? "Testing, just you" : Crew.Shares(p) && Crew.Leader is { You: false } who ? $"{Disguise.Of(who.Display)} leads it" : "Active")}, step {p.Step + 1} of {steps.Count}{(steps.ElementAtOrDefault(p.Step)?.Title is { Length: > 0 } t ? $": {Workshop.Fill(t)}" : "")}", Following.Is(p) ? Gold : Orange);
        using (Use(Body)) Text(new Vector2(x, y - 2 * S), Fit(says, b.X - x - 24 * S), col);
        y += 24 * S;
        var px = x;
        foreach (var w in ways.TakeWhile(w => !w.Gap))
        {
            float wide;
            using (Use(Small)) { Blitz.TextScale(Blitz.Fs); wide = Math.Max(120 * S, Measure(w.Label).X + 34 * S); Blitz.TextScale(Blitz.Fs); }
            if (Options.Plate(w.Label, new Vector2(px, y), wide)) w.Do();
            px += wide + 10 * S;
        }
        y += 40 * S;
        px = x;
        foreach (var w in ways.SkipWhile(w => !w.Gap)) { if (Pill($"way{w.Label}", w.Label, new Vector2(px, y), out var e)) w.Do(); px = e + 8 * S; }
    }

    private void PickSave(WsItem it, ListedQuest? up, QuestProgress? p) =>
        SaveMenu.Load(new QuestProgress { CharacterId = Workshop.CharacterId, ItemId = it.Id, Quest = it }, k =>
        {
            void Go(QuestProgress q) { if (!q.Test && !Following.Is(q)) Following.Follow(q); Saves.Load(q, k); }
            if (p is { Done: false }) { if (!p.Test) Following.StopTest(); Go(p); }
            else if (p is { Test: false }) { p.Done = false; Go(p); }
            else if (up != null) StartQuest(up, Go);
            else { Following.TryOut(it, 0); if (Following.Test is { } t) Go(t); }
        });

    /// <param name="then">Instead of its beginning.</param>
    private void StartQuest(ListedQuest q, Action<QuestProgress>? then = null)
    {
        if (Ses.Current is not { } c) return;
        Following.StopTest();
        var code = viaCode;
        Ses.Act(api => api.StartQuest(q.Item.Id, c.Id, code), it =>
        {
            if (then != null) Workshop.StartQuest(it); else Workshop.Begin(it);
            if (Workshop.Progress(it.Id) is { Done: false } p) { Following.Follow(p); then?.Invoke(p); }
            Workshop.Load();
        });
    }

    // ---------- a word to whoever made it ----------

    private string? questNote;
    private string questNoteText = "";

    /// <summary>They've just finished one whose maker would like to hear about it.</summary>
    internal void AskNote(string id) { questNote = id; questNoteText = ""; Page = Page.Quests; quest = null; Plugin.Chat.Print("[Commsphere] Its maker's taking comments. Open Commsphere to leave one."); }

    private void NoteScreen(float x0, float x1, float top, Vector2 max)
    {
        var name = Workshop.Progress(questNote!)?.Quest?.Name ?? "the quest";
        HelpStrip(x0, x1, top, "Only its maker sees this.");
        var (a, b) = (new Vector2(x0 + 180 * S, top), new Vector2(x1 - 180 * S, top + 300 * S));
        Panel(a, b);
        Heading(a, b, $"How was {name}?");
        Options.PushFieldStyle();
        questNoteText = Area("qnote", questNoteText, 500, a + new Vector2(24, 62) * S, new Vector2(b.X - a.X - 48 * S, 160 * S));
        Options.PopFieldStyle();
        if (Options.Plate("Send", new Vector2(a.X + 24 * S, b.Y - 52 * S), 130 * S) && questNoteText.Trim().Length > 1 && Ses.Current is { } c)
        {
            var (id, text) = (questNote!, questNoteText.Trim());
            Ses.Act(api => api.NoteQuest(id, c.Id, text), _ => { }, "Sent. Thank you.");
            questNote = null;
        }
        if (Options.Plate("Not now", new Vector2(a.X + 166 * S, b.Y - 52 * S), 130 * S)) questNote = null;
    }
}
