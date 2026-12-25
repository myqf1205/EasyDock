using System.Diagnostics;
using Microsoft.UI.Xaml.Media;

namespace EasyDock;

/// <summary>
/// Application-wide composition clock. XAML windows render on every display
/// refresh while this subscription is active; animations advance from the same
/// timestamps instead of from fixed-rate dispatcher timers. Backdrop capture is
/// deliberately independent and continues on its own approximately 30 fps
/// background schedule.
/// </summary>
internal static class UiFrameClock
{
    public static event Action<long>? Tick;

    private static bool _hooked;

    public static void EnsureRunning()
    {
        if (_hooked) return;
        _hooked = true;
        CompositionTarget.Rendering += OnRendering;
    }

    private static void OnRendering(object? sender, object args)
    {
        Tick?.Invoke(Stopwatch.GetTimestamp());
    }
}
