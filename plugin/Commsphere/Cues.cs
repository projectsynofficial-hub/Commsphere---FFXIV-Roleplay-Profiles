using System.Text.Json;
using System.Text.RegularExpressions;
using Dalamud.Game.Text;
using Dalamud.Hooking;
using FFXIVClientStructs.FFXIV.Client.Game.Control;

namespace Commsphere;

/// <summary>One "if" or one "then" of a rule. Which fields count depends on the kind.</summary>
public class RulePart
{
    public string Kind { get; set; } = "";
    public string Text { get; set; } = "";
    public string Item { get; set; } = "";
    public string ItemName { get; set; } = "";
    public int N { get; set; } = 1;
    public int M { get; set; }
    public uint Icon { get; set; }
}

/// <summary>When something happens, if these are all true, do these.</summary>
public class Rule
{
    public string Id { get; set; } = NewId();
    public string When { get; set; } = "used";       // used | opened, link | started, step, finished
    public string Arg { get; set; } = "";            // the link's name
    public int Step { get; set; }
    public List<RulePart> If { get; set; } = new();
    public List<RulePart> Then { get; set; } = new();
    public string Otherwise { get; set; } = "";
    public bool Once { get; set; }

    public static string NewId() => new(Enumerable.Range(0, 8).Select(_ => "abcdefghjkmnpqrstuvwxyz23456789"[Random.Shared.Next(31)]).ToArray());
}

public class Moved { public string Name { get; set; } = ""; public int Count { get; set; } = 1; }

public class RunResult
{
    public List<string> Ran { get; set; } = new();
    public List<string> Failed { get; set; } = new();
    public List<Moved> Gave { get; set; } = new();
    public List<Moved> Took { get; set; } = new();
    public string Aura { get; set; } = "";
}

public sealed partial class Api
{
    public Task<RunResult> RunRules(string itemId, long characterId, List<string> rules) =>
        Send<RunResult>(HttpMethod.Post, $"/items/{itemId}/run", new { characterId, rules });
}

/// <summary>
/// Makes Workshop things react. What only this PC knows (where you are, the hour, what a story remembers) is checked here;
/// everything that changes your bag or your conditions is checked and done by the server.
/// </summary>
public static class Cues
{
    // ---------- what a maker's things remember about you ----------

    private static string NotesKey(WsItem from) => from.By != "" ? $"{Workshop.CharacterId}:~{from.By}" : $"{Workshop.CharacterId}:{from.Maker}@{from.MakerWorld}";

    public static bool Knows(WsItem from, string note) =>
        Plugin.Config.StoryNotes.TryGetValue(NotesKey(from), out var l) && l.Contains(note.Trim().ToLowerInvariant());

    private static void Remember(WsItem from, string note)
    {
        var key = NotesKey(from);
        if (!Plugin.Config.StoryNotes.TryGetValue(key, out var l)) Plugin.Config.StoryNotes[key] = l = new();
        note = note.Trim().ToLowerInvariant();
        if (note == "" || l.Contains(note)) return;
        l.Add(note);
        Plugin.Config.Save();
    }

    private static void Forget(WsItem from, string note)
    {
        if (!Plugin.Config.StoryNotes.TryGetValue(NotesKey(from), out var l) || !l.Remove(note.Trim().ToLowerInvariant())) return;
        if (l.Count == 0) Plugin.Config.StoryNotes.Remove(NotesKey(from));
        Plugin.Config.Save();
    }

    private static IEnumerable<RulePart> Everything(WsItem it) =>
        it.Data.Rules.SelectMany(r => r.Then).Concat(it.Data.Steps.SelectMany(s => s.Spoken()).SelectMany(l => l.Choices).SelectMany(c => c.Then));

    /// <summary>Starting a quest over: what it noted down last time is forgotten.</summary>
    public static void Restart(WsItem quest)
    {
        foreach (var t in Everything(quest).Where(t => t.Kind == "remember").ToList()) Forget(quest, t.Text);
    }

