using System.Numerics;
using Dalamud.Bindings.ImGui;
using SD = System.Drawing;
using SDI = System.Drawing.Imaging;
using static Commsphere.UI.Blitz;

namespace Commsphere.UI;

/// <summary>
/// Upload a screenshot as your portrait, so your mods show (the Lodestone only ever has your unmodded look).
/// Pick a screenshot (GPose works great), crop it with zoom and position boxes, upload.
/// </summary>
public sealed partial class MainWindow
{
    private const float PortraitAspect = 3f / 4f; // width / height, same shape as the portrait frame
    private const int PicW = 600, PicH = 800;
    private const int IconPx = 128;               // uploaded icons are square
    private bool picIcon;                         // cropping a card icon (square) rather than a picture
    private string? picTeam;                      // a group's page being given a logo or a banner
    private bool picBanner;
    private float picOwnAspect = 1f;              // a logo keeps its own shape
    private const float BannerAspect = 6f;
    private const int BannerW = 1500, BannerH = 600, LogoPx = 512;   // the most a banner is kept at, either way
    private int picShape;                         // a banner: 0 the whole picture, 1 cut to fill the header
    private float PicAspect => picTeam != null ? (picBanner && picShape == 1 ? BannerAspect : picOwnAspect) : picIcon ? 1f : PortraitAspect;
    private string PicKey => picTeam != null ? $"team:{picTeam}:{(picBanner ? "banner" : "logo")}" : picIcon ? $"icon:{picCard}" : picCard != null ? $"card:{picCard}" : $"char:{picFor}";

    private long? picFor;                        // character id being given a picture
    private string? picCard;                     // ...or a Sphere Card's own picture
    private List<FileInfo> picFiles = [];
    private string? picPath;
    private float picZoom = 1f;
    private int picLeft = 50, picTop = 40;       // crop centre, % of the image
    private bool picDragging;
    private Vector2 picDragStart;
    private float picDragLeft, picDragTop;
    private string picFolder = "";
    private bool picUploading;

