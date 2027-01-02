using System.IO.Compression;
using System.Net.Http.Headers;
using System.Numerics;
using System.Text.Json;
using System.Text.RegularExpressions;
using FFXIVClientStructs.FFXIV.Client.Game.Character;
using Lumina.Excel.Sheets;
using Character = FFXIVClientStructs.FFXIV.Client.Game.Character.Character;
using GameObj = FFXIVClientStructs.FFXIV.Client.Game.Object.GameObject;
using Human = FFXIVClientStructs.FFXIV.Client.Graphics.Scene.Human;
using Blade = FFXIVClientStructs.FFXIV.Client.Graphics.Scene.Weapon;

namespace Commsphere;

// ---------- players as enemies in a quest ----------

/// <summary>Everything that can be seen of somebody, without their mods.</summary>
public class RoleLook
{
    public int[] Face { get; set; } = [];
    public string[] Gear { get; set; } = [];       // as text: they're too big for the web's numbers
    public string[] Held { get; set; } = [];
    public int[] Glasses { get; set; } = [];
    public bool Hat { get; set; }
    public bool Visor { get; set; }
    public int Job { get; set; }
}

public class RoleMove
{
    public string N { get; set; } = "";
    public int K { get; set; }
    public int C { get; set; }
    public int W { get; set; }
    public int H { get; set; }
    public int F { get; set; }
    public int S { get; set; }
    public int Bo { get; set; }
    public int X { get; set; }
    public uint A { get; set; }
    public uint V { get; set; }
    public uint Bs { get; set; }
    public int Ar { get; set; }
    public int So { get; set; }

    public static RoleMove From(Move m) => new() { N = m.Name, K = (int)m.Kind, C = m.Cost, W = m.Weight, H = m.Heals ? 1 : 0, F = m.FromAfar ? 1 : 0, S = m.Shields ? 1 : 0, Bo = m.Boosts ? 1 : 0, X = m.Hits, A = m.Action, V = m.Effects, Bs = m.Base, Ar = m.Area ? 1 : 0, So = m.SelfOnly ? 1 : 0 };
    public Move Move() => new(N, (MoveKind)Math.Clamp(K, 0, (int)MoveKind.Overdrive)) { Cost = C, Weight = Math.Clamp(W, 0, 2), Heals = H != 0, FromAfar = F != 0, Shields = S != 0, Boosts = Bo != 0, Hits = X, Action = A, Effects = V, Base = Bs, Area = Ar != 0, SelfOnly = So != 0 };
}

/// <summary>Something they say, and when.</summary>
public class RoleLine
{
    public string At { get; set; } = "start";      // start | move | hit | half | ko | won | lost
    public string Move { get; set; } = "";         // for "move": which one, or any of them
    public string Text { get; set; } = "";
}

public class RolePack { public long Bytes { get; set; } public long Stamp { get; set; } public bool Adult { get; set; } }

/// <summary>A part in somebody's quest: for whoever plays it, for the maker, and for people playing the quest. Each is only told what's theirs to know.</summary>
public class QuestRole
{
    public string Id { get; set; } = "";
    public string Item { get; set; } = "";
    public string Quest { get; set; } = "";
    public string Maker { get; set; } = "";
    public string MakerWorld { get; set; } = "";
    public string Title { get; set; } = "";
    public string Note { get; set; } = "";
    public string State { get; set; } = "";        // asked | yes | no
    public string Name { get; set; } = "";
    public string World { get; set; } = "";
    public string Shown { get; set; } = "";
    public string Scope { get; set; } = "";
    public string ModScope { get; set; } = "";
    public string Who { get; set; } = "";
    public bool Adult { get; set; }
    public bool Live { get; set; } = true;
    public bool Ready { get; set; }
    public bool Wider { get; set; }                // the quest's been opened to more people than they agreed to
    public bool Gone { get; set; }
    public long Character { get; set; }
    public RoleLook? Look { get; set; }
    public List<RoleMove> Moves { get; set; } = [];
    public List<RoleLine> Lines { get; set; } = [];
    public RolePack? Pack { get; set; }
}

public class RoleList { public string Asks { get; set; } = "bonds"; public List<QuestRole> Results { get; set; } = []; }

