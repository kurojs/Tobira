using System.Security.Cryptography;

namespace Tobira.Core.Updates;

/// <summary>SHA-256 checks for downloaded installers, using the "hash  filename" format of sha256sum.</summary>
public static class Checksum
{
    /// <summary>Reads the hash from the first line of a .sha256 file; accepts a bare hash or "hash *name".</summary>
    public static bool TryParse(string? text, out string hash)
    {
        hash = string.Empty;
        var first = text?.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).FirstOrDefault();
        if (first is null || first.Length != 64 || !first.All(Uri.IsHexDigit))
        {
            return false;
        }

        hash = first.ToLowerInvariant();
        return true;
    }

    public static async Task<string> ComputeAsync(string path, CancellationToken cancellation = default)
    {
        await using var stream = File.OpenRead(path);
        var bytes = await SHA256.HashDataAsync(stream, cancellation).ConfigureAwait(false);
        return Convert.ToHexStringLower(bytes);
    }

    /// <summary>True when the file's SHA-256 equals the hash written in the .sha256 text.</summary>
    public static async Task<bool> MatchesAsync(string path, string checksumText, CancellationToken cancellation = default) =>
        TryParse(checksumText, out var expected) && await ComputeAsync(path, cancellation).ConfigureAwait(false) == expected;
}
