using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Dalamud.Game.Command;
using FFXIVClientStructs.FFXIV.Client.System.String;
using FFXIVClientStructs.FFXIV.Client.UI;

namespace Commsphere;

/// <summary>
/// /roll for chat, the same dice Blitz HUD has: "1d20+5 Perception" posts a plain line to your current channel,
///   [Roll] 1d20+5 (Perception): [14] +5 = 19
/// so everyone can read it, plugin or not. The line must stay letter for letter what Blitz HUD writes: Blitz HUD
/// draws it as a dice card, and either plugin can be the one that answers /roll.
/// </summary>
public static class Dice
{
    public const int MaxDice = 50, MaxSides = 1000, MaxTerms = 20;

    public sealed class Roll
    {
        public string Expr = "", Label = "", Dice = "";
        public int Total, Mod;
        public bool Nat20, Nat1;
    }

    private static readonly Regex Term = new(@"([+-]?)(\d*)[dD](\d+)|([+-]?)(\d+)", RegexOptions.Compiled);
    private static readonly Regex Line = new(@"\[Roll\] (?<expr>[0-9dD+\-]+)(?: \((?<label>[^)]{1,40})\))?: (?<dice>(?:-?\[[0-9,]+\] ?)+)(?<mod>[+-]\d+)? ?= (?<total>-?\d+)", RegexOptions.Compiled);
    private static readonly Regex Group = new(@"(-?)\[([0-9,]+)\]", RegexOptions.Compiled);

    private static int Num(string s) => int.TryParse(s, out var v) ? v : int.MaxValue / 1000;

    /// <summary>Rolls "/roll" arguments. Returns the chat line to send, or null with an error message.</summary>
    public static string? Make(string args, out string error)
    {
        error = "";
        args = (args ?? "").Trim();
        if (args.Length == 0) args = "1d20";
        var space = args.IndexOf(' ');
        var expr = (space < 0 ? args : args[..space]).Replace(" ", "");
        var label = space < 0 ? "" : new string(args[(space + 1)..].Where(c => !char.IsControl(c) && c != '(' && c != ')' && c != '[' && c != ']').ToArray()).Trim();
        if (label.Length > 40) label = label[..40];

        var pos = 0; var terms = 0; var diceCount = 0;
        var groups = new StringBuilder(); var mod = 0; var total = 0;
        while (pos < expr.Length)
        {
            var m = Term.Match(expr, pos);
            if (!m.Success || m.Index != pos) { error = $"I can't read \"{expr}\". Try 1d20, 2d6+3 or 1d20+5-2."; return null; }
            if (++terms > MaxTerms) { error = $"That's more than {MaxTerms} parts."; return null; }
            if (terms > 1 && m.Groups[1].Value.Length == 0 && m.Groups[4].Value.Length == 0) { error = "Put + or - between the parts."; return null; }
            if (m.Groups[3].Success)
            {
                var neg = m.Groups[1].Value == "-";
                var n = m.Groups[2].Value.Length == 0 ? 1 : Num(m.Groups[2].Value);
                var sides = Num(m.Groups[3].Value);
                if (n < 1 || sides < 2 || sides > MaxSides) { error = $"Dice need 2 to {MaxSides} sides."; return null; }
                if (n > MaxDice || (diceCount += n) > MaxDice) { error = $"That's more than {MaxDice} dice."; return null; }
                var vals = new int[n];
                for (var i = 0; i < n; i++) vals[i] = RandomNumberGenerator.GetInt32(1, sides + 1);
                if (groups.Length > 0) groups.Append(' ');
                groups.Append(neg ? "-[" : "[").Append(string.Join(",", vals)).Append(']');
                total += (neg ? -1 : 1) * vals.Sum();
            }
            else
            {
                var v = Num(m.Groups[5].Value);
                if (v > 100000) { error = "That number is too big."; return null; }
                mod += m.Groups[4].Value == "-" ? -v : v;
            }
            pos += m.Length;
        }
        if (groups.Length == 0) { error = "Add at least one die, like 1d20."; return null; }
        total += mod;
        var sb = new StringBuilder("[Roll] ").Append(expr.ToLowerInvariant());
        if (label.Length > 0) sb.Append(" (").Append(label).Append(')');
        sb.Append(": ").Append(groups);
        if (mod != 0) sb.Append(' ').Append(mod > 0 ? "+" : "").Append(mod);
        sb.Append(" = ").Append(total);
        var line = sb.ToString();
        if (Encoding.UTF8.GetByteCount(line) > 480) { error = "That roll is too long for one chat line."; return null; }
        return line;
    }

