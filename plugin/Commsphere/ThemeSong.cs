namespace Commsphere;

/// <summary>
/// Theme songs. A profile can name one of the game's own tracks, played through the Orchestrion plugin
/// (the game's music, at the game's music volume), and/or a link to the song on a music site, which
/// only ever opens in the viewer's browser after they say so. Nothing is downloaded or played from the link.
/// </summary>
public static class ThemeSong
{
    public sealed class OrchStrings
    {
        public string Name = "";
        public string AlternateName = "";
        public string Locations = "";
    }

    // the shape Orchestrion hands out; IPC converts its own Song type to this one field by field
    public sealed class OrchSong
    {
        public int Id;
        public Dictionary<string, OrchStrings> Strings = new();
    }

    public sealed record Track(int Id, string Name, string Where);

    private static List<Track>? tracks;
    private static DateTime tracksTried = DateTime.MinValue;
    private static bool? present;
    private static DateTime presentChecked = DateTime.MinValue;

    // the theme we started, and the last frame a profile showing it was on screen
    public static string PlayingKey { get; private set; } = "";
    public static int PlayingId { get; private set; }
    private static DateTime lastShown;

    /// <summary>True when Orchestrion is installed and answering (checked at most every 5 seconds).</summary>
    public static bool Orchestrion
    {
        get
        {
            if (present is { } p && (DateTime.UtcNow - presentChecked).TotalSeconds < 5)
                return p;
            presentChecked = DateTime.UtcNow;
            try
            {
                Plugin.Pi.GetIpcSubscriber<int>("Orch.CurrentSong").InvokeFunc();
                present = true;
            }
            catch
            {
                present = false;
            }
            return present.Value;
        }
    }

    /// <summary>The game track playing right now (0 if none, or Orchestrion isn't there).</summary>
    public static int Current()
    {
        try
        {
            return Plugin.Pi.GetIpcSubscriber<int>("Orch.CurrentSong").InvokeFunc();
        }
        catch
        {
            return 0;
        }
    }

    /// <summary>Every track Orchestrion knows, with names. Loaded once; empty if Orchestrion isn't there.</summary>
    public static IReadOnlyList<Track> Tracks()
    {
        if (tracks != null)
            return tracks;
        if ((DateTime.UtcNow - tracksTried).TotalSeconds < 10)
            return [];
        tracksTried = DateTime.UtcNow;
        try
        {
            var all = Plugin.Pi.GetIpcSubscriber<List<OrchSong>>("Orch.AllSongInfo").InvokeFunc();
            tracks = all.Where(s => s.Id > 0)
                .Select(s =>
                {
                    var st = s.Strings.TryGetValue("en", out var en) ? en : s.Strings.Values.FirstOrDefault() ?? new OrchStrings();
                    return new Track(s.Id, st.Name.Trim(), st.Locations.Trim());
                })
                .Where(t => t.Name != "")
                .OrderBy(t => t.Name, StringComparer.OrdinalIgnoreCase)
                .ToList();
        }
        catch (Exception e)
        {
            Plugin.Log.Debug("Commsphere: no Orchestrion song list: " + e.Message);
        }
        return tracks ?? [];
    }

    public static string NameOf(int id, string fallback = "") =>
        id <= 0 ? "" : Tracks().FirstOrDefault(t => t.Id == id)?.Name ?? (fallback != "" ? fallback : $"Track {id}");

    /// <summary>Play a profile's theme. `key` says whose it is, so leaving that profile stops it.</summary>
    public static bool Play(string key, int id)
    {
        if (id <= 0)
            return false;
        try
        {
            Plugin.Pi.GetIpcSubscriber<int, bool>("Orch.PlaySong").InvokeFunc(id);
            PlayingKey = key;
            PlayingId = id;
            lastShown = DateTime.UtcNow;
            return true;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>Stop our theme and hand the music back to the game (only if we were the ones playing).</summary>
    public static void Stop()
    {
        if (PlayingId == 0)
            return;
        PlayingKey = "";
        PlayingId = 0;
        try
        {
            Plugin.Pi.GetIpcSubscriber<int, bool>("Orch.PlaySong").InvokeFunc(0);
        }
        catch
        {
            // Orchestrion went away; nothing to stop
        }
    }

    public static bool IsPlaying(string key) => PlayingId != 0 && PlayingKey == key;

    /// <summary>Called each frame a profile with this key is on screen.</summary>
    public static void Shown(string key)
    {
        if (key == PlayingKey)
            lastShown = DateTime.UtcNow;
    }

    /// <summary>Once a frame: the theme stops shortly after its profile is closed or you move to someone else's.</summary>
    public static void Tick()
    {
        if (PlayingId != 0 && (DateTime.UtcNow - lastShown).TotalSeconds > 1.0)
            Stop();
    }

    // ---------- links ----------

    private static readonly (string Host, string Name)[] Sites =
    [
        ("youtube.com", "YouTube"), ("youtu.be", "YouTube"), ("music.youtube.com", "YouTube Music"),
        ("soundcloud.com", "SoundCloud"), ("on.soundcloud.com", "SoundCloud"),
        ("open.spotify.com", "Spotify"), ("spotify.link", "Spotify"),
        ("bandcamp.com", "Bandcamp"), ("music.apple.com", "Apple Music"),
        ("tidal.com", "TIDAL"), ("deezer.com", "Deezer"), ("nicovideo.jp", "Niconico"),
    ];

    /// <summary>The music site a link points at, or "" if it isn't an https link to one of them.</summary>
    public static string SiteOf(string url)
    {
        if (!Uri.TryCreate(url.Trim(), UriKind.Absolute, out var u) || u.Scheme != Uri.UriSchemeHttps || u.UserInfo != "")
            return "";
        var host = u.Host.ToLowerInvariant();
        if (host.StartsWith("www.")) host = host[4..];
        if (host.StartsWith("m.")) host = host[2..];
        foreach (var (h, name) in Sites)
            if (host == h || host.EndsWith("." + h))
                return name;
        return "";
    }

    public static string SiteList => string.Join(", ", Sites.Select(s => s.Name).Distinct());
}
