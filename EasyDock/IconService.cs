using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;

namespace EasyDock;

public sealed class IconService
{
    // Bump this when changing the extraction size/algorithm so old cache files
    // are ignored instead of being served at the previous resolution.
    private const string CacheFormat = "icons-v2-jumbo256";
    private const int SHIL_JUMBO = 4;
    private const uint ILD_TRANSPARENT = 0x00000001;

    private readonly string _cacheDir;

    public IconService(string cacheDir)
    {
        _cacheDir = cacheDir;
        Directory.CreateDirectory(_cacheDir);
        RemoveLegacyCacheFiles();
    }

    private void RemoveLegacyCacheFiles()
    {
        try
        {
            // Everything without the v2 prefix is the old 56 px cache (or an
            // older unused entry). It can never be served after this version.
            foreach (string file in Directory.EnumerateFiles(_cacheDir, "*.png"))
            {
                if (Path.GetFileName(file).StartsWith("v2-", StringComparison.Ordinal)) continue;
                try { File.Delete(file); } catch { }
            }
            foreach (string file in Directory.EnumerateFiles(_cacheDir, "*.tmp"))
            {
                try { File.Delete(file); } catch { }
            }
        }
        catch { }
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
            // Keep the old-resolution cache path for the fallback case, but
            // normal icons are stored under a versioned high-resolution name.
            string legacyPath = Path.Combine(_cacheDir, key + ".png");
            string highResKey = Convert.ToHexString(SHA256.HashData(Encoding.Unicode.GetBytes(CacheFormat + "|" + keySource)))[..24];
            string highResPath = Path.Combine(_cacheDir, "v2-" + highResKey + ".png");
            if (File.Exists(highResPath))
            {
                TryDeleteLegacy(legacyPath);
                return highResPath;
            }

            IntPtr hIcon = LoadShellIcon(path, out bool isJumbo);
            if (hIcon == IntPtr.Zero) return null;
            try
            {
                using var icon = Icon.FromHandle(hIcon);
                using var bitmap = icon.ToBitmap();
                // Never poison the high-resolution cache if a shell fallback
                // returned a small icon. Such icons keep the legacy cache name.
                bool gotHighRes = isJumbo && bitmap.Width >= 192 && bitmap.Height >= 192;
                string cachePath = gotHighRes ? highResPath : legacyPath;
                if (!gotHighRes && File.Exists(legacyPath)) return legacyPath;
                string tmp = cachePath + ".tmp";
                bitmap.Save(tmp, ImageFormat.Png);
                File.Move(tmp, cachePath, overwrite: true);
                if (gotHighRes) TryDeleteLegacy(legacyPath);
                return cachePath;
            }
            finally
            {
                NativeMethods.DestroyIcon(hIcon);
            }
        }
        catch
        {
            return null;
        }
    }

    /// <summary>Drop both cached resolutions so the next rebuild re-reads the current shell icon.</summary>
    public void Invalidate(string path)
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
                var info = new FileInfo(path);
                stamp = info.LastWriteTimeUtc;
                length = info.Length;
            }
            else
            {
                return;
            }

            string keySource = path.ToLowerInvariant() + "|" + stamp.Ticks + "|" + length + "|" + (isDirectory ? "D" : "F");
            string key = Convert.ToHexString(SHA256.HashData(Encoding.Unicode.GetBytes(keySource)))[..24];
            string highResKey = Convert.ToHexString(SHA256.HashData(Encoding.Unicode.GetBytes(CacheFormat + "|" + keySource)))[..24];
            TryDeleteLegacy(Path.Combine(_cacheDir, key + ".png"));
            TryDeleteLegacy(Path.Combine(_cacheDir, "v2-" + highResKey + ".png"));
        }
        catch { }
    }

    private static void TryDeleteLegacy(string path)
    {
        try { if (File.Exists(path)) File.Delete(path); } catch { }
    }

    private static IntPtr LoadShellIcon(string path, out bool isJumbo)
    {
        isJumbo = false;
        uint size = (uint)Marshal.SizeOf<NativeMethods.SHFILEINFO>();
        IntPtr imageList = NativeMethods.SHGetFileInfoW(path, 0, out var sfi, size, NativeMethods.SHGFI_SYSICONINDEX);

        // SHGFI_SYSICONINDEX without LARGEICON returns the DPI-scaled system
        // list (56 px here at 175%), which looked blurry at a 50 DIP Dock and
        // when magnified. The shell's Jumbo image list provides 256 px icons.
        IntPtr jumboIcon = GetJumboIcon(sfi.iIcon);
        if (jumboIcon != IntPtr.Zero)
        {
            isJumbo = true;
            return jumboIcon;
        }

        if (imageList != IntPtr.Zero)
        {
            IntPtr hIcon = NativeMethods.ImageList_GetIcon(imageList, sfi.iIcon, NativeMethods.ILD_TRANSPARENT);
            if (hIcon != IntPtr.Zero) return hIcon;
        }
        NativeMethods.SHGetFileInfoW(path, 0, out sfi, size, NativeMethods.SHGFI_ICON | NativeMethods.SHGFI_LARGEICON);
        return sfi.hIcon;
    }

    private static IntPtr GetJumboIcon(int imageListIndex)
    {
        IImageList? imageList = null;
        try
        {
            Guid iid = typeof(IImageList).GUID;
            int hr = SHGetImageList(SHIL_JUMBO, ref iid, out imageList);
            if (hr != 0 || imageList == null) return IntPtr.Zero;
            hr = imageList.GetIcon(imageListIndex, unchecked((int)ILD_TRANSPARENT), out IntPtr hIcon);
            return hr == 0 ? hIcon : IntPtr.Zero;
        }
        catch
        {
            return IntPtr.Zero;
        }
        finally
        {
            if (imageList != null && Marshal.IsComObject(imageList))
            {
                try { Marshal.FinalReleaseComObject(imageList); } catch { }
            }
        }
    }

    [DllImport("shell32.dll")]
    private static extern int SHGetImageList(int imageList, ref Guid riid, out IImageList? ppv);

    // Only the leading IImageList methods up to GetIcon are declared, in their
    // exact vtable order. PreserveSig keeps the HRESULT visible for fallback.
    [ComImport]
    [Guid("46EB5926-582E-4017-9FDF-E8998DAA0950")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IImageList
    {
        [PreserveSig] int Add(IntPtr hbmImage, IntPtr hbmMask, out int pi);
        [PreserveSig] int ReplaceIcon(int i, IntPtr hicon, out int pi);
        [PreserveSig] int SetOverlayImage(int iImage, int iOverlay);
        [PreserveSig] int Replace(int i, IntPtr hbmImage, IntPtr hbmMask);
        [PreserveSig] int AddMasked(IntPtr hbmImage, int crMask, out int pi);
        [PreserveSig] int Draw(IntPtr hdcDst, int x, int y, int cx, int cy,
            int xBitmap, int yBitmap, int xMask, int yMask, int fStyle);
        [PreserveSig] int Remove(int i);
        [PreserveSig] int GetIcon(int i, int flags, out IntPtr picon);
    }
}
