using Dalamud.Game.ClientState.Conditions;
using Dalamud.Game.ClientState.Objects.SubKinds;
using FFXIVClientStructs.FFXIV.Client.UI.Agent;
using FFXIVClientStructs.FFXIV.Client.UI.Info;
using GameObject = FFXIVClientStructs.FFXIV.Client.Game.Object.GameObject;

namespace Commsphere.UI;

/// <summary>
/// The game's own options for a player (plate, tell, party invite...), for the right-click menu. Only the ones that
/// make sense right now: no invite for someone who's in your party already, no friend request to a friend, and nothing
/// that needs them near you when they aren't. "More game options" opens the game's own menu for the rest.
/// </summary>
public static unsafe class GameMenu
{
    public static List<MainWindow.MenuItem> For(string name, string world)
    {
        var list = new List<MainWindow.MenuItem>();
        try { Build(list, name, world); }
        catch (Exception e) { Plugin.Log.Error(e, "Commsphere: game options"); }
        return list;
    }

    /// <summary>Points your chat line at them, like the game's own Send Tell.</summary>
    public static void Tell(string name, string world) => Run("Send Tell", () => RpTag.Send($"/tell {name}@{world}"));

    private static (string Who, DateTime At, List<MainWindow.MenuItem> Items) last;

    /// <summary>One of the options for the party page's menu, or null when it doesn't apply. Looked up once a second, as that page draws all the time.</summary>
    public static MainWindow.MenuItem? One(string name, string world, string label)
    {
        var key = $"{name}@{world}";
        if (last.Who != key || (DateTime.UtcNow - last.At).TotalSeconds > 1) last = (key, DateTime.UtcNow, For(name, world));
        foreach (var i in last.Items) if (i.Label == label) return i;
        return null;
    }

    private static void Build(List<MainWindow.MenuItem> list, string name, string world)
    {
        if (Plugin.Ot.LocalPlayer is not IPlayerCharacter me || name == "" || world == "") return;
        if (me.Name.TextValue == name && me.HomeWorld.Value.Name.ExtractText() == world) return;
        var home = (ushort)Plugin.Dm.GetExcelSheet<Lumina.Excel.Sheets.World>().FirstOrDefault(w => w.Name.ExtractText() == world).RowId;
        if (home == 0) return;
        var here = (ushort)me.CurrentWorld.RowId;

        var near = Find(name, home);
        ulong cid = near != null ? ((FFXIVClientStructs.FFXIV.Client.Game.Character.Character*)near.Address)->ContentId : 0;

        // on your friend list?
        var (friend, asked, online, away) = (false, false, false, false);
        var friends = InfoProxyFriendList.Instance();
        if (friends != null)
            foreach (ref readonly var f in friends->CharDataSpan)
            {
                if (f.HomeWorld != home || f.NameString != name) continue;
                asked = f.State.HasFlag(InfoProxyCommonList.CharacterData.OnlineStatus.WaitingForFriendListApproval);   // a request is out already
                friend = !asked;
                online = f.State != InfoProxyCommonList.CharacterData.OnlineStatus.Offline && !f.State.HasFlag(InfoProxyCommonList.CharacterData.OnlineStatus.OfflineExd);
                away = f.CurrentWorld != here;
                if (cid == 0) cid = f.ContentId;
                break;
            }

        var (inParty, partySize, leader, partyCid) = Party(name, home, me.EntityId);
        if (cid == 0) cid = partyCid;
        var id = cid;
        var gap = true;
        void Add(string label, Action act) { list.Add(new MainWindow.MenuItem(label, () => Run(label, act), Gap: gap)); gap = false; }

        if (near != null) Add("Target", () => { if (Find(name, home) is { } o) Plugin.Tm.Target = o; });
        if (near != null || id != 0)
            Add("View Adventurer Plate", () =>
            {
                if (Find(name, home) is { } o) AgentCharaCard.Instance()->OpenCharaCard((GameObject*)o.Address);
                else if (id != 0) AgentCharaCard.Instance()->OpenCharaCard(id);
            });
        if (friend)
            Add("View Search Info", () =>
            {
                foreach (ref readonly var f in InfoProxyFriendList.Instance()->CharDataSpan)
                    if (f.HomeWorld == home && f.NameString == name)
                    {
                        fixed (InfoProxyCommonList.CharacterData* p = &f) AgentDetail.Instance()->OpenForCharacterData(p);
                        return;
                    }
            });
        if (near != null) Add("Examine", () => { if (Find(name, home) is { } o) AgentInspect.Instance()->ExamineCharacter(o.EntityId); });
        Add("Send Tell", () => RpTag.Send($"/tell {name}@{world}"));

        var duty = Plugin.Cond[ConditionFlag.BoundByDuty] || Plugin.Cond[ConditionFlag.BoundByDuty56] || Plugin.Cond[ConditionFlag.BoundByDuty95];
        var room = !duty && !inParty && partySize < 8 && (partySize == 0 || leader);
        if (room && (near != null || friend && online && !away || !friend && home == here))
            Add("Invite to Party", () => InfoProxyPartyInvite.Instance()->InviteToParty(id, name, home));
        else if (room && friend && online && id != 0)
            Add("Invite to Party", () => InfoProxyPartyInvite.Instance()->InviteToPartyContentId(id, 0));   // on another world

        if (friend && id != 0 && !duty) Add("Estate Teleportation", () => AgentFriendlist.Instance()->OpenFriendEstateTeleportation(id));
        if (near != null && !friend && !asked)
            Add("Send Friend Request", () =>
            {
                // the game's own command, which wants a target: point at them for a moment, then put your target back
                if (Find(name, home) is not { } o) return;
                var was = Plugin.Tm.Target;
                Plugin.Tm.Target = o;
                RpTag.Send("/friendlist add <t>");
                Plugin.Framework.RunOnTick(() => Plugin.Tm.Target = was, TimeSpan.FromMilliseconds(100));
            });
        if (Sync(name, world) is { Count: > 0 } sync) { list.AddRange(sync); gap = true; }
        if (inParty && leader && !duty)
        {
            var who = partyCid;
            list.Add(new MainWindow.MenuItem("Kick From Party", () => Confirm.Ask($"Kick {name}?", $"{name} will be removed from your party.", "Kick",
                () => Run("Kick From Party", () => AgentPartyMember.Instance()->Kick(name, 0, who))), Danger: true));
        }
        if (Moderators.Offer(name, world) is { } team)
        {
            var on = team;
            list.Add(new MainWindow.MenuItem(on ? "Make Moderator" : "Remove Moderator", () => Moderators.Ask(name, world, on), Danger: !on, Gap: true));
        }
        if (near != null) Add("More game options", () => { if (Find(name, home) is { } o) AgentHUD.Instance()->OpenContextMenuFromTarget((GameObject*)o.Address); });
    }

