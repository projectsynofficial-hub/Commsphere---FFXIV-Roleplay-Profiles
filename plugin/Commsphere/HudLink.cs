using System.Collections.Concurrent;
using System.Globalization;
using System.Numerics;
using System.Text.RegularExpressions;
using Dalamud.Bindings.ImGui;
using Dalamud.Game.ClientState.Conditions;
using Dalamud.Game.ClientState.Objects.Enums;
using Dalamud.Game.ClientState.Objects.SubKinds;
using Dalamud.Game.Text;

namespace Commsphere;

/// <summary>
/// For Blitz HUD: while you're In Character, the HP, MP and level on the profiles of whoever you can see who's In Character too, so
/// the HUD can show those. Never in a duty, and never for anyone in a real fight, where the real ones matter.
/// </summary>
public static class HudStats
{
    // "name@world", lower case: HP, max HP, MP, max MP, level (-1 where the profile leaves it to the game), when it was written,
    // how long the HP and MP meters should be (thousandths of the longest), and your own overdrive in thousandths
    private const string Shared = "Blitz.Sheets";
    private static ConcurrentDictionary<string, int[]>? board;
    private static DateTime next;
    private static bool was;

    public static void Init()
    {
        try { board = Plugin.Pi.GetOrCreateData(Shared, () => new ConcurrentDictionary<string, int[]>()); board.Clear(); }
        catch (Exception e) { Plugin.Log.Debug("Commsphere: Blitz HUD stats: " + e.Message); }
    }

    public static void Dispose()
    {
        if (board == null) return;
        board.Clear();
        board = null;
        try { Plugin.Pi.RelinquishData(Shared); } catch { }
    }

    public static void Tick()
    {
        if (board == null) return;
        // a real fight, or a duty: the real numbers at once. They're back to these as soon as it's over
        var real = Real();
        if (real && !board.IsEmpty) board.Clear();
        if (was && !real) next = default;
        was = real;
        if (real || DateTime.UtcNow < next) return;
        next = DateTime.UtcNow.AddMilliseconds(500);
        var fresh = new HashSet<string>();
        if (Plugin.Config.HudBattle && Plugin.Ot.LocalPlayer is { } me && Plugin.Session.Current is { Status.Ic: 1 } c)
        {
            Put(me.Name.TextValue, me.HomeWorld.Value.Name.ExtractText(), me, Plugin.Session.CardById(c.ActiveCard), true);
            foreach (var m in UI.MainWindow.Together()) if (m.Name != me.Name.TextValue) Other(m.Name, m.World, m.Obj as IPlayerCharacter);
            foreach (var o in new[] { Plugin.Tm.Target, Plugin.Tm.FocusTarget, Plugin.Tm.MouseOverTarget, Plugin.Tm.Target?.TargetObject })
                if (o is IPlayerCharacter p && p.GameObjectId != me.GameObjectId) Other(p.Name.TextValue, p.HomeWorld.Value.Name.ExtractText(), p);
        }
        foreach (var k in board.Keys) if (!fresh.Contains(k)) board.TryRemove(k, out _);

        void Other(string name, string world, IPlayerCharacter? pc)
        {
            if (Plugin.Config.Ignored.Contains(Configuration.Key(name, world))) return;
            if (Plugin.Cache.GetGentle(name, world) is { Found: true, Status.Ic: 1 } p) Put(name, world, pc, p.Card, false);
        }
        void Put(string name, string world, IPlayerCharacter? pc, Card? card, bool mine)
        {
            if (card == null || pc != null && pc.StatusFlags.HasFlag(StatusFlags.InCombat)) return;
            if (Of(card.Characteristics, mine) is not { } n) return;
            var key = $"{name}@{world}".ToLowerInvariant();
            fresh.Add(key);
            board[key] = [.. n, Environment.TickCount, Long(n[1], 300, 415), Long(n[3], 20, 68), mine && card.Characteristics.Kit != Kit.InGame ? Vitals.Mine.Od : -1];
        }
    }

    /// <summary>How long a meter should be. Any class can get the longest HP one by building for it, and spellcasters the longest MP.</summary>
    public static int Long(int max, int least, int most) => Math.Clamp((max - least) * 1000 / (most - least), 0, 1000);

    private static bool Real() => Plugin.Cond[ConditionFlag.InCombat] || Plugin.Cond[ConditionFlag.BoundByDuty] || Plugin.Cond[ConditionFlag.BoundByDuty56] || Plugin.Cond[ConditionFlag.BoundByDuty95];

