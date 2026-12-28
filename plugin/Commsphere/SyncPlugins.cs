using System.Collections;
using System.Reflection;
using Dalamud.Game.ClientState.Objects.SubKinds;
using Dalamud.Memory;
using FFXIVClientStructs.FFXIV.Client.UI;
using FFXIVClientStructs.FFXIV.Client.UI.Agent;
using FFXIVClientStructs.FFXIV.Component.GUI;
using GameObject = FFXIVClientStructs.FFXIV.Client.Game.Object.GameObject;

namespace Commsphere;

/// <summary>A Syncshell being broadcast for a scene, and how things were before, to put them back.</summary>
public class SceneBroadcast
{
    public string Plugin { get; set; } = "";
    public string Gid { get; set; } = "";
    public string Label { get; set; } = "";
    public string Scene { get; set; } = "";     // set once the scene is there
    public long Started { get; set; }
    public bool WasOn { get; set; }             // broadcasts, or Lightfinder, were on already
    public bool WasFinder { get; set; }         // Lightless: it was showing a Syncshell
    public string WasGid { get; set; } = "";
}

/// <summary>
/// The mod syncing plugins, when you have them: PlayerSync, Lightless and Snowcloak. Asking someone to pair goes through the option
/// the plugin itself puts on the game's menu, so its own rules about who can be asked still hold. A scene can broadcast one of
/// your Syncshells while it's on, for the two that can. Nothing here is needed: without them, none of it shows.
/// </summary>
public static unsafe class SyncPlugins
{
    /// <param name="Ids">What Dalamud knows it as.</param>
    /// <param name="Option">Its own words on the game's menu.</param>
    public sealed record Plug(string Name, string[] Ids, string Option, bool Broadcasts);

    /// <param name="Open">Anyone can join it without a password.</param>
    public sealed record Shell(string Gid, string Label, bool Open);

    public static readonly Plug[] All =
    [
        new("PlayerSync", ["MareSempiterne", "PlayerSync"], "Send Pair Request", true),
        new("Lightless", ["LightlessSync"], "Send Direct Pair Request", true),
        new("Snowcloak", ["Snowcloak"], "Send Snowcloak Pair Request", false),
    ];

    private static DateTime looked;
    private static List<Plug> loaded = [];

    /// <summary>The ones running right now.</summary>
    public static List<Plug> Loaded
    {
        get
        {
            if ((DateTime.UtcNow - looked).TotalSeconds < 3) return loaded;
            looked = DateTime.UtcNow;
            try
            {
                var on = Plugin.Pi.InstalledPlugins.Where(p => p.IsLoaded).Select(p => p.InternalName).ToHashSet();
                loaded = All.Where(p => p.Ids.Any(on.Contains)).ToList();
            }
            catch (Exception e) { Plugin.Log.Debug(e, "Commsphere: looking for sync plugins"); loaded = []; }
            return loaded;
        }
    }

    // ---------- pairing ----------

    /// <summary>Whether someone can be asked to pair right now, or why not.</summary>
    public enum Can { Ask, Paired, Far, Offline }

    public static Can State(Plug plug, string name, IPlayerCharacter? near)
    {
        try
        {
            if (Services(plug) is { } p && plug.Broadcasts)   // (Snowcloak's insides aren't looked at)
            {
                var mare = plug.Name == "PlayerSync";
                var api = Need(Service(p.S, p.A, mare ? "MareSynchronos.WebAPI.ApiController" : "LightlessSync.WebAPI.ApiController"), "ApiController");
                if (Get(api, "IsConnected") is false) return Can.Offline;
                var from = mare ? Service(p.S, p.A, "MareSynchronos.PlayerData.Pairs.PairManager")
                    : Service(p.S, p.A, "LightlessSync.UI.Services.PairUiService") is { } ui ? Ask(ui, "GetSnapshot") : null;
                foreach (var pair in Get(Need(from, "pairs"), "DirectPairs") as IEnumerable ?? Array.Empty<object>())
                {
                    if (Get(pair, "IndividualPairStatus")?.ToString() != "Bidirectional") continue;
                    // it only knows who a pair is while they're around
                    if (near != null && Get(pair, mare ? "Address" : "PlayerCharacter") is nint at && at == near.Address || Get(pair, "PlayerName") as string == name) return Can.Paired;
                }
            }
        }
        catch (Exception e) { Plugin.Log.Debug(e, $"Commsphere: {plug.Name}'s pairs"); }
        return near == null ? Can.Far : Can.Ask;
    }

