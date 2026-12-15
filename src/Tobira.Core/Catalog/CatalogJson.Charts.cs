using System.Text.Json;
using System.Text.RegularExpressions;

namespace Tobira.Core.Catalog;

internal static partial class CatalogJson
{
    public static IReadOnlyList<PodcastGenre> ParseGenres(string json) => Guard<IReadOnlyList<PodcastGenre>>(() =>
    {
        using var document = JsonDocument.Parse(json);
        return document.RootElement.ValueKind == JsonValueKind.Object
            && document.RootElement.TryGetProperty("26", out var root)
                ? Subgenres(root)
                : Array.Empty<PodcastGenre>();
    });

    public static IReadOnlyList<PodcastShow> ParseGenreChart(string json) => Guard<IReadOnlyList<PodcastShow>>(() =>
    {
        using var document = JsonDocument.Parse(json);
        if (!document.RootElement.TryGetProperty("feed", out var feed) || !feed.TryGetProperty("entry", out var entry))
        {
            return Array.Empty<PodcastShow>();
        }

        // A chart with a single show sends an object instead of an array.
        var entries = entry.ValueKind == JsonValueKind.Array ? entry.EnumerateArray().ToList() : new() { entry };
        var shows = new List<PodcastShow>(entries.Count);
        foreach (var item in entries)
        {
            var attributes = Child(Child(item, "id"), "attributes");
            if (attributes.ValueKind != JsonValueKind.Object || GetInt64(attributes, "im:id") is not { } id)
            {
                continue;
            }

            var images = Child(item, "im:image");
            var artwork = images.ValueKind == JsonValueKind.Array && images.GetArrayLength() > 0
                ? Label(images[images.GetArrayLength() - 1])
                : null;
            var category = Child(Child(item, "category"), "attributes");
            var genre = category.ValueKind == JsonValueKind.Object ? GetString(category, "label") : null;

            shows.Add(new PodcastShow
            {
                CollectionId = id,
                Name = Label(Child(item, "im:name")) ?? string.Empty,
                ArtistName = Label(Child(item, "im:artist")) ?? string.Empty,
                ArtworkUrl = artwork?.Replace("170x170bb", "600x600bb", StringComparison.Ordinal),
                PrimaryGenre = genre,
                Genres = genre is null ? Array.Empty<string>() : new[] { genre },
            });
        }

        return shows;
    });

    public static IReadOnlyList<TrendingEpisode> ParseEpisodeChart(string json) => Guard<IReadOnlyList<TrendingEpisode>>(() =>
    {
        using var document = JsonDocument.Parse(json);
        if (!document.RootElement.TryGetProperty("feed", out var feed)
            || !feed.TryGetProperty("results", out var results)
            || results.ValueKind != JsonValueKind.Array)
        {
            return Array.Empty<TrendingEpisode>();
        }

        var episodes = new List<TrendingEpisode>();
        foreach (var item in results.EnumerateArray())
        {
            // The show id only appears inside the episode's web address.
            var match = ShowIdInUrl().Match(GetString(item, "url") ?? string.Empty);
            if (!long.TryParse(GetString(item, "id"), out var trackId) || !match.Success)
            {
                continue;
            }

            episodes.Add(new TrendingEpisode(
                trackId,
                long.Parse(match.Groups[1].Value),
                GetString(item, "name") ?? string.Empty,
                GetString(item, "artistName") ?? string.Empty,
                GetString(item, "artworkUrl100")?.Replace("100x100bb", "600x600bb", StringComparison.Ordinal),
                GetChartGenres(item).FirstOrDefault()));
        }

        return episodes;
    });

    private static IReadOnlyList<PodcastGenre> Subgenres(JsonElement parent)
    {
        var children = Child(parent, "subgenres");
        if (children.ValueKind != JsonValueKind.Object)
        {
            return Array.Empty<PodcastGenre>();
        }

        var genres = new List<PodcastGenre>();
        foreach (var property in children.EnumerateObject())
        {
            if (int.TryParse(property.Name, out var id)
                && property.Value.ValueKind == JsonValueKind.Object
                && GetString(property.Value, "name") is { Length: > 0 } name)
            {
                genres.Add(new PodcastGenre(id, name, Subgenres(property.Value)));
            }
        }

        return genres;
    }

    private static JsonElement Child(JsonElement element, string name) =>
        element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out var value) ? value : default;

    private static string? Label(JsonElement element) =>
        element.ValueKind == JsonValueKind.Object ? GetString(element, "label") : null;

    [GeneratedRegex(@"/id(\d{1,18})")]
    private static partial Regex ShowIdInUrl();
}
