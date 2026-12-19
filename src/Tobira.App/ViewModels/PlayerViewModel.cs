using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
using Tobira.Core.Playback;
using Tobira.Services;

namespace Tobira.ViewModels;

/// <summary>
/// Renders <see cref="PlaybackService"/> in the player bar: current episode, transport,
/// position, speed, sleep timer, offline download and the reorderable queue.
/// </summary>
public sealed partial class PlayerViewModel : ObservableObject, IDisposable
{
    private readonly PlaybackService _playback;
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(1) };

    private QueueItem? _lastItem;
    private CancellationTokenSource? _download;
    private bool _applyingPosition;

    public PlayerViewModel(PlaybackService playback)
    {
        _playback = playback;
        _playback.StateChanged += OnStateChanged;
        _playback.PositionChanged += OnPlaybackPositionChanged;
        _playback.Error += OnPlaybackError;

        _timer.Tick += (_, _) => OnTimerTick();
        _timer.Start();

        Sync();
        RefreshPosition();
        RefreshSleep();
    }

    public ObservableCollection<QueueItem> QueueItems { get; } = new();

    /// <summary>Queue split around the current episode, for the right panel.</summary>
    public ObservableCollection<QueueRow> Previous { get; } = new();

    public ObservableCollection<QueueRow> Upcoming { get; } = new();

    [ObservableProperty]
    public partial QueueRow? CurrentRow { get; set; }

    [ObservableProperty]
    public partial bool HasPrevious { get; set; }

    [ObservableProperty]
    public partial bool HasUpcoming { get; set; }

    [ObservableProperty]
    public partial bool HasCurrentRow { get; set; }

    [ObservableProperty]
    public partial bool QueueIsEmpty { get; set; } = true;

    /// <summary>True while the user drags the slider, so position updates do not fight the thumb.</summary>
    public bool IsSeeking { get; set; }

    [ObservableProperty]
    public partial bool IsVisible { get; set; }

    [ObservableProperty]
    public partial string Title { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string Subtitle { get; set; } = string.Empty;

    [ObservableProperty]
    public partial ImageSource? Artwork { get; set; }

    [ObservableProperty]
    public partial bool IsPlaying { get; set; }

    [ObservableProperty]
    public partial string PlayGlyph { get; set; } = "\uE768";

    [ObservableProperty]
    public partial double PositionSeconds { get; set; }

    [ObservableProperty]
    public partial double DurationSeconds { get; set; }

    [ObservableProperty]
    public partial string PositionText { get; set; } = "0:00";

    [ObservableProperty]
    public partial string DurationText { get; set; } = "0:00";

    [ObservableProperty]
    public partial string SpeedLabel { get; set; } = "1.0x";

    [ObservableProperty]
    public partial string SleepLabel { get; set; } = L.T("Sleep");

    [ObservableProperty]
    public partial bool IsSleepRunning { get; set; }

    [ObservableProperty]
    public partial bool IsDownloaded { get; set; }

    [ObservableProperty]
    public partial bool IsDownloading { get; set; }

    [ObservableProperty]
    public partial double DownloadPercent { get; set; }

    [ObservableProperty]
    public partial string DownloadGlyph { get; set; } = "\uE896";

    [ObservableProperty]
    public partial bool HasError { get; set; }

    [ObservableProperty]
    public partial string ErrorMessage { get; set; } = string.Empty;

    public Task TogglePlayPauseAsync() => _playback.TogglePlayPauseAsync();

    public Task NextAsync() => _playback.PlayNextAsync();

    public Task PreviousAsync() => _playback.PlayPreviousAsync();

    public int SkipSeconds => _playback.SkipSeconds;

    public void SkipBack() => _playback.Skip(-_playback.SkipSeconds);

    public void SkipForward() => _playback.Skip(_playback.SkipSeconds);

    public void SetSpeed(double speed)
    {
        _playback.SetSpeed(speed);
        SpeedLabel = $"{_playback.Speed:0.0#}x";
    }

    public void StartSleep(int minutes)
    {
        _playback.StartSleepTimer(TimeSpan.FromMinutes(minutes));
        RefreshSleep();
    }

    public void StopSleep()
    {
        _playback.StopSleepTimer();
        RefreshSleep();
    }

    public void SeekFromSlider(double seconds)
    {
        IsSeeking = false;
        _playback.Seek(TimeSpan.FromSeconds(seconds));
        RefreshPosition();
    }

    public Task PlayQueueItemAsync(QueueItem item)
    {
        var index = _playback.Queue.Items.ToList().FindIndex(entry => entry.EpisodeId == item.EpisodeId);
        return index < 0 ? Task.CompletedTask : _playback.PlayAtAsync(index);
    }

    public void MoveQueueItem(QueueItem item, int offset)
    {
        var items = _playback.Queue.Items;
        var index = items.ToList().FindIndex(entry => entry.EpisodeId == item.EpisodeId);
        if (index < 0)
        {
            return;
        }

        _playback.MoveInQueue(index, index + offset);
    }

    public void RemoveQueueItem(QueueItem item) => _playback.RemoveFromQueue(item.EpisodeId);

    public async Task ToggleDownloadAsync()
    {
        var item = _playback.Current;
        if (item is null || string.IsNullOrWhiteSpace(item.AudioUrl))
        {
            return;
        }

        if (_playback.IsDownloaded(item.EpisodeId))
        {
            _playback.DeleteDownload(item.EpisodeId);
            Sync();
            return;
        }

        _download?.Cancel();
        _download?.Dispose();
        _download = new CancellationTokenSource();

        IsDownloading = true;
        DownloadPercent = 0;
        try
        {
            await _playback.DownloadAsync(
                item,
                new Progress<double>(value => DownloadPercent = value),
                _download.Token);
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException)
        {
            ShowError(L.T("DownloadFailed"));
        }
        finally
        {
            IsDownloading = false;
            Sync();
        }
    }

    partial void OnPositionSecondsChanged(double value)
    {
        if (_applyingPosition || IsSeeking)
        {
            return;
        }

        _playback.Seek(TimeSpan.FromSeconds(value));
        PositionText = Format(TimeSpan.FromSeconds(value));
    }

    private void OnTimerTick()
    {
        _playback.Tick();
        RefreshPosition();
        RefreshSleep();
    }

    private void OnStateChanged(object? sender, EventArgs e) => Sync();

    private void OnPlaybackPositionChanged(object? sender, EventArgs e) => RefreshPosition();

    private void OnPlaybackError(object? sender, string message) => ShowError(message);

    private void Sync()
    {
        var item = _playback.Current;
        var changed = !ReferenceEquals(item, _lastItem);

        if (changed)
        {
            _lastItem = item;
            Title = item?.Title ?? string.Empty;
            Subtitle = item?.ShowTitle ?? string.Empty;
            Artwork = Tobira.ViewModels.Artwork.Load(item?.ArtworkUrl, 96);

            IsVisible = item is not null;
            OnPropertyChanged(nameof(IsVisible));
        }

        if (changed || !QueueItems.SequenceEqual(_playback.Queue.Items))
        {
            RefreshQueue();
        }

        IsPlaying = _playback.IsPlaying;
        PlayGlyph = IsPlaying ? "\uE769" : "\uE768";
        SpeedLabel = $"{_playback.Speed:0.0#}x";

        var downloaded = item is not null && _playback.IsDownloaded(item.EpisodeId);
        if (downloaded != IsDownloaded)
        {
            IsDownloaded = downloaded;
        }

        DownloadGlyph = IsDownloaded ? "\uE74D" : "\uE896";

        RefreshPosition();
        RefreshSleep();
    }

    private void RefreshQueue()
    {
        QueueItems.Clear();
        Previous.Clear();
        Upcoming.Clear();
        QueueRow? current = null;
        var items = _playback.Queue.Items;
        var index = _playback.Queue.CurrentIndex;
        for (var i = 0; i < items.Count; i++)
        {
            QueueItems.Add(items[i]);
            var row = new QueueRow(items[i]);
            if (i < index)
            {
                Previous.Add(row);
            }
            else if (i == index)
            {
                current = row;
            }
            else
            {
                Upcoming.Add(row);
            }
        }

        CurrentRow = current;
        HasCurrentRow = current is not null;
        HasPrevious = Previous.Count > 0;
        HasUpcoming = Upcoming.Count > 0;
        QueueIsEmpty = items.Count == 0;
    }

    /// <summary>Drops everything after the current episode (the current one keeps playing).</summary>
    public void ClearUpcoming()
    {
        foreach (var row in Upcoming.ToList())
        {
            _playback.RemoveFromQueue(row.Item.EpisodeId);
        }
    }

    private void RefreshPosition()
    {
        var position = _playback.Position;
        var duration = _playback.Duration ?? TimeSpan.Zero;

        _applyingPosition = true;
        try
        {
            DurationSeconds = Math.Max(0, duration.TotalSeconds);
            if (!IsSeeking)
            {
                PositionSeconds = Math.Max(0, Math.Min(position.TotalSeconds, DurationSeconds));
                PositionText = Format(position);
            }

            DurationText = Format(duration);
        }
        finally
        {
            _applyingPosition = false;
        }
    }

    private void RefreshSleep()
    {
        IsSleepRunning = _playback.Sleep.IsRunning;
        SleepLabel = IsSleepRunning
            ? $"{L.T("Sleep")} {Format(_playback.Sleep.Remaining)}"
            : L.T("Sleep");
    }

    private static string Format(TimeSpan value) =>
        value.TotalHours >= 1
            ? value.ToString(@"h\:mm\:ss")
            : value.ToString(@"m\:ss");

    private void ShowError(string message)
    {
        ErrorMessage = message;
        HasError = true;
    }

    public void Dispose()
    {
        _timer.Stop();
        _playback.StateChanged -= OnStateChanged;
        _playback.PositionChanged -= OnPlaybackPositionChanged;
        _playback.Error -= OnPlaybackError;
        _download?.Cancel();
        _download?.Dispose();
    }
}
