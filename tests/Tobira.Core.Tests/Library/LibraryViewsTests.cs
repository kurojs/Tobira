using Tobira.Core.Catalog;
using Tobira.Core.Feeds;
using Tobira.Core.Library;

namespace Tobira.Core.Tests.Library;

public sealed class LibraryViewsTests : IDisposable
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "tobira-tests", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        try
        {
            Directory.Delete(_directory, recursive: true);
        }
        catch (IOException)
        {
        }
    }

    private static FeedEpisode Episode(string id, int daysAgo) => new()
    {
        EpisodeId = id,
        Title = id,
        AudioUrl = $"https://example.com/{id}.mp3",
        Duration = TimeSpan.FromMinutes(30),
        PublishedAt = DateTimeOffset.UtcNow.AddDays(-daysAgo),
    };

    private async Task<SqliteLibraryRepository> SeedAsync()
    {
        var library = new SqliteLibraryRepository(Path.Combine(_directory, "views.db"));
        await library.SubscribeAsync(new PodcastShow { CollectionId = 1, Name = "A", ArtworkUrl = "https://example.com/a.jpg", PrimaryGenre = "Comedy" });
        await library.UpsertShowAsync(new PodcastShow { CollectionId = 2, Name = "Not followed" });
        await library.SaveEpisodesAsync(1, new[] { Episode("new", 1), Episode("old", 40) });
        await library.SaveEpisodesAsync(2, new[] { Episode("other", 1) });
        return library;
    }

    [Fact]
    public async Task Recent_and_latest_only_include_subscriptions()
    {
        var library = await SeedAsync();

        var recent = await library.GetRecentEpisodesAsync(DateTimeOffset.UtcNow.AddDays(-14));
        var latest = await library.GetLatestPerShowAsync();

        Assert.Equal("new", Assert.Single(recent).EpisodeId);
        Assert.Equal("new", Assert.Single(latest).EpisodeId);
        Assert.Equal("https://example.com/a.jpg", latest[0].ShowArtworkUrl);
        Assert.Equal("Comedy", Assert.Single(await library.GetSubscriptionsAsync()).Genre);
    }

    [Fact]
    public async Task In_progress_skips_finished_episodes()
    {
        var library = await SeedAsync();
        await library.SetPlaybackAsync("new", 100, 1800);
        await library.SetPlaybackAsync("old", 100, 1800);
        await library.MarkPlayedAsync("old", true);

        Assert.Equal("new", Assert.Single(await library.GetInProgressAsync()).EpisodeId);
    }

    [Fact]
    public async Task Downloaded_flag_drives_the_downloads_list()
    {
        var library = await SeedAsync();

        await library.SetDownloadedAsync("old", true);
        Assert.Equal("old", Assert.Single(await library.GetDownloadedAsync()).EpisodeId);

        await library.SetDownloadedAsync("old", false);
        Assert.Empty(await library.GetDownloadedAsync());
    }
}
