using Tobira.Core.Catalog;

namespace Tobira.Core.Tests.Catalog;

public class CatalogChartsTests
{
    private static ItunesCatalogClient Client(StubHttpMessageHandler handler, string country = "jp") => new(
        new HttpClient(handler),
        new MemoryCatalogCache(),
        new RequestRateLimiter(1000, TimeSpan.FromMinutes(1)),
        new CatalogOptions { Country = country });

    [Fact]
    public async Task Genres_HaveNamesAndSubcategories()
    {
        var handler = new StubHttpMessageHandler().EnqueueJson(Fixtures.Load("itunes/genres-jp.json"));

        var genres = await Client(handler).GetGenresAsync();

        Assert.True(genres.Count >= 15);
        Assert.Contains(genres, g => g.Id == 1303 && g.Subgenres.Count > 0);
        Assert.All(genres, g => Assert.NotEmpty(g.Name));
        Assert.Contains("cc=jp", handler.Requests[0].ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task GenreChart_ReturnsShows_AndCachesByRegion()
    {
        var handler = new StubHttpMessageHandler().EnqueueJson(Fixtures.Load("itunes/genre-top-jp.json"));
        var client = Client(handler);

        var shows = await client.GetTopShowsByGenreAsync(1303, 5);
        await client.GetTopShowsByGenreAsync(1303, 5);

        Assert.Equal(5, shows.Count);
        Assert.All(shows, s => Assert.True(s.CollectionId > 0 && s.Name.Length > 0 && s.ArtworkUrl is not null));
        Assert.Equal(1, handler.CallCount);
        Assert.Contains("/jp/rss/toppodcasts/genre=1303/limit=5/json", handler.Requests[0].ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task TopEpisodes_TakeTheShowIdFromTheUrl()
    {
        var handler = new StubHttpMessageHandler().EnqueueJson(Fixtures.Load("itunes/top-episodes-jp.json"));

        var episodes = await Client(handler).GetTopEpisodesAsync(5);

        Assert.Equal(5, episodes.Count);
        Assert.Equal(1000807397055, episodes[0].TrackId);
        Assert.Equal(1513369812, episodes[0].CollectionId);
    }

    [Fact]
    public async Task SearchEpisodes_ReadShowAndEpisodeDetails_AndCache()
    {
        var handler = new StubHttpMessageHandler().EnqueueJson(Fixtures.Load("itunes/search-episodes-us.json"));
        var client = Client(handler, "us");

        var episodes = await client.SearchEpisodesAsync("History", 5);
        await client.SearchEpisodesAsync("history", 5);

        Assert.NotEmpty(episodes);
        Assert.All(episodes, e => Assert.True(e.TrackId > 0 && e.ShowId > 0 && e.Title.Length > 0));
        Assert.All(episodes, e => Assert.False(string.IsNullOrEmpty(e.ShowName)));
        Assert.Contains(episodes, e => e.Duration > TimeSpan.Zero && e.ReleaseDate is not null);
        Assert.Equal(1, handler.CallCount);
        var url = handler.Requests[0].ToString();
        Assert.Contains("entity=podcastEpisode", url, StringComparison.Ordinal);
        Assert.Contains("country=us", url, StringComparison.Ordinal);
    }

    [Fact]
    public async Task SearchEpisodes_BlankTerm_MakesNoRequest()
    {
        var handler = new StubHttpMessageHandler();

        Assert.Empty(await Client(handler).SearchEpisodesAsync("  "));
        Assert.Equal(0, handler.CallCount);
    }

    [Fact]
    public async Task EpisodeDetails_FilterTheShowListInTheOrderAsked()
    {
        var handler = new StubHttpMessageHandler().EnqueueJson(Fixtures.Load("itunes/search-episodes-us.json"));
        var client = Client(handler, "us");
        var all = await client.SearchEpisodesAsync("history", 5);
        var show = all[0].ShowId!.Value;
        var wanted = new[] { all[1].TrackId, all[0].TrackId, 42 };

        var handler2 = new StubHttpMessageHandler().EnqueueJson(Fixtures.Load("itunes/search-episodes-us.json"));
        var details = await Client(handler2, "us").GetEpisodeDetailsAsync(show, wanted);

        Assert.Equal(new[] { all[1].TrackId, all[0].TrackId }, details.Select(e => e.TrackId).ToArray());
    }

    [Fact]
    public async Task Charts_WithUnexpectedPayload_AreEmpty()
    {
        var handler = new StubHttpMessageHandler().EnqueueJson("{\"feed\":{}}");

        Assert.Empty(await Client(handler, "us").GetTopShowsByGenreAsync(1303));
    }
}
