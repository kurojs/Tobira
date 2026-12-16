namespace Tobira.Core.Transcripts;

/// <summary>
/// A parsed subtitle file plus the user-adjustable delay. The delay shifts the
/// audio clock, not the cues: a positive offset means the lines appear later,
/// which matches what a listener means by "subtitles are early".
/// </summary>
public sealed class SubtitleTrack
{
    public static readonly SubtitleTrack Empty = new(Array.Empty<SubtitleCue>(), TimeSpan.Zero);

    public SubtitleTrack(IReadOnlyList<SubtitleCue> cues, TimeSpan offset = default)
    {
        ArgumentNullException.ThrowIfNull(cues);

        var ordered = cues
            .Where(static cue => cue.Text.Length > 0 && cue.End > cue.Start)
            .OrderBy(static cue => cue.Start)
            .ToArray();

        Cues = ordered;
        Offset = offset;
    }

    public IReadOnlyList<SubtitleCue> Cues { get; }

    public TimeSpan Offset { get; }

    public bool IsEmpty => Cues.Count == 0;

    public SubtitleTrack WithOffset(TimeSpan offset) => new(Cues, offset);

    /// <summary>
    /// Index of the cue that should be highlighted at <paramref name="position"/>,
    /// or -1 when the position falls between cues. Boundaries are half-open:
    /// a cue is active while <c>Start &lt;= t &lt; End</c>.
    /// </summary>
    public int IndexAt(TimeSpan position)
    {
        if (Cues.Count == 0)
        {
            return -1;
        }

        var time = position - Offset;

        // Last cue whose Start is at or before the time; later starts win when cues overlap.
        var low = 0;
        var high = Cues.Count - 1;
        var candidate = -1;

        while (low <= high)
        {
            var middle = low + ((high - low) / 2);
            if (Cues[middle].Start <= time)
            {
                candidate = middle;
                low = middle + 1;
            }
            else
            {
                high = middle - 1;
            }
        }

        if (candidate < 0)
        {
            return -1;
        }

        if (time < Cues[candidate].End)
        {
            return candidate;
        }

        // A later cue started and already ended while an earlier, longer cue still
        // covers the time. Subtitle overlaps are shallow, so a short backwards scan
        // is enough and keeps the common path O(log n).
        const int MaxOverlapScan = 16;
        for (int i = candidate - 1, steps = 0; i >= 0 && steps < MaxOverlapScan; i--, steps++)
        {
            if (Cues[i].End <= time)
            {
                continue;
            }

            if (Cues[i].Start <= time)
            {
                return i;
            }
        }

        return -1;
    }

    /// <summary>
    /// Index of the cue to draw over a picture: the active one, or the previous one while the silence after it is
    /// no longer than <paramref name="linger"/>, so short gaps between lines do not blink. -1 otherwise.
    /// </summary>
    public int CaptionIndexAt(TimeSpan position, TimeSpan linger)
    {
        var active = IndexAt(position);
        if (active >= 0)
        {
            return active;
        }

        var last = LastStartedIndexAt(position);
        return last >= 0 && position - Offset - Cues[last].End <= linger ? last : -1;
    }

    /// <summary>
    /// Index of the last cue that has started, even if it already ended. Used to
    /// keep showing the previous line in gaps instead of an empty panel.
    /// </summary>
    public int LastStartedIndexAt(TimeSpan position)
    {
        if (Cues.Count == 0)
        {
            return -1;
        }

        var time = position - Offset;
        var low = 0;
        var high = Cues.Count - 1;
        var candidate = -1;

        while (low <= high)
        {
            var middle = low + ((high - low) / 2);
            if (Cues[middle].Start <= time)
            {
                candidate = middle;
                low = middle + 1;
            }
            else
            {
                high = middle - 1;
            }
        }

        return candidate;
    }
}
