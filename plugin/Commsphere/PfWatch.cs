using System.Text.RegularExpressions;
using Dalamud.Game.Gui.PartyFinder.Types;

namespace Commsphere;

/// <summary>
/// Party Finder: whenever your game receives Party Finder listings (you browsing PF as usual),
/// the RP-looking ones are shared with your Commsphere server. Everyone then sees them in the
/// LFRP board without opening Party Finder themselves. Nothing here asks the game servers for anything.
/// </summary>
public static class PfWatch
{
    // a quick first check; the server does the real tagging
    private static readonly Regex LooksRp = new(
        @"\b(rp|rping|lfrp|ic|role[\s-]?play\w*|venues?|clubs?|tavern|lounge|bar|caf[eé]|tea ?house|bath ?house|theat(er|re)|gallery|walk[\s-]?(ups?|ins?)|storyline|campaign|tarot|blitzball|gpose|djs?|rave|auction)\b",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly Dictionary<ulong, object> Queue = [];
    private static readonly Dictionary<ulong, DateTime> Sent = [];
    private static readonly object Gate = new();
    private static DateTime lastFlush = DateTime.MinValue;
    private static bool sending;

    // what happened this session, shown under Settings > Menus & Chat so it's clear whether sharing works
    public static int Seen, Shared, Accepted;
    public static string LastError = "";
    public static DateTime LastSent = DateTime.MinValue;

    // the no-duty listings that are plainly about combat or selling things, not the social scene
    private static readonly Regex NotSocial = new(
        @"\b(static|prog|savage|ultimate|extreme|unreal|criterion|reclears?|clears?|carry|carries|farm(ing)?|gil|wts|wtb|selling|parse|fresh|blind|duty|raid|dungeon|exp|leveling|levelling|map|maps|treasure|hunt train|fate)\b",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    public static void Init() => Plugin.Pf.ReceiveListing += OnListing;

    public static void Dispose() => Plugin.Pf.ReceiveListing -= OnListing;

    private static void OnListing(IPartyFinderListing l, IPartyFinderListingEventArgs args)
    {
        try
        {
            if (!Plugin.Config.SharePartyFinder)
                return;
            Seen++;
            var text = PlainText.Clean(l.Description.TextValue);
            // RP words anywhere, or a listing with no duty at all (Party Finder's social corner: venues, FCs, events)
            var noDuty = l.RawDuty == 0;
            if (string.IsNullOrWhiteSpace(text) || !(LooksRp.IsMatch(text) || (noDuty && !NotSocial.IsMatch(text))))
                return;
            Everyone.Add(PlainText.Clean(l.Name.TextValue), l.HomeWorld.Value.Name.ExtractText());
            lock (Gate)
            {
                if (Sent.TryGetValue(l.Id, out var when) && (DateTime.UtcNow - when).TotalMinutes < 10)
                    return;
                var world = l.CurrentWorld.Value;
                Queue[l.Id] = new
                {
                    id = l.Id.ToString(),   // 64-bit: sent as text so nothing rounds it
                    dc = DcOf(world.Name.ExtractText()) is { Length: > 0 } known ? known : world.DataCenter.Value.Name.ExtractText(),
                    name = PlainText.Clean(l.Name.TextValue),
                    homeWorld = l.HomeWorld.Value.Name.ExtractText(),
                    world = world.Name.ExtractText(),
                    description = text,
                    category = l.Category.ToString(),
                    secondsLeft = (int)l.SecondsRemaining,
                    noDuty,
                };
            }
        }
        catch (Exception e)
        {
            Plugin.Log.Debug("Commsphere PF: " + e.Message);
        }
    }

    /// <summary>Called from the framework update: sends what's queued every 15 seconds.</summary>
    public static void Tick()
    {
        if (sending || (DateTime.UtcNow - lastFlush).TotalSeconds < 15 || !Plugin.Session.SignedIn)
            return;
        List<KeyValuePair<ulong, object>> batch;
        lock (Gate)
        {
            if (Queue.Count == 0)
                return;
            batch = Queue.Take(50).ToList();
            foreach (var kv in batch)
            {
                Queue.Remove(kv.Key);
                Sent[kv.Key] = DateTime.UtcNow;
            }
            if (Sent.Count > 2000)
                foreach (var old in Sent.Where(kv => (DateTime.UtcNow - kv.Value).TotalMinutes > 30).Select(kv => kv.Key).ToList())
                    Sent.Remove(old);
        }
        lastFlush = DateTime.UtcNow;
        sending = true;
        Task.Run(async () =>
        {
            try
            {
                var r = await Plugin.Api.SharePartyFinder(batch.Select(kv => kv.Value).ToList());
                Shared += batch.Count;
                if (r.TryGetProperty("kept", out var k) && k.TryGetInt32(out var kept)) Accepted += kept;
                LastError = "";
                LastSent = DateTime.UtcNow;
            }
            catch (Exception e)
            {
                LastError = e.Message;
                Plugin.Log.Warning("Commsphere PF share failed: " + e.Message);
                // put them back so the next try sends them again
                lock (Gate)
                    foreach (var kv in batch) { Sent.Remove(kv.Key); Queue.TryAdd(kv.Key, kv.Value); }
            }
            finally
            {
                sending = false;
            }
        });
    }

    /// <summary>The data center you're on right now (Party Finder is per data center).</summary>
    // world -> data centre, so we don't depend on the game sheet's data-centre link (it gave the wrong answer)
    private static readonly Dictionary<string, string> WorldDc = Build(
        ("Aether", "Adamantoise Cactuar Faerie Gilgamesh Jenova Midgardsormr Sargatanas Siren"),
        ("Crystal", "Balmung Brynhildr Coeurl Diabolos Goblin Malboro Mateus Zalera"),
        ("Primal", "Behemoth Excalibur Exodus Famfrit Hyperion Lamia Leviathan Ultros"),
        ("Dynamis", "Cuchulainn Golem Halicarnassus Kraken Maduin Marilith Rafflesia Seraph"),
        ("Chaos", "Cerberus Louisoix Moogle Omega Phantom Ragnarok Sagittarius Spriggan"),
        ("Light", "Alpha Lich Odin Phoenix Raiden Shiva Twintania Zodiark"),
        ("Materia", "Bismarck Ravana Sephirot Sophia Zurvan"),
        ("Elemental", "Aegis Atomos Carbuncle Garuda Gungnir Kujata Tonberry Typhon"),
        ("Gaia", "Alexander Bahamut Durandal Fenrir Ifrit Ridill Tiamat Ultima"),
        ("Mana", "Anima Asura Chocobo Hades Ixion Masamune Pandaemonium Titan"),
        ("Meteor", "Belias Mandragora Ramuh Shinryu Unicorn Valefor Yojimbo Zeromus"));

    private static Dictionary<string, string> Build(params (string Dc, string Worlds)[] dcs)
    {
        var d = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (dc, worlds) in dcs)
            foreach (var w in worlds.Split(' '))
                d[w] = dc;
        return d;
    }

    /// <summary>A world's data centre: the list above, then what Party Finder listings say, then the game sheet.</summary>
    public static string DcOf(string world, IEnumerable<PfListing>? seen = null)
    {
        if (world == "") return "";
        if (WorldDc.TryGetValue(world, out var dc)) return dc;
        var fromListings = seen?.FirstOrDefault(p => p.Dc != "" && p.World.Equals(world, StringComparison.OrdinalIgnoreCase))?.Dc;
        return fromListings ?? "";
    }

    private static string WorldName(bool home)
    {
        try
        {
            var p = Plugin.Ot.LocalPlayer;
            if (p == null) return "";
            return (home ? p.HomeWorld : p.CurrentWorld).Value.Name.ExtractText();
        }
        catch
        {
            return "";
        }
    }

    private static string SheetDc(bool home)
    {
        try
        {
            var p = Plugin.Ot.LocalPlayer;
            if (p == null) return "";
            return (home ? p.HomeWorld : p.CurrentWorld).Value.DataCenter.Value.Name.ExtractText();
        }
        catch
        {
            return "";
        }
    }

    /// <summary>The data centre of the character's home world (where they live, not where they're visiting).</summary>
    public static string HomeDataCenter(IEnumerable<PfListing>? seen = null)
    {
        var dc = DcOf(WorldName(true), seen);
        return dc != "" ? dc : SheetDc(true);
    }

    /// <summary>The data centre the character is on right now (its Party Finder is the one they can join).</summary>
    public static string MyDataCenter(IEnumerable<PfListing>? seen = null)
    {
        var dc = DcOf(WorldName(false), seen);
        return dc != "" ? dc : SheetDc(false);
    }
}
