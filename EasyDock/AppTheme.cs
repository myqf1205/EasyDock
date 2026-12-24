using Microsoft.UI.Xaml;

namespace EasyDock;

/// <summary>Appearance-theme choices stored in settings as stable, readable names.</summary>
public static class AppTheme
{
    public const string System = "System";
    public const string Light = "Light";
    public const string Dark = "Dark";

    public static string Normalize(string? value)
    {
        if (string.Equals(value, Light, StringComparison.OrdinalIgnoreCase)) return Light;
        if (string.Equals(value, Dark, StringComparison.OrdinalIgnoreCase)) return Dark;
        return System;
    }

    public static ElementTheme ToElementTheme(string? value) => Normalize(value) switch
    {
        Light => ElementTheme.Light,
        Dark => ElementTheme.Dark,
        _ => ElementTheme.Default,
    };

    public static string DisplayName(string? value) => Normalize(value) switch
    {
        Light => "浅色",
        Dark => "深色",
        _ => "跟随系统",
    };
}
