using System.Numerics;
using Dalamud.Bindings.ImGui;
using static Commsphere.UI.Blitz;

namespace Commsphere.UI;

// The Quest Maker's groups of enemies, what they leave, and the things lying about to be looked at.
public sealed partial class MainWindow
{
    private int groupSel = -1, thingSel = -1;
    private QuestThing? saveSel;
    private string dropFind = "", thingFind = "";
    private int thingFrom;
    private (string Key, List<Things.Entry> Rows) thingRows = ("\0", []);

    // ---------- who's met on the way ----------

    private float Groups(QuestStep s, float x, float y, float r)
    {
        // from before there were groups
        if (s.Groups.Count == 0 && s.WalkFoes.Count > 0) { s.Groups = Encounters.Split(s.WalkFoes); s.WalkFoes = []; }
        Label(new Vector2(x, y), "Groups they meet"); y += 22 * S;
        for (var i = 0; i < s.Groups.Count; i++)
        {
            var g = s.Groups[i];
            var (a, b) = (new Vector2(x, y), new Vector2(r, y + 32 * S));
            var (clicked, hov) = Hit($"##grp{i}", a, new Vector2(b.X - a.X - 34 * S, 32 * S));
            if (groupSel == i) PickedRow(a, b); else if (hov) GlowBar(a, b); else RowLine(a.X, b.X, b.Y);
            using (Use(Menu)) Text(new Vector2(x + 8 * S, y + 4 * S), (i + 1).ToString(), new Vector4(1f, 0.6f, 0.54f, 1));
            using (Use(Small)) Text(new Vector2(x + 36 * S, y + 8 * S), Fit(GroupSays(g), r - x - 80 * S), White);
            if (Pill($"grx{i}", "x", new Vector2(r - 28 * S, y + 2 * S), out _, h: 26 * S)) { if (view.Circle == g) view.Circle = null; s.Groups.RemoveAt(i); groupSel = -1; break; }
            if (clicked) groupSel = groupSel == i ? -1 : i;
            y += 36 * S;
            if (groupSel != i) continue;
            y += 4 * S;
            var l = x + 16 * S;
            g.Local = Seg($"grl{i}", ["I pick them", "Whoever lives there"], g.Local ? 1 : 0, new Vector2(l, y), r - l) == 1; y += 40 * S;
            if (g.Local)
            {
                using (Use(Small)) Text(new Vector2(l, y + 6 * S), "Only ones called", Soft);
                g.Called = Field($"grc{i}", g.Called, 40, new Vector2(l + 124 * S, y), r - l - 124 * S, "Anything that lives there"); y += 36 * S;
                using (Use(Small)) Text(new Vector2(l, y + 6 * S), "How many", Soft);
                g.Many = Seg($"grm{i}", ["1", "2", "3", "4", "5"], g.Many - 1, new Vector2(l + 124 * S, y), r - l - 124 * S) + 1; y += 38 * S;
                using (Use(Small)) Text(new Vector2(l, y + 6 * S), "Toughness", Soft);
                g.Level = Seg($"grt{i}", ["Easy", "Fair", "Hard"], Math.Min(2, g.Level), new Vector2(l + 124 * S, y), r - l - 124 * S); y += 40 * S;
            }
            else FoeChips($"grf{i}", g.Foes, 5, l, ref y, r);
            g.Again = Seg($"gra{i}", ["Met once", "Keep turning up"], g.Again ? 1 : 0, new Vector2(l, y), r - l) == 1; y += 38 * S;
            var ring = Seg($"grw{i}", ["Along the way", "In a circle on the map"], g.T > 0 || view.Circle == g ? 1 : 0, new Vector2(l, y), r - l) == 1; y += 38 * S;
            if (!ring) { g.T = 0; if (view.Circle == g) view.Circle = null; }
            else
            {
                if (g.T == 0 && view.Circle == null) view.Ring(g);
                if (Pill($"grp{i}", g.T == 0 ? "Click the map" : "Move it", new Vector2(l, y), out var e, view.Circle == g)) view.Ring(view.Circle == g ? null : g);
                using (Use(Small)) Text(new Vector2(e + 12 * S, y + 7 * S), "Size", Soft);
                g.Radius = Number($"grr{i}", g.Radius, 10, 400, new Vector2(e + 48 * S, y));
                using (Use(Small)) Text(new Vector2(e + 166 * S, y + 7 * S), "yalms", Soft); y += 40 * S;
            }
            using (Use(Small)) Text(new Vector2(l, y), Fit(g.T > 0 || view.Circle == g ? "Only if they go through the circle." : g.Again ? "As often as you say below." : "They can't finish the step until these are beaten.", r - l), Soft); y += 26 * S;
            g.Text = Field($"grs{i}", g.Text, 300, new Vector2(l, y), r - l, "On the screen as it starts, if anything"); y += 40 * S;
            DropFields($"gd{i}", g.Drops, l, ref y, r);
            y += 6 * S;
        }
        if (s.Groups.Count < 10 && Pill("gradd", "+ Group", new Vector2(x, y), out _)) { s.Groups.Add(new QuestGroup()); groupSel = s.Groups.Count - 1; }
        return y + (s.Groups.Count < 10 ? 42 : 6) * S;
    }

