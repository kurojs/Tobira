using System.Globalization;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;
using Tobira.ViewModels;
using Tobira.Views;

namespace Tobira.Pages;

public sealed partial class NowPlayingPage : Page
{
    private bool _attached;

    public NowPlayingPage()
    {
        ViewModel = App.Services.GetRequiredService<NowPlayingViewModel>();
        InitializeComponent();

        Player = App.Services.GetRequiredService<PlayerViewModel>();
        SetMode(_mode);
        UiState.Settings.Changed += (_, _) => DispatcherQueue.TryEnqueue(ApplyBackground);
        ApplyBackground();
        ViewModel.PropertyChanged += (_, e) => { if (e.PropertyName == "TranscriptEnabled") SetMode(_mode); };
        var playback = App.Services.GetRequiredService<Tobira.Services.PlaybackService>();
        ShuffleButton.IsChecked = playback.Shuffle;
        RepeatButton.IsChecked = playback.Repeat;
        _ = ShowHeartAsync();
        ViewModel.PropertyChanged += async (_, e) => { if (e.PropertyName == "Title") await ShowHeartAsync(); };
        _follower = new CueFollower(CueList, ViewModel, "np");
        _attached = true;
        Player.QueueItems.CollectionChanged += OnQueueChanged;
        ViewModel.PropertyChanged += (_, e) => { if (e.PropertyName == "Title") OnQueueChanged(null, null); };
        OnQueueChanged(null, null);
    }

    private readonly HashSet<object> _past = new(ReferenceEqualityComparer.Instance);
    private bool _queuePending;

    // The queue is rebuilt item by item, so refresh once after the burst.
    private void OnQueueChanged(object? sender, System.Collections.Specialized.NotifyCollectionChangedEventArgs? e)
    {
        if (_queuePending)
        {
            return;
        }

        _queuePending = DispatcherQueue.TryEnqueue(async () => await RefreshQueueAsync());
    }

    private async Task RefreshQueueAsync()
    {
        _queuePending = false;
        var queue = App.Services.GetRequiredService<Tobira.Services.PlaybackService>().Queue;
        var history = await App.Services.GetRequiredService<Tobira.Core.Library.ILibraryRepository>().GetHistoryAsync(8);
        var items = queue.Items.ToList();
        var current = queue.CurrentIndex;
        var playing = current >= 0 && current < items.Count ? items[current] : null;

        var past = new QueueGroup(L.T("QueueHistory"));
        // Oldest first, so the most recent sits right above what is playing.
        past.AddRange(history.Where(h => h.EpisodeId != playing?.EpisodeId)
            .Take(5)
            .Reverse()
            .Select(h => new EpisodeItem(h).ToQueueItem(h.ShowTitle, h.ImageUrl ?? h.ShowArtworkUrl)));
        var now = new QueueGroup(L.T("QueueNow"));
        if (playing is not null)
        {
            now.Add(playing);
        }

        var next = new QueueGroup(L.T("QueueNext"));
        next.AddRange(items.Skip(current + 1));

        _past.Clear();
        _past.UnionWith(past);
        var source = new Microsoft.UI.Xaml.Data.CollectionViewSource
        {
            IsSourceGrouped = true,
            Source = new[] { past, now, next }.Where(g => g.Count > 0).ToList(),
        };
        QueuePane.ItemsSource = source.View;
        if (playing is not null)
        {
            QueuePane.ScrollIntoView(playing, ScrollIntoViewAlignment.Leading);
        }
    }

    private void Queue_ContainerContentChanging(ListViewBase sender, ContainerContentChangingEventArgs args) =>
        args.ItemContainer.Opacity = _past.Contains(args.Item) ? 0.5 : 1;

    public NowPlayingViewModel ViewModel { get; }

    public PlayerViewModel Player { get; }

    private static int _mode = 1;

    /// <summary>0 = cover only, 1 = cover and transcript, 2 = cover and queue.</summary>
    private void SetMode(int mode)
    {
        _mode = mode;
        var hasText = UiState.Settings.TranscriptionEnabled;
        TextMode.Visibility = hasText ? Visibility.Visible : Visibility.Collapsed;
        if (mode == 1 && !hasText)
        {
            mode = 0;
        }

        Grid.SetColumnSpan(LeftPane, mode == 0 ? 2 : 1);
        LeftPane.HorizontalAlignment = mode == 0 ? HorizontalAlignment.Center : HorizontalAlignment.Stretch;
        RightPane.Visibility = mode == 1 ? Visibility.Visible : Visibility.Collapsed;
        QueuePane.Visibility = mode == 2 ? Visibility.Visible : Visibility.Collapsed;
        CoverMode.IsChecked = mode == 0;
        TextMode.IsChecked = mode == 1;
        QueueMode.IsChecked = mode == 2;
    }

