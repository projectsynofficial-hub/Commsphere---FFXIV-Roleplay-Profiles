using System.Numerics;
using Dalamud.Bindings.ImGui;
using static Commsphere.UI.Blitz;

namespace Commsphere.UI;

/// <summary>
/// Moderation, Tools: give battle items or your own Workshop items, set HP, MP, overdrive and ailments, and change battle stats, for
/// yourself or anyone on Commsphere. The battle test menu opens from here too.
/// </summary>
public sealed partial class MainWindow
{
    private string toolWho = "";                      // name@world; empty is nobody
    private readonly List<(string Name, string World)> toolAdded = [];
    private GrantAbout? toolAbout;
    private int[] toolPlus = new int[10];
    private int toolItem, toolCount = 1, toolOwn, toolOwnCount = 1, toolHp = 100, toolMp = 100, toolOd, toolTurns = 3;
    private readonly bool[] toolAil = new bool[4];

    private static readonly string[] PlusNames = ["Max HP", "Max MP", .. Labels.StatPresets];

    private static (string Name, string World) Split(string key) => key.IndexOf('@') is > 0 and var at ? (key[..at], key[(at + 1)..]) : ("", "");
    private static bool ToolMe(string key) => Session.LocalCharacter() is { } l && key == $"{l.Name}@{l.World}";

    private void PickTool(string key)
    {
        toolWho = key;
        toolAbout = null;
        toolPlus = new int[10];
        Array.Clear(toolAil);
        if (ToolMe(key)) for (var i = 0; i < 4; i++) toolAil[i] = Vitals.Mine.Ails.ContainsKey(Vitals.Lasting[i].ToString());
        var v = ToolVital(key);
        (toolHp, toolMp, toolOd) = (v[0] / 10, v[1] / 10, v[2] / 10);
        AskTool();
    }

    private void AskTool()
    {
        var key = toolWho;
        var (name, world) = Split(key);
        if (name != "") Ses.Act(api => api.AdminPerson(name, world), r => { if (key == toolWho) ToolKnown(r); });
    }

    private void ToolKnown(GrantAbout r)
    {
        toolAbout = r;
        toolPlus = r.Plus.Length == 10 ? [.. r.Plus] : new int[10];
    }

    /// <summary>HP, MP and overdrive as they were last heard of, in thousandths.</summary>
    private static int[] ToolVital(string key)
    {
        if (ToolMe(key)) { var v = Vitals.Mine; return [v.Hp, v.Mp, v.Od]; }
        var (name, world) = Split(key);
        return Plugin.Cache.GetGentle(name, world)?.Card?.Characteristics is { Vital.Length: 3 } c ? [.. c.Vital] : [1000, 1000, 0];
    }

