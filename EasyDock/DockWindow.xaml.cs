using System.Diagnostics;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.WindowsRuntime;
using System.Text;
using Microsoft.UI.Composition;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.ApplicationModel.DataTransfer;
using Windows.Foundation;
using Windows.Graphics;
using Windows.Storage;
using WinRT.Interop;

namespace EasyDock;

public sealed partial class DockWindow : Window
{
    public const double EmptyWidthDip = 360;
    private const double CapsuleExtraDip = 30.0; // vertical padding of the capsule around the icon
    private const double IconVerticalPadding = CapsuleExtraDip / 2.0;
    private const double ClickDownFraction = 0.28;
    private const double ClickHoldEndFraction = 0.40;
    private const double ClickDimPerDip = 0.06;
    private const double ContextMenuIconScale = 0.92;
    private const double ContextMenuIconOpacity = 0.72;
    // Upper bound for sum_k exp(-0.5*(k/0.93)^2), times spring overshoot and
    // rounding margin (~11%), used to reserve enough transparent window width for
    // the hover magnifier on both sides.
    private const double HoverWeightSumBound = 2.34;
    private const double HoverSpringOvershootFactor = 1.11;
    public const double HoverReservePerSideFactor = HoverWeightSumBound / 2.0 * HoverSpringOvershootFactor;
    private const int SummonMotionDurationMs = 440;
    private const int SummonOpacityDurationMs = 360;
    private const int BlurFrameIntervalMs = 33;
    private const double SummonScaleOvershootFraction = 0.64;
    private const double SummonOpacityPeakFraction = 0.45;
    private const nuint SubclassId = 0x414C5048; // "ALPH"

    // All Dock dimensions are derived from the three user settings so the
    // capsule, icons, spacing, window bounds and magnification room change
    // together. At the defaults these reproduce the original layout exactly
    // (Pad 12, Slot 72, CapsuleHeight 84, Headroom 26, Baseline 95).
    private double IconSize => _app.State.Settings.IconSize * _layoutFit;
    private double IconSpacing => _app.State.Settings.IconSpacing * _layoutFit;
    private double MaxIconScale => _app.State.Settings.Magnification;
    private bool ExpandOnHover => _app.State.Settings.ExpandOnHover;
    private double Pad => Math.Max(8.0, Math.Round(IconSize * 2.0 / 9.0));
    private double Slot => IconSize + IconSpacing;
    private double CapsuleHeight => IconSize + CapsuleExtraDip;
    private double Headroom => Math.Max(4.0, Math.Ceiling(IconSize * MaxIconScale - IconSize - IconVerticalPadding + 2.0));
    private double WindowHeightDip => Headroom + CapsuleHeight;
    private double Baseline => Headroom + (CapsuleHeight + IconSize) / 2.0;
    private double IconBase => IconSize;

    private enum DockMode { Bottom, AnimatingIn, Foreground, AnimatingOut }

    private sealed class IconView
    {
        public required string Path;
        public required Grid Root;
        public required CompositeTransform Transform;
        public Image? Image;
        public TextBlock? Fallback;
    }

    private sealed class ClickEffect
    {
        public required string Path;
        public long StartTimestamp;
        public double DurationMs;
        public double Amplitude;
        public bool LaunchPending;
    }

    private readonly App _app;
    private readonly IntPtr _hwnd;
    private readonly DispatcherQueue _uiQueue;
    private readonly AppWindow _appWindow;
    private readonly NativeMethods.SubclassProc _subclassProc;
    private readonly SolidColorBrush _normalBorderBrush = new(Windows.UI.Color.FromArgb(0x52, 255, 255, 255));
    private readonly SolidColorBrush _accentBorderBrush = new(Windows.UI.Color.FromArgb(0xD0, 121, 194, 255));
    private readonly SolidColorBrush _capsuleOverlayBrush = new(Windows.UI.Color.FromArgb(0x30, 0x13, 0x1A, 0x28));
    private readonly SolidColorBrush _iconFallbackBrush = new(Windows.UI.Color.FromArgb(255, 255, 255, 255));
    private readonly Dictionary<string, double> _emptyCenters = new(StringComparer.OrdinalIgnoreCase);

    private readonly List<IconView> _iconViews = new();
    private readonly List<SpringState> _scaleSprings = new();
    private readonly List<SpringState> _shiftSprings = new();
    private readonly List<ClickEffect> _clickEffects = new();
    private readonly List<double> _currentCentersWindowLocal = new();

    private bool _springAnimating;
    private bool _slideRunning;
    private long _lastSpringTicks;
    private DispatcherQueueTimer? _pendingSinkTimer;
    private DispatcherQueueTimer? _foregroundWatchTimer;
    private MenuFlyout? _activeContextMenu;
    // A context menu opened from the desktop layer temporarily activates the
    // Dock so the native flyout is topmost and gets normal light-dismiss/keyboard
    // behavior. The Dock's own mode stays Bottom; this flag restores the layer.
    private bool _contextMenuRaised;
    private IntPtr _contextMenuPreviousForeground;
    private long _foregroundLostSince;
    private bool _iconMenuOpen;
    private bool _menuPopupExclusionErrorLogged;
    private double _layoutFit = 1.0;
    private double _hoverReserveDip;
    private double _currentCapsuleLeftDip;
    private double _currentCapsuleWidthDip;
    private RectI _slideFrom;
    private RectI _slideTo;
    private IntPtr _slideZ;
    private long _slideStartTick;
    private int _slideDurationMs = 1;
    private Func<double, double> _slideEase = EaseOutCubic;
    private Action? _slideDone;
    private int _animationToken;

    private DockMode _mode = DockMode.Bottom;
    private volatile bool _disposed;
    private bool _pointerInside;
    private double _pointerX;
    private int _pressedIndex = -1;
    private int _contextMenuIconIndex = -1;

    private bool _dragEligible;
    private bool _dragActive;
    private int _dragDownIndex = -1;
    private int _dragFromIndex = -1;
    private int _dragTargetIndex = -1;
    private double _dragOffsetX;
    private Point _pointerDownPoint;

    private bool _externalDragOver;
    private bool _pendingSink;
    private BackdropBlurRequest? _backdropBlurRequest;
    private CancellationTokenSource? _backdropBlurCts;
    private Task? _backdropBlurWorker;
    private readonly object _blurFrameGate = new();
    private BlurFrame? _pendingBlurFrame;
    private bool _blurFrameApplyQueued;
    private WriteableBitmap? _blurTexture;
    private int _blurTextureWidth;
    private int _blurTextureHeight;
    private bool _backdropBlurErrorLogged;
    private bool _backdropForegroundLayer;
    private bool _captureExclusionActive;
    private bool _captureExclusionErrorLogged;
    private long _backdropBlurRevision;
    private CancellationTokenSource? _wallpaperBlurCts;
    private string? _wallpaperBlurKey;
    private bool _wallpaperBlurErrorLogged;
    private long _blurFramesRendered;
    private long _blurFramesApplied;
    private long _blurLastRenderedTick;
    private bool _blurLastScreenCapture;
    private RectI _backdropCanvasScreenRect;
    private RectI _backdropMonitorScreenRect;
    private double _backdropScale = 1.0;
    private double _backdropCanvasWidthDip;
    private double _backdropCanvasHeightDip;
    private BackdropVisualAnimation _backdropVisualAnimation;
    private long _backdropVisualStartTick;
    private double _backdropVisualScale = 1.0;
    private double _backdropVisualOpacity = 1.0;
    private CompositionRoundedRectangleGeometry? _backdropClipGeometry;

    private enum BackdropVisualAnimation { None, PopIn, Sink }

    private sealed record BackdropBlurRequest(RectI ScreenRect, double SurfaceWidthDip, double SurfaceHeightDip,
        double BlurDip, bool ScreenCapture, long Revision);

    public IntPtr Hwnd => _hwnd;
    public bool IsSummonedOrAnimating => _mode == DockMode.Foreground || _mode == DockMode.AnimatingIn;

    private double RestCapsuleWidthDip(int itemCount) => itemCount == 0 ? EmptyWidthDip : Pad * 2 + itemCount * Slot;

    /// <summary>Full window width in DIP, including the transparent side reserve for hover expansion.</summary>
    public double CalcWidthDip(int itemCount) =>
        RestCapsuleWidthDip(itemCount) + (itemCount == 0 || _hoverReserveDip <= 0 ? 0 : 2 * _hoverReserveDip);

    public DockWindow(App app)
    {
        _app = app;
        InitializeComponent();
        _uiQueue = DispatcherQueue;
        SystemBackdrop = new TransparentBackdrop();

        _hwnd = WindowNative.GetWindowHandle(this);
        NativeMethods.ConfigureTransparentWindow(_hwnd);
        _appWindow = AppWindow;
        _appWindow.Title = "EasyDock";
        if (_appWindow.Presenter is OverlappedPresenter presenter)
        {
            presenter.SetBorderAndTitleBar(false, false);
            presenter.IsResizable = false;
            presenter.IsMaximizable = false;
            presenter.IsMinimizable = false;
            presenter.IsAlwaysOnTop = false;
        }
        // The presenter still leaves WS_DLGFRAME/WS_SYSMENU style bits, which
        // render a thin dark line across the top of the transparent client area.
        // Strip them before the window is shown for the first time.
        NativeMethods.RemoveWindowFrameStyles(_hwnd);
        NativeMethods.UpdateExStyle(_hwnd, NativeMethods.WS_EX_TOOLWINDOW | NativeMethods.WS_EX_NOACTIVATE,
            NativeMethods.WS_EX_APPWINDOW | NativeMethods.WS_EX_TOPMOST);

        _subclassProc = DockSubclassProc;
        _ = NativeMethods.SetWindowSubclass(_hwnd, _subclassProc, SubclassId, 0);
        // Accepted file drags from Explorer reach WinUI through OLE normally.
        // Also accept the classic WM_DROPFILES path as a fallback for drag
        // sources that use it; both routes end in the same AddDroppedPaths.
        NativeMethods.DragAcceptFiles(_hwnd, true);
        _ = NativeMethods.ChangeWindowMessageFilterEx(_hwnd, NativeMethods.WM_DROPFILES, NativeMethods.MSGFLT_ALLOW, IntPtr.Zero);
        _ = NativeMethods.ChangeWindowMessageFilterEx(_hwnd, NativeMethods.WM_COPYGLOBALDATA, NativeMethods.MSGFLT_ALLOW, IntPtr.Zero);
        _ = NativeMethods.ChangeWindowMessageFilterEx(_hwnd, NativeMethods.WM_COPYDATA, NativeMethods.MSGFLT_ALLOW, IntPtr.Zero);

        Activated += DockWindow_Activated;
        Closed += DockWindow_Closed;
        RootGrid.ActualThemeChanged += (_, _) => UpdateThemePalette();
        UiFrameClock.Tick += OnUiFrameTick;

        UpdateLayoutFit();
        UpdateCornerRadius();
        ApplyAppearanceTheme();
        RebuildIcons(animate: false, oldCenters: null);
        _app.Log("Dock hwnd=0x" + _hwnd.ToInt64().ToString("X") + " chrome configured style=0x" +
                 NativeMethods.GetWindowLongPtr(_hwnd, NativeMethods.GWL_STYLE).ToInt64().ToString("X"));
    }

    // ---------------------------------------------------------------------
    // Window mode / z-order / geometry
    // ---------------------------------------------------------------------

    private void ApplyExStyles(bool foreground)
    {
        long setBits = NativeMethods.WS_EX_TOOLWINDOW;
        long clearBits = NativeMethods.WS_EX_APPWINDOW;
        if (foreground) clearBits |= NativeMethods.WS_EX_NOACTIVATE;
        else setBits |= NativeMethods.WS_EX_NOACTIVATE;
        NativeMethods.UpdateExStyle(_hwnd, setBits, clearBits);
    }

    /// <summary>
    /// Fit the rest layout plus the transparent hover-expansion reserve inside
    /// the selected monitor's usable width. If it would overflow, shrink the
    /// layout metrics uniformly (settings values are left untouched).
    /// </summary>
    private void UpdateLayoutFit()
    {
        double oldReserve = _hoverReserveDip;
        int n = _app.State.Items.Count;
        if (n == 0)
        {
            _layoutFit = 1.0;
            _hoverReserveDip = 0;
            if (_pointerInside) _pointerX += _hoverReserveDip - oldReserve;
            return;
        }
        double configuredIcon = _app.State.Settings.IconSize;
        double configuredSpacing = _app.State.Settings.IconSpacing;
        double layoutMaxScale = Math.Max(MaxIconScale, 1.12);
        var monitor = _app.GetSelectedMonitor();
        double availableWidth = monitor.Monitor.Width / monitor.Scale - 24.0; // 12 DIP side margins
        double fit = 1.0;
        for (int iteration = 0; iteration < 12; ++iteration)
        {
            double icon = configuredIcon * fit;
            double spacing = configuredSpacing * fit;
            double pad = Math.Max(8.0, Math.Round(icon * 2.0 / 9.0));
            double restWidth = pad * 2.0 + n * (icon + spacing);
            double reserve = ExpandOnHover
                ? icon * (layoutMaxScale - 1.0) * HoverReservePerSideFactor
                : 0.0;
            double maximumWindowWidth = restWidth + 2.0 * reserve;
            if (availableWidth <= 0 || maximumWindowWidth <= availableWidth + 0.01) break;
            double next = Math.Max(0.2, (availableWidth - 4.0) / maximumWindowWidth);
            if (next >= fit - 0.00001) break;
            fit = next;
        }
        _layoutFit = fit;
        double effectiveIcon = configuredIcon * fit;
        _hoverReserveDip = ExpandOnHover
            ? effectiveIcon * (layoutMaxScale - 1.0) * HoverReservePerSideFactor
            : 0.0;
        // The window-local slot coordinates shift by the reserve delta (the
        // window itself is re-centred on the same resting capsule). Keep an
        // active hover anchored if the reserve changes via Settings.
        if (_pointerInside) _pointerX += _hoverReserveDip - oldReserve;
    }

