using Tobira.Core.Catalog;
using Tobira.Core.Feeds;
using Tobira.Core.Library;

namespace Tobira.Core.Tests.Library;

public sealed class SqliteLibraryRepositoryTests : IAsyncLifetime
{
    private readonly string _directory = Path.Combine(
        Path.GetTempPath(),
        "tobira-tests",
        Guid.NewGuid().ToString("N"));

    private string DatabasePath => Path.Combine(_directory, "library.db");

    public Task InitializeAsync()
    {
        Directory.CreateDirectory(_directory);
        return Task.CompletedTask;
    }

    public Task DisposeAsync()
    {
        try
        {
            Directory.Delete(_directory, recursive: true);
        }
        catch (IOException)
        {
        }

        return Task.CompletedTask;
    }

    private async Task<SqliteLibraryRepository> OpenRepositoryAsync()
    {
        var repository = new SqliteLibraryRepository(DatabasePath);
        await repository.InitializeAsync();
        return repository;
    }

    private static PodcastShow Show(long id = 400203229, string name = "NHKラジオニュース") => new()
    {
        CollectionId = id,
        Name = name,
        ArtistName = "NHK",
        FeedUrl = "https://example.com/feed.xml",
        ArtworkUrl = "https://example.com/art.jpg",
    };

    private static FeedEpisode Episode(string id, string title, DateTimeOffset? published = null) => new()
    {
        EpisodeId = id,
        Title = title,
        AudioUrl = $"https://example.com/{id}.mp3",
        AudioType = "audio/mpeg",
        Duration = TimeSpan.FromMinutes(20),
        PublishedAt = published,
    };

    [Fact]
    public async Task Subscribe_ThenReopen_PersistsLibrary()
    {
        await using (var repository = await OpenRepositoryAsync())
        {
            await repository.SubscribeAsync(Show());
            await repository.SaveEpisodesAsync(400203229, new[]
            {
                Episode("ep-1", "Primer episodio", new DateTimeOffset(2026, 12, 1, 9, 0, 0, TimeSpan.FromHours(9))),
            });
        }

        await using var reopened = await OpenRepositoryAsync();
        var subscriptions = await reopened.GetSubscriptionsAsync();

        var show = Assert.Single(subscriptions);
        Assert.Equal(400203229, show.CollectionId);
        Assert.Equal("NHKラジオニュース", show.Title);
        Assert.True(show.IsSubscribed);
        Assert.NotNull(show.SubscribedAt);

        var episodes = await reopened.GetEpisodesAsync(400203229);
        Assert.Single(episodes);
        Assert.Equal("Primer episodio", episodes[0].Title);
    }

    [Fact]
    public async Task UpsertShow_WithoutSubscribe_DoesNotEnterLibrary()
    {
        await using var repository = await OpenRepositoryAsync();

        await repository.UpsertShowAsync(Show());
        await repository.SaveEpisodesAsync(400203229, new[] { Episode("ep-1", "Cacheado") });

        Assert.Empty(await repository.GetSubscriptionsAsync());
        Assert.False(await repository.IsSubscribedAsync(400203229));
        Assert.Single(await repository.GetEpisodesAsync(400203229));
    }

    [Fact]
    public async Task Subscribe_IsIdempotentAndPreservesFirstSubscriptionDate()
    {
        await using var repository = await OpenRepositoryAsync();

        await repository.SubscribeAsync(Show());
        var first = Assert.Single(await repository.GetSubscriptionsAsync());

        await Task.Delay(20);
        await repository.SubscribeAsync(Show(name: "Nombre actualizado"));
        var second = Assert.Single(await repository.GetSubscriptionsAsync());

        Assert.Equal("Nombre actualizado", second.Title);
        Assert.Equal(first.SubscribedAt, second.SubscribedAt);
    }

    [Fact]
    public async Task Unsubscribe_RemovesShowAndItsEpisodes()
    {
        await using var repository = await OpenRepositoryAsync();
        await repository.SubscribeAsync(Show());
        await repository.SaveEpisodesAsync(400203229, new[] { Episode("ep-1", "Uno") });

        await repository.UnsubscribeAsync(400203229);

        Assert.Empty(await repository.GetSubscriptionsAsync());
        Assert.Empty(await repository.GetEpisodesAsync(400203229));
        Assert.Null(await repository.GetEpisodeAsync("ep-1"));
    }

