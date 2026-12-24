namespace EasyDock;

public readonly record struct RectI(int Left, int Top, int Right, int Bottom)
{
    public int Width => Right - Left;
    public int Height => Bottom - Top;
    public int CenterX => Left + Width / 2;
    public int CenterY => Top + Height / 2;
}

public sealed class DockSettings
{
    public string ThemeMode { get; set; } = AppTheme.System; // System follows Windows app mode live
    public string MonitorDevice { get; set; } = "";
    public double PositionX { get; set; } = 50;
    public double PositionY { get; set; } = 100;
    public double CornerRadius { get; set; } = 38;
    public double BackgroundBlur { get; set; } = BackdropBlurRenderer.DefaultBlurDip; // Gaussian sigma in DIP; 0 disables live capture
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
        if (!double.IsFinite(BackgroundBlur)) BackgroundBlur = BackdropBlurRenderer.DefaultBlurDip;
        BackgroundBlur = Math.Clamp(BackgroundBlur, 0, BackdropBlurRenderer.MaxBlurDip);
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
        BackgroundBlur = BackgroundBlur,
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
