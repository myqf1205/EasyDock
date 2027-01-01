using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;
using Windows.UI.ViewManagement;
using WinRT.Interop;

namespace EasyDock;

public sealed partial class SettingsWindow : Window
{
    private enum SettingsPage
    {
        Basic,
        Appearance,
    }

    private static readonly TimeSpan PageExitDuration = TimeSpan.FromMilliseconds(90);
    private static readonly TimeSpan PageEnterDuration = TimeSpan.FromMilliseconds(230);
    private const double PageExitOffset = 16;
    private const double PageEnterOffset = 30;

    private readonly App _app;
    private readonly IntPtr _hwnd;
    private readonly bool _animationsEnabled;
    private bool _loading;
    private SettingsPage _currentPage = SettingsPage.Basic;
    private Storyboard? _pageStoryboard;

    public SettingsWindow(App app)
    {
        _app = app;
        InitializeComponent();
        _animationsEnabled = ReadAnimationsEnabled();
        SettingsNavigation.SelectedItem = BasicNavItem;
        ExtendsContentIntoTitleBar = true;
        SetTitleBar(AppTitleBar);
        _hwnd = WindowNative.GetWindowHandle(this);
        Title = "EasyDock 设置";
        try { AppWindow.Title = "EasyDock 设置"; } catch { }
        RootGrid.ActualThemeChanged += (_, _) =>
        {
            ConfigureTitleBar();
            UpdateThemeModeHint();
        };
        ApplyAppearanceTheme();
        NativeMethods.UpdateExStyle(_hwnd, NativeMethods.WS_EX_TOOLWINDOW, 0);

        var monitor = _app.GetSelectedMonitor();
        double scale = monitor.Scale;
        int w = (int)Math.Round(1040 * scale);
        int h = (int)Math.Round(760 * scale);
        var work = monitor.Work;
        int x = work.Left + Math.Max(0, (work.Width - w) / 2);
        int y = work.Top + Math.Max(0, (work.Height - h) / 2);
        _ = NativeMethods.SetWindowPos(_hwnd, IntPtr.Zero, x, y, w, h,
            NativeMethods.SWP_NOZORDER | NativeMethods.SWP_NOACTIVATE);

        Closed += (_, _) => _app.OnSettingsClosed(this);
        LoadControlsFromSettings();
        HotkeyStatusText.Text = _app.RunningLowIntegrity
            ? "当前是低完整性进程：后台右 Ctrl 与托盘不可用。请从安装目录启动 EasyDock。"
            : _app.HotkeyInstalled
                ? "右 Ctrl 双击已注册：后台 Raw Input 全局监听已安装。"
                : "右 Ctrl 双击注册失败：请使用托盘单击或“显示 Dock”按钮。";
    }

    private void ConfigureTitleBar()
    {
        try
        {
            var titleBar = AppWindow.TitleBar;
            var transparent = Windows.UI.Color.FromArgb(0, 0, 0, 0);
            bool light = RootGrid.ActualTheme == ElementTheme.Light;
            var foreground = light
                ? Windows.UI.Color.FromArgb(255, 24, 24, 24)
                : Windows.UI.Color.FromArgb(255, 255, 255, 255);
            var inactiveForeground = light
                ? Windows.UI.Color.FromArgb(180, 24, 24, 24)
                : Windows.UI.Color.FromArgb(210, 255, 255, 255);
            titleBar.ButtonBackgroundColor = transparent;
            titleBar.ButtonInactiveBackgroundColor = transparent;
            titleBar.ButtonForegroundColor = foreground;
            titleBar.ButtonInactiveForegroundColor = inactiveForeground;
            titleBar.ButtonHoverBackgroundColor = light
                ? Windows.UI.Color.FromArgb(24, 0, 0, 0)
                : Windows.UI.Color.FromArgb(36, 255, 255, 255);
            titleBar.ButtonPressedBackgroundColor = light
                ? Windows.UI.Color.FromArgb(42, 0, 0, 0)
                : Windows.UI.Color.FromArgb(56, 255, 255, 255);
            titleBar.ButtonHoverForegroundColor = foreground;
            titleBar.ButtonPressedForegroundColor = foreground;
        }
        catch
        {
            // The controls remain usable even if a host blocks title-bar styling.
        }
    }

