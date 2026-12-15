using System.Text;
using System.Text.Json;

namespace Tobira.Core;

/// <summary>
/// Settings to a file and back, to move a setup to another PC or keep a copy. The file is JSON with a small header,
/// so a random JSON file is not taken for settings. Importing replaces the settings, except the ones that
/// describe this PC.
/// </summary>
public static class SettingsTransfer
{
    public const string Marker = "Tobira settings";

    public const int Version = 1;

    /// <summary>Keys that belong to this PC and not to the person's taste (a folder path): never exported, never overwritten.</summary>
    public static readonly IReadOnlyList<string> LocalKeys = ["downloadFolder", "lastUpdateCheck"];

    private static bool IsLocal(string key) => LocalKeys.Contains(key, StringComparer.OrdinalIgnoreCase);

    public static string Export(string path)
    {
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream, new JsonWriterOptions { Indented = true }))
        {
            writer.WriteStartObject();
            writer.WriteString("app", Marker);
            writer.WriteNumber("version", Version);
            writer.WriteStartObject("settings");
            foreach (var pair in SettingsFile.ReadEverything(path).Where(p => !IsLocal(p.Key)).OrderBy(p => p.Key, StringComparer.Ordinal))
            {
                writer.WriteString(pair.Key, pair.Value);
            }

            writer.WriteEndObject();
            writer.WriteEndObject();
        }

        return Encoding.UTF8.GetString(stream.ToArray());
    }

    /// <summary>True when <paramref name="json"/> is a settings export this version can read.</summary>
    public static bool IsExport(string json)
    {
        try
        {
            Parse(json);
            return true;
        }
        catch (FormatException)
        {
            return false;
        }
    }

    /// <summary>Replaces the stored settings with the ones in <paramref name="json"/>; returns how many were applied.</summary>
    /// <exception cref="FormatException">The text is not a settings export, or comes from a newer version.</exception>
    public static int Import(string path, string json)
    {
        var imported = Parse(json).Where(p => !IsLocal(p.Key)).ToDictionary(p => p.Key, p => p.Value);
        var next = SettingsFile.ReadEverything(path).Where(p => IsLocal(p.Key)).ToDictionary(p => p.Key, p => p.Value);
        foreach (var pair in imported)
        {
            next[pair.Key] = pair.Value;
        }

        SettingsFile.WriteAll(path, next);
        return imported.Count;
    }

    private static Dictionary<string, string> Parse(string json)
    {
        try
        {
            using var document = JsonDocument.Parse(json);
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object
                || !root.TryGetProperty("app", out var app) || app.ValueKind != JsonValueKind.String || app.GetString() != Marker
                || !root.TryGetProperty("settings", out var settings) || settings.ValueKind != JsonValueKind.Object)
            {
                throw new FormatException("Not a settings export.");
            }

            if (root.TryGetProperty("version", out var version) && version.ValueKind == JsonValueKind.Number && version.GetInt32() > Version)
            {
                throw new FormatException("Made by a newer version of the app.");
            }

            var values = new Dictionary<string, string>();
            foreach (var property in settings.EnumerateObject())
            {
                if (property.Value.ValueKind == JsonValueKind.String)
                {
                    values[property.Name] = property.Value.GetString()!;
                }
            }

            return values;
        }
        catch (JsonException ex)
        {
            throw new FormatException("Not a settings export.", ex);
        }
    }
}