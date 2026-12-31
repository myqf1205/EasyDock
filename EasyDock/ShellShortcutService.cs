using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

namespace EasyDock;

public enum DockShellFolder
{
    ThisPc,
    RecycleBin,
}

/// <summary>
/// Creates real Windows shortcuts for Dock items that are not normal files.
/// This PC and Recycle Bin are stored as Shell links to their namespace PIDLs;
/// "New shortcut" uses the same NewLinkHere wizard as Explorer's New menu.
/// All generated .lnk files live in EasyDock's managed shortcut cache.
/// </summary>
public static class ShellShortcutService
{
    private static readonly Guid ThisPcFolderId = new("0AC0837C-BBF8-452A-850D-79D08E667CA7");
    private static readonly Guid RecycleBinFolderId = new("B7534046-3ECB-4C18-BE4E-64CD4CB7D6AC");

    public static string BuiltInFileName(DockShellFolder folder) => folder switch
    {
        DockShellFolder.ThisPc => "EasyDockShortcut_ThisPC.lnk",
        DockShellFolder.RecycleBin => "EasyDockShortcut_RecycleBin.lnk",
        _ => throw new ArgumentOutOfRangeException(nameof(folder)),
    };

    public static string BuiltInDisplayName(DockShellFolder folder) => folder switch
    {
        DockShellFolder.ThisPc => "此电脑",
        DockShellFolder.RecycleBin => "回收站",
        _ => throw new ArgumentOutOfRangeException(nameof(folder)),
    };

    public static bool TryGetBuiltInKind(string path, out DockShellFolder folder)
    {
        string name = Path.GetFileName(path);
        if (string.Equals(name, BuiltInFileName(DockShellFolder.ThisPc), StringComparison.OrdinalIgnoreCase))
        {
            folder = DockShellFolder.ThisPc;
            return true;
        }
        if (string.Equals(name, BuiltInFileName(DockShellFolder.RecycleBin), StringComparison.OrdinalIgnoreCase))
        {
            folder = DockShellFolder.RecycleBin;
            return true;
        }
        folder = default;
        return false;
    }

    /// <summary>
    /// Build a Shell link whose target is a virtual namespace folder. The link
    /// opens the real shell location and carries the system icon, without
    /// depending on a desktop shortcut or on files outside EasyDock's cache.
    /// </summary>
    public static bool TryCreateBuiltInShortcut(string lnkPath, DockShellFolder folder, out string error)
    {
        error = "";
        IntPtr pidl = IntPtr.Zero;
        object? shellLink = null;
        try
        {
            string? directory = Path.GetDirectoryName(lnkPath);
            if (string.IsNullOrEmpty(directory)) throw new ArgumentException("The shortcut path has no parent directory.", nameof(lnkPath));
            Directory.CreateDirectory(directory);

            Guid folderId = folder == DockShellFolder.RecycleBin ? RecycleBinFolderId : ThisPcFolderId;
            int hr = SHGetKnownFolderIDList(ref folderId, 0, IntPtr.Zero, out pidl);
            if (hr < 0 || pidl == IntPtr.Zero)
            {
                int failure = hr < 0 ? hr : unchecked((int)0x80004005);
                throw Marshal.GetExceptionForHR(failure) ?? new COMException("Cannot resolve the shell folder.", failure);
            }

            shellLink = new ShellLinkCoClass();
            var link = (IShellLinkW)shellLink;
            link.SetIDList(pidl);
            link.SetDescription(BuiltInDisplayName(folder));
            ((IPersistFile)shellLink).Save(lnkPath, true);
            return true;
        }
        catch (Exception ex)
        {
            error = ex.Message;
            try { if (File.Exists(lnkPath)) File.Delete(lnkPath); } catch { }
            return false;
        }
        finally
        {
            if (pidl != IntPtr.Zero) Marshal.FreeCoTaskMem(pidl);
            if (shellLink != null && Marshal.IsComObject(shellLink))
            {
                try { Marshal.FinalReleaseComObject(shellLink); } catch { }
            }
        }
    }

    /// <summary>
    /// Open Windows' built-in Create Shortcut wizard in <paramref name="shortcutsDir"/>.
    /// NewLinkHere expects an existing placeholder for the new .lnk; the wizard
    /// replaces or renames it directly inside that directory. The caller runs
    /// this on a worker thread because the wizard is modal and waits for Exit.
    /// Returns null when the user cancels, with <paramref name="error"/> unset.
    /// </summary>
    public static string? CreateNewShortcutInCache(string shortcutsDir, out string? error)
    {
        error = null;
        string directory = Path.GetFullPath(shortcutsDir);
        Directory.CreateDirectory(directory);
        var before = SnapshotShortcuts(directory);
        string placeholder = CreatePlaceholder(directory);
        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = Path.Combine(Environment.SystemDirectory, "rundll32.exe"),
                // appwiz.cpl's NewLinkHere takes the complete path of the new
                // .lnk (not a directory) as the unquoted remainder of the
                // command line. Quotes make the wizard silently exit; spaces
                // in the path work because rundll32 does not split the tail.
                Arguments = "appwiz.cpl,NewLinkHere " + placeholder,
                WorkingDirectory = directory,
                UseShellExecute = false,
                CreateNoWindow = true,
            };
            using var wizard = Process.Start(psi);
            if (wizard == null)
            {
                error = "Windows did not start the Create Shortcut wizard.";
                return null;
            }
            wizard.WaitForExit();

