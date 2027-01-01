using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;

namespace EasyDock;

public partial class App : Application
{
    public static uint TestCommandMessage { get; private set; }

    public StateStore Store { get; private set; } = null!;
    public DockState State { get; private set; } = null!;
    public ConfigService Config { get; private set; } = null!;
    public ShortcutStore Shortcuts { get; private set; } = null!;
    public DisplayService Displays { get; } = new();
    public IconService IconService { get; private set; } = null!;
    public List<MonitorInfo> Monitors { get; private set; } = new();
    public DockWindow? Dock { get; private set; }
    public SettingsWindow? SettingsWindow { get; private set; }
    public TrayService? Tray { get; private set; }
    public bool HotkeyInstalled { get; private set; }
    public bool RunningLowIntegrity { get; private set; }

    private DispatcherQueue _uiQueue = null!;
    private DispatcherQueueTimer? _saveTimer;
    private DispatcherQueueTimer? _trayRetryTimer;
    private bool _savePending;
    private bool _exiting;
    private bool _cleanedUp;
    private bool _newShortcutWizardOpen;
    private bool _recycleBinEmptyInProgress;
    private bool _displayRefreshQueued;
    private readonly object _logGate = new();

    private string _dataDir = "";
    private readonly List<string> _cliAdds = new();
    private bool _noAutoSummon;
    private bool _openSettingsOnStart;
    private int _startupAction; // installer helper: +1 enable autostart, -1 disable autostart
    private Mutex? _instanceMutex;

    public App()
    {
        Trace("App ctor enter");
        InitializeComponent();
        Trace("App ctor after InitializeComponent");
        UiFrameClock.EnsureRunning();
        UnhandledException += (_, e) => Log("UNHANDLED: " + e.Exception);
        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
            Log("APPDOMAIN UNHANDLED: " + e.ExceptionObject);
        TaskScheduler.UnobservedTaskException += (_, e) =>
            Log("TASK UNOBSERVED: " + e.Exception);
    }

    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        Trace("OnLaunched enter");
        try
        {
            _uiQueue = DispatcherQueue.GetForCurrentThread();
            ParseCommandLine(Environment.GetCommandLineArgs().Skip(1).ToList());
            if (_startupAction != 0)
            {
                try
                {
                    StartupService.SetEnabled(_startupAction > 0);
                    Trace("startupAction=" + _startupAction + " -> " + StartupService.IsEnabled());
                }
                catch (Exception ex)
                {
                    Trace("startupAction failed: " + ex);
                }
                Application.Current.Exit();
                return;
            }
            Trace("Parsed command line, dataDir=" + _dataDir);
            if (string.IsNullOrWhiteSpace(_dataDir))
            {
                _dataDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "EasyDock");
            }
            _dataDir = EnsureWritableDataDir(_dataDir);
            Trace("dataDir resolved=" + _dataDir);
            int launchIntegrity = NativeMethods.GetCurrentProcessIntegrityRid();
            bool retriedMediumLaunch = Environment.GetCommandLineArgs().Skip(1)
                .Any(a => string.Equals(a, "--relaunch-at-medium", StringComparison.OrdinalIgnoreCase));
            if (launchIntegrity > 0x2000 && !retriedMediumLaunch)
            {
                AppendStartupLog(_dataDir,
                    "High-integrity startup (0x" + launchIntegrity.ToString("X") +
                    "): requesting native Medium relaunch using Explorer's token");
                if (TryRelaunchAtMediumIntegrity(out int relaunchedPid, out string relaunchDetail))
                {
                    AppendStartupLog(_dataDir,
                        "High-integrity relaunch created native Medium childPid=" + relaunchedPid +
                        " from pid=" + Environment.ProcessId + "; high-integrity parent exiting (" + relaunchDetail + ")");
                    Application.Current.Exit();
                    return;
                }
                AppendStartupLog(_dataDir,
                    "WARNING: native Medium relaunch failed: " + relaunchDetail +
                    "; falling back to in-process integrity lowering");
            }
            else if (launchIntegrity > 0x2000 && retriedMediumLaunch)
            {
                AppendStartupLog(_dataDir,
                    "WARNING: relaunch flag was present but the process still started at 0x" +
                    launchIntegrity.ToString("X") + "; falling back to in-process integrity lowering");
            }
            bool createdNew = AcquireSingleInstance(_dataDir);
            Trace("AcquireSingleInstance=" + createdNew);
            if (!createdNew)
            {
                Application.Current.Exit();
                return;
            }
            Store = new StateStore(_dataDir);
            Shortcuts = new ShortcutStore(Store.ShortcutsDir);
            Trace("StateStore created; logPath=" + Store.LogPath);
            State = Store.Load();
            Config = new ConfigService();
            try { State.Settings.StartWithWindows = StartupService.IsEnabled(); }
            catch (Exception ex) { Log("Startup registration read failed: " + ex.Message); }
            Trace("State loaded; items=" + State.Items.Count);
            int originalIntegrityRid = NativeMethods.GetCurrentProcessIntegrityRid();
            int integrityRid = originalIntegrityRid;
            int integrityAdjustError = 0;
            bool integrityLowered = false;
            if (integrityRid > 0x2000)
            {
                // Last-resort fallback when the native Medium relaunch failed.
                // Lowering after User32 initialized may not reopen UIPI, so the
                // normal path above launches a fresh process from Explorer's token.
                bool lowered = NativeMethods.TrySetCurrentProcessIntegrityRid(0x2000, out integrityAdjustError);
                int after = NativeMethods.GetCurrentProcessIntegrityRid();
                integrityLowered = lowered && after == 0x2000;
                if (integrityLowered) integrityRid = after;
            }
            RunningLowIntegrity = integrityRid >= 0 && integrityRid < 0x2000;
            Log("=== EasyDock boot ===");
            Trace("Boot log attempted: exists=" + File.Exists(Store.LogPath));
            Log("dataDir=" + Store.DataDir + " autoSummon=" + !_noAutoSummon + " openSettings=" + _openSettingsOnStart);
            Log("configPath=" + Config.ConfigPath + " startWithWindows=" + State.Settings.StartWithWindows);
            Log("processIntegrityRID=0x" + integrityRid.ToString("X") + " lowIntegrity=" + RunningLowIntegrity +
                " originalIntegrityRID=0x" + originalIntegrityRid.ToString("X"));
            if (integrityLowered)
                Log("FALLBACK: process integrity lowered after startup from 0x" + originalIntegrityRid.ToString("X") +
                    " to 0x2000; UIPI drag/drop is not guaranteed in this mode");
            else if (originalIntegrityRid > 0x2000)
                Log("WARNING: could not lower High process integrity; Explorer drag/drop may be blocked. Win32Error=" + integrityAdjustError);
            Log("args: " + string.Join(" ", Environment.GetCommandLineArgs().Skip(1)));
            State.Settings.Clamp();
            AdoptPersistedShortcuts();
            AddCliPaths();
            PruneShortcuts();