    private void SettingsNavigation_SelectionChanged(
        NavigationView sender, NavigationViewSelectionChangedEventArgs args)
    {
        string page = args.SelectedItemContainer?.Tag as string ?? "basic";
        var target = string.Equals(page, "appearance", StringComparison.Ordinal)
            ? SettingsPage.Appearance
            : SettingsPage.Basic;
        if (target == _currentPage) return;
        _currentPage = target;
        SwitchPage(target);
    }

    /// <summary>
    /// Finish any in-flight transition before starting another. Both page
    /// visuals are restored to their resting values, so rapid navigation can
    /// never leave a page stranded at partial opacity or a translated offset.
    /// </summary>
    private void CancelPageTransition()
    {
        var storyboard = _pageStoryboard;
        _pageStoryboard = null;
        storyboard?.Stop();
        ResetPage(BasicScroll, BasicPageOffset);
        ResetPage(AppearanceScroll, AppearancePageOffset);
    }

    private void SwitchPage(SettingsPage target)
    {
        CancelPageTransition();

        bool appearance = target == SettingsPage.Appearance;
        var incoming = appearance ? AppearanceScroll : BasicScroll;
        var incomingOffset = appearance ? AppearancePageOffset : BasicPageOffset;
        var outgoing = appearance ? BasicScroll : AppearanceScroll;
        var outgoingOffset = appearance ? BasicPageOffset : AppearancePageOffset;

        // An interrupted transition may already have uncovered the requested
        // page. Settle there instead of animating the page against itself.
        if (incoming.Visibility == Visibility.Visible)
        {
            outgoing.Visibility = Visibility.Collapsed;
            ResetPage(incoming, incomingOffset);
            return;
        }

        outgoing.Visibility = Visibility.Visible;
        ResetPage(outgoing, outgoingOffset);
        if (!_animationsEnabled)
        {
            ShowPageWithoutAnimation(outgoing, incoming);
            return;
        }

        // Basic is first and Appearance second: moving down the navigation
        // stack brings the new page up from below; going back reverses it.
        double direction = appearance ? 1 : -1;
        incoming.Opacity = 0;
        incomingOffset.Y = direction * PageEnterOffset;
        incoming.Visibility = Visibility.Visible;
        outgoing.IsHitTestVisible = false;
        incoming.IsHitTestVisible = false;
        incoming.ChangeView(null, 0, null, true);

        // Keep both moves in one storyboard. The incoming page waits exactly
        // until the outgoing page has faded away, without relying on a second
        // Storyboard.Completed callback (which can add a visible blank gap).
        var storyboard = new Storyboard();
        storyboard.Children.Add(CreateDoubleAnimation(
            outgoing, "Opacity", 1, 0, TimeSpan.Zero, PageExitDuration, EasingMode.EaseIn));
        storyboard.Children.Add(CreateDoubleAnimation(
            outgoingOffset, "Y", 0, -direction * PageExitOffset,
            TimeSpan.Zero, PageExitDuration, EasingMode.EaseIn));
        storyboard.Children.Add(CreateDoubleAnimation(
            incoming, "Opacity", 0, 1, PageExitDuration, PageEnterDuration, EasingMode.EaseOut));
        storyboard.Children.Add(CreateDoubleAnimation(
            incomingOffset, "Y", direction * PageEnterOffset, 0,
            PageExitDuration, PageEnterDuration, EasingMode.EaseOut));

        _pageStoryboard = storyboard;
        storyboard.Completed += (_, _) =>
        {
            if (!ReferenceEquals(_pageStoryboard, storyboard)) return;
            _pageStoryboard = null;
            outgoing.Visibility = Visibility.Collapsed;
            ResetPage(outgoing, outgoingOffset);
            ResetPage(incoming, incomingOffset);
        };
        storyboard.Begin();
    }

    private void ShowPageWithoutAnimation(ScrollViewer outgoing, ScrollViewer incoming)
    {
        outgoing.Visibility = Visibility.Collapsed;
        ResetPage(outgoing,
            ReferenceEquals(outgoing, BasicScroll) ? BasicPageOffset : AppearancePageOffset);
        incoming.Visibility = Visibility.Visible;
        ResetPage(incoming,
            ReferenceEquals(incoming, BasicScroll) ? BasicPageOffset : AppearancePageOffset);
        incoming.ChangeView(null, 0, null, true);
    }

