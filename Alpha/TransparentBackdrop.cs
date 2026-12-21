using Microsoft.UI.Composition;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
using Compositor = Windows.UI.Composition.Compositor;

namespace EasyDockAlpha;

/// <summary>
/// Makes the WinUI 3 window client area genuinely transparent. The window uses a
/// composition color brush with alpha 0 as its system backdrop; DWM is configured
/// separately in DockWindow/SettingsWindow. A SystemBackdropElement inside the XAML
/// tree supplies the rounded Desktop Acrylic capsule only.
/// </summary>
public sealed class TransparentBackdrop : SystemBackdrop
{
    private static readonly Lazy<Compositor> LazyCompositor = new(() =>
    {
        WindowsSystemDispatcherQueueHelper.Ensure();
        return new Compositor();
    });

    protected override void OnTargetConnected(ICompositionSupportsSystemBackdrop connectedTarget, XamlRoot xamlRoot)
    {
        base.OnTargetConnected(connectedTarget, xamlRoot);
        connectedTarget.SystemBackdrop =
            LazyCompositor.Value.CreateColorBrush(Windows.UI.Color.FromArgb(0, 255, 255, 255));
    }

    protected override void OnTargetDisconnected(ICompositionSupportsSystemBackdrop disconnectedTarget)
    {
        base.OnTargetDisconnected(disconnectedTarget);
        disconnectedTarget.SystemBackdrop = null;
    }
}
