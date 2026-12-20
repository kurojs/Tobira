using Tobira.Core.Feeds;
using Tobira.Core.Library;
using Tobira.Core.Playback;
using Tobira.Core.Transcripts;
using Windows.Storage;
using AppDataPaths = Tobira.Core.AppDataPaths;

namespace Tobira.Services;

/// <summary>Where a subtitle track came from, so the UI can say it honestly.</summary>
public enum SubtitleSource
{
    None = 0,
    Imported,
    Feed,
    Generated,
}

public sealed record SubtitleLoadResult(SubtitleTrack Track, SubtitleSource Source, string? Detail);

/// <summary>
/// Loads the text attached to an episode: Podcasting 2.0 chapters and subtitles.
/// Imported files win over the feed and are copied next to the app data so they
/// survive a restart; feed transcripts are fetched once per session.
/// </summary>
public sealed class EpisodeTextStore
{
    private static readonly string[] SubtitleExtensions = [".srt", ".vtt", ".lrc"];

    /// <summary>Written to the name sidecar instead of a file name when the subtitles were generated here.</summary>
    private const string GeneratedMarker = "@generated";

    private readonly HttpClient _http;
    private readonly Dictionary<string, SubtitleLoadResult> _subtitleCache = new(StringComparer.Ordinal);

    public EpisodeTextStore(HttpClient http)
    {
        _http = http;
    }

    public async Task<SubtitleLoadResult> GetSubtitlesAsync(
        LibraryEpisode? episode,
        CancellationToken cancellationToken = default)
    {
        if (episode is null)
        {
            return new SubtitleLoadResult(SubtitleTrack.Empty, SubtitleSource.None, null);
        }

        if (_subtitleCache.TryGetValue(episode.EpisodeId, out var cached))
        {
            return cached;
        }

        var imported = await TryLoadImportedAsync(episode.EpisodeId, cancellationToken).ConfigureAwait(false);
        if (imported is not null)
        {
            _subtitleCache[episode.EpisodeId] = imported;
            return imported;
        }

        var detail = L.T("NoFeedTranscript");
        var transcript = PickTranscript(episode.Transcripts);
        if (transcript is not null)
        {
            try
            {
                var content = await _http.GetByteArrayAsync(transcript.Url, cancellationToken).ConfigureAwait(false);
                var text = DecodeText(content);
                var isJson = transcript.ContentType?.Contains("json", StringComparison.OrdinalIgnoreCase) == true
                    || transcript.Url.Contains(".json", StringComparison.OrdinalIgnoreCase);
                var cues = isJson
                    ? TranscriptJsonParser.Parse(text)
                    : SubtitleParser.Parse(text, SubtitleParser.Detect(transcript.Url, text));

                if (cues.Count > 0)
                {
                    var result = new SubtitleLoadResult(
                        new SubtitleTrack(cues),
                        SubtitleSource.Feed,
                        transcript.Language is null ? L.T("FeedTranscript") : $"{L.T("FeedTranscript")} ({transcript.Language})");
                    _subtitleCache[episode.EpisodeId] = result;
                    return result;
                }

                detail = L.T("BadFeedTranscript");
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                // Caller moved on: do not cache an empty track for this episode.
                throw;
            }
            catch (HttpRequestException)
            {
                detail = L.T("TranscriptDownloadFailed");
            }
            catch (System.Text.Json.JsonException)
            {
                detail = L.T("TranscriptBroken");
            }
            catch (TaskCanceledException)
            {
                detail = L.T("TranscriptTimeout");
            }
        }

        var none = new SubtitleLoadResult(SubtitleTrack.Empty, SubtitleSource.None, detail);
        _subtitleCache[episode.EpisodeId] = none;
        return none;
    }

    /// <summary>Copies the chosen file into app data and makes it the active track.</summary>
    public async Task<SubtitleLoadResult> ImportAsync(
        LibraryEpisode episode,
        StorageFile file,
        CancellationToken cancellationToken = default)
    {
        var extension = Path.GetExtension(file.Name).ToLowerInvariant();
        if (!SubtitleExtensions.Contains(extension))
        {
            throw new NotSupportedException(L.T("UnsupportedSubtitle"));
        }

        var directory = AppDataPaths.EnsureDirectory(AppDataPaths.SubtitlesDirectory);
        var target = Path.Combine(directory, AudioFileNaming.Stem(episode.EpisodeId) + extension);

        // One imported file per episode: drop any previous format first.
        foreach (var old in SubtitleExtensions)
        {
            var path = Path.Combine(directory, AudioFileNaming.Stem(episode.EpisodeId) + old);
            if (File.Exists(path) && !string.Equals(path, target, StringComparison.OrdinalIgnoreCase))
            {
                File.Delete(path);
            }
        }

        var content = await FileIO.ReadTextAsync(file).AsTask(cancellationToken).ConfigureAwait(false);
        await File.WriteAllTextAsync(target, content, cancellationToken).ConfigureAwait(false);

        // The file on disk is named after the episode hash, so the original
        // name lives in a sidecar to keep the UI honest after a restart.
        await File.WriteAllTextAsync(NameSidecar(episode.EpisodeId), file.Name, cancellationToken).ConfigureAwait(false);

        var format = SubtitleParser.Detect(target, content);
        var cues = SubtitleParser.Parse(content, format);
        var result = new SubtitleLoadResult(
            cues.Count == 0 ? SubtitleTrack.Empty : new SubtitleTrack(cues),
            SubtitleSource.Imported,
            file.Name);

        _subtitleCache[episode.EpisodeId] = result;
        return result;
    }