    private static void ResetPage(ScrollViewer page, TranslateTransform offset)
    {
        page.Opacity = 1;
        offset.Y = 0;
        page.IsHitTestVisible = true;
    }

    private static bool ReadAnimationsEnabled()
    {
        try
        {
            return new UISettings().AnimationsEnabled;
        }
        catch
        {
            return true;
        }
    }

    private static DoubleAnimation CreateDoubleAnimation(
        DependencyObject target,
        string property,
        double from,
        double to,
        TimeSpan beginTime,
        TimeSpan duration,
        EasingMode easingMode)
    {
        var animation = new DoubleAnimation
        {
            From = from,
            To = to,
            BeginTime = beginTime,
            Duration = new Duration(duration),
            EasingFunction = new CubicEase { EasingMode = easingMode },
        };
        Storyboard.SetTarget(animation, target);
        Storyboard.SetTargetProperty(animation, property);
        return animation;
    }

    private void LoadControlsFromSettings()
    {
        _loading = true;
        var s = _app.State.Settings;
        ThemeModeCombo.SelectedIndex = AppTheme.Normalize(s.ThemeMode) switch
        {
            AppTheme.Light => 1,
            AppTheme.Dark => 2,
            _ => 0,
        };
        MonitorCombo.ItemsSource = null;
        MonitorCombo.ItemsSource = _app.Monitors;
        MonitorCombo.SelectedItem =
            _app.Monitors.FirstOrDefault(m => string.Equals(m.DeviceName, s.MonitorDevice, StringComparison.OrdinalIgnoreCase))
            ?? _app.Monitors.FirstOrDefault(m => m.IsPrimary)
            ?? _app.Monitors.FirstOrDefault();
        PosXSlider.Value = Math.Clamp(s.PositionX, 0, 100);
        PosYSlider.Value = Math.Clamp(s.PositionY, 0, 100);
        RadiusSlider.Value = Math.Clamp(s.CornerRadius, 0, 48);
        string initialBlurMode = BlurModes.Normalize(s.BlurMode);
        BackgroundBlurModeCombo.SelectedIndex = initialBlurMode switch
        {
            BlurModes.Off => 0,
            BlurModes.Wallpaper => 1,
            _ => 2,
        };
        BackgroundBlurSlider.Value = initialBlurMode == BlurModes.Wallpaper
            ? WallpaperBlurRenderer.FixedPercent
            : Math.Clamp(s.BackgroundBlurPercent,
                BackdropBlurRenderer.MinBlurPercent, BackdropBlurRenderer.MaxBlurPercent);
        // Setting the nonzero minimum in XAML can fail while the Slider's
        // initial Value is still 0; apply it after assigning a valid Value.
        BackgroundBlurSlider.Minimum = BackdropBlurRenderer.MinBlurPercent;
        BackgroundTransparencySlider.Value = Math.Clamp(s.BackgroundTransparency, 0, 100);
        ClickAmplitudeSlider.Value = Math.Clamp(s.ClickAmplitude, 0, 12);
        ClickDurationSlider.Value = Math.Clamp(s.ClickDurationMs, 180, 1000);
        // Setting Minimum=180 in XAML fails while the Slider's initial Value is
        // still 0; apply the nonzero minimum after loading and setting a Value.
        ClickDurationSlider.Minimum = 180;
        IconSizeSlider.Value = Math.Clamp(s.IconSize, 32, 84);
        IconSpacingSlider.Value = Math.Clamp(s.IconSpacing, 2, 48);
        MagnificationSlider.Value = Math.Clamp(s.Magnification, 1.0, 2.5);
        // Same XAML Minimum/Maximum ordering guard for the new nonzero minima.
        IconSizeSlider.Minimum = 32;
        IconSpacingSlider.Minimum = 2;
        MagnificationSlider.Minimum = 1.0;
        HoverExpandToggle.IsOn = s.ExpandOnHover;
        AutoStartToggle.IsOn = s.StartWithWindows;
        ConfigPathText.Text = "配置文件：" + _app.Config.ConfigPath;
        _loading = false;
        ApplyAppearanceTheme();
        UpdateLabels();
    }