/// <summary>What you said about a quest's mods, and what's been kept for it.</summary>
public class QuestMods
{
    public bool Yes { get; set; }
    public string For { get; set; } = "";          // which mods that was about: it's asked again if they change
    public string Name { get; set; } = "";
}

public sealed partial class Api
{
    private readonly HttpClient slow = new() { Timeout = TimeSpan.FromMinutes(15) };

    public Task<RoleList> MyRoles(long me) => Send<RoleList>(HttpMethod.Get, $"/roles/me?characterId={me}");
    public Task<JsonElement> RoleAsks(long me, string asks) => Send<JsonElement>(HttpMethod.Put, "/roles/me", new { characterId = me, asks });
    public Task<QuestRole> AskRole(string item, string name, string world, string title, string note) => Send<QuestRole>(HttpMethod.Post, "/roles", new { item, name, world, title, note });
    public Task<RoleList> QuestRoles(string item) => Send<RoleList>(HttpMethod.Get, $"/roles/quest/{item}");
    public Task<RoleList> PlayRoles(string item) => Send<RoleList>(HttpMethod.Get, $"/roles/play/{item}");
    public Task<QuestRole> SaveRole(string id, object what) => Send<QuestRole>(HttpMethod.Put, $"/roles/{id}", what);
    public Task<JsonElement> DropRole(string id) => Send<JsonElement>(HttpMethod.Delete, $"/roles/{id}");
    public Task<JsonElement> DropPack(string id) => Send<JsonElement>(HttpMethod.Delete, $"/roles/{id}/pack");

    public async Task SendPack(string id, string file)
    {
        await using var f = File.OpenRead(file);
        using var req = new HttpRequestMessage(HttpMethod.Put, $"{Base}/roles/{id}/pack") { Content = new StreamContent(f) };
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", config.Token);
        req.Content.Headers.ContentType = new("application/zip");
        req.Content.Headers.ContentLength = f.Length;
        using var r = await slow.SendAsync(req);
        if (!r.IsSuccessStatusCode) throw new ApiException(await Wrong(r), (int)r.StatusCode);
    }

    public async Task GetPack(string id, string file, long most, Action<long> so_far)
    {
        using var req = new HttpRequestMessage(HttpMethod.Get, $"{Base}/roles/{id}/pack");
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", config.Token);
        using var r = await slow.SendAsync(req, HttpCompletionOption.ResponseHeadersRead);
        if (!r.IsSuccessStatusCode) throw new ApiException(await Wrong(r), (int)r.StatusCode);
        await using var from = await r.Content.ReadAsStreamAsync();
        await using var to = File.Create(file);
        var b = new byte[131072];
        long all = 0;
        for (int n; (n = await from.ReadAsync(b)) > 0;)
        {
            if ((all += n) > most) throw new ApiException("There's more of it than there should be.");
            await to.WriteAsync(b.AsMemory(0, n));
            so_far(all);
        }
    }

    private static async Task<string> Wrong(HttpResponseMessage r)
    {
        try { return JsonDocument.Parse(await r.Content.ReadAsStringAsync()).RootElement.GetProperty("error").GetString() ?? "Error"; }
        catch { return $"Server answered {(int)r.StatusCode}."; }
    }
}

/// <summary>
/// Players somebody's put in their quest as enemies. Only the server knows whether you may see them: until it says so, and whenever
/// they'd rather not be seen, a stranger of the game's own stands where they would.
/// </summary>
public static class Roles
{
    private static Configuration Cfg => Plugin.Config;

    // ---------- for the quest you're on ----------

    private static string item = "", asking = "";
    private static List<QuestRole> cast = [];
    private static DateTime next;
    public static IReadOnlyList<QuestRole> Cast_ => cast;

    public static QuestRole? For(string id) => id == "" ? null : cast.FirstOrDefault(r => r.Id == id && r.Look != null);
    /// <summary>What they go by: the name they chose, where you're allowed to know it's them.</summary>
    public static string NameOf(QuestFoe f) => For(f.Role)?.Shown is { Length: > 0 } n ? n : f.Name;

    private static bool Has(WsItem q) => q.Data.Steps.Any(s => s.Fight?.Foes.Any(f => f.Role != "") == true);

