using System.Text.Json;

namespace Tobira.Core.Study;

/// <summary>The part of Yomitan's options that decides when a hover becomes a lookup.</summary>
public sealed record YomitanScanning(
    bool Enabled,
    IReadOnlyList<YomitanScanning.Input> Inputs,
    int DelayMs,
    int Length,
    int PopupWidth,
    int PopupHeight)
{
    public sealed record Input(IReadOnlySet<string> Include, IReadOnlySet<string> Exclude);

    public static YomitanScanning Default { get; } =
        new(true, [new Input(new HashSet<string> { "shift" }, new HashSet<string>())], 20, 16, 400, 250);

    /// <summary>Reads the current profile from the result of Yomitan's <c>optionsGetFull</c>.</summary>
    public static YomitanScanning Parse(string json)
    {
        using var document = JsonDocument.Parse(json);
        var root = document.RootElement;
        var profiles = root.GetProperty("profiles");
        var current = root.TryGetProperty("profileCurrent", out var c) ? c.GetInt32() : 0;
        var options = profiles[Math.Clamp(current, 0, profiles.GetArrayLength() - 1)].GetProperty("options");
        var general = options.GetProperty("general");
        var scanning = options.GetProperty("scanning");

        var inputs = new List<Input>();
        foreach (var item in scanning.GetProperty("inputs").EnumerateArray())
        {
            if (item.TryGetProperty("types", out var types)
                && types.TryGetProperty("mouse", out var mouse) && !mouse.GetBoolean())
            {
                continue;
            }

            inputs.Add(new Input(Split(item, "include"), Split(item, "exclude")));
        }

        return new YomitanScanning(
            !general.TryGetProperty("enable", out var enable) || enable.GetBoolean(),
            inputs,
            Number(scanning, "delay", Default.DelayMs),
            Math.Max(1, Number(scanning, "length", Default.Length)),
            Number(general, "popupWidth", Default.PopupWidth),
            Number(general, "popupHeight", Default.PopupHeight));
    }

    /// <summary>
    /// Whether the held keys and mouse buttons trigger a scan. As in Yomitan, an input with
    /// modifiers wins over one without, and only the modifier-less one waits for the delay.
    /// </summary>
    public bool TryMatch(IReadOnlySet<string> held, out int delayMs)
    {
        delayMs = 0;
        if (!Enabled)
        {
            return false;
        }

        var fallback = false;
        foreach (var input in Inputs)
        {
            if (input.Exclude.Any(held.Contains) || !input.Include.All(held.Contains))
            {
                continue;
            }

            if (input.Include.Count > 0)
            {
                return true;
            }

            fallback = true;
        }

        delayMs = fallback ? DelayMs : 0;
        return fallback;
    }

    private static HashSet<string> Split(JsonElement item, string name) =>
        item.TryGetProperty(name, out var value) && value.GetString() is { } text
            ? text.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToHashSet()
            : [];

    private static int Number(JsonElement parent, string name, int fallback) =>
        parent.TryGetProperty(name, out var value) && value.TryGetInt32(out var number) ? number : fallback;
}
