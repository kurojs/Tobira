namespace Tobira.Core.Playback;

/// <summary>
/// Sleep timer driven by an injectable clock, so expiry is exact in tests and
/// deterministic in the UI timer loop.
/// </summary>
public sealed class SleepTimer
{
    private readonly TimeProvider _time;
    private DateTimeOffset? _endsAt;

    public SleepTimer(TimeProvider? time = null) => _time = time ?? TimeProvider.System;

    public bool IsRunning => _endsAt is not null;

    public TimeSpan Remaining
    {
        get
        {
            if (_endsAt is not { } end)
            {
                return TimeSpan.Zero;
            }

            var remaining = end - _time.GetUtcNow();
            return remaining > TimeSpan.Zero ? remaining : TimeSpan.Zero;
        }
    }

    public void Start(TimeSpan duration)
    {
        if (duration <= TimeSpan.Zero)
        {
            Stop();
            return;
        }

        _endsAt = _time.GetUtcNow() + duration;
    }

    public void Extend(TimeSpan extra)
    {
        if (_endsAt is { } end)
        {
            _endsAt = end + extra;
        }
        else
        {
            Start(extra);
        }
    }

    public void Stop() => _endsAt = null;

    /// <summary>
    /// Returns true exactly once when the deadline passes. Call it from a UI timer.
    /// </summary>
    public bool Tick()
    {
        if (_endsAt is not { } end)
        {
            return false;
        }

        if (_time.GetUtcNow() < end)
        {
            return false;
        }

        _endsAt = null;
        return true;
    }
}