    /// <summary>A few times a second.</summary>
    public static void Tick()
    {
        var on = Following.Now is { Done: false, Quest: { } q } p && Has(q) && p.ItemId.StartsWith("IT-") ? p : null;
        if (on == null) { if (item != "") { (item, cast) = ("", []); } return; }
        if (on.ItemId == item && DateTime.UtcNow < next || asking != "") return;
        if (on.ItemId != item) cast = [];
        (item, next, asking) = (on.ItemId, DateTime.UtcNow.AddMinutes(3), on.ItemId);
        var (id, name) = (on.ItemId, on.Quest!.Name);
        Task.Run(async () =>
        {
            List<QuestRole>? got = null;
            try { got = (await Plugin.Api.PlayRoles(id)).Results; }
            catch (Exception e) { Plugin.Log.Debug("Commsphere quest: who's in it: " + e.Message); }
            await Plugin.Framework.RunOnFrameworkThread(() =>
            {
                asking = "";
                if (item != id || got == null) return;
                var changed = string.Join(",", got.Select(r => r.Id + r.Shown)) != string.Join(",", cast.Select(r => r.Id + r.Shown));
                cast = got;
                if (changed) { Plugin.Log.Information($"Commsphere quest: {got.Count} players in {name}, {got.Count(r => r.Pack != null)} with mods"); Cast.Refresh(); }
                Mods(id, name);
            });
        });
    }

    public static void Again() => next = default;

    // ---------- how they look ----------

    private static uint stranger;
    /// <summary>Somebody of the game's own to stand in for a player.</summary>
    public static uint Stranger => stranger != 0 ? stranger : stranger = Plugin.Dm.GetExcelSheet<ENpcBase>().FirstOrDefault(b => b.RowId > 0 && b.Race.RowId > 0 && b.BodyType == 1 && b.ModelChara.RowId == 0 && b.ModelBody > 0 && b.ModelLegs > 0 && b.ModelFeet > 0).RowId;

    /// <summary>You, as you look this moment: what's really drawn, whatever's been changed about it.</summary>
    public static unsafe RoleLook? Mine()
    {
        if (Plugin.Ot.LocalPlayer is not { Address: not 0 } me) return null;
        var c = (Character*)me.Address;
        var o = ((GameObj*)c)->DrawObject;
        if (o == null || o->Object.GetObjectType() != FFXIVClientStructs.FFXIV.Client.Graphics.Scene.ObjectType.CharacterBase || ((FFXIVClientStructs.FFXIV.Client.Graphics.Scene.CharacterBase*)o)->GetModelType() != FFXIVClientStructs.FFXIV.Client.Graphics.Scene.CharacterBase.ModelType.Human) return null;
        var h = (Human*)o;
        var look = new RoleLook { Face = new int[26], Gear = new string[10], Held = new string[2], Glasses = [c->DrawData.GlassesIds[0], 0], Hat = true, Visor = c->DrawData.IsVisorToggled, Job = (int)me.ClassJob.RowId };
        var face = (byte*)&h->Customize;
        for (var i = 0; i < 26; i++) look.Face[i] = face[i];
        var gear = (ulong*)&h->Head;
        for (var i = 0; i < 10; i++) look.Gear[i] = gear[i].ToString();
        for (var i = 0; i < 2; i++)
        {
            ref var w = ref c->DrawData.Weapon((DrawDataContainer.WeaponSlot)i);
            var m = w.ModelId;
            var d = (Blade*)w.DrawData.DrawObject;
            if (d != null && d->ModelSetId != 0) m = new WeaponModelId { Id = d->ModelSetId, Type = d->SecondaryId, Variant = d->Variant, Stain0 = d->Stain0, Stain1 = d->Stain1 };
            look.Held[i] = (*(ulong*)&m).ToString();
        }
        return look;
    }

