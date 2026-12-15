using System.Net;

namespace Tobira.Core.Catalog;

/// <summary>
/// Raised when a catalog request cannot be completed.
/// </summary>
public sealed class CatalogException : Exception
{
    public CatalogException(string message, HttpStatusCode? statusCode = null, Exception? innerException = null)
        : base(message, innerException)
    {
        StatusCode = statusCode;
    }

    public HttpStatusCode? StatusCode { get; }
}

/// <summary>
/// Read access to the Apple Podcasts (Japan) catalog and its public top charts.
/// </summary>
public interface ICatalogClient
{
    Task<IReadOnlyList<PodcastShow>> SearchShowsAsync(string term, int limit = 25, CancellationToken cancellationToken = default);

    /// <summary>Looks up one show by collection id (used to resolve a missing feed URL).</summary>
    Task<PodcastShow?> GetShowAsync(long collectionId, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<PodcastEpisode>> LookupEpisodesAsync(long collectionId, int limit = 200, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<PodcastShow>> GetTopShowsAsync(int limit = 50, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<PodcastGenre>> GetGenresAsync(CancellationToken cancellationToken = default);

    Task<IReadOnlyList<PodcastShow>> GetTopShowsByGenreAsync(int genreId, int limit = 50, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<TrendingEpisode>> GetTopEpisodesAsync(int limit = 25, CancellationToken cancellationToken = default);

    /// <summary>Searches episodes by title and description (iTunes entity=podcastEpisode).</summary>
    Task<IReadOnlyList<PodcastEpisode>> SearchEpisodesAsync(string term, int limit = 25, CancellationToken cancellationToken = default);

    /// <summary>Full details (date, length, notes, audio) of chosen episodes of one show, in the order asked.</summary>
    Task<IReadOnlyList<PodcastEpisode>> GetEpisodeDetailsAsync(long collectionId, IReadOnlyCollection<long> trackIds, CancellationToken cancellationToken = default);
}

/// <summary>
/// iTunes Search/Lookup client plus Apple's public marketing-tools top charts.
/// Every response goes through the shared cache and the shared rate limiter.
/// </summary>
public sealed partial class ItunesCatalogClient : ICatalogClient
{
    private readonly HttpClient _http;
    private readonly ICatalogCache _cache;
    private readonly RequestRateLimiter _limiter;
    private readonly CatalogOptions _options;

    public ItunesCatalogClient(
        HttpClient httpClient,
        ICatalogCache cache,
        RequestRateLimiter limiter,
        CatalogOptions? options = null)
    {
        _http = httpClient ?? throw new ArgumentNullException(nameof(httpClient));
        _cache = cache ?? throw new ArgumentNullException(nameof(cache));
        _limiter = limiter ?? throw new ArgumentNullException(nameof(limiter));
        _options = options ?? new CatalogOptions();
    }

    public async Task<IReadOnlyList<PodcastShow>> SearchShowsAsync(
        string term,
        int limit = 25,
        CancellationToken cancellationToken = default)
    {
        var trimmed = term?.Trim() ?? string.Empty;
        if (trimmed.Length == 0)
        {
            return Array.Empty<PodcastShow>();
        }

        var effectiveLimit = Math.Clamp(limit, 1, _options.MaxSearchResults);
        var key = $"itunes:search:{_options.Country}:{trimmed.ToLowerInvariant()}:{effectiveLimit}";

        var cached = await _cache.GetAsync(key, cancellationToken).ConfigureAwait(false);
        if (cached is null)
        {
            var url = $"{_options.BaseUri}search?term={Uri.EscapeDataString(trimmed)}&media=podcast&country={_options.Country}&limit={effectiveLimit}";
            cached = await GetStringAsync(url, cancellationToken).ConfigureAwait(false);
            await _cache.SetAsync(key, cached, _options.SearchCacheTtl, cancellationToken).ConfigureAwait(false);
        }

        return CatalogJson.ParseShows(cached);
    }

    public async Task<PodcastShow?> GetShowAsync(long collectionId, CancellationToken cancellationToken = default)
    {
        if (collectionId <= 0)
        {
            return null;
        }

        var key = $"itunes:show:{_options.Country}:{collectionId}";

        var cached = await _cache.GetAsync(key, cancellationToken).ConfigureAwait(false);
        if (cached is null)
        {
            var url = $"{_options.BaseUri}lookup?id={collectionId}&country={_options.Country}";
            cached = await GetStringAsync(url, cancellationToken).ConfigureAwait(false);
            await _cache.SetAsync(key, cached, _options.LookupCacheTtl, cancellationToken).ConfigureAwait(false);
        }

        return CatalogJson.ParseShows(cached).FirstOrDefault();
    }

    public async Task<IReadOnlyList<PodcastEpisode>> LookupEpisodesAsync(
        long collectionId,
        int limit = 200,
        CancellationToken cancellationToken = default)
    {
        if (collectionId <= 0)
        {
            return Array.Empty<PodcastEpisode>();
        }

        var key = $"itunes:lookup:{_options.Country}:{collectionId}:{limit}";

        var cached = await _cache.GetAsync(key, cancellationToken).ConfigureAwait(false);
        if (cached is null)
        {
            var url = $"{_options.BaseUri}lookup?id={collectionId}&entity=podcastEpisode&country={_options.Country}&limit={limit}";
            cached = await GetStringAsync(url, cancellationToken).ConfigureAwait(false);
            await _cache.SetAsync(key, cached, _options.LookupCacheTtl, cancellationToken).ConfigureAwait(false);
        }

        return CatalogJson.ParseEpisodes(cached);
    }

    public async Task<IReadOnlyList<PodcastShow>> GetTopShowsAsync(
        int limit = 50,
        CancellationToken cancellationToken = default)
    {
        var effectiveLimit = Math.Clamp(limit, 1, 100);
        var key = $"charts:top:{_options.Country}:{effectiveLimit}";

        var cached = await _cache.GetAsync(key, cancellationToken).ConfigureAwait(false);
        if (cached is null)
        {
            var url = $"{_options.ChartsBaseUri}api/v2/{_options.Country}/podcasts/top/{effectiveLimit}/podcasts.json";
            cached = await GetStringAsync(url, cancellationToken).ConfigureAwait(false);
            await _cache.SetAsync(key, cached, _options.ChartsCacheTtl, cancellationToken).ConfigureAwait(false);
        }

        return CatalogJson.ParseCharts(cached);
    }

    private async Task<string> GetStringAsync(string url, CancellationToken cancellationToken)
    {
        var exceptions = new List<Exception>();

        for (var attempt = 1; ; attempt++)
        {
            await _limiter.WaitAsync(cancellationToken).ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();

            try
            {
                using var request = new HttpRequestMessage(HttpMethod.Get, url);
                request.Headers.TryAddWithoutValidation("User-Agent", _options.UserAgent);
                request.Headers.TryAddWithoutValidation("Accept", "application/json");

                using var response = await _http
                    .SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken)
                    .ConfigureAwait(false);

                if (response.IsSuccessStatusCode)
                {
                    return await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
                }

                if (!IsTransient(response.StatusCode) || attempt >= _options.MaxAttempts)
                {
                    throw new CatalogException(
                        $"Catalog request failed with HTTP {(int)response.StatusCode} for {url}.",
                        response.StatusCode);
                }

                exceptions.Add(new CatalogException(
                    $"Transient HTTP {(int)response.StatusCode} on attempt {attempt}.",
                    response.StatusCode));
            }
            catch (HttpRequestException ex) when (attempt < _options.MaxAttempts)
            {
                exceptions.Add(ex);
            }
            catch (TaskCanceledException ex) when (!cancellationToken.IsCancellationRequested && attempt < _options.MaxAttempts)
            {
                exceptions.Add(ex);
            }

            await Task.Delay(BackoffFor(attempt), cancellationToken).ConfigureAwait(false);
        }
    }

    private static bool IsTransient(HttpStatusCode status) =>
        status == HttpStatusCode.TooManyRequests || (int)status >= 500;

    private TimeSpan BackoffFor(int attempt)
    {
        var factor = Math.Pow(2, attempt - 1);
        var delay = TimeSpan.FromTicks((long)(_options.BaseRetryDelay.Ticks * factor));
        // Small jitter so parallel clients do not retry in lockstep.
        var jitter = TimeSpan.FromMilliseconds(Random.Shared.Next(0, 250));
        return delay + jitter;
    }
}
