using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;

namespace Tobira.Core.Transcripts;

/// <summary>One piece of audio sent to Whisper on Groq.</summary>
internal static class GroqTranscriber
{
    private const string Host = "https://api.groq.com/openai/v1";

    // The free plan counts audio seconds per hour, so a long episode can be asked to wait a few minutes.
    private static readonly TimeSpan MaxDelay = TimeSpan.FromMinutes(10);
    private const int MaxRetries = 3;

    public static async Task<bool> VerifyKeyAsync(HttpClient http, string apiKey, CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, $"{Host}/models");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", apiKey);
        using var response = await http.SendAsync(request, cancellationToken).ConfigureAwait(false);
        if (response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
        {
            return false;
        }

        response.EnsureSuccessStatusCode();
        return true;
    }

    public static async Task<IReadOnlyList<SubtitleCue>> SegmentAsync(
        HttpClient http, string apiKey, TranscriptionModel model, ArraySegment<byte> audio, string fileName, string mime,
        Func<TimeSpan, CancellationToken, Task> wait, CancellationToken cancellationToken)
    {
        for (var attempt = 0; ; attempt++)
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, $"{Host}/audio/transcriptions");
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", apiKey);
            var file = new ByteArrayContent(audio.Array!, audio.Offset, audio.Count);
            file.Headers.ContentType = new MediaTypeHeaderValue(mime);
            request.Content = new MultipartFormDataContent
            {
                { file, "file", fileName },
                { new StringContent(model.Id), "model" },
                { new StringContent("verbose_json"), "response_format" },
            };

            using var response = await http.SendAsync(request, cancellationToken).ConfigureAwait(false);
            if (response.IsSuccessStatusCode)
            {
                return Read(await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false));
            }

            var status = (int)response.StatusCode;
            var delay = response.Headers.RetryAfter?.Delta ?? TimeSpan.FromSeconds(3 * (attempt + 1));
            if ((status == 429 || status >= 500) && attempt < MaxRetries && delay <= MaxDelay)
            {
                await wait(delay, cancellationToken).ConfigureAwait(false);
                continue;
            }

            var kind = status switch
            {
                429 => TranscriptionError.Quota,
                401 or 403 => TranscriptionError.InvalidKey,
                404 => TranscriptionError.ModelUnavailable,
                413 => TranscriptionError.TooLarge,
                _ => TranscriptionError.Other,
            };
            throw new CloudTranscriptionException(kind, $"HTTP {status}");
        }
    }

    private static IReadOnlyList<SubtitleCue> Read(string body)
    {
        try
        {
            using var json = JsonDocument.Parse(body);
            var cues = new List<SubtitleCue>();
            foreach (var segment in json.RootElement.GetProperty("segments").EnumerateArray())
            {
                var text = segment.GetProperty("text").GetString()?.Trim();
                if (!string.IsNullOrEmpty(text))
                {
                    cues.Add(new SubtitleCue
                    {
                        Start = TimeSpan.FromSeconds(segment.GetProperty("start").GetDouble()),
                        End = TimeSpan.FromSeconds(segment.GetProperty("end").GetDouble()),
                        Text = text,
                    });
                }
            }

            return cues;
        }
        catch (Exception ex) when (ex is JsonException or KeyNotFoundException or InvalidOperationException)
        {
            throw new CloudTranscriptionException(TranscriptionError.Other, "Unexpected response from the service", ex);
        }
    }
}