    /// <summary>Reads a roll line from chat. Only lines whose numbers add up are accepted.</summary>
    public static Roll? Parse(string text)
    {
        var m = Line.Match(text ?? "");
        if (!m.Success) return null;
        var r = new Roll { Expr = m.Groups["expr"].Value, Label = m.Groups["label"].Value, Dice = m.Groups["dice"].Value.Trim() };
        if (!int.TryParse(m.Groups["total"].Value, out r.Total)) return null;
        if (m.Groups["mod"].Success && !int.TryParse(m.Groups["mod"].Value, out r.Mod)) return null;
        var sum = r.Mod; var groupCount = 0; var single = new List<int>();
        foreach (Match g in Group.Matches(r.Dice))
        {
            groupCount++;
            var vals = g.Groups[2].Value.Split(',', StringSplitOptions.RemoveEmptyEntries).Select(Num).ToList();
            sum += (g.Groups[1].Value == "-" ? -1 : 1) * vals.Sum();
            if (groupCount == 1) single = vals;
        }
        if (sum != r.Total) return null;   // numbers don't add up: show it as ordinary text
        var oneD20 = groupCount == 1 && single.Count == 1 && Regex.IsMatch(r.Expr, @"^1?d20([+-]\d+)*$", RegexOptions.IgnoreCase);
        r.Nat20 = oneD20 && single[0] == 20;
        r.Nat1 = oneD20 && single[0] == 1;
        return r;
    }
}

/// <summary>
/// "/roll Agility": a stat from the profile you're wearing, turned into the dice to roll and the label to show.
/// "Agility +2 over the wall" adds to it. Anything starting with dice or a number is left exactly as typed.
/// Blitz HUD asks for this too (over IPC), so it works whichever plugin answers /roll.
/// </summary>
public static class RollStats
{
    private const string Gate = "Commsphere.RollText";
    private static readonly Regex Typed = new(@"^\s*[+-]?(\d|[dD]\d)", RegexOptions.Compiled);
    private static readonly Regex Rest = new(@"^((?:\s*[+-]\s*(?:\d*[dD])?\d+)*)\s*[-,:]*\s*(.*)$", RegexOptions.Compiled);

    public static List<Stat> Mine
    {
        get
        {
            var c = Plugin.Session.Current;
            return Plugin.Session.CardById(c?.ActiveCard)?.Characteristics.LiveStats ?? [];
        }
    }

    /// <summary>What to roll for this text, or null with a reason.</summary>
    public static string? Resolve(string args, List<Stat> stats, out string error)
    {
        error = "";
        args = args.Trim();
        if (args == "" || Typed.IsMatch(args)) return args;
        // the start of a longer name goes first ("magic def" is Magic Defense, not Magic with a note), then the longest
        // name that fits, then the start of one ("agi")
        var words = Regex.Match(args, @"^[^+\-,:]+").Value.Trim();
        var starts = words.Length < 3 || stats.Any(s => s.Name.Trim().Equals(words, StringComparison.OrdinalIgnoreCase)) ? []
            : stats.Where(s => s.Name.Trim().StartsWith(words, StringComparison.OrdinalIgnoreCase)).ToList();
        var hit = stats.Where(s => args.StartsWith(s.Name.Trim(), StringComparison.OrdinalIgnoreCase) && Ends(args, s.Name.Trim().Length))
            .OrderByDescending(s => s.Name.Trim().Length).FirstOrDefault();
        var used = hit?.Name.Trim().Length ?? 0;
        if (starts.Count == 1 && words.Length > used) { hit = starts[0]; used = words.Length; }
        if (hit == null)
        {
            var word = Regex.Match(args, @"^[^\s+\-]+").Value;
            var near = word.Length < 3 ? [] : stats.Where(s => s.Name.Trim().StartsWith(word, StringComparison.OrdinalIgnoreCase)).ToList();
            if (near.Count == 1) { hit = near[0]; used = word.Length; }
            else
            {
                error = near.Count > 1 ? $"\"{word}\" could be {string.Join(" or ", near.Select(s => s.Name.Trim()))}."
                    : stats.Count == 0 ? $"\"{word}\" isn't dice, and you have no stats to roll. They're in Commsphere: Edit profile, Stats."
                    : $"You have no stat called \"{word}\". You have: {string.Join(", ", stats.Take(12).Select(s => s.Name.Trim()))}.";
                return null;
            }
        }
        var m = Rest.Match(args[used..]);
        var extra = m.Groups[2].Value.Trim();
        return $"{hit.Expr}{Regex.Replace(m.Groups[1].Value, @"\s", "")} {hit.Name.Trim()}{(extra != "" ? ", " + extra : "")}";
    }