            IconService = new IconService(Store.IconCacheDir);
            RefreshMonitors();
            TestCommandMessage = NativeMethods.RegisterWindowMessageW("EasyDock.TestCommand");

            Dock = new DockWindow(this);
            Tray = new TrayService(SummonDock, ShowSettings, OnDisplayChanged, Log);
            if (Tray.Handle == IntPtr.Zero) Log("Tray host unavailable");
            HotkeyInstalled = Tray.RawKeyboardRegistered && !RunningLowIntegrity;
            Log("Right-Ctrl raw keyboard registered=" + Tray.RawKeyboardRegistered + " lowIntegrity=" + RunningLowIntegrity);
            if (RunningLowIntegrity)
            {
                Log("WARNING: Low-integrity process. Background Raw Input and tray icon need Medium integrity; start EasyDock from its installed folder.");
            }
            if (!Tray.IconAdded)
            {
                // Explorer/taskbar can still be initializing right after logon.
                // Retry a few times without blocking startup.
                _trayRetryTimer = _uiQueue.CreateTimer();
                _trayRetryTimer.Interval = TimeSpan.FromSeconds(3);
                _trayRetryTimer.IsRepeating = true;
                _trayRetryTimer.Tick += (_, _) =>
                {
                    Tray?.RetryIcon();
                    if (Tray?.IconAdded == true) _trayRetryTimer?.Stop();
                };
                _trayRetryTimer.Start();
            }

            _saveTimer = _uiQueue.CreateTimer();
            _saveTimer.Interval = TimeSpan.FromMilliseconds(280);
            _saveTimer.IsRepeating = false;
            _saveTimer.Tick += (_, _) =>
            {
                if (_savePending) SaveStateNow();
            };

            ScheduleSave();
            if (HotkeyInstalled)
            {
                Tray?.ShowBalloon("EasyDock 已启动", "双击 Ctrl 唤出 Dock；右键托盘图标打开设置。");
            }
            Log("Startup services ready; scheduling Dock show");