    private void ToolsPage(float lx, float lw, float top, Vector2 pMin, Vector2 pMax, Vector2 max)
    {
        // everyone it could be: you, your party, whoever's around you, and anyone you've typed in
        var party = PartyMembers();
        var list = new List<(string Name, string World, string Where, Vector4 Col)>();
        void Add(string name, string world, string where, Vector4 col) { if (name != "" && !list.Any(x => x.Name == name && x.World == world)) list.Add((name, world, where, col)); }
        if (Session.LocalCharacter() is { } me) Add(me.Name, me.World, "You", Gold);
        foreach (var (n, w) in toolAdded) Add(n, w, "Added", Aqua);
        foreach (var m in party) if (Plugin.Cache.GetGentle(m.Name, m.World)?.Found == true) Add(m.Name, m.World, m.Off ? "Offline" : "Party", m.Off ? Soft : Green);
        foreach (var m in NearbyMembers(30, party)) Add(m.Name, m.World, "Nearby", Soft);

        var listTop = top + 40 * S;
        ColumnHeader(lx, lw, listTop - 10 * S, "Player", "World", "");
        ImGui.SetCursorScreenPos(new Vector2(lx - 40 * S, listTop + 2 * S));
        Options.PushFieldStyle();
        if (ImGui.BeginChild("##modtools", new Vector2(lw + 40 * S, FillList(listTop + 2 * S, pMax, 210 * S, 4))))
        {
            ImGui.SetWindowFontScale(Blitz.Fs);
            var y = ImGui.GetCursorScreenPos().Y;
            foreach (var p in list)
            {
                var key = $"{p.Name}@{p.World}";
                if (ListRow($"##tp{key}", lx, lw, y, toolWho == key, Short(p.Name, 24), White, Disguise.Home(p.World), Aqua, p.Where, p.Col)) PickTool(key);
                y += 40 * S;
            }
            ImGui.SetCursorScreenPos(new Vector2(lx, y));
            ImGui.Dummy(new Vector2(1, 1));
        }
        ImGui.EndChild();

        // someone who isn't here, and the battle test menu
        var by = pMax.Y - 190 * S;
        using (Use(Small)) { Text(new Vector2(lx + 14 * S, by), "Someone else", Teal); Text(new Vector2(lx + 14 * S + lw * 0.52f, by), "Home world", Teal); }
        ImGui.SetCursorScreenPos(new Vector2(lx + 14 * S, by + 20 * S)); ImGui.SetNextItemWidth(lw * 0.48f); ImGui.InputText("##toolname", ref modName, 40);
        ImGui.SetCursorScreenPos(new Vector2(lx + 14 * S + lw * 0.52f, by + 20 * S)); ImGui.SetNextItemWidth(lw * 0.26f); ImGui.InputText("##toolworld", ref modWorld, 24);
        if (Options.Plate("Find", new Vector2(lx + 14 * S + lw * 0.81f, by + 17 * S), 60 * S) && modName.Trim() is { Length: > 0 } fn && modWorld.Trim() is { Length: > 0 } fw)
            Ses.Act(api => api.AdminPerson(fn, fw), r =>
            {
                if (!toolAdded.Contains((r.Name, r.World))) toolAdded.Insert(0, (r.Name, r.World));
                PickTool($"{r.Name}@{r.World}");
                ToolKnown(r);
            });
        using (Use(Small)) Text(new Vector2(lx + 14 * S, by + 70 * S), "Battle test menu", Teal);
        if (Options.Plate("Open it", new Vector2(lx + 14 * S, by + 92 * S), 120 * S)) Plugin.OpenFight();
        ImGui.SetCursorScreenPos(new Vector2(lx + 150 * S, by + 97 * S));
        var bar = Cfg.ModBattle;
        if (ImGui.Checkbox("Battle button on the toolbar", ref bar)) { Cfg.ModBattle = bar; Cfg.Save(); }

        Panel(pMin, pMax);
        if (toolWho == "")
        {
            Options.PopFieldStyle();
            PanelText(pMin, "", "Pick yourself or another player to give them items, set their HP, MP, Overdrive and ailments, or change their battle stats.\n\n" +
                                "Other players get it the next time their Commsphere checks in: within two minutes, or when they next log in. If they're in a battle, it waits until that's over.");
            return;
        }
        ImGui.SetCursorScreenPos(pMin + new Vector2(8, 10) * S);
        if (ImGui.BeginChild("##toolpanel", pMax - pMin - new Vector2(16, 20) * S))
        {
            ImGui.SetWindowFontScale(Blitz.Fs);
            ToolPanel(ImGui.GetCursorScreenPos() + new Vector2(22 * S, 6 * S), pMax.X - pMin.X - 72 * S);
        }
        ImGui.EndChild();
        Options.PopFieldStyle();
    }

