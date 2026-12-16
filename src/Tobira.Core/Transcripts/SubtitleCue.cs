namespace Tobira.Core.Transcripts;

/// <summary>
/// One timed subtitle line. Text keeps the line breaks the source used, so a
/// two-line SRT cue still reads as two lines; use <see cref="SingleLineText"/>
/// when a widget needs one row.
/// </summary>
public sealed record SubtitleCue
{
    public required TimeSpan Start { get; init; }

    public required TimeSpan End { get; init; }

    public required string Text { get; init; }

    public TimeSpan Duration => End > Start ? End - Start : TimeSpan.Zero;

    public string SingleLineText => Text.Replace("\r\n", " ").Replace('\n', ' ').Trim();
}

/// <summary>Subtitle container formats Tobira can read without extra libraries.</summary>
public enum SubtitleFormat
{
    Unknown = 0,
    Srt,
    Vtt,
    Lrc,
}