    /// <summary>What the profile's own page would show, as numbers. Nothing if it leaves everything to the game.</summary>
    public static int[]? Of(Characteristics c, bool mine)
    {
        int hp = -1, maxHp = -1, mp = -1, maxMp = -1;
        if (c.Kit == Kit.Battle)
        {
            var full = BattleStats.Pools(c);
            var now = Vitals.Shown(c, mine);
            if (full.Hp > 0) (hp, maxHp, mp, maxMp) = (Vitals.Of(now[0], full.Hp), full.Hp, Vitals.Of(now[1], full.Mp), full.Mp);
        }
        else if (!BattleStats.Set(c)) { (hp, maxHp) = Typed(c.Hp); (mp, maxMp) = Typed(c.Mp); }
        var level = Number(c.Level) is { } l and >= 0 and <= 999 ? l : -1;
        return maxHp <= 0 && maxMp <= 0 && level < 0 ? null : [hp, maxHp, mp, maxMp, level];
    }

    /// <summary>"45", "30/45" or "1,200 / 1,500", as people write them.</summary>
    public static (int Now, int Max) Typed(string s)
    {
        var at = s.IndexOf('/');
        if (at < 0) return Number(s) is { } n and > 0 ? (n, n) : (-1, -1);
        return Number(s[(at + 1)..]) is { } max and > 0 ? (Math.Clamp(Number(s[..at]) ?? max, 0, max), max) : (-1, -1);
    }

    private static int? Number(string s)
    {
        var m = Regex.Match(s.Replace(",", "").Trim(), @"^\D{0,6}?(\d{1,8})\b");
        return m.Success && int.TryParse(m.Groups[1].Value, NumberStyles.None, CultureInfo.InvariantCulture, out var n) ? n : null;
    }
}

public class TypingPerson
{
    public string Name { get; set; } = "";
    public string World { get; set; } = "";
    public string Kind { get; set; } = "";
}

public class TypingReply { public List<TypingPerson> Who { get; set; } = []; }

public sealed partial class Api
{
    public Task<TypingReply> Typing(object what) => Send<TypingReply>(HttpMethod.Post, "/typing", what);
}

/// <summary>
/// "Alex is typing...": others on Commsphere, near you or in your party, see that you're writing something they'll be able to read,
/// and you see it of them. Only that you're writing is sent, never a word of it. Blitz HUD shows it by its chat; without it, it's
/// drawn over the game's own.
/// </summary>
public static class Typing
{
    // [0] what you're typing in with Blitz HUD's chat, as "channel|name@world"; [1] what to show; [2] "1" while Blitz HUD shows it
    private const string Shared = "Blitz.Typing";
    private const float Earshot = 30;
    private static string[]? board;
    private static readonly Dictionary<string, (string Display, DateTime Until)> now = [];
    private static DateTime next, last, heard, chatTwo;
    private static bool busy;
    private static string sent = "";

    public static void Init()
    {
        try { board = Plugin.Pi.GetOrCreateData(Shared, () => new string[3]); board[1] = ""; }
        catch (Exception e) { Plugin.Log.Debug("Commsphere: typing: " + e.Message); }
        Plugin.Chat.ChatMessage += Heard;
        Plugin.Pi.UiBuilder.Draw += Draw;
    }

    public static void Dispose()
    {
        Plugin.Chat.ChatMessage -= Heard;
        Plugin.Pi.UiBuilder.Draw -= Draw;
        if (board == null) return;
        board[1] = "";
        board = null;
        try { Plugin.Pi.RelinquishData(Shared); } catch { }
    }

    /// <summary>Which people can read a channel, or "" for the ones it isn't said for.</summary>
    private static string Kind(int channel) => (XivChatType)channel switch
    {
        XivChatType.Say or XivChatType.Yell or XivChatType.Shout or XivChatType.CustomEmote or XivChatType.StandardEmote => "near",
        XivChatType.Party or XivChatType.CrossParty => "party",
        XivChatType.TellOutgoing or XivChatType.TellIncoming => "tell",
        _ => "",
    };

