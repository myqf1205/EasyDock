using System.Runtime.InteropServices;

namespace EasyDockAlpha;

/// <summary>
/// Win32 shell plumbing only: a hidden top-level message window and the notification
/// area icon. All visible menus/pages are WinUI 3 (right-click opens SettingsWindow).
/// </summary>
public sealed class TrayService : IDisposable
{
    private const string HostClass = "EasyDockAlphaTrayHost";
    private readonly Action _onSummon;
    private readonly Action _onSettings;
    private readonly Action _onDisplayChanged;
    private readonly Action<string> _log;
    private readonly NativeMethods.WndProcDelegate _wndProc;
    private readonly uint _taskbarCreated;
    private readonly IntPtr _instance;
    private readonly DoubleCtrlDetector _rawDetector = new();
    private IntPtr _hwnd;
    private string? _registeredClass;
    private NativeMethods.NOTIFYICONDATA _nid;
    private bool _iconAdded;
    private bool _disposed;
    private long _rawKeyEventCount;
    private volatile string _rawLastKeyInfo = "";

    public IntPtr Handle => _hwnd;
    public bool IconAdded => _iconAdded;
    public bool RawKeyboardRegistered { get; private set; }
    public long RawKeyEventCount => Interlocked.Read(ref _rawKeyEventCount);
    public string RawLastKeyInfo => _rawLastKeyInfo;

    public void RetryIcon()
    {
        if (_disposed || _iconAdded) return;
        AddIcon();
    }

    public TrayService(Action onSummon, Action onSettings, Action onDisplayChanged, Action<string> log)
    {
        _onSummon = onSummon;
        _onSettings = onSettings;
        _onDisplayChanged = onDisplayChanged;
        _log = log;
        _wndProc = WndProc;
        _instance = NativeMethods.GetModuleHandleW(null);
        _taskbarCreated = NativeMethods.RegisterWindowMessageW("TaskbarCreated");
        CreateHostWindow();
        if (_hwnd != IntPtr.Zero) RegisterRawKeyboard();
    }

    private void RegisterRawKeyboard()
    {
        try
        {
            var device = new NativeMethods.RAWINPUTDEVICE
            {
                usUsagePage = 0x01, // generic desktop
                usUsage = 0x06,     // keyboard
                dwFlags = NativeMethods.RIDEV_INPUTSINK,
                hwndTarget = _hwnd,
            };
            RawKeyboardRegistered = NativeMethods.RegisterRawInputDevices(new[] { device }, 1,
                (uint)Marshal.SizeOf<NativeMethods.RAWINPUTDEVICE>());
            _log($"Raw keyboard registration={RawKeyboardRegistered} size={Marshal.SizeOf<NativeMethods.RAWINPUTDEVICE>()} error={Marshal.GetLastWin32Error()}");
        }
        catch (Exception ex)
        {
            RawKeyboardRegistered = false;
            _log("Raw keyboard registration error: " + ex.Message);
        }
    }

    private void HandleRawInput(IntPtr hRawInput)
    {
        try
        {
            uint headerSize = (uint)Marshal.SizeOf<NativeMethods.RAWINPUTHEADER>();
            uint size = 0;
            _ = NativeMethods.GetRawInputData(hRawInput, NativeMethods.RID_INPUT, IntPtr.Zero, ref size, headerSize);
            if (size == 0 || size > 4096) return;
            byte[] buffer = new byte[size];
            GCHandle pinned = GCHandle.Alloc(buffer, GCHandleType.Pinned);
            try
            {
                IntPtr data = pinned.AddrOfPinnedObject();
                uint got = NativeMethods.GetRawInputData(hRawInput, NativeMethods.RID_INPUT, data, ref size, headerSize);
                if (got == uint.MaxValue || got < headerSize + 16) return;
                var header = Marshal.PtrToStructure<NativeMethods.RAWINPUTHEADER>(data);
                if (header.dwType != 1) return; // RIM_TYPEKEYBOARD
                var kb = Marshal.PtrToStructure<NativeMethods.RAWKEYBOARD>(IntPtr.Add(data, (int)headerSize));
                bool isUp = (kb.Flags & 1) != 0; // RI_KEY_BREAK
                bool isDown = !isUp;
                // Raw Input often reports both Ctrl keys as generic VK_CONTROL.
                // RI_KEY_E0 (0x2) is set for the extended/right Ctrl key.
                int vk = kb.VKey;
                if (vk == NativeMethods.VK_CONTROL)
                {
                    vk = (kb.Flags & 0x0002) != 0 ? NativeMethods.VK_RCONTROL : NativeMethods.VK_LCONTROL;
                }
                Interlocked.Increment(ref _rawKeyEventCount);
                string info = $"vk=0x{kb.VKey:X2}->0x{vk:X2} make=0x{kb.MakeCode:X2} flags=0x{kb.Flags:X4} {(isUp ? "up" : "down")}";
                _rawLastKeyInfo = info;
                if (!_disposed && _rawDetector.OnKey(vk, isDown))
                {
                    _rawLastKeyInfo = "TRIGGER " + info;
                    _onSummon();
                }
            }
            finally
            {
                pinned.Free();
            }
        }
        catch (Exception ex)
        {
            _log("Raw input handling error: " + ex.Message);
        }
    }

