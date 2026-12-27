using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Game.ClientState.Objects.SubKinds;
using static Commsphere.UI.Blitz;

namespace Commsphere.UI;

/// <summary>
/// Items: the bag your character carries, laid out like the game's Item menu (two columns of names and
/// counts, the highlighted item's description in the help bar on top). Tabs along the top: Bag, Gifts
/// (things people sent you, waiting for a yes), Stashes (boxes left in the world near you, and yours), and
/// the Workshop, where you make items, documents and quests of your own.
/// </summary>
public sealed partial class MainWindow
{
    private static readonly string[] ItemTabs = ["Bag", "Gifts", "Stashes"];   // the Workshop has its own page
    private int itemsTab;
    private string itemsHelp = "";
    private int bagScroll;
    private long? bagOpen;
    private string? pendingPopup;
    // someone else's bag (only what they show), and where Back goes from it
    private (string Name, string World)? itemsFor;
    private Page itemsReturn = Page.Party;
    private long? theirOpen;
    // "Give Item" from Home: pick something from your bag for this person
    private (string Name, string World)? giveTo;

    // give
    private BagEntry? giveEntry;
    private int giveWho;
    private string giveName = "";
    private int giveCount = 1;
    private string giveMsg = "";
    // notes, stashes
    private BagEntry? noteEntry;
    private string noteText = "";
    private BagEntry? putEntry;
    private string stashName = "";
    private bool stashHidden;
    private bool stashLocked;
    private uint stashIcon;
    // Workshop
    private WsItem? wsEdit;
    private int wsPage;
    private int wsStep;
    private string importCode = "";
    private int wsScroll;

    // just above the command plates along the bottom
    private static float ItemsBottom(Vector2 pMax) => pMax.Y + 30 * S;

    private void ItemsPage(float lx, float top, Vector2 pMax, Vector2 max)
    {
        var x0 = lx;
        var x1 = pMax.X;
        var c = Ses.Current;
        if (c == null)
        {
            HelpStrip(x0, x1, top - 6 * S, "Link a character first (Characters), then your bag shows here.", "");
            return;
        }
        if (Workshop.BagFor != c.Id) { Workshop.Reset(); Workshop.BagFor = c.Id; Workshop.Load(true); }

        if (pendingPopup != null) { ImGui.OpenPopup(pendingPopup); pendingPopup = null; Sfx.Request(Sfx.Kind.Open); }

        if (bankFor is { } bk)
        {
            BankScreen(x0, x1, top, ItemsBottom(pMax), max, bk.Id, bk.Name);
            return;
        }

        if (itemsFor is { } who)
        {
            TheirBag(x0, x1, top, ItemsBottom(pMax), max, who.Name, who.World);
            return;
        }

        var giving = giveTo is { } gt ? $"Pick something to give {Short(gt.Name)}." : null;
        var ws = Page == Page.Workshop;
        var y = HelpStrip(x0, x1, top - 6 * S, giving != null && itemsHelp == "" ? giving : itemsHelp == "" ? (ws ? wsTab == 1 ? "Change the look and name of your class's abilities." : "Make items, documents and quests." : "Your bag.") : itemsHelp, "");
        itemsHelp = "";
        y = ws ? WorkshopTabs(x0, x1, y) : ItemTabBar(x0, x1, y);
        var bottom = ItemsBottom(pMax);
        switch (itemsTab)
        {
            case 0: BagTab(x0, x1, y, bottom, max); break;
            case 1: GiftsTab(x0, x1, y, bottom, max); break;
            case 2: StashesTab(x0, x1, y, bottom, max); break;
            default: if (wsTab == 1) SynthesisTab(x0, x1, y, bottom, max); else WorkshopTab(x0, x1, y, bottom, max); break;
        }
        GivePopup();
        NotePopup();
        PutPopup();
        PlaceStashPopup();
        ItemReportPopup();
    }

    private WsItem? reportItem;

    private void ItemReportPopup()
    {
        Options.PushFieldStyle();
        if (ImGui.BeginPopup("itemreport"))
        {
            if (reportItem is { } it)
            {
                Options.VioletTitle($"Report {it.Name}");
                ImGui.TextColored(White, $"Made by {it.Maker} @ {it.MakerWorld}. For things that break the rules, not things you just don't like.");
                ImGui.InputTextMultiline("##itemreason", ref reportText, 500, new Vector2(460 * S, 90 * S));
                if (Options.Btn("Send report") && reportText.Trim().Length >= 3)
                {
                    var (n, w, id, r) = (it.Maker, it.MakerWorld, it.Id, reportText);
                    Ses.Act(api => api.ReportThing(n, w, id, null, r), null, "Report sent. Thank you.");
                    reportText = "";
                    ImGui.CloseCurrentPopup();
                }
            }
            else ImGui.CloseCurrentPopup();
            ImGui.EndPopup();
        }
        Options.PopFieldStyle();
    }

    private float ItemTabBar(float x0, float x1, float y)
    {
        var h = 34 * S;
        BlueBar(new Vector2(x0, y), new Vector2(x1, y + h));
        var n = ItemTabs.Length;
        var w = (x1 - x0 - 16 * S) / n;
        var waiting = Workshop.Gifts.Count(g => g.Incoming && g.Status == "open");
        using (Use(Menu))
        {
            for (var i = 0; i < n; i++)
            {
                var a = new Vector2(x0 + 8 * S + i * w, y + 5 * S);
                var b = a + new Vector2(w - 6 * S, h - 10 * S);
                var (clicked, hov) = Hit($"##itab{i}", a, b - a);
                var sel = itemsTab == i;
                if (sel)
                {
                    DL.AddRectFilled(a, b, U(Gold));
                    DL.AddRect(a, b, U(1f, 0.95f, 0.7f, 1f), 0, ImDrawFlags.None, 1.2f * S);
                }
                else if (hov)
                    DL.AddRect(a, b, U(Gold), 0, ImDrawFlags.None, 1.4f * S);
                var t = ItemTabs[i] + (i == 1 && waiting > 0 ? $" ({waiting})" : "");
                var ts = Measure(t);
                Text(new Vector2((a.X + b.X) / 2 - ts.X / 2, (a.Y + b.Y) / 2 - ts.Y / 2), t, sel ? new Vector4(0.25f, 0.14f, 0.02f, 1f) : i == 1 && waiting > 0 ? Gold : White);
                if (clicked && !sel)
                {
                    itemsTab = i;
                    bagOpen = null;
                    Workshop.Opened = null;
                    Sfx.Request(Sfx.Kind.Move);
                    if (i == 1) Workshop.Load();
                    if (i == 2) { Workshop.LookAround(true); Workshop.LoadMyStashes(); }
                    if (i == 3 && !Workshop.MineLoaded) Workshop.LoadCreations();
                }
            }
        }
        return y + h + 10 * S;
    }

    // ---------- Bag ----------

    private void BagTab(float x0, float x1, float y, float bottom, Vector2 max)
    {
        var bag = Workshop.Bag;
        if (bag == null)
        {
            Workshop.EnsureLoaded();
            using (Use(Menu)) Text(new Vector2(x0 + 10 * S, y + 10 * S), Workshop.Note != "" ? Workshop.Note : "Opening your bag...", Soft);
            return;
        }
        if (use is { Where: "bag" })
        {
            itemsHelp = UsePage(x0, x1, y, bottom);
            Hints(new Vector2(x0, 0), max, ("X", "Back", CloseUse));
            return;
        }
        var open = bagOpen is { } id ? bag.Results.FirstOrDefault(e => e.Id == id) : null;
        if (bagOpen != null && open == null) bagOpen = null;
        if (open != null)
        {
            Inspect(x0, x1, y, bottom, max, open);
            return;
        }

        var list = BattleItems.Shelf().Concat(bag.Results).ToList();         // potions and the like first, as in FFX
        var listBottom = bottom - 34 * S;
        Panel(new Vector2(x0, y), new Vector2(x1, listBottom));
        var rh = 42 * S;
        var colW = (x1 - x0 - 24 * S) / 2;
        var rows = (int)Math.Max(1, (listBottom - y - 12 * S) / rh);
        var totalRows = (list.Count + 1) / 2;
        if (ImGui.IsMouseHoveringRect(new Vector2(x0, y), new Vector2(x1, listBottom)) && ImGui.IsWindowHovered())
            bagScroll -= (int)ImGui.GetIO().MouseWheel;
        bagScroll = Math.Clamp(bagScroll, 0, Math.Max(0, totalRows - rows));

        if (list.Count == 0)
        {
            using (Use(Menu))
                TextWrapped(new Vector2(x0 + 30 * S, y + 24 * S), "Your bag is empty. Make something in the Workshop, take something from a stash, or have someone give you an item.", Soft, x1 - 30 * S);
        }
        for (var r = 0; r < rows; r++)
        {
            for (var col = 0; col < 2; col++)
            {
                var i = (bagScroll + r) * 2 + col;
                if (i >= list.Count) break;
                var e = list[i];
                var a = new Vector2(x0 + 12 * S + col * (colW + 0 * S), y + 6 * S + r * rh);
                var b = a + new Vector2(colW - 6 * S, rh - 4 * S);
                var (clicked, hov) = Hit($"##bag{e.Id}", a, b - a);
                ItemRow(a, b, e.Item, e.Count, hov, e.Shown, e.Slot);
                if (hov)
                {
                    itemsHelp = HelpFor(e.Item);
                    if (e.Note != "") itemsHelp += $"  ({e.Note})";
                }
                if (e.Id < 0)
                {
                    if (giveTo == null && (clicked || hov && ImGui.IsMouseClicked(ImGuiMouseButton.Right))) OpenMedicine(e, "bag");
                    continue;
                }
                if (clicked && giveTo != null) StartGive(e);
                else if (clicked) { bagOpen = e.Id; Sfx.Request(Sfx.Kind.Open); }
                var ee = e;
                RightClickMenu(a, b, e.Item.Name, () => BagMenu(ee));
            }
        }
        // scroll marks
        if (bagScroll > 0) Diamond(new Vector2((x0 + x1) / 2, y + 4 * S), 5, Gold);
        if (bagScroll + rows < totalRows) Diamond(new Vector2((x0 + x1) / 2, listBottom - 4 * S), 5, Gold);

        // footer like the game's: how full, and anything waiting
        var fy = listBottom + 6 * S;
        DL.AddRectFilled(new Vector2(x0, fy), new Vector2(x1, fy + 28 * S), U(0.02f, 0.07f, 0.2f, 0.9f));
        DL.AddRect(new Vector2(x0, fy), new Vector2(x1, fy + 28 * S), U(BarEdge with { W = 0.6f }), 0, ImDrawFlags.None, 1.2f * S);
        using (Use(Small))
        {
            Text(new Vector2(x0 + 10 * S, fy + 6 * S), $"Bag  {bag.Results.Count} / {bag.Size}", Aqua);
            var waiting = Workshop.Gifts.Count(g => g.Incoming && g.Status == "open");
            var t = waiting > 0 ? $"{waiting} gift{(waiting == 1 ? "" : "s")} waiting in Gifts" : "";
            Text(new Vector2(x1 - 10 * S - Measure(t).X, fy + 6 * S), t, waiting > 0 ? Gold : Soft);
        }
        if (giveTo != null)
            Hints(new Vector2(x0, 0), max, ("X", "Cancel giving", () => { giveTo = null; Page = Page.Party; }));
        else
            Hints(new Vector2(x0, 0), max,
                ("F", "Refresh", () => Workshop.Load(true)),
                ("O", bag.Open ? "Close my bag" : "Open my bag", () =>
                {
                    if (Ses.Current is not { } c) return;
                    var (cid, open) = (c.Id, !bag.Open);
                    Ses.Act(api => api.SetOpenBag(cid, open), _ => { Workshop.Load(true); Workshop.ForgetCarried(); },
                        open ? "Your bag is open: anyone can browse everything in it on your profile's Inventory page." : "Your bag is closed: your profile shows only what you mark \"Show to others\" and what you have equipped.");
                }),
                ("W", "Make something", () => { Page = Page.Workshop; itemsTab = 3; if (!Workshop.MineLoaded) Workshop.LoadCreations(); }));
    }

