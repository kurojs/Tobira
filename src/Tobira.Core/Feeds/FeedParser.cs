using System.Globalization;
using System.Xml;
using System.Xml.Linq;

namespace Tobira.Core.Feeds;

/// <summary>
/// RSS 2.0 reader with the iTunes namespace and the Podcasting 2.0 chapters and
/// transcript tags. Every optional field degrades to null; only unreadable XML is
/// an error, and that error is typed (<see cref="FeedException"/>).
/// </summary>
public static class FeedParser
{
    private static readonly XNamespace Itunes = "http://www.itunes.com/dtds/podcast-1.0.dtd";
    private static readonly XNamespace Podcast = "https://podcastindex.org/namespace/1.0";
    private static readonly XNamespace Content = "http://purl.org/rss/1.0/modules/content/";
    private static readonly XNamespace Dc = "http://purl.org/dc/elements/1.1/";
    private static readonly XNamespace Atom = "http://www.w3.org/2005/Atom";

    public static FeedDocument Parse(string xml)
    {
        if (string.IsNullOrWhiteSpace(xml))
        {
            throw new FeedException("The feed is empty.");
        }

        XDocument document;
        try
        {
            var settings = new XmlReaderSettings
            {
                DtdProcessing = DtdProcessing.Ignore,
                XmlResolver = null,
                IgnoreWhitespace = true,
            };

            using var reader = XmlReader.Create(new StringReader(xml), settings);
            document = XDocument.Load(reader);
        }
        catch (XmlException ex)
        {
            throw new FeedException("The feed is not valid XML.", ex);
        }

        var channel = document.Root?.Element("channel");
        if (channel is null)
        {
            throw new FeedException("The feed has no RSS channel element.");
        }

        var channelImage = Value(channel.Element(Itunes + "image"), "href")
            ?? Value(channel.Element("image")?.Element("url"));

        var episodes = new List<FeedEpisode>();
        foreach (var item in channel.Elements("item"))
        {
            var episode = ParseEpisode(item, channelImage);
            if (episode is not null)
            {
                episodes.Add(episode);
            }
        }

        return new FeedDocument
        {
            Title = Decoded(Value(channel.Element("title"))) ?? "Untitled feed",
            Description = Value(channel.Element("description")) ?? Value(channel.Element(Itunes + "summary")),
            Link = Value(channel.Element("link")),
            Language = Value(channel.Element("language")),
            Author = Value(channel.Element(Itunes + "author")) ?? Value(channel.Element(Dc + "creator")),
            ImageUrl = channelImage,
            SelfUrl = Value(channel.Element(Atom + "link"), "href"),
            Episodes = episodes,
        };
    }

    private static FeedEpisode? ParseEpisode(XElement item, string? channelImage)
    {
        var title = Value(item.Element("title"));
        var enclosure = item.Element("enclosure");
        var audioUrl = Value(enclosure, "url");
        var guid = Value(item.Element("guid"));

        // Without a title there is nothing to show; a missing enclosure only makes
        // the episode unplayable, which the UI can still list.
        if (string.IsNullOrWhiteSpace(title))
        {
            return null;
        }

        var episodeId = !string.IsNullOrWhiteSpace(guid)
            ? guid!
            : audioUrl ?? title;

        var description = Value(item.Element(Content + "encoded"))
            ?? Value(item.Element("description"))
            ?? Value(item.Element(Itunes + "summary"));

        return new FeedEpisode
        {
            EpisodeId = episodeId,
            Title = Decoded(title) ?? string.Empty,
            DescriptionHtml = description,
            AudioUrl = audioUrl,
            AudioLength = ParseLong(Value(enclosure, "length")),
            AudioType = Value(enclosure, "type"),
            VideoUrl = ParseVideo(item),
            Duration = ParseDuration(Value(item.Element(Itunes + "duration"))),
            PublishedAt = ParseDate(Value(item.Element("pubDate"))),
            SeasonNumber = ParseInt(Value(item.Element(Itunes + "season"))),
            EpisodeNumber = ParseInt(Value(item.Element(Itunes + "episode"))),
            ImageUrl = Value(item.Element(Itunes + "image"), "href") ?? channelImage,
            Explicit = IsExplicit(Value(item.Element(Itunes + "explicit"))),
            ChaptersUrl = Value(item.Element(Podcast + "chapters"), "url"),
            Transcripts = ParseTranscripts(item),
            EpisodeType = Value(item.Element(Itunes + "episodeType")),
            Link = Value(item.Element("link")),
        };
    }

