using CommunityToolkit.Mvvm.ComponentModel;
using Microsoft.UI.Xaml.Media;
using Tobira.Core.Catalog;
using Tobira.Core.Feeds;
using Tobira.Core.Library;

namespace Tobira.ViewModels;

/// <summary>
/// Drives the show page: resolves the feed, refreshes it with conditional GET,
/// caches episodes and exposes subscribe / favorite / played actions.
/// </summary>
public sealed partial class ShowDetailViewModel : ObservableObject
{
    private readonly ICatalogClient _catalog;
    private readonly ILibraryRepository _library;
    private readonly IFeedFetcher _feeds;

    private PodcastShow? _show;
    private long _collectionId;

    public ShowDetailViewModel(ICatalogClient catalog, ILibraryRepository library, IFeedFetcher feeds)
    {
        _catalog = catalog;
        _library = library;
        _feeds = feeds;
    }

    public System.Collections.ObjectModel.ObservableCollection<EpisodeItem> Episodes { get; } = new();

    [ObservableProperty]
    public partial string Title { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string ArtistName { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string Subtitle { get; set; } = string.Empty;

    [ObservableProperty]
    public partial ImageSource? Artwork { get; set; }

    [ObservableProperty]
    public partial bool IsSubscribed { get; set; }

    [ObservableProperty]
    public partial bool IsBusy { get; set; }

    [ObservableProperty]
    public partial bool HasError { get; set; }

    [ObservableProperty]
    public partial string ErrorMessage { get; set; } = string.Empty;

    [ObservableProperty]
    public partial bool HasEpisodes { get; set; }

    [ObservableProperty]
    public partial string SubscribeLabel { get; set; } = L.T("Subscribe");

    public long CollectionId => _collectionId;

    /// <summary>Show artwork URL, used as fallback art for episodes without their own image.</summary>
    public string? ArtworkUrl { get; private set; }

    /// <summary>Entry point from Descubrir: a catalog show that may still need its feed URL.</summary>
    public Task LoadAsync(PodcastShow show, CancellationToken cancellationToken = default)
    {
        _show = show;
        return LoadCoreAsync(show.CollectionId, show, cancellationToken);
    }

    /// <summary>Entry point from Biblioteca: only the local record is known.</summary>
    public Task LoadAsync(LibraryShow show, CancellationToken cancellationToken = default)
    {
        return LoadCoreAsync(
            show.CollectionId,
            new PodcastShow
            {
                CollectionId = show.CollectionId,
                Name = show.Title,
                ArtistName = show.ArtistName,
                FeedUrl = show.FeedUrl,
                ArtworkUrl = show.ArtworkUrl,
            },
            cancellationToken);
    }

    private async Task LoadCoreAsync(long collectionId, PodcastShow show, CancellationToken cancellationToken)
    {
        _collectionId = collectionId;
        Title = show.Name;
        ArtistName = show.ArtistName;
        ArtworkUrl = show.ArtworkUrl;
        Artwork = Tobira.ViewModels.Artwork.Load(show.ArtworkUrl, 240);
        IsSubscribed = await _library.IsSubscribedAsync(collectionId, cancellationToken);
        SubscribeLabel = IsSubscribed ? L.T("Subscribed") : L.T("Subscribe");

        await LoadCachedEpisodesAsync(cancellationToken);

        IsBusy = true;
        ClearError();
        try
        {
            var resolved = await ResolveFeedAsync(show, cancellationToken);
            if (resolved is null)
            {
                SetError(L.T("NoPublicFeed"));
                return;
            }

            _show = resolved;
            await _library.UpsertShowAsync(resolved, cancellationToken);

            Subtitle = resolved.ArtistName;

            var previous = await _library.GetFeedSyncStateAsync(collectionId, cancellationToken);
            var result = await _feeds.FetchAsync(resolved.FeedUrl!, previous, cancellationToken);

            if (result.NotModified)
            {
                await _library.SetFeedSyncStateAsync(collectionId, result.State, cancellationToken);
                return;
            }

            var feed = result.Feed!;
            if (!string.IsNullOrWhiteSpace(feed.ImageUrl) && show.ArtworkUrl is null)
            {
                Artwork = Tobira.ViewModels.Artwork.Load(feed.ImageUrl, 240);
            }

            if (string.IsNullOrWhiteSpace(resolved.ArtistName) && !string.IsNullOrWhiteSpace(feed.Author))
            {
                _show = resolved with { Name = feed.Title, ArtistName = feed.Author };
                await _library.UpsertShowAsync(_show, cancellationToken);
                ArtistName = Subtitle = feed.Author;
            }
            else if (string.IsNullOrWhiteSpace(resolved.Name))
            {
                _show = resolved with { Name = feed.Title };
            }

            ArtworkUrl ??= feed.ImageUrl;
            await _library.SaveEpisodesAsync(collectionId, feed.Episodes, cancellationToken);
            await _library.SetFeedSyncStateAsync(collectionId, result.State, cancellationToken);
            await _library.PatchShowAsync(
                collectionId,
                title: string.IsNullOrWhiteSpace(feed.Title) ? null : feed.Title,
                artworkUrl: feed.ImageUrl,
                feedUrl: resolved.FeedUrl,
                cancellationToken: cancellationToken);

            if (!string.IsNullOrWhiteSpace(feed.Title))
            {
                Title = feed.Title;
            }

            await LoadCachedEpisodesAsync(cancellationToken);
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex) when (ex is FeedException or CatalogException or HttpRequestException)
        {
            SetError(ex is FeedException
                ? L.T("FeedFailed")
                : L.T("CatalogFailed"));
        }
        finally
        {
            IsBusy = false;
        }
    }

    private async Task<PodcastShow?> ResolveFeedAsync(PodcastShow show, CancellationToken cancellationToken)
    {
        if (!string.IsNullOrWhiteSpace(show.FeedUrl))
        {
            return show;
        }

        var fromCatalog = await _catalog.GetShowAsync(show.CollectionId, cancellationToken);
        if (fromCatalog is { FeedUrl: not null })
        {
            return show with { FeedUrl = fromCatalog.FeedUrl };
        }

        return null;
    }

    private async Task LoadCachedEpisodesAsync(CancellationToken cancellationToken)
    {
        var cached = await _library.GetEpisodesAsync(_collectionId, 500, cancellationToken);

        Episodes.Clear();
        foreach (var episode in cached)
        {
            Episodes.Add(new EpisodeItem(episode)
            {
                IsPlayed = episode.IsPlayed,
                IsFavorite = episode.IsFavorite,
            });
        }

        HasEpisodes = Episodes.Count > 0;
    }

    public async Task ToggleSubscriptionAsync(CancellationToken cancellationToken = default)
    {
        if (_show is null)
        {
            return;
        }

        if (IsSubscribed)
        {
            await _library.UnsubscribeAsync(_collectionId, cancellationToken);
            IsSubscribed = false;
            SubscribeLabel = L.T("Subscribe");
            return;
        }

        await _library.SubscribeAsync(_show, cancellationToken);
        IsSubscribed = true;
        SubscribeLabel = L.T("Subscribed");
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
    }

    private void SetError(string message)
    {
        ErrorMessage = message;
        HasError = true;
    }

    private void ClearError()
    {
        ErrorMessage = string.Empty;
        HasError = false;
    }
}
