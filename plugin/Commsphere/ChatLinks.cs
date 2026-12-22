using System.Text.RegularExpressions;
using Dalamud.Game.Text.SeStringHandling;
using Dalamud.Game.Text.SeStringHandling.Payloads;

namespace Commsphere;

/// <summary>
/// Links in chat, the TRP3 way. "Link in chat" copies a short tag to paste into any chat line:
/// [Healing Drop|IT-abc123] for an item, [Alex Ward|@Alex Ward@Mateus] for a profile. Everyone sees the
/// text; Commsphere players see a gold [Healing Drop] they can click to look at the item or open the profile.
/// </summary>
public static class ChatLinks
{
    private static readonly Regex Tag = new(@"\[([^\[\]|]{1,60})\|(IT-[A-Za-z0-9]{6,20}|@[A-Za-z' \-]{3,40}@[A-Za-z]{3,20})\]", RegexOptions.Compiled);
    private static readonly Dictionary<string, DalamudLinkPayload> links = new();
    private static readonly Dictionary<uint, string> targets = new();
    private static uint nextId = 7100;

    public static string ItemTag(WsItem it) => $"[{Clean(it.Name)}|{it.Id}]";
    public static string ProfileTag(string display, string name, string world) => $"[{Clean(display)}|@{name}@{world}]";
    private static string Clean(string s) => s.Replace("[", "(").Replace("]", ")").Replace("|", "/").Trim();

    public static bool Has(string text) => text.Contains('|') && Tag.IsMatch(text);

    private static DalamudLinkPayload LinkFor(string target)
    {
        if (links.TryGetValue(target, out var l)) return l;
        var id = nextId++;
        targets[id] = target;
        l = Plugin.Chat.AddChatLinkHandler(id, (cmd, _) => Open(cmd));
        links[target] = l;
        return l;
    }

    private static void Open(uint cmd)
    {
        if (!targets.TryGetValue(cmd, out var t)) return;
        if (t.StartsWith('!')) { Plugin.Main.OpenNews(t[1..]); return; }
        if (t.StartsWith('@'))
        {
            var parts = t[1..].Split('@');
            if (parts.Length == 2) Plugin.Main.ShowPlayer(parts[0], parts[1]);
            return;
        }
        Plugin.ItemView.ShowById(t);
    }

    /// <summary>A line of our own in chat, ending in something gold to click: "groups" or "bonds", what's waiting for you there.</summary>
    public static void Say(string text, string label, string where) =>
        Plugin.Chat.Print(new Dalamud.Game.Text.XivChatEntry
        {
            Type = Dalamud.Game.Text.XivChatType.Echo,
            Message = new SeString(new List<Payload>
            {
                new TextPayload($"[Commsphere] {text} "),
                LinkFor("!" + where), new UIForegroundPayload(500), new TextPayload($"[{label}]"), UIForegroundPayload.UIForegroundOff, RawPayload.LinkTerminator,
            }),
        });

    /// <summary>Turn tags in a chat line into gold clickable names.</summary>
    public static SeString Rewrite(SeString msg)
    {
        var outp = new List<Payload>();
        var changed = false;
        foreach (var p in msg.Payloads)
        {
            if (p is not TextPayload tp || tp.Text is not { } text || !Tag.IsMatch(text)) { outp.Add(p); continue; }
            var last = 0;
            foreach (Match m in Tag.Matches(text))
            {
                if (m.Index > last) outp.Add(new TextPayload(text[last..m.Index]));
                outp.Add(LinkFor(m.Groups[2].Value));
                outp.Add(new UIForegroundPayload(500));
                outp.Add(new TextPayload($"[{m.Groups[1].Value}]"));
                outp.Add(UIForegroundPayload.UIForegroundOff);
                outp.Add(RawPayload.LinkTerminator);
                last = m.Index + m.Length;
                changed = true;
            }
            if (last < text.Length) outp.Add(new TextPayload(text[last..]));
        }
        return changed ? new SeString(outp) : msg;
    }

    public static void Dispose()
    {
        foreach (var id in targets.Keys)
        {
            try { Plugin.Chat.RemoveChatLinkHandler(id); } catch { /* gone already */ }
        }
        links.Clear();
        targets.Clear();
    }
}
