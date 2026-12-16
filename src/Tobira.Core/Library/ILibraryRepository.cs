using Tobira.Core.Catalog;
using Tobira.Core.Feeds;

namespace Tobira.Core.Library;

/// <summary>
/// Local library: subscriptions, cached episodes, playback position, played flag,
/// favorites and listening history. Everything lives in one SQLite file.
/// </summary>
public interface ILibraryRepository
{
    Task InitializeAsync(CancellationToken cancellationToken = default);

    Task<IReadOnlyList<LibraryShow>> GetSubscriptionsAsync(CancellationToken cancellationToken = default);

    Task<bool> IsSubscribedAsync(long collectionId, CancellationToken cancellationToken = default);

    /// <summary>Caches the show metadata without subscribing.</summary>
    Task UpsertShowAsync(PodcastShow show, CancellationToken cancellationToken = default);

    Task SubscribeAsync(PodcastShow show, CancellationToken cancellationToken = default);

    Task UnsubscribeAsync(long collectionId, CancellationToken cancellationToken = default);

    Task PatchShowAsync(long collectionId, string? title, string? artworkUrl, string? feedUrl, CancellationToken cancellationToken = default);

    /// <summary>Sets the user's own name for a show (null or blank restores the feed title). Feed refreshes never overwrite it.</summary>
    Task RenameShowAsync(long collectionId, string? customTitle, CancellationToken cancellationToken = default);

    /// <summary>Resets progress, played, favorite, history and download flags of a show's episodes but keeps the show and its episodes. Returns the episodes changed.</summary>
    Task<int> ClearShowDataAsync(long collectionId, CancellationToken cancellationToken = default);

    /// <summary>Upserts episodes; existing playback and favorite state is preserved.</summary>
    Task SaveEpisodesAsync(long collectionId, IReadOnlyList<FeedEpisode> episodes, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<LibraryEpisode>> GetEpisodesAsync(long collectionId, int limit = 500, CancellationToken cancellationToken = default);

    Task<LibraryEpisode?> GetEpisodeAsync(string episodeId, CancellationToken cancellationToken = default);

    Task<FeedSyncState?> GetFeedSyncStateAsync(long collectionId, CancellationToken cancellationToken = default);

    Task SetFeedSyncStateAsync(long collectionId, FeedSyncState state, CancellationToken cancellationToken = default);

    Task SetPlaybackAsync(string episodeId, double positionSeconds, double durationSeconds, CancellationToken cancellationToken = default);

    Task MarkPlayedAsync(string episodeId, bool played, CancellationToken cancellationToken = default);

    /// <summary>Flips the favorite flag and returns the new value.</summary>
    Task<bool> ToggleFavoriteAsync(string episodeId, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<LibraryEpisode>> GetFavoritesAsync(CancellationToken cancellationToken = default);

    Task<IReadOnlyList<LibraryEpisode>> GetHistoryAsync(int limit = 50, CancellationToken cancellationToken = default);

    Task RemoveFromHistoryAsync(string episodeId, CancellationToken cancellationToken = default);

    Task<int> ClearHistoryAsync(CancellationToken cancellationToken = default);

    Task<int> ClearFavoritesAsync(CancellationToken cancellationToken = default);

    Task<IReadOnlyList<LibraryEpisode>> GetInProgressAsync(int limit = 20, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<LibraryEpisode>> GetRecentEpisodesAsync(DateTimeOffset since, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<LibraryEpisode>> GetLatestPerShowAsync(CancellationToken cancellationToken = default);

    Task<IReadOnlyList<LibraryEpisode>> GetDownloadedAsync(CancellationToken cancellationToken = default);

    Task SetDownloadedAsync(string episodeId, bool downloaded, CancellationToken cancellationToken = default);
}
