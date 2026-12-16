using System.Text.Json;
using System.Text.Json.Serialization;

namespace Tobira.Core.Feeds;

/// <summary>Source-generated JSON metadata (safe with PublishTrimmed, no runtime reflection).</summary>
[JsonSourceGenerationOptions(DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull)]
[JsonSerializable(typeof(List<FeedTranscript>))]
internal sealed partial class FeedTranscriptJsonContext : JsonSerializerContext;

/// <summary>
/// Compact JSON form for the Podcasting 2.0 transcript references stored with a
/// cached episode. Kept separate from the XML parser so the library can persist
/// the list without keeping the feed around.
/// </summary>
public static class FeedTranscriptJson
{
    public static string? Serialize(IReadOnlyList<FeedTranscript>? transcripts)
    {
        if (transcripts is null || transcripts.Count == 0)
        {
            return null;
        }

        return JsonSerializer.Serialize(transcripts.ToList(), FeedTranscriptJsonContext.Default.ListFeedTranscript);
    }

    /// <summary>Never throws: a corrupt column is treated as "no transcripts".</summary>
    public static IReadOnlyList<FeedTranscript> Deserialize(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return Array.Empty<FeedTranscript>();
        }

        try
        {
            var parsed = JsonSerializer.Deserialize(json, FeedTranscriptJsonContext.Default.ListFeedTranscript);
            return parsed is null
                ? Array.Empty<FeedTranscript>()
                : parsed.Where(static transcript => !string.IsNullOrWhiteSpace(transcript.Url)).ToArray();
        }
        catch (JsonException)
        {
            return Array.Empty<FeedTranscript>();
        }
    }
}
