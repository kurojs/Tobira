using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Tobira.Services;
using Tobira.ViewModels;
using Tobira.Views.Settings;
using Windows.UI;

namespace Tobira.Views.Video;

/// <summary>Progress line over one row of buttons; floats as glass over the picture or sits solid below it.</summary>
internal sealed partial class VideoPanel : Grid
{
    private const double Size = 40;

    private readonly PlaybackService _playback = App.Services.GetRequiredService<PlaybackService>();
    private readonly PlayerViewModel _player = App.Services.GetRequiredService<PlayerViewModel>();
    private readonly Slider _seek = new() { StepFrequency = 1, IsThumbToolTipEnabled = false };
    private readonly Slider _volume = new() { Width = 80, Maximum = 100, VerticalAlignment = VerticalAlignment.Center };
    private readonly FontIcon _volumeIcon = new() { Glyph = "\uE767", FontSize = 18 };
    private readonly FontIcon _playIcon = new() { FontSize = 20 };
    private readonly TextBlock _time = new() { FontSize = 13 };
    private readonly TextBlock _backSeconds = Digits();
    private readonly TextBlock _forwardSeconds = Digits();
    private readonly StackPanel _right = new() { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
    private readonly VideoSkin _skin;
    private readonly string _scope;
    private readonly Func<Func<double>?> _read;
    private readonly Button _back;
    private readonly Button _forward;
    private readonly Button _play;
    private readonly Button _speaker;
    private readonly Button _captions;
    private readonly Button? _full;
    private readonly StackPanel _stack = new();
    private bool _remaining;
    private bool _syncing;

    public VideoPanel(VideoBarActions a, VideoSkin skin, Func<Func<double>?> read, Func<Action<double>?> write)
    {
        _skin = skin;
        _scope = a.Scope;
        _read = read;
        VerticalAlignment = VerticalAlignment.Bottom;
        _time.Foreground = _volumeIcon.Foreground = _playIcon.Foreground = skin.Strong;

        _back = Skip(_backSeconds, mirrored: true, () => _playback.Skip(-_playback.SkipSeconds));
        _forward = Skip(_forwardSeconds, mirrored: false, () => _playback.Skip(_playback.SkipSeconds));
        _play = skin.Icon(string.Empty, "PlayPause", Size, () => _ = _player.TogglePlayPauseAsync());
        _play.Content = _playIcon;
        var center = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12 };
        center.Children.Add(_back);
        center.Children.Add(_play);
        center.Children.Add(_forward);

        var time = skin.Icon(string.Empty, "VideoTimeHint", Size, () =>
        {
            _remaining = !_remaining;
            Sync();
        });
        time.Content = _time;
        time.Width = double.NaN;
        time.Padding = new Thickness(6, 0, 6, 0);
        time.HorizontalAlignment = HorizontalAlignment.Left;

        _speaker = skin.Icon(string.Empty, "BtnVolume", Size, () => { });
        _speaker.Content = _volumeIcon;
        _right.Children.Add(_speaker);
        _right.Children.Add(_volume);

        var speed = skin.Icon("\uEC4A", "PlaybackSpeed", Size, () => { });
        var speeds = Tracked(new MenuFlyout());
        foreach (var value in new[] { 0.75, 1.0, 1.25, 1.5, 2.0, 3.0 })
        {
            var entry = new MenuFlyoutItem { Text = $"{value:0.##}x" };
            entry.Click += (_, _) => _player.SetSpeed(value);
            speeds.Items.Add(entry);
        }

        speed.Flyout = speeds;
        _right.Children.Add(speed);

        _captions = skin.Icon("\uE8BD", "St_VideoSubs", Size, () => { });
        var captions = Tracked(new Flyout());
        captions.Opening += (_, _) => captions.Content = CaptionOptions(captions.Hide);
        _captions.Flyout = captions;
        _right.Children.Add(_captions);

        if (a.Full is { } full)
        {
            _full = skin.Icon("\uE740", "VideoFullScreen", Size, full);
            _right.Children.Add(_full);
        }

        var buttons = new Grid();
        buttons.ColumnDefinitions.Add(new ColumnDefinition());
        buttons.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        buttons.ColumnDefinitions.Add(new ColumnDefinition());
        Grid.SetColumn(center, 1);
        Grid.SetColumn(_right, 2);
        buttons.Children.Add(time);
        buttons.Children.Add(center);
        buttons.Children.Add(_right);

        _stack.Children.Add(_seek);
        _stack.Children.Add(buttons);
        Children.Add(_stack);
        SetCompact(false);

        Thin(_seek, skin.Strong);
        Thin(_volume, skin.Strong);
        _seek.AddHandler(PointerPressedEvent, new PointerEventHandler((_, _) => _player.IsSeeking = true), true);
        _seek.AddHandler(PointerReleasedEvent, new PointerEventHandler((_, _) => Seek()), true);
        _seek.AddHandler(PointerCaptureLostEvent, new PointerEventHandler((_, _) => Seek()), true);
        _seek.KeyUp += (_, _) => _player.SeekFromSlider(_seek.Value);
        _volume.ValueChanged += (_, e) =>
        {
            _volumeIcon.Glyph = e.NewValue <= 0 ? "\uE74F" : e.NewValue < 34 ? "\uE993" : e.NewValue < 67 ? "\uE994" : "\uE767";
            if (!_syncing)
            {
                write()?.Invoke(e.NewValue);
            }
        };

        // Narrow pictures lose, in order: the volume line (it moves into the speaker's flyout), then the time.
        SizeChanged += (_, e) =>
        {
            FitVolume(e.NewSize.Width >= 648);
            var roomy = e.NewSize.Width >= 488;
            time.Visibility = roomy ? Visibility.Visible : Visibility.Collapsed;
            buttons.ColumnDefinitions[0].Width = roomy ? new GridLength(1, GridUnitType.Star) : new GridLength(0);
        };
    }

