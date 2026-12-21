using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Tobira.ViewModels;
using Tobira.Views.Settings;
using Windows.Foundation;
using Windows.UI;

namespace Tobira.Views.Video;

/// <summary>The spoken line over the video, styled by the settings of its view: "video" or "pip".</summary>
internal sealed partial class VideoSubtitles : Grid
{
    private readonly string _scope;
    private readonly FuriganaText _line;
    private readonly Border _box = new()
    {
        CornerRadius = new CornerRadius(14),
        Padding = new Thickness(10, 4, 10, 8),
        HorizontalAlignment = HorizontalAlignment.Center,
        VerticalAlignment = VerticalAlignment.Bottom,
        Visibility = Visibility.Collapsed,
    };

    // The line box and, above it while the pointer is near, a grip that moves the whole line up and down.
    private readonly StackPanel _holder = new()
    {
        Spacing = 6,
        HorizontalAlignment = HorizontalAlignment.Center,
        VerticalAlignment = VerticalAlignment.Bottom,
        Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent),
    };

    private readonly GripBorder _grip = new()
    {
        HorizontalAlignment = HorizontalAlignment.Center,
        CornerRadius = new CornerRadius(14),
        Padding = new Thickness(14, 5, 14, 5),
        Background = new SolidColorBrush(Color.FromArgb(210, 24, 24, 28)),
        BorderBrush = new SolidColorBrush(Color.FromArgb(50, 255, 255, 255)),
        BorderThickness = new Thickness(1),
        Visibility = Visibility.Collapsed,
    };

    private readonly DispatcherTimer _hideGrip = new() { Interval = TimeSpan.FromMilliseconds(700) };
    private readonly DispatcherTimer _tick = new() { Interval = TimeSpan.FromMilliseconds(120) };
    private bool _dragging;
    private double _grab;
    private NowPlayingViewModel? _model;
    private CueItem? _cue;
    private bool _enabled = true;
    private double _controlsHeight;

    /// <summary>Raised when the line box appears, hides or changes size, so the glass behind it is repainted.</summary>
    public event Action? LayoutChanged;

    /// <summary>Where the picture should paint glass behind the line, while it is visible and asks for it.</summary>
    public (Rect Bounds, float Radius, GlassStyle Style)? Pane(UIElement relativeTo)
    {
        if (_box.Visibility != Visibility.Visible || _box.ActualWidth <= 0 || SubtitleStyle.Text(_scope + "Bg", "glass") != "glass")
        {
            return null;
        }

        var alpha = (byte)(Math.Clamp(SubtitleStyle.Number(_scope + "BgOpacity", 55), 0, 100) * 255 / 100);
        var bounds = _box.TransformToVisual(relativeTo).TransformBounds(new Rect(0, 0, _box.ActualWidth, _box.ActualHeight));
        return (bounds, 14f, new GlassStyle(18, Color.FromArgb(alpha, 20, 20, 20), null));
    }

    public VideoSubtitles(string scope = "video")
    {
        _scope = scope;
        _line = new FuriganaText { Scope = scope };
        _box.SizeChanged += (_, _) => LayoutChanged?.Invoke();
        _box.RegisterPropertyChangedCallback(UIElement.VisibilityProperty, (_, _) => LayoutChanged?.Invoke());
        _box.Child = _line;
        BuildGrip();
        _holder.Children.Add(_grip);
        _holder.Children.Add(_box);
        Children.Add(_holder);
        _tick.Tick += (_, _) => Update();
        SizeChanged += (_, _) => Place();
    }

    /// <summary>Six dots, like the handle over a movable caption; pressing and dragging it moves the line vertically.</summary>
    private void BuildGrip()
    {
        var dots = new StackPanel { Spacing = 3, IsHitTestVisible = false };
        for (var r = 0; r < 2; r++)
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4, HorizontalAlignment = HorizontalAlignment.Center };
            for (var c = 0; c < 3; c++)
            {
                row.Children.Add(new Microsoft.UI.Xaml.Shapes.Ellipse { Width = 4, Height = 4, Fill = new SolidColorBrush(Microsoft.UI.Colors.White) });
            }

            dots.Children.Add(row);
        }

        _grip.Children.Add(dots);
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(_grip, L.T("VideoMoveSubs"));
        ToolTipService.SetToolTip(_grip, L.T("VideoMoveSubs"));

        _holder.PointerEntered += (_, _) =>
        {
            _hideGrip.Stop();
            if (_box.Visibility == Visibility.Visible)
            {
                _grip.Visibility = Visibility.Visible;
            }
        };
        _holder.PointerExited += (_, _) =>
        {
            if (!_dragging)
            {
                _hideGrip.Start();
            }
        };
        _hideGrip.Tick += (_, _) =>
        {
            _hideGrip.Stop();
            if (!_dragging)
            {
                _grip.Visibility = Visibility.Collapsed;
            }
        };

        _grip.PointerPressed += (_, e) =>
        {
            if (!e.GetCurrentPoint(_grip).Properties.IsLeftButtonPressed || ActualHeight <= 0)
            {
                return;
            }

            _dragging = true;
            _grip.CapturePointer(e.Pointer);
            _grab = ActualHeight - _holder.Margin.Bottom - e.GetCurrentPoint(this).Position.Y;
            e.Handled = true;
        };
        _grip.PointerMoved += (_, e) =>
        {
            if (!_dragging)
            {
                return;
            }

            // Never over the progress line.
            var floor = Math.Min(_controlsHeight, ActualHeight * 0.7);
            var bottom = Math.Clamp(ActualHeight - e.GetCurrentPoint(this).Position.Y - _grab, floor, ActualHeight * 0.7);
            _holder.Margin = new Thickness(0, 0, 0, bottom);
            _holder.UpdateLayout();
            LayoutChanged?.Invoke();
            e.Handled = true;
        };
        _grip.PointerReleased += (_, e) => EndDrag(e.Pointer);
        _grip.PointerCaptureLost += (_, _) => EndDrag(null);
    }

    private void EndDrag(Microsoft.UI.Xaml.Input.Pointer? pointer)
    {
        if (!_dragging)
        {
            return;
        }

        _dragging = false;
        if (pointer is not null)
        {
            _grip.ReleasePointerCapture(pointer);
        }

        // Stored as a percentage of the picture's height, the same value the Settings slider edits.
        if (ActualHeight > 0)
        {
            // Resting on the controls means "as low as it was": keep the default height for when they hide.
            var onFloor = _controlsHeight > 0 && _holder.Margin.Bottom <= _controlsHeight + 1;
            var percent = onFloor ? 8 : (int)Math.Round(Math.Clamp(_holder.Margin.Bottom / ActualHeight * 100, 0, 70));
            UiState.Settings.Put(_scope + "SubBottom", percent.ToString(System.Globalization.CultureInfo.InvariantCulture));
        }

        _hideGrip.Start();
    }

    /// <summary>A panel whose pointer is the four-way move cursor (Border is sealed, Grid is not).</summary>
    private sealed partial class GripBorder : Grid
    {
        public GripBorder() => ProtectedCursor = Microsoft.UI.Input.InputSystemCursor.Create(Microsoft.UI.Input.InputSystemCursorShape.SizeAll);
    }

    public void Start()
    {
        _model ??= App.Services.GetRequiredService<NowPlayingViewModel>();
        UiState.Settings.Changed -= OnSettings;
        UiState.Settings.Changed += OnSettings;
        Apply();
        _tick.Start();
    }

    public void Stop()
    {
        _tick.Stop();
        _hideGrip.Stop();
        _dragging = false;
        _grip.Visibility = Visibility.Collapsed;
        UiState.Settings.Changed -= OnSettings;
        _model?.Dispose();
        _model = null;
        _cue = null;
        _box.Visibility = Visibility.Collapsed;
    }

    /// <summary>While the controls are on screen the line moves above them; 0 means they are hidden.</summary>
    public void SetControlsHeight(double height)
    {
        _controlsHeight = height;
        Place();
    }

    private void OnSettings(object? sender, EventArgs e) => DispatcherQueue.TryEnqueue(Apply);

    private void Apply()
    {
        _enabled = SubtitleStyle.Text(_scope + "Subs", "true") == "true";
        var alpha = (byte)(Math.Clamp(SubtitleStyle.Number(_scope + "BgOpacity", 55), 0, 100) * 255 / 100);
        var picked = (SubtitleStyle.Color(_scope + "BgColor") as SolidColorBrush)?.Color ?? Color.FromArgb(255, 30, 24, 40);
        _box.Background = SubtitleStyle.Text(_scope + "Bg", "glass") switch
        {
            "none" => null,
            "dark" => new SolidColorBrush(Color.FromArgb(alpha, 0, 0, 0)),
            "color" => new SolidColorBrush(Color.FromArgb(alpha, picked.R, picked.G, picked.B)),
            _ => new SolidColorBrush(Microsoft.UI.Colors.Transparent),
        };
        Place();
        Update();
    }

    private void Place()
    {
        if (ActualWidth <= 0 || ActualHeight <= 0)
        {
            return;
        }

        var wide = ActualWidth * Math.Clamp(SubtitleStyle.Number(_scope + "SubWidth", 78), 40, 100) / 100;
        _box.MaxWidth = wide;
        if (!_dragging)
        {
            var rest = ActualHeight * Math.Clamp(SubtitleStyle.Number(_scope + "SubBottom", 8), 0, 70) / 100;
            _holder.Margin = new Thickness(0, 0, 0, Math.Max(rest, _controlsHeight));
        }
        var size = Math.Round(Math.Clamp(ActualWidth / 48, 14, 34) * SubtitleStyle.VideoScale(_scope));
        if (Math.Abs(_line.LineFontSize - size) >= 1)
        {
            _line.LineFontSize = size;
        }

        // The box may move without resizing; repaint the glass once layout has settled.
        DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () => LayoutChanged?.Invoke());
    }

    private void Update()
    {
        var cue = _enabled ? _model?.CaptionCue(_cue) : null;
        if (cue is null)
        {
            _cue = null;
            _box.Visibility = Visibility.Collapsed;
            if (!_dragging)
            {
                _grip.Visibility = Visibility.Collapsed;
            }

            return;
        }

        if (!ReferenceEquals(cue, _cue))
        {
            _cue = cue;
            _line.PlainText = cue.Text;
            _line.IsActive = true;
        }

        if (!ReferenceEquals(_line.Segments, cue.Segments))
        {
            _line.Segments = cue.Segments;
        }

        if (_line.Translation != cue.Translation)
        {
            _line.Translation = cue.Translation;
        }

        _box.Visibility = Visibility.Visible;
    }
}
