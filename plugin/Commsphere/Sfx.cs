using NAudio.Vorbis;
using NAudio.Wave;
using NAudio.Wave.SampleProviders;

namespace Commsphere;

/// <summary>
/// Menu sounds, Blitzball-menu style. Picking an option plays move (nothing plays on hover);
/// confirm plays when something actually got done (saved, posted, uploaded); back, error and a few extras.
/// Sound files live in the plugin's Sounds folder (or a folder picked in Settings), named after
/// the sound: move, confirm, back, error, open, onair, offair (.wav, .ogg, .mp3 or .aiff).
/// A missing file just means silence for that sound (open falls back to confirm, onair/offair too).
/// </summary>
public static class Sfx
{
    public enum Kind { None, Move, Confirm, Back, Error, Open, OnAir, OffAir }

    private static readonly string[] Extensions = [".wav", ".ogg", ".mp3", ".aiff"];
    private static readonly WaveFormat MixFormat = WaveFormat.CreateIeeeFloatWaveFormat(44100, 2);
    private static readonly Dictionary<Kind, float[]?> clips = [];
    private static readonly object gate = new();
    private static WaveOutEvent? output;
    private static MixingSampleProvider? mixer;
    private static string loadedFrom = "";

    // one sound per frame, the most important one wins
    private static volatile int pending;
    private static uint hoverThisFrame, hoverLastFrame;
    private static DateTime lastMove = DateTime.MinValue;

    public static string Folder
    {
        get
        {
            var custom = Plugin.Config.SoundFolder.Trim();
            if (custom != "" && Directory.Exists(custom))
                return custom;
            return Path.Combine(Plugin.Pi.AssemblyLocation.DirectoryName ?? "", "Sounds");
        }
    }

    /// <summary>Ask for a sound this frame. Error beats Back beats Confirm beats Move.</summary>
    public static void Request(Kind k)
    {
        if (Rank(k) >= Rank((Kind)pending))
            pending = (int)k;
    }

    private static int Rank(Kind k) => k switch
    {
        Kind.None => 0,
        Kind.Move => 1,
        Kind.Confirm => 2,
        Kind.Open => 3,
        Kind.Back => 4,
        Kind.OnAir or Kind.OffAir => 5,
        _ => 6,   // Error
    };

    /// <summary>Called for each hovered menu item; a newly hovered one makes the cursor sound.</summary>
    public static void Hover(uint id)
    {
        if (id != 0) hoverThisFrame = id;
    }

    /// <summary>Plays this frame's sound. Called once a frame, after the windows draw.</summary>
    public static void Flush()
    {
        if (hoverThisFrame != 0 && hoverThisFrame != hoverLastFrame && pending == 0 && (DateTime.UtcNow - lastMove).TotalMilliseconds > 45)
        {
            pending = (int)Kind.Move;
            lastMove = DateTime.UtcNow;
        }
        hoverLastFrame = hoverThisFrame;
        hoverThisFrame = 0;

        var k = (Kind)pending;
        pending = 0;
        if (k == Kind.None || !Plugin.Config.Sounds || Plugin.Config.SoundVolume <= 0)
            return;
        Play(k);
    }

    public static void Play(Kind k)
    {
        try
        {
            var data = Clip(k) ?? (k is Kind.Open or Kind.OnAir or Kind.OffAir ? Clip(Kind.Confirm) : null);
            if (data == null)
                return;
            EnsureOutput();
            // the cursor sound plays constantly, so it sits a little lower than the rest
            var gain = Math.Clamp(Plugin.Config.SoundVolume, 0f, 1f) * (k == Kind.Move ? 0.75f : 1f);
            mixer?.AddMixerInput(new ClipPlayer(data, gain));
        }
        catch (Exception e)
        {
            Plugin.Log.Debug("Commsphere sound: " + e.Message);
        }
    }

    /// <summary>Forget loaded sounds, e.g. after the folder changes.</summary>
    public static void Reload()
    {
        lock (gate)
            clips.Clear();
    }

    public static IEnumerable<(Kind Kind, string? File)> Found()
    {
        foreach (var k in Enum.GetValues<Kind>().Where(k => k != Kind.None))
            yield return (k, FindFile(k));
    }

    private static string? FindFile(Kind k)
    {
        var folder = Folder;
        if (!Directory.Exists(folder))
            return null;
        var name = k.ToString().ToLowerInvariant();
        foreach (var ext in Extensions)
        {
            var p = Path.Combine(folder, name + ext);
            if (File.Exists(p))
                return p;
        }
        return null;
    }

    private static float[]? Clip(Kind k)
    {
        lock (gate)
        {
            if (loadedFrom != Folder)
            {
                clips.Clear();
                loadedFrom = Folder;
            }
            if (clips.TryGetValue(k, out var have))
                return have;
            float[]? data = null;
            var file = FindFile(k);
            if (file != null)
            {
                try
                {
                    data = Load(file);
                }
                catch (Exception e)
                {
                    Plugin.Log.Warning($"Commsphere: couldn't read sound {Path.GetFileName(file)}: {e.Message}");
                }
            }
            clips[k] = data;
            return data;
        }
    }

    /// <summary>Decode a file to 44.1 kHz stereo floats, kept in memory so it plays instantly.</summary>
    private static float[] Load(string file)
    {
        WaveStream reader = Path.GetExtension(file).Equals(".ogg", StringComparison.OrdinalIgnoreCase)
            ? new VorbisWaveReader(file)
            : new AudioFileReader(file);
        using (reader)
        {
            ISampleProvider sp = (ISampleProvider)reader;
            if (sp.WaveFormat.Channels == 1)
                sp = new MonoToStereoSampleProvider(sp);
            else if (sp.WaveFormat.Channels > 2)
                throw new InvalidDataException("use a mono or stereo file");
            if (sp.WaveFormat.SampleRate != MixFormat.SampleRate)
                sp = new WdlResamplingSampleProvider(sp, MixFormat.SampleRate);
            var all = new List<float>(MixFormat.SampleRate * 2);
            var buf = new float[8192];
            int n;
            while ((n = sp.Read(buf, 0, buf.Length)) > 0 && all.Count < MixFormat.SampleRate * 2 * 10)
                all.AddRange(buf.AsSpan(0, n).ToArray());
            // loud files are turned down on load (peak about -9 dBFS), so a custom sound can't blast anyone
            var data = all.ToArray();
            var peak = 0f;
            foreach (var v in data) peak = Math.Max(peak, Math.Abs(v));
            if (peak > 0.35f)
                for (var i = 0; i < data.Length; i++) data[i] *= 0.35f / peak;
            return data;
        }
    }

    private static void EnsureOutput()
    {
        if (output != null)
            return;
        mixer = new MixingSampleProvider(MixFormat) { ReadFully = true };
        output = new WaveOutEvent { DesiredLatency = 80 };
        output.Init(mixer);
        output.Play();
    }

    public static void Dispose()
    {
        try
        {
            output?.Stop();
            output?.Dispose();
        }
        catch
        {
            // shutting down
        }
        output = null;
        mixer = null;
    }

    private sealed class ClipPlayer(float[] data, float volume) : ISampleProvider
    {
        private int pos;
        public WaveFormat WaveFormat => MixFormat;

        public int Read(float[] buffer, int offset, int count)
        {
            var n = Math.Min(count, data.Length - pos);
            for (var i = 0; i < n; i++)
                buffer[offset + i] = Math.Clamp(data[pos + i] * volume, -0.5f, 0.5f);
            pos += n;
            return n;
        }
    }
}
