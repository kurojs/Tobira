using System.Globalization;
using Microsoft.Data.Sqlite;
using Tobira.Core.Catalog;
using Tobira.Core.Feeds;

namespace Tobira.Core.Library;

/// <summary>
/// SQLite-backed library. One file, schema created on demand, no ORM.
/// Time stamps are stored as round-trip ISO-8601 UTC strings.
/// </summary>
public sealed partial class SqliteLibraryRepository : ILibraryRepository, IAsyncDisposable
{
    private const string Schema = """
        CREATE TABLE IF NOT EXISTS shows (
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

        CREATE TABLE IF NOT EXISTS episodes (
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
            transcripts_json TEXT,
            position_seconds REAL    NOT NULL DEFAULT 0,
            is_played        INTEGER NOT NULL DEFAULT 0,
            is_favorite      INTEGER NOT NULL DEFAULT 0,
            last_played_at   TEXT
        );

        CREATE INDEX IF NOT EXISTS ix_episodes_show
            ON episodes(collection_id, published_at DESC);
        """;

    private readonly string _connectionString;
    private readonly SemaphoreSlim _initGate = new(1, 1);
    private bool _initialized;

    public SqliteLibraryRepository(string databasePath)
    {
        if (string.IsNullOrWhiteSpace(databasePath))
        {
            throw new ArgumentException("Database path is required.", nameof(databasePath));
        }

        var directory = Path.GetDirectoryName(Path.GetFullPath(databasePath));
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        _connectionString = new SqliteConnectionStringBuilder
        {
            DataSource = databasePath,
            Cache = SqliteCacheMode.Shared,
        }.ToString();
    }