    /// <summary>Re-evaluate the saved dark/light/system choice for this window and its title bar.</summary>
    public void ApplyAppearanceTheme()
    {
        ElementTheme requested = AppTheme.ToElementTheme(_app.State.Settings.ThemeMode);
        if (RootGrid.RequestedTheme != requested) RootGrid.RequestedTheme = requested;
        ConfigureTitleBar();
        UpdateThemeModeHint();
    }

    private void UpdateThemeModeHint()
    {
        string mode = AppTheme.Normalize(_app.State.Settings.ThemeMode);
        ThemeModeHint.Text = mode == AppTheme.System
            ? $"跟随系统：Windows 当前为{(RootGrid.ActualTheme == ElementTheme.Light ? "浅色" : "深色")}，Dock 与设置页会自动同步切换。"
            : mode == AppTheme.Light
                ? "浅色：Dock 和设置页始终使用浅色外观。"
                : "深色：Dock 和设置页始终使用深色外观。";
    }

    private void UpdateLabels()
    {
        var s = _app.State.Settings;
        PosXValue.Text = $"{s.PositionX:0}%";
        PosYValue.Text = $"{s.PositionY:0}%";
        RadiusValue.Text = $"{s.CornerRadius:0}°";
        RadiusHint.Text = s.CornerRadius >= 42
            ? "接近完整胶囊形。滑杆可实时改变 Dock 的圆角。"
            : s.CornerRadius <= 2
                ? "接近直角矩形。滑杆可实时改变 Dock 的圆角。"
                : "滑杆可实时改变 Dock 的圆角，最大 48°。";
        string blurMode = BlurModes.Normalize(s.BlurMode);
        bool blurEnabled = blurMode != BlurModes.Off;
        BackgroundBlurSlider.IsEnabled = blurMode == BlurModes.Live;
        BackgroundBlurValue.Opacity = blurEnabled ? 0.8 : 0.45;
        BackgroundBlurValue.Text = blurMode switch
        {
            BlurModes.Off => "已关闭",
            BlurModes.Wallpaper => $"{WallpaperBlurRenderer.FixedPercent:0}%（固定）",
            _ => $"{s.BackgroundBlurPercent:0}%",
        };
        BackgroundBlurHint.Text = blurMode switch
        {
            BlurModes.Off => "通透：完全关闭背景模糊，不再采集或绘制模糊层，只保留 Dock 底色。",
            BlurModes.Wallpaper => "壁纸模糊：仅使用一张提前计算好的壁纸模糊图，固定 50%，不可调整，也不参与实时截图或计算。",
            _ => "实时模糊：Dock 停在桌面层时只持续刷新桌面壁纸和图标（不含上层窗口）；唤到前台后才采样实际合成背景。数值越大越模糊；拖动时立即更新。",
        };
        BackgroundTransparencyValue.Text = $"{s.BackgroundTransparency:0}%";
        BackgroundTransparencyHint.Text = s.BackgroundTransparency >= 99.5
            ? "100%：只去掉底色，不影响背景模糊层。"
            : s.BackgroundTransparency <= 0.01
                ? "0%：保留完整的底色；只调整底色浓度，不影响模糊程度。"
                : "数值越高底色越淡，不影响背景模糊程度；100% 时只去掉底色。";
        ClickAmplitudeValue.Text = $"{s.ClickAmplitude:0.0} DIP";
        ClickDurationValue.Text = $"{s.ClickDurationMs:0} ms";
        ClickFeedbackHint.Text = s.ClickAmplitude <= 0.01
            ? "幅度为 0：关闭点击回弹，松手后立即启动应用。"
            : $"当前点击会下沉约 {s.ClickAmplitude:0.0} DIP、变暗约 {Math.Clamp(s.ClickAmplitude * 6, 0, 48):0}%；动画结束后再启动应用。";
        IconSizeValue.Text = $"{s.IconSize:0} DIP";
        IconSpacingValue.Text = $"{s.IconSpacing:0} DIP";
        MagnificationValue.Text = $"{s.Magnification:0.00}×";
        // Mirror DockWindow.UpdateLayoutFit so the hint reflects the actual
        // effective metrics, including the room reserved for hover expansion.
        double fit = 1.0;
        int itemCount = _app.State.Items.Count;
        if (MonitorCombo.SelectedItem is MonitorInfo fitMonitor && itemCount > 0)
        {
            double layoutMaxScale = Math.Max(s.Magnification, 1.12);
            double availableWidth = fitMonitor.Monitor.Width / fitMonitor.Scale - 24.0;
            for (int iteration = 0; iteration < 12; ++iteration)
            {
                double i = s.IconSize * fit;
                double sp = s.IconSpacing * fit;
                double pad = Math.Max(8.0, Math.Round(i * 2.0 / 9.0));
                double restWidth = pad * 2.0 + itemCount * (i + sp);
                double reserve = s.ExpandOnHover
                    ? i * (layoutMaxScale - 1.0) * DockWindow.HoverReservePerSideFactor
                    : 0.0;
                double maxWindowWidth = restWidth + 2.0 * reserve;
                if (availableWidth <= 0 || maxWindowWidth <= availableWidth + 0.01) break;
                double next = Math.Max(0.2, (availableWidth - 4.0) / maxWindowWidth);
                if (next >= fit - 0.00001) break;
                fit = next;
            }
        }
        double effectiveIcon = s.IconSize * fit;
        double effectiveSpacing = s.IconSpacing * fit;
        double slot = effectiveIcon + effectiveSpacing;
        double capsuleHeight = effectiveIcon + 30.0;
        double headroom = Math.Max(4.0, Math.Ceiling(effectiveIcon * s.Magnification - effectiveIcon - 15.0 + 2.0));
        string fitNote = fit < 0.999
            ? $" · 超出屏幕可用宽度，自动缩放到 {fit * 100:0}%（实际图标 {effectiveIcon:0.0} DIP）"
            : "";
        DockMetricsHint.Text =
            $"图标 {effectiveIcon:0.#} DIP · 间距 {effectiveSpacing:0.#} DIP · 单槽位 {slot:0.#} DIP · 胶囊高 {capsuleHeight:0.#} DIP · 顶部放大预留 {headroom:0} DIP · 悬停腾空：{(s.ExpandOnHover ? "开" : "关")}{fitNote}";
        if (MonitorCombo.SelectedItem is MonitorInfo m)
        {
            MonitorInfoText.Text =
                $"显示器 {m.Monitor.Width}×{m.Monitor.Height} px · DPI {m.Scale * 100:0}% · 位置按整个显示器计算（不避让/不占用工作区） · 共检测到 {_app.Monitors.Count} 个显示器";
        }
    }

