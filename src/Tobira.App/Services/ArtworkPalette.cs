using Windows.Graphics.Imaging;
using Windows.Storage.Streams;
using Windows.UI;

namespace Tobira.Services;

/// <summary>
/// Extracts one representative color from an artwork URL for the Now Playing
/// backdrop. Decoding happens at 48×48 so the cost is negligible and the result
/// is stable for the same image.
/// </summary>
public sealed class ArtworkPalette
{
    private const int SampleEdge = 48;

    private readonly HttpClient _http;
    private readonly Dictionary<string, Color?> _cache = new(StringComparer.Ordinal);

    public ArtworkPalette(HttpClient http)
    {
        _http = http;
    }

    public async Task<Color?> GetDominantColorAsync(string? artworkUrl, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(artworkUrl))
        {
            return null;
        }

        if (_cache.TryGetValue(artworkUrl, out var cached))
        {
            return cached;
        }

        Color? color = null;
        try
        {
            var bytes = await _http.GetByteArrayAsync(artworkUrl, cancellationToken).ConfigureAwait(false);
            color = await DecodeAsync(bytes).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or InvalidOperationException or FileNotFoundException)
        {
            // Missing artwork only costs the accent color, never the screen.
        }

        _cache[artworkUrl] = color;
        return color;
    }

    private static async Task<Color?> DecodeAsync(byte[] bytes)
    {
        using var stream = new InMemoryRandomAccessStream();

        using (var writer = new DataWriter(stream))
        {
            writer.WriteBytes(bytes);
            await writer.StoreAsync();
            await writer.FlushAsync();
            writer.DetachStream();
        }

        stream.Seek(0);

        var decoder = await BitmapDecoder.CreateAsync(stream);
        var transform = new BitmapTransform
        {
            ScaledWidth = SampleEdge,
            ScaledHeight = SampleEdge,
            InterpolationMode = BitmapInterpolationMode.Fant,
        };

        var pixels = await decoder.GetPixelDataAsync(
            BitmapPixelFormat.Bgra8,
            BitmapAlphaMode.Ignore,
            transform,
            ExifOrientationMode.IgnoreExifOrientation,
            ColorManagementMode.DoNotColorManage);

        var data = pixels.DetachPixelData();
        if (data.Length < 4)
        {
            return null;
        }

        double red = 0;
        double green = 0;
        double blue = 0;
        double weightTotal = 0;

        for (var offset = 0; offset + 3 < data.Length; offset += 4)
        {
            var b = data[offset];
            var g = data[offset + 1];
            var r = data[offset + 2];

            var max = Math.Max(r, Math.Max(g, b));
            var min = Math.Min(r, Math.Min(g, b));

            // Near-black, near-white and gray pixels would wash the accent out;
            // saturated pixels carry the artwork's identity, so they weigh more.
            var saturation = (max - min) / 255.0;
            var luminance = max / 255.0;
            if (luminance < 0.08 || luminance > 0.95)
            {
                continue;
            }

            var weight = 0.05 + saturation;
            red += r * weight;
            green += g * weight;
            blue += b * weight;
            weightTotal += weight;
        }

        if (weightTotal <= 0)
        {
            return null;
        }

        return Color.FromArgb(
            255,
            (byte)Math.Clamp(red / weightTotal, 0, 255),
            (byte)Math.Clamp(green / weightTotal, 0, 255),
            (byte)Math.Clamp(blue / weightTotal, 0, 255));
    }
}
