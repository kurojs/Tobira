using Tobira.Core.Playback;

namespace Tobira.Core.Tests.Playback;

public class AudioFileNamingTests
{
    [Fact]
    public void Stem_IsStableAndDistinct()
    {
        var a = AudioFileNaming.Stem("https://example.com/ep1.mp3");
        var b = AudioFileNaming.Stem("https://example.com/ep1.mp3");
        var c = AudioFileNaming.Stem("https://example.com/ep2.mp3");

        Assert.Equal(a, b);
        Assert.NotEqual(a, c);
        Assert.Equal(64, a.Length);
        Assert.All(a, ch => Assert.Contains(ch, "0123456789abcdef"));
    }

    [Fact]
    public void Stem_HandlesEmptyId()
    {
        Assert.Equal(64, AudioFileNaming.Stem(string.Empty).Length);
    }

    [Theory]
    [InlineData("https://cdn.example.com/a/b/episode.mp3", ".mp3")]
    [InlineData("https://cdn.example.com/a/episode.M4A", ".m4a")]
    [InlineData("https://cdn.example.com/episode.ogg?token=abc", ".ogg")]
    [InlineData("https://cdn.example.com/episode.opus#t=10", ".opus")]
    [InlineData("https://cdn.example.com/episode.flac", ".flac")]
    public void ExtensionFromUrl_ReadsPathAndIgnoresQueryAndFragment(string url, string expected)
    {
        Assert.Equal(expected, AudioFileNaming.ExtensionFromUrl(url));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("not a url")]
    [InlineData("https://cdn.example.com/stream")]
    [InlineData("https://cdn.example.com/file.exe")]
    public void ExtensionFromUrl_FallsBackToMp3(string? url)
    {
        Assert.Equal(AudioFileNaming.FallbackExtension, AudioFileNaming.ExtensionFromUrl(url));
    }

    [Fact]
    public void FileName_CombinesHashAndExtension()
    {
        var name = AudioFileNaming.FileName("id-1", "https://cdn.example.com/x.m4a");

        Assert.Equal(AudioFileNaming.Stem("id-1") + ".m4a", name);
        Assert.DoesNotContain('/', name);
        Assert.DoesNotContain(':', name);
    }
}
