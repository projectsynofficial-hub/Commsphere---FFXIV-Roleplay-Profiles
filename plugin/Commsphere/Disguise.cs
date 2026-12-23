using System.Text.RegularExpressions;
using Dalamud.Game.Text.SeStringHandling;
using Dalamud.Game.Text.SeStringHandling.Payloads;

namespace Commsphere;

/// <summary>
/// For recording: your names are swapped for another one wherever they'd be drawn, on your own screen only. Nothing that's sent,
/// saved or matched on changes. Blitz HUD is told too, so its chat, party list and the rest follow.
/// </summary>
public static class Disguise
{
    private const string Shared = "Blitz.Disguise";
    private static string[]? board;          // for Blitz HUD: what to show, then the names to hide, one a line; it answers in the third
    private static string known = "", alias = "";
    private static Regex? names;
    private static readonly Dictionary<string, string> done = [];
    private static DateTime next;
    private static readonly HashSet<string> Small = ["the", "and", "von", "van", "der", "del", "for"];

    public static bool On => names != null;

    public static void Init()
    {
        try { board = Plugin.Pi.GetOrCreateData(Shared, () => new string[3]); }
        catch (Exception e) { Plugin.Log.Debug("Commsphere: can't tell Blitz HUD about names: " + e.Message); }
        next = default;   // who you are is read on the first frame: the game says no while the plugin is still loading
    }

    public static void Dispose()
    {
        names = null;
        if (board == null) return;
        board[0] = board[1] = "";
        board = null;
        try { Plugin.Pi.RelinquishData(Shared); } catch { }
    }

    /// <summary>Who you are can change (another character, another profile), so it's looked at again every second.</summary>
    public static void Tick(bool now = false)
    {
        if (!now && DateTime.UtcNow < next) return;
        next = DateTime.UtcNow.AddSeconds(1);
        var c = Plugin.Config.Combat;
        var all = new HashSet<string>();
        if (c.HideName)
        {
            void Add(string? n)
            {
                n = n?.Trim() ?? "";
                if (n.Length < 2) return;
                // and each part of it, since first names are used on their own; but not a "the" or a "von"
                foreach (var p in n.Split(' ', StringSplitOptions.RemoveEmptyEntries).Where(p => p.Length > 2 && !Small.Contains(p.ToLowerInvariant())).Append(n))
                { all.Add(p); all.Add(p.ToUpperInvariant()); }
            }
            Add(Plugin.Ot.LocalPlayer?.Name.TextValue);
            foreach (var x in Plugin.Session.Me?.Characters ?? []) Add(x.Name);
            foreach (var x in Plugin.Session.Me?.Cards ?? []) Add(x.DisplayName(""));
        }
        var list = string.Join('\n', all.OrderByDescending(n => n.Length).ThenBy(n => n, StringComparer.Ordinal));
        var show = c.HideNameAs.Trim() is { Length: > 0 } a ? a : "Hero";
        if (list == known && show == alias) return;
        known = list;
        alias = show;
        done.Clear();
        names = list == "" ? null : new Regex(@"(?<![\p{L}\p{N}])(?:" + string.Join('|', list.Split('\n').Select(Regex.Escape)) + @")(?![\p{L}\p{N}])", RegexOptions.CultureInvariant);
        if (board != null) { board[0] = names == null ? "" : alias; board[1] = list; }
        NamePlates.Bump();
    }

    /// <summary>The same words with your names swapped out.</summary>
    public static string Of(string s)
    {
        if (names is not { } n || string.IsNullOrEmpty(s)) return s;
        if (done.TryGetValue(s, out var had)) return had;
        if (done.Count > 3000) done.Clear();
        return done[s] = n.Replace(s, _ => alias);
    }

    /// <summary>The same for a line with links and colours in it; those stay.</summary>
    public static SeString Of(SeString s)
    {
        if (names is not { } n || !n.IsMatch(s.TextValue)) return s;
        return new SeString(s.Payloads.Select(p => p is TextPayload { Text: { } t } && n.IsMatch(t) ? new TextPayload(n.Replace(t, _ => alias)) : p).ToList());
    }

    /// <summary>Whether the game's own chat has to be changed as lines come in. Blitz HUD's is changed as it's drawn instead.</summary>
    public static bool Chat => On && board is not { Length: > 2 } || On && string.IsNullOrEmpty(board![2]);
}
