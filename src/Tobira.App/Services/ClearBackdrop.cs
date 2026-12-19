using Microsoft.UI.Composition;
using Microsoft.UI.Composition.SystemBackdrops;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
using Windows.UI;

namespace Tobira.Services;

/// <summary>Acrylic with adjustable strength: only the background lets the desktop through.</summary>
public sealed partial class ClearBackdrop : SystemBackdrop
{
    private DesktopAcrylicController? _controller;
    private float _amount = 0.5f;
    private Color _tint;
    private bool _dark = true;

    public void Update(int percent, Color tint, bool dark)
    {
        (_amount, _tint, _dark) = (percent / 100f, tint, dark);
        Apply();
    }

    private void Apply()
    {
        if (_controller is null) return;
        _controller.TintColor = _tint;
        _controller.FallbackColor = _tint;
        _controller.TintOpacity = _amount;
        _controller.LuminosityOpacity = _amount;
    }

    protected override void OnTargetConnected(ICompositionSupportsSystemBackdrop target, XamlRoot root)
    {
        base.OnTargetConnected(target, root);
        _controller = new DesktopAcrylicController { Kind = DesktopAcrylicKind.Thin };
        Apply();
        _controller.AddSystemBackdropTarget(target);
        _controller.SetSystemBackdropConfiguration(new SystemBackdropConfiguration
        {
            IsInputActive = true,
            Theme = _dark ? SystemBackdropTheme.Dark : SystemBackdropTheme.Light,
        });
    }

    // The base implementation throws "target" when a theme change is delivered after this
    // backdrop was replaced. The configuration is our own, so there is nothing to forward.
    protected override void OnDefaultSystemBackdropConfigurationChanged(ICompositionSupportsSystemBackdrop target, XamlRoot xamlRoot)
    {
    }

    protected override void OnTargetDisconnected(ICompositionSupportsSystemBackdrop target)
    {
        base.OnTargetDisconnected(target);
        _controller?.Dispose();
        _controller = null;
    }
}