    /// <summary>What a menu says for it.</summary>
    public static string Says(Plug plug, Can can) => can switch
    {
        Can.Paired => $"Paired on {plug.Name}",
        Can.Far => $"Pair on {plug.Name} (too far away)",
        Can.Offline => $"Pair on {plug.Name} (not connected)",
        _ => $"Pair on {plug.Name}",
    };

    private static bool asking;

    /// <summary>Asks someone near you to pair: opens the game's own menu on them and picks the plugin's option there.</summary>
    public static void Pair(Plug plug, string name, Func<IPlayerCharacter?> find)
    {
        if (asking) return;
        asking = true;
        // picked from the game's own menu? that one has to be gone first
        var waits = 0;
        void When()
        {
            var open = (AtkUnitBase*)Plugin.Gui.GetAddonByName("ContextMenu", 1).Address;
            if (open != null && open->IsVisible && ++waits < 60) { Plugin.Framework.RunOnTick(When, delayTicks: 1); return; }
            asking = false;
            if (find() is { } o) Send(plug, name, o);
            else Plugin.Chat.PrintError($"Commsphere: {name} isn't near you any more.");
        }
        Plugin.Framework.RunOnTick(When, delayTicks: 1);
    }

    private static void Send(Plug plug, string name, IPlayerCharacter o)
    {
        asking = true;
        // (it asks whoever's targeted: point at them for a moment, then put your target back)
        var (was, soft) = (Plugin.Tm.Target, Plugin.Tm.SoftTarget);
        Plugin.Tm.Target = o;
        if (soft != null) Plugin.Tm.SoftTarget = o;
        void Done(string? why)
        {
            asking = false;
            Plugin.Tm.Target = was;
            if (soft != null) Plugin.Tm.SoftTarget = soft;
            if (why == null) Plugin.Chat.Print($"Commsphere: asked {plug.Name} to send {name} a pair request.");
            else Plugin.Chat.PrintError("Commsphere: " + why);
        }
        try { AgentHUD.Instance()->OpenContextMenuFromTarget((GameObject*)o.Address); }
        catch (Exception e) { Plugin.Log.Error(e, "Commsphere: pairing"); Done("the game's menu didn't open."); return; }
        var tries = 0;
        void Look()
        {
            try
            {
                var menu = (AtkUnitBase*)Plugin.Gui.GetAddonByName("ContextMenu", 1).Address;
                if (menu == null || !menu->IsVisible || !menu->IsReady)
                {
                    if (++tries < 40) Plugin.Framework.RunOnTick(Look, delayTicks: 1);
                    else Done("the game's menu didn't open.");
                    return;
                }
                var at = Find(menu, plug.Option);
                if (at < 0)
                {
                    menu->FireCallbackInt(-1);   // shut it again
                    Done($"{plug.Name} isn't offering to pair with {name}. You may be paired already, or it's not connected, or its right-click options are off.");
                    return;
                }
                ((AddonContextMenu*)menu)->OnMenuSelected(at, 0);
                Done(null);
            }
            catch (Exception e) { Plugin.Log.Error(e, "Commsphere: pairing"); Done($"{plug.Name} couldn't be asked. Details are in /xllog."); }
        }
        Plugin.Framework.RunOnTick(Look, delayTicks: 2);
    }

    private const int MenuHead = 8;   // the values before the first option's name

    /// <summary>Which option on an open menu says this (the plugin's letter comes before it), or -1.</summary>
    private static int Find(AtkUnitBase* menu, string says)
    {
        var v = menu->AtkValuesSpan;
        if (v.Length <= MenuHead) return -1;
        var n = Math.Min((int)v[0].UInt, v.Length - MenuHead);
        for (var i = 0; i < n; i++)
        {
            var t = v[MenuHead + i];
            if ((byte)((int)t.Type & 0xF) is not (6 or 8 or 10) || t.String.Value == null) continue;   // a string, of any of its kinds
            if (Matches(MemoryHelper.ReadSeStringNullTerminated((nint)t.String.Value).TextValue, says)) return i;
        }
        return -1;
    }

