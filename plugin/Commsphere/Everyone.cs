using System.Text.Json;
using Dalamud.Game.Addon.Lifecycle;
using Dalamud.Game.Addon.Lifecycle.AddonArgTypes;
using Dalamud.Game.ClientState.Objects.SubKinds;
using Dalamud.Game.Text.SeStringHandling;
using Dalamud.Game.Text.SeStringHandling.Payloads;
using FFXIVClientStructs.FFXIV.Client.UI.Info;
using FFXIVClientStructs.FFXIV.Component.GUI;

namespace Commsphere;

/// <summary>
/// Everybody you could see the name of, so all of them can be hidden while you record. Only kept while the game's running, and
/// only here: it's never saved or sent.
/// </summary>
public static class Everyone
{
    private sealed class One { public readonly HashSet<string> Names = []; public int N; public bool Near, Group; }
    private static readonly object Gate = new();
    private static readonly Dictionary<string, One> known = new(StringComparer.OrdinalIgnoreCase);      // by "Name@World"
    private static int people, groups;
    private static bool changed = true;
    private const int Most = 6000;

    // words that are names often enough to hide, and in the way too often on their own. Whole names with them in still go
    private static readonly HashSet<string> Common = new(("The And Von Van Der Del For Dark Light White Black Red Blue Green Gold Golden Silver Grey Gray Storm Star Stars Moon Sun Night Day Fire Ice Wind Water Earth Stone Rose Lily Flower Flowers Rain Snow Winter Summer Spring Autumn "
        + "Battle Quest Quests Party Journal Home Items Item Settings Help Close Back Done Cancel Leave Join Start Stop Play Edit Save Delete Open Next Name World Zone Event Events Team Teams Free Company Member Members Player Players Hunter Knight Mage Dragon Wolf Fox Cat Raven King Queen Prince Princess Lord Lady "
        + "Love Hope Faith Grace Joy True Little Big Old New Good Bad One Two Three All Some None You Your They Them This That With From Into Over Under After Before North South East West Sea Sky River Lake Hill Wood Woods Field Heart Soul Spirit Shadow Blade Sword Shield Bow Attack Magic Skill Skills Special Use Hero Potion Ether Elixir").Split(' '), StringComparer.OrdinalIgnoreCase);

    public static bool On => Plugin.Config.Combat.HideEveryone;

    /// <param name="near">Somebody you're with or talking to: their first name on its own is hidden as well.</param>
    public static void Add(string? name, string? world, bool near = false, bool group = false, string? shown = null)
    {
        name = name?.Trim() ?? "";
        if (name.Length < 3 || name.Length > 60) return;
        lock (Gate)
        {
            var key = $"{name}@{world?.Trim()}";
            if (!known.TryGetValue(key, out var o))
            {
                if (known.Count >= Most) return;
                known[key] = o = new One { Group = group };
                o.N = group ? ++groups : ++people;
                changed = true;
            }
            if (o.Names.Add(name)) changed = true;
            if (shown?.Trim() is { Length: > 2 and < 60 } s && o.Names.Add(s)) changed = true;
            if (near && !o.Near) o.Near = changed = true;
        }
    }

    /// <summary>What's changed since you last asked, as lines for NameSwap. Null when nothing has.</summary>
    public static bool Changed { get { lock (Gate) return changed; } }

    public static List<string> Lines()
    {
        var list = new List<string>();
        lock (Gate)
        {
            changed = false;
            foreach (var o in known.Values.OrderByDescending(o => o.Near).ThenBy(o => o.N))
            {
                var show = o.Group ? $"Group {o.N}" : $"Player {o.N}";
                foreach (var n in o.Names)
                {
                    list.Add($"{n}\t{show}");
                    if (o.Group) continue;
                    var bits = n.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                    if (bits.Length == 2)
                    {
                        // however the game's been told to shorten them
                        list.Add($"{bits[0]} {bits[1][0]}\t{show}");
                        list.Add($"{bits[0][0]}. {bits[1]}\t{show}");
                        list.Add($"{bits[0][0]}. {bits[1][0]}\t{show}");
                    }
                    if (o.Near) foreach (var b in bits.Where(b => b.Length > 2 && !Common.Contains(b))) list.Add($"{b}\t{show}");
                }
            }
        }
        return list;
    }

    // ---------- where they come from ----------

    private static readonly Dictionary<uint, string> worldNames = [];
    private static string WorldOf(uint id)
    {
        if (worldNames.TryGetValue(id, out var had)) return had;
        return worldNames[id] = Plugin.Dm.GetExcelSheet<Lumina.Excel.Sheets.World>().TryGetRow(id, out var w) ? w.Name.ExtractText() : "";
    }
    public static IEnumerable<string> Worlds => Plugin.Dm.GetExcelSheet<Lumina.Excel.Sheets.World>().Where(w => w.IsPublic).Select(w => w.Name.ExtractText());

