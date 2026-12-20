using Tobira.Core;
using Tobira.Core.Library;
using Tobira.Core.Playback;
using Tobira.Core.Transcripts;

namespace Tobira.Services;

/// <summary>A problem the person can act on, already worded in their language.</summary>
public sealed class SubtitleGenerationException(string message) : Exception(message);

/// <summary>
/// Generates subtitles with the chosen online model and stores them. One instance for the whole app, so Now Playing,
/// the side panel and the episode lists see the same job instead of starting their own.
/// </summary>
public sealed class SubtitleGenerator
{
    private sealed class Job
    {
        public CancellationTokenSource Cancel { get; } = new();

        public int Percent { get; set; }

        public Task<SubtitleLoadResult> Task { get; set; } = null!;
    }

    private readonly AppSettings _settings;
    private readonly AudioDownloadStore _audio;
    private readonly EpisodeTextStore _texts;
    private readonly ILibraryRepository _library;
    private readonly PlaybackService _playback;
    private readonly Dictionary<string, Job> _jobs = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> _errors = new(StringComparer.Ordinal);
    private readonly HashSet<string> _autoTried = new(StringComparer.Ordinal);
    private readonly HttpClient _http = new() { Timeout = TimeSpan.FromMinutes(15) };

    public SubtitleGenerator(
        AppSettings settings, AudioDownloadStore audio, EpisodeTextStore texts, ILibraryRepository library, PlaybackService playback)
    {
        _settings = settings;
        _audio = audio;
        _texts = texts;
        _library = library;
        _playback = playback;
        _playback.StateChanged += async (_, _) => await AutoAsync();
    }

    /// <summary>A job started, advanced or ended (episode id).</summary>
    public event Action<string>? Changed;

    public int? Progress(string episodeId) => _jobs.TryGetValue(episodeId, out var job) ? job.Percent : null;

    public string? Error(string episodeId) => _errors.GetValueOrDefault(episodeId);

    public void Cancel(string episodeId)
    {
        if (_jobs.TryGetValue(episodeId, out var job))
        {
            job.Cancel.Cancel();
        }
    }

    /// <summary>
    /// Call from the UI thread. Throws <see cref="SubtitleGenerationException"/> with a localized message,
    /// or <see cref="OperationCanceledException"/> on cancel. A running job for the episode is shared.
    /// </summary>
    public Task<SubtitleLoadResult> GenerateAsync(LibraryEpisode episode)
    {
        if (_jobs.TryGetValue(episode.EpisodeId, out var running))
        {
            return running.Task;
        }

        var job = new Job();
        _jobs[episode.EpisodeId] = job;
        _errors.Remove(episode.EpisodeId);
        return job.Task = RunAsync(episode, job);
    }

    private TranscriptionModel Model => TranscriptionModels.Find(_settings.TranscriptionModel);

    private async Task AutoAsync()
    {
        var item = _playback.Current;
        if (item is null || !_playback.IsPlaying || !_settings.TranscriptionEnabled || !_settings.AutoTranscribe
            || CloudKey.Get(Model.Provider) is null || !_autoTried.Add(item.EpisodeId))
        {
            return;
        }

        try
        {
            var episode = await _library.GetEpisodeAsync(item.EpisodeId);
            if (episode is not null && (await _texts.GetSubtitlesAsync(episode)).Source == SubtitleSource.None)
            {
                await GenerateAsync(episode);
            }
        }
        catch (Exception ex) when (ex is SubtitleGenerationException or OperationCanceledException)
        {
            // The message is kept in Error() and shown where the transcript would be.
        }
    }