    private void CreateHostWindow()
    {
        string className = HostClass + "." + Guid.NewGuid().ToString("N")[..8];
        var wc = new NativeMethods.WNDCLASSEX
        {
            cbSize = (uint)Marshal.SizeOf<NativeMethods.WNDCLASSEX>(),
            lpfnWndProc = _wndProc,
            hInstance = _instance,
            lpszClassName = className,
        };
        if (NativeMethods.RegisterClassExW(ref wc) == 0)
        {
            _log("Tray host RegisterClassExW failed: " + Marshal.GetLastWin32Error());
            return;
        }
        _registeredClass = className;
        // A never-shown WS_OVERLAPPEDWINDOW top-level window is the most compatible
        // host for Shell_NotifyIcon and also receives TaskbarCreated broadcasts.
        _hwnd = NativeMethods.CreateWindowExW(0, className, "EasyDockAlphaTrayHost", 0x00CF0000,
            0, 0, 1, 1, IntPtr.Zero, IntPtr.Zero, _instance, IntPtr.Zero);
        if (_hwnd == IntPtr.Zero)
        {
            _log("Tray host CreateWindowExW failed: " + Marshal.GetLastWin32Error());
            return;
        }
        _nid = new NativeMethods.NOTIFYICONDATA
        {
            cbSize = (uint)Marshal.SizeOf<NativeMethods.NOTIFYICONDATA>(),
            hWnd = _hwnd,
            uID = 1,
            uFlags = NativeMethods.NIF_MESSAGE | NativeMethods.NIF_ICON | NativeMethods.NIF_TIP,
            uCallbackMessage = NativeMethods.WM_TRAYCALLBACK,
            hIcon = NativeMethods.LoadIconW(IntPtr.Zero, (IntPtr)32512),
            szTip = "EasyDock Alpha · 单击唤出 · 右键设置",
            szInfo = "",
            szInfoTitle = "",
        };
        _log($"Tray host hwnd=0x{_hwnd.ToInt64():X} notifySize={Marshal.SizeOf<NativeMethods.NOTIFYICONDATA>()} icon=0x{_nid.hIcon.ToInt64():X}");
        AddIcon();
    }

    private void AddIcon()
    {
        if (_hwnd == IntPtr.Zero) return;
        _nid.uFlags = NativeMethods.NIF_MESSAGE | NativeMethods.NIF_ICON | NativeMethods.NIF_TIP;
        _iconAdded = NativeMethods.Shell_NotifyIconW(NativeMethods.NIM_ADD, ref _nid);
        if (!_iconAdded)
        {
            // Explorer may still be starting after logon; retry once shortly later.
            _log($"Shell_NotifyIcon NIM_ADD failed: lastError={Marshal.GetLastWin32Error()} cbSize={_nid.cbSize} hwnd=0x{_nid.hWnd.ToInt64():X} uFlags={_nid.uFlags} uID={_nid.uID} callback=0x{_nid.uCallbackMessage:X} icon=0x{_nid.hIcon.ToInt64():X}");
        }
        else
        {
            _log("Tray icon added");
        }
    }

    public void ShowBalloon(string title, string text)
    {
        if (_hwnd == IntPtr.Zero || !_iconAdded) return;
        var data = _nid;
        data.uFlags = NativeMethods.NIF_INFO;
        data.szInfoTitle = title.Length > 63 ? title[..63] : title;
        data.szInfo = text.Length > 255 ? text[..255] : text;
        data.dwInfoFlags = NativeMethods.NIIF_INFO;
        _ = NativeMethods.Shell_NotifyIconW(NativeMethods.NIM_MODIFY, ref data);
    }

    private IntPtr WndProc(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam)
    {
        try
        {
            if (msg == unchecked((uint)NativeMethods.WM_TRAYCALLBACK))
            {
                int mouseMessage = unchecked((int)lParam.ToInt64()) & 0xFFFF;
                if (mouseMessage == 0x0205 || mouseMessage == 0x007B) // WM_RBUTTONUP / WM_CONTEXTMENU
                {
                    _onSettings();
                }
                else if (mouseMessage == 0x0202 || mouseMessage == 0x0203) // left up / double click
                {
                    _onSummon();
                }
                return IntPtr.Zero;
            }
            if (msg == unchecked((uint)NativeMethods.WM_DOUBLECTRL))
            {
                _onSummon();
                return IntPtr.Zero;
            }
            if (_taskbarCreated != 0 && msg == _taskbarCreated)
            {
                _log("TaskbarCreated: re-adding tray icon");
                AddIcon();
                return IntPtr.Zero;
            }
            if (msg == (uint)NativeMethods.WM_INPUT)
            {
                HandleRawInput(lParam);
                // WM_INPUT must still go to DefWindowProc for cleanup.
            }
            if (msg == (uint)NativeMethods.WM_DISPLAYCHANGE || msg == (uint)NativeMethods.WM_SETTINGCHANGE)
            {
                _onDisplayChanged();
                return IntPtr.Zero;
            }
        }
        catch (Exception ex)
        {
            try { _log("Tray WndProc error: " + ex); } catch { }
        }
        return NativeMethods.DefWindowProcW(hWnd, msg, wParam, lParam);
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        try
        {
            if (_hwnd != IntPtr.Zero && _iconAdded)
            {
                _ = NativeMethods.Shell_NotifyIconW(NativeMethods.NIM_DELETE, ref _nid);
                _iconAdded = false;
            }
            if (_hwnd != IntPtr.Zero)
            {
                _ = NativeMethods.DestroyWindow(_hwnd);
                _hwnd = IntPtr.Zero;
            }
            if (_registeredClass != null)
            {
                _ = NativeMethods.UnregisterClassW(_registeredClass, _instance);
                _registeredClass = null;
            }
        }
        catch { }
    }
}