    private static string GroupSays(QuestGroup g)
    {
        var who = g.Local ? $"{g.Many} {(g.Called != "" ? g.Called : "local enemies")}" : g.Foes.Count == 0 ? "Nobody yet" : string.Join(", ", g.Foes.GroupBy(f => f.Name).Select(k => k.Count() > 1 ? $"{k.Count()} {k.Key}" : k.Key));
        return who + (g.T > 0 ? ", in a circle" : "") + (g.Again ? ", again and again" : "");
    }

    // ---------- what they leave ----------

    private void DropFields(string id, QuestDrops d, float x, ref float y, float r)
    {
        Label(new Vector2(x, y), "What they leave"); y += 20 * S;
        string[] keys = ["", "none", "mine"];
        d.Mode = keys[Seg(id + "m", ["The usual", "Nothing", "I pick"], Math.Max(0, Array.IndexOf(keys, d.Mode)), new Vector2(x, y), r - x)]; y += 40 * S;
        if (d.Mode != "mine") return;
        using (Use(Small)) Text(new Vector2(x, y), "Each of these, with its own chance", LightAqua); y += 22 * S;
        DropRows(id + "i", d.Items, "%", x, ref y, r);
        using (Use(Small)) Text(new Vector2(x, y), "Roulette: it lands on one of these", LightAqua); y += 22 * S;
        DropRows(id + "w", d.Wheel, "share", x, ref y, r);
        if (d.Wheel.Count > 0)
        {
            using (Use(Small)) Text(new Vector2(x, y + 6 * S), "Spins", Soft);
            d.Spins = Seg(id + "s", ["1", "2", "3"], d.Spins - 1, new Vector2(x + 60 * S, y), 150 * S) + 1; y += 40 * S;
        }
        if (d.Items.Concat(d.Wheel).Any(i => i.Made)) using (Use(Small)) { Text(new Vector2(x, y), Fit("Your Workshop items come once per person from each battle.", r - x), Soft); y += 26 * S; }
    }

