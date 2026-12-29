using System.Text.RegularExpressions;
using Dalamud.Game.Chat;
using Dalamud.Game.Text;
using Dalamud.Game.Text.SeStringHandling;
using Dalamud.Game.Text.SeStringHandling.Payloads;
using Lumina.Excel.Sheets;

namespace Commsphere;

/// <summary>
/// Chat, the TRP3 way: Commsphere players show under their profile name in its colour; *emote* and ((OOC))
/// text inside a line get their own colours; NPC lines sent with the NPC speech tool show as the NPC talking.
/// Only how chat looks on this PC changes. Nothing extra is sent.
/// </summary>
public static class ChatNames
{
    private static readonly HashSet<XivChatType> Spoken =
    [
        XivChatType.Say, XivChatType.Shout, XivChatType.Yell, XivChatType.Party, XivChatType.CrossParty, XivChatType.Alliance,
        XivChatType.TellIncoming, XivChatType.TellOutgoing, XivChatType.FreeCompany, XivChatType.NoviceNetwork,
        XivChatType.Ls1, XivChatType.Ls2, XivChatType.Ls3, XivChatType.Ls4, XivChatType.Ls5, XivChatType.Ls6, XivChatType.Ls7, XivChatType.Ls8,
        XivChatType.CrossLinkShell1, XivChatType.CrossLinkShell2, XivChatType.CrossLinkShell3, XivChatType.CrossLinkShell4,
        XivChatType.CrossLinkShell5, XivChatType.CrossLinkShell6, XivChatType.CrossLinkShell7, XivChatType.CrossLinkShell8,
    ];

    /// <summary>How NPC lines start, so Commsphere can show them as the NPC talking.</summary>
    public const string NpcMark = "| ";

    private static readonly Regex Marked = new(@"(\*[^*\n]{1,300}\*)|(\(\([^\n]{1,300}?\)\))", RegexOptions.Compiled);

    public static void Init() => Plugin.Chat.ChatMessage += OnChat;

    public static void Dispose() => Plugin.Chat.ChatMessage -= OnChat;

    private static void OnChat(IHandleableChatMessage m)
    {
        try { Everyone.Heard(m.Sender, m.Message); if (Everyone.On && Everyone.Changed) Disguise.Tick(true); } catch (Exception e) { Plugin.Log.Debug("Commsphere names: " + e.Message); }
        Named(m);
        if (!Disguise.Chat) return;
        try
        {
            SeString who = m.Sender, said = m.Message;
            if (Disguise.Of(who) is var a && !ReferenceEquals(a, who)) m.Sender = a;
            if (Disguise.Of(said) is var b && !ReferenceEquals(b, said)) m.Message = b;
        }
        catch (Exception e) { Plugin.Log.Debug("Commsphere chat: " + e.Message); }
    }

