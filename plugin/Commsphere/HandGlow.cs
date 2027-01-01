using System.Runtime.InteropServices;
using System.Text;
using Dalamud.Hooking;

namespace Commsphere;

/// <summary>
/// The light from your hand while you're connecting to a save point. It's the game's own, from attuning to an aetheryte. It isn't
/// part of the movement either: the game puts it on whoever's attuning, so here it's put on you the same way, and taken off again.
/// </summary>
internal static unsafe class HandGlow
{
    private delegate nint CreateFn(byte* path, nint caster, nint target, float a4, byte a5, ushort a6, byte a7);
    private delegate nint RemoveFn(nint effect, byte a2);

    private const string Create = "40 53 55 56 57 48 81 EC ?? ?? ?? ?? 0F 29 B4 24 ?? ?? ?? ?? 48 8B 05 ?? ?? ?? ?? 48 33 C4 48 89 84 24 ?? ?? ?? ?? 0F B6 AC 24 ?? ?? ?? ?? 0F 28 F3 49 8B F8";
    private const string Remove = "0F 11 48 10 48 8D 05";

    private static CreateFn? create;
    private static Hook<RemoveFn>? gone;
    private static nint on;                         // the one that's on you, until either of us takes it off
    private static bool looked, want, proved;
    private static DateTime since, tried;
    private static string path = "";

    /// <summary>It makes the connecting sound itself, so that needn't be played as well.</summary>
    public static bool Sings { get; private set; }

    // if putting one on ever takes the game down with it, it isn't tried again
    private static string Note => Path.Combine(Plugin.Pi.GetPluginConfigDirectory(), "trying hand light.txt");

    private static void Look()
    {
        if (looked) return;
        looked = true;
        try
        {
            if (File.Exists(Note)) { Plugin.Log.Warning("Commsphere save point: the game closed the last time the light was put on a hand, so it's left off. Delete \"trying hand light.txt\" to try again."); return; }
            // c1 is for letting go, and comes with the movement. Of the others, the one that's for connecting is the one with its sound
            var all = new List<(string Path, List<(string Sound, int)> Sounds)>();
            foreach (var n in new[] { 0, 2 })
                if ($"vfx/common/eff/aettouch_c{n}c.avfx" is var p && Plugin.Dm.FileExists(p) && Plugin.Dm.GetFile(p)?.Data is { } b) all.Add((p, Saves.Heard(b)));
            if (all.Count == 0) { Plugin.Log.Information("Commsphere save point: there's no light for a hand"); return; }
            var best = all.FirstOrDefault(x => x.Sounds.Any(s => s.Sound.EndsWith("etelight_start.scd", StringComparison.OrdinalIgnoreCase)));
            Sings = best.Path != null;
            path = best.Path ?? all[0].Path;
            Plugin.Log.Information($"Commsphere save point: the hand's light is {path}, out of {string.Join(", ", all.Select(x => $"{x.Path} ({(x.Sounds.Count == 0 ? "no sound" : string.Join(" ", x.Sounds.Select(s => $"{s.Sound} {s.Item2}")))})"))}");
            if (!Plugin.Sigs.TryScanText(Create, out var make) || !Plugin.Sigs.TryScanText(Remove, out var at)) { (path, Sings) = ("", false); Plugin.Log.Warning("Commsphere save point: the game's changed, so a hand can't be given its light"); return; }
            at += 7;
            gone = Plugin.Hooks.HookFromAddress<RemoveFn>(Marshal.ReadIntPtr(at + Marshal.ReadInt32(at) + 4), OnGone);
            gone.Enable();
            create = Marshal.GetDelegateForFunctionPointer<CreateFn>(make);
        }
        catch (Exception e) { (path, create, Sings) = ("", null, false); Plugin.Log.Warning(e, "Commsphere save point: the hand's light"); }
    }

    // the game takes them off itself when they've run out, or when you go somewhere else
    private static nint OnGone(nint effect, byte a2)
    {
        if (effect == on) on = 0;
        return gone!.Original(effect, a2);
    }

    /// <summary>Your hand's gone up. True when it's lit.</summary>
    public static bool Start()
    {
        Look();
        Stop();
        want = Put();
        return want;
    }

    private static bool Put()
    {
        if (create == null || path == "" || Plugin.Ot.LocalPlayer is not { Address: not 0 } me) return false;
        try
        {
            if (!proved && tried == default) { tried = DateTime.UtcNow; File.WriteAllText(Note, "The light's being put on a hand for the first time."); }
            fixed (byte* p = Encoding.UTF8.GetBytes(path + "\0")) on = create(p, me.Address, me.Address, -1, 0, 0, 0);
            since = DateTime.UtcNow;
            return on != 0;
        }
        catch (Exception e) { create = null; on = 0; Plugin.Log.Warning(e, "Commsphere save point: the hand's light"); return false; }
    }

    /// <summary>Every frame.</summary>
    public static void Tick()
    {
        if (!proved && tried != default && (DateTime.UtcNow - tried).TotalSeconds > 6) { proved = true; try { File.Delete(Note); } catch { } }
        // it only lasts as long as attuning does, and your hand can be up for longer than that
        if (!want || on != 0) return;
        if ((DateTime.UtcNow - since).TotalSeconds < 1.5) { want = false; return; }
        want = Put();
    }

    public static void Stop()
    {
        want = false;
        var e = on;
        on = 0;
        if (e != 0) try { gone!.Original(e, 1); } catch (Exception x) { Plugin.Log.Debug("Commsphere save point: " + x.Message); }
    }

    public static void Dispose()
    {
        Stop();
        gone?.Dispose();
        (gone, create) = (null, null);
        if (tried != default) try { File.Delete(Note); } catch { }
    }
}
