using Tobira.Core.Feeds;

namespace Tobira.Core.Library;

/// <summary>A show in the local library (subscribed or only cached).</summary>
public sealed record LibraryShow
{
    public required long CollectionId { get; init; }

    public required string Title { get; init; }

    public string ArtistName { get; init; } = string.Empty;

    public string? FeedUrl { get; init; }

    public string? ArtworkUrl { get; init; }

    /// <summary>Null when the show is cached but the user never subscribed.</summary>
    public DateTimeOffset? SubscribedAt { get; init; }

    public FeedSyncState SyncState { get; init; } = FeedSyncState.Empty;

    public string? Genre { get; init; }

    public bool IsSubscribed => SubscribedAt is not null;
}

/// <summary>A cached episode plus its local playback and favorite state.</summary>
public sealed record LibraryEpisode
{
    public required string EpisodeId { get; init; }

    public required long CollectionId { get; init; }

    public required string Title { get; init; }

    public string? DescriptionHtml { get; init; }

    public string? AudioUrl { get; init; }

    public long? AudioLength { get; init; }

    public string? AudioType { get; init; }

    public TimeSpan? Duration { get; init; }

    public DateTimeOffset? PublishedAt { get; init; }

    public int? SeasonNumber { get; init; }

    public int? EpisodeNumber { get; init; }

    public string? ImageUrl { get; init; }

    public string? VideoUrl { get; init; }

    public string? ChaptersUrl { get; init; }

    /// <summary>Podcasting 2.0 transcript references captured from the feed.</summary>
    public IReadOnlyList<FeedTranscript> Transcripts { get; init; } = Array.Empty<FeedTranscript>();

    public double PositionSeconds { get; init; }

    public bool IsPlayed { get; init; }

    public bool IsFavorite { get; init; }

    public DateTimeOffset? LastPlayedAt { get; init; }

    /// <summary>Show title, joined in for favorites and history views.</summary>
    public string? ShowTitle { get; init; }

    public string? ShowArtworkUrl { get; init; }
}