    private void ApplySettingsFromControls()
    {
        if (_loading) return;
        var s = _app.State.Settings;
        if (ThemeModeCombo.SelectedItem is ComboBoxItem { Tag: string themeMode })
            s.ThemeMode = AppTheme.Normalize(themeMode);
        if (BackgroundBlurModeCombo.SelectedItem is ComboBoxItem { Tag: string blurMode })
            s.BlurMode = BlurModes.Normalize(blurMode);
        if (MonitorCombo.SelectedItem is MonitorInfo m) s.MonitorDevice = m.DeviceName;
        s.PositionX = Math.Round(PosXSlider.Value);
        s.PositionY = Math.Round(PosYSlider.Value);
        s.CornerRadius = Math.Round(RadiusSlider.Value);
        if (BlurModes.Normalize(s.BlurMode) == BlurModes.Live)
        {
            s.BackgroundBlurPercent = Math.Clamp(Math.Round(BackgroundBlurSlider.Value),
                BackdropBlurRenderer.MinBlurPercent, BackdropBlurRenderer.MaxBlurPercent);
        }
        s.BackgroundTransparency = Math.Round(BackgroundTransparencySlider.Value);
        s.ClickAmplitude = Math.Round(ClickAmplitudeSlider.Value, 1);
        s.ClickDurationMs = Math.Round(ClickDurationSlider.Value);
        s.IconSize = Math.Round(IconSizeSlider.Value);
        s.IconSpacing = Math.Round(IconSpacingSlider.Value);
        s.Magnification = Math.Round(MagnificationSlider.Value, 2);
        s.ExpandOnHover = HoverExpandToggle.IsOn;
        _app.ApplySettings();
        ApplyAppearanceTheme();
        UpdateLabels();
    }