    /// <summary>The option's own words, maybe behind one letter and a space.</summary>
    internal static bool Matches(string text, string option)
    {
        text = text.Trim();
        return text == option || (text.EndsWith(" " + option, StringComparison.Ordinal) && text.Length <= option.Length + 3);
    }

    // ---------- broadcasting for a scene ----------

    /// <summary>The Syncshells of yours that can be broadcast (you own them, or help run them). Null when it can't be asked.</summary>
    public static List<Shell>? Shells(Plug plug)
    {
        try
        {
            if (Services(plug) is not { } s) return null;
            return plug.Name == "PlayerSync" ? PsyncShells(s) : LightlessShells(s);
        }
        catch (Exception e) { Plugin.Log.Debug(e, $"Commsphere: {plug.Name}'s Syncshells"); return null; }
    }

    /// <summary>Starts broadcasting what's chosen for scenes. Called as one starts.</summary>
    public static void SceneStarts()
    {
        foreach (var plug in Loaded)
        {
            if (!plug.Broadcasts || Plugin.Config.SceneShells.GetValueOrDefault(plug.Name) is not { Length: > 0 } gid) continue;
            if (Shells(plug)?.FirstOrDefault(x => x.Gid == gid) is { } shell) Start(plug, shell);
            else Plugin.Chat.PrintError($"Commsphere: {plug.Name} isn't connected, or that Syncshell isn't yours to broadcast any more.");
        }
    }

    public static bool Broadcasting(Plug plug) => Plugin.Config.SceneBroadcasts.Any(b => b.Plugin == plug.Name);

    public static void Start(Plug plug, Shell shell)
    {
        Stop(plug.Name);
        try
        {
            if (Services(plug) is not { } s) throw new InvalidOperationException("not running");
            var b = new SceneBroadcast { Plugin = plug.Name, Gid = shell.Gid, Label = shell.Label, Scene = Scenes.Current?.Id ?? "", Started = Now };
            if (plug.Name == "PlayerSync") PsyncStart(s, b); else LightlessStart(s, b);
            Plugin.Config.SceneBroadcasts.Add(b);
            Plugin.Config.Save();
            Plugin.Chat.Print($"Commsphere: {plug.Name} is broadcasting {shell.Label} until the scene ends.");
        }
        catch (Exception e)
        {
            Plugin.Log.Error(e, $"Commsphere: broadcasting on {plug.Name}");
            Plugin.Chat.PrintError($"Commsphere: couldn't start the broadcast on {plug.Name}. It may have changed in an update. You can still start it there.");
        }
    }

    /// <summary>Stops a broadcast this started, and puts the plugin back how it was.</summary>
    public static void Stop(string plugin)
    {
        if (Plugin.Config.SceneBroadcasts.FirstOrDefault(x => x.Plugin == plugin) is not { } b) return;
        if (All.FirstOrDefault(p => p.Name == plugin) is { } plug && Loaded.Contains(plug))
            try
            {
                if (Services(plug) is { } s) { if (plugin == "PlayerSync") PsyncStop(s, b); else LightlessStop(s, b); }
            }
            catch (Exception e)
            {
                Plugin.Log.Error(e, $"Commsphere: stopping the broadcast on {plugin}");
                Plugin.Chat.PrintError($"Commsphere: couldn't stop the broadcast on {plugin}. Stop it there.");
            }
        Plugin.Config.SceneBroadcasts.Remove(b);
        Plugin.Config.Save();
    }

    /// <summary>On every check-in: a broadcast ends with its scene, also when that ended while you were away.</summary>
    public static void SceneIs(string scene)
    {
        foreach (var b in Plugin.Config.SceneBroadcasts.ToList())
            if (Over(b, scene, Now)) Stop(b.Plugin);
            else if (b.Scene == "" && scene != "") { b.Scene = scene; Plugin.Config.Save(); }
    }

    /// <summary>A scene that was only just started takes a moment to show up.</summary>
    internal static bool Over(SceneBroadcast b, string scene, long now) => b.Scene != "" ? b.Scene != scene : scene == "" && now - b.Started > 60_000;

    private static long Now => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

    // PlayerSync: broadcasts are switched on as a whole, and then one Syncshell is sent out

    private static object Need(object? o, string what) => o ?? throw new MissingMemberException(what);