    /// <summary>What you're writing in: which people it's for, and who, if it's a tell.</summary>
    private static unsafe (string Kind, string To) Mine()
    {
        try
        {
            if (board is { Length: > 2 } b && b[2] == "1" && !string.IsNullOrEmpty(b[0]))
            {
                var at = b[0].IndexOf('|');
                return at > 0 && int.TryParse(b[0][..at], out var ch) ? (Kind(ch), b[0][(at + 1)..]) : default;
            }
            if (DateTime.UtcNow > chatTwo)
                try
                {
                    var s = Plugin.Pi.GetIpcSubscriber<(bool Visible, bool Focused, bool HasText, bool Typing, int Length, int Channel)>("ChatTwo.GetChatInputState").InvokeFunc();
                    // it doesn't say who a tell is to
                    if (s.Typing) return Kind(s.Channel) is "tell" ? default : (Kind(s.Channel), "");
                }
                catch { chatTwo = DateTime.UtcNow.AddMinutes(1); }      // it isn't there
            var a = (FFXIVClientStructs.FFXIV.Client.UI.AddonChatLog*)Plugin.Gui.GetAddonByName("ChatLog", 1).Address;
            if (a == null || a->TextInput == null || !BattleScreen.Typing) return default;
            var stage = FFXIVClientStructs.FFXIV.Component.GUI.AtkStage.Instance();
            var focus = stage == null ? null : stage->GetFocus();
            var mine = false;
            for (var n = focus; n != null && !mine; n = n->ParentNode) mine = n == (FFXIVClientStructs.FFXIV.Component.GUI.AtkResNode*)a->TextInput->OwnerNode;
            var text = mine ? a->TextInput->EvaluatedString.ToString() : "";
            if (text.Trim().Length == 0) return default;
            if (text[0] == '/') return Slash(text);
            var log = FFXIVClientStructs.FFXIV.Client.UI.Agent.AgentChatLog.Instance();
            if (log == null) return default;
            return (int)log->CurrentChannel switch
            {
                0 when log->TellPlayerName.ToString() is { Length: > 0 } who && Plugin.Dm.GetExcelSheet<Lumina.Excel.Sheets.World>().TryGetRow(log->TellWorldId, out var w) => ("tell", $"{who}@{w.Name.ExtractText()}"),
                1 or 4 or 5 => ("near", ""),
                2 => ("party", ""),
                _ => default,
            };
        }
        catch (Exception e) { Plugin.Log.Debug("Commsphere: typing: " + e.Message); return default; }
    }

    /// <summary>A line that starts with a command goes where the command says; most aren't said to anybody.</summary>
    public static (string Kind, string To) Slash(string text)
    {
        var at = text.IndexOf(' ');
        if (at < 0) return default;
        return text[..at].ToLowerInvariant() switch
        {
            "/s" or "/say" or "/y" or "/yell" or "/sh" or "/shout" or "/em" or "/emote" or "/me" => ("near", ""),
            "/p" or "/party" => ("party", ""),
            "/t" or "/tell" when Regex.Match(text[(at + 1)..], @"^(\S+ \S+@\w+) \S") is { Success: true } m => ("tell", m.Groups[1].Value),
            _ => default,
        };
    }

