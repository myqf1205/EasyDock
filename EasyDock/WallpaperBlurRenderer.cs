using System.Buffers;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace EasyDock;

/// <summary>
/// Builds the one static bitmap used by 壁纸模糊. The active desktop wallpaper
/// is laid out like its Windows fit mode, clipped to the current backdrop
/// canvas, blurred once at the fixed 50% strength, and then left alone. This
/// path never captures the screen and has no periodic timer.
/// </summary>
internal static class WallpaperBlurRenderer
{
    public const double FixedPercent = 50.0;
    private const double TextureScale = 0.6;

    public static string BuildKey(RectI canvasRect, RectI monitorRect, double scale,
        double surfaceWidthDip, double surfaceHeightDip)
    {
        string signature = ReadWallpaperSignature();
        return string.Join('|',
            signature,
            canvasRect.Left, canvasRect.Top, canvasRect.Right, canvasRect.Bottom,
            monitorRect.Left, monitorRect.Top, monitorRect.Right, monitorRect.Bottom,
            scale.ToString("R", System.Globalization.CultureInfo.InvariantCulture),
            surfaceWidthDip.ToString("R", System.Globalization.CultureInfo.InvariantCulture),
            surfaceHeightDip.ToString("R", System.Globalization.CultureInfo.InvariantCulture),
            FixedPercent.ToString("R", System.Globalization.CultureInfo.InvariantCulture));
    }

    /// <summary>Render the static wallpaper-only frame once on a worker thread.</summary>
    public static BlurFrame? Render(RectI screenRect, RectI monitorRect, double scale,
        double surfaceWidthDip, double surfaceHeightDip)
    {
        if (!TryReadWallpaper(out string path, out int wallpaperStyle, out bool tile))
            return null;
        if (!File.Exists(path))
            return null;

        int wantWidth = Math.Max(16, (int)Math.Ceiling(surfaceWidthDip * TextureScale));
        int wantHeight = Math.Max(16, (int)Math.Ceiling(surfaceHeightDip * TextureScale));
        int width = (wantWidth + 15) / 16 * 16;
        int height = wantHeight;

        using var source = Image.FromFile(path);
        using var bitmap = new Bitmap(width, height, PixelFormat.Format32bppArgb);
        using (var graphics = Graphics.FromImage(bitmap))
        {
            graphics.Clear(Color.Black);
            graphics.CompositingMode = CompositingMode.SourceCopy;
            graphics.CompositingQuality = CompositingQuality.HighQuality;
            graphics.InterpolationMode = InterpolationMode.HighQualityBicubic;
            graphics.PixelOffsetMode = PixelOffsetMode.HighQuality;
            graphics.SmoothingMode = SmoothingMode.HighQuality;

            DrawWallpaper(graphics, source, screenRect, monitorRect, scale,
                surfaceWidthDip, surfaceHeightDip, width, height, wallpaperStyle, tile);
        }

        byte[] work = new byte[width * height * 3];
        CopyPixels(bitmap, work, width, height);
        double aspectScale = Math.Sqrt(
            (width / surfaceWidthDip) * (height / surfaceHeightDip));
        int radius = BackdropBlurRenderer.BoxRadius(
            BackdropBlurRenderer.BlurDipFromPercent(FixedPercent) * aspectScale);
        radius = Math.Min(radius, (Math.Min(width, height) - 1) / 2);
        if (radius > 0)
        {
            byte[] scratch = new byte[work.Length];
            for (int pass = 0; pass < 3; ++pass)
            {
                BackdropBlurRenderer.BoxBlurHorizontal(work, scratch, width, height, radius);
                BackdropBlurRenderer.BoxBlurVertical(scratch, work, width, height, radius);
            }
        }

        int length = width * height * 4;
        byte[] pixels = ArrayPool<byte>.Shared.Rent(length);
        for (int sourceIndex = 0, target = 0; sourceIndex < work.Length;
             sourceIndex += 3, target += 4)
        {
            pixels[target] = work[sourceIndex];
            pixels[target + 1] = work[sourceIndex + 1];
            pixels[target + 2] = work[sourceIndex + 2];
            pixels[target + 3] = 255;
        }
        return new BlurFrame(pixels, width, height, length);
    }