    [Fact]
    public async Task ResaveEpisodes_PreservesPlaybackFavoriteAndPlayedState()
    {
        await using var repository = await OpenRepositoryAsync();
        await repository.SubscribeAsync(Show());
        await repository.SaveEpisodesAsync(400203229, new[] { Episode("ep-1", "Titulo viejo") });

        await repository.SetPlaybackAsync("ep-1", 120, 1200);
        await repository.MarkPlayedAsync("ep-1", true);
        await repository.ToggleFavoriteAsync("ep-1");

        await repository.SaveEpisodesAsync(400203229, new[] { Episode("ep-1", "Titulo nuevo") });

        var episode = Assert.Single(await repository.GetEpisodesAsync(400203229));
        Assert.Equal("Titulo nuevo", episode.Title);
        Assert.Equal(120, episode.PositionSeconds, 3);
        Assert.Equal(1200, episode.Duration!.Value.TotalSeconds, 3);
        Assert.True(episode.IsPlayed);
        Assert.True(episode.IsFavorite);
        Assert.NotNull(episode.LastPlayedAt);
    }

    [Fact]
    public async Task GetEpisodes_OrdersNewestFirstWithUndatedLast()
    {
        await using var repository = await OpenRepositoryAsync();
        await repository.SubscribeAsync(Show());
        await repository.SaveEpisodesAsync(400203229, new[]
        {
            Episode("old", "Viejo", new DateTimeOffset(2025, 1, 1, 0, 0, 0, TimeSpan.Zero)),
            Episode("undated", "Sin fecha"),
            Episode("new", "Nuevo", new DateTimeOffset(2026, 6, 1, 0, 0, 0, TimeSpan.Zero)),
        });

        var episodes = await repository.GetEpisodesAsync(400203229);

        Assert.Equal(new[] { "new", "old", "undated" }, episodes.Select(e => e.EpisodeId));
    }

    [Fact]
    public async Task ToggleFavorite_ReturnsNewStateAndFeedsFavoritesView()
    {
        await using var repository = await OpenRepositoryAsync();
        await repository.SubscribeAsync(Show());
        await repository.SaveEpisodesAsync(400203229, new[] { Episode("ep-1", "Uno"), Episode("ep-2", "Dos") });

        Assert.True(await repository.ToggleFavoriteAsync("ep-1"));
        Assert.False(await repository.ToggleFavoriteAsync("ep-1"));

        await repository.ToggleFavoriteAsync("ep-2");
        var favorites = await repository.GetFavoritesAsync();
        Assert.Equal("ep-2", Assert.Single(favorites).EpisodeId);
    }

    [Fact]
    public async Task History_ReturnsRecentlyPlayedOnly()
    {
        await using var repository = await OpenRepositoryAsync();
        await repository.SubscribeAsync(Show());
        await repository.SaveEpisodesAsync(400203229, new[] { Episode("ep-1", "Uno"), Episode("ep-2", "Dos") });

        await repository.SetPlaybackAsync("ep-1", 30, 1200);
        await Task.Delay(20);
        await repository.SetPlaybackAsync("ep-2", 10, 900);

        var history = await repository.GetHistoryAsync();

        Assert.Equal(new[] { "ep-2", "ep-1" }, history.Select(e => e.EpisodeId));
    }

    [Fact]
    public async Task History_RemoveOne_AndClearAll()
    {
        await using var repository = await OpenRepositoryAsync();
        await repository.SubscribeAsync(Show());
        await repository.SaveEpisodesAsync(400203229, new[] { Episode("ep-1", "Uno"), Episode("ep-2", "Dos"), Episode("ep-3", "Tres") });
        await repository.SetPlaybackAsync("ep-1", 30, 1200);
        await repository.SetPlaybackAsync("ep-2", 10, 900);
        await repository.SetPlaybackAsync("ep-3", 5, 900);

        await repository.RemoveFromHistoryAsync("ep-2");
        Assert.Equal(2, (await repository.GetHistoryAsync()).Count);

        Assert.Equal(2, await repository.ClearHistoryAsync());
        Assert.Empty(await repository.GetHistoryAsync());
        Assert.Equal(0, await repository.ClearHistoryAsync());
    }

    [Fact]
    public async Task RenameShow_SurvivesFeedRefresh_AndBlankRestoresFeedTitle()
    {
        await using var repository = await OpenRepositoryAsync();
        await repository.SubscribeAsync(Show(name: "Feed Title"));
        await repository.SaveEpisodesAsync(400203229, new[] { Episode("ep-1", "Uno") });

        await repository.RenameShowAsync(400203229, "  My Name  ");
        Assert.Equal("My Name", (await repository.GetSubscriptionsAsync()).Single().Title);

        // A feed refresh rewrites the feed title through both write paths.
        await repository.PatchShowAsync(400203229, "New Feed Title", null, null);
        await repository.UpsertShowAsync(Show(name: "Another Feed Title"));
        Assert.Equal("My Name", (await repository.GetSubscriptionsAsync()).Single().Title);
        Assert.Equal("My Name", (await repository.GetEpisodesAsync(400203229)).Single().ShowTitle);

        await repository.RenameShowAsync(400203229, "   ");
        Assert.Equal("Another Feed Title", (await repository.GetSubscriptionsAsync()).Single().Title);
    }

