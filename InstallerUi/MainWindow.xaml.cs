using System.Diagnostics;
using System.Reflection;
using System.Runtime.InteropServices;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.Win32;
using WinRT.Interop;
using Windows.Graphics;
using Windows.Storage.Pickers;

namespace EasyDockAlpha.Installer;

public sealed partial class MainWindow : Window
{
    private const string RunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string RunValueName = "EasyDock Alpha";
    private const string AppId = "{C425BAF5-2FAC-4E0E-B77B-1D7169D19803}";
    private const string PayloadResourceName = "EasyDock.Alpha.SetupPayload.exe";
    private const string ExeName = "EasyDock.Alpha.exe";

    private readonly IntPtr _hwnd;
    private readonly AppWindow _appWindow;
    private bool _busy;
    private bool _completed;

    [DllImport("user32.dll")]
    private static extern uint GetDpiForWindow(IntPtr hwnd);

    public MainWindow()
    {
        InitializeComponent();
        _hwnd = WindowNative.GetWindowHandle(this);
        Title = "EasyDock Alpha 安装向导";
        _appWindow = AppWindow;
        _appWindow.Title = Title;
        SystemBackdrop = new MicaBackdrop();
        if (_appWindow.Presenter is OverlappedPresenter presenter)
        {
            presenter.IsResizable = false;
            presenter.IsMaximizable = false;
        }

        double scale = Math.Max(1.0, GetDpiForWindow(_hwnd) / 96.0);
        int width = (int)Math.Round(840 * scale);
        int height = (int)Math.Round(700 * scale);
        var area = DisplayArea.GetFromWindowId(_appWindow.Id, DisplayAreaFallback.Primary);
        var work = area.WorkArea;
        _appWindow.MoveAndResize(new RectInt32(
            work.X + Math.Max(0, (work.Width - width) / 2),
            work.Y + Math.Max(0, (work.Height - height) / 2),
            width, height));
        _appWindow.Closing += AppWindow_Closing;

        LoadDefaults();
    }

