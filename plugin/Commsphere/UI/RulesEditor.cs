using System.Numerics;
using Dalamud.Bindings.ImGui;
using static Commsphere.UI.Blitz;

namespace Commsphere.UI;

/// <summary>
/// The Workshop's "What it does": rules written as sentences. When this happens, if these are true, then do these.
/// The same parts are used for a quest's reward and for what an answer in a talk needs and does.
/// </summary>
public sealed partial class MainWindow
{
    private readonly HashSet<string> moreOpen = new();       // answers whose extra options are showing
    private string pickFilter = "";

    private static readonly (string Kind, string Label)[] IfKinds =
    [
        ("item", "they have"), ("noitem", "they don't have"), ("knows", "they remember"), ("unknown", "they don't remember"),
        ("condition", "they have the condition"), ("nocondition", "they don't have the condition"),
        ("place", "they're in this zone"), ("time", "the hour is between"), ("chance", "luck is with them"),
        ("roll", "the dice are at least"), ("rollunder", "the dice are under"),
    ];

    private static readonly (string Kind, string Label)[] ThenKinds =
    [
        ("say", "tell them"), ("give", "give them"), ("take", "take from them"), ("doc", "open a document"), ("quest", "start a quest"),
        ("remember", "remember that"), ("forget", "forget that"), ("aura", "put on a condition"), ("cure", "take off a condition"), ("step", "go to step"),
    ];

    private static (string Kind, string Label)[] IfsFor(WsItem e, bool answer) =>
        IfKinds.Where(k => (k.Kind is "roll" or "rollunder" ? e.Kind == "item" && e.Data.Dice.Trim() != "" : true) && !(answer && k.Kind == "chance")).ToArray();

    private static (string Kind, string Label)[] ThensFor(WsItem e) => ThenKinds.Where(k => k.Kind != "step" || e.IsQuest).ToArray();

    private void RuleFields(Options o, WsItem e)
    {
        var d = e.Data;
        o.Heading("What it does");
        if (d.Rules.Count == 0)
            o.Note(e.IsQuest ? "Make things happen as the quest goes on: when a step is reached, open a letter; when it's finished, start the next chapter."
                : e.IsDoc ? "Make things happen when it's opened, or when they click words you've marked with {do*name*words}."
                : "Make more happen when it's used: give them something, open a letter, start a quest. Add an \"if\" and it only happens when that's true.");
        for (var i = 0; i < d.Rules.Count; i++)
        {
            var r = d.Rules[i];
            ImGui.PushID(r.Id);
            o.Begin("When", "");
            if (e.IsQuest)
            {
                string[] keys = ["started", "step", "finished"];
                var w = Math.Max(0, Array.IndexOf(keys, r.When));
                Options.Dropdown("##when", "When", ref w, ["the quest starts", "a step is reached", "the quest is finished"], 210 * S);
                r.When = keys[w];
                if (r.When == "step")
                {
                    ImGui.SameLine();
                    var st = Math.Clamp(r.Step, 0, Math.Max(0, d.Steps.Count - 1));
                    Options.Dropdown("##wstep", "Step", ref st, StepNames(d), 230 * S);
                    r.Step = st;
                }
            }
            else if (e.IsDoc)
            {
                var w = r.When == "link" ? 1 : 0;
                Options.Dropdown("##when", "When", ref w, ["it's opened", "they click"], 150 * S);
                r.When = w == 1 ? "link" : "opened";
                if (w == 1)
                {
                    ImGui.SameLine();
                    var names = Cues.LinkNames(d.Pages).ToArray();
                    if (names.Length == 0) ImGui.TextColored(Soft, "Mark some words in the text first: {do*open*Open the box}");
                    else
                    {
                        var n = Math.Max(0, Array.FindIndex(names, x => string.Equals(x, r.Arg, StringComparison.OrdinalIgnoreCase)));
                        Options.Dropdown("##wlink", "Link", ref n, names, 200 * S);
                        r.Arg = names[n];
                    }
                }
            }
            else { r.When = "used"; ImGui.TextColored(White, "it's used"); }
            ImGui.SameLine();
            var up = i > 0 && Options.SmallBtn("Up");
            if (i > 0) ImGui.SameLine();
            var gone = Options.SmallBtn("Remove");
            o.Finish();

            Parts(o, e, "If", r.If, IfsFor(e, false), 5, "and", "+ If");
            Parts(o, e, "Then", r.Then, ThensFor(e), 8, "and", "+ Then");
            if (r.If.Count > 0 || r.Once)
            {
                var no = r.Otherwise; o.TextField("Otherwise, tell them", ref no, 400, "", e.Kind == "item" ? "It's locked." : ""); r.Otherwise = no;
            }
            if (e.Kind == "item") { var once = r.Once; o.Toggle("Only once", ref once, "Each character can only ever get this once, however many copies they have."); r.Once = once; }
            o.Y += 10 * S;
            ImGui.PopID();
            if (gone) { d.Rules.RemoveAt(i); break; }
            if (up) { (d.Rules[i - 1], d.Rules[i]) = (d.Rules[i], d.Rules[i - 1]); break; }
        }
        if (d.Rules.Count < 20)
        {
            ImGui.SetCursorScreenPos(new Vector2(o.ValueX, o.Y));
            if (Options.Btn("+ When")) d.Rules.Add(new Rule { When = e.IsQuest ? "finished" : e.IsDoc ? "opened" : "used", Then = [new RulePart { Kind = "say" }] });
            o.Y = ImGui.GetCursorScreenPos().Y + 10 * S;
        }
    }

