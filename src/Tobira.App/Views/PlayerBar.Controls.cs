using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Tobira.Core.Library;
using Tobira.Services;

namespace Tobira.Views;

public sealed partial class PlayerBar
{
    private void InitControls()
    {
        var library = App.Services.GetRequiredService<ILibraryRepository>();
        var playback = App.Services.GetRequiredService<PlaybackService>();
        var settings = UiState.Settings;
        playback.Volume = int.TryParse(settings.Text("volume"), out var v) ? v / 100.0 : 1;
        VolumeSlider.Value = playback.Volume * 100;
        VolumeSlider.ValueChanged += (_, e) =>
        {
            playback.Volume = e.NewValue / 100;
            settings.Put("volume", ((int)e.NewValue).ToString());
        };
        async Task Heart()
        {
            var id = playback.Current?.EpisodeId;
            var episode = id is null ? null : await library.GetEpisodeAsync(id);
            UiState.PaintHeart(HeartIcon, episode?.IsFavorite == true);
        }
        HeartButton.Click += async (_, _) =>
        {
            if (playback.Current?.EpisodeId is { } id)
            {
                await library.ToggleFavoriteAsync(id);
                UiState.RaiseFavoriteChanged();
            }
        };
        UiState.FavoriteChanged += (_, _) => DispatcherQueue.TryEnqueue(async () => await Heart());
        ViewModel.PropertyChanged += async (_, e) => { if (e.PropertyName == "Title") await Heart(); };
        void Modes() { ShuffleButton.IsChecked = playback.Shuffle; RepeatButton.IsChecked = playback.Repeat; }
        playback.ModesChanged += (_, _) => Modes();
        void Show()
        {
            foreach (var (id, element) in new (string, FrameworkElement)[] { ("btn:speed", SpeedButton), ("btn:shuffle", ShuffleButton), ("btn:repeat", RepeatButton),
                ("btn:download", DownloadHost), ("btn:volume", VolumeHost), ("btn:favorite", HeartButton) })
            {
                element.Visibility = UiState.Hidden(id) ? Visibility.Collapsed : Visibility.Visible;
            }
        }
        settings.Changed += (_, _) => DispatcherQueue.TryEnqueue(Show);
        Show();
        _ = Heart();

    }
}
