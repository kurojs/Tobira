namespace Tobira.Core.Library;

/// <summary>Read models for Home and the library pages.</summary>
public sealed partial class SqliteLibraryRepository
{
    public Task<IReadOnlyList<LibraryEpisode>> GetInProgressAsync(int limit = 20, CancellationToken cancellationToken = default) =>
        QueryEpisodesAsync(
            """
            WHERE e.last_played_at IS NOT NULL AND e.position_seconds > 5 AND e.is_played = 0
            ORDER BY e.last_played_at DESC
            LIMIT $value;
            """,
            Math.Clamp(limit, 1, 1000),
            cancellationToken);

    public Task<IReadOnlyList<LibraryEpisode>> GetRecentEpisodesAsync(
        DateTimeOffset since,
        CancellationToken cancellationToken = default) =>
        QueryEpisodesAsync(
            """
            WHERE s.subscribed_at IS NOT NULL AND e.published_at >= $value
            ORDER BY e.published_at DESC
            LIMIT 300;
            """,
            ToDb(since),
            cancellationToken);

    public Task<IReadOnlyList<LibraryEpisode>> GetLatestPerShowAsync(CancellationToken cancellationToken = default) =>
        QueryEpisodesAsync(
            """
            WHERE s.subscribed_at IS NOT NULL AND e.episode_id IN (
                SELECT episode_id FROM (
                    SELECT episode_id, ROW_NUMBER() OVER (
                        PARTITION BY collection_id
                        ORDER BY (published_at IS NULL), published_at DESC) AS rn
                    FROM episodes)
                WHERE rn = 1)
            ORDER BY (e.published_at IS NULL), e.published_at DESC;
            """,
            null,
            cancellationToken);

    public Task<IReadOnlyList<LibraryEpisode>> GetDownloadedAsync(CancellationToken cancellationToken = default) =>
        QueryEpisodesAsync(
            """
            WHERE e.downloaded = 1
            ORDER BY (e.published_at IS NULL), e.published_at DESC;
            """,
            null,
            cancellationToken);

    public async Task SetDownloadedAsync(string episodeId, bool downloaded, CancellationToken cancellationToken = default)
    {
        await using var connection = await OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = "UPDATE episodes SET downloaded = $value WHERE episode_id = $id;";
        command.Parameters.AddWithValue("$id", episodeId);
        command.Parameters.AddWithValue("$value", downloaded ? 1 : 0);
        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    private async Task<IReadOnlyList<LibraryEpisode>> QueryEpisodesAsync(
        string clause,
        object? value,
        CancellationToken cancellationToken)
    {
        await using var connection = await OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = EpisodeSelect + clause;
        if (value is not null)
        {
            command.Parameters.AddWithValue("$value", value);
        }

        return await ReadEpisodesAsync(command, cancellationToken).ConfigureAwait(false);
    }
}