    [Fact]
    public async Task ClearShowData_ResetsOnlyThatShow_AndKeepsItFollowed()
    {
        await using var repository = await OpenRepositoryAsync();
        await repository.SubscribeAsync(Show(1, "One"));
        await repository.SubscribeAsync(Show(2, "Two"));
        await repository.SaveEpisodesAsync(1, new[] { Episode("a-1", "A1"), Episode("a-2", "A2") });
        await repository.SaveEpisodesAsync(2, new[] { Episode("b-1", "B1") });
        await repository.SetPlaybackAsync("a-1", 30, 1200);
        await repository.ToggleFavoriteAsync("a-2");
        await repository.SetPlaybackAsync("b-1", 45, 900);
        await repository.ToggleFavoriteAsync("b-1");

        Assert.Equal(2, await repository.ClearShowDataAsync(1));

        Assert.True(await repository.IsSubscribedAsync(1));
        Assert.Equal(2, (await repository.GetEpisodesAsync(1)).Count);
        Assert.DoesNotContain(await repository.GetHistoryAsync(), e => e.CollectionId == 1);
        Assert.DoesNotContain(await repository.GetFavoritesAsync(), e => e.CollectionId == 1);
        Assert.Contains(await repository.GetHistoryAsync(), e => e.EpisodeId == "b-1");
        Assert.Contains(await repository.GetFavoritesAsync(), e => e.EpisodeId == "b-1");

        // Nothing left to clear.
        Assert.Equal(0, await repository.ClearShowDataAsync(1));
    }

    [Fact]
    public async Task ClearFavorites_RemovesAllAndCounts()
    {
        await using var repository = await OpenRepositoryAsync();
        await repository.SubscribeAsync(Show());
        await repository.SaveEpisodesAsync(400203229, new[] { Episode("ep-1", "Uno"), Episode("ep-2", "Dos") });
        await repository.ToggleFavoriteAsync("ep-1");
        await repository.ToggleFavoriteAsync("ep-2");

        Assert.Equal(2, await repository.ClearFavoritesAsync());
        Assert.Empty(await repository.GetFavoritesAsync());
    }

    [Fact]
    public async Task FeedSyncState_RoundTrips()
    {
        await using var repository = await OpenRepositoryAsync();
        await repository.SubscribeAsync(Show());

        var state = new FeedSyncState
        {
            ETag = "\"abc123\"",
            LastModified = "Tue, 15 Dec 2026 07:20:00 GMT",
            LastSyncedAt = new DateTimeOffset(2026, 12, 14, 22, 0, 0, TimeSpan.Zero),
        };

        await repository.SetFeedSyncStateAsync(400203229, state);
        var loaded = await repository.GetFeedSyncStateAsync(400203229);

        Assert.NotNull(loaded);
        Assert.Equal(state.ETag, loaded.ETag);
        Assert.Equal(state.LastModified, loaded.LastModified);
        Assert.Equal(state.LastSyncedAt, loaded.LastSyncedAt);
    }

    [Fact]
    public async Task PatchShow_FillsMissingFeedUrl()
    {
        await using var repository = await OpenRepositoryAsync();
        await repository.SubscribeAsync(Show() with { FeedUrl = null });

        await repository.PatchShowAsync(
            400203229,
            title: null,
            artworkUrl: null,
            feedUrl: "https://example.com/resolved.xml");

        var show = Assert.Single(await repository.GetSubscriptionsAsync());
        Assert.Equal("https://example.com/resolved.xml", show.FeedUrl);
    }

    [Fact]
    public async Task MarkPlayed_CanBeUndone()
    {
        await using var repository = await OpenRepositoryAsync();
        await repository.SubscribeAsync(Show());
        await repository.SaveEpisodesAsync(400203229, new[] { Episode("ep-1", "Uno") });

        await repository.MarkPlayedAsync("ep-1", true);
        Assert.True((await repository.GetEpisodeAsync("ep-1"))!.IsPlayed);

        await repository.MarkPlayedAsync("ep-1", false);
        Assert.False((await repository.GetEpisodeAsync("ep-1"))!.IsPlayed);
    }
}