    private static string DefaultShotFolder =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "My Games", "FINAL FANTASY XIV - A Realm Reborn", "screenshots");

    /// <summary>A logo or banner for the page being edited. It's kept in the editor until the page is saved.</summary>
    private void StartPagePicture(bool banner, bool recrop = false)
    {
        StartPicture(null);
        (picTeam, picBanner, picShape) = (teamEditId ?? NewGroup, banner, 0);
        if (!recrop) return;
        // chosen just now, or what was used last time
        if ((banner ? newBanner : newLogo) is { } n) Cfg.PictureSources[PicKey] = n.Source;
        Reopen();
    }

    private void StartCardPicture(Card card, bool icon = false, bool recrop = false)
    {
        StartPicture(null);
        picCard = card.Id;
        picIcon = icon;
        if (recrop) Reopen();
    }

    /// <summary>Open the screenshot and crop last used for this picture or icon, to adjust it.</summary>
    private void Reopen()
    {
        if (!Cfg.PictureSources.TryGetValue(PicKey, out var src))
        {
            Ses.Note("Pick the screenshot again: this picture was uploaded before Commsphere kept track of them, or from another PC.", true);
            return;
        }
        if (!File.Exists(src.Path))
        {
            Ses.Note($"The original screenshot ({Path.GetFileName(src.Path)}) isn't on this PC any more. Pick a screenshot to replace it.", true);
            return;
        }
        picFolder = Path.GetDirectoryName(src.Path) ?? picFolder;
        ScanShots();
        picPath = src.Path;
        picZoom = src.Zoom;
        picLeft = src.Left;
        picTop = src.Top;
        picShape = src.Shape;
    }

    private void StartPicture(MyCharacter? c, bool recrop = false)
    {
        picFor = c?.Id;
        picCard = null;
        picIcon = false;
        picTeam = null;
        picPath = null;
        picZoom = 1f;
        picLeft = 50;
        picTop = 40;
        picFolder = Cfg.PictureFolder.Trim() != "" ? Cfg.PictureFolder : DefaultShotFolder;
        ScanShots();
        if (recrop && c != null) Reopen();
    }

    private void ScanShots()
    {
        try
        {
            var dir = new DirectoryInfo(picFolder.Trim());
            picFiles = dir.Exists
                ? dir.EnumerateFiles().Where(f => f.Extension.ToLowerInvariant() is ".png" or ".jpg" or ".jpeg" or ".bmp")
                    .OrderByDescending(f => f.LastWriteTimeUtc).Take(80).ToList()
                : [];
        }
        catch (Exception e)
        {
            Plugin.Log.Debug("Commsphere screenshots: " + e.Message);
            picFiles = [];
        }
    }

    /// <summary>The crop rectangle in image pixels for the current zoom and position.</summary>
    private (int X, int Y, int W, int H) CropRect(int iw, int ih) => CropRectFor(iw, ih, picZoom, picLeft, picTop, PicAspect);

    private void PicturePanel(Vector2 pMin, Vector2 pMax)
    {
        var x = pMin.X + 26 * S;
        using (Use(Blitz.Title)) Text(new Vector2(x, pMin.Y + 20 * S), picTeam != null ? (picBanner ? "Banner" : "Logo") : picIcon ? "This profile's icon, from a picture" : picCard != null ? "This profile's picture, from a screenshot" : "Portrait from a screenshot", White);
        VioletLine(x - 4 * S, pMax.X - 26 * S, pMin.Y + 60 * S);

        // folder
        Options.PushFieldStyle();
        ImGui.SetCursorScreenPos(new Vector2(x, pMin.Y + 72 * S));
        ImGui.SetNextItemWidth(pMax.X - x - 150 * S);
        if (ImGui.InputTextWithHint("##picfolder", "Screenshot folder", ref picFolder, 400, ImGuiInputTextFlags.EnterReturnsTrue))
            ScanShots();
        ImGui.SameLine();
        if (Options.Btn("Look here"))
        {
            Cfg.PictureFolder = picFolder.Trim() == DefaultShotFolder ? "" : picFolder.Trim();
            Cfg.Save();
            ScanShots();
        }

        // file list
        var listTop = pMin.Y + 112 * S;
        var listW = 230 * S;
        var listH = pMax.Y - listTop - 20 * S;
        ImGui.SetCursorScreenPos(new Vector2(x, listTop));
        if (ImGui.BeginChild("##shots", new Vector2(listW, listH)))
        {
            ImGui.SetWindowFontScale(Blitz.Fs);
            if (picFiles.Count == 0)
            {
                ImGui.PushTextWrapPos(listW - 8 * S);
                ImGui.TextColored(Soft, "No pictures in that folder. Take one in GPose (it saves to your screenshots folder), or point the box above at another folder.");
                ImGui.PopTextWrapPos();
            }
            foreach (var f in picFiles)
            {
                var shown = f.Name.StartsWith("ffxiv_", StringComparison.OrdinalIgnoreCase) ? $"{f.LastWriteTime:MMM d  h:mm tt}" : Path.GetFileNameWithoutExtension(f.Name);
                if (ImGui.Selectable($"{shown}##{f.FullName}", picPath == f.FullName))
                {
                    picPath = f.FullName;
                    picZoom = 1f;
                    picLeft = 50;
                    picTop = 40;
                }
                if (ImGui.IsItemHovered())
                    ImGui.SetTooltip($"{f.Name}\n{f.LastWriteTime:MMM d, h:mm tt}");
            }
        }
        ImGui.EndChild();
        Options.PopFieldStyle();

        var rx = x + listW + 20 * S;
        var rw = pMax.X - rx - 26 * S;
        if (picPath == null)
        {
            ImGui.SetCursorScreenPos(new Vector2(rx, listTop));
            WrapAt(rx + rw);
            UText(White, picTeam != null
                ? (picBanner ? "Pick a picture on the left. Any shape works: it shows whole at the top of the page, or you can cut it to fill the header. See-through parts stay see-through." : "Pick a picture on the left. Any shape works, and see-through parts stay see-through.") + "\n\nTo use your own art, put the file in this folder (or point the box above at its folder). Keep it SFW: moderators can remove it."
                : picIcon
                ? "Pick a picture on the left, then crop a square for the icon. It shows small, so a face or a simple symbol works best.\n\n" +
                  "To use your own art, put the file in this folder (or point the box above at its folder). Keep it SFW: moderators can remove it."
                : "Pick a screenshot on the left. GPose shots work best: frame your character, then crop here.\n\n" +
                  "Everyone on Commsphere sees this picture on your profile, instead of your Lodestone portrait. Keep it SFW: moderators can remove it.");
            ImGui.PopTextWrapPos();
            return;
        }

        var tex = Plugin.Tp.GetFromFile(picPath).GetWrapOrEmpty();
        if (tex.Width <= 1)
        {
            using (Use(Small)) Text(new Vector2(rx, listTop), "Loading...", Soft);
            return;
        }

        picOwnAspect = (float)tex.Width / tex.Height;
        // whole picture, crop area lit, the rest dimmed. It shrinks to fit the panel, whatever its shape;
        // the preview and controls sit in a column beside it, so nothing runs off the bottom.
        var sideW = 300 * S;
        var availW = Math.Max(120 * S, rw - sideW - 24 * S);
        var availH = Math.Max(120 * S, pMax.Y - listTop - 34 * S);
        var boxW = Math.Min(availW, availH * tex.Width / tex.Height);
        var boxH = boxW * tex.Height / tex.Width;
        var bp = new Vector2(rx, listTop);
        DL.AddImage(tex.Handle, bp, bp + new Vector2(boxW, boxH), Vector2.Zero, Vector2.One, U(1, 1, 1, 0.35f));
        var (cx, cy, cw, ch) = CropRect(tex.Width, tex.Height);
        var uv0 = new Vector2((float)cx / tex.Width, (float)cy / tex.Height);
        var uv1 = new Vector2((float)(cx + cw) / tex.Width, (float)(cy + ch) / tex.Height);
        var c0 = bp + uv0 * new Vector2(boxW, boxH);
        var c1 = bp + uv1 * new Vector2(boxW, boxH);
        DL.AddImage(tex.Handle, c0, c1, uv0, uv1, U(1, 1, 1, 1));
        DL.AddRect(c0, c1, U(Gold), 0, ImDrawFlags.None, 2 * S);

        // drag the gold box to move the crop; the mouse wheel over the picture zooms
        ImGui.SetCursorScreenPos(bp);
        ImGui.InvisibleButton("##cropdrag", new Vector2(boxW, boxH));
        var hoverPic = ImGui.IsItemHovered();
        var mouse = ImGui.GetIO().MousePos;
        if (ImGui.IsItemActive())
        {
            if (!picDragging)
            {
                picDragging = true;
                picDragStart = mouse;
                // grabbing outside the gold box jumps it there first
                if (mouse.X < c0.X || mouse.X > c1.X || mouse.Y < c0.Y || mouse.Y > c1.Y)
                {
                    picLeft = (int)Math.Round((mouse.X - bp.X) / boxW * 100);
                    picTop = (int)Math.Round((mouse.Y - bp.Y) / boxH * 100);
                }
                picDragLeft = picLeft;
                picDragTop = picTop;
            }
            var d = mouse - picDragStart;
            picLeft = (int)Math.Round(picDragLeft + d.X / boxW * 100);
            picTop = (int)Math.Round(picDragTop + d.Y / boxH * 100);
        }
        else
            picDragging = false;
        if (hoverPic)
        {
            var wheel = ImGui.GetIO().MouseWheel;
            if (wheel != 0) picZoom = Math.Clamp(picZoom + wheel * 0.1f, 1f, 4f);
        }
        // keep the numbers inside what the crop can actually reach, so dragging back responds at once
        {
            var (_, _, w2, h2) = CropRect(tex.Width, tex.Height);
            var hx = 50f * w2 / tex.Width;
            var hy = 50f * h2 / tex.Height;
            picLeft = hx >= 49.5f ? 50 : (int)Math.Clamp(picLeft, (float)Math.Ceiling(hx), (float)Math.Floor(100 - hx));   // full width or height: nowhere to go
            picTop = hy >= 49.5f ? 50 : (int)Math.Clamp(picTop, (float)Math.Ceiling(hy), (float)Math.Floor(100 - hy));
        }
        using (Use(Small))
            TextWrapped(new Vector2(bp.X, bp.Y + boxH + 4 * S), "Drag the gold box to move it. Scroll over the picture to zoom.", Soft, rx + boxW + 20 * S);

        // beside it: the result, then the exact numbers, then the button
        var sx = rx + boxW + 24 * S;
        var pw = picTeam != null ? (picBanner ? Math.Min(270 * S, 130 * S * PicAspect) : 110 * S * Math.Min(1f, picOwnAspect)) : picIcon ? 96 * S : 108 * S;
        var ph = pw / PicAspect;
        var pp = new Vector2(sx + 4 * S, listTop + 4 * S);
        if (picIcon) DL.AddRectFilled(pp - new Vector2(4 * S), pp + new Vector2(pw, ph) + new Vector2(4 * S), U(0.8f, 0.85f, 0.95f, 1));
        DL.AddImage(tex.Handle, pp, pp + new Vector2(pw, ph), uv0, uv1, U(1, 1, 1, 1));
        using (Use(Small))
        {
            ImGui.SetCursorScreenPos(new Vector2(pp.X + pw + 16 * S, pp.Y));
            WrapAt(sx + sideW);
            if (picTeam == null) UText(Soft, picIcon ? "Your icon. It shows small on profiles." : "How it will look on your profile.");
            ImGui.PopTextWrapPos();
        }

        var o = new Options(sx + 64 * S, sideW - 64 * S - 50 * S, pp.Y + ph + 22 * S, sx);
        if (picTeam != null && picBanner) o.Choice("Shape", ref picShape, ["Whole picture", "Fill the header"], "");
        var z = picZoom;
        o.Slider("Zoom", ref z, 1f, 4f, "%.2fx", "");
        picZoom = z;
        o.Int("Across", ref picLeft, 0, 100, "");
        o.Int("Down", ref picTop, 0, 100, "");

        var by = o.Y + 10 * S;
        if (!picUploading && Options.Plate(picTeam != null ? (picBanner ? "Use this banner" : "Use this logo") : picIcon ? "Use as this profile's icon" : picCard != null ? "Use for this profile" : "Upload as my portrait", new Vector2(sx, by), Math.Min(sideW, 240 * S)))
            UploadPicture(picPath);
        if (picUploading)
            using (Use(Small)) Text(new Vector2(sx, by + 8 * S), "Uploading...", Gold);
    }

    private void UploadPicture(string path)
    {
        picUploading = true;
        var (zoom, left, top) = (picZoom, picLeft, picTop);
        var charId = picFor;
        var cardId = picCard;
        var isIcon = picIcon;
        var (teamId, isBanner) = (picTeam, picBanner);
        var shape = picShape;
        var aspect = PicAspect;
        var key = PicKey;
        void Remember() { Cfg.PictureSources[key] = new PictureSource { Path = path, Zoom = zoom, Left = left, Top = top }; Cfg.Save(); }
        Task.Run(async () =>
        {
            try
            {
                // crop and shrink with Windows' own image code (no extra libraries)
                byte[] jpeg;
                var (ow, oh) = teamId != null ? (isBanner ? (aspect >= (float)BannerW / BannerH ? (BannerW, Math.Max(1, (int)(BannerW / aspect))) : (Math.Max(1, (int)(BannerH * aspect)), BannerH)) : aspect >= 1 ? (LogoPx, Math.Max(1, (int)(LogoPx / aspect))) : (Math.Max(1, (int)(LogoPx * aspect)), LogoPx))
                    : isIcon ? (IconPx, IconPx) : (PicW, PicH);
                using (var src = new SD.Bitmap(path))
                using (var dst = new SD.Bitmap(ow, oh))
                {
                    var (cx, cy, cw, ch) = CropRectFor(src.Width, src.Height, zoom, left, top, aspect);
                    using (var g = SD.Graphics.FromImage(dst))
                    {
                        g.InterpolationMode = SD.Drawing2D.InterpolationMode.HighQualityBicubic;
                        g.PixelOffsetMode = SD.Drawing2D.PixelOffsetMode.HighQuality;
                        g.DrawImage(src, new SD.Rectangle(0, 0, ow, oh), new SD.Rectangle(cx, cy, cw, ch), SD.GraphicsUnit.Pixel);
                    }
                    if (isIcon)
                    {
                        // icons keep transparency (PNG), so a cut-out symbol stays cut out
                        using var ms = new MemoryStream();
                        dst.Save(ms, SDI.ImageFormat.Png);
                        jpeg = ms.ToArray();
                        if (jpeg.Length > 190_000) jpeg = Encode(dst, 90);
                    }
                    else if (ImageCache.HasClear(dst)) jpeg = EncodeClear(dst);   // a cut-out: keep it see-through
                    else
                    {
                        jpeg = Encode(dst, 88);
                        if (jpeg.Length > 900_000) jpeg = Encode(dst, 70);
                    }
                }
                await Plugin.Framework.RunOnFrameworkThread(() =>
                {
                    if (teamId != null)
                    {
                        var pic = new PagePicture(jpeg, new PictureSource { Path = path, Zoom = zoom, Left = left, Top = top, Shape = shape }, aspect);
                        if (isBanner) newBanner = pic; else newLogo = pic;
                        picTeam = null;
                    }
                    else if (cardId != null && isIcon)
                        Ses.Act(api => api.UploadCardIcon(cardId, jpeg), r =>
                        {
                            if (edit.Card?.Id == cardId && r.TryGetProperty("icon", out var ic)) edit.Card.Icon = ic.GetString() ?? "";
                            Remember();
                            picCard = null;
                            picIcon = false;
                            edit.PictureRequested = false;
                            Ses.Refresh();
                        }, "Profile icon uploaded!");
                    else if (cardId != null)
                        Ses.Act(api => api.UploadCardPicture(cardId, jpeg), r =>
                        {
                            // the editor keeps working on its copy of the card, so give it the new picture too
                            if (edit.Card?.Id == cardId && r.TryGetProperty("picture", out var pic)) edit.Card.Picture = pic.GetString() ?? "";
                            Remember();
                            picCard = null;
                            edit.PictureRequested = false;
                            Ses.Refresh();
                        }, "Profile picture uploaded!");
                    else if (charId is long id)
                        Ses.Act(api => api.UploadPicture(id, jpeg), _ =>
                        {
                            Remember();
                            picFor = null;
                            Ses.Refresh();
                        }, "Portrait uploaded!");
                });
            }
            catch (Exception e)
            {
                Plugin.Log.Warning(e, "Commsphere: couldn't prepare the picture");
                Ses.Note("Couldn't read that picture. Try another screenshot.", true);
            }
            finally
            {
                picUploading = false;
            }
        });
    }

    /// <summary>PNG keeps the see-through parts. It's bigger than JPEG, so step the size down until it's under the server's limit.</summary>
    private static byte[] EncodeClear(SD.Bitmap img)
    {
        foreach (var part in new[] { 1f, 0.8f, 0.6f })
        {
            using var small = new SD.Bitmap((int)(img.Width * part), (int)(img.Height * part));
            using (var g = SD.Graphics.FromImage(small))
            {
                g.InterpolationMode = SD.Drawing2D.InterpolationMode.HighQualityBicubic;
                g.PixelOffsetMode = SD.Drawing2D.PixelOffsetMode.HighQuality;
                g.DrawImage(img, new SD.Rectangle(0, 0, small.Width, small.Height));
            }
            using var ms = new MemoryStream();
            small.Save(ms, SDI.ImageFormat.Png);
            if (ms.Length < 950_000 || part == 0.6f) return ms.ToArray();
        }
        return [];
    }

    private static byte[] Encode(SD.Bitmap img, int quality)
    {
        var codec = SDI.ImageCodecInfo.GetImageEncoders().First(c => c.MimeType == "image/jpeg");
        using var args = new SDI.EncoderParameters(1);
        args.Param[0] = new SDI.EncoderParameter(SDI.Encoder.Quality, (long)quality);
        using var ms = new MemoryStream();
        img.Save(ms, codec, args);
        return ms.ToArray();
    }

    private static (int X, int Y, int W, int H) CropRectFor(int iw, int ih, float zoom, int left, int top, float aspect)
    {
        float cw, ch;
        if ((float)iw / ih > aspect) { ch = ih; cw = ih * aspect; }
        else { cw = iw; ch = iw / aspect; }
        // never a hair over the picture: with its own shape, rounding could make it so
        cw = Math.Min(cw / Math.Max(1f, zoom), iw);
        ch = Math.Min(ch / Math.Max(1f, zoom), ih);
        var cx = Math.Clamp(left / 100f * iw, cw / 2, iw - cw / 2);
        var cy = Math.Clamp(top / 100f * ih, ch / 2, ih - ch / 2);
        var x = Math.Clamp((int)(cx - cw / 2), 0, iw - 1);
        var y = Math.Clamp((int)(cy - ch / 2), 0, ih - 1);
        return (x, y, Math.Clamp((int)cw, 1, iw - x), Math.Clamp((int)ch, 1, ih - y));
    }
}
