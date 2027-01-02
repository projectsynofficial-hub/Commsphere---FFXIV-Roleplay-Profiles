using System.Numerics;
using System.Text;
using Dalamud.Game.ClientState.Objects.SubKinds;
using FFXIVClientStructs.FFXIV.Client.Game.Character;
using FFXIVClientStructs.FFXIV.Client.UI;
using FFXIVClientStructs.FFXIV.Component.GUI;
using GameObj = FFXIVClientStructs.FFXIV.Client.Game.Object.GameObject;

namespace Commsphere;

/// <summary>
/// For finding out how the Gold Saucer's machines work: /sphere arcade starts it and stops it. While it's on it notes the animations
/// you go through, the windows a game opens and what they say, and what the machines beside you do. It only looks. Other people are
/// only a number in it, and it stays on this PC, in "arcade.txt" beside the settings.
/// </summary>
public static unsafe class ArcadeTrace
{
    private const uint Saucer = 144;
    private const int Most = 12000;
    private static readonly StringBuilder waiting = new();
    private static readonly Dictionary<ulong, (ushort Lower, ushort Upper)> moves = [];
    private static readonly Dictionary<ulong, string> things = [];
    private static readonly Dictionary<string, string> windows = [];
    private static HashSet<string> before = [];
    private static readonly HashSet<Dalamud.Game.ClientState.Conditions.ConditionFlag> flags = [];
    private static int lines;
    private static DateTime next, look;
    public static bool On { get; private set; }

    private static string Where => Path.Combine(Plugin.Pi.GetPluginConfigDirectory(), "arcade.txt");

    public static void Toggle()
    {
        if (On) { Stop("Stopped. That's everything needed."); return; }
        if (Plugin.Cs.TerritoryType != Saucer) { Plugin.Chat.Print("[Commsphere] Go to the Gold Saucer first, then type /sphere arcade again."); return; }
        (On, lines) = (true, 0);
        moves.Clear(); things.Clear(); windows.Clear(); flags.Clear(); waiting.Clear();
        before = [.. Shown().Select(w => w.Name)];
        Note("---- recording ----");
        Plugin.Chat.Print("[Commsphere] Recording. Play each machine once, then type /sphere arcade again.");
    }

    private static void Stop(string says) { On = false; Write(); Plugin.Chat.Print("[Commsphere] " + says); }

    private static void Note(string s) { waiting.AppendLine($"{DateTime.Now:HH:mm:ss.fff} {s}"); lines++; }
    private static void Write()
    {
        if (waiting.Length == 0) return;
        try { File.AppendAllText(Where, waiting.ToString()); } catch (Exception e) { Plugin.Log.Warning(e, "Commsphere arcade: couldn't write it down"); On = false; }
        waiting.Clear();
    }

