namespace Tobira.Core.Tests.Catalog;

/// <summary>
/// Clock that only moves when a test moves it, so rate-limit arithmetic is exact.
/// </summary>
internal sealed class ManualTimeProvider : TimeProvider
{
    public DateTimeOffset UtcNow { get; set; } = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);

    public override DateTimeOffset GetUtcNow() => UtcNow;

    public void Advance(TimeSpan delta) => UtcNow = UtcNow.Add(delta);
}

internal static class Fixtures
{
    public static string Load(string relativePath)
    {
        var path = Path.Combine(AppContext.BaseDirectory, "fixtures", relativePath);
        if (!File.Exists(path))
        {
            throw new FileNotFoundException($"Missing test fixture: {path}", path);
        }

        return File.ReadAllText(path);
    }

    public const string SearchNhk = "itunes/search-nhk.json";

    public const string LookupNhkEpisodes = "itunes/lookup-nhk-episodes.json";

    public const string TopJapan = "itunes/top-jp-podcasts.json";

    /// <summary>Real Japanese feeds recorded on 2026-12-14 plus one authored Podcasting 2.0 fixture.</summary>
    public static class Feeds
    {
        public const string NhkRadioNews = "feeds/nhk-radio-news.xml";

        public const string Kikuhanasu = "feeds/kikuhanasu.xml";

        public const string JlptAnchor = "feeds/jlpt-n1-anchor.xml";

        public const string Podcasting2 = "feeds/podcasting2-sample.xml";
    }

    /// <summary>Subtitle fixtures: one per supported format plus a Podcasting 2.0 transcript JSON.</summary>
    public static class Subtitles
    {
        public const string Srt = "subtitles/sample.srt";

        public const string Vtt = "subtitles/sample.vtt";

        public const string Lrc = "subtitles/sample.lrc";

        public const string TranscriptJson = "subtitles/podcasting2-transcript.json";
    }
}
