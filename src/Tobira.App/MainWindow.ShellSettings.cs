using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace Tobira;

public sealed partial class MainWindow
{
    private readonly Border _tint = new() { IsHitTestVisible = false };
    private readonly Views.Visualizer _visualizer = new() { Height = 170, VerticalAlignment = VerticalAlignment.Bottom };

    private void InitShellSettings()
    {
        var root = (Grid)Content;
        Grid.SetRowSpan(_tint, 2);
        root.Children.Insert(0, _tint);
        NowPlayingOverlay.Children.Insert(0, _visualizer);
        _settings.Changed += (_, _) => DispatcherQueue.TryEnqueue(ApplyShellSettings);
        EventHandler coverChanged = (_, _) => DispatcherQueue.TryEnqueue(ApplyVisualizer);
        UiState.CoverColorChanged += coverChanged;
        Closed += (_, _) =>
        {
            UiState.CoverColorChanged -= coverChanged;
            _visualizer.Stop();
        };
        ApplyShellSettings();
    }

    private void ApplyShellSettings()
    {
        var mode = _settings.Text("tintMode", "off");
        _tint.Background = mode == "off" ? null : new SolidColorBrush(UiState.Pick(mode == "custom" ? "tintColor" : ""));
        _tint.Opacity = int.TryParse(_settings.Text("tintOpacity"), out var o) ? o / 100.0 : 0.2;
        foreach (var item in NavView.MenuItems.Concat(NavView.FooterMenuItems).OfType<NavigationViewItem>())
        {
            if (item.Tag is string tag && tag != "settings")
            {
                item.Visibility = UiState.Hidden(tag) ? Visibility.Collapsed : Visibility.Visible;
            }
        }

        var text = _settings.Text("navStyle") == "text";
        var paneMode = text ? NavigationViewPaneDisplayMode.Left : NavigationViewPaneDisplayMode.LeftCompact;
        NavView.IsPaneToggleButtonVisible = false;
        NavView.OpenPaneLength = 220;
        if (NavView.PaneDisplayMode != paneMode)
        {
            NavView.PaneDisplayMode = paneMode;
        }

        if (NavView.IsPaneOpen != text)
        {
            NavView.IsPaneOpen = text;
        }

        ApplyVisualizer();
    }

    private void ApplyVisualizer()
    {
        var look = UiState.VisualizerLook();
        _visualizer.Apply(
            _settings.Text("viz") == "on" && NowPlayingOverlay.Visibility == Visibility.Visible,
            look.Color,
            look.Style,
            look.Soft,
            look.Opacity);
    }
}