    private static string[] StepNames(ItemData d) => d.Steps.Select((s, i) => $"{i + 1}. {(s.Title == "" ? "(untitled)" : s.Title)}").ToArray();

    /// <summary>A list of ifs or thens, one to a row.</summary>
    private void Parts(Options o, WsItem e, string label, List<RulePart> list, (string Kind, string Label)[] kinds, int max, string next, string add)
    {
        ImGui.PushID(label);
        var labels = kinds.Select(k => k.Label).ToArray();
        for (var i = 0; i < list.Count; i++)
        {
            var p = list[i];
            ImGui.PushID($"p{i}");
            o.Begin(i == 0 ? label : next, "");
            var k = Array.FindIndex(kinds, x => x.Kind == p.Kind);
            if (k < 0) { k = 0; p.Kind = kinds[0].Kind; }
            if (Options.Dropdown("##kind", label, ref k, labels, 190 * S)) { p.Kind = kinds[k].Kind; p.Item = p.ItemName = p.Text = ""; p.N = p.Kind == "aura" ? 30 : p.Kind == "chance" ? 50 : p.Kind is "roll" or "rollunder" ? 10 : p.Kind == "step" ? 0 : 1; }
            ImGui.SameLine();
            PartField(o, e, p);
            ImGui.SameLine();
            var gone = Options.SmallBtn("x");
            o.Finish();
            ImGui.PopID();
            if (gone) { list.RemoveAt(i); break; }
        }
        if (list.Count < max)
        {
            ImGui.SetCursorScreenPos(new Vector2(o.ValueX, o.Y));
            if (Options.SmallBtn(add)) list.Add(new RulePart { Kind = kinds[0].Kind });
            o.Y = ImGui.GetCursorScreenPos().Y + 6 * S;
        }
        ImGui.PopID();
    }

    private void PartField(Options o, WsItem e, RulePart p)
    {
        switch (p.Kind)
        {
            case "item" or "noitem" or "give" or "take":
                Count(p);
                ImGui.SameLine();
                PickThing(p, m => !m.IsQuest, e, "Make an item first");
                break;
            case "doc": PickThing(p, m => m.IsDoc, e, "Make a document first"); break;
            case "quest": PickThing(p, m => m.IsQuest, e, "Make another quest first"); break;
            case "knows" or "unknown" or "remember" or "forget": Words(p, 60, "lied to the guard", 230 * S); break;
            case "condition" or "nocondition" or "cure": Words(p, 32, "Injured", 180 * S); break;
            case "aura":
                Words(p, 32, "Drunk", 150 * S);
                ImGui.SameLine();
                Number(p, 0, 10080);
                ImGui.SameLine();
                ImGui.TextColored(Soft, p.N == 0 ? "until taken off" : "minutes");
                break;
            case "say":
                Words(p, 400, "The lid creaks open.", Math.Max(180 * S, o.ValueW - 230 * S));
                break;
            case "chance": Number(p, 0, 100); ImGui.SameLine(); ImGui.TextColored(Soft, "% of the time"); break;
            case "roll" or "rollunder": Number(p, 0, 9999); break;
            case "time":
                Number(p, 0, 23);
                ImGui.SameLine();
                ImGui.TextColored(Soft, "and");
                ImGui.SameLine();
                ImGui.SetNextItemWidth(60 * S);
                var m2 = p.M;
                if (ImGui.InputInt("##m", ref m2, 0, 0)) p.M = Math.Clamp(m2, 0, 23);
                ImGui.SameLine();
                ImGui.TextColored(Soft, $"Eorzea time (now {Cues.Hour()})");
                break;
            case "place":
                ImGui.TextColored(p.Text != "" ? White : Soft, p.Text != "" ? p.Text : "Not set yet");
                ImGui.SameLine();
                if (Options.SmallBtn("Use this zone") && RpMap.Where() is { } wh) { p.N = (int)wh.Territory; p.Text = wh.Zone; }
                break;
            case "step":
                var st = Math.Clamp(p.N, 0, Math.Max(0, e.Data.Steps.Count - 1));
                Options.Dropdown("##pstep", "Step", ref st, StepNames(e.Data), 230 * S);
                p.N = st;
                break;
        }
    }

