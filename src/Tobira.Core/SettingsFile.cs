using System.Text.Json;

namespace Tobira.Core;

/// <summary>
/// Flat string settings in one JSON file. Writing one key keeps the others.
/// Uses JsonDocument/Utf8JsonWriter so it keeps working in trimmed builds.
/// The parsed file is cached and checked against the file's timestamp and size, so a read costs one stat call
/// instead of a parse (the UI reads dozens of keys every time a page is built).
/// </summary>
public static class SettingsFile
{
    private sealed record Snapshot(DateTime Stamp, long Length, Dictionary<string, string> Values);

    private static readonly object Gate = new();
    private static readonly Dictionary<string, Snapshot> Cache = new(StringComparer.OrdinalIgnoreCase);

    public static string? Read(string path, string key) =>
        ReadAll(path).TryGetValue(key, out var value) ? value : null;

    /// <summary>Writes one key; returns false when the value was already stored (nothing is written).</summary>
    public static bool Write(string path, string key, string value)
    {
        lock (Gate)
        {
            var values = new Dictionary<string, string>(ReadAll(path));
            if (values.TryGetValue(key, out var current) && current == value)
            {
                return false;
            }

            values[key] = value;
            Save(path, values);
            return true;
        }
    }

    /// <summary>A copy of every stored value.</summary>
    public static Dictionary<string, string> ReadEverything(string path) => new(ReadAll(path));

    /// <summary>Replaces the whole file: keys that are not in <paramref name="values"/> are gone afterwards.</summary>
    public static void WriteAll(string path, IReadOnlyDictionary<string, string> values)
    {
        lock (Gate)
        {
            Save(path, new Dictionary<string, string>(values));
        }
    }

    private static void Save(string path, Dictionary<string, string> values)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var temp = path + ".tmp";
        using (var stream = File.Create(temp))
        using (var writer = new Utf8JsonWriter(stream))
        {
            writer.WriteStartObject();
            foreach (var pair in values)
            {
                writer.WriteString(pair.Key, pair.Value);
            }

            writer.WriteEndObject();
        }

        File.Move(temp, path, overwrite: true);
        var info = new FileInfo(path);
        Cache[path] = new Snapshot(info.LastWriteTimeUtc, info.Length, values);
    }

    private static Dictionary<string, string> ReadAll(string path)
    {
        lock (Gate)
        {
            try
            {
                var info = new FileInfo(path);
                if (!info.Exists)
                {
                    Cache.Remove(path);
                    return new Dictionary<string, string>();
                }

                if (Cache.TryGetValue(path, out var cached)
                    && cached.Stamp == info.LastWriteTimeUtc && cached.Length == info.Length)
                {
                    return cached.Values;
                }

                var values = new Dictionary<string, string>();
                using var document = JsonDocument.Parse(File.ReadAllText(path));
                if (document.RootElement.ValueKind == JsonValueKind.Object)
                {
                    foreach (var property in document.RootElement.EnumerateObject())
                    {
                        if (property.Value.ValueKind == JsonValueKind.String)
                        {
                            values[property.Name] = property.Value.GetString()!;
                        }
                    }
                }

                Cache[path] = new Snapshot(info.LastWriteTimeUtc, info.Length, values);
                return values;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
            {
                // A missing or damaged file means "use the defaults".
                return new Dictionary<string, string>();
            }
        }
    }
}
