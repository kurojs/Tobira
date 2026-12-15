namespace Tobira.Core.Catalog;

/// <summary>One Apple Podcasts category; names come in the storefront's language.</summary>
public sealed record PodcastGenre(int Id, string Name, IReadOnlyList<PodcastGenre> Subgenres);

/// <summary>An episode from Apple's "trending episodes" chart.</summary>
public sealed record TrendingEpisode(long TrackId, long CollectionId, string Title, string ShowName, string? ArtworkUrl, string? Genre = null);
