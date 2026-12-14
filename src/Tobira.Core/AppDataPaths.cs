namespace Tobira.Core;

/// <summary>
/// Local-first storage locations. Everything stays inside the user profile;
/// nothing is uploaded anywhere.
/// </summary>
public static class AppDataPaths
{
    public static string Root { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "Tobira");

    public static string CacheDirectory => Path.Combine(Root, "cache");

    public static string DatabasePath => Path.Combine(Root, "tobira.db");

    /// <summary>Offline audio downloads (offline playback, H3).</summary>
    public static string AudioDirectory => Path.Combine(Root, "audio");

    /// <summary>User-imported subtitle files, one per episode (H4).</summary>
    public static string SubtitlesDirectory => Path.Combine(Root, "subtitles");

    public static string QueuePath => Path.Combine(Root, "queue.json");

    /// <summary>The Yomitan extension and its browser profile, dictionaries included.</summary>
    public static string YomitanDirectory => Path.Combine(Root, "yomitan");

    public static string EnsureDirectory(string path)
    {
        Directory.CreateDirectory(path);
        return path;
    }
}
