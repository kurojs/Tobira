namespace Tobira.Core.Playback;

/// <summary>
/// Numeric rules for playback: speed limits, resume decisions, bounded seeking and
/// how often progress is written. Kept pure for tests.
/// </summary>
public static class PlaybackPolicy
{
    public const double MinSpeed = 0.5;

    public const double MaxSpeed = 3.0;

    public const double ResumeThreshold = 0.95;

    public static readonly TimeSpan PersistInterval = TimeSpan.FromSeconds(10);

    /// <summary>Below this position a saved resume point is treated as "start from the top".</summary>
    public static readonly TimeSpan MinimumResumePosition = TimeSpan.FromSeconds(5);

    public static double ClampSpeed(double speed) =>
        double.IsFinite(speed) ? Math.Clamp(speed, MinSpeed, MaxSpeed) : 1.0;

    /// <summary>Steps the speed through common values without leaving the allowed range.</summary>
    public static double CycleSpeed(double current, int direction)
    {
        var steps = new[] { 0.5, 0.75, 1.0, 1.25, 1.5, 1.75, 2.0, 2.5, 3.0 };
        var clamped = ClampSpeed(current);
        var index = Array.FindIndex(steps, value => Math.Abs(value - clamped) < 0.001);
        if (index < 0)
        {
            return clamped;
        }

        return steps[Math.Clamp(index + Math.Sign(direction), 0, steps.Length - 1)];
    }

    /// <summary>
    /// Decides where playback starts. A saved position close to the end means the
    /// episode was effectively finished, so it restarts instead of resuming.
    /// </summary>
    public static TimeSpan ResumePosition(TimeSpan saved, TimeSpan? duration)
    {
        if (saved <= MinimumResumePosition)
        {
            return TimeSpan.Zero;
        }

        if (duration is { } total && total > TimeSpan.Zero && saved >= total * ResumeThreshold)
        {
            return TimeSpan.Zero;
        }

        return saved;
    }

    /// <summary>Applies a ±skip, clamped to the episode bounds.</summary>
    public static TimeSpan Skip(TimeSpan position, TimeSpan delta, TimeSpan? duration)
    {
        var target = position + delta;
        if (target < TimeSpan.Zero)
        {
            target = TimeSpan.Zero;
        }

        if (duration is { } total && total > TimeSpan.Zero && target > total)
        {
            target = total;
        }

        return target;
    }

    /// <summary>Position as a 0..1 fraction, or 0 when the duration is unknown.</summary>
    public static double Fraction(TimeSpan position, TimeSpan? duration) =>
        duration is { } total && total > TimeSpan.Zero
            ? Math.Clamp(position.TotalSeconds / total.TotalSeconds, 0, 1)
            : 0;

    public static bool ShouldPersist(TimeSpan sinceLastWrite, TimeSpan position, TimeSpan? duration)
    {
        if (sinceLastWrite >= PersistInterval)
        {
            return true;
        }

        // Reaching the end must always be written, otherwise resume never knows it finished.
        return duration is { } total && total > TimeSpan.Zero && position >= total - TimeSpan.FromSeconds(1);
    }
}
