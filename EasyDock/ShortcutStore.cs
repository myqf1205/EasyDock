using System.Security.Cryptography;
using System.Text;

namespace EasyDock;

/// <summary>
/// Keeps an EasyDock-owned copy of every external .lnk used by the Dock.
/// The copy is still executed through ShellExecute, so the shortcut's target,
/// arguments, working directory, icon and other shell properties are preserved.
/// </summary>
public sealed class ShortcutStore
{
    public const string ManagedPrefix = "EasyDockShortcut_";
    public string DirectoryPath { get; }

    public ShortcutStore(string directoryPath)
    {
        DirectoryPath = Path.GetFullPath(directoryPath);
    }

    public static bool IsShortcutPath(string path)
    {
        try
        {
            return Path.GetExtension(path).Equals(".lnk", StringComparison.OrdinalIgnoreCase);
        }
        catch
        {
            return false;
        }
    }

    public bool IsManagedShortcut(string path)
    {
        try
        {
            string full = Path.GetFullPath(path);
            // The shortcuts directory is entirely EasyDock-owned. Besides the
            // deterministic EasyDockShortcut_* copies made from dropped files,
            // it now also contains .lnk files produced in place by the Windows
            // Create Shortcut wizard and the built-in namespace links. Treat
            // every direct child .lnk as managed so those files are not copied
            // again or left behind as unreferenced cache entries.
            string? parent = Path.GetDirectoryName(full);
            return parent != null
                && string.Equals(parent, DirectoryPath.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar),
                    StringComparison.OrdinalIgnoreCase)
                && IsShortcutPath(full);
        }
        catch
        {
            return false;
        }
    }

    /// <summary>
    /// Return an AppData copy for an external .lnk. Applying the same source
    /// again refreshes the same deterministic copy. Returns null without
    /// touching the source if it is missing or copying fails.
    /// </summary>
    public string? GetOrCopy(string shortcutPath)
    {
        string tmp = "";
        try
        {
            string source = Path.GetFullPath(shortcutPath);
            if (!IsShortcutPath(source) || !File.Exists(source)) return null;
            if (IsManagedShortcut(source)) return source;

            Directory.CreateDirectory(DirectoryPath);
            string normalized = source.ToUpperInvariant();
            string hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(normalized)))[..12];
            string stem = SanitizeStem(Path.GetFileNameWithoutExtension(source));
            string name = ManagedPrefix + hash + (stem.Length > 0 ? "_" + stem : "") + ".lnk";
            string managed = Path.Combine(DirectoryPath, name);
            tmp = managed + ".tmp";

            File.Copy(source, tmp, overwrite: true);
            File.SetAttributes(tmp, FileAttributes.Normal);
            if (File.Exists(managed))
            {
                FileAttributes attributes = File.GetAttributes(managed);
                if ((attributes & FileAttributes.ReadOnly) != 0)
                    File.SetAttributes(managed, attributes & ~FileAttributes.ReadOnly);
            }
            File.Move(tmp, managed, overwrite: true);
            return managed;
        }
        catch
        {
            try { if (tmp.Length > 0 && File.Exists(tmp)) File.Delete(tmp); } catch { }
            return null;
        }
    }

    /// <summary>Delete managed copies no longer referenced by the Dock state.</summary>
    public int DeleteUnused(IEnumerable<string> referencedItems)
    {
        if (!Directory.Exists(DirectoryPath)) return 0;
        var keep = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (string item in referencedItems)
        {
            try { keep.Add(Path.GetFullPath(item)); } catch { }
        }

        int removed = 0;
        foreach (string file in Directory.EnumerateFiles(DirectoryPath, "*.lnk"))
        {
            try
            {
                if (keep.Contains(Path.GetFullPath(file))) continue;
                File.Delete(file);
                ++removed;
            }
            catch { }
        }
        foreach (string tmp in Directory.EnumerateFiles(DirectoryPath, ManagedPrefix + "*.tmp"))
        {
            try { File.Delete(tmp); } catch { }
        }
        return removed;
    }

    private static string SanitizeStem(string stem)
    {
        if (string.IsNullOrWhiteSpace(stem)) return "";
        char[] invalid = Path.GetInvalidFileNameChars();
        string clean = new string(stem.Trim().Where(c => !invalid.Contains(c)).ToArray()).TrimEnd('.', ' ');
        if (clean.Length > 48) clean = clean[..48].TrimEnd('.', ' ');
        return clean;
    }
}
