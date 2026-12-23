using System.Security.Cryptography;
using System.Text;
using Dalamud.Interface.Textures.TextureWraps;

namespace Commsphere.UI;

/// <summary>
/// Downloads Lodestone portraits and face icons once, keeps them on disk and as textures.
/// Only Square Enix's Lodestone image hosts are allowed.
/// </summary>
public static class ImageCache
{
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(20) };
    private static readonly Dictionary<string, IDalamudTextureWrap?> Ready = new();
    private static readonly HashSet<string> Loading = new();
    private static readonly object Gate = new();

    // Lodestone image hosts, plus your own Commsphere server (uploaded portraits)
    private static bool Allowed(string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var u) || u.Scheme != "https")
            return false;
        if (u.Host.EndsWith(".finalfantasyxiv.com", StringComparison.OrdinalIgnoreCase))
            return true;
        return Uri.TryCreate(Plugin.Config.ServerUrl.Trim(), UriKind.Absolute, out var server) &&
               u.Host.Equals(server.Host, StringComparison.OrdinalIgnoreCase) && u.AbsolutePath.StartsWith("/img/pic/");
    }

    /// <summary>The picture to show for someone: their uploaded one if they have it, else their Lodestone portrait.</summary>
    public static string PortraitUrl(Status s, Card? card = null)
    {
        var server = Plugin.Config.ServerUrl.Trim().TrimEnd('/');
        if (card != null && card.Picture.StartsWith("/img/")) return server + card.Picture;   // the card's own picture
        if (s.Picture.StartsWith("/img/")) return server + s.Picture;                        // the character's screenshot
        return s.Portrait;                                                                   // the Lodestone portrait
    }

    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, bool> Clear = new();

    /// <summary>Whether a picture has see-through parts (a cut-out). Null until it has been loaded.</summary>
    public static bool? SeeThrough(string? url) => url != null && Clear.TryGetValue(url, out var v) ? v : null;

    /// <summary>More than a stray pixel of it is see-through. The very edge doesn't count: resizing softens that.</summary>
    public static bool HasClear(System.Drawing.Bitmap img)
    {
        int seen = 0, clear = 0;
        for (var y = 4; y < img.Height - 4; y += 4)
            for (var x = 4; x < img.Width - 4; x += 4)
            {
                seen++;
                if (img.GetPixel(x, y).A < 200) clear++;
            }
        return clear * 200 > seen;   // over half a percent
    }

    /// <summary>Forget a picture (after uploading a new one).</summary>
    public static void Forget(string url)
    {
        lock (Gate)
        {
            foreach (var k in Ready.Keys.Where(k => k == url || k.StartsWith(url + "@")).ToList())
                if (Ready.Remove(k, out var w)) w?.Dispose();
        }
    }

    private static string FileFor(string url)
    {
        var dir = Path.Combine(Plugin.Pi.ConfigDirectory.FullName, "portraits");
        Directory.CreateDirectory(dir);
        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(url)))[..24];
        return Path.Combine(dir, hash + ".jpg");
    }

    /// <summary>The texture for this image, or null while it downloads (or if it can't be shown).</summary>
    public static IDalamudTextureWrap? Get(string? url) => Load(url, url, bytes => bytes);

    /// <summary>
    /// The image made small with proper smoothing, for drawing at about this many pixels.
    /// The graphics card shrinks a big picture by skipping pixels, which looks jagged; this doesn't.
    /// The picture is cropped from the top to the box's shape first, like the portrait frames.
    /// </summary>
    public static IDalamudTextureWrap? GetSmall(string? url, int width, int height)
    {
        if (width < 8 || height < 8) return Get(url);
        // made at twice the size, so it still looks sharp on high-DPI screens and with UI scale
        int w = width * 2, h = height * 2;
        return Load(url, $"{url}@{w}x{h}", bytes =>
        {
            using var src = new System.Drawing.Bitmap(new MemoryStream(bytes));
            var srcH = Math.Min(src.Height, (int)Math.Round(src.Width * (double)h / w));
            var srcW = Math.Min(src.Width, (int)Math.Round(srcH * (double)w / h));
            using var dst = new System.Drawing.Bitmap(w, h);
            using (var g = System.Drawing.Graphics.FromImage(dst))
            {
                g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
                g.PixelOffsetMode = System.Drawing.Drawing2D.PixelOffsetMode.HighQuality;
                g.DrawImage(src, new System.Drawing.Rectangle(0, 0, w, h), new System.Drawing.Rectangle((src.Width - srcW) / 2, 0, srcW, srcH), System.Drawing.GraphicsUnit.Pixel);
            }
            Clear[url!] = HasClear(dst);
            using var ms = new MemoryStream();
            dst.Save(ms, System.Drawing.Imaging.ImageFormat.Png);
            return ms.ToArray();
        });
    }

    /// <summary>Where a picture's close-up was taken from: its middle and width, as parts of the picture.</summary>
    public static readonly System.Collections.Concurrent.ConcurrentDictionary<string, float[]> Framed = new();

    /// <summary>
    /// A close-up of someone's eyes from their picture, forehead to mouth, at twice the size asked for. Where no face can be
    /// found (a mask, a landscape), it's a wide slice from near the top instead.
    /// </summary>
    public static IDalamudTextureWrap? GetFace(string? url, int width, int height, float[]? frame = null)
    {
        if (frame is not { Length: 3 }) frame = null;
        int w = width * 2, h = height * 2;
        return Load(url, $"{url}@face{w}x{h}{(frame == null ? "" : FormattableString.Invariant($" {frame[0]:0.000} {frame[1]:0.000} {frame[2]:0.000}"))}", bytes =>
        {
            using var src = new System.Drawing.Bitmap(new MemoryStream(bytes));
            var k = 1f;
            FaceFinder.Face? face = null;
            // most pictures are head and shoulders; a second, sharper look finds the small face of a full-body one
            foreach (var most in new[] { 480f, 1000f })
            {
                if (frame != null || face != null || most > 480 && Math.Max(src.Width, src.Height) <= 480) break;
                k = Math.Min(1f, most / Math.Max(src.Width, src.Height));
                int sw = Math.Max(1, (int)(src.Width * k)), sh = Math.Max(1, (int)(src.Height * k));
                using var small = Drawn(src, new System.Drawing.RectangleF(0, 0, src.Width, src.Height), sw, sh, System.Drawing.Color.Gray);
                var grey = new byte[sw * sh];
                for (var y = 0; y < sh; y++)
                    for (var x = 0; x < sw; x++)
                    {
                        var c = small.GetPixel(x, y);
                        grey[y * sw + x] = (byte)(0.299f * c.R + 0.587f * c.G + 0.114f * c.B);
                    }
                try { face = FaceFinder.Find(grey, sw, sh, Path.Combine(Plugin.Pi.AssemblyLocation.DirectoryName ?? "", "Faces"), most > 480); }
                catch (Exception e) { Plugin.Log.Debug("Commsphere: no face models: " + e.Message); break; }
            }
            float cw, ch, cx, cy;
            if (frame != null) { cw = src.Width * frame[2]; ch = cw * h / w; cx = src.Width * frame[0]; cy = src.Height * frame[1]; }
            else if (face is { } f) { cw = f.Width / k; ch = cw * h / w; cx = f.X / k + cw * 0.07f; cy = f.Y / k + ch * 0.20f; }   // as FFX frames them: eyes 30% down and a touch left, mouth near the foot
            else { cw = src.Width * 0.62f; ch = cw * h / w; cx = src.Width / 2f; cy = src.Height * 0.07f + ch / 2; }
            if (frame == null) Framed[url!] = [cx / src.Width, cy / src.Height, cw / src.Width];
            // cut-outs get a plain dusk-blue backing, like a portrait's
            using var dst = Drawn(src, new System.Drawing.RectangleF(cx - cw / 2, cy - ch / 2, cw, ch), w, h, System.Drawing.Color.FromArgb(118, 126, 160));
            using var ms = new MemoryStream();
            dst.Save(ms, System.Drawing.Imaging.ImageFormat.Png);
            return ms.ToArray();
        });
    }

    /// <summary>Part of a picture, resized smoothly over a plain colour.</summary>
    private static System.Drawing.Bitmap Drawn(System.Drawing.Bitmap src, System.Drawing.RectangleF part, int w, int h, System.Drawing.Color back)
    {
        var dst = new System.Drawing.Bitmap(w, h);
        using var g = System.Drawing.Graphics.FromImage(dst);
        g.Clear(back);
        g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
        g.PixelOffsetMode = System.Drawing.Drawing2D.PixelOffsetMode.HighQuality;
        g.DrawImage(src, new System.Drawing.RectangleF(0, 0, w, h), part, System.Drawing.GraphicsUnit.Pixel);
        return dst;
    }

    private static IDalamudTextureWrap? Load(string? url, string? key, Func<byte[], byte[]> prepare)
    {
        if (string.IsNullOrEmpty(url) || key == null || !Allowed(url))
            return null;

        lock (Gate)
        {
            if (Ready.TryGetValue(key, out var wrap))
                return wrap;
            if (!Loading.Add(key))
                return null;
        }

        Task.Run(async () =>
        {
            IDalamudTextureWrap? tex = null;
            try
            {
                var file = FileFor(url);
                byte[] bytes;
                if (File.Exists(file) && (DateTime.UtcNow - File.GetLastWriteTimeUtc(file)).TotalDays < 7)
                {
                    bytes = await File.ReadAllBytesAsync(file);
                }
                else
                {
                    bytes = await Http.GetByteArrayAsync(url);
                    await File.WriteAllBytesAsync(file, bytes);
                }
                tex = await Plugin.Tp.CreateFromImageAsync(prepare(bytes));
            }
            catch (Exception e)
            {
                Plugin.Log.Debug($"Commsphere: couldn't load portrait {url}: {e.Message}");
            }
            finally
            {
                lock (Gate)
                {
                    Ready[key] = tex;
                    Loading.Remove(key);
                }
            }
        });
        return null;
    }

    public static void Dispose()
    {
        lock (Gate)
        {
            foreach (var w in Ready.Values)
                w?.Dispose();
            Ready.Clear();
        }
        Http.Dispose();
    }
}
