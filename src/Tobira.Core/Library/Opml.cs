using System.Xml;
using System.Xml.Linq;

namespace Tobira.Core.Library;

public sealed record OpmlFeed(string Title, string FeedUrl);

public sealed class OpmlException(string message, Exception? inner = null) : Exception(message, inner);

/// <summary>Subscription import and export in OPML 2.0.</summary>
public static class Opml
{
    public static string Export(IEnumerable<OpmlFeed> feeds)
    {
        var document = new XDocument(
            new XElement("opml",
                new XAttribute("version", "2.0"),
                new XElement("head", new XElement("title", "Tobira")),
                new XElement("body", feeds.Select(feed => new XElement("outline",
                    new XAttribute("type", "rss"),
                    new XAttribute("text", feed.Title),
                    new XAttribute("title", feed.Title),
                    new XAttribute("xmlUrl", feed.FeedUrl))))));

        return "<?xml version=\"1.0\" encoding=\"utf-8\"?>\n" + document;
    }

    /// <summary>Reads feeds at any folder depth; skips non-http entries and repeated URLs.</summary>
    public static IReadOnlyList<OpmlFeed> Import(string xml) => Parse(xml).Feeds;

    /// <summary>Like Import, and also counts the outlines that had an xmlUrl which could not be used.</summary>
    public static OpmlParseResult Parse(string xml)
    {
        XDocument document;
        try
        {
            var settings = new XmlReaderSettings { DtdProcessing = DtdProcessing.Ignore, XmlResolver = null };
            using var reader = XmlReader.Create(new StringReader(xml.TrimStart('\uFEFF')), settings);
            document = XDocument.Load(reader);
        }
        catch (XmlException ex)
        {
            throw new OpmlException("The OPML file is not valid XML.", ex);
        }

        if (document.Root?.Name.LocalName != "opml")
        {
            throw new OpmlException("The file is not an OPML document.");
        }

        var seen = new HashSet<string>(StringComparer.Ordinal);
        var feeds = new List<OpmlFeed>();
        var skipped = 0;
        foreach (var outline in document.Root.Descendants("outline"))
        {
            var url = Attribute(outline, "xmlUrl")?.Trim();
            if (string.IsNullOrEmpty(url))
            {
                // A folder or an outline without a feed: nothing to import, nothing lost.
                continue;
            }

            if (!Uri.TryCreate(url, UriKind.Absolute, out var uri)
                || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
            {
                skipped++;
                continue;
            }

            if (!seen.Add(url))
            {
                continue;
            }

            var title = Attribute(outline, "title") ?? Attribute(outline, "text");
            feeds.Add(new OpmlFeed(string.IsNullOrWhiteSpace(title) ? url : title, url));
        }

        return new OpmlParseResult(feeds, skipped);
    }

    // Other apps write xmlUrl, xmlurl or XMLURL; attribute names in OPML are not consistent in practice.
    private static string? Attribute(XElement element, string name) =>
        element.Attributes().FirstOrDefault(a => string.Equals(a.Name.LocalName, name, StringComparison.OrdinalIgnoreCase))?.Value;
}

/// <summary>Feeds read from an OPML file and how many entries had a feed address that could not be used.</summary>
public sealed record OpmlParseResult(IReadOnlyList<OpmlFeed> Feeds, int Skipped);
