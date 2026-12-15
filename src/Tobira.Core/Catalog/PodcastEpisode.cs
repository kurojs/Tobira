namespace Tobira.Core.Catalog;

/// <summary>
/// An episode returned by the iTunes lookup endpoint.
/// </summary>
public sealed record PodcastEpisode
{
    /// <summary>Apple track id (also the GUID used by the RSS feed on most hosts).</summary>
    public required long TrackId { get; init; }

    /// <summary>Episode title.</summary>
    public required string Title { get; init; }

    /// <summary>Show description / notes.</summary>
    public string? Description { get; init; }

    /// <summary>Direct audio URL from the publisher (not Apple).</summary>
    public string? AudioUrl { get; init; }

    /// <summary>Audio file extension when known (mp3, m4a...).</summary>
    public string? FileExtension { get; init; }

    /// <summary>Publication date.</summary>
    public DateTimeOffset? ReleaseDate { get; init; }

    /// <summary>Duration when Apple reports it.</summary>
    public TimeSpan? Duration { get; init; }

    /// <summary>Episode artwork, falls back to the show artwork.</summary>
    public string? ArtworkUrl { get; init; }

    /// <summary>Show name this episode belongs to.</summary>
    public string? ShowName { get; init; }

    /// <summary>Apple collection id of the show (present in episode searches).</summary>
    public long? ShowId { get; init; }

    /// <summary>RSS feed of the show when Apple reports it with the episode.</summary>
    public string? FeedUrl { get; init; }

    /// <summary>First genre Apple lists for the episode.</summary>
    public string? Genre { get; init; }
}
