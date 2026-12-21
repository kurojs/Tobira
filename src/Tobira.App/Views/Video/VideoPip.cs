using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Tobira.Services;
using Tobira.Views.Settings;
using Windows.Graphics;

namespace Tobira.Views.Video;

/// <summary>Picture-in-picture: the video in its own always-on-top window, independent from the transcript popup.</summary>
internal sealed partial class VideoPip : Window
{
    private static VideoPip? _open;

    private readonly PlaybackService _playback = App.Services.GetRequiredService<PlaybackService>();
    private readonly VideoSubtitles _subs = new("pip");
    private readonly VideoView _video = new() { Ambient = true };
    private readonly VideoBar _bar;
    private readonly IdleHider _hider;
    private readonly OverlappedPresenter _frame;

    public static async Task OpenAsync()
    {
        var playback = App.Services.GetRequiredService<PlaybackService>();
        await playback.SetVideoRequestedAsync(true);
        if (!playback.CanShowVideo)
        {
            return;
        }

        VideoHost.CloseScreen?.Invoke();
        _open ??= new VideoPip();
        if (_open._frame.State == OverlappedPresenterState.Minimized)
        {
            _open._frame.Restore();
        }

        _open.Activate();
    }

    private VideoPip()
    {
        Title = "Tobira PiP";
        AppWindow.SetIcon("Assets/AppIcon.ico");
        ExtendsContentIntoTitleBar = true;
        _frame = (OverlappedPresenter)AppWindow.Presenter;
        _frame.IsAlwaysOnTop = true;
        _frame.IsMaximizable = false;
        _frame.SetBorderAndTitleBar(true, false);

        AppWindow.Resize(new SizeInt32(SubtitleStyle.Number("pipW", 640), SubtitleStyle.Number("pipH", 360)));

        _bar = new VideoBar(new VideoBarActions
        {
            Scope = "pip",
            Back = OpenPlayer,
            BackGlyph = "\uE944",
            BackKey = "VideoOpenPlayer",
            Minimize = () => _frame.Minimize(),
            Close = Close,
            Full = ToggleFullScreen,
        });
        if (App.MainWindow is MainWindow owner)
        {
            _bar.ReadVolume = () => owner.PlayerVolume;
            _bar.WriteVolume = value => owner.PlayerVolume = value;
        }
        var root = new Grid { RequestedTheme = ElementTheme.Dark, Background = new SolidColorBrush(Microsoft.UI.Colors.Black) };
        root.Children.Add(_video);
        root.Children.Add(_subs);
        root.Children.Add(_bar);
        Content = root;
        SetTitleBar(_bar.DragArea);
        root.DoubleTapped += (_, e) =>
        {
            if (ReferenceEquals(e.OriginalSource, _bar.DragArea) || e.OriginalSource is Microsoft.UI.Xaml.Controls.SwapChainPanel)
            {
                ToggleFullScreen();
            }
        };
        var escape = new KeyboardAccelerator { Key = Windows.System.VirtualKey.Escape };
        escape.Invoked += (_, e) =>
        {
            if (IsFullScreen)
            {
                e.Handled = true;
                ToggleFullScreen();
            }
        };
        root.KeyboardAccelerators.Add(escape);
        root.KeyboardAcceleratorPlacementMode = KeyboardAcceleratorPlacementMode.Hidden;
        // Below this the buttons of the panel no longer fit.
        root.Loaded += (_, _) =>
        {
            _frame.PreferredMinimumWidth = (int)(360 * root.XamlRoot.RasterizationScale);
            _frame.PreferredMinimumHeight = (int)(202 * root.XamlRoot.RasterizationScale);
        };

        _video.Panes = () => [.. _bar.Panes(_video), .. new[] { _subs.Pane(_video) }.OfType<(Windows.Foundation.Rect, float, GlassStyle)>()];
        _subs.LayoutChanged += () =>
        {
            _video.Redraw();
        };
        _bar.Skin.Changed += _video.Redraw;

        _hider = new IdleHider(root, () => _bar.Busy, show =>
        {
            _bar.SetShown(show);
            _subs.SetControlsHeight(_bar.ControlsHeight);
            _video.Redraw();
        });
        _bar.SizeChanged += (_, _) => DispatcherQueue.TryEnqueue(() => _subs.SetControlsHeight(_bar.ControlsHeight));
        _bar.DockChanged += () =>
        {
            _video.Margin = _subs.Margin = new Thickness(0, 0, 0, _bar.DockHeight);
            _subs.SetControlsHeight(_bar.ControlsHeight);
            _video.Redraw();
        };
        _playback.VideoChanged += OnVideoChanged;
        if (App.MainWindow is { } main)
        {
            main.Closed += OnMainClosed;
        }

        _bar.Start();
        _subs.Start();
        _hider.Wake();
        VideoHost.PipOpen = true;
        VideoHost.ClosePip = Close;
        VideoHost.Raise();
        AppWindow.Closing += (_, _) => SaveSize();
        Closed += (_, _) =>
        {
            _open = null;
            _playback.SetVideoFullQuality(false);
            VideoHost.PipOpen = false;
            VideoHost.ClosePip = null;
            VideoHost.Raise();
            _hider.Stop();
            _bar.Stop();
            _subs.Stop();
            _playback.VideoChanged -= OnVideoChanged;
            if (App.MainWindow is { } host)
            {
                host.Closed -= OnMainClosed;
            }
        };
    }

    private bool IsFullScreen => AppWindow.Presenter.Kind == AppWindowPresenterKind.FullScreen;

    /// <summary>The floating window takes the whole monitor, and goes back to the size it had.</summary>
    private void ToggleFullScreen()
    {
        if (IsFullScreen)
        {
            AppWindow.SetPresenter(_frame);
        }
        else
        {
            SaveSize();
            AppWindow.SetPresenter(AppWindowPresenterKind.FullScreen);
        }

        _bar.SetFullScreen(IsFullScreen);
        _playback.SetVideoFullQuality(IsFullScreen);
    }

    /// <summary>Only the floating size is remembered, not the minimized or full screen one.</summary>
    private void SaveSize()
    {
        if (!IsFullScreen && _frame.State == OverlappedPresenterState.Restored)
        {
            UiState.Settings.Put("pipW", AppWindow.Size.Width.ToString());
            UiState.Settings.Put("pipH", AppWindow.Size.Height.ToString());
        }
    }

    private void OpenPlayer()
    {
        Close();
        App.MainWindow?.Activate();
        _ = (App.MainWindow as MainWindow)!.OpenVideoAsync();
    }

    private void OnMainClosed(object sender, WindowEventArgs args) => Close();

    private void OnVideoChanged(object? sender, EventArgs e)
    {
        if (!_playback.VideoRequested || !_playback.CanShowVideo)
        {
            DispatcherQueue.TryEnqueue(Close);
        }
    }
}
