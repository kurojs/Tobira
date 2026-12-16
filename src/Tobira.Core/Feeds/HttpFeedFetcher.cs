using System.Net;
using Tobira.Core.Catalog;

namespace Tobira.Core.Feeds;

/// <summary>Outcome of one conditional feed fetch.</summary>
public sealed record FeedFetchResult
{
    /// <summary>True when the publisher answered 304 and the cached copy is still valid.</summary>
    public bool NotModified { get; init; }

    /// <summary>Parsed feed; null when <see cref="NotModified"/> is true.</summary>
    public FeedDocument? Feed { get; init; }

    /// <summary>ETag / Last-Modified values to persist for the next refresh.</summary>
    public FeedSyncState State { get; init; } = FeedSyncState.Empty;
}

/// <summary>Downloads podcast feeds with conditional requests.</summary>
public interface IFeedFetcher
{
    Task<FeedFetchResult> FetchAsync(
        string feedUrl,
        FeedSyncState? previousState = null,
        CancellationToken cancellationToken = default);
}

/// <summary>
/// HTTP fetcher: sends If-None-Match / If-Modified-Since, parses with
/// <see cref="FeedParser"/> and retries transient failures with backoff.
/// </summary>
public sealed class HttpFeedFetcher : IFeedFetcher
{
    private readonly HttpClient _http;
    private readonly RequestRateLimiter _limiter;
    private readonly Catalog.CatalogOptions _options;

    public HttpFeedFetcher(
        HttpClient httpClient,
        RequestRateLimiter? limiter = null,
        Catalog.CatalogOptions? options = null)
    {
        _http = httpClient ?? throw new ArgumentNullException(nameof(httpClient));
        _options = options ?? new Catalog.CatalogOptions();
        _limiter = limiter ?? new RequestRateLimiter(20, TimeSpan.FromMinutes(1));
    }

    public async Task<FeedFetchResult> FetchAsync(
        string feedUrl,
        FeedSyncState? previousState = null,
        CancellationToken cancellationToken = default)
    {
        if (!Uri.TryCreate(feedUrl, UriKind.Absolute, out var uri)
            || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
        {
            throw new FeedException("The feed URL is not a valid HTTP address.");
        }

        Exception? last = null;

        for (var attempt = 1; attempt <= _options.MaxAttempts; attempt++)
        {
            await _limiter.WaitAsync(cancellationToken).ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();

            try
            {
                using var request = new HttpRequestMessage(HttpMethod.Get, uri);
                request.Headers.TryAddWithoutValidation("User-Agent", _options.UserAgent);
                request.Headers.TryAddWithoutValidation("Accept", "application/rss+xml, application/xml;q=0.9, */*;q=0.5");

                if (!string.IsNullOrWhiteSpace(previousState?.ETag))
                {
                    request.Headers.TryAddWithoutValidation("If-None-Match", previousState.ETag);
                }

                if (!string.IsNullOrWhiteSpace(previousState?.LastModified))
                {
                    request.Headers.TryAddWithoutValidation("If-Modified-Since", previousState.LastModified);
                }

                using var response = await _http
                    .SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken)
                    .ConfigureAwait(false);

                if (response.StatusCode == HttpStatusCode.NotModified)
                {
                    return new FeedFetchResult
                    {
                        NotModified = true,
                        State = new FeedSyncState
                        {
                            ETag = HeaderOr(response, "ETag") ?? previousState?.ETag,
                            LastModified = HeaderOr(response, "Last-Modified") ?? previousState?.LastModified,
                            LastSyncedAt = DateTimeOffset.UtcNow,
                        },
                    };
                }

                if (response.IsSuccessStatusCode)
                {
                    var xml = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
                    var feed = FeedParser.Parse(xml);

                    return new FeedFetchResult
                    {
                        Feed = feed,
                        State = new FeedSyncState
                        {
                            ETag = HeaderOr(response, "ETag"),
                            LastModified = HeaderOr(response, "Last-Modified"),
                            LastSyncedAt = DateTimeOffset.UtcNow,
                        },
                    };
                }

                if (!IsTransient(response.StatusCode) || attempt == _options.MaxAttempts)
                {
                    throw new FeedException($"The feed responded with HTTP {(int)response.StatusCode}.", last);
                }

                last = new FeedException($"Transient HTTP {(int)response.StatusCode} on attempt {attempt}.");
            }
            catch (HttpRequestException ex) when (attempt < _options.MaxAttempts)
            {
                last = ex;
            }
            catch (TaskCanceledException ex) when (!cancellationToken.IsCancellationRequested
                && attempt < _options.MaxAttempts)
            {
                last = ex;
            }

            await Task.Delay(BackoffFor(attempt), cancellationToken).ConfigureAwait(false);
        }

        throw new FeedException("The feed could not be downloaded.", last);
    }

    private static string? HeaderOr(HttpResponseMessage response, string name)
    {
        if (response.Headers.TryGetValues(name, out var values))
        {
            return values.FirstOrDefault();
        }

        return response.Content.Headers.TryGetValues(name, out var contentValues)
            ? contentValues.FirstOrDefault()
            : null;
    }

    private static bool IsTransient(HttpStatusCode status) =>
        status == HttpStatusCode.TooManyRequests || (int)status >= 500;

    private TimeSpan BackoffFor(int attempt)
    {
        var factor = Math.Pow(2, attempt - 1);
        var delay = TimeSpan.FromTicks((long)(_options.BaseRetryDelay.Ticks * factor));
        return delay + TimeSpan.FromMilliseconds(Random.Shared.Next(0, 250));
    }
}