    public static void Tick()
    {
        if (board is not { Length: > 2 } b) return;
        var t = DateTime.UtcNow;
        foreach (var k in now.Where(x => x.Value.Until < t).Select(x => x.Key).ToList()) now.Remove(k);
        b[1] = Line(now.Values.Select(v => v.Display).ToList());
        if (!Plugin.Config.TypingLine) { now.Clear(); if (sent == "") return; }
        if (busy || Plugin.Session.Current is not { } c || string.IsNullOrEmpty(Plugin.Config.Token) || Plugin.Ot.LocalPlayer is not { } me) return;

        if (t > heard.AddMinutes(3)) toldLately = false;
        var mine = Plugin.Config.TypingLine ? Mine() : default;
        var state = mine.Kind is null or "" ? "" : mine.Kind + "|" + mine.To;
        var changed = state != sent;
        // at once when you start or stop, then often enough to keep it lit; otherwise how often you look depends on how lively it is
        if (t < last.AddSeconds(1.5) || !changed && t < next) return;
        var near = new List<object>();
        var party = new List<object>();
        foreach (var o in Plugin.Ot)
            if (near.Count < 24 && o is IPlayerCharacter p && p.GameObjectId != me.GameObjectId && Vector3.Distance(p.Position, me.Position) < Earshot) Add(near, p.Name.TextValue, p.HomeWorld.Value.Name.ExtractText());
        foreach (var m in UI.MainWindow.Together()) if (m.Name != me.Name.TextValue && !m.Off) Add(party, m.Name, m.World);
        next = t.AddSeconds(state != "" ? 4 : t < heard.AddMinutes(3) ? 3 : 8);
        // nobody on Commsphere around: there's nobody to tell and nobody to ask about
        if (near.Count + party.Count == 0 && !(state.StartsWith("tell") || t < heard.AddMinutes(3) && toldLately) && sent == "") return;
        var stopped = state == "" && sent != "";
        (busy, last, sent) = (true, t, state);
        object? to = mine.Kind == "tell" && mine.To?.IndexOf('@') is > 0 and var at ? new { name = mine.To[..at], world = mine.To[(at + 1)..] } : null;
        var ask = new { characterId = c.Id, kind = mine.Kind ?? "", to, stopped, near, party };
        Task.Run(async () =>
        {
            TypingReply? r = null;
            try { r = await Plugin.Api.Typing(ask); }
            catch (Exception e) { Plugin.Log.Debug("Commsphere: typing: " + e.Message); }
            await Plugin.Framework.RunOnFrameworkThread(() =>
            {
                busy = false;
                if (r == null) { next = DateTime.UtcNow.AddSeconds(60); return; }      // an older server, or none: don't keep on
                var still = r.Who.Where(w => !Plugin.Config.Ignored.Contains(Configuration.Key(w.Name, w.World))).ToDictionary(w => $"{w.Name}@{w.World}", w => w);
                foreach (var k in now.Keys.Where(k => !still.ContainsKey(k)).ToList()) now.Remove(k);
                foreach (var (k, w) in still)
                    if (!(quiet.TryGetValue(k, out var q) && DateTime.UtcNow < q)) now[k] = (Shown(w), DateTime.UtcNow.AddSeconds(9));
            });
        });
        void Add(List<object> list, string name, string world)
        {
            if (Plugin.Cache.GetGentle(name, world)?.Found == true && !Plugin.Config.Ignored.Contains(Configuration.Key(name, world))) list.Add(new { name, world });
        }
    }

    // somebody whose line has just arrived isn't typing it any more, whatever the server still says
    private static readonly Dictionary<string, DateTime> quiet = [];
    private static bool toldLately;

    private static void Heard(Dalamud.Game.Chat.IHandleableChatMessage m)
    {
        try
        {
            var kind = Kind((int)m.LogKind);
            if (kind == "") return;
            heard = DateTime.UtcNow;
            if (kind == "tell") toldLately = true;
            if (now.Count == 0) return;
            var p = m.Sender.Payloads.OfType<Dalamud.Game.Text.SeStringHandling.Payloads.PlayerPayload>().FirstOrDefault();
            if (p == null) return;
            var key = $"{p.PlayerName}@{p.World.Value.Name.ExtractText()}";
            if (now.Remove(key)) quiet[key] = DateTime.UtcNow.AddSeconds(4);
        }
        catch { }
    }

    /// <summary>By the name chat shows them under.</summary>
    private static string Shown(TypingPerson w) =>
        Plugin.Config.ChatNames && Plugin.Cache.GetGentle(w.Name, w.World) is { Found: true, Card: { } card } ? card.DisplayName(w.Name) : w.Name;

    public static string Line(List<string> who) => who.Count switch
    {
        0 => "",
        1 => $"{who[0]} is typing...",
        2 => $"{who[0]} and {who[1]} are typing...",
        3 => $"{who[0]}, {who[1]} and {who[2]} are typing...",
        _ => "Several people are typing...",
    };

    private static unsafe void Draw()
    {
        if (board is not { Length: > 2 } b || b[2] == "1" || string.IsNullOrEmpty(b[1]) || CombatStage.Busy) return;
        try
        {
            var a = (FFXIVClientStructs.FFXIV.Component.GUI.AtkUnitBase*)Plugin.Gui.GetAddonByName("ChatLog", 1).Address;
            if (a == null || !a->IsVisible || a->RootNode == null || Plugin.Gui.GameUiHidden) return;
            var size = Math.Clamp(17f * a->Scale, 13, 30);
            var at = ImGui.GetMainViewport().Pos + new Vector2(a->X + 10 * a->Scale, a->Y - size - 3);
            var dl = ImGui.GetBackgroundDrawList();
            var text = Disguise.Of(b[1]);
            foreach (var o in new[] { new Vector2(-1, 0), new Vector2(1, 0), new Vector2(0, -1), new Vector2(0, 1.4f) }) dl.AddText(ImGui.GetFont(), size, at + o, 0xE0140805, text);
            dl.AddText(ImGui.GetFont(), size, at, 0xFFFFE7C8, text);
        }
        catch { }
    }
}