    private async Task<SubtitleLoadResult> RunAsync(LibraryEpisode episode, Job job)
    {
        // Let GenerateAsync store the task before anything can finish.
        await Task.Yield();
        var id = episode.EpisodeId;
        var temporary = Path.Combine(Path.GetTempPath(), "Tobira-transcribe", AudioFileNaming.Stem(id));
        try
        {
            var model = Model;
            var key = _settings.TranscriptionEnabled ? CloudKey.Get(model.Provider) : null;
            if (key is null)
            {
                throw new SubtitleGenerationException(L.T("TranscriptionNoKey"));
            }

            Changed?.Invoke(id);
            var cache = Core.AppDataPaths.EnsureDirectory(Path.Combine(Core.AppDataPaths.CacheDirectory, "transcripts"));
            var raw = Path.Combine(cache, $"{AudioFileNaming.Stem(id)}-{model.Id}.srt");
            var finished = Path.ChangeExtension(raw, ".noads.srt");
            string srt;
            if (File.Exists(finished))
            {
                srt = await File.ReadAllTextAsync(finished, job.Cancel.Token);
            }
            else
            {
                if (File.Exists(raw))
                {
                    srt = await File.ReadAllTextAsync(raw, job.Cancel.Token);
                }
                else
                {
                    var file = _audio.FindExisting(id);
                    if (file is null)
                    {
                        // Not downloaded: fetch a temporary copy and remove it afterwards.
                        var url = episode.AudioUrl ?? throw new SubtitleGenerationException(L.T("GenerateNeedsDownload"));
                        var download = new Progress<double>(v =>
                        {
                            // A late report must not undo the "transcribing" state.
                            if (job.Percent >= 0)
                            {
                                Report(id, job, (int)(v * 99));
                            }
                        });
                        file = await new AudioDownloadStore(_http, temporary).DownloadAsync(id, url, download, job.Cancel.Token);
                    }

                    Report(id, job, -1);
                    var progress = new Progress<int>(v => Report(id, job, -1 - v));
                    var path = file;
                    srt = await Task.Run(
                        () => CloudTranscriber.TranscribeAsync(_http, key, model, path, cache, progress, job.Cancel.Token),
                        job.Cancel.Token);
                    await File.WriteAllTextAsync(raw, srt, job.Cancel.Token);
                }

                // Ad removal is a Gemini step: it runs whenever that key is saved, whatever transcribed the audio.
                if (CloudKey.Get(TranslationService.Gemini) is { } adsKey)
                {
                    Report(id, job, -1);
                    try
                    {
                        srt = await CloudTranscriber.RemoveAdsAsync(_http, adsKey, srt, job.Cancel.Token);
                        await File.WriteAllTextAsync(finished, srt, job.Cancel.Token);
                    }
                    catch (CloudTranscriptionException)
                    {
                        // Keep the full transcript; generating again retries only this step.
                    }
                }
            }

            return await _texts.SaveGeneratedAsync(episode, srt, job.Cancel.Token);
        }
        catch (CloudTranscriptionException ex)
        {
            throw Fail(id, ex.Kind switch
            {
                TranscriptionError.InvalidKey => L.T("TranscriptionBadKey"),
                TranscriptionError.Quota => L.T("TranscriptionQuota"),
                TranscriptionError.ModelUnavailable => L.T("TranscriptionModelGone"),
                TranscriptionError.Empty => L.T("TranscriptionEmpty"),
                TranscriptionError.TooLarge => L.T("TranscriptionTooLarge"),
                _ => L.F("GenerateFailed", ex.Message),
            });
        }
        catch (SubtitleGenerationException ex)
        {
            throw Fail(id, ex.Message);
        }
        catch (Exception ex) when (
            ex is HttpRequestException or IOException or UnauthorizedAccessException or InvalidOperationException
            || (ex is TaskCanceledException && !job.Cancel.IsCancellationRequested))
        {
            throw Fail(id, L.F("GenerateFailed", ex.Message));
        }
        finally
        {
            _jobs.Remove(id);
            job.Cancel.Dispose();
            try
            {
                if (Directory.Exists(temporary))
                {
                    Directory.Delete(temporary, recursive: true);
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // The temp folder is cleaned by Windows eventually.
            }

            // Listeners run after the job is gone, so they read the final state.
            Changed?.Invoke(id);
        }
    }

    private SubtitleGenerationException Fail(string episodeId, string message)
    {
        _errors[episodeId] = message;
        return new SubtitleGenerationException(message);
    }

    private void Report(string episodeId, Job job, int percent)
    {
        if (_jobs.GetValueOrDefault(episodeId) == job)
        {
            job.Percent = Math.Clamp(percent, -101, 100);
            Changed?.Invoke(episodeId);
        }
    }
}