    private static void DrawWallpaper(Graphics graphics, Image source, RectI canvasRect,
        RectI monitorRect, double scale, double surfaceWidthDip, double surfaceHeightDip,
        int textureWidth, int textureHeight, int wallpaperStyle, bool tile)
    {
        double sx = textureWidth / surfaceWidthDip;
        double sy = textureHeight / surfaceHeightDip;
        double monitorWidth = monitorRect.Width / scale;
        double monitorHeight = monitorRect.Height / scale;
        double canvasOffsetX = (canvasRect.Left - monitorRect.Left) / scale;
        double canvasOffsetY = (canvasRect.Top - monitorRect.Top) / scale;

        double left = 0, top = 0, width = monitorWidth, height = monitorHeight;
        if (tile)
        {
            // Tiled wallpapers use natural pixel size. Fill the texture with
            // copies so the same one-shot path remains self-contained.
            double tileWidth = source.Width / scale;
            double tileHeight = source.Height / scale;
            double startX = -canvasOffsetX % tileWidth;
            double startY = -canvasOffsetY % tileHeight;
            if (startX > 0) startX -= tileWidth;
            if (startY > 0) startY -= tileHeight;
            for (double y = startY; y < surfaceHeightDip; y += tileHeight)
            {
                for (double x = startX; x < surfaceWidthDip; x += tileWidth)
                {
                    Draw(graphics, source, x * sx, y * sy, tileWidth * sx, tileHeight * sy);
                }
            }
            return;
        }

        bool stretch = wallpaperStyle == 2;
        bool fit = wallpaperStyle == 6;
        bool center = wallpaperStyle == 0;
        if (!stretch && !fit && !center && wallpaperStyle != 10 && wallpaperStyle != 22)
            stretch = true; // Unknown mode: a full-wallpaper fallback is safer than an empty one.
        if (stretch)
        {
            width = monitorWidth;
            height = monitorHeight;
        }
        else if (center)
        {
            width = source.Width / scale;
            height = source.Height / scale;
            left = (monitorWidth - width) / 2;
            top = (monitorHeight - height) / 2;
        }
        else
        {
            bool cover = wallpaperStyle == 10 || wallpaperStyle == 22;
            double factor = cover
                ? Math.Max(monitorWidth / source.Width, monitorHeight / source.Height)
                : Math.Min(monitorWidth / source.Width, monitorHeight / source.Height);
            width = source.Width * factor;
            height = source.Height * factor;
            left = (monitorWidth - width) / 2;
            top = (monitorHeight - height) / 2;
        }

        Draw(graphics, source, (left - canvasOffsetX) * sx, (top - canvasOffsetY) * sy,
            width * sx, height * sy);
    }

    private static void Draw(Graphics graphics, Image source, double x, double y,
        double width, double height)
    {
        var destination = new RectangleF((float)x, (float)y, (float)width, (float)height);
        var sourceRect = new RectangleF(0, 0, source.Width, source.Height);
        graphics.DrawImage(source, destination, sourceRect, GraphicsUnit.Pixel);
    }

    private static void CopyPixels(Bitmap bitmap, byte[] target, int width, int height)
    {
        BitmapData data = bitmap.LockBits(new Rectangle(0, 0, width, height),
            ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
        try
        {
            byte[] row = new byte[Math.Abs(data.Stride)];
            for (int y = 0; y < height; ++y)
            {
                Marshal.Copy(IntPtr.Add(data.Scan0, y * data.Stride), row, 0, row.Length);
                int input = 0;
                int output = y * width * 3;
                for (int x = 0; x < width; ++x, input += 4, output += 3)
                {
                    target[output] = row[input];
                    target[output + 1] = row[input + 1];
                    target[output + 2] = row[input + 2];
                }
            }
        }
        finally
        {
            bitmap.UnlockBits(data);
        }
    }

    private static string ReadWallpaperSignature()
    {
        if (!TryReadWallpaper(out string path, out int style, out bool tile))
            return "unavailable";
        try
        {
            var info = new FileInfo(path);
            if (!info.Exists) return "missing:" + path;
            return string.Join(':', path, info.Length, info.LastWriteTimeUtc.Ticks, style, tile);
        }
        catch
        {
            return "unreadable:" + path;
        }
    }

    private static bool TryReadWallpaper(out string path, out int style, out bool tile)
    {
        path = "";
        style = 10;
        tile = false;
        try
        {
            using RegistryKey? key = Registry.CurrentUser.OpenSubKey(@"Control Panel\Desktop");
            if (key == null) return false;
            path = Environment.ExpandEnvironmentVariables(key.GetValue("WallPaper") as string ?? "");
            string textStyle = key.GetValue("WallpaperStyle") as string ?? "10";
            if (int.TryParse(textStyle, out int parsed)) style = parsed;
            string textTile = key.GetValue("TileWallpaper") as string ?? "0";
            tile = textTile == "1";
            return path.Length > 0;
        }
        catch
        {
            return false;
        }
    }
}
