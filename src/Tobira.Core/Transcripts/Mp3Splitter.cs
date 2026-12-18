namespace Tobira.Core.Transcripts;

/// <summary>A byte range of an audio file and the time at which it starts.</summary>
public sealed record AudioSegment(int Start, int Length, double OffsetSeconds);

/// <summary>Cuts MP3 files on frame boundaries, measuring real time so subtitle offsets stay exact.</summary>
public static class Mp3Splitter
{
    private static readonly int[] V1L1 = [0, 32, 64, 96, 128, 160, 192, 224, 256, 288, 320, 352, 384, 416, 448, 0];
    private static readonly int[] V1L2 = [0, 32, 48, 56, 64, 80, 96, 112, 128, 160, 192, 224, 256, 320, 384, 0];
    private static readonly int[] V1L3 = [0, 32, 40, 48, 56, 64, 80, 96, 112, 128, 160, 192, 224, 256, 320, 0];
    private static readonly int[] V2L1 = [0, 32, 48, 56, 64, 80, 96, 112, 128, 144, 160, 176, 192, 224, 256, 0];
    private static readonly int[] V2L23 = [0, 8, 16, 24, 32, 40, 48, 56, 64, 80, 96, 112, 128, 144, 160, 0];

    /// <summary>Returns one segment holding everything when the data is not MP3 or is short enough.</summary>
    public static IReadOnlyList<AudioSegment> Split(byte[] audio, double maxSeconds)
    {
        var segments = new List<AudioSegment>();
        var start = 0;
        var startTime = 0.0;
        var time = 0.0;
        var position = SkipId3(audio);
        var synced = false;
        while (position + 4 <= audio.Length)
        {
            if (!TryFrame(audio, position, out var length, out var seconds)
                || (!synced && position + length + 4 <= audio.Length && !TryFrame(audio, position + length, out _, out _)))
            {
                position++;
                synced = false;
                continue;
            }

            synced = true;
            if (time - startTime + seconds > maxSeconds && position > start)
            {
                segments.Add(new AudioSegment(start, position - start, startTime));
                start = position;
                startTime = time;
            }

            time += seconds;
            position += length;
        }

        segments.Add(new AudioSegment(start, audio.Length - start, startTime));
        return segments;
    }

    private static int SkipId3(byte[] b) =>
        b.Length > 10 && b[0] == 'I' && b[1] == 'D' && b[2] == '3'
            ? Math.Min(b.Length, 10 + ((b[6] & 0x7F) << 21 | (b[7] & 0x7F) << 14 | (b[8] & 0x7F) << 7 | (b[9] & 0x7F)))
            : 0;

    private static bool TryFrame(byte[] b, int i, out int length, out double seconds)
    {
        length = 0;
        seconds = 0;
        if (i + 4 > b.Length || b[i] != 0xFF || (b[i + 1] & 0xE0) != 0xE0)
        {
            return false;
        }

        var version = (b[i + 1] >> 3) & 3; // 0 = 2.5, 2 = 2, 3 = 1
        var layer = 4 - ((b[i + 1] >> 1) & 3);
        var bitrateIndex = b[i + 2] >> 4;
        var rateIndex = (b[i + 2] >> 2) & 3;
        if (version == 1 || layer == 4 || bitrateIndex is 0 or 15 || rateIndex == 3)
        {
            return false;
        }

        var v1 = version == 3;
        var table = v1 ? (layer == 1 ? V1L1 : layer == 2 ? V1L2 : V1L3) : layer == 1 ? V2L1 : V2L23;
        var bitrate = table[bitrateIndex] * 1000;
        var rate = new[] { 44100, 48000, 32000 }[rateIndex] / (v1 ? 1 : version == 2 ? 2 : 4);
        var padding = (b[i + 2] >> 1) & 1;
        var samples = layer == 1 ? 384 : layer == 2 || v1 ? 1152 : 576;
        length = layer == 1
            ? ((12 * bitrate / rate) + padding) * 4
            : (samples / 8 * bitrate / rate) + padding;
        seconds = (double)samples / rate;
        return length > 4;
    }
}
