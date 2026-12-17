using System.Security.Cryptography;
using System.Text;
using Tobira.Core.Catalog;
using Tobira.Core.Feeds;

namespace Tobira.Core.Library;

/// <summary>
/// Refreshes subscribed feeds with conditional requests and reports the episodes that appeared.
/// Also imports OPML subscriptions, which have a feed URL but no Apple id.
/// </summary>
public sealed class LibraryFeeds
{
    private readonly ILibraryRepository _library;
    private readonly IFeedFetcher _fetcher;

    public LibraryFeeds(ILibraryRepository library, IFeedFetcher fetcher)
    {
        _library = library;
        _fetcher = fetcher;
    }

    /// <summary>A stable negative id for a feed that did not come from Apple's catalog.</summary>
    public static long IdForFeed(string feedUrl)
    {
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(feedUrl));
        return -((BitConverter.ToInt64(hash, 0) & 0x7FFF_FFFF_FFFF) + 1);
    }

    /// <summary>Returns the ids of the new episodes, newest first. Throws FeedException or HttpRequestException.</summary>
    public async Task<IReadOnlyList<string>> RefreshAsync(LibraryShow show, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(show.FeedUrl))
        {
            return Array.Empty<string>();
        }

        var state = await _library.GetFeedSyncStateAsync(show.CollectionId, cancellationToken).ConfigureAwait(false);
        var result = await _fetcher.FetchAsync(show.FeedUrl, state, cancellationToken).ConfigureAwait(false);
        if (result.NotModified)
        {
            await _library.SetFeedSyncStateAsync(show.CollectionId, result.State, cancellationToken).ConfigureAwait(false);
            return Array.Empty<string>();
        }

        var feed = result.Feed!;
        var known = (await _library.GetEpisodesAsync(show.CollectionId, 5000, cancellationToken).ConfigureAwait(false))
            .Select(e => e.EpisodeId)
            .ToHashSet(StringComparer.Ordinal);

        await _library.SaveEpisodesAsync(show.CollectionId, feed.Episodes, cancellationToken).ConfigureAwait(false);
        await _library.SetFeedSyncStateAsync(show.CollectionId, result.State, cancellationToken).ConfigureAwait(false);
        await _library.PatchShowAsync(
            show.CollectionId,
            string.IsNullOrWhiteSpace(feed.Title) ? null : feed.Title,
            feed.ImageUrl,
            null,
            cancellationToken).ConfigureAwait(false);

        return feed.Episodes
            .Where(e => !known.Contains(e.EpisodeId))
            .OrderByDescending(e => e.PublishedAt)
            .Select(e => e.EpisodeId)
            .ToList();
    }

    /// <summary>Refreshes every subscription; a broken feed is counted and skipped.</summary>
    public async Task<FeedRefreshSummary> RefreshAllAsync(CancellationToken cancellationToken = default)
    {
        var shows = await _library.GetSubscriptionsAsync(cancellationToken).ConfigureAwait(false);
        var added = new Dictionary<long, IReadOnlyList<string>>();
        var failed = 0;
        foreach (var show in shows)
        {
            try
            {
                var ids = await RefreshAsync(show, cancellationToken).ConfigureAwait(false);
                if (ids.Count > 0)
                {
                    added[show.CollectionId] = ids;
                }
            }
            catch (Exception ex) when (ex is FeedException or HttpRequestException
                || (ex is OperationCanceledException && !cancellationToken.IsCancellationRequested))
            {
                failed++;
            }
        }

        return new FeedRefreshSummary(added, failed);
    }

    /// <summary>Subscribes to the feeds that are not already in the library and returns how many were added.</summary>
    public async Task<int> ImportOpmlAsync(string xml, CancellationToken cancellationToken = default) =>
        (await ImportOpmlDetailedAsync(xml, cancellationToken).ConfigureAwait(false)).Added;

    /// <summary>Same as ImportOpmlAsync, with the counts a person wants to see afterwards.</summary>
    public async Task<OpmlImportResult> ImportOpmlDetailedAsync(string xml, CancellationToken cancellationToken = default)
    {
        var parsed = Opml.Parse(xml);
        var existing = (await _library.GetSubscriptionsAsync(cancellationToken).ConfigureAwait(false))
            .Select(s => s.FeedUrl)
            .ToHashSet(StringComparer.Ordinal);
        var added = 0;
        var already = 0;
        foreach (var feed in parsed.Feeds)
        {
            if (existing.Contains(feed.FeedUrl))
            {
                already++;
                continue;
            }

            await _library.SubscribeAsync(
                new PodcastShow { CollectionId = IdForFeed(feed.FeedUrl), Name = feed.Title, FeedUrl = feed.FeedUrl },
                cancellationToken).ConfigureAwait(false);
            added++;
        }

        return new OpmlImportResult(added, already, parsed.Skipped);
    }

    public async Task<string> ExportOpmlAsync(CancellationToken cancellationToken = default)
    {
        var shows = await _library.GetSubscriptionsAsync(cancellationToken).ConfigureAwait(false);
        return Opml.Export(shows
            .Where(s => !string.IsNullOrWhiteSpace(s.FeedUrl))
            .Select(s => new OpmlFeed(s.Title, s.FeedUrl!)));
    }
}

public sealed record FeedRefreshSummary(IReadOnlyDictionary<long, IReadOnlyList<string>> NewEpisodes, int Failed);

/// <summary>What an OPML import did: shows added, shows that were already followed, entries with an unusable address.</summary>
public sealed record OpmlImportResult(int Added, int AlreadyFollowed, int Skipped);
