using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Tobira.Services;

namespace Tobira.Views.Video;

/// <summary>
/// Episode artwork. When the episode has video, "Switch to video" turns the artwork into the picture, with nothing
/// drawn over it and three buttons underneath: back to the cover, open the player and picture-in-picture.
/// </summary>
public sealed partial class VideoSurface : UserControl
{
    private readonly PlaybackService _playback = App.Services.GetRequiredService<PlaybackService>();
    private readonly Image _cover = new() { Stretch = Stretch.Uniform };
    private readonly VideoView _video = new() { Visibility = Visibility.Collapsed, Radius = 12 };
    private readonly ProgressRing _loading = new() { Width = 36, Height = 36, IsActive = false, IsHitTestVisible = false };
    private readonly SolidColorBrush _surface = new();
    private readonly SolidColorBrush _hover = new();
    private readonly SolidColorBrush _press = new();
    private readonly SolidColorBrush _edge = new();
    private readonly SolidColorBrush _text = new();
    private readonly Border _picture;
    private readonly StackPanel _buttons = new()
    {
        Orientation = Orientation.Horizontal,
        Spacing = 8,
        HorizontalAlignment = HorizontalAlignment.Center,
        Margin = new Thickness(0, 10, 0, 0),
        Visibility = Visibility.Collapsed,
    };

    private readonly Button _watch = new()
    {
        HorizontalAlignment = HorizontalAlignment.Left,
        VerticalAlignment = VerticalAlignment.Bottom,
        Margin = new Thickness(8),
        Padding = new Thickness(14, 7, 16, 8),
        CornerRadius = new CornerRadius(18),
        Visibility = Visibility.Collapsed,
    };

    private bool _showing;

    public VideoSurface()
    {
        _buttons.Children.Add(Tool("\uE91B", "VideoCover", () => _ = _playback.SetVideoRequestedAsync(false)));
        _buttons.Children.Add(Tool("\uE8A0", "VideoOpenPlayer", () => _ = (App.MainWindow as MainWindow)!.OpenVideoAsync()));
        _buttons.Children.Add(Tool("\uE8A7", "VideoPip", () => _ = VideoPip.OpenAsync()));

        var grid = new Grid();
        grid.Children.Add(_cover);
        grid.Children.Add(_video);
        grid.Children.Add(_loading);
        grid.Children.Add(_watch);
        var label = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        label.Children.Add(new FontIcon { Glyph = "\uE786", FontSize = 16 });
        label.Children.Add(new TextBlock { Text = L.T("VideoShow"), FontSize = 13, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold });
        _watch.Content = label;
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(_watch, L.T("VideoShow"));
        // Follows the app theme, and is solid in every state: a see-through hover let the artwork show through.
        _watch.Background = _surface;
        _watch.BorderBrush = _edge;
        _watch.Resources["ButtonBackground"] = _surface;
        _watch.Resources["ButtonBackgroundPointerOver"] = _hover;
        _watch.Resources["ButtonBackgroundPressed"] = _press;
        _watch.Resources["ButtonBackgroundDisabled"] = _surface;
        foreach (var key in new[] { "ButtonForeground", "ButtonForegroundPointerOver", "ButtonForegroundPressed" })
        {
            _watch.Resources[key] = _text;
        }

        foreach (var key in new[] { "ButtonBorderBrush", "ButtonBorderBrushPointerOver", "ButtonBorderBrushPressed" })
        {
            _watch.Resources[key] = _edge;
        }

        ActualThemeChanged += (_, _) => Paint();
        Paint();
        _watch.BorderThickness = new Thickness(1);
        _watch.Click += async (_, _) =>
        {
            _watch.Visibility = Visibility.Collapsed;
            _loading.IsActive = true;
            await _playback.SetVideoRequestedAsync(true);
            Update();
        };

        _picture = new Border
        {
            CornerRadius = new CornerRadius(12),
            Background = (Brush)Application.Current.Resources["CardBackgroundFillColorDefaultBrush"],
            Child = grid,
        };
        var column = new StackPanel();
        column.Children.Add(_picture);
        column.Children.Add(_buttons);
        Content = column;

        Loaded += (_, _) =>
        {
            _playback.VideoChanged += OnChanged;
            _playback.StateChanged += OnChanged;
            VideoHost.Changed += OnHostChanged;
            Update();
        };
        Unloaded += (_, _) =>
        {
            _playback.VideoChanged -= OnChanged;
            _playback.StateChanged -= OnChanged;
            VideoHost.Changed -= OnHostChanged;
            _showing = false;
        };
    }