    /// <summary>Once a second while everyone's hidden: whoever's around, whoever you're with, and the game's own lists of people.</summary>
    public static unsafe void Look()
    {
        var me = Plugin.Ot.LocalPlayer?.GameObjectId ?? 0;
        foreach (var m in UI.MainWindow.Together().Skip(1)) Add(m.Name, m.World, true);
        var target = Plugin.Tm.Target?.GameObjectId ?? 0;
        foreach (var p in Plugin.Ot.OfType<IPlayerCharacter>()) if (p.GameObjectId != me) Add(p.Name.TextValue, WorldOf(p.HomeWorld.RowId), p.GameObjectId == target);
        try
        {
            People((InfoProxyCommonList*)InfoProxyFriendList.Instance());
            People((InfoProxyCommonList*)InfoProxyFreeCompanyMember.Instance());
            People((InfoProxyCommonList*)InfoProxyLinkshellMember.Instance());
            People((InfoProxyCommonList*)InfoProxyCrossWorldLinkshellMember.Instance());
            People((InfoProxyCommonList*)InfoProxyPartyMember.Instance());
            People((InfoProxyCommonList*)InfoProxySearch.Instance());
            var fc = InfoProxyFreeCompany.Instance();
            if (fc != null && fc->Id != 0) { Add(fc->NameString, "", group: true); Add(fc->MasterString, WorldOf(fc->HomeWorldId)); }
            var x = InfoProxyCrossRealm.Instance();
            if (x != null && InfoProxyCrossRealm.IsCrossRealmParty())
                for (var g = 0; g < Math.Min((int)x->GroupCount, 6); g++)
                    for (uint i = 0; i < InfoProxyCrossRealm.GetGroupMemberCount(g); i++)
                        if (InfoProxyCrossRealm.GetGroupMember(i, g) is var m && m != null) Mine(m->NameString, (uint)(ushort)m->HomeWorld, true);
        }
        catch (Exception e) { Plugin.Log.Debug("Commsphere names: " + e.Message); }
    }

    private static unsafe void People(InfoProxyCommonList* l)
    {
        if (l == null) return;
        foreach (ref readonly var c in l->CharDataSpan)
        {
            if (c.HomeWorld == 0) continue;
            Mine(c.NameString, c.HomeWorld);
        }
    }

    /// <summary>Your own is hidden as yours, not as one of everybody's.</summary>
    private static void Mine(string name, uint world, bool near = false)
    {
        if (Plugin.Ot.LocalPlayer is { } me && me.Name.TextValue == name && me.HomeWorld.RowId == world) return;
        Add(name, WorldOf(world), near);
    }

    /// <summary>A line of chat: whoever it's linked to. It's noted whether or not anything's hidden, so what's already up can be.</summary>
    public static void Heard(params SeString[] lines)
    {
        foreach (var s in lines)
            foreach (var p in s.Payloads)
                if (p is PlayerPayload pp) Mine(pp.PlayerName, pp.World.RowId, true);
    }

    /// <summary>Whatever the server's sent: anybody in it with a world is somebody, whichever page they turn up on.</summary>
    public static void Read(string json)
    {
        if (json.Length < 20 || !json.Contains("orld\"")) return;
        try { using var d = JsonDocument.Parse(json); Walk(d.RootElement, 0); }
        catch (Exception e) { Plugin.Log.Debug("Commsphere names: " + e.Message); }
    }

    private static readonly (string Name, string World)[] Pairs = [("name", "homeWorld"), ("name", "world"), ("maker", "makerWorld"), ("from", "fromWorld"), ("to", "toWorld"), ("owner", "ownerWorld")];