    private void DropRows(string id, List<QuestDrop> l, string unit, float x, ref float y, float r)
    {
        var all = unit == "%" ? 0 : l.Sum(i => i.Chance);
        for (var i = 0; i < l.Count; i++)
        {
            var g = l[i];
            using (Use(Small)) Text(new Vector2(x + 4 * S, y + 7 * S), Fit(g.Made ? g.ItemName : BattleItems.NameOf(g.Item), r - x - 262 * S), g.Made ? Gold : White);
            g.N = Number($"{id}n{i}", g.N, 1, 99, new Vector2(r - 252 * S, y), 80);
            g.Chance = Number($"{id}c{i}", g.Chance, 1, 100, new Vector2(r - 166 * S, y), 88);
            using (Use(Small)) Text(new Vector2(r - 72 * S, y + 7 * S), all > 0 ? $"{g.Chance * 100 / all}%" : "%", Soft);
            if (Pill($"{id}x{i}", "x", new Vector2(r - 28 * S, y), out _, h: 28 * S)) { l.RemoveAt(i); break; }
            y += 34 * S;
        }
        if (l.Count < 10 && Pill($"{id}add", "+ Item", new Vector2(x, y), out _)) { dropFind = ""; ImGui.OpenPopup($"{id}pick"); }
        if (ImGui.BeginPopup($"{id}pick"))
        {
            ImGui.SetNextItemWidth(300 * S);
            ImGui.InputTextWithHint("##df", "Type to find", ref dropFind, 40);
            if (Blitz.BeginChild("##dl", new Vector2(300 * S, 320 * S)))
            {
                bool Has(string n) => n.Contains(dropFind.Trim(), StringComparison.CurrentCultureIgnoreCase);
                foreach (var (key, name) in BattleItems.Names.Select(n => (n, BattleItems.NameOf(n))).Concat(Workshop.Mine.Where(m => !m.IsQuest && m.Id != "").Select(m => (m.Id, m.Name))).Where(k => Has(k.Item2)))
                {
                    var made = key.StartsWith("IT-");
                    if (made) ImGui.PushStyleColor(ImGuiCol.Text, Gold);
                    if (ImGui.Selectable($"{name}##{key}")) { l.Add(new QuestDrop { Item = key, ItemName = name, Chance = unit == "%" ? 50 : 10 }); ImGui.CloseCurrentPopup(); }
                    if (made) ImGui.PopStyleColor();
                }
            }
            Blitz.EndChild();
            ImGui.EndPopup();
        }
        y += l.Count < 10 ? 40 * S : 6 * S;
    }

    // ---------- things to look at ----------

    /// <summary>One of a step's things in its list. Click its name to type another, and anywhere else on it to open the rest.</summary>
    private static (bool Toggle, bool Gone) ThingRow(string id, QuestFoe t, string unnamed, Marks.Mark mark, bool open, float x, float y, float r)
    {
        var (a, b) = (new Vector2(x, y), new Vector2(r, y + 34 * S));
        var gone = Pill(id + "x", "x", new Vector2(r - 28 * S, y + 3 * S), out _, h: 27 * S);
        // the arrow at the end, and what's wrong with it before that
        var right = r - 36 * S;
        var (toggle, over) = Hit($"##{id}e", new Vector2(right - 30 * S, y), new Vector2(30 * S, 34 * S));
        var (icon, overIcon) = Hit($"##{id}i", a, new Vector2(32 * S, 34 * S));
        if (open) PickedRow(a, b); else if (over || overIcon) GlowBar(a, b); else RowLine(a.X, b.X, b.Y);
        Marks.Draw(mark, new Vector2(x + 16 * S, y + 17 * S), 10 * S, corner: false);
        var (c, k, col) = (new Vector2(right - 15 * S, y + 17 * S), 5 * S, U(over ? Gold : Soft));
        if (open) { DL.AddLine(c + new Vector2(-k, k / 2), c + new Vector2(0, -k / 2), col, 2 * S); DL.AddLine(c + new Vector2(0, -k / 2), c + new Vector2(k, k / 2), col, 2 * S); }
        else { DL.AddLine(c + new Vector2(-k, -k / 2), c + new Vector2(0, k / 2), col, 2 * S); DL.AddLine(c + new Vector2(0, k / 2), c + new Vector2(k, -k / 2), col, 2 * S); }
        right -= 34 * S;
        if (t.T == 0) using (Use(Small)) { right -= Measure("Not on the map").X + 8 * S; Text(new Vector2(right, y + 8 * S), "Not on the map", Orange); }
        // just its name until you point at it
        ImGui.PushStyleColor(ImGuiCol.FrameBg, Vector4.Zero);
        t.Name = Field(id + "n", t.Name, 60, new Vector2(x + 34 * S, y + 3 * S), Math.Max(80 * S, right - x - 42 * S), unnamed, false);
        if (ImGui.IsItemActive() || ImGui.IsItemHovered()) TextBox.Edge(ImGui.IsItemActive());
        if (ImGui.IsItemHovered()) ImGui.SetMouseCursor(ImGuiMouseCursor.TextInput);
        ImGui.PopStyleColor();
        return (toggle || icon, gone);
    }

