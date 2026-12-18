namespace Tobira.Core.Study;

/// <summary>
/// A-B repeat region. Pure state machine: the player feeds it the current
/// position and seeks wherever <see cref="WrapTarget"/> says.
/// </summary>
public sealed class AbLoop
{
    /// <summary>Loops shorter than this are almost always accidental double clicks.</summary>
    public static readonly TimeSpan MinimumLength = TimeSpan.FromMilliseconds(500);

    public TimeSpan? A { get; private set; }

    public TimeSpan? B { get; private set; }

    public bool IsActive => A is not null && B is not null;

    /// <summary>Sets point A. A point B that is no longer after A is dropped.</summary>
    public void SetA(TimeSpan position)
    {
        A = position < TimeSpan.Zero ? TimeSpan.Zero : position;
        if (B is { } b && b - A.Value < MinimumLength)
        {
            B = null;
        }
    }

    /// <summary>Sets point B; returns false (and keeps the old state) when it is not after A.</summary>
    public bool SetB(TimeSpan position)
    {
        if (A is not { } a || position - a < MinimumLength)
        {
            return false;
        }

        B = position;
        return true;
    }

    /// <summary>Loops exactly one subtitle line.</summary>
    public void SetRange(TimeSpan start, TimeSpan end)
    {
        A = start < TimeSpan.Zero ? TimeSpan.Zero : start;
        B = end - A.Value < MinimumLength ? null : end;
    }

    public void Clear()
    {
        A = null;
        B = null;
    }

    /// <summary>
    /// Where to seek when the playhead reaches or passes B, or null to keep playing.
    /// A position well before A is also pulled back, so seeking outside the loop does not escape it.
    /// </summary>
    public TimeSpan? WrapTarget(TimeSpan position)
    {
        if (A is not { } a || B is not { } b)
        {
            return null;
        }

        return position >= b || position < a - TimeSpan.FromSeconds(1) ? a : null;
    }
}
