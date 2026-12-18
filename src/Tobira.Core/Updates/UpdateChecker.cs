using System.Text.Json;
using System.Text.RegularExpressions;

namespace Tobira.Core.Updates;

/// <summary>A newer release published on GitHub, with everything needed to download and verify its installer.</summary>
public sealed record UpdateInfo(
    AppVersion Version,
    string Title,
    string Notes,
    Uri ReleaseUrl,
    Uri InstallerUrl,
    Uri ChecksumUrl,
    long Size);

/// <summary>
/// Looks for a newer release of Tobira on GitHub. A release is only offered when its installer
/// and the matching .sha256 file are attached and both live under this repository, so the app
/// never runs something it cannot verify.
/// </summary>
public static partial class UpdateChecker
{
    private const int MaxNotesLength = 4000;

    [GeneratedRegex(@"^Tobira-Setup-[0-9A-Za-z.\-]+\.exe$")]
    private static partial Regex InstallerName();

    /// <summary>Returns the latest release when it is newer than <paramref name="current"/>; null when up to date or when nothing usable is published.</summary>
    public static async Task<UpdateInfo?> CheckAsync(HttpClient http, AppVersion current, CancellationToken cancellation = default)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, AppInfo.LatestReleaseApi);
        request.Headers.Accept.ParseAdd("application/vnd.github+json");
        // GitHub refuses requests that do not say who is asking.
        request.Headers.UserAgent.ParseAdd($"{AppInfo.ProductName}/{current}");
        using var response = await http.SendAsync(request, cancellation).ConfigureAwait(false);

        // No release yet, or the repository is not public: nothing to offer, and nothing to report as an error.
        if (response.StatusCode == System.Net.HttpStatusCode.NotFound)
        {
            return null;
        }

        response.EnsureSuccessStatusCode();
        var json = await response.Content.ReadAsStringAsync(cancellation).ConfigureAwait(false);
        return Parse(json, current);
    }

    public static UpdateInfo? Parse(string json, AppVersion current)
    {
        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(json);
        }
        catch (JsonException)
        {
            return null;
        }

        using (document)
        {
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object || Flag(root, "draft") || Flag(root, "prerelease"))
            {
                return null;
            }

            if (!AppVersion.TryParse(Text(root, "tag_name"), out var version) || version.IsPreRelease || version <= current)
            {
                return null;
            }

            if (!Uri.TryCreate(Text(root, "html_url"), UriKind.Absolute, out var page) || !IsOwn(page, "/releases/"))
            {
                return null;
            }

            Uri? installer = null;
            Uri? checksum = null;
            long size = 0;
            if (root.TryGetProperty("assets", out var assets) && assets.ValueKind == JsonValueKind.Array)
            {
                foreach (var asset in assets.EnumerateArray())
                {
                    var name = Text(asset, "name");
                    if (!Uri.TryCreate(Text(asset, "browser_download_url"), UriKind.Absolute, out var url) || !IsOwn(url, "/releases/download/"))
                    {
                        continue;
                    }

                    if (InstallerName().IsMatch(name))
                    {
                        installer = url;
                        size = asset.TryGetProperty("size", out var length) && length.TryGetInt64(out var value) ? value : 0;
                    }
                    else if (name.StartsWith("Tobira-Setup-", StringComparison.Ordinal) && name.EndsWith(".exe.sha256", StringComparison.Ordinal))
                    {
                        checksum = url;
                    }
                }
            }

            if (installer is null || checksum is null || !checksum.AbsoluteUri.StartsWith(installer.AbsoluteUri, StringComparison.Ordinal))
            {
                return null;
            }

            var notes = Text(root, "body").Trim();
            if (notes.Length > MaxNotesLength)
            {
                notes = notes[..MaxNotesLength].TrimEnd() + "…";
            }

            var title = Text(root, "name");
            return new UpdateInfo(version, title.Length > 0 ? title : $"Tobira {version}", notes, page, installer, checksum, size);
        }
    }

    /// <summary>True when the address is on github.com under this repository and the given section.</summary>
    private static bool IsOwn(Uri url, string section)
    {
        var prefix = new Uri(AppInfo.RepositoryUrl).AbsolutePath;
        return url.Scheme == Uri.UriSchemeHttps
            && url.Host.Equals("github.com", StringComparison.OrdinalIgnoreCase)
            && url.AbsolutePath.StartsWith(prefix + section, StringComparison.Ordinal);
    }

    private static string Text(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() ?? string.Empty : string.Empty;

    private static bool Flag(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.True;
}