    /// <summary>Where players get their HP and MP back and can save. Its own page, so nobody has to wonder where they are.</summary>
    private float SavePoints(QuestStep s, float x, float y, float r)
    {
        using (Use(Small))
        {
            Text(new Vector2(x, y), "Touching one:", LightAqua); y += 20 * S;
            foreach (var line in new[] { "Gives back all of their HP and MP", "Lets them save, so they can come back to this moment from their Journal" })
            {
                Marks.Draw(Marks.Mark.SphereAqua, new Vector2(x + 9 * S, y + 8 * S), 7 * S, corner: false);
                TextWrapped(new Vector2(x + 24 * S, y), line, White, r); y += (Measure(line).X > r - x - 24 * S ? 38 : 21) * S;
            }
            TextWrapped(new Vector2(x, y + 4 * S), "They're there for the whole quest, on every step.", Soft, r); y += (Measure("They're there for the whole quest, on every step.").X > r - x ? 48 : 32) * S;
        }
        var all = Saves.All(quest?.Item).ToList();
        for (var i = 0; i < all.Count; i++)
        {
            var t = all[i];
            var (toggle, gone) = ThingRow($"sv{i}", t, "Name this save point", Marks.Mark.SphereAqua, saveSel == t, x, y, r);
            if (gone) { if (view.Hand == t) view.Hold(null); foreach (var q in quest!.Item.Data.Steps) q.Things.Remove(t); (saveSel, thingSel) = (null, -1); break; }
            if (toggle) saveSel = saveSel == t ? null : t;
            y += 38 * S;
            if (saveSel != t) continue;
            y += 4 * S;
            var l = x + 16 * S;
            Label(new Vector2(l, y), "What it looks like"); y += 20 * S;
            var shard = t.Look != Saves.Ours && t.Look.StartsWith("p:");
            var kind = Seg($"svl{i}", ["Save sphere", "Commsphere", "Aethernet", "Mini aetheryte"], t.Look == Saves.Mini ? 3 : shard ? 2 : t.Look == Saves.Ours ? 1 : 0, new Vector2(l, y), r - l); y += 42 * S;
            if (kind == 0) t.Look = "orb"; else if (kind == 1) t.Look = Saves.Ours; else if (kind == 3) t.Look = Saves.Mini;
            else
            {
                var which = Seg($"svc{i}", [.. Saves.Shards.Select(x => x.Name)], Math.Max(0, Array.FindIndex(Saves.Shards, x => x.Look == t.Look)), new Vector2(l, y), r - l); y += 42 * S;
                t.Look = Saves.Shards[which].Look;
            }
            Label(new Vector2(l, y), "Size"); y += 20 * S;
            ImGui.SetCursorScreenPos(new Vector2(l, y)); ImGui.SetNextItemWidth(r - l);
            var z = t.Size; if (ImGui.SliderFloat($"##svs{i}", ref z, 0.1f, 6f, "%.2fx", ImGuiSliderFlags.Logarithmic)) t.Size = MathF.Round(z, 2); y += 40 * S;
            y = Whereabouts($"svw{i}", t, l, y, r);
        }
        if (s.Things.Count < 12 && Pill("svadd", "+ Save point", new Vector2(x, y), out _)) { var t = new QuestThing { Act = "save", Look = "orb", Extra = true, Seconds = 0 }; s.Things.Add(t); saveSel = t; view.Hold(t); }
        y += 44 * S;
        return y;
    }

