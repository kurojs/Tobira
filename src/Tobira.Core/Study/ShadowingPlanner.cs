using Tobira.Core.Transcripts;

namespace Tobira.Core.Study;

/// <summary>
/// Shadowing: playback pauses when each subtitle line ends so the learner can
/// repeat it aloud. Offsets are taken from the track, like the karaoke highlight.
/// </summary>
public static class ShadowingPlanner
{
    /// <summary>
    /// Index of the cue whose end was crossed moving from <paramref name="previous"/> to
    /// <paramref name="current"/>, or null. A backwards jump (seek) never triggers a pause.
    /// </summary>
    public static int? CueEndedBetween(SubtitleTrack track, TimeSpan previous, TimeSpan current)
    {
        ArgumentNullException.ThrowIfNull(track);

        if (track.IsEmpty || current <= previous)
        {
            return null;
        }

        var index = track.IndexAt(previous);
        if (index < 0)
        {
            return null;
        }

        var end = track.Cues[index].End + track.Offset;
        return previous < end && end <= current ? index : null;
    }

    /// <summary>Position where the line should be replayed from (its start, shifted by the offset).</summary>
    public static TimeSpan ReplayPosition(SubtitleTrack track, int index)
    {
        ArgumentNullException.ThrowIfNull(track);
        return track.Cues[index].Start + track.Offset;
    }
}
