namespace Tobira.Core.Catalog;

/// <summary>
/// Sliding-window limiter: at most <c>maxRequests</c> acquisitions per <c>window</c>.
/// Acquisition is split from waiting so the arithmetic can be tested with a fake clock.
/// </summary>
public sealed class RequestRateLimiter
{
    private readonly int _maxRequests;
    private readonly TimeSpan _window;
    private readonly TimeProvider _time;
    private readonly Queue<DateTimeOffset> _slots = new();
    private readonly SemaphoreSlim _gate = new(1, 1);

    public RequestRateLimiter(int maxRequests, TimeSpan window, TimeProvider? time = null)
    {
        if (maxRequests <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(maxRequests));
        }

        if (window <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(window));
        }

        _maxRequests = maxRequests;
        _window = window;
        _time = time ?? TimeProvider.System;
    }

    /// <summary>Number of slots currently inside the window.</summary>
    public int CountInWindow
    {
        get
        {
            lock (_slots)
            {
                Prune(_time.GetUtcNow());
                return _slots.Count;
            }
        }
    }

    /// <summary>
    /// Reserves the next slot and returns how long the caller must wait before using it.
    /// Zero means "go now".
    /// </summary>
    public async ValueTask<TimeSpan> AcquireAsync(CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var now = _time.GetUtcNow();
            Prune(now);

            var wait = TimeSpan.Zero;
            if (_slots.Count >= _maxRequests)
            {
                var oldest = _slots.Peek();
                var freeAt = oldest + _window;
                if (freeAt > now)
                {
                    wait = freeAt - now;
                }
            }

            _slots.Enqueue(now + wait);
            return wait;
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>Reserves a slot and waits for it.</summary>
    public async Task WaitAsync(CancellationToken cancellationToken = default)
    {
        var wait = await AcquireAsync(cancellationToken).ConfigureAwait(false);
        if (wait > TimeSpan.Zero)
        {
            await Task.Delay(wait, _time, cancellationToken).ConfigureAwait(false);
        }
    }

    private void Prune(DateTimeOffset now)
    {
        while (_slots.Count > 0 && now - _slots.Peek() >= _window)
        {
            _slots.Dequeue();
        }
    }
}