    private void ToolPanel(Vector2 at, float w)
    {
        var (name, world) = Split(toolWho);
        var mine = ToolMe(toolWho);
        var (x, y) = (at.X, at.Y);
        var card = mine ? Ses.CardById(Ses.Current?.ActiveCard) : Plugin.Cache.GetGentle(name, world)?.Card;
        var job = mine ? BattleStats.Job : card?.Characteristics.Class ?? 0;

        void Head(string t, string hint = "")
        {
            y += 16 * S;
            VioletLine(x - 4 * S, x + w, y);
            using (Use(Menu)) Text(new Vector2(x, y + 8 * S), t, Gold);
            if (hint != "") using (Use(Small)) Text(new Vector2(x + w - Measure(hint).X, y + 15 * S), hint, Soft);
            y += 44 * S;
        }
        void At(float dx, float dy = 0) => ImGui.SetCursorScreenPos(new Vector2(x + dx * S, y + dy * S));

        // ---------- who, and how they are ----------
        using (Use(Blitz.Title)) Text(new Vector2(x, y), name, White);
        y += 40 * S;
        var now = ToolVital(toolWho);
        var full = job != 0 ? BattleStats.Pools(new Characteristics { Kit = Kit.Battle, Class = job, Plus = toolAbout?.Plus ?? [] }) : default;
        using (Use(Small))
        {
            var hp = full.Hp > 0 ? $"HP {Vitals.Of(now[0], full.Hp)} / {full.Hp}     MP {Vitals.Of(now[1], full.Mp)} / {full.Mp}     Overdrive {now[2] / 10}%" : $"HP {now[0] / 10}%     MP {now[1] / 10}%     Overdrive {now[2] / 10}%";
            Text(new Vector2(x, y), hp, Aqua);
            var wait = toolAbout?.Waiting ?? 0;
            if (wait > 0) Text(new Vector2(x + w - Measure($"{wait} waiting for them").X, y), $"{wait} waiting for them", Orange);
        }
        y += 14 * S;

        // ---------- items ----------
        Head("Items");
        var items = BattleItems.Names;
        At(0);
        Options.Dropdown("##titem", "Battle items", ref toolItem, items.Select(BattleItems.NameOf).ToArray(), 220 * S);
        At(232); ImGui.SetNextItemWidth(110 * S); ImGui.InputInt("##tcount", ref toolCount); toolCount = Math.Clamp(toolCount, 1, 99);
        if (Options.Plate("Give", new Vector2(x + 356 * S, y - 3 * S), 80 * S)) Item(toolCount);
        if (Options.Plate("Take away", new Vector2(x + 446 * S, y - 3 * S), 110 * S)) Item(-toolCount);
        y += 40 * S;
        if (!Workshop.MineLoaded) { if (!Ses.Busy) Workshop.LoadCreations(); }
        else if (Workshop.Mine.Count > 0)
        {
            toolOwn = Math.Clamp(toolOwn, 0, Workshop.Mine.Count - 1);
            At(0);
            Options.Dropdown("##town", "Your Workshop items", ref toolOwn, Workshop.Mine.Select(i => i.Name).ToArray(), 220 * S);
            At(232); ImGui.SetNextItemWidth(110 * S); ImGui.InputInt("##towncount", ref toolOwnCount); toolOwnCount = Math.Clamp(toolOwnCount, 1, 99);
            var own = Workshop.Mine[toolOwn];
            var n = toolOwnCount;
            if (Options.Plate("Give ", new Vector2(x + 356 * S, y - 3 * S), 80 * S)) Send(new { name, world, kind = "bag", item = own.Id, count = n }, $"Gave {name} {n} {own.Name}.");
            y += 40 * S;
        }

        void Item(int n)
        {
            var item = items[Math.Clamp(toolItem, 0, items.Length - 1)];
            var g = new Grant { Item = item, Count = n };
            Give(g, new { name, world, kind = "item", item, count = n }, n > 0 ? $"Gave {name} {n} {BattleItems.NameOf(item)}." : $"Took {-n} {BattleItems.NameOf(item)} from {name}.");
        }

        // ---------- HP, MP and the rest ----------
        Head("Condition");
        void Slide(string label, ref int v, int lo)
        {
            using (Use(Small)) Text(new Vector2(x, y + 5 * S), label, Teal);
            At(100); ImGui.SetNextItemWidth(240 * S); ImGui.SliderInt($"##t{label}", ref v, lo, 100, "%d%%");
            v = Math.Clamp(v, lo, 100);
            y += 32 * S;
        }
        var y0 = y;
        Slide("HP", ref toolHp, 1); Slide("MP", ref toolMp, 0); Slide("Overdrive", ref toolOd, 0);
        for (var i = 0; i < 4; i++)
        {
            ImGui.SetCursorScreenPos(new Vector2(x + (366 + i % 2 * 100) * S, y0 + i / 2 * 32 * S));
            ImGui.Checkbox($"{Vitals.Lasting[i]}##tail", ref toolAil[i]);
        }
        ImGui.SetCursorScreenPos(new Vector2(x + 366 * S, y0 + 64 * S)); ImGui.SetNextItemWidth(190 * S); ImGui.SliderInt("##tturns", ref toolTurns, 1, 9, "for %d turns"); toolTurns = Math.Clamp(toolTurns, 1, 9);
        y += 8 * S;
        if (Options.Plate("Set", new Vector2(x, y), 90 * S))
        {
            var ails = Vitals.Lasting.Where((_, i) => toolAil[i]).ToDictionary(a => a.ToString(), _ => toolTurns);
            State(new Grant { Hp = toolHp * 10, Mp = toolMp * 10, Od = toolOd * 10, Clear = true, Ails = ails });
        }
        if (Options.Plate("Restore everything", new Vector2(x + 100 * S, y), 190 * S))
        {
            (toolHp, toolMp) = (100, 100);
            Array.Clear(toolAil);
            State(new Grant { Hp = 1000, Mp = 1000, Clear = true });
        }
        y += 40 * S;

        void State(Grant g) => Give(g, new { name, world, kind = "state", hp = g.Hp, mp = g.Mp, od = g.Od, clear = g.Clear, ails = g.Ails ?? [] }, $"{name}: HP {g.Hp / 10}%, MP {g.Mp / 10}%{(g.Od is { } od ? $", Overdrive {od / 10}%" : "")}{(g.Ails is { Count: > 0 } a ? ", " + string.Join(", ", a.Keys) : "")}.");

        // ---------- stats ----------
        Head("Battle stats", "On top of what their class gives");
        var bare = job != 0 ? new Fighter { Job = job } : null;
        var with = job != 0 ? new Fighter { Job = job, Plus = toolPlus } : null;
        int Of(Fighter f, int i) => i == 0 ? f.MaxHp : i == 1 ? f.MaxMp : f.Stats.InOrder[i - 2];
        for (var i = 0; i < 10; i++)
        {
            var cx = x + i % 2 * 285 * S;
            var cy = y + i / 2 * 30 * S;
            var (step, most) = i == 0 ? (50, 9999) : i == 1 ? (5, 999) : (1, 10);
            using (Use(Small)) Text(new Vector2(cx, cy + 3 * S), PlusNames[i], White);
            ImGui.SetCursorScreenPos(new Vector2(cx + 118 * S, cy + 2 * S));
            if (Options.SmallBtn($" - ##tm{i}")) toolPlus[i] = Math.Max(-most, toolPlus[i] - step);
            var val = with != null ? Of(with, i).ToString() : (toolPlus[i] > 0 ? "+" : "") + toolPlus[i];
            var changed = with != null && bare != null ? Of(with, i) - Of(bare, i) : toolPlus[i];
            using (Use(Small)) TextCentered(new Vector2(cx + 182 * S, cy + 3 * S), val, changed > 0 ? Green : changed < 0 ? Red : Gold);
            ImGui.SetCursorScreenPos(new Vector2(cx + 214 * S, cy + 2 * S));
            if (Options.SmallBtn($" + ##tp{i}")) toolPlus[i] = Math.Min(most, toolPlus[i] + step);
        }
        y += 5 * 30 * S + 10 * S;
        var was = toolAbout?.Plus.Length == 10 ? toolAbout.Plus : new int[10];
        if (Options.Plate("Save stats", new Vector2(x, y), 130 * S) && !was.SequenceEqual(toolPlus)) Stats([.. toolPlus]);
        if (Options.Plate("Back to their class's own", new Vector2(x + 140 * S, y), 250 * S) && was.Any(p => p != 0)) Stats(new int[10]);
        if (!was.SequenceEqual(toolPlus)) using (Use(Small)) Text(new Vector2(x + 404 * S, y + 9 * S), "Not saved yet", Orange);
        y += 44 * S;
        void Stats(int[] plus) => Send(new { name, world, kind = "stats", plus }, plus.All(p => p == 0) ? $"{name}'s battle stats are their class's own." : $"{name}'s battle stats saved.");

        ImGui.SetCursorScreenPos(new Vector2(x, y));
        ImGui.Dummy(new Vector2(1, 1));

        // your own goes straight in; anyone else's is left with the server for them
        void Give(Grant g, object what, string done)
        {
            if (!mine) { Send(what, done); return; }
            if (CombatStage.Busy) { Ses.Note("Not during a battle. It would be undone when that ends.", true); return; }
            var did = Grants.Apply(Vitals.Mine, g);
            Plugin.Config.Save();
            Ses.Note(did == "" ? "Nothing to change." : $"Done: {did}.");
        }
        void Send(object what, string done)
        {
            var key = toolWho;
            Ses.Act(api => api.AdminGrant(what), r => { if (key == toolWho) ToolKnown(r); if (mine) Beat.Now(); }, done + (mine ? "" : " They'll have it within two minutes, or when they're next on."));
        }
    }
}