    private static void Named(IHandleableChatMessage m)
    {
        var cfg = Plugin.Config;
        var kind = m.LogKind;
        try
        {
            // the scene log, and item / profile links (both work whatever the name settings are)
            Scenes.OnChat(kind, m.Sender.TextValue, m.Message.TextValue);
            Scenes.OnRoll(kind, m.Sender.TextValue, m.Message.TextValue);
            Story.Record(kind, m.Sender.TextValue, m.Message.TextValue);
            Cues.Heard(kind, m.Sender.TextValue, m.Message.TextValue);
            CombatStage.OnChat(kind, m.Sender.TextValue, m.Message.TextValue);
            if (cfg.ChatLinks && ChatLinks.Has(m.Message.TextValue))
                m.Message = ChatLinks.Rewrite(m.Message);
        }
        catch (Exception e)
        {
            Plugin.Log.Debug("Commsphere chat links: " + e.Message);
        }
        if (!cfg.ChatNames && !cfg.ChatColours)
            return;
        var spoken = Spoken.Contains(kind);
        if (!spoken && kind != XivChatType.CustomEmote && kind != XivChatType.StandardEmote)
            return;
        try
        {
            var (name, world) = WhoSent(m.Sender, kind == XivChatType.StandardEmote ? m.Message : null);
            var card = name == null ? null : CardFor(name, world!);

            // NPC lines (from the NPC speech tool): drop the player's name, colour the NPC's
            // (the game may put a space before emote text, so leading spaces don't count)
            if (kind == XivChatType.CustomEmote && cfg.ChatNames && m.Message.TextValue.TrimStart().StartsWith(NpcMark.TrimEnd()))
            {
                m.Sender = new SeString(new List<Payload>());
                m.Message = Npc(m.Message);
                return;
            }

            if (cfg.ChatNames && card != null && name != null)
            {
                var rp = card.DisplayName(name);
                var colour = ColourKey(card.Characteristics.NameColor);
                if (kind == XivChatType.StandardEmote)
                    m.Message = Rename(m.Message, name, rp, colour, firstOnly: true);   // "Alex Ward waves." has the name in the text
                else
                    m.Sender = Rename(m.Sender, name, rp, colour, firstOnly: true);
            }

            if (cfg.ChatColours && (spoken || kind == XivChatType.CustomEmote))
                m.Message = Colour(m.Message);
        }
        catch (Exception e)
        {
            Plugin.Log.Debug("Commsphere chat: " + e.Message);
        }
    }

    /// <summary>The sender's name and home world, from the name link, or you for your own lines.</summary>
    private static (string? Name, string? World) WhoSent(SeString sender, SeString? standardEmote)
    {
        var p = sender.Payloads.OfType<PlayerPayload>().FirstOrDefault() ?? standardEmote?.Payloads.OfType<PlayerPayload>().FirstOrDefault();
        if (p != null)
        {
            var w = "";
            try { w = p.World.Value.Name.ExtractText(); } catch { }
            return (p.PlayerName, w);
        }
        // your own lines carry no name link
        var me = Plugin.Ot.LocalPlayer;
        if (me == null) return (null, null);
        var myName = me.Name.TextValue;
        var text = (standardEmote ?? sender).TextValue;
        if (text.Contains(myName))
        {
            try { return (myName, me.HomeWorld.Value.Name.ExtractText()); } catch { }
        }
        return (null, null);
    }

    private static Card? CardFor(string name, string world)
    {
        var me = Plugin.Ot.LocalPlayer;
        if (me != null && me.Name.TextValue == name)
        {
            var c = Plugin.Session.Current;
            return c == null ? null : Plugin.Session.CardById(c.ActiveCard);
        }
        if (Plugin.Config.Ignored.Contains(Configuration.Key(name, world)))
            return null;
        var p = Plugin.Cache.GetGentle(name, world);
        return p is { Found: true } ? p.Card : null;
    }

    /// <summary>Swap the player's name for their RP name in its colour, keeping every link and icon around it.</summary>
    private static SeString Rename(SeString s, string name, string rp, ushort colour, bool firstOnly)
    {
        var outp = new List<Payload>();
        var done = false;
        foreach (var p in s.Payloads)
        {
            if (done && firstOnly || p is not TextPayload t || t.Text == null || !t.Text.Contains(name))
            {
                outp.Add(p);
                continue;
            }
            var i = t.Text.IndexOf(name, StringComparison.Ordinal);
            if (i > 0) outp.Add(new TextPayload(t.Text[..i]));
            if (colour != 0) outp.Add(new UIForegroundPayload(colour));
            outp.Add(new TextPayload(rp));
            if (colour != 0) outp.Add(UIForegroundPayload.UIForegroundOff);
            var rest = t.Text[(i + name.Length)..];
            if (rest != "") outp.Add(new TextPayload(rest));
            done = true;
        }
        return new SeString(outp);
    }

