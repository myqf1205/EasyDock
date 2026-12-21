using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;

namespace EasyDockAlpha;

public sealed class IconService
{
    private readonly string _cacheDir;

    public IconService(string cacheDir)
    {
        _cacheDir = cacheDir;
        Directory.CreateDirectory(_cacheDir);
    }

    public string? GetIconPngPath(string path)
    {
        try
        {
            bool isDirectory = Directory.Exists(path);
            DateTime stamp;
            long length = 0;
            if (isDirectory)
            {
                stamp = Directory.GetLastWriteTimeUtc(path);
            }
            else if (File.Exists(path))
            {
                var fi = new FileInfo(path);
                stamp = fi.LastWriteTimeUtc;
                length = fi.Length;
            }
            else
            {
                return null;
            }

            string keySource = path.ToLowerInvariant() + "|" + stamp.Ticks + "|" + length + "|" + (isDirectory ? "D" : "F");
            string key = Convert.ToHexString(SHA256.HashData(Encoding.Unicode.GetBytes(keySource)))[..24];
            string cachePath = Path.Combine(_cacheDir, key + ".png");
            if (File.Exists(cachePath)) return cachePath;

            IntPtr hIcon = LoadShellIcon(path);
            if (hIcon == IntPtr.Zero) return null;
            try
            {
                using var icon = Icon.FromHandle(hIcon);
                using var bitmap = icon.ToBitmap();
                string tmp = cachePath + ".tmp";
                bitmap.Save(tmp, ImageFormat.Png);
                File.Move(tmp, cachePath, overwrite: true);
            }
            finally
            {
                NativeMethods.DestroyIcon(hIcon);
            }
            return cachePath;
        }
        catch
        {
            return null;
        }
    }

    private static IntPtr LoadShellIcon(string path)
    {
        uint size = (uint)Marshal.SizeOf<NativeMethods.SHFILEINFO>();
        IntPtr imageList = NativeMethods.SHGetFileInfoW(path, 0, out var sfi, size, NativeMethods.SHGFI_SYSICONINDEX);
        if (imageList != IntPtr.Zero)
        {
            IntPtr hIcon = NativeMethods.ImageList_GetIcon(imageList, sfi.iIcon, NativeMethods.ILD_TRANSPARENT);
            if (hIcon != IntPtr.Zero) return hIcon;
        }
        NativeMethods.SHGetFileInfoW(path, 0, out sfi, size, NativeMethods.SHGFI_ICON | NativeMethods.SHGFI_LARGEICON);
        return sfi.hIcon;
    }
}
