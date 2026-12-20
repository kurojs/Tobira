using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;
using Microsoft.UI.Xaml.Shapes;
using Tobira.Services;
using Windows.Foundation;
using Windows.UI;

namespace Tobira.Views;

/// <summary>
/// The first cell of an episode row: its number, or, on the episode that is the current one, a little equalizer in the
/// accent color that dances while it plays and freezes when paused.
/// </summary>
public sealed partial class RowIndex : UserControl
{
    private static readonly double[] Seconds = [0.55, 0.8, 0.45, 0.7];
    private static readonly double[] Lows = [0.3, 0.15, 0.4, 0.25];

    private readonly PlaybackService _playback = App.Services.GetRequiredService<PlaybackService>();
    private readonly TextBlock _number = new()
    {
        VerticalAlignment = VerticalAlignment.Center,
        HorizontalAlignment = HorizontalAlignment.Center,
        TextTrimming = TextTrimming.CharacterEllipsis,
    };

    private readonly StackPanel _bars = new()
    {
        Orientation = Orientation.Horizontal,
        Spacing = 2,
        Height = 14,
        HorizontalAlignment = HorizontalAlignment.Center,
        VerticalAlignment = VerticalAlignment.Center,
        Visibility = Visibility.Collapsed,
    };

    private readonly Rectangle[] _rects = new Rectangle[4];
    private readonly Storyboard _story = new();
    private bool _began;
    private bool _loaded;

    public RowIndex()
    {
        for (var i = 0; i < _rects.Length; i++)
        {
            var scale = new ScaleTransform { ScaleY = 1 };
            var rect = new Rectangle
            {
                Width = 3,
                Height = 14,
                RadiusX = 1.5,
                RadiusY = 1.5,
                VerticalAlignment = VerticalAlignment.Bottom,
                RenderTransform = scale,
                RenderTransformOrigin = new Point(0.5, 1),
            };
            _rects[i] = rect;
            _bars.Children.Add(rect);
            var animation = new DoubleAnimation
            {
                From = Lows[i],
                To = 1,
                Duration = TimeSpan.FromSeconds(Seconds[i]),
                AutoReverse = true,
                RepeatBehavior = RepeatBehavior.Forever,
            };
            Storyboard.SetTarget(animation, scale);
            Storyboard.SetTargetProperty(animation, "ScaleY");
            _story.Children.Add(animation);
        }

        var grid = new Grid();
        grid.Children.Add(_number);
        grid.Children.Add(_bars);
        Content = grid;
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetAccessibilityView(_bars, Microsoft.UI.Xaml.Automation.Peers.AccessibilityView.Raw);

        Loaded += (_, _) =>
        {
            _loaded = true;
            _playback.StateChanged += OnState;
            ActualThemeChanged += OnTheme;
            Refresh();
        };
        Unloaded += (_, _) =>
        {
            _loaded = false;
            _playback.StateChanged -= OnState;
            ActualThemeChanged -= OnTheme;
            if (_began)
            {
                _story.Stop();
                _began = false;
            }
        };
    }

    public static readonly DependencyProperty NumberProperty = DependencyProperty.Register(
        nameof(Number), typeof(string), typeof(RowIndex),
        new PropertyMetadata(string.Empty, (d, e) => ((RowIndex)d)._number.Text = e.NewValue as string ?? string.Empty));

    public static readonly DependencyProperty EpisodeIdProperty = DependencyProperty.Register(
        nameof(EpisodeId), typeof(string), typeof(RowIndex),
        new PropertyMetadata(string.Empty, (d, _) => ((RowIndex)d).Refresh()));

    public string Number
    {
        get => (string)GetValue(NumberProperty);
        set => SetValue(NumberProperty, value);
    }

    public string EpisodeId
    {
        get => (string)GetValue(EpisodeIdProperty);
        set => SetValue(EpisodeIdProperty, value);
    }

    private void OnState(object? sender, EventArgs e) => DispatcherQueue.TryEnqueue(Refresh);

    private void OnTheme(FrameworkElement sender, object args) => Refresh();

    private void Refresh()
    {
        if (!_loaded)
        {
            return;
        }

        _number.Foreground = (Brush)Application.Current.Resources["TextFillColorSecondaryBrush"];
        var id = EpisodeId;
        var mine = !string.IsNullOrEmpty(id) && string.Equals(id, _playback.Current?.EpisodeId, StringComparison.Ordinal);
        _number.Visibility = mine ? Visibility.Collapsed : Visibility.Visible;
        _bars.Visibility = mine ? Visibility.Visible : Visibility.Collapsed;
        if (!mine)
        {
            if (_began)
            {
                _story.Pause();
            }

            return;
        }

        // The accent can be changed in Settings while the app runs, so it is read every time.
        var fill = new SolidColorBrush((Color)Application.Current.Resources["SystemAccentColor"]);
        foreach (var rect in _rects)
        {
            rect.Fill = fill;
        }

        if (!_began)
        {
            _story.Begin();
            _began = true;
        }

        if (_playback.IsPlaying)
        {
            _story.Resume();
        }
        else
        {
            _story.Pause();
        }
    }
}
