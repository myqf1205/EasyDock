namespace EasyDock;

public readonly record struct RectI(int Left, int Top, int Right, int Bottom)
{
    public int Width => Right - Left;
    public int Height => Bottom - Top;
    public int CenterX => Left + Width / 2;
    public int CenterY => Top + Height / 2;
}

public static class BlurModes
{
    public const string Off = "Off";          // 通透：no backdrop blur at all
    public const string Wallpaper = "Wallpaper"; // 壁纸模糊：one precomputed wallpaper-only bitmap
    public const string Live = "Live";        // 实时模糊：layer-aware live capture

    public static string Normalize(string? value) => value?.Trim().ToLowerInvariant() switch
    {
        "off" or "clear" or "none" or "transparent" => Off,
        // "Desktop" was the v2 name of the desktop-layer mode; it now maps to
        // the fixed, precomputed wallpaper-only bitmap.
        "desktop" or "desktoponly" or "static" or "wallpaper" => Wallpaper,
        _ => Live,
    };

    public static bool IsEnabled(string? value) => Normalize(value) != Off;
}

public sealed class DockSettings
{
    public string ThemeMode { get; set; } = AppTheme.System; // System follows Windows app mode live
    public string MonitorDevice { get; set; } = "";
    public double PositionX { get; set; } = 50;
    public double PositionY { get; set; } = 100;
    public double CornerRadius { get; set; } = 38;
    public string BlurMode { get; set; } = BlurModes.Live;
    public double BackgroundBlurPercent { get; set; } = BackdropBlurRenderer.DefaultBlurPercent; // 20–100%; maps to 1–20 DIP sigma
    // State/config files written before blur modes existed store the old DIP
    // value under "BackgroundBlur". Accept that field once for a seamless
    // upgrade; new saves contain only BackgroundBlurPercent and BlurMode.
    [System.Text.Json.Serialization.JsonPropertyName("BackgroundBlur")]
    public double LegacyBackgroundBlur
    {
        set
        {
            if (!double.IsFinite(value)) return;
            if (value <= 0.01)
            {
                BlurMode = BlurModes.Off;
                BackgroundBlurPercent = BackdropBlurRenderer.DefaultBlurPercent;
                return;
            }
            BackgroundBlurPercent = Math.Clamp(value * BackdropBlurRenderer.PercentPerDip,
                BackdropBlurRenderer.MinBlurPercent, BackdropBlurRenderer.MaxBlurPercent);
        }
    }
    public double BackgroundTransparency { get; set; } = 0; // 0% full frosted background; 100% hides only the background
    public double ClickAmplitude { get; set; } = 5.0;     // DIP downward dip; also drives dimming
    public double ClickDurationMs { get; set; } = 520;   // full dip -> hold -> return timeline
    public double IconSize { get; set; } = 54.0;          // DIP; Dock capsule and layout follow this
    public double IconSpacing { get; set; } = 18.0;       // DIP gap between neighbouring icons
    public double Magnification { get; set; } = 1.72;     // peak hover scale of the centred icon
    public bool ExpandOnHover { get; set; } = true;       // let icons/Dock sides move aside while magnifying
    public bool StartWithWindows { get; set; }             // HKCU Run registration; mirrored from the registry

    public void Clamp()
    {
        ThemeMode = AppTheme.Normalize(ThemeMode);
        PositionX = Math.Clamp(PositionX, 0, 100);
        PositionY = Math.Clamp(PositionY, 0, 100);
        CornerRadius = Math.Clamp(CornerRadius, 0, 48);
        BlurMode = BlurModes.Normalize(BlurMode);
        if (!double.IsFinite(BackgroundBlurPercent))
            BackgroundBlurPercent = BackdropBlurRenderer.DefaultBlurPercent;
        BackgroundBlurPercent = Math.Clamp(BackgroundBlurPercent,
            BackdropBlurRenderer.MinBlurPercent, BackdropBlurRenderer.MaxBlurPercent);
        if (!double.IsFinite(BackgroundTransparency)) BackgroundTransparency = 0;
        BackgroundTransparency = Math.Clamp(BackgroundTransparency, 0, 100);
        if (!double.IsFinite(ClickAmplitude)) ClickAmplitude = 5.0;
        if (!double.IsFinite(ClickDurationMs)) ClickDurationMs = 520;
        ClickAmplitude = Math.Clamp(ClickAmplitude, 0, 12);
        ClickDurationMs = Math.Clamp(ClickDurationMs, 180, 1000);
        if (!double.IsFinite(IconSize)) IconSize = 54.0;
        if (!double.IsFinite(IconSpacing)) IconSpacing = 18.0;
        if (!double.IsFinite(Magnification)) Magnification = 1.72;
        IconSize = Math.Clamp(IconSize, 32, 84);
        IconSpacing = Math.Clamp(IconSpacing, 2, 48);
        Magnification = Math.Clamp(Magnification, 1.0, 2.5);
        if (MonitorDevice == null) MonitorDevice = "";
    }

    public DockSettings Clone() => new()
    {
        ThemeMode = ThemeMode,
        MonitorDevice = MonitorDevice,
        PositionX = PositionX,
        PositionY = PositionY,
        CornerRadius = CornerRadius,
        BlurMode = BlurMode,
        BackgroundBlurPercent = BackgroundBlurPercent,
        BackgroundTransparency = BackgroundTransparency,
        ClickAmplitude = ClickAmplitude,
        ClickDurationMs = ClickDurationMs,
        IconSize = IconSize,
        IconSpacing = IconSpacing,
        Magnification = Magnification,
        ExpandOnHover = ExpandOnHover,
        StartWithWindows = StartWithWindows,
    };
}

public sealed class DockState
{
    public DockSettings Settings { get; set; } = new();
    public List<string> Items { get; set; } = new();
}

public sealed class MonitorInfo
{
    public string DeviceName { get; set; } = "";
    public bool IsPrimary { get; set; }
    public RectI Monitor { get; set; }
    public RectI Work { get; set; }
    public uint DpiX { get; set; } = 96;
    public uint DpiY { get; set; } = 96;
    public double Scale => Math.Max(0.5, DpiX / 96.0);
    public string Label
    {
        get
        {
            var primary = IsPrimary ? " · 主显示器" : "";
            var dpi = (int)Math.Round(Scale * 100);
            return $"{DeviceName}{primary} · {Monitor.Width}×{Monitor.Height} · {dpi}%";
        }
    }
    public override string ToString() => Label;
}

public sealed class SpringState
{
    public double Value { get; set; } = 1.0;
    public double Velocity { get; set; }
}