    private static bool Ends(string s, int at) => at >= s.Length || s[at] is ' ' or '+' or '-' or ',' or ':';

    private static string Answer(string args)
    {
        try { return Resolve(args, Mine, out var error) ?? "!" + error; }
        catch (Exception e) { Plugin.Log.Debug("Commsphere roll: " + e.Message); return args; }
    }

    /// <summary>For Blitz HUD: the text after /roll in, what to roll out ("!..." is a reason it can't).</summary>
    public static void Init() => Plugin.Pi.GetIpcProvider<string, string>(Gate).RegisterFunc(Answer);
    public static void Dispose() => Plugin.Pi.GetIpcProvider<string, string>(Gate).UnregisterFunc();
}

/// <summary>
/// Who answers /roll. If another plugin (Blitz HUD) already has the command, it keeps it; Commsphere only takes it
/// when it's free, and picks it up if the other plugin is turned off. Both give the same result either way.
/// </summary>
public static class RollCommand
{
    private const string Name = "/roll";
    private static bool ours;
    private static DateTime ready = DateTime.MaxValue;
    private static DateTime nextSend = DateTime.MinValue;

    // wait a little after loading, so plugins that start after us get first pick
    public static void Init() => ready = DateTime.UtcNow.AddSeconds(8);

    /// <summary>Once a second, on the game's thread.</summary>
    public static void Tick()
    {
        if (ours || DateTime.UtcNow < ready || Plugin.Cmd.Commands.ContainsKey(Name)) return;
        ours = Plugin.Cmd.AddHandler(Name, new CommandInfo((_, args) => Do(args))
        {
            HelpMessage = "Roll dice into your current chat channel, e.g. /roll 1d20+5 Perception, /roll 2d6+1d4-1, or a stat from your profile: /roll Agility.",
        });
    }

    public static void Dispose()
    {
        if (ours) Plugin.Cmd.RemoveHandler(Name);
        ours = false;
    }

    /// <summary>Roll and post it. Used by the command and by the Scene window's buttons.</summary>
    public static void Do(string args)
    {
        if (DateTime.UtcNow < nextSend) return;   // a double click isn't two rolls
        var text = RollStats.Resolve(args, RollStats.Mine, out var error);
        var line = text == null ? null : Dice.Make(text, out error);
        if (line == null) { Plugin.Chat.PrintError("Roll: " + error); return; }
        nextSend = DateTime.UtcNow.AddMilliseconds(500);
        Plugin.Framework.RunOnTick(() =>
        {
            try { if (!Send(line)) Plugin.Chat.PrintError("Roll: the game wasn't ready for it. Try again."); }
            catch (Exception e) { Plugin.Chat.PrintError("Roll: couldn't send it (" + e.Message + ")"); }
        });
    }

    /// <summary>
    /// Uses an ability from the profile. With a stat or dice set it's rolled into the current channel with the ability's
    /// name on it; without, it's a plain emote line.
    /// </summary>
    public static void UseAbility(CharAbility a)
    {
        var name = a.Name.Trim().Replace("\n", " ");
        if (a.Rolls.Trim() != "") { Do($"{a.Rolls.Trim()} {name}"); return; }
        if (DateTime.UtcNow < nextSend) return;
        nextSend = DateTime.UtcNow.AddMilliseconds(500);
        Plugin.Framework.RunOnTick(() =>
        {
            try { if (!Send($"/em uses {name}.")) Plugin.Chat.PrintError("Commsphere: the game wasn't ready for it. Try again."); }
            catch (Exception e) { Plugin.Chat.PrintError("Commsphere: couldn't send it (" + e.Message + ")"); }
        });
    }

    private static unsafe bool Send(string text)
    {
        var ui = UIModule.Instance();
        if (ui == null) return false;
        var s = Utf8String.FromString(text);
        if (s == null) return false;
        try
        {
            s->SanitizeString((AllowedEntities)0x27F);   // drop anything the game wouldn't let you type
            ui->ProcessChatBoxEntry(s, 0, false);
        }
        finally { s->Dtor(true); }
        return true;
    }
}