    // ---------- is it true? ----------

    public static bool Holds(RulePart c, WsItem from) => c.Kind switch
    {
        "knows" => Knows(from, c.Text),
        "unknown" => !Knows(from, c.Text),
        "item" => Workshop.Carrying(c.Item) >= Math.Max(1, c.N),
        "noitem" => Workshop.Carrying(c.Item) < Math.Max(1, c.N),
        "condition" => HasCondition(c.Text),
        "nocondition" => !HasCondition(c.Text),
        "time" => HourBetween(c.N, c.M),
        "place" => Plugin.Cs.TerritoryType == c.N,
        _ => true,      // dice and luck are the server's
    };

    private static bool HasCondition(string name) =>
        Plugin.Session.Current?.Status.Auras.Any(a => a.Live && string.Equals(a.Name, name, StringComparison.OrdinalIgnoreCase)) == true;

    public static unsafe int Hour()
    {
        var fw = FFXIVClientStructs.FFXIV.Client.System.Framework.Framework.Instance();
        return fw == null ? 0 : (int)(fw->ClientTime.EorzeaTime / 3600 % 24);
    }

    /// <summary>From one hour up to another, past midnight if need be. The same hour twice is the whole day.</summary>
    public static bool HourBetween(int from, int to) => Between(Hour(), from, to);
    public static bool Between(int h, int from, int to) => from == to || (from < to ? h >= from && h < to : h >= from || h < to);

    public static unsafe byte Weather()
    {
        try { return FFXIVClientStructs.FFXIV.Client.Game.WeatherManager.Instance()->GetCurrentWeather(); }
        catch { return 0; }
    }

    /// <summary>What this PC can tell by itself; the server looks at the bag, conditions, dice and luck again anyway.</summary>
    private static bool PassesHere(Rule r, WsItem from) => r.If.Where(c => c.Kind is "knows" or "unknown" or "time" or "place").All(c => Holds(c, from));

    private static bool ForServer(IEnumerable<RulePart> then) => then.Any(t => t.Kind is "give" or "take" or "quest" or "aura" or "cure");

    /// <summary>An answer in a talk: only offered when all its conditions hold.</summary>
    public static bool Offered(DlgChoice c, WsItem from) => c.Text.Trim() != "" && c.If.All(i => Holds(i, from));

    // ---------- make it happen ----------

    /// <summary>The ids of an item's rules that hold as far as this PC can see.</summary>
    public static List<string> UsedNow(WsItem it) => it.Data.Rules.Where(r => r.When == "used" && PassesHere(r, it)).Select(r => r.Id).ToList();

    /// <summary>After the server has used an item: do the parts that happen on screen. Returns what to say in chat.</summary>
    public static string AfterUse(WsItem it, UseResult r)
    {
        var said = new List<string>();
        foreach (var rule in it.Data.Rules.Where(x => r.Ran.Contains(x.Id)))
            Here(rule.Then, it, null, said);
        if (r.Ran.Count == 0 && it.Data.Rules.FirstOrDefault(x => x.When == "used" && x.Otherwise.Trim() != "") is { } no) said.Add(Workshop.Fill(no.Otherwise));
        said.Add(Moves(r.Gave, r.Took));
        return string.Join("  ", said.Where(s => s != ""));
    }

    private static string Moves(List<Moved> gave, List<Moved> took)
    {
        static string List(List<Moved> l) => string.Join(", ", l.Select(g => $"{(g.Count > 1 ? $"{g.Count}x " : "")}{g.Name}"));
        return string.Join("  ", new[] { took.Count > 0 ? $"You hand over {List(took)}." : "", gave.Count > 0 ? $"You receive {List(gave)}." : "" }.Where(s => s != ""));
    }