    private void ApplyLayoutDimensions(double widthDip)
    {
        AnimatedRoot.Width = widthDip;
        AnimatedRoot.Height = WindowHeightDip;
        IconsCanvas.Width = widthDip;
        IconsCanvas.Height = WindowHeightDip;
        OverlayCanvas.Width = widthDip;
        OverlayCanvas.Height = WindowHeightDip;
        CapsuleHost.Height = CapsuleHeight;
        EmptyHint.Height = CapsuleHeight;
        // Resting capsule is centred inside the full window; the space on both
        // sides is the transparent reserve used by the hover expansion.
        CapsuleHost.HorizontalAlignment = HorizontalAlignment.Left;
        CapsuleHost.Width = RestCapsuleWidthDip(_app.State.Items.Count);
        CapsuleHost.Margin = new Thickness(
            Math.Max(0.0, (widthDip - CapsuleHost.Width) / 2.0), 0, 0, 0);
    }

    /// <summary>
    /// Position the capsule and icons for the current hover spring scales.
    /// While hovering, each enlarged icon occupies a wider layout slot; slots
    /// cascade outwards from the Dock centre and the capsule (plus all icon
    /// positions) expands left/right into the pre-reserved transparent margin.
    /// The HWND rectangle stays fixed, so pointer coordinates and drag logic do
    /// not move around during the animation.
    /// </summary>
    private void ApplyHoverLayout()
    {
        int n = Math.Min(_iconViews.Count, _scaleSprings.Count);
        if (n == 0)
        {
            _currentCentersWindowLocal.Clear();
            double emptyWidth = CalcWidthDip(0);
            _currentCapsuleLeftDip = 0;
            _currentCapsuleWidthDip = emptyWidth;
            CapsuleHost.Width = emptyWidth;
            CapsuleHost.Margin = new Thickness(0);
            ApplyHoverWindowWidths(emptyWidth);
            UpdateSlotIndicator();
            UpdateBackdropGeometry();
            return;
        }

        double windowWidth = CalcWidthDip(n);
        ApplyHoverWindowWidths(windowWidth);
        double layoutMaxScale = Math.Max(MaxIconScale, 1.12);
        bool expand = ExpandOnHover;
        var layoutScales = new double[n];
        double total = Pad * 2.0;
        for (int i = 0; i < n; ++i)
        {
            double scale = 1.0;
            if (expand)
            {
                // Scales below 1 (new-icon pop-in, press shrink) must not shrink
                // the slot: only magnified icons demand extra horizontal room.
                scale = Math.Min(Math.Max(_scaleSprings[i].Value, 1.0), layoutMaxScale);
            }
            layoutScales[i] = scale;
            total += IconBase * scale + IconSpacing;
        }

        double margin = Math.Max(0.0, (windowWidth - total) / 2.0);
        if (_currentCentersWindowLocal.Count != n)
        {
            _currentCentersWindowLocal.Clear();
            for (int i = 0; i < n; ++i) _currentCentersWindowLocal.Add(0);
        }
        double x = margin + Pad;
        for (int i = 0; i < n; ++i)
        {
            double slotWidth = IconBase * layoutScales[i] + IconSpacing;
            double center = x + slotWidth / 2.0;
            _currentCentersWindowLocal[i] = center;
            Canvas.SetLeft(_iconViews[i].Root, center - IconBase / 2.0);
            x += slotWidth;
        }
        _currentCapsuleLeftDip = margin;
        _currentCapsuleWidthDip = total;
        CapsuleHost.Width = total;
        CapsuleHost.Margin = new Thickness(margin, 0, 0, 0);
        UpdateSlotIndicator();
        UpdateBackdropGeometry();
    }

    private void ApplyHoverWindowWidths(double windowWidthDip)
    {
        if (Math.Abs(AnimatedRoot.Width - windowWidthDip) > 0.01) AnimatedRoot.Width = windowWidthDip;
        if (Math.Abs(IconsCanvas.Width - windowWidthDip) > 0.01) IconsCanvas.Width = windowWidthDip;
        if (Math.Abs(OverlayCanvas.Width - windowWidthDip) > 0.01) OverlayCanvas.Width = windowWidthDip;
    }

    private void UpdateCornerRadius()
    {
        double r = _app.State.Settings.CornerRadius;
        // A large radius must not exceed half of a small capsule (e.g. icon size
        // 32 -> capsule 62); WinUI clamps anyway, but keep all pieces consistent.
        double effective = Math.Min(r, CapsuleHeight / 2.0);
        var radius = new CornerRadius(effective);
        CapsuleOverlay.CornerRadius = radius;
        DropSlotIndicator.CornerRadius = new CornerRadius(Math.Max(2, Math.Min(r - 8, (CapsuleHeight - 12) / 2.0)));
    }

    private void ApplyAppearanceTheme()
    {
        ElementTheme requested = AppTheme.ToElementTheme(_app.State.Settings.ThemeMode);
        if (RootGrid.RequestedTheme != requested) RootGrid.RequestedTheme = requested;
        UpdateThemePalette();
    }

    /// <summary>
    /// Update the small set of non-XAML theme colors (glass tint, outline and
    /// fallback glyph). Called both when the setting changes and by
    /// ActualThemeChanged when "follow Windows" observes a system theme switch.
    /// </summary>
    private void UpdateThemePalette()
    {
        bool light = RootGrid.ActualTheme == ElementTheme.Light;
        if (light)
        {
            _normalBorderBrush.Color = Windows.UI.Color.FromArgb(0x4D, 0x10, 0x18, 0x24);
            _accentBorderBrush.Color = Windows.UI.Color.FromArgb(0xE0, 0x00, 0x6C, 0xBE);
            _iconFallbackBrush.Color = Windows.UI.Color.FromArgb(255, 27, 28, 31);
        }
        else
        {
            _normalBorderBrush.Color = Windows.UI.Color.FromArgb(0x52, 255, 255, 255);
            _accentBorderBrush.Color = Windows.UI.Color.FromArgb(0xD0, 121, 194, 255);
            _iconFallbackBrush.Color = Windows.UI.Color.FromArgb(255, 255, 255, 255);
        }
        CapsuleOverlay.BorderBrush = _externalDragOver ? _accentBorderBrush : _normalBorderBrush;
        DropSlotIndicator.BorderBrush = _accentBorderBrush;
        UpdateBackgroundAppearance();
    }

    /// <summary>
    /// Keep the live blurred backdrop at full strength and let the transparency
    /// slider fade only the tinted glass overlay. Blur amount therefore changes
    /// visible softness directly; setting it to zero hides the capture layer.
    /// </summary>
    private void UpdateBackgroundAppearance()
    {
        double transparency = Math.Clamp(_app.State.Settings.BackgroundTransparency, 0, 100);
        double opacity = 1.0 - transparency / 100.0;
        bool light = RootGrid.ActualTheme == ElementTheme.Light;
        CapsuleOverlay.Background = _capsuleOverlayBrush;
        _capsuleOverlayBrush.Color = light
            ? Windows.UI.Color.FromArgb((byte)Math.Round(0xE6 * opacity), 0xF7, 0xF9, 0xFC)
            : Windows.UI.Color.FromArgb((byte)Math.Round(0x30 * opacity), 0x13, 0x1A, 0x28);
        if (_backdropVisualAnimation == BackdropVisualAnimation.None)
            CapsuleBlurImage.Opacity = 1.0;

        string blurMode = BlurModes.Normalize(_app.State.Settings.BlurMode);
        if (blurMode != BlurModes.Live) SetCaptureExclusion(false);
        if (blurMode == BlurModes.Live)
        {
            StopWallpaperBlur();
            EnsureBackdropBlurWorker();
            RefreshBackdropBlur();
        }
        else if (blurMode == BlurModes.Wallpaper)
        {
            // The wallpaper mode is a single cached bitmap: no capture worker,
            // no 30 fps loop, no desktop or window sampling.
            StopBackdropBlurWorker();
            DiscardPendingBlurFrame();
            RefreshBackdropBlur();
        }
        else
        {
            StopBackdropBlurWorker();
            StopWallpaperBlur();
            CapsuleBlurImage.Visibility = Visibility.Collapsed;
            CapsuleBlurImage.Source = null;
            _blurTexture = null;
            _blurTextureWidth = 0;
            _blurTextureHeight = 0;
            DiscardPendingBlurFrame();
        }
    }

    /// <summary>Temporarily stop sampling while a Dock popup is open; keep the last backdrop visible.</summary>
    private void PauseBackdropBlurCapture()
    {
        Volatile.Write(ref _backdropBlurRequest, null);
        DiscardPendingBlurFrame();
    }

    private void EnsureBackdropBlurWorker()
    {
        if (_backdropBlurWorker is not { IsCompleted: false }) StartBackdropBlurWorker();
    }

    private void StartBackdropBlurWorker()
    {
        var cts = new CancellationTokenSource();
        _backdropBlurCts = cts;
        _backdropBlurWorker = Task.Run(async () =>
        {
            try { await RunBackdropBlurWorkerAsync(cts.Token); }
            finally { cts.Dispose(); }
        });
    }

    private void StopBackdropBlurWorker()
    {
        Volatile.Write(ref _backdropBlurRequest, null);
        var cts = _backdropBlurCts;
        _backdropBlurCts = null;
        _backdropBlurWorker = null;
        cts?.Cancel();
    }

    private void StopWallpaperBlur()
    {
        var cts = _wallpaperBlurCts;
        _wallpaperBlurCts = null;
        _wallpaperBlurKey = null;
        try { cts?.Cancel(); } catch (ObjectDisposedException) { }
    }

    /// <summary>
    /// Prepare the 壁纸模糊 bitmap exactly once for the current geometry. It is
    /// a wallpaper-fit render followed by a 50% blur; nothing polls or samples
    /// the desktop afterward and no background worker remains while it is shown.
    /// </summary>
    private void EnsureWallpaperBlurFrame()
    {
        if (_disposed || BlurModes.Normalize(_app.State.Settings.BlurMode) != BlurModes.Wallpaper)
            return;
        RectI canvas = _backdropCanvasScreenRect;
        RectI monitor = _backdropMonitorScreenRect;
        double scale = _backdropScale;
        double widthDip = _backdropCanvasWidthDip;
        double heightDip = _backdropCanvasHeightDip;
        if (canvas.Width < 2 || canvas.Height < 2 || monitor.Width < 2 ||
            widthDip < 2 || heightDip < 2 || !double.IsFinite(scale) || scale <= 0)
            return;

        string key = WallpaperBlurRenderer.BuildKey(canvas, monitor, scale, widthDip, heightDip);
        if (string.Equals(_wallpaperBlurKey, key, StringComparison.Ordinal)) return;
        StopWallpaperBlur();
        _wallpaperBlurKey = key;
        var cts = new CancellationTokenSource();
        _wallpaperBlurCts = cts;
        _ = Task.Run(() =>
        {
            BlurFrame? built = null;
            try
            {
                built = WallpaperBlurRenderer.Render(canvas, monitor, scale, widthDip, heightDip);
                if (cts.IsCancellationRequested) return;
                BlurFrame? completed = built;
                built = null;
                if (!_uiQueue.TryEnqueue(() => ApplyWallpaperBlurFrame(key, completed)))
                    completed?.Return();
            }
            catch (Exception ex) when (!cts.IsCancellationRequested)
            {
                _ = _uiQueue.TryEnqueue(() => OnWallpaperBlurFailed(key, ex));
            }
            finally
            {
                built?.Return();
                cts.Dispose();
            }
        });
    }

    private void ApplyWallpaperBlurFrame(string key, BlurFrame? frame)
    {
        try
        {
            if (frame == null)
            {
                OnWallpaperBlurFailed(key, null);
                return;
            }
            if (_disposed || _wallpaperBlurKey != key ||
                BlurModes.Normalize(_app.State.Settings.BlurMode) != BlurModes.Wallpaper)
                return;
            DisplayBlurFrame(frame);
        }
        finally
        {
            frame?.Return();
        }
    }

    private void OnWallpaperBlurFailed(string key, Exception? ex)
    {
        if (_disposed || _wallpaperBlurKey != key) return;
        _wallpaperBlurKey = null;
        if (_wallpaperBlurErrorLogged) return;
        _wallpaperBlurErrorLogged = true;
        _app.Log(ex == null
            ? "Wallpaper blur unavailable: wallpaper image could not be read."
            : "Wallpaper blur unavailable: " + ex);
    }

    private async Task RunBackdropBlurWorkerAsync(CancellationToken cancellationToken)
    {
        using var renderer = new BackdropBlurRenderer();
        using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(BlurFrameIntervalMs));
        bool hasCaptureResources = false;
        try
        {
            while (await timer.WaitForNextTickAsync(cancellationToken))
            {
                BackdropBlurRequest? request = Volatile.Read(ref _backdropBlurRequest);
                if (request == null)
                {
                    if (hasCaptureResources)
                    {
                        renderer.Reset();
                        hasCaptureResources = false;
                    }
                    continue;
                }

                hasCaptureResources = true;
                BlurFrame? frame;
                try
                {
                    frame = renderer.Render(request.ScreenRect, request.SurfaceWidthDip,
                        request.SurfaceHeightDip, request.BlurDip, request.ScreenCapture);
                }
                catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
                {
                    // Capture can briefly fail while the desktop is switching
                    // composition/foreground (BitBlt/WDA is transiently busy).
                    // Drop the cached surface and retry on the next tick; keep
                    // the last valid frame visible instead of disabling blur.
                    renderer.Reset();
                    hasCaptureResources = false;
                    _ = _uiQueue.TryEnqueue(() => LogBackdropBlurRetry(ex));
                    continue;
                }
                if (frame == null) continue;
                if (cancellationToken.IsCancellationRequested)
                {
                    frame.Return();
                    break;
                }
                Interlocked.Increment(ref _blurFramesRendered);
                Interlocked.Exchange(ref _blurLastRenderedTick, Stopwatch.GetTimestamp());
                Volatile.Write(ref _blurLastScreenCapture, request.ScreenCapture);
                QueueBackdropBlurFrame(frame);
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
        }
        catch (Exception ex)
        {
            _ = _uiQueue.TryEnqueue(() => OnBackdropBlurFailed(ex));
        }
    }

