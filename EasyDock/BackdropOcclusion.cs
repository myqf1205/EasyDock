using System.Runtime.InteropServices;

namespace EasyDock;

/// <summary>
/// Detects whether another application window sits above the Dock capsule in
/// the desktop Z order. When the Dock is at the bottom layer, sampling such a
/// window would put the upper window's colors into the Dock's frosted background.
/// </summary>
internal static class BackdropOcclusion
{
    private const int DwmwaCloaked = 14;

    public static RectI[] GetUpperOccluders(IntPtr dockHwnd, RectI surfaceRect)
    {
        var occluders = new List<RectI>();
        NativeMethods.EnumWindows((hwnd, _) =>
        {
            // EnumWindows walks from top to bottom. Once we reach the Dock, every
            // remaining window is below it and therefore legitimate backdrop.
            if (hwnd == dockHwnd) return false;
            if (!NativeMethods.IsWindowVisible(hwnd) || IsIconic(hwnd)) return true;
            if (!NativeMethods.GetWindowRect(hwnd, out var rect) || !Intersects(rect, surfaceRect)) return true;
            // WinUI/DWM windows have invisible resize borders and a shadow in
            // GetWindowRect. Use the visible extended frame so a window that
            // ends just above the Dock is not mistaken for an occluder.
            if (DwmGetWindowAttributeRect(hwnd, 9, out var frame, Marshal.SizeOf<NativeMethods.RECT>()) == 0 &&
                frame.Right > frame.Left && frame.Bottom > frame.Top)
            {
                rect = frame;
                if (!Intersects(rect, surfaceRect)) return true;
            }

            if (DwmGetWindowAttribute(hwnd, DwmwaCloaked, out int cloaked, sizeof(int)) == 0 && cloaked != 0)
                return true;

            // Transparent overlays (for example the NVIDIA/Steam in-game overlay)
            // are full-screen top-level windows but draw no pixels. They must not
            // be treated as occluders or the blur would never run.
            if (GetLayeredWindowAttributes(hwnd, out uint _, out byte alpha, out uint flags) &&
                (flags & LwaAlpha) != 0 && alpha == 0)
                return true;

            int l = Math.Max(rect.Left, surfaceRect.Left);
            int t = Math.Max(rect.Top, surfaceRect.Top);
            int r = Math.Min(rect.Right, surfaceRect.Right);
            int b = Math.Min(rect.Bottom, surfaceRect.Bottom);
            if (r > l && b > t) occluders.Add(new RectI(l, t, r, b));
            return true;
        }, IntPtr.Zero);
        return occluders.Count == 0 ? Array.Empty<RectI>() : occluders.ToArray();
    }

    private static bool Intersects(NativeMethods.RECT rect, RectI region) =>
        rect.Left < region.Right && rect.Right > region.Left &&
        rect.Top < region.Bottom && rect.Bottom > region.Top;

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsIconic(IntPtr hwnd);

    [DllImport("dwmapi.dll")]
    private static extern int DwmGetWindowAttribute(IntPtr hwnd, int attribute, out int value, int size);

    [DllImport("dwmapi.dll", EntryPoint = "DwmGetWindowAttribute")]
    private static extern int DwmGetWindowAttributeRect(IntPtr hwnd, int attribute,
        out NativeMethods.RECT value, int size);

    private const uint LwaAlpha = 0x00000002;

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetLayeredWindowAttributes(IntPtr hwnd, out uint colorKey,
        out byte alpha, out uint flags);
}
