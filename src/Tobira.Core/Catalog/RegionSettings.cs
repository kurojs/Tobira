namespace Tobira.Core.Catalog;

/// <summary>Apple Podcasts region chosen by the user. An empty code means "Global".</summary>
public sealed class RegionSettings
{
    private readonly string _path;

    public RegionSettings(string path) => _path = path;

    public static IReadOnlyList<string> Codes { get; } =
        ["", "jp", "us", "mx", "es", "ar", "co", "cl", "pe", "br", "gb", "fr", "de", "it", "kr", "tw"];

    /// <summary>Apple has no global storefront, so "Global" uses the US one (D-028).</summary>
    public static string ToStorefront(string region) => region.Length == 0 ? "us" : region;

    public string Load() =>
        SettingsFile.Read(_path, "region") is { } code && Codes.Contains(code) ? code : "";

    public void Save(string region) => SettingsFile.Write(_path, "region", region);
}
