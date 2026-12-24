using Microsoft.UI.Composition;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
using Compositor = Windows.UI.Composition.Compositor;

namespace EasyDock;

/// <summary>
/// Makes the WinUI 3 window client area genuinely transparent. The window uses a
/// fully transparent composition color brush as its system backdrop; DWM is configured
/// separately in DockWindow/SettingsWindow. DockWindow draws its own live, rounded
/// blurred capsule so the blur radius can be adjusted by the user.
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

    // The transparent brush does not depend on theme or system material
    // configuration. Ignoring this callback also avoids a WinUI crash when the
    // user switches the Dock between dark, light and system appearance.
    protected override void OnDefaultSystemBackdropConfigurationChanged(
        ICompositionSupportsSystemBackdrop connectedTarget, XamlRoot xamlRoot)
    {
    }
}
