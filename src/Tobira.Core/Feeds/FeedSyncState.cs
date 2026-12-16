namespace Tobira.Core.Feeds;

/// <summary>Conditional-GET bookkeeping for one feed, persisted with the show.</summary>
public sealed record FeedSyncState
{
    public static readonly FeedSyncState Empty = new();

    public string? ETag { get; init; }

    public string? LastModified { get; init; }

    public DateTimeOffset? LastSyncedAt { get; init; }
}
