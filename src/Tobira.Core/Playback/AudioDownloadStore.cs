using System.Net;
using System.Net.Http.Headers;

namespace Tobira.Core.Playback;

/// <summary>
/// Offline audio files. Names come from <see cref="AudioFileNaming"/>, so a lookup never depends on the URL.
/// An unfinished download stays as `.part` and is resumed with an HTTP range request.
/// </summary>
public sealed class AudioDownloadStore
{
    private readonly HttpClient _http;
    private readonly string _fallback;

    public AudioDownloadStore(HttpClient http, string? rootDirectory = null)
    {
        _http = http;
        _fallback = rootDirectory ?? AppDataPaths.AudioDirectory;
        Root = _fallback;
    }

    /// <summary>Raised after a download finishes or a file is deleted (episode id).</summary>
    public event EventHandler<string>? Changed;

    /// <summary>Folder for new downloads. Files in the default folder are still found after changing it.</summary>
    public string Root { get; set; }

    private IEnumerable<string> Folders => new[] { Root, _fallback }.Distinct(StringComparer.OrdinalIgnoreCase);

    /// <summary>Absolute path of the finished file, or null.</summary>
    public string? FindExisting(string episodeId) => Files(episodeId).FirstOrDefault(p => !IsPart(p));

    public bool IsDownloaded(string episodeId) => FindExisting(episodeId) is not null;

    /// <summary>Bytes used by finished and unfinished downloads.</summary>
    public long GetUsage() => Folders.Where(Directory.Exists).SelectMany(Directory.EnumerateFiles).Where(IsOurs).Sum(SizeOf);

    public void Delete(string episodeId)
    {
        foreach (var path in Files(episodeId).ToList())
        {
            TryDelete(path);
        }

        Changed?.Invoke(this, episodeId);
    }

    public async Task<string> DownloadAsync(
        string episodeId,
        string audioUrl,
        IProgress<double>? progress = null,
        CancellationToken cancellationToken = default)
    {
        if (FindExisting(episodeId) is { } existing)
        {
            progress?.Report(1);
            return existing;
        }

        Directory.CreateDirectory(Root);
        var finalPath = Path.Combine(Root, AudioFileNaming.FileName(episodeId, audioUrl));
        var partPath = finalPath + ".part";
        var offset = SizeOf(partPath);

        using var request = new HttpRequestMessage(HttpMethod.Get, audioUrl);
        if (offset > 0)
        {
            request.Headers.Range = new RangeHeaderValue(offset, null);
        }

        using var response = await _http
            .SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken)
            .ConfigureAwait(false);
        if (response.StatusCode == HttpStatusCode.RequestedRangeNotSatisfiable)
        {
            // The partial file does not match the server any more; the next attempt starts over.
            TryDelete(partPath);
        }

        response.EnsureSuccessStatusCode();
        if (response.StatusCode != HttpStatusCode.PartialContent)
        {
            offset = 0;
        }

        var total = response.Content.Headers.ContentLength is { } length ? offset + length : -1;

        await using (var source = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false))
        await using (var target = new FileStream(partPath, offset > 0 ? FileMode.Append : FileMode.Create, FileAccess.Write, FileShare.None))
        {
            var buffer = new byte[81920];
            var written = offset;
            int read;
            while ((read = await source.ReadAsync(buffer, cancellationToken).ConfigureAwait(false)) > 0)
            {
                await target.WriteAsync(buffer.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
                written += read;
                if (total > 0)
                {
                    progress?.Report(Math.Min(1.0, (double)written / total));
                }
            }

            if (total > 0 && written < total)
            {
                throw new IOException("The download ended early.");
            }
        }

        File.Move(partPath, finalPath, overwrite: true);
        progress?.Report(1);
        Changed?.Invoke(this, episodeId);
        return finalPath;
    }

    private IEnumerable<string> Files(string episodeId)
    {
        var pattern = AudioFileNaming.Stem(episodeId) + ".*";
        return Folders.Where(Directory.Exists).SelectMany(folder => Directory.EnumerateFiles(folder, pattern));
    }

    private static bool IsPart(string path) => path.EndsWith(".part", StringComparison.OrdinalIgnoreCase);

    // A user-chosen folder may hold other files: count only names made of the hash stem.
    private static bool IsOurs(string path)
    {
        var name = Path.GetFileName(path);
        var stem = name[..Math.Max(0, name.IndexOf('.'))];
        return stem.Length == AudioFileNaming.Stem("x").Length && stem.All(char.IsAsciiHexDigit);
    }

    private static long SizeOf(string? path) => path is not null && File.Exists(path) ? new FileInfo(path).Length : 0;

    private static void TryDelete(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
    }
}