    public static unsafe void Dress(Character* c, RoleLook l)
    {
        if (l.Face.Length != 26 || l.Gear.Length != 10 || l.Held.Length != 2) return;
        c->ModelContainer.ModelCharaId = 0;
        var to = (byte*)&c->DrawData.CustomizeData;
        for (var i = 0; i < 26; i++) to[i] = (byte)l.Face[i];
        for (var i = 0; i < 10; i++) c->DrawData.EquipmentModelIds[i].Value = ulong.TryParse(l.Gear[i], out var g) ? g : 0;
        c->DrawData.IsHatHidden = false;
        c->DrawData.IsWeaponHidden = false;
        c->DrawData.IsVisorToggled = l.Visor;
        c->DrawData.SetGlasses(0, (ushort)(l.Glasses.Length > 0 ? l.Glasses[0] : 0));
        for (var i = 0; i < 2; i++)
        {
            var v = ulong.TryParse(l.Held[i], out var h) ? h : 0;
            c->DrawData.LoadWeapon((DrawDataContainer.WeaponSlot)i, *(WeaponModelId*)&v, 0, 0, 0, 0, false);
        }
    }

    /// <summary>Their mods, on whoever's been brought in as them and nobody else.</summary>
    public static unsafe System.Action? Wear(Character* c, QuestRole r)
    {
        if (r.Pack is not { } k || !Cfg.RoleMods.TryGetValue(item, out var m) || !m.Yes || Read(Dir(item, r.Id, k.Stamp)) is not { } p) return null;
        return MountLooks.Lend(c, p.Files, p.Changes, $"{r.Shown}'s look");
    }

    // ---------- what they say ----------

    private static readonly Dictionary<string, int> told = [];
    private static int from;
    public static void Begin() { told.Clear(); from = Duel.State?.Id is { Length: > 0 } id ? id.Aggregate(7, (a, c) => a * 31 + c) & 0xffff : Random.Shared.Next(1000); }

    /// <summary>One of the things they wrote for this moment, a different one each time and the same one on everybody's screen.</summary>
    public static void Say(QuestFoe f, string at, string move = "", string target = "")
    {
        if (For(f.Role) is not { } r) return;
        var l = r.Lines.Where(l => l.At == at && (at != "move" || l.Move.Equals(move, StringComparison.OrdinalIgnoreCase))).ToList();
        if (l.Count == 0 && at == "move") l = r.Lines.Where(l => l.At == at && l.Move == "").ToList();
        if (l.Count == 0) return;
        var key = $"{r.Id}|{at}|{l[0].Move}";
        var n = told[key] = told.GetValueOrDefault(key, from - 1) + 1;
        if (at is "move" or "hit" && Subtitles.Behind > 1) return;          // the battle's ahead of the words already
        Subtitles.Say(NameOf(f), Workshop.Fill(l[n % l.Count].Text.Replace("{target}", target)), "");
    }

    // ---------- their mods ----------

    public static string Folder => Path.Combine(Plugin.Pi.GetPluginConfigDirectory(), "quest mods");
    private static string Of(string item) => Path.Combine(Folder, Regex.Replace(item, "[^A-Za-z0-9-]", ""));
    private static string Dir(string item, string role, long stamp) => Path.Combine(Of(item), $"{role}-{stamp}");

    private sealed class Manifest { public Dictionary<string, string> Files { get; set; } = []; public string Changes { get; set; } = ""; }
    private static readonly Regex Game = new(@"^[a-z0-9_/.\-]{5,250}$"), Inside = new(@"^f/\d{1,5}\.[a-z0-9]{2,5}$");
    private static readonly HashSet<string> Kinds = [".mdl", ".mtrl", ".tex", ".atex", ".sklb", ".skp", ".phyb", ".eid", ".pap", ".tmb", ".avfx", ".scd", ".pbd", ".shpk", ".kdb", ".atch", ".imc", ".eqp", ".eqdp", ".est"];
    private const long Most = 95L * 1024 * 1024, MostOut = 700L * 1024 * 1024;

    private static Manifest? Read(string dir)
    {
        try
        {
            var f = Path.Combine(dir, "manifest.json");
            if (!File.Exists(f) || JsonSerializer.Deserialize<Manifest>(File.ReadAllText(f)) is not { } m) return null;
            return new Manifest { Changes = m.Changes, Files = m.Files.Where(x => Game.IsMatch(x.Key) && !x.Key.Contains("..")).Select(x => (x.Key, To: Inside.IsMatch(x.Value) ? Path.Combine(dir, x.Value.Replace('/', Path.DirectorySeparatorChar)) : Game.IsMatch(x.Value) && !x.Value.Contains("..") ? x.Value : "")).Where(x => x.To != "" && (!Path.IsPathRooted(x.To) || File.Exists(x.To))).ToDictionary(x => x.Key, x => x.To) };
        }
        catch (Exception e) { Plugin.Log.Debug("Commsphere quest: mods: " + e.Message); return null; }
    }