    private async Task ShowHeartAsync()
    {
        var id = App.Services.GetRequiredService<Tobira.Services.PlaybackService>().Current?.EpisodeId;
        var episode = id is null ? null : await App.Services.GetRequiredService<Tobira.Core.Library.ILibraryRepository>().GetEpisodeAsync(id);
        UiState.PaintHeart(HeartIcon, episode?.IsFavorite == true);
    }

    private async void Heart_Click(object sender, RoutedEventArgs e)
    {
        if (App.Services.GetRequiredService<Tobira.Services.PlaybackService>().Current?.EpisodeId is { } id)
        {
            await App.Services.GetRequiredService<Tobira.Core.Library.ILibraryRepository>().ToggleFavoriteAsync(id);
            UiState.RaiseFavoriteChanged();
            await ShowHeartAsync();
        }
    }

    private void Shuffle_Click(object sender, RoutedEventArgs e) =>
        App.Services.GetRequiredService<Tobira.Services.PlaybackService>().SetShuffle(ShuffleButton.IsChecked == true);

    private void Repeat_Click(object sender, RoutedEventArgs e) =>
        App.Services.GetRequiredService<Tobira.Services.PlaybackService>().Repeat = RepeatButton.IsChecked == true;

    private void Mode_Click(object sender, RoutedEventArgs e) =>
        SetMode(int.Parse((string)((FrameworkElement)sender).Tag, CultureInfo.InvariantCulture));

    private async void Queue_ItemClick(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is not Tobira.Core.Playback.QueueItem item)
        {
            return;
        }

        if (!_past.Contains(item))
        {
            await Player.PlayQueueItemAsync(item);
            return;
        }

        // Replaying from history keeps the rest of the queue.
        var playback = App.Services.GetRequiredService<Tobira.Services.PlaybackService>();
        var list = playback.Queue.Items.Where(x => x.EpisodeId != item.EpisodeId).ToList();
        var at = Math.Clamp(playback.Queue.CurrentIndex + 1, 0, list.Count);
        list.Insert(at, item);
        await playback.PlayAsync(list, at);
    }

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        _ = ViewModel.LoadAsync();
    }

    protected override void OnNavigatedFrom(NavigationEventArgs e)
    {
        base.OnNavigatedFrom(e);

        if (_attached)
        {
            _attached = false;
            _follower.Detach();
            Player.QueueItems.CollectionChanged -= OnQueueChanged;
            ViewModel.Dispose();
        }
    }

    private void ApplyBackground()
    {
        var mode = UiState.Settings.Text("npBg", "off");
        ArtworkWash.Visibility = mode == "cover" ? Visibility.Visible : Visibility.Collapsed;
        ArtworkWash.Opacity = int.TryParse(UiState.Settings.Text("npCoverOpacity"), out var cover) ? Math.Clamp(cover, 0, 100) / 100.0 : 0.22;
        CustomWash.Visibility = mode == "custom" ? Visibility.Visible : Visibility.Collapsed;
        CustomWash.Opacity = int.TryParse(UiState.Settings.Text("npOpacity"), out var strength) ? Math.Clamp(strength, 0, 100) / 100.0 : 0.35;
        CustomWash.Background = new Microsoft.UI.Xaml.Media.SolidColorBrush(UiState.Pick("npColor"));
    }

    private readonly CueFollower _follower;

    private void Cue_ItemClick(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is CueItem cue && !_follower.ClickSuppressed)
        {
            _follower.Resume();
            ViewModel.SeekTo(cue.Start);
        }
    }

    private async void Generate_Click(object sender, RoutedEventArgs e) => await ViewModel.GenerateSubtitlesAsync();

    private void CancelGenerate_Click(object sender, RoutedEventArgs e) => ViewModel.CancelGeneration();

    private void Speed_Click(object sender, RoutedEventArgs e)
    {
        if (sender is MenuFlyoutItem { Tag: string tag }
            && double.TryParse(tag, NumberStyles.Float, CultureInfo.InvariantCulture, out var speed))
        {
            ViewModel.SetSpeed(speed);
        }
    }

    private void Seek_Pressed(object sender, Microsoft.UI.Xaml.Input.PointerRoutedEventArgs e)
    {
        ViewModel.IsSeeking = true;
    }

    private void Seek_Released(object sender, Microsoft.UI.Xaml.Input.PointerRoutedEventArgs e)
    {
        if (sender is Slider slider)
        {
            ViewModel.SeekFromSlider(slider.Value);
        }
        else
        {
            ViewModel.IsSeeking = false;
        }
    }

    private async void PlayPause_Click(object sender, RoutedEventArgs e) => await ViewModel.TogglePlayPauseAsync();

    private async void Previous_Click(object sender, RoutedEventArgs e) => await ViewModel.PreviousAsync();

    private async void Next_Click(object sender, RoutedEventArgs e) => await ViewModel.NextAsync();

}

/// <summary>One titled block of the queue view.</summary>
[Microsoft.UI.Xaml.Data.Bindable]
public sealed partial class QueueGroup(string title) : List<object>
{
    public string Title => title;
}
