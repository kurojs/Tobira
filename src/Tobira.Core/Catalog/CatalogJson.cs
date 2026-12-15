using System.Text.Json;

namespace Tobira.Core.Catalog;

/// <summary>
/// Defensive JSON readers for the three catalog payloads. Every field is optional
/// on the wire, so nothing here may throw on a missing or mistyped property.
/// </summary>
internal static partial class CatalogJson
{
    public static IReadOnlyList<PodcastShow> ParseShows(string json) => Guard(() => ParseShowsCore(json));

    public static IReadOnlyList<PodcastEpisode> ParseEpisodes(string json) => Guard(() => ParseEpisodesCore(json));

    public static IReadOnlyList<PodcastShow> ParseCharts(string json) => Guard(() => ParseChartsCore(json));

    /// <summary>Normalizes malformed payloads into a single typed failure.</summary>
    private static T Guard<T>(Func<T> parse)
    {
        try
        {
            return parse();
        }
        catch (JsonException ex)
        {
            throw new CatalogException("Malformed catalog JSON response.", null, ex);
        }
    }

    private static IReadOnlyList<PodcastShow> ParseShowsCore(string json)
    {
        using var document = JsonDocument.Parse(json);
        if (!document.RootElement.TryGetProperty("results", out var results) || results.ValueKind != JsonValueKind.Array)
        {
            return Array.Empty<PodcastShow>();
        }

        var shows = new List<PodcastShow>(results.GetArrayLength());
        foreach (var item in results.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.Object)
            {
                continue;
            }

            var collectionId = GetInt64(item, "collectionId") ?? GetInt64(item, "trackId");
            if (collectionId is null)
            {
                continue;
            }

            shows.Add(new PodcastShow
            {
                CollectionId = collectionId.Value,
                Name = GetString(item, "collectionName") ?? GetString(item, "trackName") ?? string.Empty,
                ArtistName = GetString(item, "artistName") ?? string.Empty,
                FeedUrl = GetString(item, "feedUrl"),
                ArtworkUrl = GetString(item, "artworkUrl600") ?? GetString(item, "artworkUrl100"),
                PrimaryGenre = GetString(item, "primaryGenreName"),
                Genres = GetStringArray(item, "genres"),
                TrackCount = (int)(GetInt64(item, "trackCount") ?? 0),
            });
        }

        return shows;
    }

    private static IReadOnlyList<PodcastEpisode> ParseEpisodesCore(string json)
    {
        using var document = JsonDocument.Parse(json);        if (!document.RootElement.TryGetProperty("results", out var results) || results.ValueKind != JsonValueKind.Array)
        {
            return Array.Empty<PodcastEpisode>();
        }

        var episodes = new List<PodcastEpisode>();
        foreach (var item in results.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.Object)
            {
                continue;
            }

            var wrapperType = GetString(item, "wrapperType");
            if (!string.Equals(wrapperType, "podcastEpisode", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var trackId = GetInt64(item, "trackId");
            if (trackId is null)
            {
                continue;
            }

            var millis = GetInt64(item, "trackTimeMillis");

            episodes.Add(new PodcastEpisode
            {
                TrackId = trackId.Value,
                Title = GetString(item, "trackName") ?? string.Empty,
                Description = GetString(item, "description") ?? GetString(item, "shortDescription"),
                AudioUrl = GetString(item, "episodeUrl"),
                FileExtension = GetString(item, "episodeFileExtension"),
                ReleaseDate = GetDateTimeOffset(item, "releaseDate"),
                Duration = millis is null ? null : TimeSpan.FromMilliseconds(millis.Value),
                ArtworkUrl = GetString(item, "artworkUrl600") ?? GetString(item, "artworkUrl160"),
                ShowName = GetString(item, "collectionName"),
                ShowId = GetInt64(item, "collectionId"),
                FeedUrl = GetString(item, "feedUrl"),
                Genre = GetChartGenres(item).FirstOrDefault(),
            });
        }

        return episodes;
    }

    private static IReadOnlyList<PodcastShow> ParseChartsCore(string json)
    {
        using var document = JsonDocument.Parse(json);
        if (!document.RootElement.TryGetProperty("feed", out var feed)
            || feed.ValueKind != JsonValueKind.Object
            || !feed.TryGetProperty("results", out var results)
            || results.ValueKind != JsonValueKind.Array)
        {
            return Array.Empty<PodcastShow>();
        }

        var shows = new List<PodcastShow>(results.GetArrayLength());
        foreach (var item in results.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.Object)
            {
                continue;
            }

            if (!long.TryParse(GetString(item, "id"), out var id))
            {
                continue;
            }

            shows.Add(new PodcastShow
            {
                CollectionId = id,
                Name = GetString(item, "name") ?? string.Empty,
                ArtistName = GetString(item, "artistName") ?? string.Empty,
                ArtworkUrl = GetString(item, "artworkUrl100"),
                Genres = GetChartGenres(item),
                TrackCount = 0,
            });
        }

        return shows;
    }

    /// <summary>Charts send either an array of genre objects or an empty string.</summary>
    private static IReadOnlyList<string> GetChartGenres(JsonElement item)
    {
        if (!item.TryGetProperty("genres", out var genres) || genres.ValueKind != JsonValueKind.Array)
        {
            return Array.Empty<string>();
        }

        var names = new List<string>();
        foreach (var genre in genres.EnumerateArray())
        {
            if (genre.ValueKind == JsonValueKind.Object)
            {
                var name = GetString(genre, "name");
                if (!string.IsNullOrWhiteSpace(name))
                {
                    names.Add(name);
                }
            }
            else if (genre.ValueKind == JsonValueKind.String)
            {
                var name = genre.GetString();
                if (!string.IsNullOrWhiteSpace(name))
                {
                    names.Add(name);
                }
            }
        }

        return names;
    }

    private static string? GetString(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;

    private static long? GetInt64(JsonElement element, string name)
    {
        if (!element.TryGetProperty(name, out var value))
        {
            return null;
        }

        return value.ValueKind switch
        {
            JsonValueKind.Number when value.TryGetInt64(out var number) => number,
            JsonValueKind.String when long.TryParse(value.GetString(), out var parsed) => parsed,
            _ => null,
        };
    }

    private static DateTimeOffset? GetDateTimeOffset(JsonElement element, string name)
    {
        var raw = GetString(element, name);
        return DateTimeOffset.TryParse(raw, out var parsed) ? parsed : null;
    }

    private static IReadOnlyList<string> GetStringArray(JsonElement element, string name)
    {
        if (!element.TryGetProperty(name, out var value) || value.ValueKind != JsonValueKind.Array)
        {
            return Array.Empty<string>();
        }

        var items = new List<string>();
        foreach (var entry in value.EnumerateArray())
        {
            if (entry.ValueKind == JsonValueKind.String)
            {
                var text = entry.GetString();
                if (!string.IsNullOrWhiteSpace(text))
                {
                    items.Add(text);
                }
            }
        }

        return items;
    }
}
