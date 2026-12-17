using System.Collections.Concurrent;
using System.Net;
using Tobira.Core.Playback;

namespace Tobira.Core.Tests.Playback;

public sealed class DownloadManagerTests : IDisposable
{
    private const string Url = "https://example.test/a.mp3";
    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(10);
    private readonly string _root = Path.Combine(Path.GetTempPath(), "tobira-dm-" + Guid.NewGuid().ToString("N"));
    private readonly ConcurrentQueue<(string Id, bool Downloaded)> _records = new();

    private sealed class Handler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> send) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            send(request, cancellationToken);
    }

    private static HttpResponseMessage Ok() => new(HttpStatusCode.OK) { Content = new ByteArrayContent([1, 2, 3, 4]) };

    private (DownloadManager, AudioDownloadStore) Create(
        Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> send, int concurrency = 2)
    {
        var store = new AudioDownloadStore(new HttpClient(new Handler(send)), _root);
        var manager = new DownloadManager(store, (id, done) =>
        {
            _records.Enqueue((id, done));
            return Task.CompletedTask;
        }, concurrency);
        return (manager, store);
    }

    [Fact]
    public async Task Enqueue_DownloadsAndRecords()
    {
        var (manager, store) = Create((_, _) => Task.FromResult(Ok()));
        manager.Enqueue("e1", Url);
        await manager.WhenIdleAsync().WaitAsync(Limit);

        Assert.Equal(DownloadState.Done, manager.Find("e1")!.State);
        Assert.True(store.IsDownloaded("e1"));
        Assert.Contains(("e1", true), _records);
    }

    [Fact]
    public async Task Pause_StopsTheJob_AndEnqueueResumesIt()
    {
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var calls = 0;
        var (manager, store) = Create(async (_, token) =>
        {
            if (Interlocked.Increment(ref calls) == 1)
            {
                started.SetResult();
                await Task.Delay(Timeout.Infinite, token);
            }

            return Ok();
        });

        manager.Enqueue("e1", Url);
        await started.Task.WaitAsync(Limit);
        manager.Pause("e1");
        await manager.WhenIdleAsync().WaitAsync(Limit);
        Assert.Equal(DownloadState.Paused, manager.Find("e1")!.State);
        Assert.False(store.IsDownloaded("e1"));
        Assert.Empty(_records);

        manager.Enqueue("e1", Url);
        await manager.WhenIdleAsync().WaitAsync(Limit);
        Assert.Equal(DownloadState.Done, manager.Find("e1")!.State);
    }

    [Fact]
    public async Task PartialFile_IsResumedWithARangeRequest()
    {
        Directory.CreateDirectory(_root);
        var path = Path.Combine(_root, AudioFileNaming.FileName("e1", Url));
        await File.WriteAllBytesAsync(path + ".part", [1, 2]);
        long? from = null;
        var (manager, _) = Create((request, _) =>
        {
            from = request.Headers.Range?.Ranges.Single().From;
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.PartialContent) { Content = new ByteArrayContent([3, 4]) });
        });

        manager.Enqueue("e1", Url);
        await manager.WhenIdleAsync().WaitAsync(Limit);

        Assert.Equal(2, from);
        Assert.Equal(new byte[] { 1, 2, 3, 4 }, await File.ReadAllBytesAsync(path));
    }

    [Fact]
    public async Task HttpError_MarksTheJobFailed()
    {
        var (manager, store) = Create((_, _) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.InternalServerError)));
        manager.Enqueue("e1", Url);
        await manager.WhenIdleAsync().WaitAsync(Limit);

        Assert.Equal(DownloadState.Failed, manager.Find("e1")!.State);
        Assert.False(store.IsDownloaded("e1"));
    }

    [Fact]
    public async Task Queue_RespectsTheConcurrencyLimit()
    {
        var active = 0;
        var peak = 0;
        var gate = new object();
        var (manager, _) = Create(async (_, token) =>
        {
            lock (gate)
            {
                peak = Math.Max(peak, ++active);
            }

            await Task.Delay(100, token);
            lock (gate)
            {
                active--;
            }

            return Ok();
        }, concurrency: 2);

        for (var i = 0; i < 6; i++)
        {
            manager.Enqueue("e" + i, Url);
        }

        await manager.WhenIdleAsync().WaitAsync(Limit);
        Assert.InRange(peak, 1, 2);
        Assert.All(manager.Jobs, job => Assert.Equal(DownloadState.Done, job.State));
    }

    [Fact]
    public async Task Remove_CancelsAndForgetsTheJob()
    {
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var (manager, store) = Create(async (_, token) =>
        {
            started.TrySetResult();
            await Task.Delay(Timeout.Infinite, token);
            return Ok();
        });

        manager.Enqueue("e1", Url);
        await started.Task.WaitAsync(Limit);
        await manager.RemoveAsync("e1").WaitAsync(Limit);

        Assert.Null(manager.Find("e1"));
        Assert.False(store.IsDownloaded("e1"));
        Assert.Contains(("e1", false), _records);
    }

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }
}