    private static void Words(RulePart p, int max, string hint, float width)
    {
        var t = p.Text;
        ImGui.SetNextItemWidth(width);
        if (ImGui.InputTextWithHint("##text", hint, ref t, max)) p.Text = t;
    }

    private static void Number(RulePart p, int lo, int hi)
    {
        var n = p.N;
        ImGui.SetNextItemWidth(60 * S);
        if (ImGui.InputInt("##n", ref n, 0, 0)) p.N = Math.Clamp(n, lo, hi);
    }

    private static void Count(RulePart p)
    {
        if (p.N < 1) p.N = 1;
        Number(p, 1, 99);
        ImGui.SameLine();
        ImGui.TextColored(Soft, "x");
    }

    /// <summary>Pick one of your creations.</summary>
    private static void PickThing(RulePart p, Func<WsItem, bool> which, WsItem self, string none)
    {
        var all = Workshop.Mine.Where(m => m.Id != self.Id && which(m)).ToList();
        if (all.Count == 0 && p.Item == "") { ImGui.TextColored(Soft, none); return; }
        var at = all.FindIndex(m => m.Id == p.Item);
        string[] names = [at < 0 && p.Item != "" ? $"{p.ItemName} (deleted)" : "Pick one", .. all.Select(m => m.Name)];
        var sel = at + 1;
        if (Options.Dropdown("##thing", "Pick one", ref sel, names, 210 * S) && sel > 0) (p.Item, p.ItemName) = (all[sel - 1].Id, all[sel - 1].Name);
        else if (at >= 0) p.ItemName = all[at].Name;
    }

    /// <summary>What a quest really hands over at the end.</summary>
    private void RewardFields(Options o, WsItem e)
    {
        var list = e.Data.Rewards;
        for (var i = 0; i < list.Count; i++)
        {
            ImGui.PushID($"rw{i}");
            o.Begin(i == 0 ? "Gives them" : "and", "");
            Count(list[i]);
            ImGui.SameLine();
            PickThing(list[i], m => !m.IsQuest, e, "Make an item first");
            ImGui.SameLine();
            var gone = Options.SmallBtn("x");
            o.Finish();
            ImGui.PopID();
            if (gone) { list.RemoveAt(i); break; }
        }
        if (list.Count < 6)
        {
            ImGui.SetCursorScreenPos(new Vector2(o.ValueX, o.Y));
            if (Options.SmallBtn("+ Item reward")) list.Add(new RulePart { Kind = "give" });
            o.Y = ImGui.GetCursorScreenPos().Y + 4 * S;
            if (list.Count > 0) o.Note("Goes into their bag when they finish, once per character.", Soft);
            else o.Y += 6 * S;
        }
    }

    /// <summary>An answer's extras: when it's offered, a roll it takes, and what picking it does.</summary>
    private void ChoiceMore(Options o, WsItem e, DlgChoice ch, string[] gotoNames)
    {
        Parts(o, e, "Only if", ch.If, IfsFor(e, true), 5, "and", "+ Only if");
        var dice = ch.Dice; o.TextField("Takes a roll", ref dice, 20, "Leave empty for none.", "1d20"); ch.Dice = dice;
        if (dice.Trim() != "")
        {
            var need = ch.Need; o.Int("They need", ref need, 0, 999, ""); ch.Need = need;
            var f = Math.Clamp(ch.Fail < 0 ? -ch.Fail - 1 : ch.Fail + 3, 0, gotoNames.Length - 1);
            o.Choice("If they fall short", ref f, gotoNames, "");
            ch.Fail = f < 3 ? -(f + 1) : f - 3;
        }
        Parts(o, e, "Picking it", ch.Then, ThensFor(e), 8, "and", "+ What it does");
        o.Y += 8 * S;
    }

