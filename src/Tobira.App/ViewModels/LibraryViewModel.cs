using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using Tobira.Core.Library;
using Tobira.Services;

namespace Tobira.ViewModels;

/// <summary>One library page at a time: each section loads only its own content.</summary>
public sealed partial class LibraryViewModel : ObservableObject
{
    private readonly ILibraryRepository _library;
    private readonly FeedUpdater _feeds;
    private IReadOnlyList<LibraryShow> _shows = Array.Empty<LibraryShow>();
    private IReadOnlyList<LibraryEpisode> _episodes = Array.Empty<LibraryEpisode>();

    public LibraryViewModel(ILibraryRepository library, FeedUpdater feeds)
    {
        _library = library;
        _feeds = feeds;
    }

    public string Section { get; set; } = "shows";

    public LibraryOrder Order { get; set; }

    public string Filter { get; set; } = string.Empty;

    public ObservableCollection<LibraryShowItem> Subscriptions { get; } = new();

    public ObservableCollection<EpisodeItem> Episodes { get; } = new();

    /// <summary>The Today section: episodes grouped by the day they came out.</summary>
    public ObservableCollection<DayGroup> Days { get; } = new();

    [ObservableProperty]
    public partial bool IsBusy { get; set; }

    [ObservableProperty]
    public partial string EmptyMessage { get; set; } = string.Empty;

    public bool HasEmptyMessage => EmptyMessage.Length > 0;

    partial void OnEmptyMessageChanged(string value) => OnPropertyChanged(nameof(HasEmptyMessage));

    /// <summary>True when at least one subscription exists (export needs something to write).</summary>
    public bool HasSubscriptions => _shows.Count > 0;

    [ObservableProperty]
    public partial string ErrorMessage { get; set; } = string.Empty;

    [ObservableProperty]
    public partial bool HasError { get; set; }

    public async Task RefreshAsync(CancellationToken cancellationToken = default)
    {
        IsBusy = true;
        HasError = false;
        try
        {
            if (Section == "shows")
            {
                _shows = await _library.GetSubscriptionsAsync(cancellationToken);
            }
            else
            {
                _episodes = Section switch
                {
                    "saved" => await _library.GetFavoritesAsync(cancellationToken),
                    "history" => await _library.GetHistoryAsync(200, cancellationToken),
                    "updates" => await _library.GetRecentEpisodesAsync(DateTimeOffset.UtcNow.AddDays(-30), cancellationToken),
                    "today" => await _library.GetRecentEpisodesAsync(TodayFeed.WindowStart(DateTimeOffset.Now), cancellationToken),
                    "latest" => await _library.GetLatestPerShowAsync(cancellationToken),
                    "downloads" => await _library.GetDownloadedAsync(cancellationToken),
                    _ => Array.Empty<LibraryEpisode>(),
                };
            }

            Apply();
        }
        catch (Exception ex) when (ex is InvalidOperationException or IOException or System.Data.Common.DbException)
        {
            ShowError(L.T("LibraryLoadFailed"));
        }
        finally
        {
            IsBusy = false;
        }
    }

    /// <summary>Asks the feeds of the subscriptions for new episodes, then reloads.</summary>
    public async Task CheckFeedsAsync()
    {
        IsBusy = true;
        var summary = await _feeds.RefreshAsync();
        await RefreshAsync();
        if (summary.Failed > 0)
        {
            ShowError(L.F("FeedsFailed", summary.Failed));
        }
    }

    /// <summary>Applies the current order and filter to what is already loaded.</summary>
    public void Apply()
    {
        Subscriptions.Clear();
        Episodes.Clear();
        Days.Clear();
        int total;
        if (Section == "shows")
        {
            total = _shows.Count;
            foreach (var show in LibrarySort.Apply(_shows, Order, Filter, s => s.Title, s => s.ArtistName, s => s.SubscribedAt))
            {
                Subscriptions.Add(new LibraryShowItem(show));
            }
        }
        else if (Section == "today")
        {
            total = _episodes.Count;
            var now = DateTimeOffset.Now;
            var today = DateOnly.FromDateTime(now.DateTime);
            var visible = LibrarySort.Apply(_episodes, LibraryOrder.Default, Filter, e => e.Title, e => e.ShowTitle, e => e.PublishedAt);
            foreach (var day in TodayFeed.Group(visible, e => e.PublishedAt, now))
            {
                // Days without episodes are not listed.
                if (day.Items.Count > 0)
                {
                    Days.Add(new DayGroup(day.Day, today, day.Items.Select(Make)));
                }
            }
        }
        else
        {
            total = _episodes.Count;
            foreach (var episode in LibrarySort.Apply(_episodes, Order, Filter, e => e.Title, e => e.ShowTitle, e => e.PublishedAt))
            {
                Episodes.Add(Make(episode));
            }
        }

        var listed = Subscriptions.Count + Episodes.Count + Days.Sum(d => d.Items.Count);
        EmptyMessage = listed > 0
            ? string.Empty
            : total > 0
                ? L.T("NoMatches")
                : L.T(Section switch
                {
                    "saved" => "NoFavorites",
                    "history" => "NoHistory",
                    "updates" => "NoUpdates",
                    "today" => "NoToday",
                    "latest" => "NoLatest",
                    "downloads" => "NoDownloads",
                    _ => "NoSubscriptions",
                });
    }

    private EpisodeItem Make(LibraryEpisode episode) => new(episode)
    {
        IsPlayed = episode.IsPlayed,
        IsFavorite = episode.IsFavorite,
        RemoveVisibility = Section == "history" ? Microsoft.UI.Xaml.Visibility.Visible : Microsoft.UI.Xaml.Visibility.Collapsed,
    };

    public async Task RemoveFromHistoryAsync(EpisodeItem item, CancellationToken cancellationToken = default)
    {
        await _library.RemoveFromHistoryAsync(item.EpisodeId, cancellationToken);
        await RefreshAsync(cancellationToken);
    }

    public async Task TogglePlayedAsync(EpisodeItem item, CancellationToken cancellationToken = default)
    {
        var next = !item.IsPlayed;
        await _library.MarkPlayedAsync(item.EpisodeId, next, cancellationToken);
        item.IsPlayed = next;
    }

    public async Task ToggleFavoriteAsync(EpisodeItem item, CancellationToken cancellationToken = default)
    {
        var next = await _library.ToggleFavoriteAsync(item.EpisodeId, cancellationToken);
        item.IsFavorite = next;
        if (!next && Section == "saved")
        {
            await RefreshAsync(cancellationToken);
        }
    }

    public void ShowError(string message)
    {
        ErrorMessage = message;
        HasError = true;
    }
}
