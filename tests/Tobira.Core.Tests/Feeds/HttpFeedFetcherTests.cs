using System.Net;
using System.Text;
using Tobira.Core.Catalog;
using Tobira.Core.Feeds;
using Tobira.Core.Tests.Catalog;

namespace Tobira.Core.Tests.Feeds;

public class HttpFeedFetcherTests
{
    private static HttpFeedFetcher CreateFetcher(StubHttpMessageHandler handler, TimeSpan? retryDelay = null)
    {
        var options = new CatalogOptions
        {
            BaseRetryDelay = retryDelay ?? TimeSpan.FromMilliseconds(1),
            MaxAttempts = 3,
        };

        return new HttpFeedFetcher(
            new HttpClient(handler),
            new RequestRateLimiter(1000, TimeSpan.FromMinutes(1)),
            options);
    }

    private static HttpResponseMessage XmlResponse(string xml)
        => new(HttpStatusCode.OK)
        {
            Content = new StringContent(xml, Encoding.UTF8, "application/rss+xml"),
        };

    [Fact]
    public async Task Fetch_NotModified_ReturnsNotModifiedAndKeepsValidators()
    {
        var handler = new StubHttpMessageHandler().EnqueueStatus(
            HttpStatusCode.NotModified,
            etag: "\"new-etag\"",
            lastModified: "Tue, 15 Dec 2026 07:20:00 GMT");

        var fetcher = CreateFetcher(handler);
        var previous = new FeedSyncState
        {
            ETag = "\"old-etag\"",
            LastModified = "Mon, 01 Dec 2026 00:00:00 GMT",
        };

        var result = await fetcher.FetchAsync("https://example.com/feed.xml", previous);

        Assert.True(result.NotModified);
        Assert.Null(result.Feed);
        Assert.Equal("\"new-etag\"", result.State.ETag);
        Assert.NotNull(result.State.LastSyncedAt);

        var request = Assert.Single(handler.Recorded);
        Assert.Equal("\"old-etag\"", request.IfNoneMatch);
        Assert.Equal("Mon, 01 Dec 2026 00:00:00 GMT", request.IfModifiedSince);
        Assert.Contains("Tobira", request.UserAgent, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Fetch_Ok_ReturnsParsedFeedAndCapturesValidators()
    {
        var xml = Fixtures.Load(Fixtures.Feeds.Podcasting2);
        var handler = new StubHttpMessageHandler().Enqueue(() =>
        {
            var content = new StringContent(xml, Encoding.UTF8, "application/rss+xml");
            content.Headers.TryAddWithoutValidation("Last-Modified", "Tue, 15 Dec 2026 07:20:00 GMT");
            var response = new HttpResponseMessage(HttpStatusCode.OK) { Content = content };
            response.Headers.TryAddWithoutValidation("ETag", "\"v2\"");
            return response;
        });

        var fetcher = CreateFetcher(handler);
        var result = await fetcher.FetchAsync("https://example.com/feed.xml");

        Assert.False(result.NotModified);
        Assert.NotNull(result.Feed);
        Assert.Equal(3, result.Feed.Episodes.Count);
        Assert.Equal("\"v2\"", result.State.ETag);
        Assert.Equal("Tue, 15 Dec 2026 07:20:00 GMT", result.State.LastModified);
        Assert.Null(Assert.Single(handler.Recorded).IfNoneMatch);
    }

    [Fact]
    public async Task Fetch_TransientServerError_RetriesThenSucceeds()
    {
        var handler = new StubHttpMessageHandler()
            .EnqueueStatus(HttpStatusCode.BadGateway)
            .Enqueue(() => XmlResponse(Fixtures.Load(Fixtures.Feeds.Podcasting2)));

        var fetcher = CreateFetcher(handler);
        var result = await fetcher.FetchAsync("https://example.com/feed.xml");

        Assert.NotNull(result.Feed);
        Assert.Equal(2, handler.CallCount);
    }

    [Fact]
    public async Task Fetch_NotFound_ThrowsTypedFeedExceptionWithoutRetry()
    {
        var handler = new StubHttpMessageHandler().EnqueueStatus(HttpStatusCode.NotFound);
        var fetcher = CreateFetcher(handler);

        await Assert.ThrowsAsync<FeedException>(() => fetcher.FetchAsync("https://example.com/missing.xml"));
        Assert.Equal(1, handler.CallCount);
    }

    [Fact]
    public async Task Fetch_MalformedXml_ThrowsTypedFeedException()
    {
        var handler = new StubHttpMessageHandler().Enqueue(() => XmlResponse("<rss><channel><title>x</channel>"));
        var fetcher = CreateFetcher(handler);

        var exception = await Assert.ThrowsAsync<FeedException>(() => fetcher.FetchAsync("https://example.com/broken.xml"));

        Assert.NotNull(exception.InnerException);
    }

    [Fact]
    public async Task Fetch_InvalidUrl_ThrowsTypedFeedException()
    {
        var handler = new StubHttpMessageHandler();
        var fetcher = CreateFetcher(handler);

        await Assert.ThrowsAsync<FeedException>(() => fetcher.FetchAsync("not-a-url"));
        await Assert.ThrowsAsync<FeedException>(() => fetcher.FetchAsync("ftp://example.com/feed.xml"));
        Assert.Equal(0, handler.CallCount);
    }

    [Fact]
    public async Task Fetch_PersistentServerError_StopsAfterMaxAttempts()
    {
        var handler = new StubHttpMessageHandler()
            .EnqueueStatus(HttpStatusCode.InternalServerError)
            .EnqueueStatus(HttpStatusCode.InternalServerError)
            .EnqueueStatus(HttpStatusCode.InternalServerError);

        var fetcher = CreateFetcher(handler);

        await Assert.ThrowsAsync<FeedException>(() => fetcher.FetchAsync("https://example.com/feed.xml"));
        Assert.Equal(3, handler.CallCount);
    }
}