    private void Paint()
    {
        var dark = ActualTheme != ElementTheme.Light;
        var surface = dark ? Windows.UI.Color.FromArgb(255, 30, 30, 34) : Windows.UI.Color.FromArgb(255, 249, 249, 249);
        var lift = dark ? Microsoft.UI.Colors.White : Microsoft.UI.Colors.Black;
        _surface.Color = surface;
        _hover.Color = VideoTheme.Mix(surface, lift, 0.08);
        _press.Color = VideoTheme.Mix(surface, lift, 0.14);
        _edge.Color = VideoTheme.Mix(surface, lift, 0.16);
        _text.Color = dark ? Microsoft.UI.Colors.White : Windows.UI.Color.FromArgb(255, 24, 24, 24);
    }

    private static Button Tool(string glyph, string tipKey, Action click)
    {
        var button = new Button
        {
            Content = new FontIcon { Glyph = glyph, FontSize = 17 },
            Width = 48,
            Height = 38,
            Padding = new Thickness(0),
            CornerRadius = new CornerRadius(10),
        };
        var text = L.T(tipKey);
        ToolTipService.SetToolTip(button, text);
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(button, text);
        button.Click += (_, _) => click();
        return button;
    }

    public static readonly DependencyProperty CoverProperty = DependencyProperty.Register(
        nameof(Cover), typeof(ImageSource), typeof(VideoSurface),
        new PropertyMetadata(null, (d, e) => ((VideoSurface)d)._cover.Source = (ImageSource?)e.NewValue));

    public ImageSource? Cover
    {
        get => (ImageSource?)GetValue(CoverProperty);
        set => SetValue(CoverProperty, value);
    }

    private double _coverWidth = double.NaN;
    private double _coverHeight = 280;

    public double CoverWidth
    {
        get => _coverWidth;
        set { _coverWidth = value; Refit(); }
    }

    public double CoverHeight
    {
        get => _coverHeight;
        set { _coverHeight = value; Refit(); }
    }

    /// <summary>Applies CoverWidth (NaN stretches); the picture takes its own proportions and the buttons sit below it.</summary>
    public void Refit()
    {
        Width = _coverWidth;
        _picture.Height = _showing && !double.IsNaN(_coverWidth) ? Math.Round(_coverWidth / _playback.VideoAspect) : _coverHeight;
    }

    private void OnChanged(object? sender, EventArgs e) => DispatcherQueue.TryEnqueue(Update);

    private void OnHostChanged() => DispatcherQueue.TryEnqueue(Update);

    private void Update()
    {
        var can = _playback.CanShowVideo;
        var free = can && !VideoHost.Owned && !VideoHost.PopupVideo;
        var wanted = free && _playback.VideoRequested;
        var show = wanted && _playback.HasVideo;
        // The cover stays, with a ring, until the first picture arrives.
        _loading.IsActive = wanted && !show;
        _watch.Visibility = free && !wanted ? Visibility.Visible : Visibility.Collapsed;
        if (show != _showing)
        {
            _showing = show;
            _video.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
            _cover.Visibility = show ? Visibility.Collapsed : Visibility.Visible;
            _buttons.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
            if (show)
            {
                _video.Redraw();
            }
        }

        Refit();
    }
}