    private static object PsyncCaster(IServiceProvider s, Assembly a) => Need(Service(s, a, "MareSynchronos.PlayerData.Pairs.IBroadcastManager") ?? Service(s, a, "MareSynchronos.PlayerData.Pairs.BroadcastManager"), "BroadcastManager");

    private static List<Shell>? PsyncShells((IServiceProvider S, Assembly A) p)
    {
        var api = Need(Service(p.S, p.A, "MareSynchronos.WebAPI.ApiController"), "ApiController");
        if (Get(api, "IsConnected") is not true) return null;
        var me = Get(api, "UID") as string;
        var groups = Get(Need(Service(p.S, p.A, "MareSynchronos.PlayerData.Pairs.PairManager"), "PairManager"), "Groups") as IDictionary;
        var list = new List<Shell>();
        foreach (var g in Need(groups, "Groups") is IDictionary d ? d.Values : Array.Empty<object>())
        {
            if (Get(g, "GID") is not string { Length: > 0 } gid) continue;
            var open = Get(g, "PublicData");
            if (open != null && Get(open, "IsZoneSync") is true) continue;
            if (Get(g, "OwnerUID") as string != me && !Has(Get(g, "GroupUserInfo"), "IsModerator")) continue;
            list.Add(new Shell(gid, Get(g, "GroupAliasOrGID") as string ?? gid, open != null && Get(open, "KnownPasswordless") is true || Has(Get(g, "GroupPermissions"), "EnableGuests")));
        }
        return list.OrderBy(x => x.Label).ToList();
    }

    private static void PsyncStart((IServiceProvider S, Assembly A) p, SceneBroadcast b)
    {
        var c = PsyncCaster(p.S, p.A);
        b.WasOn = Get(c, "IsListening") is true;
        b.WasGid = Get(c, "BroadcastingGroupId") as string ?? "";
        if (b.WasOn) { Call(c, "StartBroadcasting", b.Gid); return; }
        Call(c, "StartListening");
        var tries = 0;
        void Then()
        {
            try
            {
                if (Plugin.Config.SceneBroadcasts.All(x => x != b)) return;   // stopped already
                if (Get(c, "IsListening") is true) Call(c, "StartBroadcasting", b.Gid);
                else if (++tries < 40) Plugin.Framework.RunOnTick(Then, TimeSpan.FromMilliseconds(250));
                else { Plugin.Chat.PrintError("Commsphere: PlayerSync didn't switch broadcasts on. Try from its own window."); Stop(b.Plugin); }
            }
            catch (Exception e) { Plugin.Log.Error(e, "Commsphere: broadcasting on PlayerSync"); }
        }
        Plugin.Framework.RunOnTick(Then, TimeSpan.FromMilliseconds(250));
    }

    private static void PsyncStop((IServiceProvider S, Assembly A) p, SceneBroadcast b)
    {
        var c = PsyncCaster(p.S, p.A);
        if (Get(c, "BroadcastingGroupId") as string is { Length: > 0 } now && now != b.Gid) return;   // you've changed it since: leave it
        Call(c, "StopBroadcasting");
        if (b.WasGid != "" && b.WasGid != b.Gid) Call(c, "StartBroadcasting", b.WasGid);
        if (!b.WasOn) Call(c, "StopListening");
    }

    // Lightless: its Lightfinder shows you to others who have it on, and can carry one Syncshell

    private static object LightShells(IServiceProvider s, Assembly a) => Need(Service(s, a, "LightlessSync.Services.LightFinder.LightFinderSyncshellService"), "LightFinderSyncshellService");

    private static List<Shell>? LightlessShells((IServiceProvider S, Assembly A) p)
    {
        var api = Need(Service(p.S, p.A, "LightlessSync.WebAPI.ApiController"), "ApiController");
        if (Get(api, "IsConnected") is false) return null;
        var c = LightShells(p.S, p.A);
        if (Now - lightAsked > 20_000) { lightAsked = Now; Call(c, "Open"); }   // it looks them up itself, and has them a moment later
        var list = new List<Shell>();
        foreach (var o in Need(Get(c, "Options"), "Options") as IEnumerable ?? Array.Empty<object>())
            if (Get(o, "Gid") is string { Length: > 0 } gid && Get(o, "Available") is true) list.Add(new Shell(gid, Get(o, "Label") as string ?? gid, false));
        return list;
    }

    private static long lightAsked;