    private void QueueBackdropBlurFrame(BlurFrame frame)
    {
        bool scheduleApply = false;
        BlurFrame? discard = null;
        lock (_blurFrameGate)
        {
            if (_disposed)
            {
                discard = frame;
            }
            else
            {
                discard = _pendingBlurFrame;
                _pendingBlurFrame = frame;
                if (!_blurFrameApplyQueued)
                {
                    _blurFrameApplyQueued = true;
                    scheduleApply = true;
                }
            }
        }
        discard?.Return();
        if (scheduleApply) _ = _uiQueue.TryEnqueue(ApplyPendingBackdropBlurFrame);
    }

    private void ApplyPendingBackdropBlurFrame()
    {
        BlurFrame? frame;
        lock (_blurFrameGate)
        {
            frame = _pendingBlurFrame;
            _pendingBlurFrame = null;
            _blurFrameApplyQueued = false;
        }
        if (frame == null) return;
        try
        {
            if (_disposed || _backdropBlurRequest == null ||
                !BlurModes.IsEnabled(_app.State.Settings.BlurMode))
                return;
            DisplayBlurFrame(frame);
            Interlocked.Increment(ref _blurFramesApplied);
        }
        finally
        {
            frame.Return();
        }
    }

    /// <summary>Copy a completed opaque BGRA frame into the one backdrop bitmap.</summary>
    private void DisplayBlurFrame(BlurFrame frame)
    {
        if (_blurTexture == null || _blurTextureWidth != frame.Width || _blurTextureHeight != frame.Height)
        {
            _blurTexture = new WriteableBitmap(frame.Width, frame.Height);
            _blurTextureWidth = frame.Width;
            _blurTextureHeight = frame.Height;
        }
        using (Stream stream = _blurTexture.PixelBuffer.AsStream())
        {
            stream.Position = 0;
            stream.Write(frame.Pixels, 0, frame.Length);
        }
        _blurTexture.Invalidate();
        if (!ReferenceEquals(CapsuleBlurImage.Source, _blurTexture))
            CapsuleBlurImage.Source = _blurTexture;
        CapsuleBlurImage.Visibility = Visibility.Visible;
    }

    private void DiscardPendingBlurFrame()
    {
        BlurFrame? pending;
        lock (_blurFrameGate)
        {
            pending = _pendingBlurFrame;
            _pendingBlurFrame = null;
        }
        pending?.Return();
    }

    private void OnBackdropBlurFailed(Exception ex)
    {
        if (_disposed) return;
        StopBackdropBlurWorker();
        CapsuleBlurImage.Source = null;
        CapsuleBlurImage.Visibility = Visibility.Collapsed;
        _blurTexture = null;
        _blurTextureWidth = 0;
        _blurTextureHeight = 0;
        DiscardPendingBlurFrame();
        if (!_backdropBlurErrorLogged)
        {
            _backdropBlurErrorLogged = true;
            _app.Log("Live backdrop blur unavailable: " + ex);
        }
    }

    private void LogBackdropBlurRetry(Exception ex)
    {
        if (_disposed || _backdropBlurErrorLogged) return;
        _backdropBlurErrorLogged = true;
        _app.Log("Live backdrop capture busy; retrying: " + ex.Message);
    }

    /// <summary>
    /// WDA_EXCLUDEFROMCAPTURE stays on for the whole foreground session. The
    /// previous per-frame on/off toggle made DWM re-evaluate the window every
    /// 33ms, which caused desktop-wide stalls even though CPU looked idle.
    /// </summary>
    private bool SetCaptureExclusion(bool enabled)
    {
        if (_captureExclusionActive == enabled) return true;
        uint affinity = enabled ? NativeMethods.WDA_EXCLUDEFROMCAPTURE : 0;
        if (!NativeMethods.SetWindowDisplayAffinity(_hwnd, affinity))
        {
            if (!_captureExclusionErrorLogged)
            {
                _captureExclusionErrorLogged = true;
                _app.Log("SetWindowDisplayAffinity(" + enabled + ") failed: " + Marshal.GetLastWin32Error());
            }
            return false;
        }
        _captureExclusionErrorLogged = false;
        _captureExclusionActive = enabled;
        return true;
    }

    private void RefreshBackdropBlur()
    {
        if (_disposed) return;
        string blurMode = BlurModes.Normalize(_app.State.Settings.BlurMode);
        bool wantCaptureExclusion = blurMode == BlurModes.Live && _backdropForegroundLayer;
        bool exclusionReady = SetCaptureExclusion(wantCaptureExclusion);
        if (blurMode == BlurModes.Off)
        {
            Volatile.Write(ref _backdropBlurRequest, null);
            return;
        }
        UpdateBackdropGeometry();
        if (_backdropCanvasScreenRect.Width < 2 || _backdropCanvasScreenRect.Height < 2 ||
            _backdropCanvasWidthDip < 2 || _backdropCanvasHeightDip < 2)
        {
            Volatile.Write(ref _backdropBlurRequest, null);
            return;
        }
        if (blurMode == BlurModes.Wallpaper)
        {
            // No request and no worker: prepare (once) and reuse a single
            // static, wallpaper-only bitmap.
            Volatile.Write(ref _backdropBlurRequest, null);
            EnsureWallpaperBlurFrame();
            return;
        }
        // Keep the two layers separate: the resting desktop Dock uses only the
        // shell (wallpaper and desktop icons, never windows above it). A
        // summoned Dock or a context menu raised to the foreground reads the
        // composited screen, with the Dock and its flyouts excluded.
        bool screenCapture = _backdropForegroundLayer && exclusionReady;
        long revision = ++_backdropBlurRevision;
        Volatile.Write(ref _backdropBlurRequest, new BackdropBlurRequest(
            _backdropCanvasScreenRect, _backdropCanvasWidthDip, _backdropCanvasHeightDip,
            BackdropBlurRenderer.BlurDipFromPercent(_app.State.Settings.BackgroundBlurPercent),
            screenCapture, revision));
    }

    /// <summary>
    /// Keep a screen-anchored backdrop canvas that covers the resting Dock and
    /// its whole visible slide path. The window moves during animation, so the
    /// canvas gets the inverse offset and its clip describes the live capsule
    /// silhouette in canvas coordinates. Both are updated for every slide tick.
    /// </summary>
    private void UpdateBackdropGeometry()
    {
        if (_disposed || !NativeMethods.GetWindowRect(_hwnd, out var currentRaw)) return;
        var window = currentRaw.ToRectI();
        var target = ComputeTargetRect(out var monitor);
        double scale = NativeMethods.GetDpiForWindow(_hwnd) / 96.0;
        if (!double.IsFinite(scale) || scale <= 0) scale = monitor.Scale;

        int canvasBottom = Math.Max(target.Bottom, monitor.Monitor.Bottom);
        var canvas = new RectI(target.Left, target.Top, target.Right, canvasBottom);
        _backdropCanvasScreenRect = canvas;
        _backdropMonitorScreenRect = monitor.Monitor;
        _backdropScale = scale;
        _backdropCanvasWidthDip = canvas.Width / scale;
        _backdropCanvasHeightDip = canvas.Height / scale;
        if (Math.Abs(CapsuleBlurImage.Width - _backdropCanvasWidthDip) > 0.01)
            CapsuleBlurImage.Width = _backdropCanvasWidthDip;
        if (Math.Abs(CapsuleBlurImage.Height - _backdropCanvasHeightDip) > 0.01)
            CapsuleBlurImage.Height = _backdropCanvasHeightDip;
        BackdropCanvasTransform.X = (canvas.Left - window.Left) / scale;
        BackdropCanvasTransform.Y = (canvas.Top - window.Top) / scale;

        EvaluateBackdropVisualState();
        CapsuleBlurImage.Opacity = Math.Clamp(_backdropVisualOpacity, 0, 1);
        UpdateBackdropClipGeometry(window, target, scale);
    }

    private void EnsureBackdropClip()
    {
        if (_backdropClipGeometry != null) return;
        var visual = ElementCompositionPreview.GetElementVisual(CapsuleBlurImage);
        var compositor = visual.Compositor;
        _backdropClipGeometry = compositor.CreateRoundedRectangleGeometry();
        visual.Clip = compositor.CreateGeometricClip(_backdropClipGeometry);
    }

    private void UpdateBackdropClipGeometry(RectI window, RectI target, double scale)
    {
        EnsureBackdropClip();
        if (_backdropClipGeometry == null) return;
        double surfaceWidth = AnimatedRoot.Width;
        double surfaceHeight = AnimatedRoot.Height;
        if (!double.IsFinite(surfaceWidth) || surfaceWidth <= 1) return;
        if (!double.IsFinite(surfaceHeight) || surfaceHeight <= 1) return;

        double s = Math.Clamp(_backdropVisualScale, 0.05, 2.0);
        double capsuleHeight = CapsuleHeight;
        double radius = Math.Min(_app.State.Settings.CornerRadius, capsuleHeight / 2.0);
        // AnimatedRoot scales about (width/2, height): the bottom-centre stays
        // put while the rest of the capsule expands/contracts and slides.
        double leftLocal = surfaceWidth * 0.5 + s * (_currentCapsuleLeftDip - surfaceWidth * 0.5);
        double topLocal = surfaceHeight - s * capsuleHeight;
        double left = (window.Left - target.Left) / scale + leftLocal;
        double top = (window.Top - target.Top) / scale + topLocal;
        double width = Math.Max(0.0, _currentCapsuleWidthDip * s);
        double height = Math.Max(0.0, capsuleHeight * s);
        _backdropClipGeometry.Offset = new Vector2((float)left, (float)top);
        _backdropClipGeometry.Size = new Vector2((float)width, (float)height);
        float corner = (float)Math.Max(0.0, radius * s);
        _backdropClipGeometry.CornerRadius = new Vector2(corner, corner);
    }

    /// <summary>Match the composition pop/sink keyframes so the clip mask stays registered.</summary>
    private void EvaluateBackdropVisualState()
    {
        double elapsed = Math.Max(0.0,
            (Stopwatch.GetTimestamp() - _backdropVisualStartTick) * 1000.0 / Stopwatch.Frequency);
        if (_backdropVisualAnimation == BackdropVisualAnimation.PopIn)
        {
            const double overshoot = 1.035;
            double p = Math.Clamp(elapsed / (double)SummonMotionDurationMs, 0.0, 1.0);
            double s;
            if (p < SummonScaleOvershootFraction)
            {
                s = 0.76 + (overshoot - 0.76) * CubicBezierEase(0.16, 0.84, 0.3, 1.0,
                    p / SummonScaleOvershootFraction);
            }
            else
            {
                s = overshoot + (1.0 - overshoot) * CubicBezierEase(0.2, 0.7, 0.25, 1.0,
                    (p - SummonScaleOvershootFraction) / (1.0 - SummonScaleOvershootFraction));
            }
            double op = Math.Clamp(elapsed / (double)SummonOpacityDurationMs, 0.0, 1.0);
            if (op < SummonOpacityPeakFraction)
                op = CubicBezierEase(0.16, 0.84, 0.3, 1.0, op / SummonOpacityPeakFraction);
            else
                op = 1.0;
            _backdropVisualScale = s;
            _backdropVisualOpacity = op;
        }
        else if (_backdropVisualAnimation == BackdropVisualAnimation.Sink)
        {
            double p = Math.Clamp(elapsed / 180.0, 0.0, 1.0);
            _backdropVisualScale = 1.0 + (0.87 - 1.0) * CubicBezierEase(0.55, 0.0, 0.8, 0.35, p);
            double op = Math.Clamp(elapsed / 170.0, 0.0, 1.0);
            _backdropVisualOpacity = 1.0 - CubicBezierEase(0.55, 0.0, 0.8, 0.35, op);
        }
        else
        {
            _backdropVisualScale = 1.0;
            _backdropVisualOpacity = 1.0;
        }
    }

    private static double CubicBezierEase(double x1, double y1, double x2, double y2, double x)
    {
        x = Math.Clamp(x, 0.0, 1.0);
        if (x <= 0.0) return 0.0;
        if (x >= 1.0) return 1.0;
        double lo = 0.0, hi = 1.0;
        for (int i = 0; i < 24; ++i)
        {
            double t = (lo + hi) * 0.5;
            double u = 1.0 - t;
            double bx = 3.0 * u * u * t * x1 + 3.0 * u * t * t * x2 + t * t * t;
            if (bx < x) lo = t; else hi = t;
        }
        double tt = (lo + hi) * 0.5;
        double uu = 1.0 - tt;
        return 3.0 * uu * uu * tt * y1 + 3.0 * uu * tt * tt * y2 + tt * tt * tt;
    }

