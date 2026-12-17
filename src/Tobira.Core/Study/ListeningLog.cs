using System.Globalization;
using System.Text.Json;

namespace Tobira.Core.Study;

/// <summary>
/// Seconds listened per calendar day, kept in one small JSON file ("2026-03-02": 1834.5).
/// Uses JsonDocument/Utf8JsonWriter so it keeps working in trimmed builds.
/// </summary>
public sealed class ListeningLog
{
    private readonly string _path;
    private readonly Dictionary<DateOnly, double> _days = new();
    private readonly object _gate = new();

    public ListeningLog(string path)
    {
        _path = path;
        Load();
    }

    /// <summary>Adds listened time to a day and saves. Non-positive amounts are ignored.</summary>
    public void Add(DateOnly day, double seconds)
    {
        if (!(seconds > 0) || double.IsInfinity(seconds))
        {
            return;
        }

        lock (_gate)
        {
            _days[day] = _days.GetValueOrDefault(day) + seconds;
            Save();
        }
    }

    public double SecondsOn(DateOnly day)
    {
        lock (_gate)
        {
            return _days.GetValueOrDefault(day);
        }
    }

    /// <summary>Total seconds in the last <paramref name="count"/> days, today included.</summary>
    public double SecondsInLastDays(DateOnly today, int count)
    {
        lock (_gate)
        {
            var from = today.AddDays(-(count - 1));
            return _days.Where(p => p.Key >= from && p.Key <= today).Sum(p => p.Value);
        }
    }

    /// <summary>A copy of the seconds listened on each day.</summary>
    public IReadOnlyDictionary<DateOnly, double> Snapshot()
    {
        lock (_gate)
        {
            return new Dictionary<DateOnly, double>(_days);
        }
    }

    public int Streak(DateOnly today)
    {
        lock (_gate)
        {
            return ListeningStreak.Count(_days.Where(p => p.Value >= 1).Select(p => p.Key).ToList(), today);
        }
    }

    private void Load()
    {
        try
        {
            using var document = JsonDocument.Parse(File.ReadAllText(_path));
            if (document.RootElement.ValueKind != JsonValueKind.Object)
            {
                return;
            }

            foreach (var property in document.RootElement.EnumerateObject())
            {
                if (property.Value.ValueKind == JsonValueKind.Number
                    && DateOnly.TryParseExact(property.Name, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day))
                {
                    _days[day] = property.Value.GetDouble();
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            // A missing or damaged file means "no history yet".
        }
    }

    private void Save()
    {
        var temp = _path + ".tmp";
        Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
        using (var stream = File.Create(temp))
        using (var writer = new Utf8JsonWriter(stream))
        {
            writer.WriteStartObject();
            foreach (var pair in _days.OrderBy(p => p.Key))
            {
                writer.WriteNumber(pair.Key.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), Math.Round(pair.Value, 1));
            }

            writer.WriteEndObject();
        }

        File.Move(temp, _path, overwrite: true);
    }
}