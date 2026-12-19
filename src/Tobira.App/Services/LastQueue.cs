using System.Text.Json;
using System.Text.Json.Serialization;
using Tobira.Core;
using Tobira.Core.Playback;

namespace Tobira.Services;

internal sealed record SavedQueue(int Index, List<QueueItem> Items);

[JsonSerializable(typeof(SavedQueue))]
internal sealed partial class SavedQueueJson : JsonSerializerContext;

/// <summary>The queue on disk, so the player is still there after a restart.</summary>
internal static class LastQueue
{
    private static string _last = string.Empty;

    private static string FilePath => AppDataPaths.QueuePath;

    public static void Save(PlaybackQueue queue)
    {
        if (queue.Items.Count == 0 && _last.Length == 0) return;
        var key = queue.CurrentIndex + "|" + string.Join(',', queue.Items.Select(i => i.EpisodeId));
        if (key == _last) return;
        try
        {
            var saved = new SavedQueue(queue.CurrentIndex, queue.Items.ToList());
            AppDataPaths.EnsureDirectory(AppDataPaths.Root);
            File.WriteAllText(FilePath, JsonSerializer.Serialize(saved, SavedQueueJson.Default.SavedQueue));
            _last = key;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            // Not being able to remember the queue must not stop playback.
        }
    }

    public static SavedQueue? Load()
    {
        try
        {
            return File.Exists(FilePath) ? JsonSerializer.Deserialize(File.ReadAllText(FilePath), SavedQueueJson.Default.SavedQueue) : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException)
        {
            return null;
        }
    }
}
