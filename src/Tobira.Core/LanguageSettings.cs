namespace Tobira.Core;

/// <summary>Interface language chosen by the user. An empty code means "System".</summary>
public sealed class LanguageSettings
{
    private readonly string _path;

    public LanguageSettings(string path) => _path = path;

    public static IReadOnlyList<string> Codes { get; } = ["", "ja", "es", "en"];

    public string Load() =>
        SettingsFile.Read(_path, "language") is { } code && Codes.Contains(code) ? code : "";

    public void Save(string language) => SettingsFile.Write(_path, "language", language);
}