    /// <summary>What there is to ask about: nothing's fetched until you've said so.</summary>
    public sealed record Offer(string Item, string Name, List<QuestRole> Who) { public long Bytes => Who.Sum(w => w.Pack!.Bytes); public bool Adult => Who.Any(w => w.Pack!.Adult); }
    public static Offer? Asks { get; private set; }
    public static (string Item, string Name, long Bytes)? Tidy { get; private set; }
    public static string Getting { get; private set; } = "";
    private static bool busy;

    private static string MarkOf(IEnumerable<QuestRole> w) => string.Join(",", w.Select(r => $"{r.Id}-{r.Pack!.Stamp}").Order());

    private static void Mods(string id, string name)
    {
        var w = cast.Where(r => r.Pack != null).ToList();
        if (w.Count == 0 || !WinPoses.Penumbra) return;
        if (Cfg.RoleMods.TryGetValue(id, out var m) && m.For == MarkOf(w)) { if (m.Yes) Get(id); return; }
        Asks = new(id, name, w);
        Plugin.Parts.Open();
    }

    public static void Answer(bool yes)
    {
        if (Asks is not { } a) return;
        Asks = null;
        Cfg.RoleMods[a.Item] = new QuestMods { Yes = yes, For = MarkOf(a.Who), Name = a.Name };
        Cfg.Save();
        if (yes) Get(a.Item);
    }

    /// <summary>Changed your mind about it, from the Journal.</summary>
    public static void Change(string id, string name)
    {
        if (id != item || cast.Where(r => r.Pack != null).ToList() is not { Count: > 0 } w) return;
        Asks = new(id, name, w);
        Plugin.Parts.Open();
    }
    public static void Refuse(string id, string name) { if (id == item && cast.Where(r => r.Pack != null).ToList() is { Count: > 0 } w) { Cfg.RoleMods[id] = new QuestMods { For = MarkOf(w), Name = name }; Cfg.Save(); } }
    /// <summary>It has mods to have, or not: null when there's nothing to say about it.</summary>
    public static bool? Wanted(string id) => id == item && cast.Any(r => r.Pack != null) ? Cfg.RoleMods.GetValueOrDefault(id)?.Yes == true : null;

    private static void Get(string id)
    {
        if (busy) return;
        var w = cast.Where(r => r.Pack != null && !File.Exists(Path.Combine(Dir(id, r.Id, r.Pack.Stamp), "manifest.json"))).ToList();
        if (w.Count == 0) return;
        busy = true;
        Task.Run(async () =>
        {
            var any = false;
            foreach (var r in w)
                try
                {
                    var (dir, all) = (Dir(id, r.Id, r.Pack!.Stamp), Math.Max(1, r.Pack.Bytes));
                    Directory.CreateDirectory(Of(id));
                    // an older one of theirs isn't any use now
                    foreach (var old in Directory.GetDirectories(Of(id), r.Id + "-*")) Directory.Delete(old, true);
                    var zip = dir + ".zip";
                    await Plugin.Api.GetPack(r.Id, zip, Most + 1024, n => Getting = $"{r.Shown}'s mods, {n * 100 / all}%");
                    Getting = $"Unpacking {r.Shown}'s mods";
                    Unpack(zip, dir);
                    File.Delete(zip);
                    any = true;
                    Plugin.Log.Information($"Commsphere quest: {r.Shown}'s mods are here, {r.Pack.Bytes / 1048576.0:0.0} MB");
                }
                catch (Exception e) { Plugin.Log.Warning(e, "Commsphere quest: somebody's mods couldn't be fetched"); await Plugin.Framework.RunOnFrameworkThread(() => Plugin.Chat.Print($"[Commsphere] {r.Shown}'s mods couldn't be downloaded, so you'll see them without.")); }
            Getting = "";
            await Plugin.Framework.RunOnFrameworkThread(() => { busy = false; if (any) Cast.Refresh(); });
        });
    }