    /// <summary>Asking to pair on each sync plugin you have running. One that can't right now is still there, and says why.</summary>
    public static List<MainWindow.MenuItem> Sync(string name, string world)
    {
        var list = new List<MainWindow.MenuItem>();
        if (Plugin.Cs.IsPvPExcludingDen || SyncPlugins.Loaded.Count == 0) return list;
        var home = (ushort)Plugin.Dm.GetExcelSheet<Lumina.Excel.Sheets.World>().FirstOrDefault(w => w.Name.ExtractText() == world).RowId;
        var near = Find(name, home);
        foreach (var plug in SyncPlugins.Loaded)
        {
            var can = SyncPlugins.State(plug, name, near);
            list.Add(new MainWindow.MenuItem(SyncPlugins.Says(plug, can), () => SyncPlugins.Pair(plug, name, () => Find(name, home)), Gap: list.Count == 0, Off: can != SyncPlugins.Can.Ask));
        }
        return list;
    }

    /// <summary>Whether they're in your party (a cross-world one too), how many are, and whether you lead it.</summary>
    private static (bool In, int Size, bool Leader, ulong Cid) Party(string name, ushort home, uint myId)
    {
        if (InfoProxyCrossRealm.IsCrossRealmParty())
        {
            var n = InfoProxyCrossRealm.GetPartyMemberCount();
            for (uint i = 0; i < n; i++)
            {
                var m = InfoProxyCrossRealm.GetGroupMember(i);
                if (m != null && (ushort)m->HomeWorld == home && m->NameString == name) return (true, n, InfoProxyCrossRealm.IsLocalPlayerPartyLeader(), m->ContentId);
            }
            return (false, n, InfoProxyCrossRealm.IsLocalPlayerPartyLeader(), 0);
        }
        var party = Plugin.Party;
        var lead = party.Length > 0 && party[(int)party.PartyLeaderIndex]?.EntityId == myId;
        for (var i = 0; i < party.Length; i++)
            if (party[i] is { } p && p.World.RowId == home && p.Name.TextValue == name) return (true, party.Length, lead, p.ContentId);
        return (false, party.Length, lead, 0);
    }

    private static IPlayerCharacter? Find(string name, ushort home) =>
        Plugin.Ot.OfType<IPlayerCharacter>().FirstOrDefault(p => p.HomeWorld.RowId == home && p.Name.TextValue == name);

    /// <summary>On the game's thread, just after our menu has closed.</summary>
    private static void Run(string what, Action act) => Plugin.Framework.RunOnTick(() =>
    {
        try { act(); }
        catch (Exception e)
        {
            Plugin.Log.Error(e, "Commsphere: " + what);
            Plugin.Chat.PrintError($"Commsphere: \"{what}\" didn't work. Details are in /xllog.");
        }
    }, TimeSpan.FromMilliseconds(60));
}
