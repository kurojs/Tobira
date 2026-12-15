using System.Net;
using Tobira.Core.Catalog;

namespace Tobira.Core.Tests.Catalog;

public class ItunesCatalogClientTests
{
    private static ItunesCatalogClient CreateClient(
        StubHttpMessageHandler handler,
        ICatalogCache? cache = null,
        RequestRateLimiter? limiter = null,
        CatalogOptions? options = null)
    {
        var http = new HttpClient(handler);
        return new ItunesCatalogClient(
            http,
            cache ?? new MemoryCatalogCache(),
            limiter ?? new RequestRateLimiter(1000, TimeSpan.FromMinutes(1)),
            options);
    }

    [Fact]
    public async Task SearchShows_WithRecordedFixture_ReturnsShowsWithFeedUrl()
    {
        var handler = new StubHttpMessageHandler().EnqueueJson(Fixtures.Load(Fixtures.SearchNhk));
        var client = CreateClient(handler);

        var shows = await client.SearchShowsAsync("NHK");

        Assert.NotEmpty(shows);
        Assert.Contains(shows, show => show.HasFeed);
        Assert.All(shows, show => Assert.True(show.CollectionId > 0));
        Assert.Contains(shows, show => show.Name.Contains("NHK", StringComparison.Ordinal));

        var request = Assert.Single(handler.Requests);
        Assert.Contains("term=NHK", request.ToString(), StringComparison.Ordinal);
        Assert.Contains("media=podcast", request.ToString(), StringComparison.Ordinal);
        Assert.Contains("country=jp", request.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task SearchShows_SecondIdenticalCall_IsServedFromCache()
    {
        var handler = new StubHttpMessageHandler().EnqueueJson(Fixtures.Load(Fixtures.SearchNhk));
        var client = CreateClient(handler);

        var first = await client.SearchShowsAsync("NHK");
        var second = await client.SearchShowsAsync("nhk");

        Assert.Equal(1, handler.CallCount);
        Assert.Equal(first.Count, second.Count);
        Assert.Equal(first[0].CollectionId, second[0].CollectionId);
    }

    [Fact]
    public async Task SearchShows_TransientFailure_RetriesAndSucceeds()
    {
        var handler = new StubHttpMessageHandler()
            .EnqueueStatus(HttpStatusCode.TooManyRequests)
            .EnqueueJson(Fixtures.Load(Fixtures.SearchNhk));

        var client = CreateClient(
            handler,
            options: new CatalogOptions { BaseRetryDelay = TimeSpan.FromMilliseconds(1), MaxAttempts = 3 });

        var shows = await client.SearchShowsAsync("NHK");

        Assert.NotEmpty(shows);
        Assert.Equal(2, handler.CallCount);
    }

    [Fact]
    public async Task SearchShows_PersistentServerError_ThrowsCatalogException()
    {
        var handler = new StubHttpMessageHandler().EnqueueStatus(HttpStatusCode.InternalServerError);
        var client = CreateClient(
            handler,
            options: new CatalogOptions { BaseRetryDelay = TimeSpan.FromMilliseconds(1), MaxAttempts = 2 });

        var exception = await Assert.ThrowsAsync<CatalogException>(() => client.SearchShowsAsync("NHK"));

        Assert.Equal(HttpStatusCode.InternalServerError, exception.StatusCode);
        Assert.Equal(2, handler.CallCount);
    }

    [Fact]
    public async Task SearchShows_EmptyTerm_DoesNotHitNetwork()
    {
        var handler = new StubHttpMessageHandler().EnqueueJson(Fixtures.Load(Fixtures.SearchNhk));
        var client = CreateClient(handler);

        var shows = await client.SearchShowsAsync("   ");

        Assert.Empty(shows);
        Assert.Equal(0, handler.CallCount);
    }

    [Fact]
    public async Task LookupEpisodes_ParsesEpisodeUrlAndDuration()
    {
        var handler = new StubHttpMessageHandler().EnqueueJson(Fixtures.Load(Fixtures.LookupNhkEpisodes));
        var client = CreateClient(handler);

        var episodes = await client.LookupEpisodesAsync(400203229, limit: 5);

        Assert.NotEmpty(episodes);
        Assert.All(episodes, episode => Assert.True(episode.TrackId > 0));
        Assert.Contains(episodes, episode => episode.AudioUrl is not null);
        Assert.Contains(episodes, episode => episode.Duration is not null);

        var request = Assert.Single(handler.Requests);
        Assert.Contains("entity=podcastEpisode", request.ToString(), StringComparison.Ordinal);
        Assert.Contains("id=400203229", request.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task GetTopShows_ParsesJapaneseCharts()
    {
        var handler = new StubHttpMessageHandler().EnqueueJson(Fixtures.Load(Fixtures.TopJapan));
        var client = CreateClient(handler);

        var shows = await client.GetTopShowsAsync(50);

        Assert.Equal(50, shows.Count);
        Assert.All(shows, show => Assert.True(show.CollectionId > 0));
        Assert.All(shows, show => Assert.False(string.IsNullOrWhiteSpace(show.Name)));
        Assert.Contains(shows, show => show.Genres.Count > 0);
    }

    [Fact]
    public async Task MalformedJson_SurfacesTypedCatalogException()
    {
        var handler = new StubHttpMessageHandler().EnqueueJson("{ not json }");
        var client = CreateClient(handler);

        await Assert.ThrowsAsync<CatalogException>(() => client.SearchShowsAsync("NHK"));
    }
}
