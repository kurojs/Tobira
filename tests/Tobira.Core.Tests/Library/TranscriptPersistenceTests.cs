using Microsoft.Data.Sqlite;
using Tobira.Core.Catalog;
using Tobira.Core.Feeds;
using Tobira.Core.Library;

namespace Tobira.Core.Tests.Library;

public sealed class TranscriptPersistenceTests : IAsyncLifetime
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

    [Fact]
    public async Task Transcripts_survive_a_save_and_reload()
    {
        await using var repository = new SqliteLibraryRepository(DatabasePath);
        await repository.InitializeAsync();

        var show = new PodcastShow
        {
            CollectionId = 1,
            Name = "テスト番組",
            FeedUrl = "https://example.com/feed.xml",
        };

        await repository.SubscribeAsync(show);
        await repository.SaveEpisodesAsync(1, new[]
        {
            new FeedEpisode
            {
                EpisodeId = "ep-1",
                Title = "第一回",
                AudioUrl = "https://example.com/ep-1.mp3",
                ChaptersUrl = "https://example.com/ep-1.chapters.json",
                Transcripts = new[]
                {
                    new FeedTranscript
                    {
                        Url = "https://example.com/ep-1.vtt",
                        ContentType = "text/vtt",
                        Language = "ja",
                    },
                    new FeedTranscript
                    {
                        Url = "https://example.com/ep-1.srt",
                        ContentType = "application/srt",
                    },
                },
            },
        });

        var episode = await repository.GetEpisodeAsync("ep-1");

        Assert.NotNull(episode);
        Assert.Equal("https://example.com/ep-1.chapters.json", episode!.ChaptersUrl);
        Assert.Equal(2, episode.Transcripts.Count);
        Assert.Equal("https://example.com/ep-1.vtt", episode.Transcripts[0].Url);
        Assert.Equal("ja", episode.Transcripts[0].Language);
        Assert.Equal("application/srt", episode.Transcripts[1].ContentType);
    }

    [Fact]
    public async Task A_refresh_without_transcripts_does_not_erase_stored_ones()
    {
        await using var repository = new SqliteLibraryRepository(DatabasePath);
        await repository.InitializeAsync();

        var show = new PodcastShow { CollectionId = 2, Name = "テスト番組", FeedUrl = "https://example.com/feed.xml" };
        await repository.SubscribeAsync(show);

        await repository.SaveEpisodesAsync(2, new[]
        {
            new FeedEpisode
            {
                EpisodeId = "ep-2",
                Title = "第一回",
                Transcripts = new[] { new FeedTranscript { Url = "https://example.com/ep-2.vtt", Language = "ja" } },
            },
        });

        await repository.SaveEpisodesAsync(2, new[]
        {
            new FeedEpisode { EpisodeId = "ep-2", Title = "第一回（更新）" },
        });

        var episode = await repository.GetEpisodeAsync("ep-2");

        Assert.Equal("第一回（更新）", episode!.Title);
        Assert.Single(episode.Transcripts);
    }

    [Fact]
    public async Task Opening_a_pre_h4_database_adds_the_transcripts_column()
    {
        // Reproduce the schema H2 shipped, without transcripts_json.
        await using (var connection = new SqliteConnection($"Data Source={DatabasePath}"))
        {
            await connection.OpenAsync();
            await using var command = connection.CreateCommand();
            command.CommandText = """
                CREATE TABLE shows (
                    collection_id  INTEGER PRIMARY KEY,
                    title          TEXT    NOT NULL,
                    artist_name    TEXT    NOT NULL DEFAULT '',
                    feed_url       TEXT,
                    artwork_url    TEXT,
                    subscribed_at  TEXT,
                    etag           TEXT,
                    last_modified  TEXT,
                    last_synced_at TEXT
                );

                CREATE TABLE episodes (
                    episode_id       TEXT    PRIMARY KEY,
                    collection_id    INTEGER NOT NULL REFERENCES shows(collection_id) ON DELETE CASCADE,
                    title            TEXT    NOT NULL,
                    description_html TEXT,
                    audio_url        TEXT,
                    audio_length     INTEGER,
                    audio_type       TEXT,
                    duration_seconds REAL,
                    published_at     TEXT,
                    season_number    INTEGER,
                    episode_number   INTEGER,
                    image_url        TEXT,
                    chapters_url     TEXT,
                    position_seconds REAL    NOT NULL DEFAULT 0,
                    is_played        INTEGER NOT NULL DEFAULT 0,
                    is_favorite      INTEGER NOT NULL DEFAULT 0,
                    last_played_at   TEXT
                );

                INSERT INTO shows (collection_id, title, artist_name, feed_url, subscribed_at)
                VALUES (3, '旧番組', '', 'https://example.com/old.xml', '2026-12-01T00:00:00.0000000+00:00');

                INSERT INTO episodes (episode_id, collection_id, title, audio_url)
                VALUES ('old-ep', 3, '古い回', 'https://example.com/old.mp3');
                """;
            await command.ExecuteNonQueryAsync();
        }

        await using var repository = new SqliteLibraryRepository(DatabasePath);
        await repository.InitializeAsync();

        var existing = await repository.GetEpisodeAsync("old-ep");
        Assert.NotNull(existing);
        Assert.Empty(existing!.Transcripts);

        await repository.SaveEpisodesAsync(3, new[]
        {
            new FeedEpisode
            {
                EpisodeId = "old-ep",
                Title = "古い回",
                Transcripts = new[] { new FeedTranscript { Url = "https://example.com/old.vtt", Language = "ja" } },
            },
        });

        var updated = await repository.GetEpisodeAsync("old-ep");
        Assert.Single(updated!.Transcripts);
    }
}
