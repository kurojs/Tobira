using Tobira.Core.Updates;

namespace Tobira.Core.Tests.Updates;

public class ChecksumTests : IDisposable
{
    // SHA-256 of the three bytes "abc", the standard test vector.
    private const string Abc = "ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad";

    private readonly string _file = Path.Combine(Path.GetTempPath(), "tobira-checksum-" + Guid.NewGuid().ToString("N"));

    public ChecksumTests() => File.WriteAllText(_file, "abc");

    public void Dispose() => File.Delete(_file);

    [Theory]
    [InlineData(Abc)]
    [InlineData(Abc + "  Tobira-Setup-0.2.0.exe")]
    [InlineData(Abc + " *Tobira-Setup-0.2.0.exe\n")]
    [InlineData("\r\n  " + Abc)]
    public void Reads_the_hash_from_the_usual_formats(string text)
    {
        Assert.True(Checksum.TryParse(text, out var hash));
        Assert.Equal(Abc, hash);
    }

    [Fact]
    public void Hashes_are_compared_in_lowercase()
    {
        Assert.True(Checksum.TryParse(Abc.ToUpperInvariant(), out var hash));
        Assert.Equal(Abc, hash);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("deadbeef")]
    [InlineData("zz7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad")]
    [InlineData("<html>Not Found</html>")]
    public void Refuses_text_that_is_not_a_sha256(string text) => Assert.False(Checksum.TryParse(text, out _));

    [Fact]
    public async Task Computes_the_known_digest() => Assert.Equal(Abc, await Checksum.ComputeAsync(_file));

    [Fact]
    public async Task Accepts_a_file_that_matches() => Assert.True(await Checksum.MatchesAsync(_file, Abc + "  setup.exe"));

    [Fact]
    public async Task Rejects_a_file_that_was_changed()
    {
        await File.WriteAllTextAsync(_file, "abd");

        Assert.False(await Checksum.MatchesAsync(_file, Abc));
    }

    [Fact]
    public async Task Rejects_when_the_checksum_text_is_garbage() => Assert.False(await Checksum.MatchesAsync(_file, "<html>"));
}
