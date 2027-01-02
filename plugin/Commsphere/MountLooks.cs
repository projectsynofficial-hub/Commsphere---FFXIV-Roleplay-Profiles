using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Dalamud.Game.ClientState.Objects.SubKinds;
using FFXIVClientStructs.FFXIV.Client.Game.Character;
using FFXIVClientStructs.FFXIV.Client.Game.Object;
using Lumina.Excel.Sheets;
using GameObj = FFXIVClientStructs.FFXIV.Client.Game.Object.GameObject;

namespace Commsphere;

/// <summary>
/// How a mount looks on this screen when it's been modded, whether by your own Penumbra or by what a sync plugin has given it for
/// somebody else. A mount left standing belongs to nobody as far as Penumbra can tell, so it'd be the game's own again. While
/// somebody's riding, this takes note of which files their mount is really using here, and the one left standing gets the same.
/// Nothing about it is sent anywhere.
/// </summary>
public static class MountLooks
{
    private sealed class Look
    {
        public readonly Dictionary<string, string> Files = [];
        public string Changes = "";              // the rest of what a mod can do, in Penumbra's own words
        public DateTime Since, Next, Last;
        public int Looks;
        public bool Any;                         // something modded has turned up on this ride
    }

    private const string Tag = "Commsphere parked mount";
    private static readonly Dictionary<(string Who, uint Mount), Look> looks = [];
    private static readonly ConcurrentDictionary<nint, (DateTime At, ConcurrentDictionary<string, string> Files)> heard = [];
    private static readonly Dictionary<uint, Guid> lent = [];        // which of the names is in use, and what it was given
    private static bool listening, off;
    private static DateTime retry;

    // ---------- from one day to the next ----------

    private sealed class Kept
    {
        public string Who { get; set; } = "";
        public uint Mount { get; set; }
        public Dictionary<string, string> Files { get; set; } = [];
        public string Changes { get; set; } = "";
        public DateTime Last { get; set; }
    }

    private const int Most = 100;
    private static bool read, changed;
    private static DateTime nextSave;
    private static string Book => Path.Combine(Plugin.Pi.ConfigDirectory.FullName, "mountlooks.json");

    /// <summary>Somebody who's seen you ride it before still has the files, so they needn't have been there when you got off.</summary>
    private static void Load()
    {
        read = true;
        try
        {
            if (!File.Exists(Book)) return;
            foreach (var k in JsonSerializer.Deserialize<List<Kept>>(File.ReadAllText(Book)) ?? [])
            {
                if (k.Who == "" || k.Files.Count == 0 || looks.ContainsKey((k.Who, k.Mount))) continue;
                var look = new Look { Changes = k.Changes, Last = k.Last };
                foreach (var f in k.Files) look.Files[f.Key] = f.Value;
                looks[(k.Who, k.Mount)] = look;
            }
        }
        catch (Exception e) { Plugin.Log.Warning(e, "Commsphere: the mounts you've seen couldn't be read"); }
    }

    private static void Save()
    {
        changed = false;
        nextSave = DateTime.UtcNow.AddSeconds(30);
        try
        {
            var all = looks.Where(l => l.Value.Files.Count > 0).OrderByDescending(l => l.Value.Last).Take(Most).Select(l => new Kept { Who = l.Key.Who, Mount = l.Key.Mount, Files = l.Value.Files, Changes = l.Value.Changes, Last = l.Value.Last }).ToList();
            Directory.CreateDirectory(Path.GetDirectoryName(Book)!);
            File.WriteAllText(Book + ".new", JsonSerializer.Serialize(all));
            File.Move(Book + ".new", Book, true);
        }
        catch (Exception e) { Plugin.Log.Debug("Commsphere: mount looks: " + e.Message); }
    }