    public static void Tick()
    {
        if (!On) return;
        try
        {
            if (Plugin.Cs.TerritoryType != Saucer) { Stop("You've left the Gold Saucer, so the recording's stopped."); return; }
            if (lines >= Most) { Stop("The recording's full, so it's stopped."); return; }
            if (Plugin.Ot.LocalPlayer is not { Address: not 0 } me) return;
            foreach (var f in Enum.GetValues<Dalamud.Game.ClientState.Conditions.ConditionFlag>())
                if (Plugin.Cond[f] ? flags.Add(f) : flags.Remove(f)) Note($"condition {f} {(flags.Contains(f) ? "on" : "off")}");
            foreach (var p in Plugin.Ot.OfType<IPlayerCharacter>())
            {
                if (p.Address == 0 || Vector3.Distance(p.Position, me.Position) > 10) continue;
                var s = &((Character*)p.Address)->Timeline.TimelineSequencer;
                var is_ = (s->GetSlotTimeline(0), s->GetSlotTimeline(1));
                if (moves.TryGetValue(p.GameObjectId, out var was) && was == is_) continue;
                moves[p.GameObjectId] = is_;
                Note($"{(p.GameObjectId == me.GameObjectId ? "me" : $"someone {p.ObjectIndex}")} timelines {is_.Item1} {is_.Item2} mode {((Character*)p.Address)->Mode} at {p.Position:0.00} facing {p.Rotation:0.00}");
            }
            foreach (var o in Plugin.Ot)
            {
                if (o.Address == 0 || o is IPlayerCharacter || o.ObjectKind is Dalamud.Game.ClientState.Objects.Enums.ObjectKind.Companion || Vector3.Distance(o.Position, me.Position) > 8) continue;
                var g = (GameObj*)o.Address;
                var line = $"{o.ObjectKind} {g->BaseId} \"{o.Name.TextValue}\" state {g->EventState} flags {(int)g->RenderFlags:X} layout {g->LayoutId} event {g->EventId.Id:X} group {(g->SharedGroupLayoutInstance != null ? "yes" : "no")} at {o.Position:0.00}{(o is Dalamud.Game.ClientState.Objects.Types.ICharacter ? $" timelines {((Character*)o.Address)->Timeline.TimelineSequencer.GetSlotTimeline(0)}" : "")}";
                if (things.TryGetValue(o.GameObjectId, out var had) && had == line) continue;
                things[o.GameObjectId] = line;
                Note("thing " + line);
            }
            if (DateTime.UtcNow >= look) { look = DateTime.UtcNow.AddMilliseconds(50); Windows(); }
            if (DateTime.UtcNow >= next) { next = DateTime.UtcNow.AddSeconds(2); Write(); }
        }
        catch (Exception e) { On = false; Plugin.Log.Error(e, "Commsphere arcade: the recording stopped"); Plugin.Chat.Print("[Commsphere] The recording hit a problem and stopped. Details are in /xllog."); }
    }

    private static List<(string Name, nint At)> Shown()
    {
        var l = new List<(string, nint)>();
        var all = RaptureAtkUnitManager.Instance();
        if (all == null) return l;
        ref var list = ref all->AllLoadedUnitsList;
        for (var i = 0; i < Math.Min((int)list.Count, list.Entries.Length); i++)
        {
            var u = list.Entries[i].Value;
            if (u != null && u->IsVisible && u->NameString is { Length: > 0 } n && !n.StartsWith("ChatLog") && n != "NamePlate") l.Add((n, (nint)u));
        }
        return l;
    }

    // only what's opened since it started: nothing of yours that was up already
    private static void Windows()
    {
        var now = Shown().Where(w => !before.Contains(w.Name)).ToList();
        foreach (var gone in windows.Keys.Where(k => now.All(w => w.Name != k)).ToList()) { windows.Remove(gone); Note($"window {gone} closed"); }
        foreach (var (name, at) in now)
        {
            var u = (AtkUnitBase*)at;
            var s = new StringBuilder();
            if (u->AtkValues != null)
                for (var i = 0; i < Math.Min((int)u->AtkValuesCount, 40); i++)
                    s.Append(u->AtkValues[i].Type switch { AtkValueType.Int => $" {i}:{u->AtkValues[i].Int}", AtkValueType.UInt => $" {i}:{u->AtkValues[i].UInt}u", AtkValueType.Bool => $" {i}:{(u->AtkValues[i].Byte != 0 ? "yes" : "no")}", _ => "" });
            s.Append(" |");
            var nodes = u->UldManager.NodeList;
            if (nodes != null)
                for (var i = 0; i < Math.Min((int)u->UldManager.NodeListCount, 120); i++)
                    if (nodes[i] != null && nodes[i]->Type == NodeType.Text && nodes[i]->IsVisible() && ((AtkTextNode*)nodes[i])->NodeText.ToString() is { Length: > 0 } t) s.Append($" {nodes[i]->NodeId}=\"{t.Replace('\n', ' ').Replace('\r', ' ')}\"");
            var says = s.ToString();
            if (windows.TryGetValue(name, out var had) && had == says) continue;
            windows[name] = says;
            Note($"window {name}{says}");
        }
    }
}
