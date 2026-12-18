using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Tobira.Core.Transcripts;

/// <summary>
/// Translates transcript lines in batches with the service chosen in Settings and keeps the answers on disk.
/// Without a choice it uses Google Translate's keyless web endpoint (unofficial).
/// </summary>
public sealed class LineTranslator(
    HttpClient http, string cacheDirectory, Func<TranslationService>? service = null,
    Func<TimeSpan, CancellationToken, Task>? wait = null)
{
    private readonly Func<TranslationService> _service = service ?? (() => new TranslationService(TranslationService.Google));
    private readonly Func<TimeSpan, CancellationToken, Task> _wait = wait ?? Task.Delay;
    private const int MaxLines = 40;
    private const int MaxChars = 1800;

    // One request at a time: several views ask for the same episode, and later ones hit the cache.
    private readonly SemaphoreSlim _gate = new(1, 1);

    /// <summary>
    /// Reports (line index, translation) as each batch arrives, beginning with the batch that holds
    /// <paramref name="startAt"/>. Callbacks run on the caller's synchronization context.
    /// </summary>
    public async Task TranslateAsync(
        IReadOnlyList<string> lines, string language, int startAt, Action<int, string> onLine,
        CancellationToken cancellationToken = default)
    {
        TranslationException? error = null;
        var batches = Batches(lines);
        if (batches.Count == 0)
        {
            return;
        }

        var chosen = _service();
        var first = Math.Max(0, batches.FindLastIndex(b => b[0] <= startAt));
        var ordered = Enumerable.Range(0, batches.Count).Select(n => batches[(first + n) % batches.Count]).ToList();

        // One bad batch must not leave the rest of the episode untranslated; failures get a second round.
        var failed = new List<List<int>>();
        foreach (var batch in ordered)
        {
            if (!await TryBatchAsync(batch))
            {
                // A missing or rejected key fails every batch alike.
                if (error!.Kind is TranslationError.NoKey or TranslationError.InvalidKey)
                {
                    throw error;
                }

                failed.Add(batch);
            }
        }

        if (failed.Count == 0)
        {
            return;
        }

        await _wait(TimeSpan.FromSeconds(15), cancellationToken);
        TranslationException? last = null;
        foreach (var batch in failed)
        {
            if (!await TryBatchAsync(batch))
            {
                last = error;
            }
        }

        if (last is not null)
        {
            throw last;
        }

        return;

        async Task<bool> TryBatchAsync(List<int> batch)
        {
            var texts = batch.Select(i => lines[i].Trim()).ToArray();
            string[] translated;
            await _gate.WaitAsync(cancellationToken);
            try
            {
                translated = await CachedAsync(chosen, texts, language, cancellationToken);
            }
            catch (TranslationException ex)
            {
                error = ex;
                return false;
            }
            finally
            {
                _gate.Release();
            }

            cancellationToken.ThrowIfCancellationRequested();
            for (var k = 0; k < batch.Count; k++)
            {
                onLine(batch[k], translated[k]);
            }

            return true;
        }
    }

    private static List<List<int>> Batches(IReadOnlyList<string> lines)
    {
        var result = new List<List<int>>();
        var chars = 0;
        for (var i = 0; i < lines.Count; i++)
        {
            var length = lines[i].Trim().Length;
            if (length == 0)
            {
                continue;
            }

            if (result.Count == 0 || result[^1].Count >= MaxLines || chars + length > MaxChars)
            {
                result.Add([]);
                chars = 0;
            }

            result[^1].Add(i);
            chars += length + 1;
        }

        return result;
    }

    private async Task<string[]> CachedAsync(
        TranslationService chosen, string[] texts, string language, CancellationToken cancellationToken)
    {
        // Google entries keep their original name, so translations saved by earlier versions are still found.
        var scope = chosen.Provider == TranslationService.Google ? string.Empty : chosen.Provider + "\n";
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(scope + language + "\n" + string.Join('\n', texts)));
        var path = Path.Combine(cacheDirectory, Convert.ToHexString(hash) + ".json");
        try
        {
            if (File.Exists(path)
                && JsonSerializer.Deserialize<string[]>(await File.ReadAllTextAsync(path, cancellationToken)) is { } saved
                && saved.Length == texts.Length)
            {
                return saved;
            }
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            // A damaged cache entry is simply requested again.
        }

        var result = await TranslationRequests.SendAsync(http, chosen, texts, language, _wait, cancellationToken);
        try
        {
            Directory.CreateDirectory(cacheDirectory);
            await File.WriteAllTextAsync(path, JsonSerializer.Serialize(result), cancellationToken);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Without the cache the translation still works.
        }

        return result;
    }
}
