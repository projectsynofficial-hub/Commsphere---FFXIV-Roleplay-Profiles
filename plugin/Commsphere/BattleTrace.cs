using FFXIVClientStructs.FFXIV.Client.Game.Character;

namespace Commsphere;

/// <summary>
/// For testing: notes what the game asked for each time you use one of your actions (which animation, and the request that came
/// with it, which is where effects on a target come from), so battles can ask for the same. Only your own character, only on this
/// PC, in "battle trace.txt" beside the settings.
/// </summary>
public static unsafe class BattleTrace
{
    private const int Most = 400;
    private static ushort lower, upper;
    private static int lines;
    private static readonly System.Text.StringBuilder waiting = new();
    private static DateTime next;
    private static bool? wanted;

    public static void Tick()
    {
        // only for whoever's looking into something: it's written if the file is already there
        wanted ??= File.Exists(Path.Combine(Plugin.Pi.GetPluginConfigDirectory(), "battle trace.txt"));
        if (wanted != true || !Plugin.Config.Combat.On || lines >= Most || Plugin.Ot.LocalPlayer is not { } me || me.Address == 0) return;
        var s = &((Character*)me.Address)->Timeline.TimelineSequencer;
        ushort b = s->GetSlotTimeline(0), u = s->GetSlotTimeline(1);
        if (b != lower) Note(0, lower = b, s, me);
        if (u != upper) Note(1, upper = u, s, me);
        if (waiting.Length == 0 || DateTime.UtcNow < next) return;
        next = DateTime.UtcNow.AddSeconds(3);
        try { File.AppendAllText(Path.Combine(Plugin.Pi.GetPluginConfigDirectory(), "battle trace.txt"), waiting.ToString()); }
        catch (Exception e) { Plugin.Log.Debug("Commsphere battle trace: " + e.Message); lines = Most; }
        waiting.Clear();
    }

    /// <summary>A line of its own, about how the battle went.</summary>
    public static void Say(string line)
    {
        if (wanted != true || lines >= Most) return;
        waiting.AppendLine($"{DateTime.Now:HH:mm:ss.fff} {line}");
        lines++;
    }

    private static void Note(int slot, ushort id, void* sequencer, Dalamud.Game.ClientState.Objects.Types.IGameObject me)
    {
        if (id is 0 or < 120) return;       // standing, walking, running
        waiting.Append($"{DateTime.Now:HH:mm:ss.fff} {(CombatStage.Fight == null ? "game" : "battle")} slot {slot} timeline {id} me {me.GameObjectId:X} target {me.TargetObjectId:X} request ");
        waiting.AppendLine(Convert.ToHexString(new ReadOnlySpan<byte>((byte*)sequencer + 0x10, 0x60)));
        lines++;
    }
}