    /// <summary>A menu or the volume flyout is open.</summary>
    public bool MenuOpen { get; private set; }

    private bool SubtitlesOn => SubtitleStyle.Text(_scope + "Subs", "true") == "true";

    /// <summary>Short pictures take a lower panel, which leaves room for the subtitles.</summary>
    public void SetCompact(bool compact)
    {
        Padding = compact ? new Thickness(12, 4, 12, 8) : new Thickness(12, 10, 12, 12);
        _stack.Spacing = compact ? 0 : 6;
    }

    public void FocusPlay() => _play.Focus(FocusState.Programmatic);

    public void SetFullScreen(bool full)
    {
        if (_full?.Content is FontIcon icon)
        {
            icon.Glyph = full ? "\uE73F" : "\uE740";
        }
    }

    /// <summary>Re-reads what the settings and the main player can change.</summary>
    public void Refresh()
    {
        _syncing = true;
        _volume.Value = _read()?.Invoke() ?? 100;
        _syncing = false;
        _captions.Opacity = SubtitlesOn ? 1 : 0.45;
        var seconds = _playback.SkipSeconds;
        _backSeconds.Text = _forwardSeconds.Text = seconds.ToString(System.Globalization.CultureInfo.CurrentCulture);
        VideoSkin.SetName(_back, L.F("Back15", seconds));
        VideoSkin.SetName(_forward, L.F("Forward15", seconds));
        Sync();
    }

    public void Sync()
    {
        _playIcon.Glyph = _player.PlayGlyph;
        var left = TimeSpan.FromSeconds(Math.Max(0, _player.DurationSeconds - _player.PositionSeconds));
        var end = _remaining ? "-" + left.ToString(left.TotalHours >= 1 ? @"h\:mm\:ss" : @"m\:ss") : _player.DurationText;
        _time.Text = $"{_player.PositionText} / {end}";
        _seek.Maximum = Math.Max(1, _player.DurationSeconds);
        if (!_player.IsSeeking)
        {
            _seek.Value = _player.PositionSeconds;
        }
    }