            var after = SnapshotShortcuts(directory);
            string? created = null;
            DateTime newest = DateTime.MinValue;
            foreach (var pair in after)
            {
                if (pair.Value.Length <= 0) continue;
                if (before.TryGetValue(pair.Key, out var old) && old == pair.Value) continue;
                DateTime stamp = File.GetLastWriteTimeUtc(pair.Key);
                if (created == null || stamp > newest ||
                    (stamp == newest && string.CompareOrdinal(pair.Key, created) > 0))
                {
                    created = pair.Key;
                    newest = stamp;
                }
            }
            return created;
        }
        catch (Exception ex)
        {
            error = ex.Message;
            return null;
        }
        finally
        {
            // Cancel, a failed wizard launch, or a rename leaves the untouched
            // zero-byte placeholder behind. A successful in-place save is non-empty.
            try
            {
                var info = new FileInfo(placeholder);
                if (info.Exists && info.Length == 0) info.Delete();
            }
            catch { }
        }
    }

    private static string CreatePlaceholder(string directory)
    {
        for (int i = 1; i <= 9999; ++i)
        {
            string stem = i == 1 ? "新建快捷方式" : $"新建快捷方式 ({i})";
            string path = Path.Combine(directory, stem + ".lnk");
            try
            {
                using var stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
                return path;
            }
            catch (IOException) when (File.Exists(path))
            {
            }
        }
        throw new IOException("Cannot allocate a temporary shortcut name in the shortcut cache.");
    }

    private readonly record struct ShortcutStamp(long Length, long LastWriteTicks);

    private static Dictionary<string, ShortcutStamp> SnapshotShortcuts(string directory)
    {
        var snapshot = new Dictionary<string, ShortcutStamp>(StringComparer.OrdinalIgnoreCase);
        foreach (string file in Directory.EnumerateFiles(directory, "*.lnk", SearchOption.TopDirectoryOnly))
        {
            try
            {
                var info = new FileInfo(file);
                snapshot[info.FullName] = new ShortcutStamp(info.Length, info.LastWriteTimeUtc.Ticks);
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
        return snapshot;
    }

    [DllImport("shell32.dll")]
    private static extern int SHGetKnownFolderIDList(ref Guid folderId, uint flags, IntPtr token, out IntPtr pidl);

    [ComImport]
    [Guid("00021401-0000-0000-C000-000000000046")]
    private sealed class ShellLinkCoClass
    {
    }

    [ComImport]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    [Guid("000214F9-0000-0000-C000-000000000046")]
    private interface IShellLinkW
    {
        void GetPath([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder file, int maxPath, IntPtr findData, uint flags);
        void GetIDList(out IntPtr pidl);
        void SetIDList(IntPtr pidl);
        void GetDescription([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder name, int maxName);
        void SetDescription([MarshalAs(UnmanagedType.LPWStr)] string name);
        void GetWorkingDirectory([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder directory, int maxPath);
        void SetWorkingDirectory([MarshalAs(UnmanagedType.LPWStr)] string directory);
        void GetArguments([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder arguments, int maxPath);
        void SetArguments([MarshalAs(UnmanagedType.LPWStr)] string arguments);
        void GetHotkey(out short hotkey);
        void SetHotkey(short hotkey);
        void GetShowCmd(out int showCmd);
        void SetShowCmd(int showCmd);
        void GetIconLocation([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder iconPath, int maxPath, out int icon);
        void SetIconLocation([MarshalAs(UnmanagedType.LPWStr)] string iconPath, int icon);
        void SetRelativePath([MarshalAs(UnmanagedType.LPWStr)] string relativePath, uint reserved);
        void Resolve(IntPtr hwnd, uint flags);
        void SetPath([MarshalAs(UnmanagedType.LPWStr)] string file);
    }

    [ComImport]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    [Guid("0000010B-0000-0000-C000-000000000046")]
    private interface IPersistFile
    {
        void GetClassID(out Guid classId);
        [PreserveSig] int IsDirty();
        void Load([MarshalAs(UnmanagedType.LPWStr)] string fileName, uint mode);
        void Save([MarshalAs(UnmanagedType.LPWStr)] string fileName, [MarshalAs(UnmanagedType.Bool)] bool remember);
        void SaveCompleted([MarshalAs(UnmanagedType.LPWStr)] string fileName);
        void GetCurFile(out IntPtr currentFile);
    }
}