    private float Objects(QuestStep s, float x, float y, float r)
    {
        var search = s.Goal?.Kind == "search";
        if (s.Things.All(Saves.Is)) using (Use(Small)) { TextWrapped(new Vector2(x, y), search ? "What they're looking for. With nothing here, there's a glint where you put the place." : "Things to click on and look at during this step.", Soft, r); y += 46 * S; }
        for (var i = 0; i < s.Things.Count; i++)
        {
            var t = s.Things[i];
            if (Saves.Is(t)) continue;
            var (toggle, gone) = ThingRow($"th{i}", t, t.Look == "glint" ? "Name this glint" : "Name this object", Marks.Mark.Key, thingSel == i, x, y, r);
            if (gone) { if (view.Hand == t) view.Hold(null); s.Things.RemoveAt(i); thingSel = -1; break; }
            if (toggle) thingSel = thingSel == i ? -1 : i;
            y += 38 * S;
            if (thingSel != i) continue;
            y += 4 * S;
            var l = x + 16 * S;
            Label(new Vector2(l, y), "What they see"); y += 20 * S;
            var kind = Seg($"thl{i}", ["A glint", "An object", "What's there already"], t.Look switch { "glint" => 0, "none" => 2, _ => 1 }, new Vector2(l, y), r - l); y += 38 * S;
            if (kind == 0) t.Look = "glint"; else if (kind == 2) t.Look = "none"; else if (t.Look is "glint" or "none") t.Look = "f0";
            if (kind == 1)
            {
                var now = t.Look == "f0" ? "Pick one" : Things.Catalogue()?.FirstOrDefault(e => e.Look == t.Look)?.Name ?? "Reading the names";
                if (Pill($"tho{i}", now, new Vector2(l, y), out _, t.Look == "f0")) { thingFind = ""; ImGui.OpenPopup($"thpick{i}"); }
                if (ImGui.BeginPopup($"thpick{i}"))
                {
                    if (ThingList() is { } e) { t.Look = e.Look; if (t.Name.Trim() == "") t.Name = e.Name; ImGui.CloseCurrentPopup(); }
                    ImGui.EndPopup();
                }
                y += 40 * S;
                Label(new Vector2(l, y), "Size"); y += 20 * S;
                ImGui.SetCursorScreenPos(new Vector2(l, y)); ImGui.SetNextItemWidth(r - l);
                var z = t.Size; if (ImGui.SliderFloat($"##ths{i}", ref z, 0.1f, 6f, "%.2fx", ImGuiSliderFlags.Logarithmic)) t.Size = MathF.Round(z, 2); y += 40 * S;
            }
            y = Whereabouts($"thw{i}", t, l, y, r);
            var half = (r - l - 12 * S) / 2;
            Label(new Vector2(l, y), "Clicking it says"); Label(new Vector2(l + half + 12 * S, y), "What they do"); y += 20 * S;
            t.Verb = Field($"thv{i}", t.Verb, 24, new Vector2(l, y), half, "Examine");
            var act = Math.Max(0, Array.FindIndex(Things.Acts, k => k.Act == t.Act));
            ImGui.SetCursorScreenPos(new Vector2(l + half + 12 * S, y));
            if (Options.Dropdown($"##tha{i}", "What they do", ref act, Things.Acts.Select(k => k.Name).ToArray(), half)) t.Act = Things.Acts[act].Act; y += 40 * S;
            using (Use(Small)) Text(new Vector2(l, y + 6 * S), "It takes", Soft);
            t.Seconds = Number($"tht{i}", t.Seconds, 0, 60, new Vector2(l + 66 * S, y));
            using (Use(Small)) Text(new Vector2(l + 184 * S, y + 6 * S), "seconds", Soft); y += 40 * S;
            Label(new Vector2(l, y), "What they find, a line at a time"); y += 20 * S;
            t.Text = Words($"thx{i}t", t.Text, 600, l, ref y, r, 3);
            if (search) { t.Extra = Seg($"the{i}", ["It counts", "Only to look at"], t.Extra ? 1 : 0, new Vector2(l, y), r - l) == 1; y += 42 * S; }
        }
        if (s.Things.Count < 12 && Pill("thadd", "+ Object", new Vector2(x, y), out _)) { var t = new QuestThing(); s.Things.Add(t); thingSel = s.Things.Count - 1; view.Hold(t); }
        y += 42 * S;
        var counts = s.Things.Count(t => !t.Extra && !Saves.Is(t));
        if (search && counts > 1)
        {
            using (Use(Small)) Text(new Vector2(x, y + 6 * S), "They need to find", Soft);
            var n = Number("thneed", s.Find == 0 ? counts : Math.Min(s.Find, counts), 1, counts, new Vector2(x + 130 * S, y));
            s.Find = n == counts ? 0 : n;
            using (Use(Small)) Text(new Vector2(x + 248 * S, y + 6 * S), $"of {counts}", Soft); y += 40 * S;
        }
        return y;
    }