    /// <summary>Something happened in a document or a quest: run whichever of its rules are about that.</summary>
    public static void Fire(WsItem from, QuestProgress? quest, string when, string arg = "", int step = 0)
    {
        var rules = from.Data.Rules.Where(r => r.When == when && (when != "link" || string.Equals(r.Arg.Trim(), arg.Trim(), StringComparison.OrdinalIgnoreCase)) && (when != "step" || r.Step == step)).ToList();
        var reward = when == "finished" && from.Data.Rewards.Any(g => g.Item != "");
        if (reward && quest is { Test: false }) { quest.Due = true; Plugin.Config.Save(); }
        Run(from, quest, rules.Select(r => (r.Id, r.If, r.Then, r.Otherwise)).ToList(), reward);
    }

    /// <summary>An answer was picked.</summary>
    public static void Answered(WsItem from, QuestProgress quest, DlgChoice c)
    {
        if (c.Then.Count > 0) Run(from, quest, [(c.Id, new List<RulePart>(), c.Then, "")], false);
    }

    private static void Run(WsItem from, QuestProgress? quest, List<(string Id, List<RulePart> If, List<RulePart> Then, string Otherwise)> rules, bool reward)
    {
        var ask = new List<string>();
        var luck = Random.Shared;
        var no = "";
        var any = false;
        foreach (var r in rules)
        {
            var server = ForServer(r.Then);
            // the server throws its own dice for luck, so it's only thrown here when nobody asks the server
            var ok = r.If.All(c => c.Kind == "chance" ? server || luck.Next(100) < c.N : c.Kind is "roll" or "rollunder" ? false : Holds(c, from));
            if (!ok) { if (no == "") no = r.Otherwise; continue; }
            if (server) { ask.Add(r.Id); continue; }
            any = true;
            var said = new List<string>();
            Here(r.Then, from, quest, said);
            Say(from, said);
        }
        if (quest is { Test: true })
        {
            // only trying it out: say what would have been handed over, and carry on as if it had been
            foreach (var r in rules.Where(r => ask.Contains(r.Id))) { var told = new List<string>(); Here(r.Then, from, quest, told); foreach (var t in r.Then.Where(t => t.Kind is "give" or "take" or "quest")) told.Add($"(Test) {(t.Kind == "take" ? "Takes" : "Gives")} {(t.N > 1 ? t.N + " " : "")}{t.ItemName}."); Say(from, told); }
            if (reward) Say(from, ["(Test) Gives " + Workshop.RewardText(from.Data) + "."]);
            return;
        }
        if (reward) ask.Add("reward");
        if (ask.Count == 0)
        {
            if (!any && no.Trim() != "") Say(from, [Workshop.Fill(no)]);
            return;
        }
        var cid = Workshop.CharacterId;
        if (cid < 0) return;
        Plugin.Session.Act(api => api.RunRules(from.Id, cid, ask), res =>
        {
            if (reward && quest is { Due: true }) { quest.Due = false; Plugin.Config.Save(); }
            var said = new List<string>();
            foreach (var r in rules.Where(r => res.Ran.Contains(r.Id))) Here(r.Then, from, quest, said);
            foreach (var r in rules.Where(r => res.Failed.Contains(r.Id) && r.Otherwise.Trim() != "").Take(1)) said.Add(Workshop.Fill(r.Otherwise));
            said.Add(Moves(res.Gave, res.Took));
            said.Add(res.Aura);
            Say(from, said);
            if (res.Gave.Count + res.Took.Count > 0) Workshop.Load();
            if (res.Aura != "") { Plugin.Session.Refresh(); Plugin.Cache.Forget(); }
        });
    }

    private static void Say(WsItem from, List<string> said)
    {
        var text = string.Join("  ", said.Where(s => s.Trim() != ""));
        if (text != "") Plugin.Chat.Print($"[Commsphere] {from.Name}: {text}");
    }

