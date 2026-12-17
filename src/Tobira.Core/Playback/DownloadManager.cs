namespace Tobira.Core.Playback;

public enum DownloadState
{
    Queued,
    Downloading,
    Paused,
    Failed,
    Done,
}

public sealed record DownloadJob(string EpisodeId, string AudioUrl, DownloadState State, double Progress);

/// <summary>Download queue with a small concurrency limit; pause keeps the partial file.</summary>
public sealed class DownloadManager
{
    private sealed class Entry
    {
        public required DownloadJob Job { get; set; }

        public CancellationTokenSource? Cancel { get; set; }

        public Task Running { get; set; } = Task.CompletedTask;
    }

    private readonly AudioDownloadStore _store;
    private readonly int _concurrency;
    private readonly Func<string, bool, Task> _record;
    private readonly List<Entry> _entries = new();
    private readonly object _gate = new();

    /// <param name="store">Where the audio files are kept.</param>
    /// <param name="record">Persists whether an episode is downloaded.</param>
    /// <param name="concurrency">How many downloads run at once; at least one.</param>
    public DownloadManager(AudioDownloadStore store, Func<string, bool, Task> record, int concurrency = 2)
    {
        _store = store;
        _record = record;
        _concurrency = Math.Max(1, concurrency);
    }

    /// <summary>A job changed state or progress. Raised on a worker thread.</summary>
    public event EventHandler<DownloadJob>? Changed;

    public IReadOnlyList<DownloadJob> Jobs
    {
        get
        {
            lock (_gate)
            {
                return _entries.Select(e => e.Job).ToList();
            }
        }
    }

    public DownloadJob? Find(string episodeId) => Jobs.FirstOrDefault(j => j.EpisodeId == episodeId);

    public void Enqueue(string episodeId, string audioUrl)
    {
        lock (_gate)
        {
            var entry = _entries.Find(e => e.Job.EpisodeId == episodeId);
            if (entry is null)
            {
                _entries.Add(new Entry { Job = new DownloadJob(episodeId, audioUrl, DownloadState.Queued, 0) });
            }
            else if (entry.Job.State is DownloadState.Downloading or DownloadState.Queued)
            {
                return;
            }
            else
            {
                entry.Job = entry.Job with { State = DownloadState.Queued };
            }
        }

        Notify(episodeId);
        Pump();
    }

    public void Pause(string episodeId)
    {
        lock (_gate)
        {
            var entry = _entries.Find(e => e.Job.EpisodeId == episodeId);
            if (entry is null || entry.Job.State is not (DownloadState.Queued or DownloadState.Downloading))
            {
                return;
            }

            entry.Job = entry.Job with { State = DownloadState.Paused };
            entry.Cancel?.Cancel();
        }

        Notify(episodeId);
        Pump();
    }

    /// <summary>Cancels the job, if any, and deletes the files.</summary>
    public async Task RemoveAsync(string episodeId)
    {
        Entry? entry;
        lock (_gate)
        {
            entry = _entries.Find(e => e.Job.EpisodeId == episodeId);
            if (entry is not null)
            {
                _entries.Remove(entry);
                entry.Cancel?.Cancel();
            }
        }

        if (entry is not null)
        {
            await entry.Running.ConfigureAwait(false);
        }

        _store.Delete(episodeId);
        await _record(episodeId, false).ConfigureAwait(false);
        Changed?.Invoke(this, new DownloadJob(episodeId, entry?.Job.AudioUrl ?? "", DownloadState.Paused, 0));
        Pump();
    }

    /// <summary>Completes when nothing is queued or downloading.</summary>
    public async Task WhenIdleAsync()
    {
        while (true)
        {
            Task[] running;
            lock (_gate)
            {
                running = _entries.Where(e => !e.Running.IsCompleted).Select(e => e.Running).ToArray();
                if (running.Length == 0 && _entries.All(e => e.Job.State != DownloadState.Queued))
                {
                    return;
                }
            }

            await Task.WhenAll(running).ConfigureAwait(false);
            await Task.Yield();
        }
    }

    private void Pump()
    {
        lock (_gate)
        {
            var active = _entries.Count(e => e.Job.State == DownloadState.Downloading);
            foreach (var entry in _entries.Where(e => e.Job.State == DownloadState.Queued && e.Running.IsCompleted).ToList())
            {
                if (active++ >= _concurrency)
                {
                    break;
                }

                entry.Job = entry.Job with { State = DownloadState.Downloading };
                var cancel = entry.Cancel = new CancellationTokenSource();
                entry.Running = Task.Run(() => RunAsync(entry, cancel.Token));
            }
        }
    }

    private async Task RunAsync(Entry entry, CancellationToken cancellationToken)
    {
        var id = entry.Job.EpisodeId;
        var reported = 0.0;
        var progress = new SyncProgress(value =>
        {
            // One notification per percent is enough for a progress bar.
            if (value - reported >= 0.01 || value >= 1)
            {
                reported = value;
                entry.Job = entry.Job with { Progress = value };
                Changed?.Invoke(this, entry.Job);
            }
        });

        Notify(id);
        try
        {
            await _store.DownloadAsync(id, entry.Job.AudioUrl, progress, cancellationToken).ConfigureAwait(false);
            await _record(id, true).ConfigureAwait(false);
            entry.Job = entry.Job with { State = DownloadState.Done, Progress = 1 };
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // Paused or removed; the state was already set.
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or UnauthorizedAccessException
            or OperationCanceledException or InvalidOperationException or UriFormatException)
        {
            entry.Job = entry.Job with { State = DownloadState.Failed };
        }

        Changed?.Invoke(this, entry.Job);

        // Let this task finish before the next one is picked.
        _ = Task.Run(async () =>
        {
            await entry.Running.ConfigureAwait(false);
            Pump();
        });
    }

    private void Notify(string episodeId)
    {
        if (Find(episodeId) is { } job)
        {
            Changed?.Invoke(this, job);
        }
    }

    private sealed class SyncProgress(Action<double> report) : IProgress<double>
    {
        public void Report(double value) => report(value);
    }
}
