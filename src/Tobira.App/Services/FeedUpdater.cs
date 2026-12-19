using Tobira.Core;
using Tobira.Core.Library;
using Tobira.Core.Playback;

namespace Tobira.Services;

/// <summary>Refreshes the subscriptions and, if asked to, downloads what is new.</summary>
public sealed class FeedUpdater
{
    private const int MaxPerShow = 3;

    private readonly LibraryFeeds _feeds;
    private readonly ILibraryRepository _library;
    private readonly DownloadManager _downloads;
    private readonly AppSettings _settings;

    public FeedUpdater(LibraryFeeds feeds, ILibraryRepository library, DownloadManager downloads, AppSettings settings)
    {
        _feeds = feeds;
        _library = library;
        _downloads = downloads;
        _settings = settings;
    }

    public async Task<FeedRefreshSummary> RefreshAsync()
    {
        var summary = await _feeds.RefreshAllAsync();
        if (!_settings.AutoDownload)
        {
            return summary;
        }

        // A show that was never synced reports its whole history, so only recent episodes count.
        var cutoff = DateTimeOffset.UtcNow.AddDays(-7);
        foreach (var ids in summary.NewEpisodes.Values)
        {
            foreach (var id in ids.Take(MaxPerShow))
            {
                var episode = await _library.GetEpisodeAsync(id);
                if (episode is { AudioUrl: { Length: > 0 } url, IsPlayed: false } && episode.PublishedAt >= cutoff)
                {
                    _downloads.Enqueue(id, url);
                }
            }
        }

        return summary;
    }
}