    /// <summary>Apply live icon-size / spacing / magnification changes without rebuilding bitmaps.</summary>
    private void ApplyMetricsToIconViews()
    {
        int count = Math.Min(_iconViews.Count, _scaleSprings.Count);
        if (count == 0) return;
        for (int i = 0; i < count; ++i)
        {
            var view = _iconViews[i];
            view.Root.Width = IconBase;
            view.Root.Height = IconBase;
            if (view.Image != null)
            {
                view.Image.Width = IconBase;
                view.Image.Height = IconBase;
            }
            if (view.Fallback != null)
            {
                view.Fallback.FontSize = Math.Max(14, Math.Round(IconBase * 0.555));
            }
            Canvas.SetTop(view.Root, Baseline - IconBase);
        }
        ApplyHoverLayout();
        if (_pointerInside || _dragActive) EnsureSpringAnimation();
    }

    private RectI ComputeTargetRect(out MonitorInfo monitor)
    {
        monitor = _app.GetSelectedMonitor();
        int n = _app.State.Items.Count;
        // Place the visible resting capsule by the usual full-monitor percentage
        // rules, then extend the transparent HWND by an equal hover reserve on
        // both sides. The capsule keeps its exact rest position at any X%.
        var restRect = _app.Displays.ComputeRestingRect(monitor, _app.State.Settings,
            RestCapsuleWidthDip(n), WindowHeightDip);
        if (n == 0 || _hoverReserveDip <= 0) return restRect;
        int reservePx = (int)Math.Round(_hoverReserveDip * monitor.Scale);
        return new RectI(restRect.Left - reservePx, restRect.Top, restRect.Right + reservePx, restRect.Bottom);
    }

    private RectI GetCurrentRect()
    {
        if (NativeMethods.GetWindowRect(_hwnd, out var r)) return r.ToRectI();
        return ComputeTargetRect(out _);
    }

    private void ApplyLayoutAndGeometry()
    {
        if (_disposed) return;
        UpdateLayoutFit();
        ApplyLayoutDimensions(CalcWidthDip(_app.State.Items.Count));
        ApplyHoverLayout();
        if (_mode != DockMode.Bottom && _mode != DockMode.Foreground) return;
        var rect = ComputeTargetRect(out _);
        IntPtr z = _mode == DockMode.Bottom && !_contextMenuRaised
            ? NativeMethods.HWND_BOTTOM
            : NativeMethods.HWND_TOPMOST;
        uint flags = NativeMethods.SWP_NOACTIVATE | NativeMethods.SWP_NOOWNERZORDER;
        if (_mode == DockMode.Bottom) flags |= NativeMethods.SWP_SHOWWINDOW;
        _ = NativeMethods.SetWindowPos(_hwnd, z, rect.Left, rect.Top, rect.Width, rect.Height, flags);
        // The fixed-rate capture timer no longer polls geometry, so refresh the
        // screen-anchored canvas explicitly after any layout / monitor move.
        RefreshBackdropBlur();
    }

    public void ShowAtBottom()
    {
        if (_disposed) return;
        DismissContextMenuForModeChange();
        _app.Log("Dock ShowAtBottom");
        _mode = DockMode.AnimatingOut;
        _backdropForegroundLayer = false;
        StopForegroundWatch();
        CancelPendingSink();
        StopSlideAnimation();
        ++_animationToken;
        int token = _animationToken;
        ResetVisualState();
        BeginDesktopEntry(token);
    }