    /// <summary>The parts of a rule that happen on this PC.</summary>
    private static void Here(List<RulePart> then, WsItem from, QuestProgress? quest, List<string> said)
    {
        foreach (var t in then)
            switch (t.Kind)
            {
                case "say": said.Add(Workshop.Fill(t.Text)); break;
                case "remember": Remember(from, t.Text); break;
                case "forget": Forget(from, t.Text); break;
                case "doc": Fetch(t.Item, it => Plugin.Doc.Show(it)); break;
                case "quest": Fetch(t.Item, Workshop.Begin); break;
                case "step" when quest is { Done: false }: Workshop.Advance(quest, t.N); break;
            }
    }

    private static void Fetch(string id, Action<WsItem> then)
    {
        if (id == "") return;
        if (Workshop.Bag?.Results.FirstOrDefault(e => e.Item.Id == id)?.Item is { } have) { then(have); return; }
        Plugin.Session.Act(api => api.Item(id), then);
    }

    // ---------- text that changes ----------

    private static readonly Regex If = new(@"\{(if|ifnot):([^}]{1,60})\}(.*?)\{/\1\}", RegexOptions.Singleline | RegexOptions.Compiled);
    private static readonly Regex Do = new(@"\{do\*([^*}]{1,40})\*([^}]{1,200})\}", RegexOptions.Compiled);

    /// <summary>{if:note}...{/if} shows only once the story remembers it, {ifnot:note}...{/ifnot} only until then. {me} and {first} too.</summary>
    public static string Shape(string text, WsItem from) =>
        Workshop.Fill(If.Replace(text, m => Knows(from, m.Groups[2].Value) == (m.Groups[1].Value == "if") ? m.Groups[3].Value : ""));

    /// <summary>{do*name*words}: words in a document that run its "link is clicked" rules.</summary>
    public static string Links(string text) => Do.Replace(text, m => $"{{link*do:{m.Groups[1].Value}*{m.Groups[2].Value}}}");

    public static IEnumerable<string> LinkNames(IEnumerable<string> pages) =>
        pages.SelectMany(p => Do.Matches(p)).Select(m => m.Groups[1].Value.Trim()).Distinct(StringComparer.OrdinalIgnoreCase);

    // ---------- a check on an answer ----------