    /// <summary>Enough to tell which of the people around you it is, and no use for anything else.</summary>
    public static string Mark(string name, string world) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes($"{name.Trim().ToLowerInvariant()}@{world.Trim().ToLowerInvariant()}"))).ToLowerInvariant()[..16];

    private static string Own(string p) => (p.StartsWith('|') && p.Split('|', 3) is { Length: 3 } s ? s[2] : p).Replace('\\', '/');

    private static bool Modded(string asked, string given) => !string.Equals(asked, given, StringComparison.OrdinalIgnoreCase);

    // the game can ask from any thread
    private static void Heard(nint who, string asked, string given)
    {
        if (who == 0 || asked.StartsWith("ui/")) return;
        given = Own(given);
        if (!Modded(asked, given)) return;
        heard.GetOrAdd(who, _ => (DateTime.UtcNow, new())).Files[asked] = given;
    }

    /// <summary>Once a second: everybody riding who could leave one behind.</summary>
    public static unsafe void Tick()
    {
        if (!read) Load();
        if (changed && DateTime.UtcNow > nextSave) Save();
        if (!listening)
        {
            if (DateTime.UtcNow < retry) return;
            retry = DateTime.UtcNow.AddSeconds(10);
            if (!WinPoses.Penumbra) return;
            try { Plugin.Pi.GetIpcSubscriber<nint, string, string, object>("Penumbra.GameObjectResourcePathResolved").Subscribe(Heard); listening = true; }
            catch (Exception e) { Plugin.Log.Debug("Commsphere: mount looks: " + e.Message); return; }
        }
        var riding = new HashSet<nint>();
        var asked = false;
        foreach (var p in Plugin.Ot.OfType<IPlayerCharacter>())
        {
            if (p.Address == 0) continue;
            var c = (Character*)p.Address;
            var m = c->Mount.MountObject;
            if (m == null || c->Mount.MountId == 0) continue;
            riding.Add((nint)m);
            var world = p.HomeWorld.ValueNullable?.Name.ExtractText() ?? "";
            var me = p.GameObjectId == Plugin.Ot.LocalPlayer?.GameObjectId;
            if (me ? !Plugin.Config.LeaveMount : !Plugin.Config.SeeMounts || Plugin.Cache.GetGentle(p.Name.TextValue, world) is not { Found: true }) continue;
            var key = (Mark(p.Name.TextValue, world), (uint)c->Mount.MountId);
            var now = DateTime.UtcNow;
            if (!looks.TryGetValue(key, out var look)) looks[key] = look = new();
            if ((now - look.Last).TotalSeconds > 3) (look.Since, look.Next, look.Looks, look.Any) = (now, now.AddSeconds(1), 0, false);
            look.Last = now;
            if (heard.TryGetValue((nint)m, out var h))
                foreach (var f in h.Files) Note(look, f.Key, f.Value);
            // whatever it had loaded before anybody was listening. One a second at most, and less and less often
            if (asked || now < look.Next) continue;
            asked = true;
            look.Next = now.AddSeconds(++look.Looks < 4 ? 2 : 10);
            try
            {
                var files = Plugin.Pi.GetIpcSubscriber<ushort[], Dictionary<string, HashSet<string>>?[]>("Penumbra.GetGameObjectResourcePaths.V5").InvokeFunc([((GameObj*)m)->ObjectIndex]);
                foreach (var (real, names) in files.Length > 0 && files[0] is { } got ? got : [])
                    foreach (var n in names)
                        if (Own(real) is var o && Modded(n, o)) Note(look, n, o);
                if (look.Any) look.Changes = Plugin.Pi.GetIpcSubscriber<int, string>("Penumbra.GetMetaManipulations.V5").InvokeFunc(p.ObjectIndex);
                // it was modded another time, and it plainly isn't now
                else if ((now - look.Since).TotalSeconds > 15 && look.Files.Count > 0) { look.Files.Clear(); changed = true; }
            }
            catch (Exception e) { Plugin.Log.Debug("Commsphere: mount looks: " + e.Message); }
        }
        foreach (var (at, h) in heard)
            if (!riding.Contains(at) && (DateTime.UtcNow - h.At).TotalSeconds > 5) heard.TryRemove(at, out _);
        if (looks.Count > Most + 40) foreach (var old in looks.OrderBy(l => l.Value.Files.Count > 0).ThenBy(l => l.Value.Last).Take(40).Select(l => l.Key).ToList()) looks.Remove(old);
    }

    private static void Note(Look look, string asked, string given)
    {
        look.Any = true;
        if (look.Files.TryGetValue(asked, out var was) && was == given) return;
        look.Files[asked] = given;
        changed = true;
    }

    private static readonly List<uint> names = [];
    /// <summary>Penumbra goes by who somebody is, so each one standing needs a name of its own. Nobody sees it.</summary>
    private static uint Name()
    {
        if (names.Count == 0) names.AddRange(Plugin.Dm.GetExcelSheet<BNpcName>().Where(n => n.RowId > 0 && n.Singular.ExtractText().Length > 2).Select(n => n.RowId).TakeLast(24));
        return names.FirstOrDefault(n => !lent.ContainsKey(n));
    }

    /// <summary>Before it's first drawn. Hands back what to do once it's gone, or nothing if it's the game's own as it is.</summary>
    public static unsafe System.Action? Dress(Character* c, string who, uint mount)
    {
        if (off || who == "" || !looks.TryGetValue((who, mount), out var look) || !WinPoses.Penumbra) return null;
        var files = look.Files.Where(f => !Path.IsPathRooted(f.Value) || File.Exists(f.Value)).ToDictionary(f => f.Key, f => f.Value);
        // some of its shape has been cleared away since: the original's better than half of each
        if (files.Count == 0 || look.Files.Any(f => !files.ContainsKey(f.Key) && Path.GetExtension(f.Key) is (".mdl" or ".mtrl" or ".tex" or ".sklb"))) return null;
        try
        {
            // your own mods may well be for everything in the game: then it's dressed already, and by more than was noted down
            if (Plugin.Ot.LocalPlayer is { } me && who == Mark(me.Name.TextValue, me.HomeWorld.ValueNullable?.Name.ExtractText() ?? ""))
            {
                var whose = Plugin.Pi.GetIpcSubscriber<int, (bool, bool, (Guid Id, string))>("Penumbra.GetCollectionForObject.V5");
                if (whose.InvokeFunc(((GameObj*)c)->ObjectIndex).Item3.Id == whose.InvokeFunc(me.ObjectIndex).Item3.Id) return null;
            }
        }
        catch (Exception e) { Plugin.Log.Debug("Commsphere: mount looks: " + e.Message); }
        return Lend(c, files, look.Changes, $"mount {mount}");
    }

    /// <summary>Gives somebody that's been brought in these files and no others, until they're gone.</summary>
    public static unsafe System.Action? Lend(Character* c, Dictionary<string, string> files, string changes, string what)
    {
        if (off || files.Count == 0 || !WinPoses.Penumbra) return null;
        var name = Name();
        if (name == 0) return null;
        try
        {
            var (r, id) = Plugin.Pi.GetIpcSubscriber<string, string, (int, Guid)>("Penumbra.CreateTemporaryCollection.V6").InvokeFunc("Commsphere", $"{Tag} {name}");
            if (r != 0 || id == Guid.Empty) { Plugin.Log.Information($"Commsphere: {what}: Penumbra said {r}"); return null; }
            lent[name] = id;
            var o = (GameObj*)c;
            c->NameId = name;
            o->OwnerId = 0xE0000000;
            var add = Plugin.Pi.GetIpcSubscriber<string, Guid, Dictionary<string, string>, string, int, int>("Penumbra.AddTemporaryMod.V5").InvokeFunc(Tag, id, files, changes, 0);
            var on = Plugin.Pi.GetIpcSubscriber<Guid, int, bool, int>("Penumbra.AssignTemporaryCollection.V5").InvokeFunc(id, o->ObjectIndex, true);
            Plugin.Log.Information($"Commsphere: {what} is kept, {files.Count} files: Penumbra said {add}, {on}");
            if (add != 0 || on != 0) { Return(name); return null; }
            return () => Return(name);
        }
        catch (Exception e)
        {
            off = true;
            Plugin.Log.Warning(e, "Commsphere: parked mounts can't keep their looks");
            Return(name);
            return null;
        }
    }

    private static void Return(uint name)
    {
        if (!lent.Remove(name, out var id)) return;
        try { Plugin.Pi.GetIpcSubscriber<Guid, int>("Penumbra.DeleteTemporaryCollection.V5").InvokeFunc(id); }
        catch (Exception e) { Plugin.Log.Debug("Commsphere: mount looks: " + e.Message); }
    }

    public static void Dispose()
    {
        foreach (var n in lent.Keys.ToList()) Return(n);
        if (changed) Save();
        if (!listening) return;
        listening = false;
        try { Plugin.Pi.GetIpcSubscriber<nint, string, string, object>("Penumbra.GameObjectResourcePathResolved").Unsubscribe(Heard); } catch { }
    }
}
