using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Tobira.Services;
using Windows.Foundation;

namespace Tobira.Views.Video;

/// <summary>
/// Full-window video: the picture on black with solid bars docked to the top and bottom edges, which hide while the
/// pointer rests. It is one of the places that draw video. Closing keeps the sound going.
/// </summary>
public sealed partial class VideoScreen : Grid
{
    private readonly PlaybackService _playback = App.Services.GetRequiredService<PlaybackService>();
    private readonly VideoView _video = new() { Ambient = true };
    private readonly ProgressRing _loading = new() { Width = 48, Height = 48, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
    private readonly VideoSubtitles _subs = new();
    private readonly VideoBar _bar;
    private readonly IdleHider _hider;

    /// <summary>Raised after the screen closed, so the window can restore its title bar.</summary>
    public event EventHandler? Closed;

    public Func<double>? ReadVolume { get => _bar.ReadVolume; set => _bar.ReadVolume = value; }

    public Action<double>? WriteVolume { get => _bar.WriteVolume; set => _bar.WriteVolume = value; }

    /// <summary>Strip at the top that drags the window while the screen is open.</summary>
    public Border DragArea => _bar.DragArea;

    public bool IsOpen => Visibility == Visibility.Visible;

    public VideoScreen()
    {
        RequestedTheme = ElementTheme.Dark;
        Background = new SolidColorBrush(Microsoft.UI.Colors.Black);
        Visibility = Visibility.Collapsed;

        _bar = new VideoBar(new VideoBarActions
        {
            Back = Close,
            ReserveRight = 150,
            Pip = () => _ = OpenPipAsync(),
            Full = () => Present(AppWindowPresenterKind.FullScreen),
        });
        _hider = new IdleHider(this, () => _bar.Busy, show =>
        {
            _bar.SetShown(show);
            PlaceSubtitles();
            _video.Redraw();
        });

        Children.Add(_video);
        Children.Add(_loading);
        Children.Add(_subs);
        Children.Add(_bar);
        _bar.SizeChanged += (_, _) => PlaceSubtitles();
        _bar.DockChanged += () =>
        {
            _video.Margin = _subs.Margin = new Thickness(0, 0, 0, _bar.DockHeight);
            PlaceSubtitles();
            _video.Redraw();
        };

        _video.Panes = () => [.. _bar.Panes(_video), .. new[] { _subs.Pane(_video) }.OfType<(Rect, float, GlassStyle)>()];
        _subs.LayoutChanged += () =>
        {
            _video.Redraw();
        };
        SizeChanged += (_, _) => FitPresenter();
        _bar.Skin.Changed += _video.Redraw;
        VideoHost.CloseScreen = Close;

        DoubleTapped += (_, e) =>
        {
            if (!Inside(e.OriginalSource as DependencyObject, _bar))
            {
                Present(AppWindowPresenterKind.FullScreen);
            }
        };
        _playback.VideoChanged += (_, _) => DispatcherQueue.TryEnqueue(OnVideoChanged);
    }

    public void Open(bool fullScreen = false)
    {
        VideoHost.ClosePip?.Invoke();
        VideoHost.ScreenOpen = true;
        VideoHost.Raise();
        Visibility = Visibility.Visible;
        FitPresenter();
        _bar.Start();
        _subs.Start();
        OnVideoChanged();
        _hider.Wake();
        _bar.FocusPlay();
        if (fullScreen && App.MainWindow?.AppWindow is { } window && window.Presenter.Kind != AppWindowPresenterKind.FullScreen)
        {
            window.SetPresenter(AppWindowPresenterKind.FullScreen);
        }
    }

    public void Close()
    {
        if (!IsOpen)
        {
            return;
        }

        _hider.Stop();
        _bar.Stop();
        _subs.Stop();
        Visibility = Visibility.Collapsed;
        VideoHost.ScreenOpen = false;
        VideoHost.Raise();
        App.MainWindow?.AppWindow.SetPresenter(AppWindowPresenterKind.Default);
        _playback.SetVideoFullQuality(false);
        Closed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Full screen has no caption buttons to avoid and is worth the full resolution.</summary>
    private void FitPresenter()
    {
        var full = App.MainWindow?.AppWindow.Presenter.Kind == AppWindowPresenterKind.FullScreen;
        _bar.SetTopInset(full ? 0 : 36);
        _bar.SetFullScreen(full);
        _playback.SetVideoFullQuality(full && IsOpen);
    }

    private async Task OpenPipAsync()
    {
        Close();
        await VideoPip.OpenAsync();
    }

    private void OnVideoChanged()
    {
        if (!IsOpen)
        {
            return;
        }

        if (!_playback.VideoRequested || !_playback.CanShowVideo)
        {
            Close();
            return;
        }

        _loading.IsActive = !_playback.HasVideo;
    }

    /// <summary>While the bar is on screen the subtitles move above it; 0 means it is hidden.</summary>
    private void PlaceSubtitles() =>
        _subs.SetControlsHeight(_bar.ControlsHeight);

    private static bool Inside(DependencyObject? node, DependencyObject root)
    {
        while (node is not null)
        {
            if (ReferenceEquals(node, root))
            {
                return true;
            }

            node = VisualTreeHelper.GetParent(node);
        }

        return false;
    }

    private static void Present(AppWindowPresenterKind kind)
    {
        if (App.MainWindow?.AppWindow is { } window)
        {
            window.SetPresenter(window.Presenter.Kind == kind ? AppWindowPresenterKind.Default : kind);
        }
    }
}
