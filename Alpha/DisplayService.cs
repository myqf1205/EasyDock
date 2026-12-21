using System.Runtime.InteropServices;
using System.Text;

namespace EasyDockAlpha;

public sealed class DisplayService
{
    public List<MonitorInfo> EnumerateMonitors()
    {
        var list = new List<MonitorInfo>();
        NativeMethods.EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, (IntPtr hmon, IntPtr hdc, ref NativeMethods.RECT rect, IntPtr data) =>
        {
            var info = new NativeMethods.MONITORINFOEX
            {
                cbSize = (uint)Marshal.SizeOf<NativeMethods.MONITORINFOEX>(),
                szDevice = "",
            };
            if (NativeMethods.GetMonitorInfoW(hmon, ref info))
            {
                uint dx = 96, dy = 96;
                try { _ = NativeMethods.GetDpiForMonitor(hmon, 0, out dx, out dy); } catch { dx = dy = 96; }
                if (dx == 0) dx = 96;
                if (dy == 0) dy = 96;
                list.Add(new MonitorInfo
                {
                    DeviceName = info.szDevice ?? "",
                    IsPrimary = (info.dwFlags & NativeMethods.MONITORINFOF_PRIMARY) != 0,
                    Monitor = info.rcMonitor.ToRectI(),
                    Work = info.rcWork.ToRectI(),
                    DpiX = dx,
                    DpiY = dy,
                });
            }
            return true;
        }, IntPtr.Zero);
        return list.OrderByDescending(m => m.IsPrimary).ThenBy(m => m.Monitor.Left).ThenBy(m => m.Monitor.Top).ToList();
    }

    public MonitorInfo SelectMonitor(IReadOnlyList<MonitorInfo> monitors, string? deviceName)
    {
        if (monitors.Count == 0)
        {
            return new MonitorInfo { DeviceName = @"\\.\DISPLAY1", IsPrimary = true, Monitor = new RectI(0, 0, 1920, 1080), Work = new RectI(0, 0, 1920, 1040) };
        }
        if (!string.IsNullOrWhiteSpace(deviceName))
        {
            var match = monitors.FirstOrDefault(m => string.Equals(m.DeviceName, deviceName, StringComparison.OrdinalIgnoreCase));
            if (match != null) return match;
        }
        return monitors.FirstOrDefault(m => m.IsPrimary) ?? monitors[0];
    }

    public int GetBottomTaskbarClearance(MonitorInfo monitor)
    {
        var abd = new NativeMethods.APPBARDATA { cbSize = (uint)Marshal.SizeOf<NativeMethods.APPBARDATA>() };
        bool autoHide = false;
        try { autoHide = (((ulong)NativeMethods.SHAppBarMessage(NativeMethods.ABM_GETSTATE, ref abd)) & NativeMethods.ABS_AUTOHIDE) != 0; } catch { }
        int clearance = 0;
        NativeMethods.EnumWindows((hwnd, _) =>
        {
            var sb = new StringBuilder(64);
            NativeMethods.GetClassNameW(hwnd, sb, sb.Capacity);
            string cls = sb.ToString();
            if (!string.Equals(cls, "Shell_TrayWnd", StringComparison.Ordinal) &&
                !string.Equals(cls, "Shell_SecondaryTrayWnd", StringComparison.Ordinal)) return true;
            if (!NativeMethods.GetWindowRect(hwnd, out var r)) return true;
            var tr = r.ToRectI();
            if (tr.Right <= monitor.Monitor.Left || tr.Left >= monitor.Monitor.Right) return true;
            int centerX = tr.CenterX;
            if (centerX < monitor.Monitor.Left || centerX >= monitor.Monitor.Right) return true;
            int edge = monitor.Monitor.Bottom;
            int nearBottom = (int)Math.Round(8 * monitor.Scale);
            bool bottomTaskbar = tr.Top >= edge - nearBottom || (autoHide && tr.Bottom >= edge - nearBottom);
            if (bottomTaskbar) clearance = Math.Max(clearance, tr.Height);
            return true;
        }, IntPtr.Zero);
        return clearance;
    }

    public RectI ComputeRestingRect(MonitorInfo monitor, DockSettings settings, double dockWidthDip, double dockHeightDip)
    {
        double scale = monitor.Scale;
        int width = (int)Math.Ceiling(dockWidthDip * scale);
        int height = (int)Math.Ceiling(dockHeightDip * scale);
        int margin = (int)Math.Round(12 * scale);
        // Position across the entire monitor rectangle and ignore the Windows
        // work area. At PositionY=100 the Dock can therefore sit over the
        // taskbar instead of stopping above it.
        var bounds = monitor.Monitor;
        int left = bounds.Left + margin;
        int top = bounds.Top + margin;
        int right = bounds.Right - margin;
        int bottom = bounds.Bottom - margin;

        double px = Math.Clamp(settings.PositionX, 0, 100) / 100.0;
        double py = Math.Clamp(settings.PositionY, 0, 100) / 100.0;
        int slackX = Math.Max(0, right - left - width);
        int slackY = Math.Max(0, bottom - top - height);
        int x = left + (int)Math.Round(slackX * px);
        int y = top + (int)Math.Round(slackY * py);
        x = Math.Clamp(x, bounds.Left, Math.Max(bounds.Left, bounds.Right - width));
        y = Math.Clamp(y, bounds.Top, Math.Max(bounds.Top, bounds.Bottom - height));
        return new RectI(x, y, x + width, y + height);
    }

    public RectI GetSummonStartRect(MonitorInfo monitor, RectI target, double dockHeightDip)
    {
        // Start with the top edge just below the monitor's bottom so the window
        // rises into place from below, like a window opening from the taskbar edge.
        int startTop = monitor.Monitor.Bottom - Math.Max(4, (int)Math.Round(4 * monitor.Scale));
        return new RectI(target.Left, startTop, target.Left + target.Width, startTop + target.Height);
    }

    public RectI GetSinkEndRect(MonitorInfo monitor, RectI current, double dockHeightDip)
    {
        // The sink motion mirrors the summon: drop toward the bottom edge.
        int endTop = monitor.Monitor.Bottom - Math.Max(4, (int)Math.Round(4 * monitor.Scale));
        if (current.Top >= endTop) endTop = current.Top + Math.Max(24, (int)Math.Round(50 * monitor.Scale));
        return new RectI(current.Left, endTop, current.Left + current.Width, endTop + current.Height);
    }
}