    private static void LightlessStart((IServiceProvider S, Assembly A) p, SceneBroadcast b)
    {
        var c = LightShells(p.S, p.A);
        var cfg = Need(Get(Need(Get(c, "_configService"), "_configService"), "Current"), "Current");
        b.WasOn = Get(cfg, "BroadcastEnabled") is true;
        b.WasFinder = Get(cfg, "SyncshellFinderEnabled") is true;
        b.WasGid = Get(cfg, "SelectedFinderSyncshell") as string ?? "";
        LightlessSet(p, c, true, true, b.Gid);
    }

    private static void LightlessStop((IServiceProvider S, Assembly A) p, SceneBroadcast b)
    {
        var c = LightShells(p.S, p.A);
        var cfg = Need(Get(Need(Get(c, "_configService"), "_configService"), "Current"), "Current");
        if (Get(cfg, "SelectedFinderSyncshell") as string != b.Gid) return;   // you've changed it since: leave it
        LightlessSet(p, c, b.WasOn, b.WasFinder, b.WasGid == "" ? null : b.WasGid);
    }

    private static void LightlessSet((IServiceProvider S, Assembly A) p, object shells, bool on, bool finder, string? gid)
    {
        var light = Need(Service(p.S, p.A, "LightlessSync.Services.LightFinder.LightFinderService"), "LightFinderService");
        var make = Need(p.A.GetType("LightlessSync.Services.LightFinder.LightFinderBroadcastTarget")?.GetMethod("Create", Every), "Create") as MethodInfo;
        Call(shells, "SelectSyncshell", gid);
        Call(shells, "SetBroadcastingEnabled", finder);
        Call(light, "SetManualBroadcastDesired", make!.Invoke(null, [on, on && finder ? gid : null]));
    }

    // ---------- reaching into another plugin ----------

    private const BindingFlags Every = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;

    /// <summary>A running plugin's own parts, or null. There's no official way in for broadcasts, so this goes by their names, and says so when one has changed.</summary>
    private static (IServiceProvider S, Assembly A)? Services(Plug plug)
    {
        var shown = Plugin.Pi.InstalledPlugins.FirstOrDefault(p => p.IsLoaded && plug.Ids.Contains(p.InternalName));
        if (shown == null) return null;
        // Dalamud hands out a cover for each plugin, with the plugin itself behind it
        var inner = shown.GetType().GetFields(Every).Select(f => f.GetValue(shown)).FirstOrDefault(v => v != null && Field(v.GetType(), "instance") != null);
        if (inner == null || Get(inner, "instance") is not { } it) return null;
        var host = Get(it, "_host") ?? (Get(it, "_lifecycle") is { } life ? Get(life, "_host") : null);
        return host != null && Get(host, "Services") is IServiceProvider s ? (s, it.GetType().Assembly) : null;
    }

    private static object? Service(IServiceProvider s, Assembly a, string type) => a.GetType(type) is { } t ? s.GetService(t) : null;

    private static FieldInfo? Field(Type? t, string name)
    {
        for (; t != null; t = t.BaseType) if (t.GetField(name, Every | BindingFlags.DeclaredOnly) is { } f) return f;
        return null;
    }

    /// <summary>A property or field by name, wherever in its line it was declared.</summary>
    internal static object? Get(object o, string name)
    {
        for (var t = o.GetType(); t != null; t = t.BaseType)
            if (t.GetProperty(name, Every | BindingFlags.DeclaredOnly) is { CanRead: true } p && p.GetIndexParameters().Length == 0) return p.GetValue(o);
        return Field(o.GetType(), name)?.GetValue(o);
    }

    internal static void Call(object o, string name, params object?[] with) => Ask(o, name, with);

    private static object? Ask(object o, string name, params object?[] with)
    {
        var m = o.GetType().GetMethods(Every).FirstOrDefault(x => x.Name == name && x.GetParameters().Length == with.Length) ?? throw new MissingMethodException(o.GetType().Name, name);
        return m.Invoke(o, with);
    }

    /// <summary>Whether a set of flags has the one with this name.</summary>
    internal static bool Has(object? flags, string name)
    {
        if (flags is not Enum e || !Enum.IsDefined(e.GetType(), name)) return false;
        var bit = Convert.ToInt64(Enum.Parse(e.GetType(), name));
        return bit != 0 && (Convert.ToInt64(e) & bit) == bit;
    }
}