    private void LoadDefaults()
    {
        string? previous = ReadPreviousInstallLocation();
        if (!string.IsNullOrWhiteSpace(previous) && File.Exists(Path.Combine(previous, ExeName)))
        {
            PathBox.Text = previous;
            ExistingInfoBar.Title = "检测到已安装的 EasyDock Alpha";
            ExistingInfoBar.Message = "将升级到这个位置，并保留 AppData 中的设置、配置和图标。";
            ExistingInfoBar.IsOpen = true;
        }
        else
        {
            PathBox.Text = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "Programs", "EasyDock Alpha");
        }
        AutoStartCheckBox.IsChecked = IsAutoStartRegistered();
        LaunchCheckBox.IsChecked = true;
    }

    private void AppWindow_Closing(AppWindow sender, AppWindowClosingEventArgs args)
    {
        if (_busy) args.Cancel = true;
    }

    private async void BrowseButton_Click(object sender, RoutedEventArgs e)
    {
        if (_busy) return;
        try
        {
            var picker = new FolderPicker();
            picker.SuggestedStartLocation = PickerLocationId.ComputerFolder;
            picker.FileTypeFilter.Add("*");
            InitializeWithWindow.Initialize(picker, _hwnd);
            var folder = await picker.PickSingleFolderAsync();
            if (folder != null) PathBox.Text = folder.Path;
        }
        catch (Exception ex)
        {
            ShowError("无法打开文件夹选择器：" + ex.Message);
        }
    }

    private void CancelButton_Click(object sender, RoutedEventArgs e)
    {
        if (_busy) return;
        Close();
    }

    private void FinishButton_Click(object sender, RoutedEventArgs e)
    {
        Close();
    }

    private async void InstallButton_Click(object sender, RoutedEventArgs e)
    {
        if (_busy) return;
        ErrorBar.IsOpen = false;
        StatusText.Text = "";
        if (!TryGetInstallPath(out string installDir, out string pathError))
        {
            ShowError(pathError);
            return;
        }

        bool enableAutoStart = AutoStartCheckBox.IsChecked == true;
        bool launchAfterInstall = LaunchCheckBox.IsChecked == true;
        _busy = true;
        SetControlsEnabled(false);
        InstallProgress.Visibility = Visibility.Visible;
        string payloadDir = Path.Combine(Path.GetTempPath(),
            "EasyDockAlphaWinUISetup-" + Guid.NewGuid().ToString("N"));

        try
        {
            Log("Install start dir=" + installDir + " autoStart=" + enableAutoStart + " launch=" + launchAfterInstall);
            Directory.CreateDirectory(payloadDir);
            string innerExe = Path.Combine(payloadDir, "EasyDock.Alpha-Setup-inner.exe");
            string logPath = Path.Combine(payloadDir, "inno-setup.log");

            StatusText.Text = "正在准备安装程序…";
            await ExtractPayloadAsync(innerExe);
            StatusText.Text = "正在安装 EasyDock Alpha…";
            int exitCode = await RunInnoSilentAsync(innerExe, payloadDir, installDir, logPath);
            if (exitCode != 0)
                throw new InvalidOperationException(
                    $"后台安装失败（退出码 {exitCode}）。安装日志：{logPath}");

            string installedExe = Path.Combine(installDir, ExeName);
            if (!File.Exists(installedExe))
                throw new InvalidOperationException(
                    $"后台安装已结束，但没有找到 {installedExe}。安装日志：{logPath}");

            StatusText.Text = enableAutoStart ? "正在设置开机自启…" : "正在更新启动项…";
            int startupExit = await RunInstalledHelperAsync(
                installedExe, enableAutoStart ? "--enable-autostart" : "--disable-autostart");
            if (startupExit != 0)
                throw new InvalidOperationException($"设置开机自启失败（退出码 {startupExit}）。");

            string? launchError = null;
            bool launched = false;
            if (launchAfterInstall)
            {
                try
                {
                    Process.Start(new ProcessStartInfo
                    {
                        FileName = installedExe,
                        WorkingDirectory = installDir,
                        UseShellExecute = true,
                    });
                    launched = true;
                }
                catch (Exception ex)
                {
                    launchError = "自动启动失败：" + ex.Message;
                }
            }

            _completed = true;
            Log("Install success dir=" + installDir + " launched=" + launched);
            try { Directory.Delete(payloadDir, recursive: true); } catch { }

            SetupView.Visibility = Visibility.Collapsed;
            DoneView.Visibility = Visibility.Visible;
            DoneDetail.Text =
                $"EasyDock Alpha 已安装到：\n{installDir}\n\n" +
                (enableAutoStart ? "已开启登录后自动启动（后台运行）。" : "开机自启未开启，可在设置页随时打开。") + "\n" +
                (launched ? "EasyDock Alpha 已启动。" : launchError ?? "双击开始菜单中的 EasyDock Alpha 即可启动。");
            StatusText.Text = "";
        }
        catch (Exception ex)
        {
            Log("Install failed: " + ex);
            StatusText.Text = "安装未完成。";
            ShowError(ex.Message);
        }
        finally
        {
            _busy = false;
            InstallProgress.Visibility = Visibility.Collapsed;
            SetControlsEnabled(true);
        }
    }

    private void SetControlsEnabled(bool enabled)
    {
        PathBox.IsEnabled = enabled;
        BrowseButton.IsEnabled = enabled;
        AutoStartCheckBox.IsEnabled = enabled;
        LaunchCheckBox.IsEnabled = enabled;
        InstallButton.IsEnabled = enabled && !_completed;
        CancelButton.IsEnabled = enabled;
        FinishButton.IsEnabled = enabled;
    }

    private bool TryGetInstallPath(out string installDir, out string error)
    {
        installDir = "";
        error = "";
        string raw = (PathBox.Text ?? "").Trim().Trim('"');
        if (raw.Length == 0)
        {
            error = "请填写安装目录。";
            return false;
        }
        string full;
        try { full = Path.GetFullPath(raw); }
        catch (Exception ex)
        {
            error = "安装目录无效：" + ex.Message;
            return false;
        }
        string root = Path.GetPathRoot(full) ?? "";
        if (string.Equals(full.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar),
                root.TrimEnd(Path.DirectorySeparatorChar), StringComparison.OrdinalIgnoreCase))
        {
            error = "请不要直接安装到磁盘根目录，请选择一个文件夹。";
            return false;
        }
        if (File.Exists(full))
        {
            error = "安装路径是一个已存在的文件，请选择文件夹。";
            return false;
        }
        installDir = full.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        return true;
    }

    private static async Task ExtractPayloadAsync(string destination)
    {
        using Stream? source = typeof(MainWindow).Assembly.GetManifestResourceStream(PayloadResourceName);
        if (source == null)
            throw new InvalidOperationException("安装器内没有找到内嵌的安装载荷。");
        await using var output = new FileStream(destination, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        await source.CopyToAsync(output);
    }

    private static async Task<int> RunInnoSilentAsync(string innerExe, string workingDirectory,
        string installDir, string logPath)
    {
        var start = new ProcessStartInfo
        {
            FileName = innerExe,
            WorkingDirectory = workingDirectory,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        start.ArgumentList.Add("/VERYSILENT");
        start.ArgumentList.Add("/SUPPRESSMSGBOXES");
        start.ArgumentList.Add("/NORESTART");
        start.ArgumentList.Add("/LANG=chinesesimplified");
        start.ArgumentList.Add("/DIR=" + installDir);
        start.ArgumentList.Add("/LOG=" + logPath);
        using var process = Process.Start(start) ??
            throw new InvalidOperationException("无法启动后台安装程序。");
        await process.WaitForExitAsync();
        return process.ExitCode;
    }

    private static async Task<int> RunInstalledHelperAsync(string installedExe, string argument)
    {
        var start = new ProcessStartInfo
        {
            FileName = installedExe,
            WorkingDirectory = Path.GetDirectoryName(installedExe) ?? "",
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        start.ArgumentList.Add(argument);
        using var process = Process.Start(start) ??
            throw new InvalidOperationException("无法启动 EasyDock Alpha 辅助命令。");
        await process.WaitForExitAsync();
        return process.ExitCode;
    }

    private static string? ReadPreviousInstallLocation()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(
                @"Software\Microsoft\Windows\CurrentVersion\Uninstall\" + AppId + "_is1", false);
            string? location = key?.GetValue("InstallLocation") as string;
            return string.IsNullOrWhiteSpace(location)
                ? null
                : location.Trim().TrimEnd('\\');
        }
        catch
        {
            return null;
        }
    }

    private static bool IsAutoStartRegistered()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKeyPath, false);
            return !string.IsNullOrWhiteSpace(key?.GetValue(RunValueName) as string);
        }
        catch
        {
            return false;
        }
    }

    private void ShowError(string message)
    {
        ErrorBar.Title = "无法完成安装";
        ErrorBar.Message = message;
        ErrorBar.Severity = InfoBarSeverity.Error;
        ErrorBar.IsOpen = true;
    }

    private static void Log(string message)
    {
        try
        {
            File.AppendAllText(Path.Combine(Path.GetTempPath(), "EasyDockAlphaWinUISetup.log"),
                DateTime.Now.ToString("HH:mm:ss.fff") + " " + message + Environment.NewLine);
        }
        catch { }
    }
}
