namespace Tobira.Core.Catalog;

/// <summary>Categories and charts: genre tree, shows by category and trending episodes.</summary>
public sealed partial class ItunesCatalogClient
{
    private static readonly TimeSpan GenresCacheTtl = TimeSpan.FromDays(7);

    public async Task<IReadOnlyList<PodcastGenre>> GetGenresAsync(CancellationToken cancellationToken = default)
    {
        var url = $"{_options.BaseUri}WebObjects/MZStoreServices.woa/ws/genres?id=26&cc={_options.Country}";
        var json = await GetCachedAsync($"itunes:genres:{_options.Country}", url, GenresCacheTtl, cancellationToken)
            .ConfigureAwait(false);
        return CatalogJson.ParseGenres(json);
    }

    public async Task<IReadOnlyList<PodcastShow>> GetTopShowsByGenreAsync(
        int genreId,
        int limit = 50,
        CancellationToken cancellationToken = default)
    {
        var count = Math.Clamp(limit, 1, 200);
        var url = $"{_options.BaseUri}{_options.Country}/rss/toppodcasts/genre={genreId}/limit={count}/json";
        var json = await GetCachedAsync(
            $"charts:genre:{_options.Country}:{genreId}:{count}", url, _options.ChartsCacheTtl, cancellationToken)
            .ConfigureAwait(false);
        return CatalogJson.ParseGenreChart(json);
    }

    public async Task<IReadOnlyList<TrendingEpisode>> GetTopEpisodesAsync(
        int limit = 25,
        CancellationToken cancellationToken = default)
    {
        var count = Math.Clamp(limit, 1, 100);
        var url = $"{_options.ChartsBaseUri}api/v2/{_options.Country}/podcasts/top/{count}/podcast-episodes.json";
        var json = await GetCachedAsync(
            $"charts:episodes:{_options.Country}:{count}", url, _options.ChartsCacheTtl, cancellationToken)
            .ConfigureAwait(false);
        return CatalogJson.ParseEpisodeChart(json);
    }

    public async Task<IReadOnlyList<PodcastEpisode>> SearchEpisodesAsync(
        string term,
        int limit = 25,
        CancellationToken cancellationToken = default)
    {
        var trimmed = term?.Trim() ?? string.Empty;
        if (trimmed.Length == 0)
        {
            return Array.Empty<PodcastEpisode>();
        }

        var count = Math.Clamp(limit, 1, _options.MaxSearchResults);
        var url = $"{_options.BaseUri}search?term={Uri.EscapeDataString(trimmed)}&media=podcast&entity=podcastEpisode&country={_options.Country}&limit={count}";
        var json = await GetCachedAsync(
            $"itunes:searchep:{_options.Country}:{trimmed.ToLowerInvariant()}:{count}", url, _options.SearchCacheTtl, cancellationToken)
            .ConfigureAwait(false);
        return CatalogJson.ParseEpisodes(json);
    }

    public async Task<IReadOnlyList<PodcastEpisode>> GetEpisodeDetailsAsync(
        long collectionId,
        IReadOnlyCollection<long> trackIds,
        CancellationToken cancellationToken = default)
    {
        if (trackIds.Count == 0)
        {
            return Array.Empty<PodcastEpisode>();
        }

        // Apple cannot look an episode up by its own id, so the show's episode list (shared with the show page) is filtered.
        var all = await LookupEpisodesAsync(collectionId, 200, cancellationToken).ConfigureAwait(false);
        var byId = all.GroupBy(e => e.TrackId).ToDictionary(g => g.Key, g => g.First());
        return trackIds.Where(byId.ContainsKey).Select(id => byId[id]).ToList();
    }

    private async Task<string> GetCachedAsync(string key, string url, TimeSpan ttl, CancellationToken cancellationToken)
    {
        var cached = await _cache.GetAsync(key, cancellationToken).ConfigureAwait(false);
        if (cached is null)
        {
            cached = await GetStringAsync(url, cancellationToken).ConfigureAwait(false);
            await _cache.SetAsync(key, cached, ttl, cancellationToken).ConfigureAwait(false);
        }

        return cached;
    }
}
