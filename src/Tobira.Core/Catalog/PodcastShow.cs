namespace Tobira.Core.Catalog;

/// <summary>
/// A podcast show from the Apple Podcasts (Japan) catalog.
/// </summary>
public sealed record PodcastShow
{
    /// <summary>Apple collection id (stable per show).</summary>
    public required long CollectionId { get; init; }

    /// <summary>Show name.</summary>
    public required string Name { get; init; }

    /// <summary>Publisher / artist name.</summary>
    public string ArtistName { get; init; } = string.Empty;

    /// <summary>RSS feed the audio actually comes from. Null when Apple does not expose it.</summary>
    public string? FeedUrl { get; init; }

    /// <summary>Largest available artwork URL.</summary>
    public string? ArtworkUrl { get; init; }

    /// <summary>Primary genre name (localized by Apple).</summary>
    public string? PrimaryGenre { get; init; }

    /// <summary>All genre names.</summary>
    public IReadOnlyList<string> Genres { get; init; } = Array.Empty<string>();

    /// <summary>Episode count reported by Apple.</summary>
    public int TrackCount { get; init; }

    /// <summary>True when the show can be subscribed to and played.</summary>
    public bool HasFeed => !string.IsNullOrWhiteSpace(FeedUrl);
}