    private static readonly Regex Dice = new(@"^\s*(\d{1,2})d(\d{1,3})\s*([+-]\s*\d{1,3})?\s*$", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    public static bool IsDice(string spec) => Dice.IsMatch(spec);

    public static int? Roll(string spec)
    {
        var m = Dice.Match(spec);
        if (!m.Success) return null;
        var (n, sides) = (Math.Clamp(int.Parse(m.Groups[1].Value), 1, 20), Math.Clamp(int.Parse(m.Groups[2].Value), 2, 1000));
        var add = m.Groups[3].Success ? int.Parse(m.Groups[3].Value.Replace(" ", "")) : 0;
        return Enumerable.Range(0, n).Sum(_ => Random.Shared.Next(sides) + 1) + add;
    }

    // ---------- things you do in the game that a quest step can wait for ----------

    private static readonly HashSet<string> met = new();     // steps whose emote or words have been seen
    private static string StepKey(QuestProgress p) => $"{p.CharacterId}:{p.ItemId}:{p.Step}";

    public static bool TakeMet(QuestProgress p) => met.Remove(StepKey(p));

    private static IEnumerable<(QuestProgress P, StepGoal G)> Waiting(string kind) =>
        Workshop.MyQuests().Where(q => !q.Done).Select(q => (q, q.Quest!.Data.Steps.ElementAtOrDefault(q.Step)?.Goal)).Where(x => x.Item2?.Kind == kind).Select(x => (x.q, x.Item2!));

    /// <summary>What you have targeted, by the number the game gives that person or thing, and how far away it is.</summary>
    public static unsafe (uint Id, string Name, float Distance)? Target()
    {
        if (Plugin.Tm.Target is not { } t || Plugin.Ot.LocalPlayer is not { } me || t.Address == nint.Zero) return null;
        var id = ((FFXIVClientStructs.FFXIV.Client.Game.Object.GameObject*)t.Address)->BaseId;
        return (id, t.Name.TextValue, System.Numerics.Vector3.Distance(t.Position, me.Position));
    }

    /// <summary>Close to whoever the goal names, with them targeted. Anyone will do when it names nobody.</summary>
    public static bool WithThem(StepGoal g, float within = 10f) => g.Npc == 0 || g.Territory > 0 && RpMap.Where() is { } h && h.Territory == g.Territory && System.Numerics.Vector2.Distance(new(h.Pos.X, h.Pos.Z), new(g.X, g.Z)) <= within || Target() is { } t && t.Id == g.Npc && t.Distance <= within;

    private static string Plain(string s) => new(s.ToLowerInvariant().Where(c => char.IsLetterOrDigit(c) || c == ' ').ToArray());

    /// <summary>Something you said out loud.</summary>
    public static void Heard(XivChatType kind, string sender, string text)
    {
        if (kind is not (XivChatType.Say or XivChatType.Yell or XivChatType.Shout)) return;
        var me = Plugin.Ot.LocalPlayer?.Name.TextValue ?? "";
        if (me == "" || !sender.Contains(me)) return;
        var said = Plain(text);
        foreach (var (p, g) in Waiting("say"))
            if (Plain(g.Text).Trim() is { Length: > 0 } want && said.Contains(want) && WithThem(g)) met.Add(StepKey(p));
    }

    private unsafe delegate byte EmoteDelegate(EmoteManager* self, ushort id, void* option);
    private static Hook<EmoteDelegate>? emotes;

    public static unsafe void Init()
    {
        try
        {
            emotes = Plugin.Hooks.HookFromAddress<EmoteDelegate>((nint)EmoteManager.MemberFunctionPointers.ExecuteEmote, OnEmote);
            emotes.Enable();
        }
        catch (Exception e) { Plugin.Log.Warning(e, "Commsphere: emotes can't be seen, so quest steps that wait for one need Step done"); }
    }

    public static void Dispose() { emotes?.Dispose(); emotes = null; }

    private static unsafe byte OnEmote(EmoteManager* self, ushort id, void* option)
    {
        var done = emotes!.Original(self, id, option);
        try
        {
            if (done != 0)
            {
                var name = EmoteName(id);
                foreach (var (p, g) in Waiting("emote"))
                    if ((g.Emote == id || name != "" && EmoteName((ushort)g.Emote) == name) && WithThem(g)) met.Add(StepKey(p));
            }
        }
        catch (Exception e) { Plugin.Log.Debug("Commsphere emote: " + e.Message); }
        return done;
    }

    public static string EmoteName(uint id) => EmoteList().FirstOrDefault(e => e.Id == id).Name ?? "";

    private static (uint Id, string Name)[]? emoteList, weatherList;

    public static (uint Id, string Name)[] EmoteList() => emoteList ??= Plugin.Dm.GetExcelSheet<Lumina.Excel.Sheets.Emote>()
        .Select(e => (e.RowId, Name: e.Name.ExtractText())).Where(e => e.Name != "").DistinctBy(e => e.Name).OrderBy(e => e.Name).ToArray();

    public static (uint Id, string Name)[] WeatherList() => weatherList ??= Plugin.Dm.GetExcelSheet<Lumina.Excel.Sheets.Weather>()
        .Select(e => (e.RowId, Name: e.Name.ExtractText())).Where(e => e.Name != "" && e.RowId is > 0 and < 256).DistinctBy(e => e.Name).OrderBy(e => e.Name).ToArray();

    /// <summary>The same kind of weather: several rows share a name.</summary>
    public static bool IsWeather(int want)
    {
        var now = Weather();
        if (now == want) return true;
        var sheet = Plugin.Dm.GetExcelSheet<Lumina.Excel.Sheets.Weather>();
        string N(uint id) => sheet.GetRowOrDefault(id)?.Name.ExtractText() ?? "";
        return N(now) is { Length: > 0 } n && n == N((uint)want);
    }
}