    private static string HelpFor(WsItem it)
    {
        var d = it.Data.Description.Replace("\r", "").Replace("\n", " ").Trim();
        if (d == "") d = it.IsDoc ? "A document." : it.IsQuest ? it.Data.Summary.Replace("\n", " ") : "No description.";
        return d.Length > 140 ? d[..137] + "..." : d;
    }

    /// <summary>
    /// One line of the item list, as FFX has it: a pale blue bar that fades away at both ends with a light edge above and a dark one
    /// below, the icon and name on it, and how many in a black disc at the end.
    /// </summary>
    private static void ItemRow(Vector2 a, Vector2 b, WsItem it, int count, bool hov, bool shown = false, string slot = "", bool dim = false)
    {
        var h = b.Y - a.Y;
        var isz = h - 10 * S;
        var ip = new Vector2(a.X + 46 * S, a.Y + 5 * S);
        var r = h * 0.46f;
        var bc = new Vector2(b.X - r - 12 * S, a.Y + h / 2);
        FadeBar(a with { Y = a.Y + 2 * S }, b with { Y = b.Y - 3 * S }, hov ? new Vector4(0.42f, 0.66f, 1f, 0.62f) : new Vector4(0.28f, 0.48f, 0.90f, 0.46f));
        FadeBar(a with { Y = a.Y + 2 * S }, new Vector2(b.X, a.Y + 3.4f * S), new Vector4(0.85f, 0.94f, 1f, 0.85f));
        FadeBar(a with { Y = b.Y - 3 * S }, new Vector2(b.X, b.Y - 1 * S), new Vector4(0.01f, 0.03f, 0.12f, 0.9f));
        Marks.Draw(Marks.Of(it, slot), new Vector2(ip.X + isz / 2, a.Y + h / 2 - 1 * S), h * 0.31f, dim ? 0.55f : 1);
        using (Use(Menu))
        {
            var nx = ip.X + isz + 14 * S;
            var name = Fit(it.Name, bc.X - r - 10 * S - nx);
            Text(new Vector2(nx, a.Y + (h - Measure(name).Y) / 2), name, dim ? Soft with { W = 0.6f } : Workshop.QualityColour(it.Quality));
            if (count > 0) CountBall(bc, r, count.ToString());
            // equipped: a small gold E in the icon's top corner, like the game's equipped mark
            if (slot != "")
                using (Use(Small))
                {
                    var ep = new Vector2(ip.X - 4 * S, ip.Y - 4 * S);
                    DL.AddRectFilled(ep, ep + new Vector2(14 * S), U(0.25f, 0.16f, 0.02f, 1f), 3 * S);
                    DL.AddRect(ep, ep + new Vector2(14 * S), U(Gold), 3 * S, ImDrawFlags.None, 1f * S);
                    Text(ep + new Vector2(7 * S - Measure("E").X / 2, 7 * S - Measure("E").Y / 2), "E", Gold, false);
                }
            // shown to others: a small teal dot in the icon's corner
            if (shown) { DL.AddCircleFilled(new Vector2(ip.X + isz - 3 * S, ip.Y + isz - 3 * S), 5 * S, U(0.02f, 0.1f, 0.12f, 1f), 12); DL.AddCircleFilled(new Vector2(ip.X + isz - 3 * S, ip.Y + isz - 3 * S), 3.5f * S, U(Teal), 12); }
        }
        if (hov) Cursor(new Vector2(a.X + 6 * S, a.Y + h / 2));
    }