    private void GoalFields(Options o, StepGoal g, bool who = true)
    {
        switch (g.Kind)
        {
            case "emote":
                o.Begin("The emote", "");
                var em = (uint)g.Emote; PickFrom("emote", ref em, Cues.EmoteList()); g.Emote = (int)em;
                o.Finish();
                break;
            case "say":
                var words = g.Text; o.TextField("The words", ref words, 80, "Said in /say, /yell or /shout. Capitals and punctuation don't matter.", "open sesame"); g.Text = words;
                break;
            case "time":
                var a = g.From; o.Int("From", ref a, 0, 23, ""); g.From = a;
                var b = g.To; o.Int("Until", ref b, 0, 23, $"Eorzea time. It's {Cues.Hour()}:00 now."); g.To = b;
                break;
            case "weather":
                o.Begin("The weather", "");
                var w = (uint)g.Weather; PickFrom("weather", ref w, Cues.WeatherList()); g.Weather = (int)w;
                o.Finish();
                break;
        }
        if (!who || g.Kind is not ("emote" or "say" or "talk")) return;
        o.Begin(g.Kind == "talk" ? "Who" : "To", g.Kind == "talk" ? "They need to target them from close by." : "");
        ImGui.TextColored(g.Npc != 0 ? White : Soft, g.Npc != 0 ? g.NpcName : g.Kind == "talk" ? "Nobody yet" : "Anyone");
        ImGui.SameLine();
        if (Options.SmallBtn("Use my target"))
        {
            if (Cues.Target() is { Id: not 0 } t) (g.Npc, g.NpcName) = (t.Id, t.Name);
            else Ses.Note("Target one of the game's own characters first. Players don't count.", true);
        }
        if (g.Npc != 0 && g.Kind != "talk") { ImGui.SameLine(); if (Options.SmallBtn("Anyone")) (g.Npc, g.NpcName) = (0, ""); }
        o.Finish();
    }

    /// <summary>A long list with a box to type in.</summary>
    private void PickFrom(string id, ref uint value, (uint Id, string Name)[] all)
    {
        var v = value;
        var name = all.FirstOrDefault(x => x.Id == v).Name ?? "Pick one";
        if (Options.Btn($"{name}##{id}")) { pickFilter = ""; ImGui.OpenPopup($"pick{id}"); }
        if (!ImGui.BeginPopup($"pick{id}")) return;
        ImGui.SetNextItemWidth(220 * S);
        ImGui.InputTextWithHint("##filter", "Type to find", ref pickFilter, 30);
        if (ImGui.BeginChild("##list", new Vector2(220 * S, 260 * S)))
            foreach (var x in all.Where(x => x.Name.Contains(pickFilter, StringComparison.OrdinalIgnoreCase)))
                if (ImGui.Selectable($"{x.Name}##{x.Id}", x.Id == v)) { value = x.Id; ImGui.CloseCurrentPopup(); }
        ImGui.EndChild();
        ImGui.EndPopup();
    }

    /// <summary>Steps were added or removed: everything that points at a later one moves along with it.</summary>
    private static void ShiftSteps(ItemData d, int at, int by)
    {
        int Moved(int s) => s < 0 ? s : by > 0 ? s >= at ? s + 1 : s : s > at ? s - 1 : s;
        foreach (var r in d.Rules) { r.Step = Moved(r.Step); foreach (var t in r.Then.Where(t => t.Kind == "step")) t.N = Moved(t.N); }
        foreach (var c in d.Steps.SelectMany(s => s.Dialogue).SelectMany(l => l.Choices))
        {
            c.Goto = Moved(c.Goto);
            c.Fail = Moved(c.Fail);
            foreach (var t in c.Then.Where(t => t.Kind == "step")) t.N = Moved(t.N);
        }
    }

    /// <summary>Something left half filled in, said in words. Null when it's all there.</summary>
    private static string? Unfinished(WsItem it)
    {
        var d = it.Data;
        var parts = d.Rules.SelectMany(r => r.If.Concat(r.Then));
        if (it.IsQuest) parts = parts.Concat(d.Rewards).Concat(d.Steps.SelectMany(s => s.Dialogue).SelectMany(l => l.Choices).SelectMany(c => c.If.Concat(c.Then)));
        foreach (var p in parts)
        {
            var label = IfKinds.Concat(ThenKinds).FirstOrDefault(k => k.Kind == p.Kind).Label ?? p.Kind;
            if (p.Kind is "item" or "noitem" or "give" or "take" or "doc" or "quest" && p.Item == "") return $"Pick what goes with \"{label}\", or take it out.";
            if (p.Kind is "knows" or "unknown" or "remember" or "forget" or "condition" or "nocondition" or "cure" or "aura" or "say" && p.Text.Trim() == "") return $"Fill in \"{label}\", or take it out.";
            if (p.Kind == "place" && p.Text == "") return "Set the zone for \"they're in this zone\", or take it out.";
        }
        foreach (var (s, i) in d.Steps.Select((s, i) => (s, i)))
        {
            var what = s.Goal?.Kind switch
            {
                "emote" when s.Goal.Emote == 0 => "Pick the emote", "say" when s.Goal.Text.Trim() == "" => "Fill in the words to say",
                "talk" when s.Goal.Npc == 0 => "Pick who they go up to", "weather" when s.Goal.Weather == 0 => "Pick the weather", _ => null,
            };
            if (what != null) return $"{what} for step {i + 1}.";
        }
        foreach (var c in d.Steps.SelectMany(s => s.Dialogue).SelectMany(l => l.Choices))
            if (c.Dice.Trim() != "" && !Cues.IsDice(c.Dice)) return $"\"{c.Dice}\" isn't dice. Use something like 1d20 or 2d6+1.";
        return null;
    }
}
