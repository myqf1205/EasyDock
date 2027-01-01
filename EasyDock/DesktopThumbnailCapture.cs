using System.ComponentModel;
using System.Runtime.InteropServices;

namespace EasyDock;

/// <summary>
/// Keeps a tiny, off-screen helper window showing a live DWM thumbnail of the
/// desktop shell. The thumbnail contains animated wallpaper and desktop icons
/// but never ordinary top-level windows above the desktop layer. PrintWindow
/// reads the already-scaled DWM thumbnail from the small helper surface, which
/// avoids the full-desktop GDI readback cost and keeps the source layer exact.
/// </summary>
internal sealed class DesktopThumbnailCapture : IDisposable
{
    private const uint WsPopup = 0x80000000;
    private const uint WsVisible = 0x10000000;
    private const uint WsExTransparent = 0x00000020;
    private const uint WsExToolWindow = 0x00000080;
    private const uint WsExNoActivate = 0x08000000;
    private const uint SwpNoMove = 0x0002;
    private const uint SwpNoZOrder = 0x0004;
    private const uint SwpNoActivate = 0x0010;
    private const uint SwpNoOwnerZOrder = 0x0200;
    private const int SwShowNoActivate = 4;
    private const uint WmDestroy = 0x0002;
    private const uint WmClose = 0x0010;
    private const int SmXVirtualScreen = 76;
    private const int SmYVirtualScreen = 77;
    private const uint DwmTnpRectDestination = 0x0001;
    private const uint DwmTnpRectSource = 0x0002;
    private const uint DwmTnpOpacity = 0x0004;
    private const uint DwmTnpVisible = 0x0008;
    private const uint DwmTnpSourceClientAreaOnly = 0x0010;
    private const int OffscreenReservePx = 4096;

    private static readonly object ClassGate = new();
    private static readonly WndProcDelegate WindowProc = StaticWindowProc;
    private static readonly string WindowClassName =
        "EasyDock.DesktopThumbnail." + Environment.ProcessId + "." + Guid.NewGuid().ToString("N");
    private static bool _classRegistered;

    private readonly object _gate = new();
    private readonly ManualResetEventSlim _ready = new(false);
    private readonly Thread _thread;
    private IntPtr _hwnd;
    private IntPtr _thumbnail;
    private IntPtr _source;
    private int _width;
    private int _height;
    private RawRect _sourceRect;
    private bool _configured;
    private bool _disposed;
    private Exception? _startupError;

    public DesktopThumbnailCapture()
    {
        _thread = new Thread(WindowThread)
        {
            IsBackground = true,
            Name = "EasyDock desktop thumbnail",
        };
        _thread.SetApartmentState(ApartmentState.STA);
        _thread.Start();
        if (!_ready.Wait(TimeSpan.FromSeconds(5)))
            throw new TimeoutException("The desktop thumbnail helper window did not start in time.");
        lock (_gate)
        {
            if (_startupError != null)
                throw new InvalidOperationException("The desktop thumbnail helper window could not start.", _startupError);
        }
    }