            // Let the XAML tree get its first layout pass before showing/animating.
            _uiQueue.TryEnqueue(DispatcherQueuePriority.Low, () =>
            {
                Trace("Show callback enter");
                Log("Show callback entered");
                if (_exiting) return;
                try
                {
                    if (_noAutoSummon) Dock?.ShowAtBottom();
                    else Dock?.SummonFromStartup();
                    if (_openSettingsOnStart) ShowSettings();
                }
                catch (Exception ex)
                {
                    Log("Dock show/summon failed: " + ex);
                }
            });
        }
        catch (Exception ex)
        {
            Trace("OnLaunched exception: " + ex);
            Log("OnLaunched failed: " + ex);
            throw;
        }
    }

    private static void Trace(string message)
    {
        string? path = Environment.GetEnvironmentVariable("EASYDOCK_TRACE");
        if (string.IsNullOrWhiteSpace(path)) return;
        try { File.AppendAllText(path, DateTime.Now.ToString("HH:mm:ss.fff") + " " + message + Environment.NewLine); }
        catch { }
    }

    private static void AppendStartupLog(string dataDir, string message)
    {
        try
        {
            File.AppendAllText(Path.Combine(dataDir, "easydock.log"),
                DateTime.Now.ToString("HH:mm:ss.fff") + " " + message + "\r\n", Encoding.UTF8);
        }
        catch { }
    }

    private void ParseCommandLine(List<string> args)
    {
        for (int i = 0; i < args.Count; ++i)
        {
            string a = args[i];
            if (a == "--data-dir" && i + 1 < args.Count) _dataDir = args[++i];
            else if (a == "--add" && i + 1 < args.Count) _cliAdds.Add(args[++i]);
            else if (a == "--no-auto-summon") _noAutoSummon = true;
            else if (a == "--startup") _noAutoSummon = true; // registry Run: arrive quietly in the tray/bottom
            else if (a == "--enable-autostart") _startupAction = 1;
            else if (a == "--disable-autostart") _startupAction = -1;
            else if (a == "--open-settings") _openSettingsOnStart = true;
        }
        if (!string.IsNullOrWhiteSpace(_dataDir)) _dataDir = Path.GetFullPath(_dataDir);
    }

    private bool AcquireSingleInstance(string dataDir)
    {
        string hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(dataDir.ToLowerInvariant())))[..16];
        var mutex = new Mutex(true, "Local\\EasyDock." + hash, out bool createdNew);
        if (createdNew)
        {
            _instanceMutex = mutex;
            return true;
        }
        mutex.Dispose();
        // Re-launching the exe while EasyDock is running surfaces the existing Dock.
        IntPtr existing = NativeMethods.FindWindowW("WinUIDesktopWin32WindowClass", "EasyDock");
        if (existing != IntPtr.Zero)
        {
            uint message = NativeMethods.RegisterWindowMessageW("EasyDock.TestCommand");
            _ = NativeMethods.PostMessageW(existing, message, new IntPtr(1), IntPtr.Zero);
        }
        return false;
    }

    /// <summary>
    /// Some restricted/unpackaged launch environments deny writes outside the
    /// application folder even though the folder exists. Probe early and fall
    /// back to a data folder next to the exe instead of failing silently.
    /// </summary>
    private static string EnsureWritableDataDir(string preferred)
    {
        if (TryPrepareWritableDir(preferred)) return preferred;
        string fallback = Path.Combine(AppContext.BaseDirectory, "data");
        if (TryPrepareWritableDir(fallback)) return fallback;
        return preferred;
    }

    private static bool TryPrepareWritableDir(string dir)
    {
        try
        {
            Directory.CreateDirectory(dir);
            Directory.CreateDirectory(Path.Combine(dir, "icon-cache"));
            string probe = Path.Combine(dir, ".write-test-" + Guid.NewGuid().ToString("N"));
            File.WriteAllText(probe, "ok");
            File.Delete(probe);
            return true;
        }
        catch
        {
            return false;
        }
    }

    private static bool IsSupportedDropPath(string path)
    {
        try
        {
            if (Directory.Exists(path)) return true;
            if (!File.Exists(path)) return false;
            string ext = Path.GetExtension(path);
            return ext.Equals(".exe", StringComparison.OrdinalIgnoreCase) || ext.Equals(".lnk", StringComparison.OrdinalIgnoreCase);
        }
        catch { return false; }
    }

    private void AddCliPaths()
    {
        if (_cliAdds.Count == 0) return;
        int added = 0;
        foreach (string raw in _cliAdds)
        {
            string path;
            try { path = Path.GetFullPath(raw); } catch { continue; }
            if (!IsSupportedDropPath(path)) continue;
            if (State.Items.Count >= 32) break;
            if (ShortcutStore.IsShortcutPath(path))
            {
                string? managed = Shortcuts.GetOrCopy(path);
                if (managed == null)
                {
                    Log("CLI shortcut copy failed: " + path);
                    continue;
                }
                path = managed;
            }
            if (State.Items.Any(p => string.Equals(p, path, StringComparison.OrdinalIgnoreCase))) continue;
            State.Items.Add(path);
            ++added;
        }
        Log("CLI add: added=" + added + " rejected=" + (_cliAdds.Count - added));
        if (added > 0) SaveStateNow();
    }

    /// <summary>
    /// Move legacy desktop shortcuts into EasyDock's AppData shortcut store.
    /// The Dock's order and target shortcuts are preserved; only the stored
    /// .lnk path changes to the managed copy.
    /// </summary>
    private void AdoptPersistedShortcuts()
    {
        int copied = 0, failed = 0, duplicate = 0;
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for (int i = 0; i < State.Items.Count;)
        {
            string original = State.Items[i];
            string stored = original;
            if (ShortcutStore.IsShortcutPath(original))
            {
                string? managed = Shortcuts.GetOrCopy(original);
                if (managed == null)
                {
                    ++failed;
                    Log("Shortcut migration failed: " + original);
                }
                else
                {
                    stored = managed;
                    if (!string.Equals(original, stored, StringComparison.OrdinalIgnoreCase)) ++copied;
                }
            }
            if (!seen.Add(stored))
            {
                State.Items.RemoveAt(i);
                ++duplicate;
                continue;
            }
            if (!string.Equals(State.Items[i], stored, StringComparison.Ordinal))
                State.Items[i] = stored;
            ++i;
        }
        if (copied > 0 || failed > 0 || duplicate > 0)
            Log($"Shortcuts stored in AppData: copied={copied} failed={failed} deduped={duplicate}");
        if (copied > 0 || duplicate > 0) SaveStateNow();
    }

    public void PruneShortcuts()
    {
        try
        {
            int removed = Shortcuts.DeleteUnused(State.Items);
            if (removed > 0) Log("Unused AppData shortcut copies removed=" + removed);
        }
        catch (Exception ex)
        {
            Log("Shortcut cleanup failed: " + ex.Message);
        }
    }

    public void Log(string message)
    {
        try
        {
            if (Store == null) return;
            lock (_logGate)
            {
                File.AppendAllText(Store.LogPath,
                    DateTime.Now.ToString("HH:mm:ss.fff") + " " + message + Environment.NewLine, Encoding.UTF8);
            }
        }
        catch { }
    }

    /// <summary>
    /// Re-launch from the native Medium-integrity token of the interactive
    /// Explorer shell. Lowering our own token after WinUI starts is not enough:
    /// User32/UIPI still rejects cross-process drag/drop for a process created
    /// at High integrity (0x3000). Shell.Application.ShellExecute also stays
    /// in the caller's elevated context (verified in a real High-integrity
    /// probe), so duplicate Explorer's primary token and use it to create the
    /// replacement process before any window exists.
    /// </summary>
    private static bool TryRelaunchAtMediumIntegrity(out int childPid, out string diagnostic)
    {
        childPid = 0;
        var notes = new List<string>();
        try
        {
            string? exe = Environment.ProcessPath;
            if (string.IsNullOrWhiteSpace(exe))
            {
                try { exe = Process.GetCurrentProcess().MainModule?.FileName; } catch { }
            }
            if (string.IsNullOrWhiteSpace(exe) || !File.Exists(exe))
            {
                diagnostic = "cannot resolve executable path";
                return false;
            }

            var args = Environment.GetCommandLineArgs().Skip(1).ToList();
            args.Add("--relaunch-at-medium");
            string commandLine = QuoteWindowsArgument(exe) + " " + string.Join(" ", args.Select(QuoteWindowsArgument));
            string workDir = Path.GetDirectoryName(exe) ?? AppContext.BaseDirectory;
            int currentSession = Process.GetCurrentProcess().SessionId;

            var candidates = new List<int>();
            IntPtr shellWindow = NativeMethods.GetShellWindow();
            if (shellWindow != IntPtr.Zero)
            {
                _ = NativeMethods.GetWindowThreadProcessId(shellWindow, out uint shellPid);
                if (shellPid != 0)
                {
                    candidates.Add((int)shellPid);
                    notes.Add("shellWindow=0x" + shellWindow.ToInt64().ToString("X") + " shellPid=" + shellPid);
                }
            }
            foreach (Process explorer in Process.GetProcessesByName("explorer"))
            {
                try
                {
                    if (explorer.SessionId == currentSession) candidates.Add(explorer.Id);
                }
                catch { }
                finally { explorer.Dispose(); }
            }
            notes.Add("session=" + currentSession + " explorers=[" + string.Join(",", candidates.Distinct()) + "]");

            bool privilegeEnabled = NativeMethods.TryEnablePrivilege("SeImpersonatePrivilege", out int privilegeError);
            if (!privilegeEnabled) notes.Add("SeImpersonatePrivilege error=" + privilegeError);

            foreach (int pid in candidates.Distinct())
            {
                if (pid == Environment.ProcessId) continue;
                IntPtr process = NativeMethods.OpenProcess(NativeMethods.PROCESS_QUERY_LIMITED_INFORMATION, false, (uint)pid);
                if (process == IntPtr.Zero)
                {
                    notes.Add("OpenProcess(" + pid + ") error=" + Marshal.GetLastWin32Error());
                    continue;
                }
                IntPtr token = IntPtr.Zero;
                IntPtr duplicated = IntPtr.Zero;
                try
                {
                    if (!NativeMethods.OpenProcessToken(process,
                            NativeMethods.TOKEN_QUERY | NativeMethods.TOKEN_DUPLICATE | NativeMethods.TOKEN_ASSIGN_PRIMARY,
                            out token))
                    {
                        notes.Add("OpenProcessToken(" + pid + ") error=" + Marshal.GetLastWin32Error());
                        continue;
                    }
                    int tokenRid = NativeMethods.GetTokenIntegrityRid(token);
                    notes.Add("explorer pid=" + pid + " tokenRid=0x" + tokenRid.ToString("X"));
                    if (tokenRid != 0x2000) continue;

                    if (!NativeMethods.DuplicateTokenEx(token, NativeMethods.MAXIMUM_ALLOWED, IntPtr.Zero,
                            NativeMethods.SecurityImpersonation, NativeMethods.TokenPrimary, out duplicated))
                    {
                        notes.Add("DuplicateTokenEx(" + pid + ") error=" + Marshal.GetLastWin32Error());
                        continue;
                    }
                    var startup = new NativeMethods.STARTUPINFO { cb = Marshal.SizeOf<NativeMethods.STARTUPINFO>() };
                    if (!NativeMethods.CreateProcessWithTokenW(duplicated, NativeMethods.LOGON_WITH_PROFILE,
                            exe, new StringBuilder(commandLine, 32768), NativeMethods.CREATE_UNICODE_ENVIRONMENT,
                            IntPtr.Zero, workDir, ref startup, out NativeMethods.PROCESS_INFORMATION child))
                    {
                        notes.Add("CreateProcessWithTokenW(" + pid + ") error=" + Marshal.GetLastWin32Error());
                        continue;
                    }

                    childPid = child.dwProcessId;
                    _ = NativeMethods.CloseHandle(child.hThread);
                    _ = NativeMethods.CloseHandle(child.hProcess);
                    notes.Add("created childPid=" + childPid + " via explorer pid=" + pid);
                    diagnostic = string.Join("; ", notes);
                    return true;
                }
                finally
                {
                    if (duplicated != IntPtr.Zero) _ = NativeMethods.CloseHandle(duplicated);
                    if (token != IntPtr.Zero) _ = NativeMethods.CloseHandle(token);
                    _ = NativeMethods.CloseHandle(process);
                }
            }
            diagnostic = string.Join("; ", notes);
            return false;
        }
        catch (Exception ex)
        {
            notes.Add(ex.GetType().Name + ": " + ex.Message);
            diagnostic = string.Join("; ", notes);
            return false;
        }
    }

    private static string QuoteWindowsArgument(string arg)
    {
        if (arg.Length == 0) return "\"\"";
        if (!arg.Any(char.IsWhiteSpace) && !arg.Contains('"')) return arg;
        var result = new StringBuilder();
        result.Append('"');
        int backslashes = 0;
        foreach (char c in arg)
        {
            if (c == '\\')
            {
                ++backslashes;
                continue;
            }
            if (c == '"')
            {
                result.Append('\\', backslashes * 2 + 1);
                result.Append('"');
                backslashes = 0;
                continue;
            }
            if (backslashes > 0)
            {
                result.Append('\\', backslashes);
                backslashes = 0;
            }
            result.Append(c);
        }
        if (backslashes > 0) result.Append('\\', backslashes * 2);
        result.Append('"');
        return result.ToString();
    }

    // ---------------------------------------------------------------------
    // Monitors & settings
    // ---------------------------------------------------------------------

    public MonitorInfo GetSelectedMonitor() => Displays.SelectMonitor(Monitors, State.Settings.MonitorDevice);

    private void RefreshMonitors()
    {
        Monitors = Displays.EnumerateMonitors();
        var settings = State.Settings;
        if (Monitors.Count > 0 &&
            !Monitors.Any(m => string.Equals(m.DeviceName, settings.MonitorDevice, StringComparison.OrdinalIgnoreCase)))
        {
            settings.MonitorDevice = (Monitors.FirstOrDefault(m => m.IsPrimary) ?? Monitors[0]).DeviceName;
        }
        Log("Monitors(" + Monitors.Count + "): " + string.Join(" || ", Monitors.Select(m => m.Label)));
        Log("Selected monitor: " + GetSelectedMonitor().Label);
    }

    private void OnDisplayChanged()
    {
        if (_exiting) return;
        if (_displayRefreshQueued) return;
        _displayRefreshQueued = true;
        _uiQueue.TryEnqueue(DispatcherQueuePriority.Low, () =>
        {
            _displayRefreshQueued = false;
            if (_exiting) return;
            Log("Display/settings broadcast received");
            RefreshMonitors();
            Dock?.OnDisplaysChanged();
            SettingsWindow?.RefreshMonitors();
            SaveStateNow();
        });
    }

    public void ApplySettings()
    {
        State.Settings.Clamp();
        Dock?.OnSettingsChanged();
        // Settings are tiny; write synchronously so a quick close / crash / power
        // loss right after a slider drag cannot lose the change.
        SaveStateNow();
    }

    public void ScheduleSave()
    {
        if (_exiting || Store == null) return;
        _savePending = true;
        if (_saveTimer == null) return;
        _saveTimer.Stop();
        _saveTimer.Start();
    }

    public void SaveStateNow()
    {
        _savePending = false;
        try
        {
            Store.Save(State);
        }
        catch (Exception ex)
        {
            Log("SaveState failed: " + ex.Message);
        }
    }

    // ---------------------------------------------------------------------
    // AppData config import/export, startup registration, clear-all reset
    // ---------------------------------------------------------------------

    public bool TrySetStartWithWindows(bool enabled, out string message)
    {
        try
        {
            StartupService.SetEnabled(enabled);
            bool actual = StartupService.IsEnabled();
            State.Settings.StartWithWindows = actual;
            SaveStateNow();
            string command = StartupService.GetCommand() ?? "(none)";
            Log("Start with Windows requested=" + enabled + " actual=" + actual + " command=" + command);
            if (actual != enabled)
            {
                message = $"未能确认开机自启状态：注册表实际为{(actual ? "开启" : "关闭")}。";
                return false;
            }
            message = enabled
                ? "已开启开机自启：登录 Windows 后在后台启动 EasyDock 并显示底部 Dock。"
                : "已关闭开机自启。";
            return true;
        }
        catch (Exception ex)
        {
            State.Settings.StartWithWindows = StartupService.IsEnabled();
            SaveStateNow();
            Log("Start with Windows failed: " + ex.Message);
            message = "设置开机自启失败：" + ex.Message;
            return false;
        }
    }

    public bool TryExportConfig(out string message)
    {
        try
        {
            string path = Config.Export(State);
            Log("Config exported: " + path + " items=" + State.Items.Count +
                " startWithWindows=" + State.Settings.StartWithWindows);
            message = $"已导出全部设置和 {State.Items.Count} 个图标。";
            return true;
        }
        catch (Exception ex)
        {
            Log("Config export failed: " + ex.Message);
            message = "导出配置失败：" + ex.Message;
            return false;
        }
    }

    public bool TryImportConfig(out string message)
    {
        try
        {
            DockState imported = Config.Import();
            StartupService.SetEnabled(imported.Settings.StartWithWindows);
            imported.Settings.StartWithWindows = StartupService.IsEnabled();
            State = imported;
            RefreshMonitors();
            State.Settings.Clamp();
            AdoptPersistedShortcuts();
            PruneShortcuts();
            Dock?.ReloadFromState();
            SettingsWindow?.ReloadFromState();
            SaveStateNow();
            Log("Config imported: " + Config.ConfigPath + " items=" + State.Items.Count +
                " startWithWindows=" + State.Settings.StartWithWindows);
            message = $"已导入配置：{State.Items.Count} 个图标和全部设置。";
            return true;
        }
        catch (Exception ex)
        {
            Log("Config import failed: " + ex.Message);
            message = "导入配置失败：" + ex.Message;
            return false;
        }
    }

    public bool TryResetAllData(out string message)
    {
        try
        {
            StartupService.SetEnabled(false);
            var primary = Monitors.FirstOrDefault(m => m.IsPrimary) ?? Monitors.FirstOrDefault();
            var fresh = new DockState();
            fresh.Settings.MonitorDevice = primary?.DeviceName ?? State.Settings.MonitorDevice;
            fresh.Settings.Clamp();
            State = fresh;
            PruneShortcuts();
            // Drop old images first so their files are no longer held by the UI.
            Dock?.ReloadFromState();
            Config.Delete();
            ClearIconCacheFiles();
            try { File.Delete(Store.StatePath + ".corrupt"); } catch { }
            try { File.Delete(Store.StatePath + ".tmp"); } catch { }
            SettingsWindow?.ReloadFromState();
            SaveStateNow();
            Log("All data cleared and defaults restored; config deleted=" + !Config.Exists);
            message = "已还原默认设置，并清空所有图标、图标缓存、AppData 快捷方式副本和配置文件。";
            return true;
        }
        catch (Exception ex)
        {
            Log("Clear all data failed: " + ex.Message);
            message = "还原默认设置失败：" + ex.Message;
            return false;
        }
    }

    private void ClearIconCacheFiles()
    {
        try
        {
            if (!Directory.Exists(Store.IconCacheDir)) return;
            int failed = 0;
            foreach (string file in Directory.EnumerateFiles(Store.IconCacheDir))
            {
                try { File.Delete(file); }
                catch { ++failed; }
            }
            foreach (string dir in Directory.EnumerateDirectories(Store.IconCacheDir))
            {
                try { Directory.Delete(dir, recursive: true); }
                catch { ++failed; }
            }
            if (failed > 0) Log("Icon cache clear: " + failed + " entries could not be deleted");
        }
        catch (Exception ex)
        {
            Log("Icon cache clear failed: " + ex.Message);
        }
    }

    public void OpenConfigFolder()
    {
        // The settings button raises this from a XAML event. Shell calls also
        // need the same worker hand-off as app launches so Explorer can never
        // re-enter WinUI while the button handler is still on the stack.
        _ = Task.Run(() =>
        {
            try
            {
                Config.EnsureDirectory();
                var psi = new ProcessStartInfo
                {
                    FileName = "explorer.exe",
                    Arguments = "\"" + Config.ConfigDir + "\"",
                    UseShellExecute = true,
                };
                using Process? process = Process.Start(psi);
                Log("Opened config folder: " + Config.ConfigDir);
            }
            catch (Exception ex)
            {
                Log("Open config folder failed: " + ex.Message);
            }
        });
    }

    // ---------------------------------------------------------------------
    // Summon, settings, tray callbacks
    // ---------------------------------------------------------------------

    public void SummonDock()
    {
        Log("Summon requested");
        Dock?.SummonDock();
    }

    public void ShowSettings()
    {
        if (_exiting) return;
        try
        {
            if (SettingsWindow != null)
            {
                SettingsWindow.Activate();
                var handle = WinRT.Interop.WindowNative.GetWindowHandle(SettingsWindow);
                _ = NativeMethods.SetForegroundWindow(handle);
                return;
            }
            Log("Opening SettingsWindow");
            SettingsWindow = new SettingsWindow(this);
            SettingsWindow.Activate();
        }
        catch (Exception ex)
        {
            Log("ShowSettings failed: " + ex);
            SettingsWindow = null;
        }
    }

    public void OnSettingsClosed(SettingsWindow window)
    {
        if (ReferenceEquals(SettingsWindow, window)) SettingsWindow = null;
        Log("SettingsWindow closed");
        SaveStateNow();
    }

    public void OnDockClosed()
    {
        Log("DockWindow closed");
        if (_exiting) return;
        _exiting = true;
        Cleanup();
        Application.Current.Exit();
    }

    // ---------------------------------------------------------------------
    // Launch & test hooks
    // ---------------------------------------------------------------------

    public void LaunchPath(string path)
    {
        // NEVER call ShellExecute from a XAML callback. App launches finish
        // inside StepSpringFrame (a CompositionTarget.Rendering handler), and
        // ShellExecuteExW can pump window messages while it resolves a .lnk or
        // starts an app. Re-entering WinUI during its rendering callback made
        // Microsoft.UI.Xaml fail-fast with E_UNEXPECTED (0x8000FFFF). Hand the
        // full shell launch to a worker so the UI thread never waits for,
        // pumps messages for, or re-enters XAML around ShellExecute.
        try
        {
            _ = Task.Run(() => LaunchPathCore(path));
        }
        catch (Exception ex)
        {
            Log("Launch scheduling failed: " + path + " :: " + ex.Message);
        }
    }

    private void LaunchPathCore(string path)
    {
        try
        {
            if (!File.Exists(path) && !Directory.Exists(path))
            {
                Log("Launch skipped, missing: " + path);
                return;
            }
            var psi = new ProcessStartInfo
            {
                FileName = path,
                UseShellExecute = true,
            };
            using Process? process = Process.Start(psi);
            Log("Launched: " + path);
        }
        catch (Exception ex)
        {
            Log("Launch failed: " + path + " :: " + ex.Message);
        }
    }

    // ---------------------------------------------------------------------
    // Dock "添加" menu: built-in shell locations and Windows New Shortcut
    // ---------------------------------------------------------------------

    public void AddBuiltInDockItem(DockShellFolder folder)
    {
        if (_exiting) return;
        string label = ShellShortcutService.BuiltInDisplayName(folder);
        if (State.Items.Count >= 32)
        {
            Log("Dock add skipped, limit reached: " + label);
            Tray?.ShowBalloon("Dock 已满", "最多可以放 32 个图标，请先移除一个再添加。");
            return;
        }

        string lnkPath = Path.Combine(Store.ShortcutsDir, ShellShortcutService.BuiltInFileName(folder));
        if (State.Items.Any(p => string.Equals(p, lnkPath, StringComparison.OrdinalIgnoreCase)))
        {
            Log("Dock add skipped, already present: " + label);
            return;
        }
        if (!ShellShortcutService.TryCreateBuiltInShortcut(lnkPath, folder, out string error))
        {
            Log("Built-in shortcut creation failed: " + label + " :: " + error);
            Tray?.ShowBalloon("EasyDock", "无法添加" + label + "：" + error);
            return;
        }

        int added = Dock?.AddDroppedPaths(new[] { lnkPath }) ?? 0;
        Log("Built-in Dock item added: " + label + " path=" + lnkPath + " added=" + added);
    }

    public void BeginNewShortcutFromShell()
    {
        if (_exiting || _newShortcutWizardOpen) return;
        if (State.Items.Count >= 32)
        {
            Log("New shortcut wizard skipped, limit reached");
            Tray?.ShowBalloon("Dock 已满", "最多可以放 32 个图标，请先移除一个再添加。");
            return;
        }

        _newShortcutWizardOpen = true;
        string shortcutsDir = Store.ShortcutsDir;
        Log("New shortcut wizard requested");
        _ = Task.Run(() =>
        {
            string? created = null;
            string? error = null;
            try
            {
                created = ShellShortcutService.CreateNewShortcutInCache(shortcutsDir, out error);
            }
            catch (Exception ex)
            {
                error = ex.Message;
            }
            _ = _uiQueue.TryEnqueue(() => FinishNewShortcutWizard(created, error));
        });
    }

    private void FinishNewShortcutWizard(string? createdPath, string? error)
    {
        _newShortcutWizardOpen = false;
        if (_exiting) return;
        if (!string.IsNullOrEmpty(error))
        {
            Log("New shortcut wizard failed: " + error);
            Tray?.ShowBalloon("EasyDock", "新建快捷方式失败：" + error);
            return;
        }
        if (string.IsNullOrEmpty(createdPath))
        {
            Log("New shortcut wizard cancelled");
            return;
        }

        int added = Dock?.AddDroppedPaths(new[] { createdPath }) ?? 0;
        Log("New shortcut created: path=" + createdPath + " added=" + added);
        if (added == 0 && State.Items.Any(p => string.Equals(p, createdPath, StringComparison.OrdinalIgnoreCase)))
        {
            // The wizard replaced a shortcut that was already on the Dock.
            Dock?.ReloadFromState();
            Tray?.ShowBalloon("EasyDock", "已更新 Dock 中已有的快捷方式。");
        }
        else if (added == 0)
        {
            // Dock filled up while the wizard was open. Do not leave an
            // unreferenced file behind in the managed shortcut cache.
            try { if (File.Exists(createdPath)) File.Delete(createdPath); } catch { }
            Log("New shortcut not added; cache file removed: " + createdPath);
            Tray?.ShowBalloon("EasyDock", "未能加入 Dock：已达到 32 项上限。");
        }
    }

    // ---------------------------------------------------------------------
    // Extra context-menu actions for the built-in shell locations
    // ---------------------------------------------------------------------

    public void OpenComputerManagement()
    {
        string launcher = Path.Combine(Environment.SystemDirectory, "CompMgmtLauncher.exe");
        StartShellAction(launcher, "Computer Management", "计算机管理");
    }

    public void OpenThisPcProperties()
    {
        // Windows 11's This PC > Properties verb opens Settings' About page.
        StartShellAction("ms-settings:about", "This PC properties", "系统属性");
    }

    private void StartShellAction(string fileName, string description, string localizedDescription)
    {
        if (_exiting) return;
        Log("Opening " + description);
        _ = Task.Run(() =>
        {
            try
            {
                using Process? process = Process.Start(new ProcessStartInfo
                {
                    FileName = fileName,
                    UseShellExecute = true,
                });
                Log("Opened " + description);
            }
            catch (Exception ex)
            {
                Log("Open " + description + " failed: " + ex.Message);
                _ = _uiQueue.TryEnqueue(() =>
                    Tray?.ShowBalloon("EasyDock", "无法打开" + localizedDescription + "：" + ex.Message));
            }
        });
    }

    public void EmptyRecycleBin()
    {
        if (_exiting || _recycleBinEmptyInProgress) return;
        _recycleBinEmptyInProgress = true;
        Log("Empty Recycle Bin requested");
        _ = Task.Run(() =>
        {
            int hr;
            long itemsBefore = QueryRecycleBinItemCount();
            long itemsAfter = itemsBefore;
            try
            {
                // Zero flags preserve the native confirmation/progress UI.
                hr = NativeMethods.SHEmptyRecycleBinW(IntPtr.Zero, null, 0);
                if (hr == 0) itemsAfter = QueryRecycleBinItemCount();
            }
            catch (Exception ex)
            {
                hr = Marshal.GetHRForException(ex);
            }
            _ = _uiQueue.TryEnqueue(() => FinishEmptyRecycleBin(hr, itemsBefore, itemsAfter));
        });
    }

    private static long QueryRecycleBinItemCount()
    {
        try
        {
            var info = new NativeMethods.SHQUERYRBINFO
            {
                cbSize = (uint)Marshal.SizeOf<NativeMethods.SHQUERYRBINFO>(),
            };
            return NativeMethods.SHQueryRecycleBinW(null, ref info) == 0 ? info.i64NumItems : -1;
        }
        catch
        {
            return -1;
        }
    }

    private void FinishEmptyRecycleBin(int hr, long itemsBefore, long itemsAfter)
    {
        _recycleBinEmptyInProgress = false;
        if (_exiting) return;
        Log("Empty Recycle Bin result=0x" + hr.ToString("X8") +
            " items=" + itemsBefore + "->" + itemsAfter);
        if (hr != 0) return; // the native call failed
        // SHEmptyRecycleBin returns S_OK even when the user chooses No, so
        // compare the item count instead of treating every S_OK as emptied.
        if (itemsBefore > 0 && itemsAfter > 0)
        {
            Log("Recycle Bin unchanged; clear was cancelled or items remained");
            return;
        }
        if (itemsAfter < 0) return;

        string lnkPath = Path.Combine(Store.ShortcutsDir,
            ShellShortcutService.BuiltInFileName(DockShellFolder.RecycleBin));
        if (!State.Items.Any(p => string.Equals(p, lnkPath, StringComparison.OrdinalIgnoreCase))) return;
        // The shell icon changes from full to empty. Drop the cached copy and
        // rebuild so the Dock shows the current state immediately.
        IconService.Invalidate(lnkPath);
        Dock?.ReloadFromState();
        Log("Recycle Bin icon refreshed");
    }

    public void HandleTestCommand(int command, long lParam)
    {
        Log("TestCommand " + command + " lParam=" + lParam);
        switch (command)
        {
            case 1:
                Dock?.SummonDock();
                break;
            case 2:
                Dock?.SendToBottom(animate: true);
                break;
            case 3:
                ShowSettings();
                break;
            case 4:
                int from = (int)(lParam & 0xFFFF);
                int to = (int)((lParam >> 16) & 0xFFFF);
                Dock?.ReorderItems(from, to);
                break;
            case 5:
                SaveStateNow();
                break;
            case 6:
                Log("STATE items=" + State.Items.Count + " monitor=" + State.Settings.MonitorDevice +
                    " pos=" + State.Settings.PositionX + "," + State.Settings.PositionY +
                    " radius=" + State.Settings.CornerRadius +
                    " blurMode=" + State.Settings.BlurMode +
                    " blurPercent=" + State.Settings.BackgroundBlurPercent);
                break;
            case 7:
                Dock?.TestSetHover((int)(lParam & 0xFFFF));
                break;
            case 8:
                Dock?.TestSetHover(-1);
                break;
            case 9:
                Dock?.TestLaunch((int)(lParam & 0xFFFF));
                break;
            case 10:
                Log("SPRING " + Dock?.GetSpringDebug());
                break;
            case 11:
                Dock?.TestSimulateDeactivation();
                break;
            case 12:
                Log("DOUBLE-CTRL SELF-TEST: " + (RunDoubleCtrlDetectorSelfTest() ? "PASS" : "FAIL"));
                break;
            case 13:
                Log("RAWKEY registered=" + Tray?.RawKeyboardRegistered + " events=" + Tray?.RawKeyEventCount +
                    " last=" + Tray?.RawLastKeyInfo + " lowIntegrity=" + RunningLowIntegrity);
                break;
            case 14:
                Dock?.TestStartClick((int)(lParam & 0xFFFF));
                break;
            case 15:
                Log("CLICK " + Dock?.GetClickDebug());
                break;
            case 16:
                Log("LAYOUT " + Dock?.GetLayoutDebug());
                break;
            case 17:
                _ = TryExportConfig(out string exportMessage);
                Log("CONFIG export result=" + exportMessage);
                break;
            case 18:
                _ = TryImportConfig(out string importMessage);
                Log("CONFIG import result=" + importMessage);
                break;
            case 19:
                _ = TryResetAllData(out string resetMessage);
                Log("CONFIG reset result=" + resetMessage);
                break;
            case 20:
                Log("CONFIG path=" + Config.ConfigPath + " exists=" + Config.Exists +
                    " startWithWindows=" + State.Settings.StartWithWindows +
                    " registry=" + StartupService.IsEnabled() +
                    " command=" + (StartupService.GetCommand() ?? "(none)"));
                break;
            case 21:
                _ = TrySetStartWithWindows(!State.Settings.StartWithWindows, out string startupMessage);
                Log("CONFIG startup result=" + startupMessage);
                break;
            case 22:
                Dock?.TestStartClickLaunch((int)(lParam & 0xFFFF));
                break;
            case 23:
                AddBuiltInDockItem(DockShellFolder.ThisPc);
                break;
            case 24:
                AddBuiltInDockItem(DockShellFolder.RecycleBin);
                break;
            case 25:
                BeginNewShortcutFromShell();
                break;
            case 26:
                Dock?.TestShowDockContextMenu((int)(lParam & 0xFFFF));
                break;
            case 27:
                Log("BLUR " + Dock?.GetBackdropBlurDebug());
                break;
            case 28:
                Dock?.TestRevealBackdropForCapture();
                break;
            case 29:
                Dock?.TestResumeBackdropBlur();
                break;
        }
    }

    private static bool RunDoubleCtrlDetectorSelfTest()
    {
        static bool TapRight(DoubleCtrlDetector d)
        {
            _ = d.OnKey(NativeMethods.VK_RCONTROL, true);
            return d.OnKey(NativeMethods.VK_RCONTROL, false);
        }
        static bool TapLeft(DoubleCtrlDetector d)
        {
            _ = d.OnKey(NativeMethods.VK_LCONTROL, true);
            return d.OnKey(NativeMethods.VK_LCONTROL, false);
        }
        var d = new DoubleCtrlDetector { IntervalMs = 500 };
        if (TapRight(d)) return false;      // first clean right-Ctrl tap: no trigger
        if (!TapRight(d)) return false;     // second clean right-Ctrl tap: trigger
        if (TapLeft(d)) return false;       // left Ctrl double-tap must not trigger
        if (TapLeft(d)) return false;
        // Right Ctrl + key must not count as a bare Ctrl tap.
        _ = d.OnKey(NativeMethods.VK_RCONTROL, true);
        _ = d.OnKey(0x43, true);           // C
        _ = d.OnKey(0x43, false);
        if (d.OnKey(NativeMethods.VK_RCONTROL, false)) return false;
        if (TapRight(d)) return false;
        if (!TapRight(d)) return false;
        // Right Ctrl while left Ctrl is held is a chord, not a clean right-Ctrl tap.
        var chord = new DoubleCtrlDetector { IntervalMs = 500 };
        _ = chord.OnKey(NativeMethods.VK_LCONTROL, true);
        if (TapRight(chord)) return false;
        if (TapRight(chord)) return false;
        _ = chord.OnKey(NativeMethods.VK_LCONTROL, false);
        // Another key between the two right-Ctrl taps cancels the sequence.
        if (TapRight(d)) return false;
        _ = d.OnKey(0x41, true);           // A
        _ = d.OnKey(0x41, false);
        if (TapRight(d)) return false;
        if (!TapRight(d)) return false;
        return true;
    }

    public void ExitApplication()
    {
        if (_exiting) return;
        _exiting = true;
        Log("Exit requested");
        Cleanup();
        try { SettingsWindow?.Close(); } catch { }
        try { Dock?.Close(); } catch { }
        Application.Current.Exit();
    }

    private void Cleanup()
    {
        if (_cleanedUp) return;
        _cleanedUp = true;
        try { _saveTimer?.Stop(); } catch { }
        try { _trayRetryTimer?.Stop(); } catch { }
        SaveStateNow();
        try { Tray?.Dispose(); } catch { }
        try { _instanceMutex?.ReleaseMutex(); _instanceMutex?.Dispose(); _instanceMutex = null; } catch { }
        Log("Cleanup done");
    }
}
