using System.Globalization;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Tobira.ViewModels;

namespace Tobira.Views;

/// <summary>Global mini-player hosted by <see cref="MainWindow"/>.</summary>
public sealed partial class PlayerBar : UserControl
{
    public PlayerBar()
    {
        ViewModel = App.Services.GetRequiredService<PlayerViewModel>();
        InitializeComponent();
        VolumeSlider.ValueChanged += (_, e) => UpdateVolumeIcon(e.NewValue);
        InitControls();
        UpdateVolumeIcon(VolumeSlider.Value);
        CoverImage.CenterPoint = new System.Numerics.Vector3(28, 28, 0);
    }

    private double _volumeBeforeMute = 100;

    private void UpdateVolumeIcon(double volume) =>
        VolumeIcon.Glyph = volume <= 0 ? "\uE74F" : volume < 34 ? "\uE993" : volume < 67 ? "\uE994" : "\uE767";

    private void Mute_Click(object sender, RoutedEventArgs e)
    {
        if (VolumeSlider.Value > 0)
        {
            _volumeBeforeMute = VolumeSlider.Value;
            VolumeSlider.Value = 0;
        }
        else
        {
            VolumeSlider.Value = _volumeBeforeMute;
        }
    }

    private void Cover_Enter(object sender, RoutedEventArgs e) => ShowCoverHint(true);

    private void Cover_Leave(object sender, RoutedEventArgs e) => ShowCoverHint(false);

    private void ShowCoverHint(bool show)
    {
        CoverHint.Opacity = show ? 1 : 0;
        CoverImage.Scale = show ? new System.Numerics.Vector3(1.12f, 1.12f, 1) : System.Numerics.Vector3.One;
    }

    public PlayerViewModel ViewModel { get; }

    internal double Volume
    {
        get => VolumeSlider.Value;
        set => VolumeSlider.Value = value;
    }

    /// <summary>Raised when the listener taps the artwork or title to open Now Playing.</summary>
    public event EventHandler? OpenNowPlayingRequested;


    private void Shuffle_Click(object sender, RoutedEventArgs e) => App.Services.GetRequiredService<Services.PlaybackService>().SetShuffle(ShuffleButton.IsChecked == true);
    private void Repeat_Click(object sender, RoutedEventArgs e) => App.Services.GetRequiredService<Services.PlaybackService>().Repeat = RepeatButton.IsChecked == true;
    private void Bar_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        // Equal side columns keep the transport centered; the middle one is a bit wider.
        var side = (e.NewSize.Width - 32 - 24) / 3.3;
        TextHost.MaxWidth = Math.Clamp(side - 56 - 24 - 32, 60, 380);
        VolumeSlider.Width = Math.Clamp(side - 188, 48, 120);
    }

    private void More_Opening(object? sender, object e)
    {
        SpeedButton.Text = $"{L.T("PlaybackSpeed")}  \u00B7  {ViewModel.SpeedLabel}";
        DownloadHost.Text = L.T(ViewModel.IsDownloaded ? "RemoveDownload" : "DownloadOffline");
    }


    private void Popup_Click(object sender, RoutedEventArgs e) => TranscriptPopup.Toggle(VolumeSlider);

    private void OpenNowPlaying_Click(object sender, RoutedEventArgs e) => OpenNowPlayingRequested?.Invoke(this, EventArgs.Empty);

    private async void PlayPause_Click(object sender, RoutedEventArgs e) => await ViewModel.TogglePlayPauseAsync();

    private async void Next_Click(object sender, RoutedEventArgs e) => await ViewModel.NextAsync();

    private async void Previous_Click(object sender, RoutedEventArgs e) => await ViewModel.PreviousAsync();



    private void Seek_Pressed(object sender, PointerRoutedEventArgs e) => ViewModel.IsSeeking = true;

    private void Seek_Released(object sender, PointerRoutedEventArgs e)
    {
        if (sender is Slider slider)
        {
            ViewModel.SeekFromSlider(slider.Value);
        }
    }

    private void Speed_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: string tag }
            && double.TryParse(tag, NumberStyles.Float, CultureInfo.InvariantCulture, out var speed))
        {
            ViewModel.SetSpeed(speed);
        }
    }

    private async void Download_Click(object sender, RoutedEventArgs e) => await ViewModel.ToggleDownloadAsync();
}