    private static void Unpack(string zip, string dir)
    {
        var part = dir + ".new";
        if (Directory.Exists(part)) Directory.Delete(part, true);
        Directory.CreateDirectory(Path.Combine(part, "f"));
        using (var z = ZipFile.OpenRead(zip))
        {
            long all = 0;
            var n = 0;
            foreach (var e in z.Entries)
            {
                if (e.FullName != "manifest.json" && (!Inside.IsMatch(e.FullName) || !Kinds.Contains(Path.GetExtension(e.FullName)))) continue;
                if (++n > 6000) throw new InvalidDataException("there are too many files in it");
                using var from = e.Open();
                using var to = File.Create(Path.Combine(part, e.FullName.Replace('/', Path.DirectorySeparatorChar)));
                var b = new byte[81920];
                for (int k; (k = from.Read(b)) > 0; to.Write(b, 0, k)) if ((all += k) > MostOut) throw new InvalidDataException("it's too big");
            }
        }
        if (!File.Exists(Path.Combine(part, "manifest.json"))) throw new InvalidDataException("it doesn't say what's in it");
        Directory.Move(part, dir);
    }

    private static readonly Dictionary<string, (DateTime At, long N)> sizes = [];
    /// <summary>How much is kept for a quest. It's asked every frame, so it's only counted now and then.</summary>
    public static long Kept(string id)
    {
        if (sizes.TryGetValue(id, out var s) && DateTime.UtcNow < s.At) return s.N;
        var n = Count(id);
        sizes[id] = (DateTime.UtcNow.AddSeconds(5), n);
        return n;
    }
    private static long Count(string id) { try { var d = new DirectoryInfo(Of(id)); return d.Exists ? d.EnumerateFiles("*", SearchOption.AllDirectories).Sum(f => f.Length) : 0; } catch { return 0; } }

    private static (DateTime At, List<(string Item, string Name, long Bytes)> L) kept;
    public static List<(string Item, string Name, long Bytes)> All()
    {
        if (DateTime.UtcNow < kept.At) return kept.L;
        kept = (DateTime.UtcNow.AddSeconds(4), []);
        try { if (Directory.Exists(Folder)) foreach (var d in Directory.GetDirectories(Folder)) { var id = Path.GetFileName(d); if (Kept(id) is > 0 and var n) kept.L.Add((id, Cfg.RoleMods.GetValueOrDefault(id)?.Name is { Length: > 0 } s ? s : "A quest", n)); } }
        catch (Exception e) { Plugin.Log.Debug("Commsphere quest: mods: " + e.Message); }
        return kept.L;
    }

    /// <summary>Takes what was downloaded for a quest off this PC. Only ever that: nobody's own mods are anywhere near it.</summary>
    public static void Delete(string id)
    {
        if (id == "") return;
        Cast.Refresh();
        try { if (Directory.Exists(Of(id))) Directory.Delete(Of(id), true); Plugin.Log.Information($"Commsphere quest: the mods for {id} are deleted"); }
        catch (Exception e) { Plugin.Log.Warning(e, "Commsphere quest: some of its mods couldn't be deleted"); Plugin.Chat.Print("[Commsphere] Some of those files are in use. Try again in a moment."); }
        Cfg.RoleMods.Remove(id);
        Cfg.Save();
        kept = default;
        sizes.Clear();
    }

    /// <summary>A quest's over: what was fetched for it can go.</summary>
    public static void Finished(QuestProgress p)
    {
        if (Count(p.ItemId) is not (> 0 and var n)) return;
        if (Cfg.RoleModsDrop) { var id = p.ItemId; Plugin.Framework.RunOnTick(() => Delete(id), TimeSpan.FromSeconds(8)); return; }
        Tidy = (p.ItemId, p.Quest?.Name ?? "the quest", n);
        Plugin.Parts.Open();
    }
    public static void Tidied(bool gone) { if (Tidy is { } t && gone) Delete(t.Item); Tidy = null; }

    // ---------- your own part ----------

