namespace Tobira.Core.Feeds;

/// <summary>
/// Raised when a feed cannot be downloaded or parsed. Callers treat it as a
/// user-facing "this feed is unavailable" state, never as a crash.
/// </summary>
public sealed class FeedException : Exception
{
    public FeedException(string message, Exception? innerException = null)
        : base(message, innerException)
    {
    }
}

/// <summary>A Podcasting 2.0 transcript reference attached to an episode.</summary>
public sealed record FeedTranscript
{
    public required string Url { get; init; }

    /// <summary>MIME type: text/vtt, application/srt, application/json, text/plain...</summary>
    public string? ContentType { get; init; }

    /// <summary>BCP-47 language tag (ja, en...).</summary>
    public string? Language { get; init; }
}

/// <summary>One episode from an RSS feed.</summary>
public sealed record FeedEpisode
{
    /// <summary>Stable identifier: guid when present, otherwise the audio URL.</summary>
    public required string EpisodeId { get; init; }

    public required string Title { get; init; }

    /// <summary>Show notes. May contain HTML.</summary>
    public string? DescriptionHtml { get; init; }

    /// <summary>Direct audio URL from the publisher.</summary>
    public string? AudioUrl { get; init; }

    /// <summary>Size in bytes when the enclosure declares it.</summary>
    public long? AudioLength { get; init; }

    /// <summary>Enclosure MIME type (audio/mpeg, audio/x-m4a...).</summary>
    public string? AudioType { get; init; }

    public TimeSpan? Duration { get; init; }

    public DateTimeOffset? PublishedAt { get; init; }

    public int? SeasonNumber { get; init; }

    public int? EpisodeNumber { get; init; }

    /// <summary>Episode artwork, falls back to the channel artwork.</summary>
    public string? ImageUrl { get; init; }

    public bool Explicit { get; init; }

    /// <summary>Video version (podcast:alternateEnclosure), when the audio enclosure has one.</summary>
    public string? VideoUrl { get; init; }

    /// <summary>Podcasting 2.0 chapters JSON URL.</summary>
    public string? ChaptersUrl { get; init; }

    /// <summary>Podcasting 2.0 transcripts.</summary>
    public IReadOnlyList<FeedTranscript> Transcripts { get; init; } = Array.Empty<FeedTranscript>();

    /// <summary>Episode type: full, trailer, bonus.</summary>
    public string? EpisodeType { get; init; }

    /// <summary>Web page for this episode, when the publisher provides one.</summary>
    public string? Link { get; init; }
}

/// <summary>A parsed podcast feed.</summary>
public sealed record FeedDocument
{
    public required string Title { get; init; }

    public string? Description { get; init; }

    public string? Link { get; init; }

    public string? Language { get; init; }

    public string? Author { get; init; }

    public string? ImageUrl { get; init; }

    /// <summary>Publisher-declared canonical feed URL, when present.</summary>
    public string? SelfUrl { get; init; }

    /// <summary>Episodes ordered newest first, as published by the feed.</summary>
    public IReadOnlyList<FeedEpisode> Episodes { get; init; } = Array.Empty<FeedEpisode>();
}