    /// <summary>
    /// Point the thumbnail at the desktop rectangle behind the Dock and resize
    /// the helper surface to the capture resolution. Returns the helper window
    /// whose PrintWindow output is the live, layer-correct desktop thumbnail.
    /// </summary>
    public IntPtr Configure(RectI screenRect, int width, int height)
    {
        bool changed = false;
        IntPtr hwnd;
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            hwnd = _hwnd;
            if (hwnd == IntPtr.Zero)
                throw new InvalidOperationException("The desktop thumbnail helper window is not available.");

            if (_width != width || _height != height)
            {
                if (!SetWindowPos(hwnd, IntPtr.Zero, 0, 0, width, height,
                        SwpNoMove | SwpNoZOrder | SwpNoActivate | SwpNoOwnerZOrder))
                    throw new Win32Exception(Marshal.GetLastWin32Error(), "Resizing the desktop thumbnail helper failed");
                _width = width;
                _height = height;
                changed = true;
            }

            IntPtr desktop = GetShellWindow();
            if (desktop == IntPtr.Zero)
                throw new Win32Exception(Marshal.GetLastWin32Error(), "GetShellWindow failed");
            if (desktop != _source || _thumbnail == IntPtr.Zero)
            {
                if (_thumbnail != IntPtr.Zero)
                    _ = DwmUnregisterThumbnail(_thumbnail);
                _thumbnail = IntPtr.Zero;
                int hr = DwmRegisterThumbnail(hwnd, desktop, out _thumbnail);
                if (hr < 0 || _thumbnail == IntPtr.Zero)
                    throw new COMException("DwmRegisterThumbnail(desktop) failed", hr);
                _source = desktop;
                _configured = false;
                changed = true;
            }

            if (!GetWindowRect(desktop, out RawRect desktopRaw))
                throw new Win32Exception(Marshal.GetLastWin32Error(), "GetWindowRect(desktop) failed");
            var source = new RawRect
            {
                Left = screenRect.Left - desktopRaw.Left,
                Top = screenRect.Top - desktopRaw.Top,
                Right = screenRect.Right - desktopRaw.Left,
                Bottom = screenRect.Bottom - desktopRaw.Top,
            };
            if (!_configured || source.Left != _sourceRect.Left || source.Top != _sourceRect.Top ||
                source.Right != _sourceRect.Right || source.Bottom != _sourceRect.Bottom)
            {
                var properties = new DwmThumbnailProperties
                {
                    Flags = DwmTnpRectDestination | DwmTnpRectSource | DwmTnpOpacity |
                            DwmTnpVisible | DwmTnpSourceClientAreaOnly,
                    Destination = new RawRect { Left = 0, Top = 0, Right = width, Bottom = height },
                    Source = source,
                    Opacity = 255,
                    Visible = true,
                    SourceClientAreaOnly = false,
                };
                int hr = DwmUpdateThumbnailProperties(_thumbnail, ref properties);
                if (hr < 0)
                    throw new COMException("DwmUpdateThumbnailProperties(desktop) failed", hr);
                _sourceRect = source;
                _configured = true;
                changed = true;
            }
        }
        // A resized or newly registered thumbnail needs a composition pass before
        // it is present in the helper's redirection surface.
        if (changed) Thread.Sleep(24);
        return hwnd;
    }

    public void Dispose()
    {
        IntPtr hwnd;
        lock (_gate)
        {
            if (_disposed) return;
            _disposed = true;
            if (_thumbnail != IntPtr.Zero)
            {
                _ = DwmUnregisterThumbnail(_thumbnail);
                _thumbnail = IntPtr.Zero;
            }
            hwnd = _hwnd;
            _hwnd = IntPtr.Zero;
        }
        if (hwnd != IntPtr.Zero)
            _ = PostMessageW(hwnd, WmClose, IntPtr.Zero, IntPtr.Zero);
        if (Thread.CurrentThread.ManagedThreadId != _thread.ManagedThreadId)
            _thread.Join(1000);
        _ready.Dispose();
    }

    private void WindowThread()
    {
        IntPtr hwnd = IntPtr.Zero;
        try
        {
            EnsureWindowClass();
            int x = GetSystemMetrics(SmXVirtualScreen) - OffscreenReservePx;
            int y = GetSystemMetrics(SmYVirtualScreen);
            hwnd = CreateWindowExW(
                WsExToolWindow | WsExNoActivate | WsExTransparent,
                WindowClassName,
                "",
                WsPopup | WsVisible,
                x, y, 16, 16,
                IntPtr.Zero, IntPtr.Zero, GetModuleHandleW(null), IntPtr.Zero);
            if (hwnd == IntPtr.Zero)
                throw new Win32Exception(Marshal.GetLastWin32Error(), "CreateWindowEx(desktop thumbnail) failed");
            _ = ShowWindow(hwnd, SwShowNoActivate);
            _ = UpdateWindow(hwnd);
            lock (_gate) _hwnd = hwnd;
            _ready.Set();

            while (GetMessageW(out Message message, IntPtr.Zero, 0, 0) > 0)
            {
                _ = TranslateMessage(ref message);
                _ = DispatchMessageW(ref message);
            }
        }
        catch (Exception ex)
        {
            lock (_gate) _startupError = ex;
            _ready.Set();
            if (hwnd != IntPtr.Zero) _ = DestroyWindow(hwnd);
        }
        finally
        {
            lock (_gate)
            {
                if (_thumbnail != IntPtr.Zero)
                {
                    _ = DwmUnregisterThumbnail(_thumbnail);
                    _thumbnail = IntPtr.Zero;
                }
                _hwnd = IntPtr.Zero;
            }
        }
    }

    private static void EnsureWindowClass()
    {
        lock (ClassGate)
        {
            if (_classRegistered) return;
            var windowClass = new WndClassEx
            {
                Size = (uint)Marshal.SizeOf<WndClassEx>(),
                WindowProc = Marshal.GetFunctionPointerForDelegate(WindowProc),
                Instance = GetModuleHandleW(null),
                ClassName = WindowClassName,
            };
            ushort atom = RegisterClassExW(ref windowClass);
            if (atom == 0 && Marshal.GetLastWin32Error() != 1410)
                throw new Win32Exception(Marshal.GetLastWin32Error(), "RegisterClassEx(desktop thumbnail) failed");
            _classRegistered = true;
        }
    }

    private static IntPtr StaticWindowProc(IntPtr hwnd, uint message, IntPtr wParam, IntPtr lParam)
    {
        if (message == WmDestroy)
        {
            PostQuitMessage(0);
            return IntPtr.Zero;
        }
        return DefWindowProcW(hwnd, message, wParam, lParam);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct RawRect
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [StructLayout(LayoutKind.Sequential, Pack = 1)]
    private struct DwmThumbnailProperties
    {
        public uint Flags;
        public RawRect Destination;
        public RawRect Source;
        public byte Opacity;
        [MarshalAs(UnmanagedType.Bool)] public bool Visible;
        [MarshalAs(UnmanagedType.Bool)] public bool SourceClientAreaOnly;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct WndClassEx
    {
        public uint Size;
        public uint Style;
        public IntPtr WindowProc;
        public int ClassExtra;
        public int WindowExtra;
        public IntPtr Instance;
        public IntPtr Icon;
        public IntPtr Cursor;
        public IntPtr Background;
        public IntPtr MenuName;
        public string ClassName;
        public IntPtr SmallIcon;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Message
    {
        public IntPtr Window;
        public uint Id;
        public IntPtr WParam;
        public IntPtr LParam;
        public uint Time;
        public int PointX;
        public int PointY;
        public uint Private;
    }

    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    private delegate IntPtr WndProcDelegate(IntPtr hwnd, uint message, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll", EntryPoint = "GetShellWindow")]
    private static extern IntPtr GetShellWindow();

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetWindowRect(IntPtr hwnd, out RawRect rect);

    [DllImport("user32.dll")]
    private static extern int GetSystemMetrics(int index);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern ushort RegisterClassExW(ref WndClassEx windowClass);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr CreateWindowExW(
        uint exStyle, string className, string windowName, uint style,
        int x, int y, int width, int height,
        IntPtr parent, IntPtr menu, IntPtr instance, IntPtr parameter);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr GetModuleHandleW(string? moduleName);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool ShowWindow(IntPtr hwnd, int command);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool UpdateWindow(IntPtr hwnd);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetWindowPos(IntPtr hwnd, IntPtr after, int x, int y, int width, int height, uint flags);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DestroyWindow(IntPtr hwnd);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool PostMessageW(IntPtr hwnd, uint message, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetMessageW(out Message message, IntPtr hwnd, uint minFilter, uint maxFilter);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool TranslateMessage(ref Message message);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr DispatchMessageW(ref Message message);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr DefWindowProcW(IntPtr hwnd, uint message, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern void PostQuitMessage(int exitCode);

    [DllImport("dwmapi.dll")]
    private static extern int DwmRegisterThumbnail(IntPtr destination, IntPtr source, out IntPtr thumbnail);

    [DllImport("dwmapi.dll")]
    private static extern int DwmUpdateThumbnailProperties(IntPtr thumbnail, ref DwmThumbnailProperties properties);

    [DllImport("dwmapi.dll")]
    private static extern int DwmUnregisterThumbnail(IntPtr thumbnail);
}