    private void PositionSlider_ValueChanged(object sender, RangeBaseValueChangedEventArgs e)
    {
        ApplySettingsFromControls();
    }

    private void ThemeModeCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        ApplySettingsFromControls();
    }

    private void RadiusSlider_ValueChanged(object sender, RangeBaseValueChangedEventArgs e)
    {
        ApplySettingsFromControls();
    }

    private void BackgroundBlurSlider_ValueChanged(object sender, RangeBaseValueChangedEventArgs e)
    {
        ApplySettingsFromControls();
    }

    private void BackgroundBlurModeCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loading) return;
        if (BackgroundBlurModeCombo.SelectedItem is ComboBoxItem { Tag: string tag })
        {
            string selected = BlurModes.Normalize(tag);
            _loading = true;
            BackgroundBlurSlider.Value = selected == BlurModes.Wallpaper
                ? WallpaperBlurRenderer.FixedPercent
                : _app.State.Settings.BackgroundBlurPercent;
            _loading = false;
        }
        ApplySettingsFromControls();
    }

    private void BackgroundTransparencySlider_ValueChanged(object sender, RangeBaseValueChangedEventArgs e)
    {
        ApplySettingsFromControls();
    }

    private void ClickFeedbackSlider_ValueChanged(object sender, RangeBaseValueChangedEventArgs e)
    {
        ApplySettingsFromControls();
    }

    private void DockMetricsSlider_ValueChanged(object sender, RangeBaseValueChangedEventArgs e)
    {
        ApplySettingsFromControls();
    }

    private void HoverExpandToggle_Toggled(object sender, RoutedEventArgs e)
    {
        ApplySettingsFromControls();
    }

    private void AutoStartToggle_Toggled(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        bool want = AutoStartToggle.IsOn;
        bool ok = _app.TrySetStartWithWindows(want, out string message);
        ConfigStatusText.Text = message;
        StatusText.Text = message;
        if (!ok || _app.State.Settings.StartWithWindows != AutoStartToggle.IsOn)
        {
            _loading = true;
            AutoStartToggle.IsOn = _app.State.Settings.StartWithWindows;
            _loading = false;
        }
    }

    private void ExportConfig_Click(object sender, RoutedEventArgs e)
    {
        _app.Log("Settings: export config");
        bool ok = _app.TryExportConfig(out string message);
        ConfigStatusText.Text = message;
        StatusText.Text = message;
    }

    private async void ImportConfig_Click(object sender, RoutedEventArgs e)
    {
        _app.Log("Settings: import config requested");
        if (!_app.Config.Exists)
        {
            ConfigStatusText.Text = "还没有配置文件。请先点击“导出配置”，或把 config.json 放到 AppData\\EasyDock 目录。";
            return;
        }
        var dialog = new ContentDialog
        {
            Title = "导入配置？",
            Content = "将用 AppData 配置文件里的全部设置和图标替换当前 Dock。当前未导出的修改会丢失。",
            PrimaryButtonText = "导入并覆盖",
            CloseButtonText = "取消",
            DefaultButton = ContentDialogButton.Close,
            XamlRoot = RootGrid.XamlRoot,
        };
        if (await dialog.ShowAsync() != ContentDialogResult.Primary) return;
        bool ok = _app.TryImportConfig(out string message);
        ConfigStatusText.Text = message;
        StatusText.Text = message;
    }

    private void OpenConfigFolder_Click(object sender, RoutedEventArgs e)
    {
        _app.OpenConfigFolder();
        ConfigStatusText.Text = "已打开配置文件夹。";
    }

    private async void ClearAllData_Click(object sender, RoutedEventArgs e)
    {
        _app.Log("Settings: clear all data requested");
        var dialog = new ContentDialog
        {
            Title = "还原默认设置并清空所有数据？",
            Content = "会移除所有 Dock 图标，清空图标缓存、AppData 快捷方式副本和配置文件，并恢复全部默认设置（包括关闭开机自启）。诊断日志会保留。此操作不可撤销。",
            PrimaryButtonText = "清空并还原",
            CloseButtonText = "取消",
            DefaultButton = ContentDialogButton.Close,
            XamlRoot = RootGrid.XamlRoot,
        };
        if (await dialog.ShowAsync() != ContentDialogResult.Primary) return;
        bool ok = _app.TryResetAllData(out string message);
        ConfigStatusText.Text = message;
        StatusText.Text = message;
    }

    private void MonitorCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        ApplySettingsFromControls();
    }

    private void SetPreset(double x, double y)
    {
        _loading = true;
        PosXSlider.Value = x;
        PosYSlider.Value = y;
        _loading = false;
        ApplySettingsFromControls();
    }

    private void PresetBottomCenter_Click(object sender, RoutedEventArgs e) => SetPreset(50, 100);
    private void PresetTopCenter_Click(object sender, RoutedEventArgs e) => SetPreset(50, 0);
    private void PresetCenter_Click(object sender, RoutedEventArgs e) => SetPreset(50, 50);

    private void ResetDefaults_Click(object sender, RoutedEventArgs e)
    {
        _app.Log("Settings: reset defaults");
        var s = _app.State.Settings;
        var primary = _app.Monitors.FirstOrDefault(m => m.IsPrimary) ?? _app.Monitors.FirstOrDefault();
        _loading = true;
        if (primary != null)
        {
            s.MonitorDevice = primary.DeviceName;
            MonitorCombo.SelectedItem = primary;
        }
        s.ThemeMode = AppTheme.System;
        ThemeModeCombo.SelectedIndex = 0;
        s.PositionX = 50;
        s.PositionY = 100;
        s.CornerRadius = 38;
        s.BlurMode = BlurModes.Live;
        s.BackgroundBlurPercent = BackdropBlurRenderer.DefaultBlurPercent;
        s.BackgroundTransparency = 0;
        s.ClickAmplitude = 5.0;
        s.ClickDurationMs = 520;
        s.IconSize = 54.0;
        s.IconSpacing = 18.0;
        s.Magnification = 1.72;
        s.ExpandOnHover = true;
        s.StartWithWindows = false;
        PosXSlider.Value = s.PositionX;
        PosYSlider.Value = s.PositionY;
        RadiusSlider.Value = s.CornerRadius;
        BackgroundBlurModeCombo.SelectedIndex = 2;
        BackgroundBlurSlider.Value = s.BackgroundBlurPercent;
        BackgroundTransparencySlider.Value = s.BackgroundTransparency;
        ClickAmplitudeSlider.Value = s.ClickAmplitude;
        ClickDurationSlider.Value = s.ClickDurationMs;
        IconSizeSlider.Value = s.IconSize;
        IconSpacingSlider.Value = s.IconSpacing;
        MagnificationSlider.Value = s.Magnification;
        HoverExpandToggle.IsOn = s.ExpandOnHover;
        AutoStartToggle.IsOn = false;
        _loading = false;
        _app.ApplySettings();
        ApplyAppearanceTheme();
        _ = _app.TrySetStartWithWindows(false, out string startMessage);
        AutoStartToggle.IsOn = _app.State.Settings.StartWithWindows;
        if (_app.State.Settings.StartWithWindows) StatusText.Text = startMessage;
        UpdateLabels();
    }

    private void ShowDock_Click(object sender, RoutedEventArgs e)
    {
        _app.Dock?.SummonDock();
        StatusText.Text = "正在显示 Dock";
    }

    private void Exit_Click(object sender, RoutedEventArgs e)
    {
        _app.ExitApplication();
    }

    public void RefreshMonitors()
    {
        _loading = true;
        var s = _app.State.Settings;
        MonitorCombo.ItemsSource = null;
        MonitorCombo.ItemsSource = _app.Monitors;
        MonitorCombo.SelectedItem =
            _app.Monitors.FirstOrDefault(m => string.Equals(m.DeviceName, s.MonitorDevice, StringComparison.OrdinalIgnoreCase))
            ?? _app.Monitors.FirstOrDefault(m => m.IsPrimary)
            ?? _app.Monitors.FirstOrDefault();
        _loading = false;
        UpdateLabels();
    }

    /// <summary>Refresh every control after import or clear-all.</summary>
    public void ReloadFromState()
    {
        LoadControlsFromSettings();
    }
}
