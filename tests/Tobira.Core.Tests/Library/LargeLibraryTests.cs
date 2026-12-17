using System.Diagnostics;
using Tobira.Core.Catalog;
using Tobira.Core.Feeds;
using Tobira.Core.Library;

namespace Tobira.Core.Tests.Library;

/// <summary>H7: the library must stay usable with 50 subscriptions and thousands of episodes.</summary>
public sealed class LargeLibraryTests : IAsyncLifetime
{
    private const int Shows = 50;
    private const int EpisodesPerShow = 200;

    private readonly string _directory = Path.Combine(Path.GetTempPath(), "tobira-tests", Guid.NewGuid().ToString("N"));

    public Task InitializeAsync()
    {
        Directory.CreateDirectory(_directory);
        return Task.CompletedTask;
    }

    public Task DisposeAsync()
    {
        try
        {
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            Directory.Delete(_directory, recursive: true);
        }
        catch (IOException)
        {
        }

        return Task.CompletedTask;
    }

    [Fact]
    public async Task FiftySubscriptions_LoadAndQueryQuickly()
    {
        await using var repository = new SqliteLibraryRepository(Path.Combine(_directory, "library.db"));
        await repository.InitializeAsync();

        var start = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
        for (var s = 0; s < Shows; s++)
        {
            var id = 1000 + s;
            await repository.SubscribeAsync(new PodcastShow
            {
                CollectionId = id,
                Name = $"Programa {s:00}",
                ArtistName = $"Autor {s:00}",
                FeedUrl = $"https://example.com/{id}.xml",
                ArtworkUrl = $"https://example.com/{id}.jpg",
            });

            var episodes = Enumerable.Range(0, EpisodesPerShow)
                .Select(e => new FeedEpisode
                {
                    EpisodeId = $"s{s}-e{e}",
                    Title = $"Episodio {e}",
                    AudioUrl = $"https://example.com/{id}/{e}.mp3",
                    AudioType = "audio/mpeg",
                    Duration = TimeSpan.FromMinutes(30),
                    PublishedAt = start.AddDays(e).AddMinutes(s),
                })
                .ToList();
            await repository.SaveEpisodesAsync(id, episodes);
        }

        var watch = Stopwatch.StartNew();
        var subscriptions = await repository.GetSubscriptionsAsync();
        var latest = await repository.GetLatestPerShowAsync();
        var recent = await repository.GetRecentEpisodesAsync(start.AddDays(EpisodesPerShow - 14));
        var firstShow = await repository.GetEpisodesAsync(1000);
        watch.Stop();

        Assert.Equal(Shows, subscriptions.Count);
        Assert.Equal(Shows, latest.Count);
        Assert.NotEmpty(recent);
        Assert.Equal(EpisodesPerShow, firstShow.Count);
        Assert.True(watch.ElapsedMilliseconds < 3000, $"Library queries took {watch.ElapsedMilliseconds} ms");
    }

    [Fact]
    public async Task EmptyDatabase_ReturnsEmptyListsWithoutFailing()
    {
        await using var repository = new SqliteLibraryRepository(Path.Combine(_directory, "empty.db"));
        await repository.InitializeAsync();

        Assert.Empty(await repository.GetSubscriptionsAsync());
        Assert.Empty(await repository.GetLatestPerShowAsync());
        Assert.Empty(await repository.GetFavoritesAsync());
        Assert.Empty(await repository.GetHistoryAsync());
        Assert.Empty(await repository.GetDownloadedAsync());
    }
}