    /// <summary>
    /// Stores subtitles generated on this computer as the episode's .srt, so they are reused next time
    /// and can be removed like an imported file.
    /// </summary>
    public async Task<SubtitleLoadResult> SaveGeneratedAsync(
        LibraryEpisode episode,
        string srt,
        CancellationToken cancellationToken = default)
    {
        var cues = SubtitleParser.Parse(srt, SubtitleFormat.Srt);
        if (cues.Count == 0)
        {
            throw new InvalidOperationException("The generated subtitles have no lines.");
        }

        var directory = AppDataPaths.EnsureDirectory(AppDataPaths.SubtitlesDirectory);
        await RemoveImportedAsync(episode.EpisodeId).ConfigureAwait(false);
        var target = Path.Combine(directory, AudioFileNaming.Stem(episode.EpisodeId) + ".srt");
        await File.WriteAllTextAsync(target, srt, cancellationToken).ConfigureAwait(false);
        await File.WriteAllTextAsync(NameSidecar(episode.EpisodeId), GeneratedMarker, cancellationToken).ConfigureAwait(false);

        var result = new SubtitleLoadResult(new SubtitleTrack(cues), SubtitleSource.Generated, L.T("GeneratedSubtitles"));
        _subtitleCache[episode.EpisodeId] = result;
        return result;
    }

    /// <summary>Drops the imported file (if any) and falls back to the feed transcript next load.</summary>
    public async Task RemoveImportedAsync(string episodeId)
    {
        var directory = AppDataPaths.SubtitlesDirectory;
        foreach (var extension in SubtitleExtensions)
        {
            var path = Path.Combine(directory, AudioFileNaming.Stem(episodeId) + extension);
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }

        var sidecar = NameSidecar(episodeId);
        if (File.Exists(sidecar))
        {
            File.Delete(sidecar);
        }

        _subtitleCache.Remove(episodeId);
        await Task.CompletedTask;
    }

    private static string NameSidecar(string episodeId) =>
        Path.Combine(AppDataPaths.SubtitlesDirectory, AudioFileNaming.Stem(episodeId) + ".name");

    private static async Task<SubtitleLoadResult?> TryLoadImportedAsync(
        string episodeId,
        CancellationToken cancellationToken)
    {
        var directory = AppDataPaths.SubtitlesDirectory;
        foreach (var extension in SubtitleExtensions)
        {
            var path = Path.Combine(directory, AudioFileNaming.Stem(episodeId) + extension);
            if (!File.Exists(path))
            {
                continue;
            }

            var sidecar = NameSidecar(episodeId);
            var name = File.Exists(sidecar)
                ? (await File.ReadAllTextAsync(sidecar, cancellationToken).ConfigureAwait(false)).Trim()
                : null;

            var content = await File.ReadAllTextAsync(path, cancellationToken).ConfigureAwait(false);
            var format = SubtitleParser.Detect(path, content);
            var cues = SubtitleParser.Parse(content, format);
            var detail = string.IsNullOrWhiteSpace(name) ? Path.GetFileName(path) : name;
            var source = SubtitleSource.Imported;
            if (name == GeneratedMarker)
            {
                source = SubtitleSource.Generated;
                detail = L.T("GeneratedSubtitles");
            }

            return cues.Count == 0
                ? new SubtitleLoadResult(SubtitleTrack.Empty, source, detail)
                : new SubtitleLoadResult(new SubtitleTrack(cues), source, detail);
        }

        return null;
    }

    private static FeedTranscript? PickTranscript(IReadOnlyList<FeedTranscript> transcripts)
    {
        if (transcripts.Count == 0)
        {
            return null;
        }

        return transcripts.FirstOrDefault(static transcript =>
                   transcript.Language?.StartsWith("ja", StringComparison.OrdinalIgnoreCase) == true)
               ?? transcripts.FirstOrDefault(static transcript => IsSubtitleType(transcript.ContentType))
               ?? transcripts[0];
    }

    private static bool IsSubtitleType(string? contentType) =>
        contentType is not null
        && (contentType.Contains("vtt", StringComparison.OrdinalIgnoreCase)
            || contentType.Contains("srt", StringComparison.OrdinalIgnoreCase)
            || contentType.Contains("subrip", StringComparison.OrdinalIgnoreCase)
            || contentType.Contains("json", StringComparison.OrdinalIgnoreCase));

    private static string DecodeText(byte[] bytes)
    {
        using var reader = new StreamReader(new MemoryStream(bytes), System.Text.Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
        return reader.ReadToEnd();
    }
}
