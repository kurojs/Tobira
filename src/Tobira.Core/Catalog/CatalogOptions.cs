namespace Tobira.Core.Catalog;

/// <summary>
/// Tunables for the catalog clients. Defaults follow the spec: Japan storefront,
/// ~20 requests per minute, aggressive caching and bounded retries.
/// </summary>
public sealed class CatalogOptions
{
    public string Country { get; set; } = "jp";

    public string UserAgent { get; init; } =
        "Tobira/0.1 (+https://github.com/kurojs/Tobira)";

    public Uri BaseUri { get; init; } = new("https://itunes.apple.com/");

    public Uri ChartsBaseUri { get; init; } = new("https://rss.applemarketingtools.com/");

    public TimeSpan SearchCacheTtl { get; init; } = TimeSpan.FromHours(12);

    public TimeSpan LookupCacheTtl { get; init; } = TimeSpan.FromHours(6);

    public TimeSpan ChartsCacheTtl { get; init; } = TimeSpan.FromHours(3);

    /// <summary>Apple caps search results at ~100.</summary>
    public int MaxSearchResults { get; init; } = 100;

    public int MaxAttempts { get; init; } = 4;

    public TimeSpan BaseRetryDelay { get; init; } = TimeSpan.FromSeconds(2);

    public int MaxRequestsPerWindow { get; init; } = 20;

    public TimeSpan RateLimitWindow { get; init; } = TimeSpan.FromMinutes(1);
}