    private List<MenuItem> BagMenu(BagEntry e)
    {
        var it = e.Item;
        var list = new List<MenuItem>();
        if (it.UseLabel != "") list.Add(new MenuItem(it.UseLabel, () => UseEntry(e)));
        list.Add(new MenuItem("Inspect", () => { itemsTab = 0; bagOpen = e.Id; }));
        list.Add(new MenuItem("Give...", () => StartGive(e)));
        list.Add(new MenuItem("Put in a stash...", () => { putEntry = e; pendingPopup = "putpop"; Workshop.LookAround(true); }));
        list.Add(new MenuItem("Note...", () => { noteEntry = e; noteText = e.Note; pendingPopup = "notepop"; }));
        list.Add(new MenuItem(e.Shown ? "Stop showing" : "Show to others", () => ToggleShown(e)));
        AddEquip(list, e);
        list.Add(new MenuItem("Link in chat", () => { ImGui.SetClipboardText(ChatLinks.ItemTag(it)); Ses.Note("Copied. Paste it into a chat line: Commsphere players can click it to look at the item."); }));
        if (it.Data.Recipe.Count > 0) list.Add(new MenuItem("Make another", () => Craft(it)));
        if (bankFor != null) list.Add(new MenuItem($"Put in {bankFor.Value.Name}'s bank", () => PutInBank(e)));
        if (it.Mine) list.Add(new MenuItem("Edit in Workshop", () => EditCreation(it), Gap: true));
        if (it.Mine || it.Shared) list.Add(new MenuItem("Copy share code", () => { ImGui.SetClipboardText(it.Id); Ses.Note($"Code {it.Id} copied. Others can import it in their Workshop{(it.Shared ? "" : " once you tick \"Anyone with the code\"")}."); }));
        if (!it.Mine && it.Maker != "")
            list.Add(new MenuItem("Report...", () => { reportItem = it; reportText = ""; pendingPopup = "itemreport"; }, Gap: true));
        list.Add(new MenuItem("Discard", () => Confirm.Ask($"Discard {it.Name}?",
            e.Count > 1 ? $"All {e.Count} are thrown away." : "It's thrown away. If you didn't make it, you'll need someone to give you another.",
            "Discard", () => Ses.Act(api => api.Discard(e.Id, e.Count), _ => { bagOpen = null; Workshop.Load(); }, "Discarded.")), Danger: true, Gap: true));
        return list;
    }

    private static void Craft(WsItem it)
    {
        if (Plugin.Session.Current is not { } c) return;
        var (id, cid, name) = (it.Id, c.Id, it.Name);
        Plugin.Session.Act(api => api.Craft(id, cid), _ => Workshop.Load(), $"Made {name}.");
    }

    private static void ToggleShown(BagEntry e)
    {
        var (id, on, name) = (e.Id, !e.Shown, e.Item.Name);
        Plugin.Session.Act(api => api.SetShown(id, on), _ => Workshop.Load(),
            on ? $"Others can now see you carry {name}." : $"{name} is out of sight again.");
    }

    private void UseEntry(BagEntry e)
    {
        var it = e.Item;
        if (it.IsDoc) { Plugin.Doc.Show(it); return; }
        if (it.IsQuest)
        {
            journalSel = it.Id;
            Page = Page.Journal;
            journalTab = 0;
            Workshop.Begin(it);
            return;
        }
        var holds = Cues.UsedNow(it);
        Ses.Act(api => api.UseItem(e.Id, holds), r =>
        {
            var said = r.Counted ? Workshop.Fill(it.Data.UseText.Trim()) : "";
            var roll = r.Roll != null ? $"Rolled {r.Roll.Spec}: {string.Join(" + ", r.Roll.Rolls)} = {r.Roll.Total}" : "";
            var aura = r.Aura;
            var also = Cues.AfterUse(it, r);
            var line = string.Join("  ", new[] { said, roll, also, aura }.Where(s => s != ""));
            Plugin.Chat.Print($"[Commsphere] {it.Name}: " + (line != "" ? line : r.Counted ? $"You {it.UseLabel.ToLowerInvariant()} it." : "Nothing happens."));
            Workshop.Load();
            if (aura != "") { Ses.Refresh(); Plugin.Cache.Forget(); }
        }, r => !r.Counted ? "Nothing was used up." : r.UsesLeft > 0 ? $"Used. {r.UsesLeft} {(r.UsesLeft == 1 ? "use" : "uses")} left in it." : it.Data.Consumable ? $"Used. {Math.Max(0, r.Left)} left." : "Used.");
    }



    private static string Span(TimeSpan t) => t.TotalMinutes < 1 ? "a moment" : t.TotalHours < 1 ? $"{Math.Ceiling(t.TotalMinutes):0} min" : t.Minutes == 0 ? $"{(int)t.TotalHours} h" : $"{(int)t.TotalHours} h {t.Minutes} min";

    private void Inspect(float x0, float x1, float y, float bottom, Vector2 max, BagEntry e, string? owner = null)
    {
        var theirs = owner != null;
        var it = e.Item;
        itemsHelp = HelpFor(it);
        // name bar
        var h = 56 * S;
        BlueBar(new Vector2(x0, y), new Vector2(x1, y + h));
        using (Use(Blitz.Title))
            Text(new Vector2(x0 + 20 * S, y + (h - Measure(it.Name).Y) / 2), Fit(it.Name, x1 - x0 - 280 * S), Workshop.QualityColour(it.Quality));
        using (Use(Menu))
        {
            var q = it.IsDoc ? "Document" : it.IsQuest ? "Quest" : Workshop.QualityName(it.Quality);
            TextRight(new Vector2(x1 - 20 * S, y + (h - Measure(q).Y) / 2), q, it.IsDoc || it.IsQuest ? Gold : Workshop.QualityColour(it.Quality));
        }
        y += h + 14 * S;

        // big icon box on the left, the facts beside it
        var box = Math.Clamp((bottom - y) * 0.45f, 120 * S, 190 * S);
        var bp = new Vector2(x0 + 6 * S, y);
        DL.AddRectFilled(bp - new Vector2(3 * S), bp + new Vector2(box + 3 * S), U(0.85f, 0.9f, 1f, 1f));
        if (it.Icon > 0) GameIcon(it.Icon, bp, box);
        else DL.AddRectFilled(bp, bp + new Vector2(box), U(0.05f, 0.2f, 0.4f, 1));
        var fx = bp.X + box + 28 * S;
        var rows = new List<(string, string)>();
        if (it.Data.Category != "") rows.Add(("Category", it.Data.Category));
        if (it.IsDoc) rows.Add(("Pages", Math.Max(1, it.Data.Pages.Count).ToString()));
        if (it.IsQuest)
        {
            var p = Workshop.Progress(it.Id);
            rows.Add(("Steps", it.Data.Steps.Count.ToString()));
            rows.Add(("Progress", p == null ? "Not started" : p.Done ? "Finished" : $"Step {p.Step + 1}"));
        }
        if (it.Data.Value != "") rows.Add(("Value", it.Data.Value));
        if (it.Data.Weight != "") rows.Add(("Weight", it.Data.Weight));
        rows.Add((theirs ? $"{owner} has" : "You have", e.Count.ToString()));
        if (!theirs) rows.Add(("Shown to others", e.Shown ? "Yes" : "No"));
        if (it.Maker != "") rows.Add(("Made by", $"{it.Maker} @ {it.MakerWorld}"));
        if (it.Data.Unique) rows.Add(("Unique", "You can only carry one"));
        if (it.Data.Dice != "") rows.Add(("Roll", it.Data.Dice));
        if (it.Data is { Usable: true, Consumable: true, Uses: > 1 }) rows.Add(("Uses", theirs ? it.Data.Uses.ToString() : $"{it.Data.Uses - e.Spent} of {it.Data.Uses} left"));
        if (it.Data is { Usable: true, Cooldown: > 0 })
        {
            var ready = TimeSpan.FromMilliseconds(e.UsedAt + it.Data.Cooldown * 60_000L - DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
            rows.Add(("Ready", theirs || ready <= TimeSpan.Zero ? $"Now, then every {Span(TimeSpan.FromMinutes(it.Data.Cooldown))}" : $"In {Span(ready)}"));
        }
        if (e.Slot != "") rows.Insert(0, ("Equipped", SlotName(e.Slot)));
        var ry = y;
        foreach (var (k, v) in rows)
        {
            var pa = new Vector2(fx, ry);
            StatPill(pa, Math.Min(520 * S, x1 - fx), 34 * S, k, v);
            ry += 40 * S;
        }
        y = Math.Max(y + box, ry) + 14 * S;
        DividerBand(x0, x1, y);
        y += 22 * S;

        // description and your note
        var areaMax = new Vector2(x1, bottom);
        ImGui.SetCursorScreenPos(new Vector2(x0 + 10 * S, y));
        if (ImGui.BeginChild("##inspectText", areaMax - new Vector2(x0 + 10 * S, y)))
        {
            ImGui.SetWindowFontScale(Blitz.Fs);
            using (Use(Body))
            {
                ImGui.SetWindowFontScale(Blitz.Fs * Cfg.ReadingScale / 1.25f);
                ImGui.PushTextWrapPos(ImGui.GetContentRegionAvail().X - 10 * S);
                var d = it.IsQuest && it.Data.Description == "" ? it.Data.Summary : it.Data.Description;
                Markup(Workshop.Fill(d == "" ? "No description." : d), White);
                if (it.IsQuest && Workshop.RewardText(it.Data) is { Length: > 0 } rw) { ImGui.Dummy(new Vector2(1, 6 * S)); UText(Gold, "Reward: " + rw); }
                if (e.Note != "" && !theirs) { ImGui.Dummy(new Vector2(1, 6 * S)); ImGui.TextColored(Teal, "Your note: " + e.Note); }
                if (theirs && (it.IsDoc || it.IsQuest)) { ImGui.Dummy(new Vector2(1, 6 * S)); ImGui.TextColored(Soft, "What it says inside stays private to them."); }
                ImGui.PopTextWrapPos();
            }
        }
        ImGui.EndChild();

        if (theirs) return;
        var hints = new List<(string, string, Action)>();
        if (it.UseLabel != "") hints.Add(("U", it.UseLabel, () => UseEntry(e)));
        hints.Add(("G", "Give", () => StartGive(e)));
        hints.Add(("S", "Stash", () => { putEntry = e; pendingPopup = "putpop"; Workshop.LookAround(true); }));
        hints.Add(("N", "Note", () => { noteEntry = e; noteText = e.Note; pendingPopup = "notepop"; }));
        hints.Add(("V", e.Shown ? "Stop showing" : "Show to others", () => ToggleShown(e)));
        if (it.Kind == "item") hints.Add(("Q", e.Slot != "" ? "Unequip" : "Equip", () => EquipOrUnequip(e)));
        if (it.Mine) hints.Add(("E", "Edit", () => EditCreation(it)));
        hints.Add(("D", "Discard", () => Confirm.Ask($"Discard {it.Name}?", e.Count > 1 ? $"All {e.Count} are thrown away." : "It's thrown away.",
            "Discard", () => Ses.Act(api => api.Discard(e.Id, e.Count), _ => { bagOpen = null; Workshop.Load(); }, "Discarded."))));
        Hints(new Vector2(x0, 0), max, hints.ToArray());
    }

    // ---------- a team's bank ----------

    private (string Id, string Name)? bankFor;
    private TeamBank? bank;

    private void OpenBank(string id, string name)
    {
        bankFor = (id, name);
        bank = null;
        itemsFor = null;
        giveTo = null;
        Page = Page.Items;
        Workshop.Load();
        LoadBank();
    }

    private void LoadBank()
    {
        if (bankFor is { } b) Ses.Act(api => api.Bank(b.Id), r => bank = r);
    }

    private void PutInBank(BagEntry e)
    {
        if (bankFor is not { } b) return;
        var (id, eid, cnt) = (b.Id, e.Id, e.Count);
        Ses.Act(api => api.BankPut(id, eid, cnt), _ => { Workshop.Load(); LoadBank(); }, $"{e.Item.Name} is in the bank.");
    }

    /// <summary>A team's bank: what's in it on the left (click to take), your bag on the right (click to put in). Any member, from anywhere.</summary>
    private void BankScreen(float x0, float x1, float top, float bottom, Vector2 max, string id, string name)
    {
        var y = top - 6 * S;
        var h = 50 * S;
        BlueBar(new Vector2(x0, y), new Vector2(x1, y + h));
        using (Use(Blitz.Title)) Text(new Vector2(x0 + 18 * S, y + (h - Measure(name).Y) / 2), Fit($"{name}: Team Bank", x1 - x0 - 40 * S), Gold);
        y += h + 8 * S;
        y = HelpStrip(x0, x1, y, itemsHelp == "" ? "Shared by every member." : itemsHelp, "");
        itemsHelp = "";
        var mid = (x0 + x1) / 2;
        Panel(new Vector2(x0, y), new Vector2(mid - 8 * S, bottom));
        Panel(new Vector2(mid + 8 * S, y), new Vector2(x1, bottom));
        using (Use(Menu))
        {
            Text(new Vector2(x0 + 20 * S, y + 8 * S), "In the bank", Gold);
            Text(new Vector2(mid + 28 * S, y + 8 * S), "Your bag", Gold);
        }
        var rh = 40 * S;
        var yy = y + 42 * S;
        if (bank == null) using (Use(Small)) Text(new Vector2(x0 + 24 * S, yy), "Opening...", Soft);
        foreach (var slot in bank?.Items ?? new())
        {
            if (yy + rh > bottom - 6 * S) break;
            var a = new Vector2(x0 + 14 * S, yy);
            var b = new Vector2(mid - 22 * S, yy + rh - 4 * S);
            var (clicked, hov) = Hit($"##bank{slot.Id}", a, b - a);
            ItemRow(a, b, slot.Item, slot.Count, hov);
            if (hov) itemsHelp = HelpFor(slot.Item);
            if (clicked && Ses.Current is { } c)
            {
                var (cid, sl, cnt) = (c.Id, slot.Id, slot.Count);
                Ses.Act(api => api.BankTake(id, cid, sl, cnt), _ => { Workshop.Load(); LoadBank(); }, $"Took {slot.Item.Name}.");
            }
            yy += rh;
        }
        if (bank is { Items.Count: 0 }) using (Use(Small)) Text(new Vector2(x0 + 24 * S, yy), "Empty.", Soft);
        yy = y + 42 * S;
        foreach (var e in Workshop.Bag?.Results ?? new())
        {
            if (yy + rh > bottom - 6 * S) break;
            var a = new Vector2(mid + 22 * S, yy);
            var b = new Vector2(x1 - 14 * S, yy + rh - 4 * S);
            var (clicked, hov) = Hit($"##bbag{e.Id}", a, b - a);
            ItemRow(a, b, e.Item, e.Count, hov);
            if (hov) itemsHelp = HelpFor(e.Item);
            if (clicked) PutInBank(e);
            yy += rh;
        }
        Hints(new Vector2(x0, 0), max, ("F", "Refresh", LoadBank));
    }

    // ---------- someone else's bag ----------

    private static string Short(string name) => name.Split(' ')[0];

    /// <summary>
    /// Someone else's bag: only the things they've chosen to show. Drawn in a teal tint with their name on
    /// top and a VIEWING tag, so it never looks like your own. You can inspect, nothing else.
    /// </summary>
    private void TheirBag(float x0, float x1, float top, float bottom, Vector2 max, string name, string world)
    {
        var prof = Plugin.Cache.GetGentle(name, world);
        var display = prof?.Card?.DisplayName(name) ?? name;
        var first = Short(display);
        var list = Workshop.Carried(name, world);
        itemsHelp = "";
        var y = top - 6 * S;
        // name bar
        var h = 50 * S;
        DL.AddRectFilledMultiColor(new Vector2(x0, y), new Vector2(x1, y + h), U(0.06f, 0.42f, 0.46f, 0.95f), U(0.06f, 0.42f, 0.46f, 0.7f), U(0.02f, 0.2f, 0.26f, 0.7f), U(0.02f, 0.2f, 0.26f, 0.95f));
        DL.AddRect(new Vector2(x0, y), new Vector2(x1, y + h), U(Teal), 0, ImDrawFlags.None, 1.6f * S);
        var title = display.EndsWith('s') ? $"{display}' Bag" : $"{display}'s Bag";
        using (Use(Blitz.Title))
            Text(new Vector2(x0 + 18 * S, y + (h - Measure(title).Y) / 2), Fit(title, x1 - x0 - 200 * S), prof?.Card != null ? FromHex(prof.Card.Characteristics.NameColor, White) : White);
        using (Use(Small))
        {
            const string tag = "VIEWING";
            var ts = Measure(tag);
            var ta = new Vector2(x1 - ts.X - 34 * S, y + (h - 24 * S) / 2);
            DL.AddRectFilled(ta, ta + new Vector2(ts.X + 20 * S, 24 * S), U(0.02f, 0.1f, 0.12f, 0.9f));
            DL.AddRect(ta, ta + new Vector2(ts.X + 20 * S, 24 * S), U(Teal), 0, ImDrawFlags.None, 1.2f * S);
            Text(ta + new Vector2(10 * S, (24 * S - ts.Y) / 2), tag, Teal);
        }
        y += h + 8 * S;

        var open = theirOpen is { } oid ? list?.Results.FirstOrDefault(e => e.Id == oid) : null;
        if (open != null)
        {
            Inspect(x0, x1, y, bottom, max, open, first);
            return;
        }

        y = HelpStrip(x0, x1, y, itemsHelpTheirs == "" ? $"Things {first} carries openly. You can look, not take." : itemsHelpTheirs, "");
        itemsHelpTheirs = "";
        var tint = new Vector4(0.0f, 0.12f, 0.14f, 0.66f);
        Panel(new Vector2(x0, y), new Vector2(x1, bottom), tint);
        if (list == null)
        {
            using (Use(Menu)) Text(new Vector2(x0 + 24 * S, y + 20 * S), "Looking...", Soft);
            return;
        }
        if (list.Results.Count == 0)
        {
            using (Use(Menu))
                TextWrapped(new Vector2(x0 + 24 * S, y + 20 * S), !list.Found ? $"{first} isn't on Commsphere." : $"{first} isn't showing anything they carry.", Soft, x1 - 24 * S);
            return;
        }
        var rh = 42 * S;
        var colW = (x1 - x0 - 24 * S) / 2;
        for (var i = 0; i < list.Results.Count; i++)
        {
            var e = list.Results[i];
            var a = new Vector2(x0 + 12 * S + (i % 2) * colW, y + 8 * S + (i / 2) * rh);
            if (a.Y + rh > bottom) break;
            var b = a + new Vector2(colW - 6 * S, rh - 4 * S);
            var (clicked, hov) = Hit($"##their{e.Id}", a, b - a);
            ItemRow(a, b, e.Item, e.Count, hov);
            if (hov) itemsHelpTheirs = HelpFor(e.Item);
            if (clicked) { theirOpen = e.Id; Sfx.Request(Sfx.Kind.Open); }
        }
    }

    private string itemsHelpTheirs = "";

    // ---------- giving ----------

    private void StartGive(BagEntry e)
    {
        giveEntry = e;
        giveCount = 1;
        giveMsg = "";
        giveWho = 0;
        if (giveTo is { } gt2) { giveName = $"{gt2.Name}@{gt2.World}"; pendingPopup = "givepop"; return; }
        if (Plugin.Tm.Target is IPlayerCharacter t && t.Name.TextValue != Plugin.Ot.LocalPlayer?.Name.TextValue)
            giveName = $"{t.Name.TextValue}@{t.HomeWorld.Value.Name.ExtractText()}";
        pendingPopup = "givepop";
    }

    private void GivePopup()
    {
        Options.PushFieldStyle();
        if (ImGui.BeginPopup("givepop"))
        {
            var e = giveEntry;
            if (e == null) { ImGui.CloseCurrentPopup(); ImGui.EndPopup(); Options.PopFieldStyle(); return; }
            Options.VioletTitle($"Give {e.Item.Name}");
            // party members and your target first, or type anyone's name
            var who = new List<(string Label, string Name, string World)>();
            if (giveTo is { } pre) who.Add(($"{pre.Name} @ {pre.World}", pre.Name, pre.World));
            foreach (var m in PartyMembers().Where(m => m.Name != Plugin.Ot.LocalPlayer?.Name.TextValue && m.Name != giveTo?.Name))
                who.Add(($"{m.Name} @ {m.World} (party)", m.Name, m.World));
            if (Plugin.Tm.Target is IPlayerCharacter t && t.Name.TextValue != Plugin.Ot.LocalPlayer?.Name.TextValue && who.All(w => w.Name != t.Name.TextValue))
                who.Add(($"{t.Name.TextValue} @ {t.HomeWorld.Value.Name.ExtractText()} (target)", t.Name.TextValue, t.HomeWorld.Value.Name.ExtractText()));
            who.Add(("Someone else...", "", ""));
            giveWho = Math.Clamp(giveWho, 0, who.Count - 1);
            ImGui.TextColored(White, "To");
            ImGui.SameLine();
            Options.Dropdown("##givewho", "Give to", ref giveWho, who.Select(w => w.Label).ToArray(), 360 * S);
            var other = who[giveWho].Name == "";
            if (other)
            {
                ImGui.SetNextItemWidth(360 * S);
                ImGui.InputTextWithHint("##givename", "First Last@World", ref giveName, 60);
            }
            if (e.Count > 1)
            {
                ImGui.TextColored(White, $"How many (you have {e.Count})");
                ImGui.SetNextItemWidth(160 * S);
                if (ImGui.InputInt("##givecount", ref giveCount, 1, 10)) giveCount = Math.Clamp(giveCount, 1, e.Count);
            }
            ImGui.TextColored(White, "A note to go with it (optional)");
            ImGui.InputTextMultiline("##givemsg", ref giveMsg, 300, new Vector2(460 * S, 60 * S));
            if (e.Item.IsDoc)
            {
                ImGui.TextColored(White, "Deliver it");
                ImGui.SameLine();
                Options.Dropdown("##givedelay", "Deliver", ref giveDelay, DelayNames, 220 * S);
            }
            ImGui.TextColored(Soft, "It leaves your bag now and waits for them to accept it.\nIf they decline or don't answer in a week, it comes back.");
            string name = who[giveWho].Name, world = who[giveWho].World;
            if (other)
            {
                var at = giveName.Split('@');
                name = at[0].Trim();
                world = at.Length > 1 ? at[1].Trim() : Plugin.Ot.LocalPlayer?.HomeWorld.Value.Name.ExtractText() ?? "";
            }
            if (Options.Btn("Give") && name != "")
            {
                var (n, w, cnt, msg, id) = (name, world, Math.Clamp(giveCount, 1, e.Count), giveMsg, e.Id);
                var delay = e.Item.IsDoc ? DelayMinutes[Math.Clamp(giveDelay, 0, DelayMinutes.Length - 1)] : 0;
                Ses.Act(api => api.Give(id, n, w, cnt, msg, delay), _ => { bagOpen = null; Workshop.Load(); },
                    delay > 0 ? $"Sent. It reaches {n} {DelayNames[giveDelay].ToLowerInvariant()}." : $"Sent to {n}. It's waiting for them to accept.");
                if (giveTo != null) { giveTo = null; Page = Page.Party; }
                ImGui.CloseCurrentPopup();
            }
            ImGui.SameLine();
            if (Options.Btn("Cancel")) ImGui.CloseCurrentPopup();
            ImGui.EndPopup();
        }
        Options.PopFieldStyle();
    }

    private int giveDelay;
    private static readonly string[] DelayNames = ["Right away", "In an hour", "In three hours", "Tomorrow", "In three days"];
    private static readonly int[] DelayMinutes = [0, 60, 180, 1440, 4320];

    private void NotePopup()
    {
        Options.PushFieldStyle();
        if (ImGui.BeginPopup("notepop"))
        {
            if (noteEntry is { } e)
            {
                Options.VioletTitle($"Your note on {e.Item.Name}");
                ImGui.TextColored(Soft, "Only on this copy. It goes with it if you give it away.");
                ImGui.SetNextItemWidth(420 * S);
                ImGui.InputText("##notetext", ref noteText, 200);
                if (Options.Btn("Save"))
                {
                    var (id, t) = (e.Id, noteText);
                    Ses.Act(api => api.SetNote(id, t), _ => Workshop.Load(), "Note saved.");
                    ImGui.CloseCurrentPopup();
                }
            }
            else ImGui.CloseCurrentPopup();
            ImGui.EndPopup();
        }
        Options.PopFieldStyle();
    }

    private void PutPopup()
    {
        Options.PushFieldStyle();
        if (ImGui.BeginPopup("putpop"))
        {
            var e = putEntry;
            if (e == null) { ImGui.CloseCurrentPopup(); ImGui.EndPopup(); Options.PopFieldStyle(); return; }
            Options.VioletTitle($"Put {e.Item.Name} in a stash");
            var here = RpMap.Where();
            var near = Workshop.Near.Where(s => !s.Locked || s.Mine).ToList();
            if (here == null) ImGui.TextColored(Soft, "Step into the world first.");
            else if (near.Count == 0)
            {
                ImGui.TextColored(Soft, "No stash you can use within reach.");
                if (Options.Btn("Place a new stash here...")) { ImGui.CloseCurrentPopup(); OpenPlaceStash(); }
            }
            else
            {
                foreach (var s in near)
                {
                    if (ImGui.Selectable($"{s.Name}  ({s.Owner}, {s.Distance(here.Value.Pos):0} yalms)##{s.Id}"))
                    {
                        var (sid, eid, cnt, p) = (s.Id, e.Id, e.Count, here.Value);
                        Ses.Act(api => api.PutInStash(sid, eid, cnt, p), _ => { bagOpen = null; Workshop.Load(); Workshop.LookAround(true); }, $"Put in {s.Name}.");
                        ImGui.CloseCurrentPopup();
                    }
                }
            }
            ImGui.EndPopup();
        }
        Options.PopFieldStyle();
    }

    // ---------- Gifts ----------

    private void GiftsTab(float x0, float x1, float y, float bottom, Vector2 max)
    {
        Panel(new Vector2(x0, y), new Vector2(x1, bottom));
        var gifts = Workshop.Gifts;
        var incoming = gifts.Where(g => g.Incoming && g.Status == "open").ToList();
        var outgoing = gifts.Where(g => !g.Incoming && g.Status == "open").ToList();
        var done = gifts.Where(g => g.Status != "open").Take(12).ToList();
        var yy = y + 12 * S;
        var rh = 46 * S;

        float Section(string title, float at)
        {
            using (Use(Menu)) Text(new Vector2(x0 + 20 * S, at), title, Gold);
            RowLine(x0 + 16 * S, x1 - 16 * S, at + 30 * S);
            return at + 38 * S;
        }

        yy = Section(incoming.Count > 0 ? "Waiting for you" : "Nothing waiting for you", yy);
        foreach (var g in incoming)
        {
            if (yy + rh > bottom - 10 * S) break;
            GiftRow(x0, x1, yy, rh, g, g.IsLetter ? $"A letter from {g.From} @ {g.FromWorld}" : $"From {g.From} @ {g.FromWorld}");
            var bx = x1 - 260 * S;
            if (Options.Plate("Accept", new Vector2(bx, yy + 8 * S), 110 * S)) { var id = g.Id; Ses.Act(api => api.AnswerGift(id, "accept"), _ => Workshop.Load(), $"{g.Item.Name} is in your bag."); }
            if (Options.Plate("Decline", new Vector2(bx + 124 * S, yy + 8 * S), 110 * S, true)) { var id = g.Id; Ses.Act(api => api.AnswerGift(id, "decline"), _ => Workshop.Load(), "Declined. It goes back to them."); }
            yy += rh + 4 * S;
        }
        if (outgoing.Count > 0)
        {
            yy = Section("You sent, still waiting", yy + 10 * S);
            foreach (var g in outgoing)
            {
                if (yy + rh > bottom - 10 * S) break;
                GiftRow(x0, x1, yy, rh, g, $"To {g.To} @ {g.ToWorld}");
                if (Options.Plate("Take back", new Vector2(x1 - 136 * S, yy + 8 * S), 120 * S)) { var id = g.Id; Ses.Act(api => api.AnswerGift(id, "cancel"), _ => Workshop.Load(), "It's back in your bag."); }
                yy += rh + 4 * S;
            }
        }
        if (done.Count > 0 && yy + 80 * S < bottom)
        {
            yy = Section("This week", yy + 10 * S);
            using (Use(Small))
                foreach (var g in done)
                {
                    if (yy + 22 * S > bottom - 6 * S) break;
                    var verb = g.Status switch { "accepted" => "accepted", "declined" => "declined", "cancelled" => "taken back", "expired" => "returned unanswered", _ => g.Status };
                    var t = g.Incoming ? $"{g.Count}x {g.Item.Name} from {g.From}: {verb}" : $"{g.Count}x {g.Item.Name} to {g.To}: {verb}";
                    Text(new Vector2(x0 + 30 * S, yy), t, Soft);
                    yy += 22 * S;
                }
        }
        Hints(new Vector2(x0, 0), max, ("F", "Refresh", () => Workshop.Load()));
    }

    private void GiftRow(float x0, float x1, float y, float h, Gift g, string who)
    {
        var a = new Vector2(x0 + 16 * S, y);
        var b = new Vector2(x1 - 280 * S, y + h);
        var hov = ImGui.IsMouseHoveringRect(a, b);
        ItemRow(a, b with { X = a.X + (b.X - a.X) * 0.5f }, g.Item, g.Count, hov);
        if (hov) itemsHelp = HelpFor(g.Item);
        using (Use(Small))
        {
            var mx = a.X + (b.X - a.X) * 0.5f + 16 * S;
            Text(new Vector2(mx, y + 4 * S), who, Aqua);
            if (g.Message != "") Text(new Vector2(mx, y + 22 * S), Fit("\u201C" + g.Message + "\u201D", b.X - mx), White);
        }
    }

    // ---------- Stashes ----------

    private void OpenPlaceStash()
    {
        stashName = "";
        stashHidden = false;
        stashLocked = false;
        stashIcon = 0;
        pendingPopup = "stashpop";
    }

    private void PlaceStashPopup()
    {
        Options.PushFieldStyle();
        if (ImGui.BeginPopup("stashpop"))
        {
            Options.VioletTitle("Place a stash here");
            var here = RpMap.Where();
            ImGui.TextColored(Soft, here == null ? "Step into the world first." : $"Right where you stand: {here.Value.Zone}{(here.Value.Ward > 0 ? $", Ward {here.Value.Ward}" : "")}.");
            ImGui.TextColored(White, "Name");
            ImGui.SetNextItemWidth(360 * S);
            ImGui.InputTextWithHint("##stashname", "Notice board, Old crate, Drop box...", ref stashName, 40);
            var ic = stashIcon;
            if (IconPicker.Button("stashicon", ref ic, ImGui.GetFrameHeight() + 4 * S, "+")) stashIcon = ic;
            ImGui.SameLine();
            ImGui.TextColored(Soft, "Icon (optional)");
            ImGui.Checkbox("Hide it from Scan (people find it only by walking up to it)", ref stashHidden);
            ImGui.Checkbox("Only I can put things in", ref stashLocked);
            ImGui.TextColored(Soft, "Anyone with Commsphere standing within 15 yalms can open it and take what's inside.");
            if (here != null && Ses.Current is { } c && Options.Btn("Place it"))
            {
                var (cid, n, i, h, l, p) = (c.Id, stashName.Trim() == "" ? "Stash" : stashName.Trim(), stashIcon, stashHidden, stashLocked, here.Value);
                Ses.Act(api => api.PlaceStash(cid, n, i, h, l, p), _ => { Workshop.LookAround(true); Workshop.LoadMyStashes(); }, $"{n} placed. Put things in it from your bag.");
                ImGui.CloseCurrentPopup();
            }
            ImGui.SameLine();
            if (Options.Btn("Cancel")) ImGui.CloseCurrentPopup();
            ImGui.EndPopup();
        }
        Options.PopFieldStyle();
    }

    private void StashesTab(float x0, float x1, float y, float bottom, Vector2 max)
    {
        Workshop.LookAround();
        var here = RpMap.Where();
        if (Workshop.Opened is { } open)
        {
            OpenStashScreen(x0, x1, y, bottom, max, open, here);
            return;
        }
        var mid = (x0 + x1) / 2;
        // nearby on the left, yours on the right
        Panel(new Vector2(x0, y), new Vector2(mid - 8 * S, bottom));
        Panel(new Vector2(mid + 8 * S, y), new Vector2(x1, bottom));
        using (Use(Menu))
        {
            Text(new Vector2(x0 + 20 * S, y + 10 * S), "Within reach", Gold);
            Text(new Vector2(mid + 28 * S, y + 10 * S), "Your stashes", Gold);
        }
        RowLine(x0 + 16 * S, mid - 24 * S, y + 40 * S);
        RowLine(mid + 24 * S, x1 - 16 * S, y + 40 * S);
        var rh = 48 * S;
        var yy = y + 48 * S;
        if (Workshop.Near.Count == 0)
            using (Use(Small)) TextWrapped(new Vector2(x0 + 20 * S, yy), "No stashes within 15 yalms. Scan the map to see where people have left them, then walk up to one.", Soft, mid - 24 * S);
        foreach (var s in Workshop.Near.OrderBy(s => here == null ? 0 : s.Distance(here.Value.Pos)))
        {
            if (yy + rh > bottom - 6 * S) break;
            var a = new Vector2(x0 + 16 * S, yy);
            var b = new Vector2(mid - 24 * S, yy + rh - 4 * S);
            var (clicked, hov) = Hit($"##near{s.Id}", a, b - a);
            StashRow(a, b, s, hov, here == null ? "" : $"{s.Distance(here.Value.Pos):0} y");
            if (hov) itemsHelp = $"{s.Name}, left by {s.Owner}.";
            if (clicked && here is { } p) { var sid = s.Id; Ses.Act(api => api.OpenStash(sid, p), st => Workshop.Opened = st); }
            yy += rh;
        }
        yy = y + 48 * S;
        if (Workshop.MyStashes.Count == 0)
            using (Use(Small)) TextWrapped(new Vector2(mid + 28 * S, yy), "You haven't placed any. Stand where you want one and press Place a stash here.", Soft, x1 - 20 * S);
        foreach (var s in Workshop.MyStashes)
        {
            if (yy + rh > bottom - 6 * S) break;
            var a = new Vector2(mid + 24 * S, yy);
            var b = new Vector2(x1 - 16 * S, yy + rh - 4 * S);
            var (_, hov) = Hit($"##mine{s.Id}", a, b - a);
            StashRow(a, b, s, hov, $"{s.Count ?? 0} inside");
            if (hov) itemsHelp = $"{s.Zone}{(s.Ward > 0 ? $", Ward {s.Ward}" : "")} on {s.World}{(s.HiddenScan ? ", hidden from Scan" : "")}{(s.Locked ? ", only you can put things in" : "")}.";
            var ss = s;
            RightClickMenu(a, b, s.Name, () =>
            [
                new MenuItem(ss.HiddenScan ? "Show on Scan" : "Hide from Scan", () => { ss.HiddenScan = !ss.HiddenScan; Ses.Act(api => api.EditStash(ss), _ => Workshop.LoadMyStashes(), "Saved."); }),
                new MenuItem(ss.Locked ? "Let anyone put things in" : "Only I put things in", () => { ss.Locked = !ss.Locked; Ses.Act(api => api.EditStash(ss), _ => Workshop.LoadMyStashes(), "Saved."); }),
                new MenuItem("Pick it up", () => Confirm.Ask($"Pick up {ss.Name}?", "It disappears from the world and everything still inside comes back to the character who placed it.",
                    "Pick up", () => Ses.Act(api => api.PickUpStash(ss.Id), _ => { Workshop.LoadMyStashes(); Workshop.LookAround(true); Workshop.Load(); }, "Picked up.")), Danger: true, Gap: true),
            ]);
            yy += rh;
        }
        Hints(new Vector2(x0, 0), max,
            ("P", "Place a stash here", OpenPlaceStash),
            ("F", "Refresh", () => { Workshop.LookAround(true); Workshop.LoadMyStashes(); }));
    }

    private static void StashRow(Vector2 a, Vector2 b, Stash s, bool hov, string right)
    {
        var h = b.Y - a.Y;
        if (hov) { GlowBar(a, b); Cursor(new Vector2(a.X - 2 * S, a.Y + h / 2)); }
        var isz = h - 10 * S;
        var ip = new Vector2(a.X + 34 * S, a.Y + 5 * S);
        DL.AddRectFilled(ip - new Vector2(1 * S), ip + new Vector2(isz + 1 * S), U(Gold with { W = 0.6f }));
        if (s.Icon > 0) GameIcon(s.Icon, ip, isz);
        else { DL.AddRectFilled(ip, ip + new Vector2(isz), U(0.3f, 0.18f, 0.06f, 1)); DL.AddRect(ip + new Vector2(isz * 0.15f, isz * 0.35f), ip + new Vector2(isz * 0.85f, isz * 0.85f), U(Gold), 0, ImDrawFlags.None, 2f * S); }
        var nx = ip.X + isz + 12 * S;
        using (Use(Small))
        {
            var rw = Measure(right).X;
            TextRight(new Vector2(b.X - 8 * S, a.Y + (h - Measure(right).Y) / 2), right, Aqua);
            using (Use(Menu)) Text(new Vector2(nx, a.Y + 2 * S), Fit(s.Name, b.X - rw - 20 * S - nx), White);
            Text(new Vector2(nx, a.Y + h - 18 * S), Fit(s.Mine ? $"{s.Zone}{(s.Ward > 0 ? $" W{s.Ward}" : "")}" : $"by {s.Owner}", b.X - rw - 20 * S - nx), Soft);
        }
    }

    /// <summary>An open stash: what's inside on the left (click to take), your bag on the right (click to put in).</summary>
    private void OpenStashScreen(float x0, float x1, float y, float bottom, Vector2 max, Stash s, RpMap.Place? here)
    {
        var near = here != null && s.Distance(here.Value.Pos) <= 15f;
        var mid = (x0 + x1) / 2;
        var h = 46 * S;
        BlueBar(new Vector2(x0, y), new Vector2(x1, y + h));
        using (Use(Blitz.Title)) Text(new Vector2(x0 + 20 * S, y + (h - Measure(s.Name).Y) / 2), Fit(s.Name, mid - x0), White);
        using (Use(Small)) TextRight(new Vector2(x1 - 16 * S, y + 14 * S), near ? $"Left by {s.Owner}" : "You've walked away from it.", near ? Aqua : Orange);
        y += h + 10 * S;
        Panel(new Vector2(x0, y), new Vector2(mid - 8 * S, bottom));
        Panel(new Vector2(mid + 8 * S, y), new Vector2(x1, bottom));
        using (Use(Menu))
        {
            Text(new Vector2(x0 + 20 * S, y + 8 * S), "Inside", Gold);
            Text(new Vector2(mid + 28 * S, y + 8 * S), s.Locked && !s.Mine ? "Your bag  (only its owner puts things in)" : "Your bag", Gold);
        }
        var rh = 40 * S;
        var yy = y + 42 * S;
        foreach (var slot in s.Items ?? new())
        {
            if (yy + rh > bottom - 6 * S) break;
            var a = new Vector2(x0 + 14 * S, yy);
            var b = new Vector2(mid - 22 * S, yy + rh - 4 * S);
            var (clicked, hov) = Hit($"##slot{slot.Id}", a, b - a);
            ItemRow(a, b, slot.Item, slot.Count, hov);
            if (hov) itemsHelp = HelpFor(slot.Item);
            if (clicked && near && Ses.Current is { } c)
            {
                var (sid, cid, sl, cnt, p) = (s.Id, c.Id, slot.Id, slot.Count, here!.Value);
                Ses.Act(api => api.TakeFromStash(sid, cid, sl, cnt, p), _ => { Workshop.Load(); Reopen(sid, p); }, $"Took {slot.Item.Name}.");
            }
            yy += rh;
        }
        if ((s.Items?.Count ?? 0) == 0) using (Use(Small)) Text(new Vector2(x0 + 24 * S, yy), "Empty.", Soft);
        yy = y + 42 * S;
        foreach (var e in Workshop.Bag?.Results ?? new())
        {
            if (yy + rh > bottom - 6 * S) break;
            var a = new Vector2(mid + 22 * S, yy);
            var b = new Vector2(x1 - 14 * S, yy + rh - 4 * S);
            var (clicked, hov) = Hit($"##sbag{e.Id}", a, b - a);
            ItemRow(a, b, e.Item, e.Count, hov);
            if (hov) itemsHelp = HelpFor(e.Item);
            if (clicked && near && (!s.Locked || s.Mine))
            {
                var (sid, eid, cnt, p) = (s.Id, e.Id, e.Count, here!.Value);
                Ses.Act(api => api.PutInStash(sid, eid, cnt, p), _ => { Workshop.Load(); Reopen(sid, p); }, $"Put {e.Item.Name} in.");
            }
            yy += rh;
        }
        Hints(new Vector2(x0, 0), max, ("F", "Refresh", () => { if (here is { } p) Reopen(s.Id, p); }));
    }

    private static void Reopen(string id, RpMap.Place p) =>
        Plugin.Session.Act(api => api.OpenStash(id, p), st => Workshop.Opened = st);

    // ---------- Workshop ----------

    private void EditCreation(WsItem it)
    {
        itemsTab = 3;
        wsTab = 0;
        Page = Page.Workshop;
        bagOpen = null;
        wsEdit = it.Clone();
        wsPage = 0;
        wsStep = 0;
        wsScroll = 0;
    }

    private static WsItem NewThing(string kind) => kind switch
    {
        "document" => new WsItem { Kind = "document", Name = "New document", Icon = 0, Data = new ItemData { Style = "parchment", Pages = [""], Category = "Document" } },
        "quest" => new WsItem
        {
            Kind = "quest", Name = "New quest",
            Data = new ItemData
            {
                Category = "Quest",
                Steps = [new QuestStep { Title = "Find out what's wrong", Dialogue = [new DlgLine { Speaker = "Someone", Text = "There you are, {first}. I need a hand." }] }],
            },
        },
        _ => new WsItem { Kind = "item", Name = "New item", Data = new ItemData() },
    };

    private void WorkshopTab(float x0, float x1, float y, float bottom, Vector2 max)
    {
        var lw = Math.Min(380 * S, (x1 - x0) * 0.34f);
        var lx1 = x0 + lw;
        Panel(new Vector2(x0, y), new Vector2(lx1, bottom));
        using (Use(Menu)) Text(new Vector2(x0 + 20 * S, y + 8 * S), "Your creations", Gold);
        RowLine(x0 + 16 * S, lx1 - 16 * S, y + 38 * S);
        var rh = 40 * S;
        var yy = y + 44 * S;
        var list = Workshop.Mine;
        var rows = (int)Math.Max(1, (bottom - yy - 8 * S) / rh);
        if (ImGui.IsMouseHoveringRect(new Vector2(x0, y), new Vector2(lx1, bottom)) && ImGui.IsWindowHovered())
            wsScroll -= (int)ImGui.GetIO().MouseWheel;
        wsScroll = Math.Clamp(wsScroll, 0, Math.Max(0, list.Count - rows));
        if (list.Count == 0)
            using (Use(Small)) TextWrapped(new Vector2(x0 + 20 * S, yy), Workshop.MineLoaded ? "Nothing yet. Make an item, a document or a quest below." : "Loading...", Soft, lx1 - 16 * S);
        for (var i = wsScroll; i < list.Count && i < wsScroll + rows; i++)
        {
            var it = list[i];
            var a = new Vector2(x0 + 12 * S, yy);
            var b = new Vector2(lx1 - 10 * S, yy + rh - 4 * S);
            var (clicked, hov) = Hit($"##ws{it.Id}", a, b - a);
            ItemRow(a, b, it, 0, hov || wsEdit?.Id == it.Id);
            if (hov) itemsHelp = $"{(it.IsDoc ? "Document" : it.IsQuest ? "Quest" : Workshop.QualityName(it.Quality) + " item")}. Code {it.Id}{(it.Shared ? ", shared" : "")}.";
            if (clicked) EditCreation(it);
            yy += rh;
        }

        // the editor
        var ex0 = lx1 + 16 * S;
        Panel(new Vector2(ex0, y), new Vector2(x1, bottom));
        var e = wsEdit;
        if (e == null)
        {
            using (Use(Menu)) Text(new Vector2(ex0 + 24 * S, y + 16 * S), "The Workshop", Gold);
            using (Use(Small))
            {
                var ty = TextWrapped(new Vector2(ex0 + 24 * S, y + 52 * S),
                    "Make things for your stories. Items can be used (with a line of text and a dice roll of your choosing), documents are letters, " +
                    "flyers and books people can read, and quests are step-by-step adventures with talk and choices. Give them out, leave them in " +
                    "stashes, or share their code. Fix a typo later and every copy out there updates.", Soft, x1 - 24 * S) + 16 * S;
                Text(new Vector2(ex0 + 24 * S, ty), "Import with a code someone shared:", White);
                ImGui.SetCursorScreenPos(new Vector2(ex0 + 24 * S, ty + 22 * S));
                Options.PushFieldStyle();
                ImGui.SetNextItemWidth(260 * S);
                ImGui.InputTextWithHint("##importcode", "IT-...", ref importCode, 40);
                ImGui.SameLine();
                if (Options.Btn("Import") && Ses.Current is { } c && importCode.Trim() != "")
                {
                    var (code, cid) = (importCode.Trim(), c.Id);
                    Ses.Act(api => api.ImportItem(code, cid), _ => { importCode = ""; Workshop.Load(); }, "Imported into your bag.");
                }
                Options.PopFieldStyle();
            }
            Hints(new Vector2(x0, 0), max,
                ("I", "New item", () => EditCreation(NewThing("item"))),
                ("D", "New document", () => EditCreation(NewThing("document"))),
                ("Q", "New quest", () => EditCreation(NewThing("quest"))),
                ("F", "Refresh", Workshop.LoadCreations));
            return;
        }

        // scrolling form
        var areaMin = new Vector2(ex0 + 4 * S, y + 6 * S);
        var areaMax = new Vector2(x1 - 4 * S, bottom - 6 * S);
        ImGui.SetCursorScreenPos(areaMin);
        Options.PushFieldStyle();
        if (ImGui.BeginChild("##wsform", areaMax - areaMin))
        {
            ImGui.SetWindowFontScale(Blitz.Fs);
            var o0 = ImGui.GetCursorScreenPos() + new Vector2(10 * S, 6 * S);
            var w = areaMax.X - areaMin.X - 36 * S;
            var labelRight = o0.X + Math.Clamp(w * 0.3f, 140 * S, 230 * S);
            var o = new Options(labelRight, Math.Min(560 * S, w - (labelRight - o0.X) - 50 * S), o0.Y, o0.X) { Right = o0.X + w };
            o.Heading(e.Id == "" ? (e.IsDoc ? "New document" : e.IsQuest ? "New quest" : "New item") : $"{(e.IsDoc ? "Document" : e.IsQuest ? "Quest" : "Item")}  \u00B7  {e.Id}");
            var name = e.Name; o.TextField("Name", ref name, 60, ""); e.Name = name;
            var icon = e.Icon; o.Icon("Icon", ref icon, "The picture people see when they look at it."); e.Icon = icon;
            MarkField(o, e);
            if (!e.IsDoc && !e.IsQuest) { var q = e.Quality; o.Choice("Quality", ref q, Workshop.QualityNames, "The colour its name shows in."); e.Quality = q; }
            var d = e.Data;
            var cat = d.Category; o.TextField("Category", ref cat, 40, "", "Weapon, Letter, Potion, Junk..."); d.Category = cat;
            if (!e.IsDoc && !e.IsQuest)
            {
                var sl = Math.Max(0, Array.IndexOf(WornKeys, d.Slot));
                o.Choice("Worn as", ref sl, WornNames, "Where Equip puts it."); d.Slot = WornKeys[sl];
                if (Workshop.WornAs(e) == "weapon") GlowField(o, e); else d.Glow = "";
            }
            o.Begin("Description", "Shown when someone inspects it. Formatting works as on About pages.");
            var desc = d.Description;
            ImGui.InputTextMultiline("##wsdesc", ref desc, 2000, new Vector2(o.ValueW, 90 * S)); d.Description = desc;
            o.Finish();
            if (!e.IsQuest)
            {
                var val = d.Value; o.TextField("Value", ref val, 40, "", "5 gil, priceless..."); d.Value = val;
                var wt = d.Weight; o.TextField("Weight", ref wt, 40, "", "Light, 2 ponze..."); d.Weight = wt;
            }
            var uq = d.Unique; o.Toggle("Unique", ref uq, "Nobody can carry more than one."); d.Unique = uq;
            var sh = e.Shared; o.Toggle("Anyone with the code", ref sh, "Anyone you give the code to can import a copy. Off: only you can make copies."); e.Shared = sh;

            if (e.IsDoc) DocumentFields(o, d);
            else if (e.IsQuest) QuestFields(o, e);
            else
            {
                o.Heading("Using it");
                var us = d.Usable; o.Toggle("Usable", ref us, "Gives it a Use command."); d.Usable = us;
                if (d.Usable)
                {
                    var verb = d.UseVerb; o.TextField("Command", ref verb, 24, "What Use is called: Drink, Eat, Read, Flip...", "Use"); d.UseVerb = verb;
                    o.Begin("When used", "Shown only to the person using it. {me} becomes their name.");
                    var ut = d.UseText;
                    ImGui.InputTextMultiline("##wsuse", ref ut, 400, new Vector2(o.ValueW, 56 * S)); d.UseText = ut;
                    o.Finish();
                    var dice = d.Dice; o.TextField("Dice", ref dice, 20, "Rolled fairly by the server each use, e.g. 1d10 or 2d6+1. Leave empty for none.", "1d20"); d.Dice = dice;
                    var co = d.Consumable; o.Toggle("Used up", ref co, "One is taken away when it's used."); d.Consumable = co;
                    if (co) { var un = d.Uses; o.Int("After this many uses", ref un, 1, 99, ""); d.Uses = un; }
                    var cd = d.Cooldown; o.Int("Wait between uses", ref cd, 0, 10080, "In minutes. 0 = no wait."); d.Cooldown = cd;

                    o.Heading("Conditions");
                    var hasAura = d.Aura != null;
                    o.Toggle("Puts one on", ref hasAura, "Using it gives the user a condition everyone can see on their bar and target card: Drunk, Soaked, Glowing...");
                    if (hasAura && d.Aura == null) d.Aura = new AuraDef { Name = "", Minutes = 30 };
                    if (!hasAura) d.Aura = null;
                    if (d.Aura is { } au)
                    {
                        var an = au.Name; o.TextField("Condition", ref an, 32, "", "Tipsy"); au.Name = an;
                        var ai = au.Icon; o.Icon("Its icon", ref ai, ""); au.Icon = ai;
                        var am = au.Minutes; o.Int("Minutes", ref am, 0, 10080, "How long it lasts. 0 = until they take it off."); au.Minutes = am;
                        var anote = au.Note; o.TextField("Note", ref anote, 160, "Shown when someone hovers it."); au.Note = anote;
                    }
                    var cl = d.ClearAura; o.TextField("Takes off", ref cl, 32, "The name of a condition it cures, e.g. Injured. Leave empty for none.", "Injured"); d.ClearAura = cl;
                }
            }

            if (e.IsDoc || e.IsQuest || d.Usable) RuleFields(o, e);
            if (!e.IsQuest) RecipeFields(o, e);

            ImGui.SetCursorScreenPos(new Vector2(o0.X, o.Y));
            ImGui.Dummy(new Vector2(1, 24 * S));
        }
        ImGui.EndChild();
        Options.PopFieldStyle();

        var hints = new List<(string, string, Action)>
        {
            ("S", e.Id == "" ? "Save + add to bag" : "Save", SaveCreation),
        };
        if (e.IsDoc) hints.Add(("R", "Preview", () => Plugin.Doc.Show(e.Clone(), true)));
        if (e.IsQuest && e.Data.Steps.Count > 0) hints.Add(("T", "Play talk", () => Plugin.Talk.Play(null, e.Clone(), Math.Clamp(wsStep, 0, e.Data.Steps.Count - 1))));
        if (e.Id != "")
        {
            hints.Add(("A", "Add to bag", () => { if (Ses.Current is { } c) { var (id, cid) = (e.Id, c.Id); Ses.Act(api => api.AddCopies(id, cid, 1), _ => Workshop.Load(), "One more in your bag."); } }));
            hints.Add(("C", "Copy code", () => { ImGui.SetClipboardText(e.Id); Ses.Note($"Code {e.Id} copied.{(e.Shared ? "" : " Tick \"Anyone with the code\" so others can import it.")}"); }));
            hints.Add(("D", "Delete", () => Confirm.Ask($"Delete {e.Name}?", "No new copies can be made. Copies people already have keep working.",
                "Delete", () => Ses.Act(api => api.DeleteItem(e.Id), _ => { wsEdit = null; Workshop.LoadCreations(); }, "Deleted."))));
        }
        hints.Add(("X", "Close", () => wsEdit = null));
        Hints(new Vector2(x0, 0), max, hints.ToArray());
    }

    /// <summary>The small icon beside its name in your bag, on your equipment and in the battle menu.</summary>
    private static void MarkField(Options o, WsItem e)
    {
        o.Begin("List icon", "The small one beside its name in your inventory, on your equipment and in battles.");
        var picked = Marks.Picked(e);
        var h = ImGui.GetFrameHeight() + 2 * S;
        var p = ImGui.GetCursorScreenPos();
        var (click, hov) = Hit("##mark", p, new Vector2(o.ValueW, h));
        DL.AddRectFilled(p, p + new Vector2(o.ValueW, h), U(0.02f, 0.10f, 0.25f, hov ? 0.75f : 0.45f), 4 * S);
        DL.AddRect(p, p + new Vector2(o.ValueW, h), U(0.55f, 0.9f, 1f, hov ? 0.8f : 0.4f), 4 * S, ImDrawFlags.None, 1.2f * S);
        Marks.Draw(Marks.Of(e), new Vector2(p.X + 22 * S, p.Y + h / 2), h * 0.36f);
        Text(new Vector2(p.X + 44 * S, p.Y + (h - Measure("Ag").Y) / 2), picked == Marks.Mark.None ? $"Automatic ({Marks.NameOf(Marks.Of(e))})" : Marks.NameOf(picked), White);
        if (click) ImGui.OpenPopup("##markpick");
        if (ImGui.BeginPopup("##markpick"))
        {
            const int across = 16;
            var cell = 44 * S;
            var at = ImGui.GetCursorScreenPos();
            var y = at.Y;
            if (One("auto", at, new Vector2(across * cell, 32 * S), picked == Marks.Mark.None)) Pick("");
            Text(new Vector2(at.X + 10 * S, y + (32 * S - Measure("Ag").Y) / 2), "Automatic", White);
            y += 40 * S;
            foreach (var (name, marks) in Marks.Groups)
            {
                Text(new Vector2(at.X + 4 * S, y), name, Aqua);
                y += Measure("Ag").Y + 4 * S;
                for (var i = 0; i < marks.Length; i++)
                {
                    var q = new Vector2(at.X + i % across * cell, y + i / across * cell);
                    if (One(marks[i].ToString(), q, new Vector2(cell - 4 * S), picked == marks[i])) Pick(marks[i].ToString());
                    if (ImGui.IsItemHovered()) ImGui.SetTooltip(Marks.NameOf(marks[i]));
                    Marks.Draw(marks[i], q + new Vector2(cell - 4 * S) / 2, 15 * S, corner: false);
                }
                y += ((marks.Length - 1) / across + 1) * cell + 6 * S;
            }
            ImGui.SetCursorScreenPos(at);
            ImGui.Dummy(new Vector2(across * cell, y - at.Y));
            ImGui.EndPopup();
        }
        ImGui.SetCursorScreenPos(new Vector2(p.X, p.Y + h));
        o.Finish();

        void Pick(string m) { e.Data.Mark = m; Sfx.Request(Sfx.Kind.Confirm); ImGui.CloseCurrentPopup(); }
        static bool One(string id, Vector2 a, Vector2 size, bool on)
        {
            var (c, over) = Hit("##mk" + id, a, size);
            if (on || over) DL.AddRectFilled(a, a + size, on ? U(0.36f, 0.24f, 0.72f, 0.9f) : U(0.25f, 0.55f, 1f, 0.35f), 5 * S);
            if (on) DL.AddRect(a, a + size, U(Gold), 5 * S, ImDrawFlags.None, 1.6f * S);
            return c;
        }
    }

    private static string glowSearch = "";
    private static bool glowAll;

    /// <summary>The effect a weapon of yours has: any of the game's own, shown on what you really hold.</summary>
    private static void GlowField(Options o, WsItem e)
    {
        var d = e.Data;
        o.Begin("Weapon effect", "The glow, sparks or flames of another weapon, on whichever one you're really holding while this is equipped. Only for looks, and everyone with Commsphere sees it.");
        if (Options.Btn((d.Glow == "" ? "None" : WeaponGlow.NameOf(d.Glow)) + "##glow", new Vector2(o.ValueW - (d.Glow != "" ? 100 * S : 0), 0))) { _ = WeaponGlow.All; ImGui.OpenPopup("##glowpick"); }
        if (d.Glow != "") { ImGui.SameLine(); if (Options.Btn("Remove##glow")) { d.Glow = ""; WeaponGlow.Try(""); } }
        ImGui.SetNextWindowSize(new Vector2(560, 480) * S);
        if (ImGui.BeginPopup("##glowpick"))
        {
            Options.VioletTitle("Choose an Effect");
            ImGui.SetNextItemWidth(300 * S);
            ImGui.InputTextWithHint("##glowsearch", "Search by weapon name", ref glowSearch, 40);
            var kind = WeaponGlow.MyKind;
            if (kind != 0) { ImGui.SameLine(); ImGui.Checkbox("Every kind of weapon", ref glowAll); }
            ImGui.TextColored(Soft, "Click one to try it on what you're holding. Ones from your own kind of weapon fit best.");
            var all = WeaponGlow.All;
            if (all == null) ImGui.TextColored(Soft, "Gathering them...");
            else if (ImGui.BeginChild("##glowlist", new Vector2(-1, -1)))
            {
                ImGui.SetWindowFontScale(Blitz.Fs);
                var q = glowSearch.Trim();
                var shown = all.Where(g => (glowAll || kind == 0 || g.Kind == kind) && (q == "" || g.Name.Contains(q, StringComparison.OrdinalIgnoreCase))).ToList();
                if (shown.Count == 0) ImGui.TextColored(Soft, q != "" ? "Nothing by that name." : "None for this kind of weapon. Tick \"Every kind of weapon\".");
                var row = 38 * S;
                var from = ImGui.GetCursorScreenPos();
                var w = ImGui.GetContentRegionAvail().X;
                var first = Math.Max(0, (int)(ImGui.GetScrollY() / row) - 1);
                var last = Math.Min(shown.Count, first + (int)(ImGui.GetWindowHeight() / row) + 3);
                for (var i = first; i < last; i++)
                {
                    var g = shown[i];
                    var a = from + new Vector2(0, i * row);
                    var (click, hov) = Hit("##gl" + g.Key, a, new Vector2(w, row - 4 * S));
                    if (d.Glow == g.Key || hov) DL.AddRectFilled(a, a + new Vector2(w, row - 4 * S), d.Glow == g.Key ? U(0.36f, 0.24f, 0.72f, 0.9f) : U(0.25f, 0.55f, 1f, 0.30f), 4 * S);
                    GameIcon(g.Icon, a + new Vector2(4, 2) * S, row - 8 * S);
                    var right = kind != 0 && !glowAll ? g.More > 0 ? $"and {g.More} more" : "" : g.KindName;
                    using (Use(Small)) { right = Fit(right, w * 0.35f); Text(a + new Vector2(w - Measure(right).X - 10 * S, (row - 4 * S - Measure("Ag").Y) / 2), right, Soft); }
                    Text(a + new Vector2(row + 4 * S, (row - 4 * S - Measure("Ag").Y) / 2), Fit(g.Name, w * 0.6f - row), d.Glow == g.Key ? Gold : White);
                    if (click) { d.Glow = g.Key; WeaponGlow.Try(g.Key); Sfx.Request(Sfx.Kind.Confirm); }
                }
                ImGui.SetCursorScreenPos(from);
                ImGui.Dummy(new Vector2(1, shown.Count * row));
            }
            if (all != null) ImGui.EndChild();
            ImGui.EndPopup();
        }
        o.Finish();
    }

    /// <summary>Crafting: what it takes from your bag to make one. Anyone who carries one, or has its code, can make more.</summary>
    private void RecipeFields(Options o, WsItem e)
    {
        o.Heading("Recipe");
        o.Note("Optional. What making one takes from your bag. People who carry one (or can import its code) can make more from their bag's right-click menu.");
        var d = e.Data;
        var mine = Workshop.Mine.Where(m => m.Id != e.Id && !m.IsQuest).ToList();
        if (mine.Count == 0) { o.Note("Make the ingredients as items first.", Soft); return; }
        var names = mine.Select(m => m.Name).ToArray();
        for (var i = 0; i < d.Recipe.Count; i++)
        {
            var r = d.Recipe[i];
            ImGui.PushID($"rec{i}");
            o.Begin($"Needs", "");
            var sel = Math.Max(0, mine.FindIndex(m => m.Id == r.Item));
            ImGui.SetNextItemWidth(60 * S);
            var cnt = r.Count;
            if (ImGui.InputInt("##rc", ref cnt, 0, 0)) r.Count = Math.Clamp(cnt, 1, 99);
            ImGui.SameLine();
            ImGui.TextColored(Soft, "x");
            ImGui.SameLine();
            if (Options.Dropdown("##ri", "Ingredient", ref sel, names, 240 * S)) r.Item = mine[sel].Id;
            if (r.Item == "") r.Item = mine[sel].Id;
            ImGui.SameLine();
            var remove = Options.SmallBtn("Remove");
            o.Finish();
            ImGui.PopID();
            if (remove) { d.Recipe.RemoveAt(i); break; }
        }
        if (d.Recipe.Count < 6)
        {
            ImGui.SetCursorScreenPos(new Vector2(o.ValueX, o.Y));
            if (Options.Btn("+ Ingredient")) d.Recipe.Add(new Ingredient { Item = mine[0].Id, Count = 1 });
            o.Y = ImGui.GetCursorScreenPos().Y + 10 * S;
        }
    }

    private void SaveCreation()
    {
        var e = wsEdit;
        if (e == null || Ses.Current is not { } c) return;
        if (e.Name.Trim() == "") { Ses.Note("Give it a name first.", true); return; }
        var copy = e.Clone();
        if (Unfinished(copy) is { } gap) { Ses.Note(gap, true); return; }
        if (copy.Id == "")
            Ses.Act(api => api.CreateItem(copy, c.Id, true), made =>
            {
                if (wsEdit != null) wsEdit.Id = made.Id;
                Workshop.Load(true);
            }, $"{copy.Name} made. One is in your bag.");
        else
            Ses.Act(api => api.SaveItem(copy), _ => Workshop.Load(true), "Saved. Every copy shows the change.");
    }

    private static readonly string[] WornKeys = ["", .. Workshop.Slots.Where(s => s.Key != "ring2").Select(s => s.Key)];
    private static readonly string[] WornNames = ["Not worn", .. Workshop.Slots.Where(s => s.Key != "ring2").Select(s => s.Label)];
    private static readonly string[] DocStyles = ["parchment", "letter", "book", "sphere", "plain"];
    private static readonly string[] DocStyleNames = ["Parchment", "Letter paper", "Book page", "Sphere screen", "Plain"];

    private void DocumentFields(Options o, ItemData d)
    {
        o.Heading("Pages");
        var st = Math.Max(0, Array.IndexOf(DocStyles, d.Style));
        o.Choice("Look", ref st, DocStyleNames, "The paper it's read on."); d.Style = DocStyles[st];
        if (d.Pages.Count == 0) d.Pages.Add("");
        wsPage = Math.Clamp(wsPage, 0, d.Pages.Count - 1);
        o.Begin("Page", "");
        if (ImGui.ArrowButton("##pgprev", ImGuiDir.Left) && wsPage > 0) wsPage--;
        ImGui.SameLine();
        ImGui.TextColored(White, $"{wsPage + 1} of {d.Pages.Count}");
        ImGui.SameLine();
        if (ImGui.ArrowButton("##pgnext", ImGuiDir.Right) && wsPage < d.Pages.Count - 1) wsPage++;
        ImGui.SameLine();
        if (d.Pages.Count < 30 && Options.Btn("Add page")) { d.Pages.Insert(wsPage + 1, ""); wsPage++; }
        ImGui.SameLine();
        if (d.Pages.Count > 1 && Options.Btn("Remove page")) { d.Pages.RemoveAt(wsPage); wsPage = Math.Max(0, wsPage - 1); }
        o.Finish();
        o.Begin("Text", "{h1}Title{/h1}, {h2}Heading{/h2}, {col:FFC83A}colour{/col}, {icon:60001:24} work here like on About pages. {me} becomes the reader's name. {do*open*Open the box} makes words they can click; say what happens under What it does.");
        var t = d.Pages[wsPage];
        ImGui.InputTextMultiline("##wspage", ref t, 6000, new Vector2(o.ValueW + 120 * S, 260 * S));
        d.Pages[wsPage] = t;
        o.Finish();
    }

    private static readonly string[] GoalKeys = ["", "place", "item", "talk", "emote", "say", "time", "weather"];
    private static readonly string[] GoalKinds = ["Step done (by hand)", "They reach a place", "They have an item", "They go up to someone", "They do an emote", "They say something", "It's a certain time", "It's a certain weather"];

    private static string[] GotoNames(ItemData d)
    {
        var list = new List<string> { "Carry on talking", "End the talk", "Finish the quest" };
        for (var i = 0; i < d.Steps.Count; i++) list.Add($"Go to step {i + 1}: {d.Steps[i].Title}");
        return list.ToArray();
    }

    private void QuestFields(Options o, WsItem e)
    {
        var d = e.Data;
        o.Begin("Summary", "What the quest is about, shown in the Journal.");
        var sm = d.Summary;
        ImGui.InputTextMultiline("##wssum", ref sm, 600, new Vector2(o.ValueW, 60 * S)); d.Summary = sm;
        o.Finish();
        var rw = d.Reward; o.TextField("Reward", ref rw, 200, "Told to the player: a thank you, a favour owed.", "A bag of gil, a favour owed..."); d.Reward = rw;
        RewardFields(o, e);
        var camp = d.Campaign; o.TextField("Campaign", ref camp, 60, "The bigger story this quest is part of. Leave empty if it stands alone."); d.Campaign = camp;
        if (camp.Trim() != "") { var chn = d.Chapter; o.Int("Chapter", ref chn, 0, 99, "To hand over the next chapter, add \"When the quest is finished\" further down."); d.Chapter = chn; }

        o.Heading("Steps");
        if (d.Steps.Count == 0) d.Steps.Add(new QuestStep { Title = "First step" });
        wsStep = Math.Clamp(wsStep, 0, d.Steps.Count - 1);
        o.Begin("Step", "");
        var names = d.Steps.Select((s, i) => $"{i + 1}. {(s.Title == "" ? "(untitled)" : s.Title)}").ToArray();
        Options.Dropdown("##wsstep", "Step", ref wsStep, names, Math.Min(o.ValueW, 320 * S));
        ImGui.SameLine();
        if (d.Steps.Count < 30 && Options.Btn("Add step")) { ShiftSteps(d, wsStep + 1, 1); d.Steps.Insert(wsStep + 1, new QuestStep { Title = "Next step" }); wsStep++; }
        ImGui.SameLine();
        if (d.Steps.Count > 1 && Options.Btn("Remove step")) { d.Steps.RemoveAt(wsStep); ShiftSteps(d, wsStep, -1); wsStep = Math.Max(0, wsStep - 1); }
        o.Finish();
        var st = d.Steps[wsStep];
        var ti = st.Title; o.TextField("Title", ref ti, 80, "The objective, e.g. \"Speak to the innkeeper\"."); st.Title = ti;
        o.Begin("Text", "What's happening at this step.");
        var tx = st.Text;
        ImGui.InputTextMultiline("##wssteptext", ref tx, 1500, new Vector2(o.ValueW, 70 * S)); st.Text = tx;
        o.Finish();
        var hi = st.Hint; o.TextField("Hint", ref hi, 200, "Shown under the step if they're stuck."); st.Hint = hi;

        // finishes by itself: reach a place, or have something in your bag
        var gk = Math.Max(0, Array.IndexOf(GoalKeys, st.Goal?.Kind ?? ""));
        o.Choice("Finishes when", ref gk, GoalKinds, "Leave it to Step done, or let the step finish by itself.");
        if (gk == 0) st.Goal = null;
        else
        {
            st.Goal ??= new StepGoal();
            st.Goal.Kind = GoalKeys[gk];
            if (gk > 2) GoalFields(o, st.Goal);
            else if (gk == 1)
            {
                o.Begin("The place", "");
                ImGui.TextColored(st.Goal.Territory > 0 ? White : Soft, st.Goal.Territory > 0 ? $"{st.Goal.Zone}{(st.Goal.Ward > 0 ? $", Ward {st.Goal.Ward}" : "")} ({st.Goal.X:0}, {st.Goal.Z:0})" : "Not set yet");
                ImGui.SameLine();
                if (Options.SmallBtn("Use where I'm standing") && RpMap.Where() is { } wh)
                {
                    st.Goal.Territory = wh.Territory; st.Goal.Ward = wh.Ward; st.Goal.Zone = wh.Zone; st.Goal.X = wh.Pos.X; st.Goal.Z = wh.Pos.Z;
                }
                o.Finish();
                var rad = st.Goal.Radius; o.Int("Within (yalms)", ref rad, 3, 200, "How close they need to get."); st.Goal.Radius = rad;
            }
            else
            {
                var all = Workshop.Mine.Where(m => !m.IsQuest).ToList();
                if (all.Count == 0) o.Note("Make the item first.", Soft);
                else
                {
                    var gi = Math.Max(0, all.FindIndex(m => m.Id == st.Goal.Item));
                    o.Choice("Having", ref gi, all.Select(m => m.Name).ToArray(), "When this is in their bag, the step finishes. Hand it to them, or hide it in a stash.");
                    st.Goal.Item = all[gi].Id;
                    st.Goal.ItemName = all[gi].Name;
                    var gc = st.Goal.Count; o.Int("How many", ref gc, 1, 99, ""); st.Goal.Count = gc;
                }
            }
        }

        o.Heading("Talk at this step");
        o.Note("Played one line at a time. An answer can carry on, end the talk, jump to another step or finish the quest. More adds conditions, a dice check, and things it does.");
        var gotoNames = GotoNames(d);
        for (var li = 0; li < st.Dialogue.Count; li++)
        {
            var ln = st.Dialogue[li];
            ImGui.PushID($"ln{li}");
            o.Begin($"Line {li + 1}", "");
            var face = ln.Icon;
            if (IconPicker.Button($"face{li}", ref face, ImGui.GetFrameHeight(), "Face")) ln.Icon = face;
            ImGui.SameLine();
            var sp = ln.Speaker;
            ImGui.SetNextItemWidth(160 * S);
            ImGui.InputTextWithHint("##sp", "Who speaks", ref sp, 40); ln.Speaker = sp;
            ImGui.SameLine();
            if (Options.SmallBtn("Up") && li > 0) { (st.Dialogue[li - 1], st.Dialogue[li]) = (st.Dialogue[li], st.Dialogue[li - 1]); }
            ImGui.SameLine();
            if (Options.SmallBtn("Remove")) { st.Dialogue.RemoveAt(li); ImGui.PopID(); o.Finish(); break; }
            o.Finish();
            ImGui.SetCursorScreenPos(new Vector2(o.ValueX, o.Y - 6 * S));
            var lt = ln.Text;
            ImGui.InputTextMultiline("##lt", ref lt, 600, new Vector2(o.ValueW + 120 * S, 50 * S)); ln.Text = lt;
            o.Y = ImGui.GetCursorScreenPos().Y + 4 * S;
            for (var ci = 0; ci < ln.Choices.Count; ci++)
            {
                var ch = ln.Choices[ci];
                ImGui.PushID($"c{ci}");
                ImGui.SetCursorScreenPos(new Vector2(o.ValueX + 20 * S, o.Y));
                ImGui.TextColored(Gold, "\u25B8");
                ImGui.SameLine();
                var ct = ch.Text;
                ImGui.SetNextItemWidth(220 * S);
                ImGui.InputTextWithHint("##ct", "Answer", ref ct, 120); ch.Text = ct;
                ImGui.SameLine();
                var gi = ch.Goto < 0 ? -ch.Goto - 1 : ch.Goto + 3;
                gi = Math.Clamp(gi, 0, gotoNames.Length - 1);
                Options.Dropdown("##cg", "Then", ref gi, gotoNames, 240 * S);
                ch.Goto = gi < 3 ? -(gi + 1) : gi - 3;
                ImGui.SameLine();
                if (ch.Id == "") ch.Id = Rule.NewId();
                var extra = ch.If.Count > 0 || ch.Then.Count > 0 || ch.Dice != "";
                if (Options.SmallBtn(moreOpen.Contains(ch.Id) ? "Less" : extra ? "More *" : "More")) { if (!moreOpen.Remove(ch.Id)) moreOpen.Add(ch.Id); }
                ImGui.SameLine();
                var remove = Options.SmallBtn("x");
                o.Y = ImGui.GetCursorScreenPos().Y + 2 * S;
                if (moreOpen.Contains(ch.Id)) ChoiceMore(o, e, ch, gotoNames);
                ImGui.PopID();
                if (remove) { ln.Choices.RemoveAt(ci); break; }
            }
            if (ln.Choices.Count < 4)
            {
                ImGui.SetCursorScreenPos(new Vector2(o.ValueX + 20 * S, o.Y));
                if (Options.SmallBtn("+ Answer")) ln.Choices.Add(new DlgChoice { Text = "", Goto = -1 });
                o.Y = ImGui.GetCursorScreenPos().Y + 10 * S;
            }
            ImGui.PopID();
        }
        if (st.Dialogue.Count < 40)
        {
            ImGui.SetCursorScreenPos(new Vector2(o.ValueX, o.Y));
            if (Options.Btn("+ Line")) st.Dialogue.Add(new DlgLine { Speaker = st.Dialogue.LastOrDefault()?.Speaker ?? "" });
            o.Y = ImGui.GetCursorScreenPos().Y + 10 * S;
        }
    }
}