    /// <summary>What you're wearing of mods, in one file to send. Null if there's nothing.</summary>
    public static (string File, int Count)? Pack(Dictionary<string, HashSet<string>> worn, string changes)
    {
        var all = new List<(string Game, string Real)>();
        foreach (var (real, names) in worn)
            foreach (var g in names)
            {
                var (game, path) = (g.ToLowerInvariant(), real.StartsWith('|') && real.Split('|', 3) is { Length: 3 } s ? s[2] : real);
                if (!Game.IsMatch(game) || game.StartsWith("ui/") || !Kinds.Contains(Path.GetExtension(game)) || path.Replace('\\', '/').Equals(game, StringComparison.OrdinalIgnoreCase)) continue;
                all.Add((game, path));
            }
        if (all.Count == 0) return null;
        var file = Path.Combine(Path.GetTempPath(), $"commsphere-{Guid.NewGuid():N}.zip");
        var m = new Manifest { Changes = changes };
        using (var z = ZipFile.Open(file, ZipArchiveMode.Create))
        {
            var had = new Dictionary<string, string>();
            foreach (var (game, real) in all)
            {
                if (!Path.IsPathRooted(real)) { m.Files[game] = real.Replace('\\', '/').ToLowerInvariant(); continue; }
                if (!had.TryGetValue(real, out var to))
                {
                    if (!File.Exists(real)) continue;
                    had[real] = to = $"f/{had.Count}{Path.GetExtension(game)}";
                    z.CreateEntryFromFile(real, to, CompressionLevel.Optimal);
                }
                m.Files[game] = to;
            }
            using var w = new StreamWriter(z.CreateEntry("manifest.json").Open());
            w.Write(JsonSerializer.Serialize(m));
        }
        if (new FileInfo(file).Length is > Most and var big) { File.Delete(file); throw new ApiException($"What you're wearing comes to {big / 1048576} MB, and 95 MB is the most that can be sent. Take something off and try again."); }
        return (file, m.Files.Count);
    }

    public static (Dictionary<string, HashSet<string>> Worn, string Changes)? Worn()
    {
        if (!WinPoses.Penumbra || Plugin.Ot.LocalPlayer is not { } me) return null;
        try
        {
            var f = Plugin.Pi.GetIpcSubscriber<ushort[], Dictionary<string, HashSet<string>>?[]>("Penumbra.GetGameObjectResourcePaths.V5").InvokeFunc([me.ObjectIndex]);
            return f.Length > 0 && f[0] is { } w ? (w, Plugin.Pi.GetIpcSubscriber<int, string>("Penumbra.GetMetaManipulations.V5").InvokeFunc(me.ObjectIndex)) : null;
        }
        catch (Exception e) { Plugin.Log.Warning(e, "Commsphere quest: your mods"); return null; }
    }

    /// <summary>The moves you'd fight with, as you have them set up now.</summary>
    public static List<RoleMove> Moves() => UI.BattleSetupWindow.Mine().Moves.Where(m => m.Kind is not (MoveKind.Item or MoveKind.Switch or MoveKind.Summon or MoveKind.Defend)).OrderBy(m => m.Kind == MoveKind.Attack ? 0 : m.Kind == MoveKind.Overdrive ? 1 : 2).Take(24).Select(RoleMove.From).ToList();

    /// <summary>Something you wrote while you were playing one yourself. It's only kept here, for you to pick from.</summary>
    public static void Wrote(string role, string move, string text)
    {
        if (role == "" || text.Trim() == "") return;
        if (!Cfg.RolePosts.TryGetValue(role, out var l)) Cfg.RolePosts[role] = l = [];
        l.Add(new RoleLine { At = "move", Move = move, Text = text.Trim() is { Length: > 400 } t ? t[..400] : text.Trim() });
        if (l.Count > 40) l.RemoveRange(0, l.Count - 40);
        Cfg.Save();
    }

    private static int told_ = -1;
    /// <summary>The check-in said how many people are waiting for an answer.</summary>
    public static void Waiting(int n) { if (n > told_ && n > 0) ChatLinks.Say(n == 1 ? "Someone wants you in their quest." : $"{n} people want you in their quests.", "Answer", "parts"); told_ = n; }
}
