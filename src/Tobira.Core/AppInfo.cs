namespace Tobira.Core;

/// <summary>
/// Product-wide constants shared by the UI and the tests.
/// </summary>
public static class AppInfo
{
    /// <summary>Visible product name.</summary>
    public const string ProductName = "Tobira";

    /// <summary>Short description used by the manifest, README and About page.</summary>
    public const string Description = "A podcast player for studying Japanese, with synced transcripts and furigana.";

    /// <summary>Where the source and the releases live.</summary>
    public const string RepositoryUrl = "https://github.com/kurojs/Tobira";

    /// <summary>GitHub API address of the newest published release.</summary>
    public const string LatestReleaseApi = "https://api.github.com/repos/kurojs/Tobira/releases/latest";
}