    private static void Walk(JsonElement e, int deep)
    {
        if (deep > 12) return;
        if (e.ValueKind == JsonValueKind.Array) { foreach (var x in e.EnumerateArray()) Walk(x, deep + 1); return; }
        if (e.ValueKind != JsonValueKind.Object) return;
        string? S(string k, JsonElement? of = null) => (of ?? e).TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.String && v.GetString() is { Length: > 0 } s ? s : null;
        foreach (var (n, w) in Pairs)
            if (S(n) is { } name && S(w) is { } world)
            {
                // a team, a venue or an FC has people in it or a tag; a person has neither
                var group = n == "name" && (e.TryGetProperty("roster", out _) || e.TryGetProperty("tag", out _) || e.TryGetProperty("crest", out _));
                // a place, or a thing somebody named
                if (!group && (!name.Contains(' ') || w == "world" && e.TryGetProperty("zone", out _) && !e.TryGetProperty("display", out _))) continue;
                string? shown = n == "name" ? S("display") : null;
                if (shown == null && e.TryGetProperty("card", out var card) && card.ValueKind == JsonValueKind.Object && card.TryGetProperty("characteristics", out var c) && c.ValueKind == JsonValueKind.Object) shown = $"{S("first", c)} {S("last", c)}".Trim();
                if (n != "name" || !IsMe(name, world)) Add(name, world, group: group, shown: shown);
                if (n == "name") break;
            }
        if (S("teamName") is { } team) Add(team, "", group: true);
        foreach (var p in e.EnumerateObject()) if (p.Value.ValueKind is JsonValueKind.Array or JsonValueKind.Object) Walk(p.Value, deep + 1);
    }

    private static bool IsMe(string name, string world) => Plugin.Session?.Me?.Characters.Any(c => c.Name == name && c.World == world) == true;

    // ---------- the game's own windows ----------

    // where it writes people's names. The chat isn't here: that's changed as each line comes in, or as Blitz HUD draws it
    private static readonly string[] Windows =
    [
        "_TargetInfo", "_TargetInfoMainTarget", "_FocusTargetInfo", "_PartyList", "_AllianceList1", "_AllianceList2", "_EnemyList", "_CastBar",
        "Social", "SocialList", "PartyMemberList", "FriendList", "BlackList", "MuteList", "LinkShell", "CrossWorldLinkshell", "SocialDetail", "ContactList", "ContentMemberList",
        "FreeCompany", "FreeCompanyMember", "FreeCompanyInfo", "FreeCompanyStatus", "FreeCompanyTopics", "FreeCompanyProfile", "FreeCompanyActivity",
        "LookingForGroup", "LookingForGroupDetail", "LookingForGroupCondition", "CharacterInspect", "CharaCard", "Character", "CharacterProfile", "SearchComment",
        "HousingSignBoard", "HousingGuestBook", "ItemDetail", "ContextMenu", "SelectYesno", "Trade", "LetterList", "LetterViewer", "ReadyCheck", "NotificationReadyCheck", "BannerParty", "BannerMIP", "VoteMvp", "VoteKick", "PvPTeam", "PvPTeamMember", "Emote", "_TextError", "_WideText", "MiniTalk", "_MiniTalk",
    ];

    public static void Init()
    {
        try { Plugin.Life.RegisterListener(AddonEvent.PreDraw, Windows, Draw); }
        catch (Exception e) { Plugin.Log.Debug("Commsphere names: " + e.Message); }
    }

    public static void Dispose() { try { Plugin.Life.UnregisterListener(Draw); } catch { } }

    private static unsafe void Draw(AddonEvent when, AddonArgs args)
    {
        if (!On || !Disguise.On) return;
        try
        {
            var a = (AtkUnitBase*)args.Addon.Address;
            if (a == null || !a->IsVisible) return;
            Nodes(&a->UldManager, 0);
        }
        catch (Exception e) { Plugin.Log.Debug("Commsphere names: " + e.Message); }
    }

    private static unsafe void Nodes(AtkUldManager* m, int deep)
    {
        if (m == null || m->NodeList == null || deep > 6) return;
        for (var i = 0; i < m->NodeListCount; i++)
        {
            var n = m->NodeList[i];
            if (n == null || !n->IsVisible()) continue;
            if (n->Type == NodeType.Text)
            {
                var t = (AtkTextNode*)n;
                if (t->NodeText.Length is < 3 or > 400) continue;
                var s = t->NodeText.ToString();
                var r = Disguise.World(s) ? "" : Tag(Disguise.Of(s));
                if (r != s) t->SetText(r);
            }
            else if ((ushort)n->Type >= 1000)
            {
                var c = ((AtkComponentNode*)n)->Component;
                // never what you're typing into
                if (c == null || c->GetComponentType() is ComponentType.TextInput or ComponentType.NumericInput) continue;
                Nodes(&c->UldManager, deep + 1);
            }
        }
    }

    /// <summary>A Free Company's tag, which the game puts in these: \u00ABTAG\u00BB.</summary>
    private static string Tag(string s)
    {
        var a = s.IndexOf('\u00AB');
        var b = a < 0 ? -1 : s.IndexOf('\u00BB', a);
        return b > a && b - a < 8 ? (s[..a].TrimEnd() + s[(b + 1)..]).Trim() : s;
    }
}