    /// <summary>
    /// Show the Dock on the desktop layer with the same pop-in used by Ctrl
    /// summon. This never activates the window or acquires foreground.
    /// </summary>
    private void BeginDesktopEntry(int token)
    {
        if (_disposed || token != _animationToken) return;
        _backdropForegroundLayer = false;
        StopForegroundWatch();
        ApplyExStyles(false);
        UpdateLayoutFit();
        ApplyLayoutDimensions(CalcWidthDip(_app.State.Items.Count));
        ApplyHoverLayout();
        var target = ComputeTargetRect(out var monitor);
        BeginSummonMotion(monitor, target, NativeMethods.HWND_BOTTOM, () =>
        {
            if (token != _animationToken || _disposed) return;
            CompleteSink();
        });
        NativeMethods.DisableWindowFrameShadow(_hwnd);
        _ = DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Low, () =>
        {
            if (!_disposed && _mode == DockMode.AnimatingOut)
                NativeMethods.DisableWindowFrameShadow(_hwnd);
        });
        _app.Log("Dock desktop-entry animation start target=" + target);
    }

    public void OnSettingsChanged()
    {
        _app.Log("Dock settings changed");
        UpdateLayoutFit();
        UpdateCornerRadius();
        ApplyAppearanceTheme();
        ApplyMetricsToIconViews();
        if (_mode == DockMode.Bottom || _mode == DockMode.Foreground)
        {
            ApplyLayoutAndGeometry();
        }
        else
        {
            ApplyLayoutDimensions(CalcWidthDip(_app.State.Items.Count));
            ApplyHoverLayout();
        }
    }

    public void OnDisplaysChanged()
    {
        if (_disposed) return;
        _app.Log("Dock displays changed, mode=" + _mode);
        UpdateLayoutFit();
        UpdateCornerRadius();
        ApplyMetricsToIconViews();
        if (_mode == DockMode.Bottom || _mode == DockMode.Foreground) ApplyLayoutAndGeometry();
    }

    /// <summary>Re-read everything after a config import or the clear-all reset.</summary>
    public void ReloadFromState()
    {
        if (_disposed) return;
        _pointerInside = false;
        _pressedIndex = -1;
        _dragEligible = false;
        _dragActive = false;
        _dragFromIndex = -1;
        _dragDownIndex = -1;
        _dragTargetIndex = -1;
        _dragOffsetX = 0;
        _externalDragOver = false;
        _clickEffects.Clear();
        UpdateLayoutFit();
        UpdateCornerRadius();
        ApplyAppearanceTheme();
        RebuildIcons(animate: false, oldCenters: null);
        ApplyLayoutAndGeometry();
        _app.Log("Dock reloaded from state items=" + _app.State.Items.Count);
    }

    // ---------------------------------------------------------------------
    // Shared dock enter / retract animations
    // ---------------------------------------------------------------------

    private static double EaseOutCubic(double t) => 1 - Math.Pow(1 - t, 3);
    private static double EaseInCubic(double t) => t * t * t;
    private static double EaseInOutCubic(double t) => t < 0.5
        ? 4 * t * t * t
        : 1 - Math.Pow(-2 * t + 2, 3) / 2.0;

    /// <summary>0 = resting, 1 = fully dipped. Dip quickly, hold briefly, then return softly.</summary>
    private static double ClickDipProgress(double t)
    {
        if (t <= 0) return 0;
        if (t < ClickDownFraction) return EaseOutCubic(t / ClickDownFraction);
        if (t < ClickHoldEndFraction) return 1;
        if (t < 1)
        {
            double u = (t - ClickHoldEndFraction) / (1 - ClickHoldEndFraction);
            return 1 - EaseInOutCubic(u);
        }
        return 0;
    }

    private static RectI LerpRect(RectI a, RectI b, double t)
    {
        int L(double x, double y) => (int)Math.Round(x + (y - x) * t);
        int left = L(a.Left, b.Left), top = L(a.Top, b.Top);
        return new RectI(left, top, left + L(a.Width, b.Width), top + L(a.Height, b.Height));
    }

    private void StartSlide(RectI from, RectI to, int durationMs, Func<double, double> ease, IntPtr z, Action done)
    {
        StopSlideAnimation();
        _slideFrom = from;
        _slideTo = to;
        _slideZ = z;
        _slideStartTick = Stopwatch.GetTimestamp();
        _slideDurationMs = Math.Max(1, durationMs);
        _slideEase = ease;
        _slideDone = done;
        _slideRunning = true;
        _ = NativeMethods.SetWindowPos(_hwnd, z, from.Left, from.Top, from.Width, from.Height,
            NativeMethods.SWP_NOACTIVATE | NativeMethods.SWP_NOOWNERZORDER);
    }

    private void AdvanceSlideFrame(long now)
    {
        if (!_slideRunning) return;
        double elapsedMs = (now - _slideStartTick) * 1000.0 / Stopwatch.Frequency;
        double t = elapsedMs / _slideDurationMs;
        if (t >= 1.0)
        {
            _slideRunning = false;
            var done = _slideDone;
            _slideDone = null;
            _ = NativeMethods.SetWindowPos(_hwnd, _slideZ, _slideTo.Left, _slideTo.Top, _slideTo.Width, _slideTo.Height,
                NativeMethods.SWP_NOACTIVATE | NativeMethods.SWP_NOOWNERZORDER);
            UpdateBackdropGeometry();
            done?.Invoke();
            return;
        }
        t = Math.Clamp(t, 0, 1);
        double eased = _slideEase(t);
        var r = LerpRect(_slideFrom, _slideTo, eased);
        _ = NativeMethods.SetWindowPos(_hwnd, _slideZ, r.Left, r.Top, r.Width, r.Height,
            NativeMethods.SWP_NOACTIVATE | NativeMethods.SWP_NOOWNERZORDER);
        UpdateBackdropGeometry();
    }

    private void StopSlideAnimation()
    {
        _slideRunning = false;
        _slideDone = null;
    }

    private void PlayPopInVisual()
    {
        _backdropVisualAnimation = BackdropVisualAnimation.PopIn;
        _backdropVisualStartTick = Stopwatch.GetTimestamp();
        UpdateBackdropGeometry();
        RefreshBackdropBlur();
        var visual = ElementCompositionPreview.GetElementVisual(AnimatedRoot);
        var compositor = visual.Compositor;
        visual.CenterPoint = new Vector3((float)(AnimatedRoot.Width * 0.5), (float)AnimatedRoot.Height, 0f);
        visual.StopAnimation("Scale");
        visual.StopAnimation("Opacity");
        visual.Scale = new Vector3(0.76f, 0.76f, 1f);
        visual.Opacity = 0f;

        var easeOut = compositor.CreateCubicBezierEasingFunction(new Vector2(0.16f, 0.84f), new Vector2(0.3f, 1f));
        var easeSettle = compositor.CreateCubicBezierEasingFunction(new Vector2(0.2f, 0.7f), new Vector2(0.25f, 1f));
        var scale = compositor.CreateVector3KeyFrameAnimation();
        scale.InsertKeyFrame(0f, new Vector3(0.76f, 0.76f, 1f));
        scale.InsertKeyFrame((float)SummonScaleOvershootFraction, new Vector3(1.035f, 1.035f, 1f), easeOut);
        scale.InsertKeyFrame(1f, Vector3.One, easeSettle);
        scale.Duration = TimeSpan.FromMilliseconds(SummonMotionDurationMs);
        visual.StartAnimation("Scale", scale);

        var opacity = compositor.CreateScalarKeyFrameAnimation();
        opacity.InsertKeyFrame(0f, 0f);
        opacity.InsertKeyFrame((float)SummonOpacityPeakFraction, 1f, easeOut);
        opacity.InsertKeyFrame(1f, 1f);
        opacity.Duration = TimeSpan.FromMilliseconds(SummonOpacityDurationMs);
        visual.StartAnimation("Opacity", opacity);
    }

    /// <summary>The original focus-loss retract: shrink, fade and drop away.</summary>
    private void PlaySinkVisual()
    {
        _backdropVisualAnimation = BackdropVisualAnimation.Sink;
        _backdropVisualStartTick = Stopwatch.GetTimestamp();
        UpdateBackdropGeometry();
        RefreshBackdropBlur();
        var visual = ElementCompositionPreview.GetElementVisual(AnimatedRoot);
        var compositor = visual.Compositor;
        visual.CenterPoint = new Vector3((float)(AnimatedRoot.Width * 0.5), (float)AnimatedRoot.Height, 0f);
        visual.StopAnimation("Scale");
        visual.StopAnimation("Opacity");
        visual.Scale = Vector3.One;
        visual.Opacity = 1f;

        var easeIn = compositor.CreateCubicBezierEasingFunction(new Vector2(0.55f, 0f), new Vector2(0.8f, 0.35f));
        var scale = compositor.CreateVector3KeyFrameAnimation();
        scale.InsertKeyFrame(0f, Vector3.One);
        scale.InsertKeyFrame(1f, new Vector3(0.87f, 0.87f, 1f), easeIn);
        scale.Duration = TimeSpan.FromMilliseconds(180);
        visual.StartAnimation("Scale", scale);

        var opacity = compositor.CreateScalarKeyFrameAnimation();
        opacity.InsertKeyFrame(0f, 1f);
        opacity.InsertKeyFrame(1f, 0f, easeIn);
        opacity.Duration = TimeSpan.FromMilliseconds(170);
        visual.StartAnimation("Opacity", opacity);
    }

    private void ResetVisualState()
    {
        _backdropVisualAnimation = BackdropVisualAnimation.None;
        _backdropVisualScale = 1.0;
        _backdropVisualOpacity = 1.0;
        var visual = ElementCompositionPreview.GetElementVisual(AnimatedRoot);
        visual.StopAnimation("Scale");
        visual.StopAnimation("Opacity");
        visual.Scale = Vector3.One;
        visual.Opacity = 1f;
    }

    /// <summary>
    /// The single entry animation used by Ctrl summon and startup at the
    /// desktop layer. Only the z-order and the callback after the 440ms
    /// pop-in differ; position, easing, scale and opacity keyframes are shared.
    /// </summary>
    private void BeginSummonMotion(MonitorInfo monitor, RectI target, IntPtr z, Action done)
    {
        var start = _app.Displays.GetSlideStartRect(monitor, target, WindowHeightDip);
        _ = NativeMethods.SetWindowPos(_hwnd, z, start.Left, start.Top, start.Width, start.Height,
            NativeMethods.SWP_NOACTIVATE | NativeMethods.SWP_NOOWNERZORDER | NativeMethods.SWP_SHOWWINDOW);
        PlayPopInVisual();
        StartSlide(start, target, SummonMotionDurationMs, EaseOutCubic, z, done);
    }

    private void BeginFocusLossRetract(MonitorInfo monitor, RectI from, IntPtr z, Action done)
    {
        // Restore the original focus-loss retract exactly, then let the caller
        // start the desktop-layer summon pop-in after this retract completes.
        var end = _app.Displays.GetSinkEndRect(monitor, from, WindowHeightDip);
        PlaySinkVisual();
        StartSlide(from, end, 190, EaseInCubic, z, done);
    }

    private void EnsureForegroundWatch()
    {
        if (_foregroundWatchTimer == null)
        {
            _foregroundWatchTimer = DispatcherQueue.CreateTimer();
            _foregroundWatchTimer.Interval = TimeSpan.FromMilliseconds(80);
            _foregroundWatchTimer.IsRepeating = true;
            _foregroundWatchTimer.Tick += ForegroundWatchTimer_Tick;
        }
        if (!_foregroundWatchTimer.IsRunning)
        {
            _foregroundLostSince = 0;
            _foregroundWatchTimer.Start();
        }
    }

    private void StopForegroundWatch()
    {
        _foregroundWatchTimer?.Stop();
        _foregroundLostSince = 0;
    }

    private void ForceForegroundWindow()
    {
        IntPtr before = NativeMethods.GetForegroundWindow();
        try { Activate(); } catch { }
        IntPtr afterActivate = NativeMethods.GetForegroundWindow();
        _ = NativeMethods.SetForegroundWindow(_hwnd);
        _ = NativeMethods.BringWindowToTop(_hwnd);
        IntPtr afterSet = NativeMethods.GetForegroundWindow();
        bool attached = false;
        uint foregroundThread = 0;
        if (NativeMethods.GetForegroundWindow() != _hwnd)
        {
            // Windows' foreground lock can refuse a plain SetForegroundWindow.
            // Attach to the current foreground thread briefly and retry.
            IntPtr foreground = NativeMethods.GetForegroundWindow();
            foregroundThread = NativeMethods.GetWindowThreadProcessId(foreground, out _);
            uint currentThread = NativeMethods.GetCurrentThreadId();
            if (foregroundThread != 0 && foregroundThread != currentThread)
            {
                attached = NativeMethods.AttachThreadInput(currentThread, foregroundThread, true);
                try
                {
                    _ = NativeMethods.ShowWindow(_hwnd, NativeMethods.SW_SHOW);
                    _ = NativeMethods.BringWindowToTop(_hwnd);
                    _ = NativeMethods.SetForegroundWindow(_hwnd);
                }
                finally
                {
                    if (attached) _ = NativeMethods.AttachThreadInput(currentThread, foregroundThread, false);
                }
            }
            _ = NativeMethods.SetForegroundWindow(_hwnd);
        }
        IntPtr afterAttach = NativeMethods.GetForegroundWindow();
        if (afterAttach != _hwnd)
        {
            // Task-switcher style activation fallback.
            NativeMethods.SwitchToThisWindow(_hwnd, true);
            _ = NativeMethods.SetForegroundWindow(_hwnd);
            afterAttach = NativeMethods.GetForegroundWindow();
        }
        NativeMethods.DisableWindowFrameShadow(_hwnd);
        _foregroundLostSince = 0;
        _app.Log($"ForceForeground before=0x{before.ToInt64():X} afterActivate=0x{afterActivate.ToInt64():X} afterSet=0x{afterSet.ToInt64():X} fgThread=0x{foregroundThread:X} attached={attached} afterAttach=0x{afterAttach.ToInt64():X} target=0x{_hwnd.ToInt64():X}");
    }

    private void ForegroundWatchTimer_Tick(DispatcherQueueTimer sender, object args)
    {
        if (_disposed)
        {
            sender.Stop();
            return;
        }
        bool contextMenuRaised = _contextMenuRaised && _mode == DockMode.Bottom;
        if (_mode != DockMode.Foreground && _mode != DockMode.AnimatingIn && !contextMenuRaised)
        {
            sender.Stop();
            return;
        }

        // DWM can restore its frame whenever the window becomes foreground for
        // real (for example a mouse click activating a summon that did not get
        // focus). Re-applying the policy here also catches that case.
        NativeMethods.DisableWindowFrameShadow(_hwnd);
        if (_iconMenuOpen) UpdateMenuPopupCaptureExclusion(true);

        if (contextMenuRaised)
        {
            // Desktop-layer menus borrow foreground activation for their owner.
            // WinUI does not reliably raise Activated for every focus transfer,
            // so close the native flyout explicitly once another window wins.
            // Keep a short grace period: expanding a submenu can bounce window
            // activation without the user actually leaving the menu.
            if (_activeContextMenu == null)
            {
                sender.Stop();
                return;
            }
            if (NativeMethods.GetForegroundWindow() == _hwnd)
            {
                _foregroundLostSince = 0;
                return;
            }
            long lostNow = Environment.TickCount64;
            if (_foregroundLostSince == 0)
            {
                _foregroundLostSince = lostNow;
                return;
            }
            if (lostNow - _foregroundLostSince < 120) return;
            _foregroundLostSince = 0;
            _app.Log("Dock context menu lost foreground -> dismiss");
            _activeContextMenu.Hide();
            return;
        }

        if (NativeMethods.GetForegroundWindow() == _hwnd)
        {
            _foregroundLostSince = 0;
            return;
        }

        // Dragging a file from Explorer, a settings slider, or an open context
        // menu can legitimately hold the mouse / another foreground window.
        if (_iconMenuOpen || _externalDragOver || _dragActive)
        {
            _foregroundLostSince = 0;
            return;
        }
        if ((NativeMethods.GetAsyncKeyState(NativeMethods.VK_LBUTTON) & 0x8000) != 0)
        {
            _foregroundLostSince = 0;
            return;
        }
        if (_mode == DockMode.AnimatingIn)
        {
            // Wait for the summon animation and Activate()/SetForegroundWindow.
            _foregroundLostSince = 0;
            return;
        }

        long now = Environment.TickCount64;
        if (_foregroundLostSince == 0)
        {
            _foregroundLostSince = now;
            return;
        }
        if (now - _foregroundLostSince < 180) return;
        _foregroundLostSince = 0;
        _app.Log("Foreground watchdog: real foreground is not Dock -> sink");
        SendToBottom(animate: true);
    }

    public void CancelPendingSink()
    {
        _pendingSink = false;
        _pendingSinkTimer?.Stop();
    }

    private void SchedulePendingSink()
    {
        _pendingSink = true;
        if (_pendingSinkTimer == null)
        {
            _pendingSinkTimer = DispatcherQueue.CreateTimer();
            _pendingSinkTimer.Interval = TimeSpan.FromMilliseconds(50);
            _pendingSinkTimer.IsRepeating = true;
            _pendingSinkTimer.Tick += PendingSinkTimer_Tick;
        }
        _pendingSinkTimer.Start();
    }

    private void PendingSinkTimer_Tick(DispatcherQueueTimer sender, object args)
    {
        if (!_pendingSink)
        {
            sender.Stop();
            return;
        }
        // If the user is holding the left mouse button in another window, this may
        // be the beginning of a file drag. Keep the topmost Dock visible until the
        // button is released; DragEnter also cancels this pending sink explicitly.
        short state = NativeMethods.GetAsyncKeyState(NativeMethods.VK_LBUTTON);
        if ((state & 0x8000) != 0) return;
        _pendingSink = false;
        sender.Stop();
        if (_mode == DockMode.Foreground || _mode == DockMode.AnimatingIn)
        {
            _app.Log("Dock deactivated and mouse released -> sink");
            SendToBottom(animate: true);
        }
    }

    public void SummonDock() => SummonDockCore(fromStartup: false);

    /// <summary>
    /// Startup must paint its first frame before the foreground screen-capture
    /// exclusion is touched. The launch animation therefore uses the safe
    /// desktop-layer source, then upgrades to foreground capture only if the
    /// window really became foreground once it is visible.
    /// </summary>
    public void SummonFromStartup() => SummonDockCore(fromStartup: true);

    private void SummonDockCore(bool fromStartup)
    {
        if (_disposed) return;
        DismissContextMenuForModeChange();
        EnsureForegroundWatch();
        _foregroundLostSince = 0;
        if (_mode == DockMode.Foreground)
        {
            ForceForegroundWindow();
            if (!_backdropForegroundLayer && NativeMethods.GetForegroundWindow() == _hwnd)
            {
                _backdropForegroundLayer = true;
                RefreshBackdropBlur();
            }
            return;
        }
        CancelPendingSink();
        StopSlideAnimation();
        ++_animationToken;
        int token = _animationToken;

        UpdateLayoutFit();
        ApplyLayoutDimensions(CalcWidthDip(_app.State.Items.Count));
        ApplyHoverLayout();
        var target = ComputeTargetRect(out var monitor);

        _mode = DockMode.AnimatingIn;
        // Start from the always-safe desktop source. Once the window is visible
        // and actually owns the foreground queue (not merely topmost), switch
        // the backdrop source to the composited foreground screen.
        _backdropForegroundLayer = false;
        ApplyExStyles(true);
        BeginSummonMotion(monitor, target, NativeMethods.HWND_TOPMOST, () =>
        {
            if (token != _animationToken) return;
            _mode = DockMode.Foreground;
            bool active = NativeMethods.GetForegroundWindow() == _hwnd;
            if (active != _backdropForegroundLayer)
            {
                _backdropForegroundLayer = active;
                RefreshBackdropBlur();
            }
            _app.Log("Dock summoned rect=" + target);
        });
        ForceForegroundWindow();
        if (!fromStartup && NativeMethods.GetForegroundWindow() == _hwnd &&
            !_backdropForegroundLayer)
        {
            _backdropForegroundLayer = true;
            RefreshBackdropBlur();
        }
        _ = DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Low, () =>
        {
            if (!_disposed && (_mode == DockMode.Foreground || _mode == DockMode.AnimatingIn))
                NativeMethods.DisableWindowFrameShadow(_hwnd);
        });
        _app.Log("Summon animation start target=" + target);
    }

    public void SendToBottom(bool animate = true)
    {
        if (_disposed) return;
        // A menu raised from the desktop layer has no separate window state;
        // closing it lets the normal sink path continue.
        if (_contextMenuRaised) _activeContextMenu?.Hide();
        CancelPendingSink();
        if (_mode == DockMode.Bottom || _mode == DockMode.AnimatingOut) return;
        _pointerInside = false;
        _pressedIndex = -1;
        _dragEligible = false;
        _dragActive = false;
        _dragOffsetX = 0;
        UpdateSlotIndicator();
        EnsureSpringAnimation();
        ++_animationToken;
        int token = _animationToken;
        StopSlideAnimation();
        if (!animate)
        {
            CompleteSink();
            return;
        }
        _mode = DockMode.AnimatingOut;
        var from = GetCurrentRect();
        var monitor = _app.GetSelectedMonitor();
        BeginFocusLossRetract(monitor, from, NativeMethods.HWND_TOPMOST, () =>
        {
            if (token != _animationToken || _disposed) return;
            // The retract is finished. Now (and only now) put the window on
            // the desktop layer and replay the upward summon motion there.
            _mode = DockMode.AnimatingOut;
            BeginDesktopEntry(token);
        });
        _app.Log("Dock sink animation start");
    }

    private void CompleteSink()
    {
        _backdropForegroundLayer = false;
        StopSlideAnimation();
        ResetVisualState();
        _mode = DockMode.Bottom;
        StopForegroundWatch();
        ApplyExStyles(false);
        ApplyLayoutDimensions(CalcWidthDip(_app.State.Items.Count));
        var rect = ComputeTargetRect(out _);
        _ = NativeMethods.SetWindowPos(_hwnd, NativeMethods.HWND_BOTTOM, rect.Left, rect.Top, rect.Width, rect.Height,
            NativeMethods.SWP_NOACTIVATE | NativeMethods.SWP_NOOWNERZORDER | NativeMethods.SWP_SHOWWINDOW);
        ApplyHoverLayout();
        UpdateBackdropGeometry();
        RefreshBackdropBlur();
        NativeMethods.DisableWindowFrameShadow(_hwnd);
        _app.Log("Dock sunk rect=" + rect);
    }

    private void DockWindow_Activated(object sender, WindowActivatedEventArgs args)
    {
        _app.Log("Dock Activated state=" + args.WindowActivationState + " mode=" + _mode);
        // WinUI can restore the rounded DWM frame while activating; re-apply the
        // borderless policy. A watchdog also re-checks real foreground status.
        NativeMethods.DisableWindowFrameShadow(_hwnd);
        if (args.WindowActivationState == WindowActivationState.Deactivated)
        {
            if (_mode == DockMode.Foreground || _mode == DockMode.AnimatingIn) SchedulePendingSink();
        }
        else
        {
            CancelPendingSink();
            _foregroundLostSince = 0;
            EnsureForegroundWatch();
        }
    }

    private void DockWindow_Closed(object sender, WindowEventArgs args)
    {
        if (_disposed) return;
        _disposed = true;
        StopTimers();
        _ = NativeMethods.RemoveWindowSubclass(_hwnd, _subclassProc, SubclassId);
        _app.OnDockClosed();
    }

    private void StopTimers()
    {
        UiFrameClock.Tick -= OnUiFrameTick;
        CancelPendingSink();
        StopSlideAnimation();
        _springAnimating = false;
        StopForegroundWatch();
        SetCaptureExclusion(false);
        StopWallpaperBlur();
        Volatile.Write(ref _backdropBlurRequest, null);
        var blurCts = _backdropBlurCts;
        _backdropBlurCts = null;
        var blurWorker = _backdropBlurWorker;
        _backdropBlurWorker = null;
        blurCts?.Cancel();
        if (blurWorker != null)
        {
            try { _ = blurWorker.Wait(600); } catch { }
        }
        DiscardPendingBlurFrame();
    }

    // ---------------------------------------------------------------------
    // Native subclass: no-activate while bottom, DPI/display refresh, test hooks
    // ---------------------------------------------------------------------

    private IntPtr DockSubclassProc(IntPtr hwnd, uint msg, IntPtr wParam, IntPtr lParam, nuint id, nuint data)
    {
        try
        {
            if (App.TestCommandMessage != 0 && msg == App.TestCommandMessage)
            {
                _app.HandleTestCommand(unchecked((int)wParam.ToInt64()), lParam.ToInt64());
                return IntPtr.Zero;
            }
            if (msg == NativeMethods.WM_DROPFILES)
            {
                HandleClassicDrop(wParam);
                return IntPtr.Zero;
            }
            if (msg == 0x0021) // WM_MOUSEACTIVATE
            {
                if (_mode == DockMode.Bottom) return new IntPtr(3); // MA_NOACTIVATE
            }
            else if (msg == (uint)NativeMethods.WM_ACTIVATE || msg == (uint)NativeMethods.WM_NCACTIVATE)
            {
                // A real mouse activation can restore the DWM frame even when
                // WinUI's Activated event does not fire. Re-apply immediately and
                // once more after this message has been processed.
                if (_mode != DockMode.Bottom)
                {
                    NativeMethods.DisableWindowFrameShadow(hwnd);
                    _ = DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Low, () =>
                    {
                        if (!_disposed && _mode != DockMode.Bottom) NativeMethods.DisableWindowFrameShadow(_hwnd);
                    });
                }
            }
            else if (msg == 0x02E0) // WM_DPICHANGED
            {
                _ = DispatcherQueue.TryEnqueue(() =>
                {
                    if (_mode == DockMode.Bottom || _mode == DockMode.Foreground) ApplyLayoutAndGeometry();
                });
            }
        }
        catch (Exception ex)
        {
            try { _app.Log("Dock subclass error: " + ex); } catch { }
        }
        return NativeMethods.DefSubclassProc(hwnd, msg, wParam, lParam);
    }

    // ---------------------------------------------------------------------
    // Icon views, spring physics, reorder/add/remove transitions
    // ---------------------------------------------------------------------

    private Dictionary<string, double> CaptureCenters()
    {
        var centers = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
        for (int i = 0; i < _iconViews.Count; ++i)
        {
            double center = i < _currentCentersWindowLocal.Count
                ? _currentCentersWindowLocal[i]
                : _hoverReserveDip + Pad + (i + 0.5) * Slot;
            if (_dragActive && i == _dragFromIndex) center += _dragOffsetX;
            centers[_iconViews[i].Path] = center;
        }
        return centers;
    }

    private void RebuildIcons(bool animate, Dictionary<string, double>? oldCenters)
    {
        _contextMenuIconIndex = -1;
        foreach (var view in _iconViews) IconsCanvas.Children.Remove(view.Root);
        _iconViews.Clear();
        _scaleSprings.Clear();
        _shiftSprings.Clear();

        int n = _app.State.Items.Count;
        UpdateLayoutFit();
        ApplyLayoutDimensions(CalcWidthDip(n));
        EmptyHint.Visibility = n == 0 ? Visibility.Visible : Visibility.Collapsed;

        for (int i = 0; i < n; ++i)
        {
            string path = _app.State.Items[i];
            string? png = _app.IconService.GetIconPngPath(path);
            var root = new Grid { Width = IconBase, Height = IconBase };
            Image? image = null;
            TextBlock? fallback = null;
            if (png != null)
            {
                image = new Image
                {
                    Width = IconBase,
                    Height = IconBase,
                    Stretch = Stretch.Uniform,
                    Source = new BitmapImage(new Uri(Path.GetFullPath(png))),
                };
                root.Children.Add(image);
            }
            else
            {
                fallback = new TextBlock
                {
                    Text = "?",
                    FontSize = Math.Max(14, Math.Round(IconBase * 0.555)),
                    FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
                    Foreground = _iconFallbackBrush,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center,
                };
                root.Children.Add(fallback);
            }

            var transform = new CompositeTransform();
            root.RenderTransform = transform;
            root.RenderTransformOrigin = new Point(0.5, 1.0);
            double center = _hoverReserveDip + Pad + (i + 0.5) * Slot;
            Canvas.SetLeft(root, center - IconBase / 2.0);
            Canvas.SetTop(root, Baseline - IconBase);
            Canvas.SetZIndex(root, i + 1);

            double initialScale = 1.0;
            double initialShift = 0.0;
            if (animate)
            {
                if (oldCenters != null && oldCenters.TryGetValue(path, out double oldCenter))
                {
                    initialShift = oldCenter - center;
                }
                else
                {
                    initialScale = 0.55; // pop-in for newly dropped items
                    initialShift = 0.0;
                }
            }

            var view = new IconView { Path = path, Root = root, Transform = transform, Image = image, Fallback = fallback };
            _iconViews.Add(view);
            _scaleSprings.Add(new SpringState { Value = initialScale, Velocity = 0 });
            _shiftSprings.Add(new SpringState { Value = initialShift, Velocity = 0 });
            IconsCanvas.Children.Add(root);
        }
        ApplyAllIconTransforms();
        ApplyHoverLayout();
        if (animate) EnsureSpringAnimation();
    }

    private void EnsureSpringAnimation()
    {
        if (_springAnimating) return;
        _springAnimating = true;
        _lastSpringTicks = Stopwatch.GetTimestamp();
    }

    /// <summary>One composition-clock step: advance every live UI animation without a fixed timer cap.</summary>
    private void OnUiFrameTick(long now)
    {
        if (_disposed) return;
        if (_slideRunning) AdvanceSlideFrame(now);
        if (_springAnimating) StepSpringFrame(now);
    }

    private static bool StepSpring(SpringState spring, double target, double dt, double stiffness, double damping)
    {
        if (Math.Abs(spring.Value - target) < 0.0006 && Math.Abs(spring.Velocity) < 0.002)
        {
            spring.Value = target;
            spring.Velocity = 0;
            return false;
        }
        double remaining = Math.Clamp(dt, 0, 0.05);
        const double fixedStep = 1.0 / 240.0;
        while (remaining > 0.000001)
        {
            double h = Math.Min(fixedStep, remaining);
            double accel = stiffness * (target - spring.Value) - damping * spring.Velocity;
            spring.Velocity += accel * h;
            spring.Value += spring.Velocity * h;
            remaining -= h;
        }
        if (Math.Abs(spring.Value - target) < 0.0006 && Math.Abs(spring.Velocity) < 0.002)
        {
            spring.Value = target;
            spring.Velocity = 0;
            return false;
        }
        return true;
    }

    private double HoverTarget(int index)
    {
        if (index < 0 || index >= _iconViews.Count) return 1.0;
        if (_dragActive) return index == _dragFromIndex ? 1.12 : 1.0;
        double target = 1.0;
        if (_pointerInside)
        {
            double center = _hoverReserveDip + Pad + (index + 0.5) * Slot;
            double sigma = Slot * 0.93;
            double dx = (_pointerX - center) / sigma;
            double weight = Math.Exp(-0.5 * dx * dx);
            target += (MaxIconScale - 1.0) * weight;
        }
        if (index == _pressedIndex) target *= 0.92;
        if (index == _contextMenuIconIndex) target *= ContextMenuIconScale;
        return target;
    }

    private ClickEffect? FindClickEffect(string path)
    {
        for (int i = 0; i < _clickEffects.Count; ++i)
        {
            if (string.Equals(_clickEffects[i].Path, path, StringComparison.OrdinalIgnoreCase)) return _clickEffects[i];
        }
        return null;
    }

    private void CancelClickEffect(string path)
    {
        for (int i = _clickEffects.Count - 1; i >= 0; --i)
        {
            if (string.Equals(_clickEffects[i].Path, path, StringComparison.OrdinalIgnoreCase)) _clickEffects.RemoveAt(i);
        }
    }

    private void StartClickEffect(int index)
    {
        if (index < 0 || index >= _iconViews.Count) return;
        string path = _iconViews[index].Path;
        double amplitude = _app.State.Settings.ClickAmplitude;
        double duration = _app.State.Settings.ClickDurationMs;
        CancelClickEffect(path);
        if (amplitude <= 0.01 || duration <= 1) return; // zero amplitude = immediate launch
        _clickEffects.Add(new ClickEffect
        {
            Path = path,
            StartTimestamp = Stopwatch.GetTimestamp(),
            DurationMs = duration,
            Amplitude = amplitude,
        });
        EnsureSpringAnimation();
    }

    private void StepSpringFrame(long now)
    {
        if (!_springAnimating) return;
        double dt = (now - _lastSpringTicks) / (double)Stopwatch.Frequency;
        _lastSpringTicks = now;
        dt = Math.Clamp(dt, 0.001, 0.05);

        // Complete click feedback timelines. If the pointer was released before
        // the dip-and-return finished, launch the app only now so the user sees
        // the whole animation instead of it being cut off by the window losing focus.
        for (int k = _clickEffects.Count - 1; k >= 0; --k)
        {
            var effect = _clickEffects[k];
            double elapsedMs = (now - effect.StartTimestamp) * 1000.0 / Stopwatch.Frequency;
            if (elapsedMs < effect.DurationMs) continue;
            bool launch = effect.LaunchPending;
            string path = effect.Path;
            _clickEffects.RemoveAt(k);
            if (launch) _app.LaunchPath(path);
        }

        bool moving = false;
        int count = Math.Min(_scaleSprings.Count, _iconViews.Count);
        for (int i = 0; i < count; ++i)
        {
            bool a = StepSpring(_scaleSprings[i], HoverTarget(i), dt, 360.0, 24.0);
            bool b = StepSpring(_shiftSprings[i], 0.0, dt, 420.0, 28.0);
            moving |= a || b;
        }
        ApplyAllIconTransforms();
        ApplyHoverLayout();
        if (!moving && _clickEffects.Count == 0) _springAnimating = false;
    }

    private void ApplyAllIconTransforms()
    {
        long now = Stopwatch.GetTimestamp();
        for (int i = 0; i < _iconViews.Count; ++i)
        {
            // Cap at the configured magnification so spring overshoot does not
            // grow past the headroom calculated for that factor. Dragging still
            // gets its own 1.12x lift even when the user sets magnification < 1.12.
            double scale = Math.Clamp(_scaleSprings[i].Value, 0.35, Math.Max(MaxIconScale, 1.12));
            double shift = _shiftSprings[i].Value;
            if (_dragActive && i == _dragFromIndex) shift += _dragOffsetX;
            _iconViews[i].Transform.ScaleX = scale;
            _iconViews[i].Transform.ScaleY = scale;
            _iconViews[i].Transform.TranslateX = shift;

            // Click feedback: sink a little, darken a little, hold, then return.
            double dip = 0;
            double opacity = 1.0;
            var effect = FindClickEffect(_iconViews[i].Path);
            if (effect != null)
            {
                double elapsedMs = (now - effect.StartTimestamp) * 1000.0 / Stopwatch.Frequency;
                double progress = ClickDipProgress(Math.Clamp(elapsedMs / effect.DurationMs, 0, 1));
                dip = effect.Amplitude * progress;
                double dim = Math.Clamp(effect.Amplitude * ClickDimPerDip, 0, 0.48) * progress;
                opacity = 1.0 - dim;
            }
            if (i == _contextMenuIconIndex) opacity *= ContextMenuIconOpacity;
            _iconViews[i].Transform.TranslateY = dip;
            _iconViews[i].Root.Opacity = opacity;
        }
    }

    private int HitIndex(Point p)
    {
        int n = _iconViews.Count;
        if (n == 0) return -1;
        if (p.Y < 0 || p.Y > WindowHeightDip) return -1;
        // Hover weights use the resting window-local slot coordinates. Subtract
        // the transparent expansion reserve to get back to that rest frame.
        double restX = p.X - _hoverReserveDip;
        bool insideRestSlots = restX >= Pad && restX < Pad + n * Slot;
        if (!insideRestSlots)
        {
            // While already hovering, enlarged edge icons may extend beyond the
            // resting slots into the side reserve; keep recognising them.
            bool insideExpandedCapsule = _pointerInside &&
                p.X >= _currentCapsuleLeftDip - 1 && p.X <= _currentCapsuleLeftDip + _currentCapsuleWidthDip + 1;
            if (!insideExpandedCapsule) return -1;
        }
        int index = (int)Math.Floor((restX - Pad) / Slot);
        return Math.Clamp(index, 0, n - 1);
    }

    public void ReorderItems(int from, int to)
    {
        if (from < 0 || to < 0 || from >= _app.State.Items.Count || to >= _app.State.Items.Count || from == to) return;
        var oldCenters = CaptureCenters();
        string path = _app.State.Items[from];
        _app.State.Items.RemoveAt(from);
        _app.State.Items.Insert(to, path);
        _app.SaveStateNow();
        _pointerInside = false;
        _pressedIndex = -1;
        RebuildIcons(animate: true, oldCenters);
        ApplyLayoutAndGeometry();
        _app.Log($"Dock reordered {from}->{to}");
    }

    public int AddDroppedPaths(IReadOnlyList<string> paths)
    {
        var oldCenters = CaptureCenters();
        int added = 0;
        foreach (string raw in paths)
        {
            if (string.IsNullOrWhiteSpace(raw)) continue;
            string path;
            try { path = Path.GetFullPath(raw); } catch { continue; }
            bool isDir = Directory.Exists(path);
            bool isFile = File.Exists(path);
            if (!isDir && !isFile) continue;
            if (!isDir)
            {
                string ext = Path.GetExtension(path);
                if (!ext.Equals(".exe", StringComparison.OrdinalIgnoreCase) &&
                    !ext.Equals(".lnk", StringComparison.OrdinalIgnoreCase)) continue;
            }
            if (_app.State.Items.Count >= 32) break;
            if (!isDir && ShortcutStore.IsShortcutPath(path))
            {
                string? managed = _app.Shortcuts.GetOrCopy(path);
                if (managed == null)
                {
                    _app.Log("Dock shortcut copy failed: " + path);
                    continue;
                }
                path = managed;
            }
            if (_app.State.Items.Any(p => string.Equals(p, path, StringComparison.OrdinalIgnoreCase))) continue;
            _app.State.Items.Add(path);
            ++added;
        }
        if (added == 0)
        {
            _app.Log($"Dock dropped/add paths=0 requested={paths.Count} total={_app.State.Items.Count}");
            return 0;
        }
        _app.SaveStateNow();
        _pointerInside = false;
        _pressedIndex = -1;
        _externalDragOver = false;
        RebuildIcons(animate: true, oldCenters);
        ApplyLayoutAndGeometry();
        _app.Log($"Dock dropped/add paths={added} total={_app.State.Items.Count}");
        return added;
    }

    private void RemoveItemAt(int index)
    {
        if (index < 0 || index >= _app.State.Items.Count) return;
        var oldCenters = CaptureCenters();
        _app.State.Items.RemoveAt(index);
        _app.SaveStateNow();
        _app.PruneShortcuts();
        _pointerInside = false;
        _pressedIndex = -1;
        RebuildIcons(animate: true, oldCenters);
        ApplyLayoutAndGeometry();
        _app.Log("Dock removed item at " + index);
    }

    private void LaunchItem(int index)
    {
        if (index < 0 || index >= _app.State.Items.Count) return;
        _app.LaunchPath(_app.State.Items[index]);
    }

    /// <summary>Developer/test hook: drive the real hover spring state without OS pointer input.</summary>
    public void TestSetHover(int index)
    {
        if (index >= 0 && index < _iconViews.Count)
        {
            _pointerInside = true;
            _pointerX = _hoverReserveDip + Pad + (index + 0.5) * Slot;
            _pressedIndex = -1;
        }
        else
        {
            _pointerInside = false;
            _pressedIndex = -1;
        }
        EnsureSpringAnimation();
    }

    public void TestLaunch(int index) => LaunchItem(index);

    public void TestStartClick(int index) => StartClickEffect(index);

    /// <summary>Developer/test hook: exercise the real click-to-launch path inside the composition callback.</summary>
    public void TestStartClickLaunch(int index)
    {
        StartClickEffect(index);
        if (index < 0 || index >= _iconViews.Count) return;
        FindClickEffect(_iconViews[index].Path)?.LaunchPending = true;
    }

    public string GetClickDebug()
    {
        string effects = string.Join("; ", _clickEffects.Select(e =>
        {
            double ms = (Stopwatch.GetTimestamp() - e.StartTimestamp) * 1000.0 / Stopwatch.Frequency;
            return $"{Path.GetFileName(e.Path)} elapsed={ms:0}ms pendingLaunch={e.LaunchPending}";
        }));
        string icons = string.Join(" | ", _iconViews.Select((v, i) =>
            $"{i}:translateY={v.Transform.TranslateY:0.00} opacity={v.Root.Opacity:0.000}"));
        return $"effects=[{effects}] icons=[{icons}] mode={_mode}";
    }

    public string GetSpringDebug()
    {
        string scales = string.Join(",", _scaleSprings.Select(s => s.Value.ToString("0.000")));
        string shifts = string.Join(",", _shiftSprings.Select(s => s.Value.ToString("0.0")));
        return $"pointerInside={_pointerInside} pointerX={_pointerX:0.0} scales=[{scales}] shifts=[{shifts}] mode={_mode}";
    }

    public string GetLayoutDebug()
    {
        string centers = string.Join(",", _currentCentersWindowLocal.Select(c => c.ToString("0.0")));
        return $"windowWidthDip={CalcWidthDip(_iconViews.Count):0.00} restWidthDip={RestCapsuleWidthDip(_iconViews.Count):0.00} " +
               $"reserve={_hoverReserveDip:0.00} fit={_layoutFit:0.000} capsuleLeft={_currentCapsuleLeftDip:0.00} " +
               $"capsuleWidth={_currentCapsuleWidthDip:0.00} centers=[{centers}] expandOnHover={ExpandOnHover}";
    }

    public string GetBackdropBlurDebug()
    {
        BackdropBlurRequest? request = Volatile.Read(ref _backdropBlurRequest);
        long tick = Volatile.Read(ref _blurLastRenderedTick);
        double ageMs = tick == 0
            ? -1
            : (Stopwatch.GetTimestamp() - tick) * 1000.0 / Stopwatch.Frequency;
        return $"mode={_mode} blurMode={BlurModes.Normalize(_app.State.Settings.BlurMode)} " +
               $"request={(request == null ? "none" : request.ScreenCapture ? "screen" : "shell")} " +
               $"exclusion={_captureExclusionActive} lastSource={(_blurLastScreenCapture ? "screen" : "shell")} " +
               $"framesRendered={Volatile.Read(ref _blurFramesRendered)} " +
               $"framesApplied={Volatile.Read(ref _blurFramesApplied)} lastFrameAgeMs={ageMs:0}";
    }

    /// <summary>Test only: stop sampling and let other capture tools see the last rendered Dock.</summary>
    public void TestRevealBackdropForCapture()
    {
        PauseBackdropBlurCapture();
        SetCaptureExclusion(false);
    }

    public void TestResumeBackdropBlur() => RefreshBackdropBlur();

    public void TestSimulateDeactivation()
    {
        if (_mode == DockMode.Foreground || _mode == DockMode.AnimatingIn) SchedulePendingSink();
    }

    // ---------------------------------------------------------------------
    // Pointer hover/press/internal reorder
    // ---------------------------------------------------------------------

    private void RootGrid_PointerMoved(object sender, PointerRoutedEventArgs e)
    {
        var point = e.GetCurrentPoint(RootGrid);
        var pos = point.Position;
        if (_dragEligible && point.Properties.IsLeftButtonPressed && _dragDownIndex >= 0)
        {
            if (!_dragActive)
            {
                double dx = pos.X - _pointerDownPoint.X;
                double dy = pos.Y - _pointerDownPoint.Y;
                if (dx * dx + dy * dy > 7 * 7 && _iconViews.Count > 1)
                {
                    _dragActive = true;
                    _dragFromIndex = _dragDownIndex;
                    _dragTargetIndex = _dragDownIndex;
                    _pressedIndex = _dragDownIndex;
                    _pointerInside = true;
                    _pointerX = pos.X;
                    if (_dragDownIndex >= 0 && _dragDownIndex < _iconViews.Count)
                    {
                        CancelClickEffect(_iconViews[_dragDownIndex].Path); // dragging cancels click feedback
                    }
                    UpdateSlotIndicator();
                    EnsureSpringAnimation();
                }
            }
            if (_dragActive)
            {
                _pointerInside = true;
                _pointerX = pos.X;
                double originalCenter = _dragFromIndex < _currentCentersWindowLocal.Count
                    ? _currentCentersWindowLocal[_dragFromIndex]
                    : _hoverReserveDip + Pad + (_dragFromIndex + 0.5) * Slot;
                _dragOffsetX = pos.X - originalCenter;
                double clampedX = Math.Clamp(pos.X - _hoverReserveDip, Pad,
                    Pad + _iconViews.Count * Slot - 0.01);
                _dragTargetIndex = Math.Clamp((int)Math.Round((clampedX - Pad) / Slot - 0.5), 0, _iconViews.Count - 1);
                UpdateSlotIndicator();
                ApplyAllIconTransforms();
                return;
            }
        }

        bool inside = HitIndex(pos) >= 0;
        bool changed = inside != _pointerInside || Math.Abs(pos.X - _pointerX) > 0.05;
        _pointerInside = inside;
        _pointerX = pos.X;
        if (changed) EnsureSpringAnimation();
    }

    private void RootGrid_PointerExited(object sender, PointerRoutedEventArgs e)
    {
        if (_dragEligible || _dragActive) return;
        if (!_pointerInside) return;
        _pointerInside = false;
        EnsureSpringAnimation();
    }

    private void RootGrid_PointerPressed(object sender, PointerRoutedEventArgs e)
    {
        var point = e.GetCurrentPoint(RootGrid);
        var pos = point.Position;
        if (point.Properties.IsLeftButtonPressed)
        {
            int index = HitIndex(pos);
            if (index < 0) return;
            _pointerDownPoint = pos;
            _dragEligible = true;
            _dragDownIndex = index;
            _dragActive = false;
            _dragFromIndex = -1;
            _dragTargetIndex = -1;
            _dragOffsetX = 0;
            _pressedIndex = index;
            _pointerInside = true;
            _pointerX = pos.X;
            StartClickEffect(index);
            _ = RootGrid.CapturePointer(e.Pointer);
            EnsureSpringAnimation();
            UpdateSlotIndicator();
            e.Handled = true;
        }
        else if (point.Properties.IsRightButtonPressed)
        {
            int index = HitIndex(pos);
            if (index >= 0)
            {
                ShowIconMenu(index, pos);
            }
            else if (IsOnCapsule(pos))
            {
                // Right-clicking the Dock itself (not an icon) offers Add and
                // Settings, so an empty Dock can be populated entirely in-app.
                ShowDockContextMenu(-1, pos);
            }
            e.Handled = true;
        }
    }

    private bool IsOnCapsule(Point position)
    {
        return position.Y >= Headroom && position.Y <= Headroom + CapsuleHeight &&
               position.X >= _currentCapsuleLeftDip - 1 &&
               position.X <= _currentCapsuleLeftDip + _currentCapsuleWidthDip + 1;
    }

    private void RootGrid_PointerReleased(object sender, PointerRoutedEventArgs e)
    {
        if (!_dragEligible && _pressedIndex < 0) return;
        var pos = e.GetCurrentPoint(RootGrid).Position;
        bool wasDrag = _dragActive;
        int from = _dragDownIndex;
        int target = _dragTargetIndex;
        Dictionary<string, double>? oldCenters = wasDrag ? CaptureCenters() : null;

        _dragEligible = false;
        _dragActive = false;
        _dragDownIndex = -1;
        _dragFromIndex = -1;
        _dragTargetIndex = -1;
        _dragOffsetX = 0;
        _pressedIndex = -1;
        RootGrid.ReleasePointerCaptures();
        UpdateSlotIndicator();
        _pointerInside = HitIndex(pos) >= 0;
        _pointerX = pos.X;

        if (wasDrag && from >= 0 && target >= 0 && target != from)
        {
            string path = _app.State.Items[from];
            _app.State.Items.RemoveAt(from);
            _app.State.Items.Insert(target, path);
            _app.SaveStateNow();
            RebuildIcons(animate: true, oldCenters);
            ApplyLayoutAndGeometry();
            _app.Log($"Dock reordered {from}->{target}");
        }
        else if (!wasDrag && from >= 0)
        {
            int releaseIndex = HitIndex(pos);
            if (releaseIndex == from)
            {
                string path = from < _iconViews.Count ? _iconViews[from].Path : "";
                var effect = FindClickEffect(path);
                if (effect != null)
                {
                    // Let the dip/dim/return finish, then the timer launches the app.
                    effect.LaunchPending = true;
                }
                else
                {
                    LaunchItem(from);
                }
            }
            else if (from < _iconViews.Count)
            {
                CancelClickEffect(_iconViews[from].Path);
            }
        }
        EnsureSpringAnimation();
        e.Handled = true;
    }

    private void RootGrid_PointerCaptureLost(object sender, PointerRoutedEventArgs e)
    {
        _dragEligible = false;
        _dragActive = false;
        _dragFromIndex = -1;
        _dragDownIndex = -1;
        _dragTargetIndex = -1;
        _dragOffsetX = 0;
        _pressedIndex = -1;
        UpdateSlotIndicator();
        ApplyAllIconTransforms();
        EnsureSpringAnimation();
    }

    private void UpdateSlotIndicator()
    {
        if (!_dragActive || _dragTargetIndex < 0 || _dragTargetIndex >= _iconViews.Count)
        {
            DropSlotIndicator.Visibility = Visibility.Collapsed;
            return;
        }
        double r = _app.State.Settings.CornerRadius;
        double w = Math.Max(20, Slot - 10);
        double h = CapsuleHeight - 12;
        double center = _dragTargetIndex < _currentCentersWindowLocal.Count
            ? _currentCentersWindowLocal[_dragTargetIndex]
            : _hoverReserveDip + Pad + (_dragTargetIndex + 0.5) * Slot;
        Canvas.SetLeft(DropSlotIndicator, center - w / 2.0);
        Canvas.SetTop(DropSlotIndicator, Headroom + 6);
        DropSlotIndicator.Width = w;
        DropSlotIndicator.Height = h;
        DropSlotIndicator.CornerRadius = new CornerRadius(Math.Max(2, Math.Min(r - 8, (CapsuleHeight - 12) / 2.0)));
        DropSlotIndicator.Visibility = Visibility.Visible;
    }

    private void ShowIconMenu(int index, Point position) => ShowDockContextMenu(index, position);

    /// <summary>iconIndex is the right-clicked icon, or -1 for the Dock background / empty Dock.</summary>
    private void ShowDockContextMenu(int iconIndex, Point position)
    {
        int highlighted = iconIndex >= 0 && iconIndex < _app.State.Items.Count ? iconIndex : -1;
        var menu = new MenuFlyout();
        if (highlighted >= 0)
        {
            int index = highlighted;
            var remove = new MenuFlyoutItem { Text = "从 Dock 移除" };
            remove.Click += (_, _) => RemoveItemAt(index);
            menu.Items.Add(remove);

            if (ShellShortcutService.TryGetBuiltInKind(_app.State.Items[index], out var folder))
            {
                if (folder == DockShellFolder.ThisPc)
                {
                    menu.Items.Add(BuildThisPcMoreMenu());
                }
                else if (folder == DockShellFolder.RecycleBin)
                {
                    var empty = new MenuFlyoutItem { Text = "清空回收站" };
                    empty.Click += (_, _) => _app.EmptyRecycleBin();
                    menu.Items.Add(empty);
                }
            }
        }

        menu.Items.Add(BuildAddMenu());
        menu.Items.Add(new MenuFlyoutSeparator());
        var settings = new MenuFlyoutItem { Text = "EasyDock 设置…" };
        settings.Click += (_, _) => _app.ShowSettings();
        menu.Items.Add(settings);

        _activeContextMenu = menu;
        _iconMenuOpen = true;
        _contextMenuIconIndex = highlighted;
        if (highlighted >= 0)
        {
            // Dim immediately, then let the existing spring clock ease the
            // icon down to 0.92x for the lifetime of the menu.
            EnsureSpringAnimation();
            ApplyAllIconTransforms();
        }
        _foregroundLostSince = 0;
        bool raisedHere = false;
        if (_mode == DockMode.Bottom && !_contextMenuRaised)
        {
            raisedHere = true;
            RaiseDockForContextMenu();
        }
        menu.Closed += (_, _) =>
        {
            if (!ReferenceEquals(_activeContextMenu, menu)) return;
            _activeContextMenu = null;
            _iconMenuOpen = false;
            UpdateMenuPopupCaptureExclusion(false);
            _foregroundLostSince = 0;
            if (_contextMenuIconIndex >= 0)
            {
                _contextMenuIconIndex = -1;
                EnsureSpringAnimation();
            }
            if (_contextMenuRaised) RestoreDockAfterContextMenu();
            RefreshBackdropBlur();
        };
        try
        {
            menu.ShowAt(RootGrid, position);
            UpdateMenuPopupCaptureExclusion(true);
        }
        catch
        {
            if (ReferenceEquals(_activeContextMenu, menu))
            {
                _activeContextMenu = null;
                _iconMenuOpen = false;
                if (_contextMenuIconIndex >= 0)
                {
                    _contextMenuIconIndex = -1;
                    EnsureSpringAnimation();
                }
                UpdateMenuPopupCaptureExclusion(false);
                if (raisedHere)
                {
                    RestoreDockAfterContextMenu();
                    RefreshBackdropBlur();
                }
            }
            throw;
        }
    }

    /// <summary>
    /// Desktop-layer menus need a foreground owner: WinUI sets the menu popup's
    /// topmost flag from its owner and uses the owner's deactivation for
    /// light-dismiss. Window activation, Z-order and the live foreground
    /// backdrop are borrowed here; _mode remains Bottom so the regular
    /// summon/sink animation is untouched.
    /// </summary>
    private void RaiseDockForContextMenu()
    {
        _contextMenuPreviousForeground = NativeMethods.GetForegroundWindow();
        _contextMenuRaised = true;
        StopForegroundWatch();
        ApplyExStyles(true);
        var rect = ComputeTargetRect(out _);
        _ = NativeMethods.SetWindowPos(_hwnd, NativeMethods.HWND_TOPMOST, rect.Left, rect.Top, rect.Width, rect.Height,
            NativeMethods.SWP_NOACTIVATE | NativeMethods.SWP_NOOWNERZORDER | NativeMethods.SWP_SHOWWINDOW);
        ForceForegroundWindow();
        EnsureForegroundWatch();
        NativeMethods.DisableWindowFrameShadow(_hwnd);
        _backdropForegroundLayer = true;
        RefreshBackdropBlur();
        _app.Log("Dock context menu raised above foreground");
    }

    /// <summary>Drop the temporary activation and restore the desktop-layer policy.</summary>
    private void RestoreDockAfterContextMenu()
    {
        if (!_contextMenuRaised) return;
        _contextMenuRaised = false;
        IntPtr previousForeground = _contextMenuPreviousForeground;
        _contextMenuPreviousForeground = IntPtr.Zero;
        if (_mode != DockMode.Bottom)
        {
            // An explicit summon took over while the menu was open.
            return;
        }

        _backdropForegroundLayer = false;
        StopForegroundWatch();
        _foregroundLostSince = 0;
        ApplyExStyles(false);
        var rect = ComputeTargetRect(out _);
        _ = NativeMethods.SetWindowPos(_hwnd, NativeMethods.HWND_BOTTOM, rect.Left, rect.Top, rect.Width, rect.Height,
            NativeMethods.SWP_NOACTIVATE | NativeMethods.SWP_NOOWNERZORDER | NativeMethods.SWP_SHOWWINDOW);
        NativeMethods.DisableWindowFrameShadow(_hwnd);

        // If the menu closed without the user focus-moving elsewhere (Esc or an
        // in-place action), return focus to the app they were using. If the Dock
        // was already foreground before the raise, fall back to the desktop.
        if (NativeMethods.GetForegroundWindow() == _hwnd)
        {
            IntPtr target = previousForeground != IntPtr.Zero && previousForeground != _hwnd
                ? previousForeground
                : NativeMethods.GetShellWindow();
            bool restored = target != IntPtr.Zero && target != _hwnd &&
                            NativeMethods.SetForegroundWindow(target);
            if (!restored && NativeMethods.GetForegroundWindow() == _hwnd)
            {
                IntPtr shell = NativeMethods.GetShellWindow();
                if (shell != IntPtr.Zero && shell != _hwnd)
                {
                    _ = NativeMethods.SetForegroundWindow(shell);
                }
            }
        }
        _app.Log("Dock context menu closed -> desktop layer restored");
    }

    /// <summary>
    /// WinUI menu flyouts are separate top-level windows. Exclude them from the
    /// foreground screen capture while the menu is open so the Dock's live blur
    /// never samples its own flyout, then clear the affinity on close.
    /// </summary>
    private void UpdateMenuPopupCaptureExclusion(bool exclude)
    {
        var popups = new List<IntPtr>();
        var className = new StringBuilder(128);
        NativeMethods.EnumWindows((h, l) =>
        {
            // GW_OWNER = 4. Only popup windows owned by this Dock belong here.
            if (NativeMethods.GetWindow(h, 4) != _hwnd) return true;
            className.Clear();
            if (NativeMethods.GetClassNameW(h, className, className.Capacity) <= 0) return true;
            if (className.ToString().StartsWith("Microsoft.UI.Content.PopupWindowSiteBridge",
                    StringComparison.Ordinal))
                popups.Add(h);
            return true;
        }, IntPtr.Zero);

        foreach (IntPtr popup in popups)
        {
            bool ok = NativeMethods.SetWindowDisplayAffinity(popup,
                exclude ? NativeMethods.WDA_EXCLUDEFROMCAPTURE : 0);
            if (!ok && exclude && !_menuPopupExclusionErrorLogged)
            {
                _menuPopupExclusionErrorLogged = true;
                _app.Log("Context menu capture exclusion failed: " + Marshal.GetLastWin32Error());
            }
        }
    }

    /// <summary>Clear the borrowed menu activation when a real window mode takes over.</summary>
    private void DismissContextMenuForModeChange()
    {
        if (!_contextMenuRaised) return;
        _contextMenuRaised = false;
        _contextMenuPreviousForeground = IntPtr.Zero;
        _activeContextMenu?.Hide();
    }

    private MenuFlyoutSubItem BuildThisPcMoreMenu()
    {
        var more = new MenuFlyoutSubItem { Text = "更多" };
        var manage = new MenuFlyoutItem { Text = "管理" };
        manage.Click += (_, _) => _app.OpenComputerManagement();
        more.Items.Add(manage);
        var properties = new MenuFlyoutItem { Text = "属性" };
        properties.Click += (_, _) => _app.OpenThisPcProperties();
        more.Items.Add(properties);
        return more;
    }

    private MenuFlyoutSubItem BuildAddMenu()
    {
        var add = new MenuFlyoutSubItem { Text = "添加" };

        var thisPc = new MenuFlyoutItem { Text = "此电脑" };
        thisPc.Click += (_, _) => _app.AddBuiltInDockItem(DockShellFolder.ThisPc);
        add.Items.Add(thisPc);

        var recycleBin = new MenuFlyoutItem { Text = "回收站" };
        recycleBin.Click += (_, _) => _app.AddBuiltInDockItem(DockShellFolder.RecycleBin);
        add.Items.Add(recycleBin);

        add.Items.Add(new MenuFlyoutSeparator());

        var newShortcut = new MenuFlyoutItem { Text = "新快捷方式" };
        newShortcut.Click += (_, _) => _app.BeginNewShortcutFromShell();
        add.Items.Add(newShortcut);
        return add;
    }

    /// <summary>Developer/test hook: open the same context menu used by right-click.</summary>
    public void TestShowDockContextMenu(int iconIndex)
    {
        double x = Math.Max(12, _currentCapsuleLeftDip + 12);
        double y = Headroom + Math.Min(CapsuleHeight / 2, 36);
        ShowDockContextMenu(iconIndex, new Point(x, y));
    }

    // ---------------------------------------------------------------------
    // External file drag & drop (WinUI 3 DragEventArgs + StorageItems)
    // ---------------------------------------------------------------------

    private static bool DataViewHasStorageItems(DataPackageView view)
    {
        try { return view.Contains(StandardDataFormats.StorageItems); } catch { return false; }
    }

    private void SetExternalDragFeedback(bool active)
    {
        _externalDragOver = active;
        DropHint.Visibility = active ? Visibility.Visible : Visibility.Collapsed;
        DropHintText.Text = "松开以添加";
        CapsuleOverlay.BorderBrush = active ? _accentBorderBrush : _normalBorderBrush;
        CapsuleOverlay.BorderThickness = new Thickness(active ? 1.6 : 1.0);
    }

    private void RootGrid_DragEnter(object sender, DragEventArgs e)
    {
        bool ok = DataViewHasStorageItems(e.DataView);
        _app.Log("Dock DragEnter storageItems=" + ok);
        e.AcceptedOperation = ok ? DataPackageOperation.Copy : DataPackageOperation.None;
        if (!ok) return;
        CancelPendingSink();
        _pointerInside = false;
        _pressedIndex = -1;
        _dragEligible = false;
        _dragActive = false;
        UpdateSlotIndicator();
        SetExternalDragFeedback(true);
        EnsureSpringAnimation();
    }

    private void RootGrid_DragOver(object sender, DragEventArgs e)
    {
        e.AcceptedOperation = DataViewHasStorageItems(e.DataView) ? DataPackageOperation.Copy : DataPackageOperation.None;
        if (e.AcceptedOperation != DataPackageOperation.None) CancelPendingSink();
    }

    private void RootGrid_DragLeave(object sender, DragEventArgs e)
    {
        SetExternalDragFeedback(false);
        if (_mode == DockMode.Foreground) SchedulePendingSink();
    }

    private async void RootGrid_Drop(object sender, DragEventArgs e)
    {
        CancelPendingSink();
        _app.Log("Dock drop event received");
        e.AcceptedOperation = DataPackageOperation.Copy;
        DragOperationDeferral? deferral = null;
        try
        {
            deferral = e.GetDeferral();
            if (DataViewHasStorageItems(e.DataView))
            {
                var items = await e.DataView.GetStorageItemsAsync();
                var paths = new List<string>();
                foreach (var item in items)
                {
                    try
                    {
                        string p = item.Path;
                        if (!string.IsNullOrWhiteSpace(p)) paths.Add(p);
                    }
                    catch { }
                }
                _app.Log($"Dock drop items={items.Count} paths={paths.Count}");
                AddDroppedPaths(paths);
            }
        }
        catch (Exception ex)
        {
            _app.Log("Drop error: " + ex);
        }
        finally
        {
            SetExternalDragFeedback(false);
            deferral?.Complete();
            if (_mode == DockMode.Foreground || _mode == DockMode.AnimatingIn)
            {
                EnsureForegroundWatch();
                ForceForegroundWindow();
            }
        }
    }

    /// <summary>
    /// Classic HDROP fallback for Explorer file drops. Receives the same source
    /// paths as the WinUI Drop handler and feeds them into the same
    /// AddDroppedPaths path (including AppData shortcut copying and dedupe).
    /// </summary>
    private void HandleClassicDrop(IntPtr hDrop)
    {
        try
        {
            CancelPendingSink();
            uint count = NativeMethods.DragQueryFileW(hDrop, 0xFFFFFFFF, null, 0);
            var paths = new List<string>();
            for (uint i = 0; i < count; ++i)
            {
                uint length = NativeMethods.DragQueryFileW(hDrop, i, null, 0);
                if (length == 0) continue;
                var buffer = new StringBuilder((int)length + 1);
                uint copied = NativeMethods.DragQueryFileW(hDrop, i, buffer, (uint)buffer.Capacity);
                if (copied > 0) paths.Add(buffer.ToString());
            }
            _app.Log($"Dock WM_DROPFILES items={count} paths={paths.Count}");
            AddDroppedPaths(paths);
            SetExternalDragFeedback(false);
            if (_mode == DockMode.Foreground || _mode == DockMode.AnimatingIn)
            {
                EnsureForegroundWatch();
                ForceForegroundWindow();
            }
        }
        catch (Exception ex)
        {
            _app.Log("Drop error (WM_DROPFILES): " + ex);
        }
        finally
        {
            NativeMethods.DragFinish(hDrop);
        }
    }
}
