using Microsoft.Win32;

namespace EasyDockAlpha;

/// <summary>
/// Per-user Windows startup registration. The executable lives in the install
/// directory, while this registration and the portable config stay in AppData.
/// </summary>
public static class StartupService
{
    private const string RunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string ValueName = "EasyDock Alpha";

    public static string BuildCommand()
    {
        string exe = Environment.ProcessPath ??
            Path.Combine(AppContext.BaseDirectory, "EasyDock.Alpha.exe");
        // Normally the app is started through dist\Alpha (a junction to the real
        // Medium-integrity install). Register the final install path so moving
        // the workspace later cannot break autostart.
        try
        {
            string? dir = Path.GetDirectoryName(exe);
            if (!string.IsNullOrEmpty(dir))
            {
                var target = new DirectoryInfo(dir).ResolveLinkTarget(returnFinalTarget: true);
                if (target is DirectoryInfo finalDir)
                    exe = Path.Combine(finalDir.FullName, Path.GetFileName(exe));
            }
        }
        catch { }
        return "\"" + exe + "\" --startup";
    }

    public static string? GetCommand()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKeyPath, writable: false);
            return key?.GetValue(ValueName, null, RegistryValueOptions.DoNotExpandEnvironmentNames) as string;
        }
        catch
        {
            return null;
        }
    }

    public static bool IsEnabled()
    {
        try
        {
            return !string.IsNullOrWhiteSpace(GetCommand());
        }
        catch
        {
            return false;
        }
    }

    public static void SetEnabled(bool enabled)
    {
        if (enabled)
        {
            using var key = Registry.CurrentUser.CreateSubKey(RunKeyPath, writable: true);
            key.SetValue(ValueName, BuildCommand(), RegistryValueKind.String);
        }
        else
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKeyPath, writable: true);
            key?.DeleteValue(ValueName, throwOnMissingValue: false);
        }
    }
}
