using System.Security.Cryptography;
using System.Text;

namespace Tobira.Core.Playback;

/// <summary>
/// Deterministic file names for downloaded audio. Episode ids can be arbitrary
/// feed guids or URLs, so the stem is a hash and the extension comes from the
/// audio URL. Pure logic, unit tested.
/// </summary>
public static class AudioFileNaming
{
    public const string FallbackExtension = ".mp3";

    private static readonly HashSet<string> KnownExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".mp3", ".m4a", ".m4b", ".mp4", ".m4v", ".mov", ".aac", ".ogg", ".oga", ".opus", ".wav", ".flac", ".webm",
    };

    /// <summary>Lowercase SHA-256 hex of the episode id; stable across runs and platforms.</summary>
    public static string Stem(string episodeId)
    {
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(episodeId ?? string.Empty));
        return Convert.ToHexString(bytes).ToLowerInvariant();
    }

    /// <summary>
    /// Extension taken from the URL path, ignoring query strings and fragments
    /// (CDNs love <c>episode.mp3?token=...</c>).
    /// </summary>
    public static string ExtensionFromUrl(string? url)
    {
        if (string.IsNullOrWhiteSpace(url)
            || !Uri.TryCreate(url, UriKind.Absolute, out var uri))
        {
            return FallbackExtension;
        }

        var extension = Path.GetExtension(uri.AbsolutePath);
        return KnownExtensions.Contains(extension) ? extension.ToLowerInvariant() : FallbackExtension;
    }

    public static string FileName(string episodeId, string? audioUrl) =>
        Stem(episodeId) + ExtensionFromUrl(audioUrl);
}