    // HLS adapts to the connection, so it wins over a plain file. An HLS entry counts as video only
    // when a video file sits beside it or it declares a picture height.
    private static string? ParseVideo(XElement item)
    {
        string? hls = null, file = null;
        var hlsHasPicture = false;
        foreach (var element in item.Elements(Podcast + "alternateEnclosure"))
        {
            var type = Value(element, "type") ?? string.Empty;
            var uri = element.Elements(Podcast + "source").Select(s => Value(s, "uri"))
                .FirstOrDefault(u => u is not null && u.StartsWith("http", StringComparison.OrdinalIgnoreCase));
            if (uri is null)
            {
                continue;
            }

            if (type.Contains("mpegurl", StringComparison.OrdinalIgnoreCase))
            {
                hls ??= uri;
                hlsHasPicture |= Value(element, "height") is not null;
            }
            else if (type.StartsWith("video/", StringComparison.OrdinalIgnoreCase))
            {
                file ??= uri;
            }
        }

        return hls is not null && (file is not null || hlsHasPicture) ? hls : file;
    }

    private static IReadOnlyList<FeedTranscript> ParseTranscripts(XElement item)
    {
        var transcripts = new List<FeedTranscript>();
        foreach (var element in item.Elements(Podcast + "transcript"))
        {
            var url = Value(element, "url");
            if (string.IsNullOrWhiteSpace(url))
            {
                continue;
            }

            transcripts.Add(new FeedTranscript
            {
                Url = url!,
                ContentType = Value(element, "type"),
                Language = Value(element, "language"),
            });
        }

        return transcripts;
    }

    /// <summary>
    /// iTunes durations appear as "HH:MM:SS", "MM:SS" or raw seconds, and
    /// occasionally as garbage. Anything unparseable becomes null.
    /// </summary>
    public static TimeSpan? ParseDuration(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return null;
        }

        var parts = raw.Trim().Split(':', StringSplitOptions.TrimEntries);
        if (parts.Length > 3)
        {
            return null;
        }

        double seconds = 0;
        foreach (var part in parts)
        {
            if (!double.TryParse(part, NumberStyles.Float, CultureInfo.InvariantCulture, out var value)
                || value < 0)
            {
                return null;
            }

            seconds = (seconds * 60) + value;
        }

        return seconds <= 0 ? null : TimeSpan.FromSeconds(seconds);
    }

    private static DateTimeOffset? ParseDate(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return null;
        }

        return DateTimeOffset.TryParse(
            raw,
            CultureInfo.InvariantCulture,
            DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal,
            out var parsed)
            ? parsed
            : null;
    }

    private static int? ParseInt(string? raw) =>
        int.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out var value) ? value : null;

    private static long? ParseLong(string? raw) =>
        long.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out var value) ? value : null;

    private static bool IsExplicit(string? raw) =>
        raw is not null && (raw.Trim().Equals("yes", StringComparison.OrdinalIgnoreCase)
            || raw.Trim().Equals("true", StringComparison.OrdinalIgnoreCase)
            || raw.Trim().Equals("explicit", StringComparison.OrdinalIgnoreCase));

    // Many feeds escape titles twice (or put entities inside CDATA), e.g. "i&#039;m".
    private static string? Decoded(string? text) =>
        text is null ? null : System.Net.WebUtility.HtmlDecode(text);

    private static string? Value(XElement? element, string? attributeName = null)
    {
        if (element is null)
        {
            return null;
        }

        var raw = attributeName is null ? element.Value : element.Attribute(attributeName)?.Value;
        if (string.IsNullOrWhiteSpace(raw))
        {
            return null;
        }

        return raw.Trim();
    }
}