    /// <summary>Colour *emotes* and ((OOC)) inside a line. Only plain text is touched; links and icons stay.</summary>
    private static SeString Colour(SeString s)
    {
        var cfg = Plugin.Config;
        var emote = ColourKey(cfg.ChatEmoteColour);
        var ooc = ColourKey(cfg.ChatOocColour);
        var outp = new List<Payload>();
        var changed = false;
        foreach (var p in s.Payloads)
        {
            if (p is not TextPayload t || t.Text == null || !Marked.IsMatch(t.Text))
            {
                outp.Add(p);
                continue;
            }
            changed = true;
            var last = 0;
            foreach (Match mt in Marked.Matches(t.Text))
            {
                if (mt.Index > last) outp.Add(new TextPayload(t.Text[last..mt.Index]));
                var key = mt.Groups[1].Success ? emote : ooc;
                if (key != 0) outp.Add(new UIForegroundPayload(key));
                outp.Add(new TextPayload(mt.Value));
                if (key != 0) outp.Add(UIForegroundPayload.UIForegroundOff);
                last = mt.Index + mt.Length;
            }
            if (last < t.Text.Length) outp.Add(new TextPayload(t.Text[last..]));
        }
        return changed ? new SeString(outp) : s;
    }

    /// <summary>"| Guard says: Halt!" becomes "Guard says: Halt!" with the NPC's name coloured.</summary>
    private static SeString Npc(SeString s)
    {
        var text = s.TextValue.TrimStart();
        text = text[NpcMark.TrimEnd().Length..].TrimStart();
        var colour = ColourKey(Plugin.Config.ChatNpcColour);
        var verb = Regex.Match(text, @"^(.{1,40}?) (says|yells|whispers|asks|exclaims|shouts|murmurs)\b");
        var outp = new List<Payload>();
        if (verb.Success)
        {
            if (colour != 0) outp.Add(new UIForegroundPayload(colour));
            outp.Add(new TextPayload(verb.Groups[1].Value));
            if (colour != 0) outp.Add(UIForegroundPayload.UIForegroundOff);
            outp.Add(new TextPayload(text[verb.Groups[1].Length..]));
        }
        else
            outp.Add(new TextPayload(text));
        return new SeString(outp);
    }

    // ---- colours: chat can only use the game's own colour list, so pick the closest one ----

    private static readonly Dictionary<string, ushort> Keys = new();
    private static List<(ushort Id, int R, int G, int B)>? palette;

    public static ushort ColourKey(string? hex)
    {
        hex = (hex ?? "").Trim().TrimStart('#');
        if (hex.Length != 6 || !int.TryParse(hex, System.Globalization.NumberStyles.HexNumber, null, out var rgb))
            return 0;
        lock (Keys)
        {
            if (Keys.TryGetValue(hex, out var k)) return k;
            palette ??= Palette();
            int r = (rgb >> 16) & 255, g = (rgb >> 8) & 255, b = rgb & 255;
            var best = palette.OrderBy(p => (p.R - r) * (p.R - r) * 3 + (p.G - g) * (p.G - g) * 4 + (p.B - b) * (p.B - b) * 2).FirstOrDefault();
            Keys[hex] = best.Id;
            return best.Id;
        }
    }

    private static List<(ushort, int, int, int)> Palette()
    {
        var list = new List<(ushort, int, int, int)>();
        try
        {
            foreach (var c in Plugin.Dm.GetExcelSheet<UIColor>())
            {
                if (c.RowId == 0 || c.RowId > ushort.MaxValue) continue;
                var v = c.Dark;   // 0xRRGGBBAA
                if ((v & 0xFF) < 0x80) continue;   // skip see-through entries
                list.Add(((ushort)c.RowId, (int)(v >> 24) & 255, (int)(v >> 16) & 255, (int)(v >> 8) & 255));
            }
        }
        catch (Exception e)
        {
            Plugin.Log.Warning(e, "Commsphere: couldn't read the game's colour list");
        }
        return list;
    }
}