    private Things.Entry? ThingList()
    {
        Things.Entry? got = null;
        var size = new Vector2(380, 420) * S;
        var p = ImGui.GetCursorScreenPos();
        ImGui.SetNextItemWidth(size.X);
        ImGui.InputTextWithHint("##thf", "Type a name: crate, crystal, tent", ref thingFind, 40);
        string[] groups = ["From quests", "Furnishings", "Outdoor furnishings"];
        thingFrom = Seg("thfrom", ["From quests", "Furnishings", "Outdoors"], thingFrom, new Vector2(p.X, p.Y + 34 * S), size.X, 27 * S);
        var all = Things.Catalogue();
        var key = $"{thingFrom}{thingFind.Trim()}|{all?.Count}";
        if (thingRows.Key != key) thingRows = (key, all?.Where(e => e.Group == groups[thingFrom] && e.Name.Contains(thingFind.Trim(), StringComparison.CurrentCultureIgnoreCase)).ToList() ?? []);
        var top = p.Y + 68 * S;
        ImGui.SetCursorScreenPos(new Vector2(p.X, top));
        if (Blitz.BeginChild("##thlist", new Vector2(size.X, p.Y + size.Y - top)))
        {
            var from = ImGui.GetCursorScreenPos();
            var r = p.X + size.X - 14 * S;
            if (thingRows.Rows.Count == 0) using (Use(Small)) Text(from + new Vector2(6, 6) * S, all == null ? "Reading the names" : "Nothing by that name.", Soft);
            for (var i = Math.Max(0, (int)((top - from.Y) / (30 * S)) - 1); i < thingRows.Rows.Count; i++)
            {
                var (a, b) = (new Vector2(p.X, from.Y + i * 30 * S), new Vector2(r, from.Y + i * 30 * S + 29 * S));
                if (a.Y > p.Y + size.Y) break;
                var (clicked, hov) = Hit($"##t{i}", a, b - a);
                if (hov) GlowBar(a, b); else RowLine(a.X, b.X, b.Y);
                using (Use(Small)) Text(a + new Vector2(8, 7) * S, Fit(thingRows.Rows[i].Name, r - a.X - 12 * S), White);
                if (clicked) got = thingRows.Rows[i];
            }
            ImGui.SetCursorScreenPos(new Vector2(p.X, from.Y + thingRows.Rows.Count * 30 * S));
            ImGui.Dummy(Vector2.One);
        }
        Blitz.EndChild();
        return got;
    }
}