    /// <summary>On or off and the size of the line, the same values the Settings page edits.</summary>
    private StackPanel CaptionOptions(Action close)
    {
        var options = new StackPanel { Spacing = 12, MinWidth = 220 };
        var on = new ToggleSwitch { Header = L.T("St_VideoSubs"), IsOn = SubtitlesOn };
        on.Toggled += (_, _) => UiState.Settings.Put(_scope + "Subs", on.IsOn ? "true" : "false");
        options.Children.Add(on);

        var custom = SettingsUi.Slide(50, 200, SubtitleStyle.Number(_scope + "SubScale", 100),
            v => UiState.Settings.Put(_scope + "SubScale", v.ToString(System.Globalization.CultureInfo.InvariantCulture)), 5);
        custom.Header = L.T("St_VideoSubScale");
        var sizes = new RadioButtons { Header = L.T("St_VideoSubSize") };
        foreach (var size in SubtitleStyle.VideoSizes)
        {
            sizes.Items.Add(L.T("St_VideoSubSize_" + size));
        }

        sizes.SelectedIndex = SubtitleStyle.VideoSize(_scope);
        custom.Visibility = SubtitleStyle.VideoSizes[sizes.SelectedIndex] == "custom" ? Visibility.Visible : Visibility.Collapsed;
        sizes.SelectionChanged += (_, _) =>
        {
            if (sizes.SelectedIndex >= 0)
            {
                var size = SubtitleStyle.VideoSizes[sizes.SelectedIndex];
                custom.Visibility = size == "custom" ? Visibility.Visible : Visibility.Collapsed;
                UiState.Settings.Put(_scope + "SubSize", size);
            }
        };
        options.Children.Add(sizes);
        options.Children.Add(custom);

        var more = new HyperlinkButton { Content = L.T("St_VideoSubMore"), Padding = new Thickness(0) };
        more.Click += (_, _) =>
        {
            close();
            (App.MainWindow as MainWindow)?.OpenSubtitleSettings(_scope);
        };
        options.Children.Add(more);
        return options;
    }

    private void FitVolume(bool inline)
    {
        if (inline == (_speaker.Flyout is null))
        {
            return;
        }

        if (inline)
        {
            ((Flyout)_speaker.Flyout!).Content = null;
            _speaker.Flyout = null;
            _right.Children.Insert(1, _volume);
        }
        else
        {
            _right.Children.Remove(_volume);
            var flyout = Tracked(new Flyout());
            flyout.Content = _volume;
            _speaker.Flyout = flyout;
        }
    }

    private T Tracked<T>(T flyout)
        where T : FlyoutBase
    {
        flyout.Opened += (_, _) => MenuOpen = true;
        flyout.Closed += (_, _) => MenuOpen = false;
        return flyout;
    }

    /// <summary>A circular arrow with the configured number of seconds inside.</summary>
    private Button Skip(TextBlock seconds, bool mirrored, Action click)
    {
        var arrow = new FontIcon
        {
            Glyph = "\uE72C",
            FontSize = 22,
            RenderTransformOrigin = new Windows.Foundation.Point(0.5, 0.5),
            RenderTransform = new ScaleTransform { ScaleX = mirrored ? -1 : 1 },
        };
        seconds.Foreground = arrow.Foreground = _skin.Strong;
        var content = new Grid();
        content.Children.Add(arrow);
        content.Children.Add(seconds);
        var button = _skin.Icon(string.Empty, null, Size, click);
        button.Content = content;
        return button;
    }

    private static TextBlock Digits() => new()
    {
        FontSize = 8,
        FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
        HorizontalAlignment = HorizontalAlignment.Center,
        VerticalAlignment = VerticalAlignment.Center,
    };

    /// <summary>A plain line instead of the accent-colored slider.</summary>
    private static void Thin(Slider slider, SolidColorBrush line)
    {
        var rest = new SolidColorBrush(Color.FromArgb(80, 128, 128, 128));
        foreach (var state in new[] { "", "PointerOver", "Pressed" })
        {
            slider.Resources["SliderTrackValueFill" + state] = line;
            slider.Resources["SliderThumbBackground" + state] = line;
            slider.Resources["SliderTrackFill" + state] = rest;
        }

        slider.Resources["SliderOuterThumbBackground"] = line;
    }

    private void Seek()
    {
        if (_player.IsSeeking)
        {
            _player.SeekFromSlider(_seek.Value);
        }
    }
}