    public async Task InitializeAsync(CancellationToken cancellationToken = default)
    {
        if (_initialized)
        {
            return;
        }

        await _initGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (_initialized)
            {
                return;
            }

            await using var connection = await CreateConnectionAsync(cancellationToken).ConfigureAwait(false);
            await using (var command = connection.CreateCommand())
            {
                command.CommandText = Schema;
                await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            }

            // Databases created before H4 lack the transcripts column; add it in place.
            await EnsureColumnAsync(connection, "episodes", "transcripts_json", "TEXT", cancellationToken)
                .ConfigureAwait(false);
            await EnsureColumnAsync(connection, "episodes", "downloaded", "INTEGER NOT NULL DEFAULT 0", cancellationToken)
                .ConfigureAwait(false);
            await EnsureColumnAsync(connection, "shows", "genre", "TEXT", cancellationToken)
                .ConfigureAwait(false);
            // User-chosen name; feed refreshes rewrite `title` but never this column.
            await EnsureColumnAsync(connection, "shows", "custom_title", "TEXT", cancellationToken)
                .ConfigureAwait(false);

            // New column: forget the HTTP validators once, so every feed is read again and fills it.
            if (await EnsureColumnAsync(connection, "episodes", "video_url", "TEXT", cancellationToken).ConfigureAwait(false))
            {
                await using var reset = connection.CreateCommand();
                reset.CommandText = "UPDATE shows SET etag = NULL, last_modified = NULL;";
                await reset.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            }

            _initialized = true;
        }
        finally
        {
            _initGate.Release();
        }
    }

    public async Task<IReadOnlyList<LibraryShow>> GetSubscriptionsAsync(CancellationToken cancellationToken = default)
    {
        var shows = new List<LibraryShow>();
        await using var connection = await OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT collection_id, COALESCE(custom_title, title), artist_name, feed_url, artwork_url, subscribed_at,
                   etag, last_modified, last_synced_at, genre
            FROM shows
            WHERE subscribed_at IS NOT NULL
            ORDER BY COALESCE(custom_title, title) COLLATE NOCASE;
            """;

        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            shows.Add(ReadShow(reader));
        }

        return shows;
    }

    public async Task<bool> IsSubscribedAsync(long collectionId, CancellationToken cancellationToken = default)
    {
        await using var connection = await OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT subscribed_at FROM shows WHERE collection_id = $id;";
        command.Parameters.AddWithValue("$id", collectionId);

        var result = await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false);
        return result is string subscribedAt && subscribedAt.Length > 0;
    }

    public Task UpsertShowAsync(PodcastShow show, CancellationToken cancellationToken = default) =>
        UpsertShowCoreAsync(show, subscribe: false, cancellationToken);

    public Task SubscribeAsync(PodcastShow show, CancellationToken cancellationToken = default) =>
        UpsertShowCoreAsync(show, subscribe: true, cancellationToken);

    private async Task UpsertShowCoreAsync(PodcastShow show, bool subscribe, CancellationToken cancellationToken)
    {
        await using var connection = await OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = subscribe
            ? """
              INSERT INTO shows (collection_id, title, artist_name, feed_url, artwork_url, subscribed_at)
              VALUES ($id, $title, $artist, $feed, $artwork, $subscribed)
              ON CONFLICT(collection_id) DO UPDATE SET
                  title = COALESCE(NULLIF(excluded.title, ''), shows.title),
                  artist_name = COALESCE(NULLIF(excluded.artist_name, ''), shows.artist_name),
                  feed_url = COALESCE(excluded.feed_url, shows.feed_url),
                  artwork_url = COALESCE(excluded.artwork_url, shows.artwork_url),
                  subscribed_at = COALESCE(shows.subscribed_at, excluded.subscribed_at);
              """
            : """
              INSERT INTO shows (collection_id, title, artist_name, feed_url, artwork_url)
              VALUES ($id, $title, $artist, $feed, $artwork)
              ON CONFLICT(collection_id) DO UPDATE SET
                  title = COALESCE(NULLIF(excluded.title, ''), shows.title),
                  artist_name = COALESCE(NULLIF(excluded.artist_name, ''), shows.artist_name),
                  feed_url = COALESCE(excluded.feed_url, shows.feed_url),
                  artwork_url = COALESCE(excluded.artwork_url, shows.artwork_url);
              """;

        command.Parameters.AddWithValue("$id", show.CollectionId);
        command.Parameters.AddWithValue("$title", show.Name);
        command.Parameters.AddWithValue("$artist", show.ArtistName);
        command.Parameters.AddWithValue("$feed", (object?)show.FeedUrl ?? DBNull.Value);
        command.Parameters.AddWithValue("$artwork", (object?)show.ArtworkUrl ?? DBNull.Value);
        if (subscribe)
        {
            command.Parameters.AddWithValue("$subscribed", ToDb(DateTimeOffset.UtcNow));
        }

        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);

        if (!string.IsNullOrWhiteSpace(show.PrimaryGenre))
        {
            await using var genre = connection.CreateCommand();
            genre.CommandText = "UPDATE shows SET genre = $genre WHERE collection_id = $id;";
            genre.Parameters.AddWithValue("$genre", show.PrimaryGenre);
            genre.Parameters.AddWithValue("$id", show.CollectionId);
            await genre.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }
    }

    public async Task UnsubscribeAsync(long collectionId, CancellationToken cancellationToken = default)
    {
        await using var connection = await OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = "DELETE FROM shows WHERE collection_id = $id;";
        command.Parameters.AddWithValue("$id", collectionId);
        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task PatchShowAsync(
        long collectionId,
        string? title,
        string? artworkUrl,
        string? feedUrl,
        CancellationToken cancellationToken = default)
    {
        await using var connection = await OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            UPDATE shows SET
                title = COALESCE($title, title),
                artwork_url = COALESCE($artwork, artwork_url),
                feed_url = COALESCE($feed, feed_url)
            WHERE collection_id = $id;
            """;
        command.Parameters.AddWithValue("$id", collectionId);
        command.Parameters.AddWithValue("$title", (object?)title ?? DBNull.Value);
        command.Parameters.AddWithValue("$artwork", (object?)artworkUrl ?? DBNull.Value);
        command.Parameters.AddWithValue("$feed", (object?)feedUrl ?? DBNull.Value);
        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task RenameShowAsync(
        long collectionId,
        string? customTitle,
        CancellationToken cancellationToken = default)
    {
        await using var connection = await OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = "UPDATE shows SET custom_title = $title WHERE collection_id = $id;";
        command.Parameters.AddWithValue("$id", collectionId);
        var trimmed = customTitle?.Trim();
        command.Parameters.AddWithValue("$title", string.IsNullOrEmpty(trimmed) ? DBNull.Value : trimmed);
        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task<int> ClearShowDataAsync(long collectionId, CancellationToken cancellationToken = default)
    {
        await using var connection = await OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            UPDATE episodes SET
                position_seconds = 0,
                is_played = 0,
                is_favorite = 0,
                last_played_at = NULL,
                downloaded = 0
            WHERE collection_id = $id
              AND (position_seconds <> 0 OR is_played <> 0 OR is_favorite <> 0
                   OR last_played_at IS NOT NULL OR downloaded <> 0);
            """;
        command.Parameters.AddWithValue("$id", collectionId);
        return await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task SaveEpisodesAsync(
        long collectionId,
        IReadOnlyList<FeedEpisode> episodes,
        CancellationToken cancellationToken = default)
    {
        if (episodes.Count == 0)
        {
            return;
        }

        await using var connection = await OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.Transaction = (SqliteTransaction)transaction;
        command.CommandText = """
            INSERT INTO episodes (
                episode_id, collection_id, title, description_html, audio_url, audio_length,
                audio_type, duration_seconds, published_at, season_number, episode_number,
                image_url, chapters_url, transcripts_json, video_url)
            VALUES (
                $id, $show, $title, $description, $audio, $length,
                $type, $duration, $published, $season, $number,
                $image, $chapters, $transcripts, $video)
            ON CONFLICT(episode_id) DO UPDATE SET
                collection_id = excluded.collection_id,
                title = excluded.title,
                description_html = COALESCE(excluded.description_html, episodes.description_html),
                audio_url = COALESCE(excluded.audio_url, episodes.audio_url),
                audio_length = COALESCE(excluded.audio_length, episodes.audio_length),
                audio_type = COALESCE(excluded.audio_type, episodes.audio_type),
                duration_seconds = COALESCE(excluded.duration_seconds, episodes.duration_seconds),
                published_at = COALESCE(excluded.published_at, episodes.published_at),
                season_number = COALESCE(excluded.season_number, episodes.season_number),
                episode_number = COALESCE(excluded.episode_number, episodes.episode_number),
                image_url = COALESCE(excluded.image_url, episodes.image_url),
                chapters_url = COALESCE(excluded.chapters_url, episodes.chapters_url),
                transcripts_json = COALESCE(excluded.transcripts_json, episodes.transcripts_json),
                video_url = excluded.video_url;
            """;

        var id = command.Parameters.Add("$id", SqliteType.Text);
        var show = command.Parameters.Add("$show", SqliteType.Integer);
        var title = command.Parameters.Add("$title", SqliteType.Text);
        var description = command.Parameters.Add("$description", SqliteType.Text);
        var audio = command.Parameters.Add("$audio", SqliteType.Text);
        var length = command.Parameters.Add("$length", SqliteType.Integer);
        var type = command.Parameters.Add("$type", SqliteType.Text);
        var duration = command.Parameters.Add("$duration", SqliteType.Real);
        var published = command.Parameters.Add("$published", SqliteType.Text);
        var season = command.Parameters.Add("$season", SqliteType.Integer);
        var number = command.Parameters.Add("$number", SqliteType.Integer);
        var image = command.Parameters.Add("$image", SqliteType.Text);
        var chapters = command.Parameters.Add("$chapters", SqliteType.Text);
        var transcripts = command.Parameters.Add("$transcripts", SqliteType.Text);

        var video = command.Parameters.Add("$video", SqliteType.Text);

        foreach (var episode in episodes)
        {
            video.Value = (object?)episode.VideoUrl ?? DBNull.Value;
            id.Value = episode.EpisodeId;
            show.Value = collectionId;
            title.Value = episode.Title;
            description.Value = (object?)episode.DescriptionHtml ?? DBNull.Value;
            audio.Value = (object?)episode.AudioUrl ?? DBNull.Value;
            length.Value = (object?)episode.AudioLength ?? DBNull.Value;
            type.Value = (object?)episode.AudioType ?? DBNull.Value;
            duration.Value = episode.Duration is null ? DBNull.Value : episode.Duration.Value.TotalSeconds;
            published.Value = (object?)ToDb(episode.PublishedAt) ?? DBNull.Value;
            season.Value = (object?)episode.SeasonNumber ?? DBNull.Value;
            number.Value = (object?)episode.EpisodeNumber ?? DBNull.Value;
            image.Value = (object?)episode.ImageUrl ?? DBNull.Value;
            chapters.Value = (object?)episode.ChaptersUrl ?? DBNull.Value;
            transcripts.Value = (object?)FeedTranscriptJson.Serialize(episode.Transcripts) ?? DBNull.Value;

            await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }

        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<LibraryEpisode>> GetEpisodesAsync(
        long collectionId,
        int limit = 500,
        CancellationToken cancellationToken = default)
    {
        await using var connection = await OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = EpisodeSelect + """
            WHERE e.collection_id = $show
            ORDER BY (e.published_at IS NULL), e.published_at DESC
            LIMIT $limit;
            """;
        command.Parameters.AddWithValue("$show", collectionId);
        command.Parameters.AddWithValue("$limit", Math.Clamp(limit, 1, 5000));

        return await ReadEpisodesAsync(command, cancellationToken).ConfigureAwait(false);
    }

    public async Task<LibraryEpisode?> GetEpisodeAsync(string episodeId, CancellationToken cancellationToken = default)
    {
        await using var connection = await OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = EpisodeSelect + "WHERE e.episode_id = $id;";
        command.Parameters.AddWithValue("$id", episodeId);

        var episodes = await ReadEpisodesAsync(command, cancellationToken).ConfigureAwait(false);
        return episodes.Count == 0 ? null : episodes[0];
    }

    public async Task<FeedSyncState?> GetFeedSyncStateAsync(long collectionId, CancellationToken cancellationToken = default)
    {
        await using var connection = await OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT etag, last_modified, last_synced_at FROM shows WHERE collection_id = $id;";
        command.Parameters.AddWithValue("$id", collectionId);

        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        if (!await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            return null;
        }

        return new FeedSyncState
        {
            ETag = GetNullableString(reader, 0),
            LastModified = GetNullableString(reader, 1),
            LastSyncedAt = GetNullableDate(reader, 2),
        };
    }

    public async Task SetFeedSyncStateAsync(
        long collectionId,
        FeedSyncState state,
        CancellationToken cancellationToken = default)
    {
        await using var connection = await OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            UPDATE shows SET etag = $etag, last_modified = $modified, last_synced_at = $synced
            WHERE collection_id = $id;
            """;
        command.Parameters.AddWithValue("$id", collectionId);
        command.Parameters.AddWithValue("$etag", (object?)state.ETag ?? DBNull.Value);
        command.Parameters.AddWithValue("$modified", (object?)state.LastModified ?? DBNull.Value);
        command.Parameters.AddWithValue("$synced", (object?)ToDb(state.LastSyncedAt ?? DateTimeOffset.UtcNow) ?? DBNull.Value);
        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task SetPlaybackAsync(
        string episodeId,
        double positionSeconds,
        double durationSeconds,
        CancellationToken cancellationToken = default)
    {
        await using var connection = await OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            UPDATE episodes SET
                position_seconds = MAX(0, $position),
                duration_seconds = CASE WHEN $duration > 0 THEN $duration ELSE duration_seconds END,
                last_played_at = $played
            WHERE episode_id = $id;
            """;
        command.Parameters.AddWithValue("$id", episodeId);
        command.Parameters.AddWithValue("$position", positionSeconds);
        command.Parameters.AddWithValue("$duration", durationSeconds);
        command.Parameters.AddWithValue("$played", ToDb(DateTimeOffset.UtcNow));
        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task MarkPlayedAsync(string episodeId, bool played, CancellationToken cancellationToken = default)
    {
        await using var connection = await OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = "UPDATE episodes SET is_played = $played WHERE episode_id = $id;";
        command.Parameters.AddWithValue("$id", episodeId);
        command.Parameters.AddWithValue("$played", played ? 1 : 0);
        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task<bool> ToggleFavoriteAsync(string episodeId, CancellationToken cancellationToken = default)
    {
        await using var connection = await OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            UPDATE episodes SET is_favorite = 1 - is_favorite
            WHERE episode_id = $id
            RETURNING is_favorite;
            """;
        command.Parameters.AddWithValue("$id", episodeId);

        var result = await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false);
        return result is long value && value != 0;
    }

    public async Task<IReadOnlyList<LibraryEpisode>> GetFavoritesAsync(CancellationToken cancellationToken = default)
    {
        await using var connection = await OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = EpisodeSelect + """
            WHERE e.is_favorite = 1
            ORDER BY (e.published_at IS NULL), e.published_at DESC;
            """;

        return await ReadEpisodesAsync(command, cancellationToken).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<LibraryEpisode>> GetHistoryAsync(
        int limit = 50,
        CancellationToken cancellationToken = default)
    {
        await using var connection = await OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = EpisodeSelect + """
            WHERE e.last_played_at IS NOT NULL
            ORDER BY e.last_played_at DESC
            LIMIT $limit;
            """;
        command.Parameters.AddWithValue("$limit", Math.Clamp(limit, 1, 1000));

        return await ReadEpisodesAsync(command, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Removes one episode from the history (its progress and favorite are kept).</summary>
    public async Task RemoveFromHistoryAsync(string episodeId, CancellationToken cancellationToken = default)
    {
        await using var connection = await OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = "UPDATE episodes SET last_played_at = NULL WHERE episode_id = $id;";
        command.Parameters.AddWithValue("$id", episodeId);
        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Empties the history; returns how many episodes were removed from it.</summary>
    public async Task<int> ClearHistoryAsync(CancellationToken cancellationToken = default)
    {
        await using var connection = await OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = "UPDATE episodes SET last_played_at = NULL WHERE last_played_at IS NOT NULL;";
        return await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Removes every favorite; returns how many there were.</summary>
    public async Task<int> ClearFavoritesAsync(CancellationToken cancellationToken = default)
    {
        await using var connection = await OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = "UPDATE episodes SET is_favorite = 0 WHERE is_favorite = 1;";
        return await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    public ValueTask DisposeAsync()
    {
        _initGate.Dispose();
        return ValueTask.CompletedTask;
    }

    private const string EpisodeSelect = """
        SELECT e.episode_id, e.collection_id, e.title, e.description_html, e.audio_url, e.audio_length,
               e.audio_type, e.duration_seconds, e.published_at, e.season_number, e.episode_number,
               e.image_url, e.chapters_url, e.position_seconds, e.is_played, e.is_favorite,
               e.last_played_at, COALESCE(s.custom_title, s.title), e.transcripts_json, s.artwork_url, e.video_url
        FROM episodes e
        LEFT JOIN shows s ON s.collection_id = e.collection_id

        """;

    private static async Task<bool> EnsureColumnAsync(
        SqliteConnection connection,
        string table,
        string column,
        string definition,
        CancellationToken cancellationToken)
    {
        var exists = false;
        await using (var pragma = connection.CreateCommand())
        {
            pragma.CommandText = $"PRAGMA table_info({table});";
            await using var reader = await pragma.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                if (string.Equals(reader.GetString(1), column, StringComparison.OrdinalIgnoreCase))
                {
                    exists = true;
                    break;
                }
            }
        }

        if (exists)
        {
            return false;
        }

        await using var alter = connection.CreateCommand();
        alter.CommandText = $"ALTER TABLE {table} ADD COLUMN {column} {definition};";
        await alter.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        return true;
    }

    private async Task<SqliteConnection> OpenAsync(CancellationToken cancellationToken)
    {
        await InitializeAsync(cancellationToken).ConfigureAwait(false);
        return await CreateConnectionAsync(cancellationToken).ConfigureAwait(false);
    }

    private async Task<SqliteConnection> CreateConnectionAsync(CancellationToken cancellationToken)
    {
        var connection = new SqliteConnection(_connectionString);
        await connection.OpenAsync(cancellationToken).ConfigureAwait(false);

        await using var pragma = connection.CreateCommand();
        pragma.CommandText = "PRAGMA foreign_keys = ON;";
        await pragma.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);

        return connection;
    }

    private static async Task<List<LibraryEpisode>> ReadEpisodesAsync(
        SqliteCommand command,
        CancellationToken cancellationToken)
    {
        var episodes = new List<LibraryEpisode>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            var seconds = reader.IsDBNull(7) ? (double?)null : reader.GetDouble(7);

            episodes.Add(new LibraryEpisode
            {
                EpisodeId = reader.GetString(0),
                CollectionId = reader.GetInt64(1),
                Title = reader.GetString(2),
                DescriptionHtml = GetNullableString(reader, 3),
                AudioUrl = GetNullableString(reader, 4),
                AudioLength = reader.IsDBNull(5) ? null : reader.GetInt64(5),
                AudioType = GetNullableString(reader, 6),
                Duration = seconds is null ? null : TimeSpan.FromSeconds(seconds.Value),
                PublishedAt = GetNullableDate(reader, 8),
                SeasonNumber = reader.IsDBNull(9) ? null : reader.GetInt32(9),
                EpisodeNumber = reader.IsDBNull(10) ? null : reader.GetInt32(10),
                ImageUrl = GetNullableString(reader, 11),
                ChaptersUrl = GetNullableString(reader, 12),
                PositionSeconds = reader.GetDouble(13),
                IsPlayed = reader.GetInt64(14) != 0,
                IsFavorite = reader.GetInt64(15) != 0,
                LastPlayedAt = GetNullableDate(reader, 16),
                VideoUrl = GetNullableString(reader, 20),
                ShowTitle = GetNullableString(reader, 17),
                ShowArtworkUrl = GetNullableString(reader, 19),
                Transcripts = FeedTranscriptJson.Deserialize(GetNullableString(reader, 18)),
            });
        }

        return episodes;
    }

    private static LibraryShow ReadShow(SqliteDataReader reader) => new()
    {
        CollectionId = reader.GetInt64(0),
        Title = reader.GetString(1),
        ArtistName = reader.GetString(2),
        FeedUrl = GetNullableString(reader, 3),
        ArtworkUrl = GetNullableString(reader, 4),
        SubscribedAt = GetNullableDate(reader, 5),
        SyncState = new FeedSyncState
        {
            ETag = GetNullableString(reader, 6),
            LastModified = GetNullableString(reader, 7),
            LastSyncedAt = GetNullableDate(reader, 8),
        },
        Genre = GetNullableString(reader, 9),
    };

    private static string? GetNullableString(SqliteDataReader reader, int ordinal) =>
        reader.IsDBNull(ordinal) ? null : reader.GetString(ordinal);

    private static DateTimeOffset? GetNullableDate(SqliteDataReader reader, int ordinal)
    {
        var raw = GetNullableString(reader, ordinal);
        if (raw is null)
        {
            return null;
        }

        return DateTimeOffset.TryParse(
            raw,
            CultureInfo.InvariantCulture,
            DateTimeStyles.RoundtripKind,
            out var parsed)
            ? parsed
            : null;
    }

    private static string ToDb(DateTimeOffset value) =>
        value.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture);

    private static string? ToDb(DateTimeOffset? value) => value is null ? null : ToDb(value.Value);
}
