using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Tobira.Core.Transcripts;

public enum TranscriptionError { Other, InvalidKey, Quota, ModelUnavailable, Empty, TooLarge }

public sealed class CloudTranscriptionException(TranscriptionError kind, string message, Exception? inner = null)
    : Exception(message, inner)
{
    public TranscriptionError Kind { get; } = kind;
}

/// <summary>
/// Speech-to-text with the service that runs the chosen model (Gemini or Groq). Returns SubRip text.
/// Finished pieces are cached on disk, so a failure half way (quota, network) does not send them again.
/// </summary>
public static class CloudTranscriber
{
    private const string Host = "https://generativelanguage.googleapis.com";

    private const string Prompt =
        "Transcribe this audio verbatim in the language that is spoken. Do not translate, summarize or add notes. "
        + "Split it into short subtitle lines of at most one sentence, in order. "
        + "For each line give start and end as MM:SS.s measured from the beginning of this audio.";

    /// <summary>True when the service accepts the key.</summary>
    public static async Task<bool> VerifyKeyAsync(
        HttpClient http, string provider, string apiKey, CancellationToken cancellationToken = default)
    {
        if (provider == TranslationService.Groq)
        {
            return await GroqTranscriber.VerifyKeyAsync(http, apiKey, cancellationToken).ConfigureAwait(false);
        }

        if (provider == TranslationService.DeepL)
        {
            return await TranslationRequests.VerifyDeepLKeyAsync(http, apiKey, cancellationToken).ConfigureAwait(false);
        }

        using var request = Request(HttpMethod.Get, $"{Host}/v1beta/models?pageSize=1", apiKey);
        using var response = await http.SendAsync(request, cancellationToken).ConfigureAwait(false);
        if (response.StatusCode is HttpStatusCode.BadRequest or HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
        {
            return false;
        }

        await EnsureAsync(response, cancellationToken).ConfigureAwait(false);
        return true;
    }

    public static async Task<string> TranscribeAsync(
        HttpClient http, string apiKey, TranscriptionModel model, string path, string? cacheDirectory = null,
        IProgress<int>? progress = null, CancellationToken cancellationToken = default,
        Func<TimeSpan, CancellationToken, Task>? wait = null)
    {
        var audio = await File.ReadAllBytesAsync(path, cancellationToken).ConfigureAwait(false);
        var mime = MimeType(path);
        var segments = mime == "audio/mpeg"
            ? Mp3Splitter.Split(audio, model.MaxSegmentSeconds)
            : [new AudioSegment(0, audio.Length, 0)];
        var pieces = cacheDirectory is null
            ? null
            : Path.Combine(cacheDirectory, Convert.ToHexString(SHA256.HashData(audio))[..32] + "-" + model.Id);

        var cues = new List<SubtitleCue>();
        for (var i = 0; i < segments.Count; i++)
        {
            var segment = segments[i];
            var cached = pieces is null ? null : Path.Combine(pieces, $"{i}.srt");
            IReadOnlyList<SubtitleCue> part;
            if (cached is not null && File.Exists(cached))
            {
                part = SubtitleParser.Parse(await File.ReadAllTextAsync(cached, cancellationToken).ConfigureAwait(false), SubtitleFormat.Srt);
            }
            else
            {
                var bytes = new ArraySegment<byte>(audio, segment.Start, segment.Length);
                var relative = model.Provider == TranslationService.Groq
                    ? await GroqTranscriber.SegmentAsync(
                        http, apiKey, model, bytes, FileName(path), mime, wait ?? Task.Delay, cancellationToken).ConfigureAwait(false)
                    : await SegmentAsync(http, apiKey, model, bytes, mime, cancellationToken).ConfigureAwait(false);
                var offset = TimeSpan.FromSeconds(segment.OffsetSeconds);
                part = relative.Select(c => c with { Start = c.Start + offset, End = c.End + offset }).ToList();
                if (cached is not null && part.Count > 0)
                {
                    Directory.CreateDirectory(pieces!);
                    await File.WriteAllTextAsync(cached, ToSrt(part), cancellationToken).ConfigureAwait(false);
                }
            }

            cues.AddRange(part);
            progress?.Report((i + 1) * 100 / segments.Count);
        }

        if (cues.Count == 0)
        {
            throw new CloudTranscriptionException(TranscriptionError.Empty, "The model returned no text");
        }

        if (pieces is not null && Directory.Exists(pieces))
        {
            Directory.Delete(pieces, recursive: true);
        }

        return ToSrt(cues);
    }

    /// <summary>Asks a text model which lines are inserted commercials and drops them.</summary>
    public static async Task<string> RemoveAdsAsync(HttpClient http, string apiKey, string srt, CancellationToken cancellationToken = default)
    {
        var cues = SubtitleParser.Parse(srt, SubtitleFormat.Srt);
        var numbered = new StringBuilder(
            "These are the numbered subtitle lines of a podcast episode. Return the line ranges that are advertisements "
            + "inserted into the show: commercials that interrupt it, often in another voice or language. "
            + "Do not include the show itself, its intro or outro, or hosts mentioning a product in conversation. "
            + "Return an empty list if there are none.\n");
        for (var i = 0; i < cues.Count; i++)
        {
            numbered.Append(i + 1).Append(": ").Append(cues[i].Text).Append('\n');
        }

        var request = new JsonObject
        {
            ["contents"] = new JsonArray(new JsonObject { ["parts"] = new JsonArray(new JsonObject { ["text"] = numbered.ToString() }) }),
            ["generationConfig"] = new JsonObject
            {
                ["responseMimeType"] = "application/json",
                ["responseSchema"] = JsonNode.Parse("""{"type":"ARRAY","items":{"type":"OBJECT","properties":{"from":{"type":"INTEGER"},"to":{"type":"INTEGER"}},"required":["from","to"]}}"""),
            },
        };
        using var answer = await PostAsync(http, apiKey, $"{Host}/v1beta/models/gemini-3.5-flash-lite:generateContent", request, cancellationToken)
            .ConfigureAwait(false);
        try
        {
            var text = string.Concat(answer.RootElement.GetProperty("candidates")[0].GetProperty("content").GetProperty("parts")
                .EnumerateArray().Select(p => p.TryGetProperty("text", out var t) ? t.GetString() : null));
            using var json = JsonDocument.Parse(text);
            var ranges = json.RootElement.EnumerateArray()
                .Select(r => (From: r.GetProperty("from").GetInt32(), To: r.GetProperty("to").GetInt32()))
                .ToList();
            return ToSrt(DropLines(cues, ranges));
        }
        catch (Exception ex) when (ex is JsonException or KeyNotFoundException or InvalidOperationException or IndexOutOfRangeException or FormatException)
        {
            return srt;
        }
    }

    /// <summary>Removes 1-based line ranges; an answer that would remove most of the episode is ignored.</summary>
    public static IReadOnlyList<SubtitleCue> DropLines(IReadOnlyList<SubtitleCue> cues, IReadOnlyList<(int From, int To)> ranges)
    {
        var kept = cues.Where((_, i) => !ranges.Any(r => i + 1 >= r.From && i + 1 <= r.To)).ToList();
        return kept.Count * 2 >= cues.Count ? kept : cues;
    }

    private static async Task<IReadOnlyList<SubtitleCue>> SegmentAsync(
        HttpClient http, string apiKey, TranscriptionModel model, ArraySegment<byte> audio, string mime, CancellationToken cancellationToken)
    {
        var (name, uri) = await UploadAsync(http, apiKey, audio, mime, cancellationToken).ConfigureAwait(false);
        try
        {
            if (model.Dedicated)
            {
                var body = new JsonObject
                {
                    ["model"] = model.Id,
                    ["store"] = false,
                    ["input"] = new JsonArray(new JsonObject { ["type"] = "audio", ["uri"] = uri, ["mime_type"] = mime }),
                    ["generation_config"] = new JsonObject
                    {
                        ["transcription_config"] = new JsonObject
                        {
                            ["mode"] = new JsonObject
                            {
                                ["type"] = "verbatim",
                                ["timestamp_granularities"] = new JsonArray("word"),
                            },
                        },
                    },
                };
                using var json = await PostAsync(http, apiKey, $"{Host}/v1beta/interactions", body, cancellationToken).ConfigureAwait(false);
                var words = new List<TimedWord>();
                CollectWords(json.RootElement, words);
                return WordLines.Build(words);
            }

            var request = new JsonObject
            {
                ["contents"] = new JsonArray(new JsonObject
                {
                    ["parts"] = new JsonArray(
                        new JsonObject { ["file_data"] = new JsonObject { ["mime_type"] = mime, ["file_uri"] = uri } },
                        new JsonObject { ["text"] = Prompt }),
                }),
                ["generationConfig"] = new JsonObject
                {
                    ["responseMimeType"] = "application/json",
                    ["responseSchema"] = new JsonObject
                    {
                        ["type"] = "ARRAY",
                        ["items"] = new JsonObject
                        {
                            ["type"] = "OBJECT",
                            ["properties"] = new JsonObject
                            {
                                ["start"] = new JsonObject { ["type"] = "STRING" },
                                ["end"] = new JsonObject { ["type"] = "STRING" },
                                ["text"] = new JsonObject { ["type"] = "STRING" },
                            },
                            ["required"] = new JsonArray("start", "end", "text"),
                        },
                    },
                },
            };
            using var answer = await PostAsync(http, apiKey, $"{Host}/v1beta/models/{model.Id}:generateContent", request, cancellationToken)
                .ConfigureAwait(false);
            return ParseLines(answer.RootElement);
        }
        finally
        {
            await DeleteFileAsync(http, apiKey, name).ConfigureAwait(false);
        }
    }

    private static async Task<(string Name, string Uri)> UploadAsync(
        HttpClient http, string apiKey, ArraySegment<byte> audio, string mime, CancellationToken cancellationToken)
    {
        using var start = Request(HttpMethod.Post, $"{Host}/upload/v1beta/files", apiKey);
        start.Headers.Add("X-Goog-Upload-Protocol", "resumable");
        start.Headers.Add("X-Goog-Upload-Command", "start");
        start.Headers.Add("X-Goog-Upload-Header-Content-Length", audio.Count.ToString(CultureInfo.InvariantCulture));
        start.Headers.Add("X-Goog-Upload-Header-Content-Type", mime);
        start.Content = Json(new JsonObject { ["file"] = new JsonObject { ["display_name"] = "episode-audio" } });
        using var started = await http.SendAsync(start, cancellationToken).ConfigureAwait(false);
        await EnsureAsync(started, cancellationToken).ConfigureAwait(false);
        if (!started.Headers.TryGetValues("X-Goog-Upload-URL", out var urls))
        {
            throw new CloudTranscriptionException(TranscriptionError.Other, "The upload did not start");
        }

        using var upload = Request(HttpMethod.Post, urls.First(), apiKey);
        upload.Headers.Add("X-Goog-Upload-Offset", "0");
        upload.Headers.Add("X-Goog-Upload-Command", "upload, finalize");
        upload.Content = new ByteArrayContent(audio.Array!, audio.Offset, audio.Count);
        upload.Content.Headers.ContentType = new MediaTypeHeaderValue(mime);
        using var uploaded = await http.SendAsync(upload, cancellationToken).ConfigureAwait(false);
        await EnsureAsync(uploaded, cancellationToken).ConfigureAwait(false);

        using var json = await ReadAsync(uploaded, cancellationToken).ConfigureAwait(false);
        var file = json.RootElement.GetProperty("file");
        var name = file.GetProperty("name").GetString()!;
        var uri = file.GetProperty("uri").GetString()!;
        var state = file.TryGetProperty("state", out var s) ? s.GetString() : "ACTIVE";
        for (var i = 0; state == "PROCESSING" && i < 60; i++)
        {
            await Task.Delay(TimeSpan.FromSeconds(2), cancellationToken).ConfigureAwait(false);
            using var get = Request(HttpMethod.Get, $"{Host}/v1beta/{name}", apiKey);
            using var got = await http.SendAsync(get, cancellationToken).ConfigureAwait(false);
            await EnsureAsync(got, cancellationToken).ConfigureAwait(false);
            using var current = await ReadAsync(got, cancellationToken).ConfigureAwait(false);
            state = current.RootElement.GetProperty("state").GetString();
        }

        return state == "ACTIVE"
            ? (name, uri)
            : throw new CloudTranscriptionException(TranscriptionError.Other, "The service could not process the audio");
    }

    private static async Task DeleteFileAsync(HttpClient http, string apiKey, string name)
    {
        try
        {
            using var request = Request(HttpMethod.Delete, $"{Host}/v1beta/{name}", apiKey);
            using var response = await http.SendAsync(request).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            // Uploaded files expire on their own after 48 hours.
        }
    }

    private static async Task<JsonDocument> PostAsync(
        HttpClient http, string apiKey, string url, JsonObject body, CancellationToken cancellationToken)
    {
        for (var attempt = 0; ; attempt++)
        {
            using var request = Request(HttpMethod.Post, url, apiKey);
            request.Content = Json(body);
            using var response = await http.SendAsync(request, cancellationToken).ConfigureAwait(false);
            if ((int)response.StatusCode is 500 or 503 && attempt < 2)
            {
                await Task.Delay(TimeSpan.FromSeconds(3 * (attempt + 1)), cancellationToken).ConfigureAwait(false);
                continue;
            }

            await EnsureAsync(response, cancellationToken).ConfigureAwait(false);
            return await ReadAsync(response, cancellationToken).ConfigureAwait(false);
        }
    }

    private static HttpRequestMessage Request(HttpMethod method, string url, string apiKey)
    {
        var request = new HttpRequestMessage(method, url);
        request.Headers.Add("x-goog-api-key", apiKey);
        return request;
    }

    private static StringContent Json(JsonObject body) => new(body.ToJsonString(), Encoding.UTF8, "application/json");

    private static async Task<JsonDocument> ReadAsync(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        try
        {
            return JsonDocument.Parse(await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false));
        }
        catch (JsonException ex)
        {
            throw new CloudTranscriptionException(TranscriptionError.Other, "Unexpected response from the service", ex);
        }
    }

    private static async Task EnsureAsync(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        if (response.IsSuccessStatusCode)
        {
            return;
        }

        var text = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
        var detail = string.Empty;
        try
        {
            using var json = JsonDocument.Parse(text);
            detail = json.RootElement.GetProperty("error").GetProperty("message").GetString() ?? string.Empty;
        }
        catch (Exception ex) when (ex is JsonException or KeyNotFoundException or InvalidOperationException)
        {
            // Not the usual error shape; the status code is enough.
        }

        var status = (int)response.StatusCode;
        var kind = status == 429 ? TranscriptionError.Quota
            : status is 401 or 403 || (status == 400 && text.Contains("API_KEY", StringComparison.OrdinalIgnoreCase)) ? TranscriptionError.InvalidKey
            : status == 404 ? TranscriptionError.ModelUnavailable
            : TranscriptionError.Other;
        throw new CloudTranscriptionException(kind, $"HTTP {status} {detail}".Trim());
    }

    private static void CollectWords(JsonElement element, List<TimedWord> words)
    {
        if (element.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in element.EnumerateArray())
            {
                CollectWords(item, words);
            }

            return;
        }

        if (element.ValueKind != JsonValueKind.Object)
        {
            return;
        }

        if (element.TryGetProperty("type", out var type) && type.ValueKind == JsonValueKind.String && type.GetString() == "word_info")
        {
            if (element.TryGetProperty("text", out var text) && text.GetString() is { } word && word.Trim().Length > 0)
            {
                var from = Seconds(element, "start_offset") ?? (words.Count > 0 ? words[^1].End : TimeSpan.Zero);
                var to = Seconds(element, "end_offset") ?? from;
                words.Add(new TimedWord(from, to, word.Trim()));
            }

            return;
        }

        foreach (var property in element.EnumerateObject())
        {
            CollectWords(property.Value, words);
        }
    }

    private static TimeSpan? Seconds(JsonElement word, string name) =>
        word.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
        && double.TryParse(value.GetString()!.TrimEnd('s'), NumberStyles.Float, CultureInfo.InvariantCulture, out var seconds)
            ? TimeSpan.FromSeconds(seconds)
            : null;

    private static IReadOnlyList<SubtitleCue> ParseLines(JsonElement root)
    {
        try
        {
            var text = new StringBuilder();
            foreach (var part in root.GetProperty("candidates")[0].GetProperty("content").GetProperty("parts").EnumerateArray())
            {
                if (part.TryGetProperty("text", out var t) && !part.TryGetProperty("thought", out _))
                {
                    text.Append(t.GetString());
                }
            }

            using var lines = JsonDocument.Parse(text.ToString());
            var cues = new List<SubtitleCue>();
            foreach (var line in lines.RootElement.EnumerateArray())
            {
                var value = line.GetProperty("text").GetString()?.Trim();
                if (!string.IsNullOrEmpty(value) && Clock(line.GetProperty("start").GetString()) is { } from)
                {
                    var to = Clock(line.GetProperty("end").GetString()) ?? from;
                    cues.Add(new SubtitleCue { Start = from, End = to > from ? to : from + TimeSpan.FromSeconds(2), Text = value });
                }
            }

            return cues;
        }
        catch (Exception ex) when (ex is JsonException or KeyNotFoundException or InvalidOperationException or IndexOutOfRangeException)
        {
            throw new CloudTranscriptionException(TranscriptionError.Other, "The model did not return a complete transcript", ex);
        }
    }

    /// <summary>Reads "SS.s", "MM:SS.s" or "HH:MM:SS.s".</summary>
    private static TimeSpan? Clock(string? value)
    {
        var total = 0.0;
        foreach (var piece in (value ?? string.Empty).Replace(',', '.').Split(':'))
        {
            if (!double.TryParse(piece.TrimEnd('s'), NumberStyles.Float, CultureInfo.InvariantCulture, out var number))
            {
                return null;
            }

            total = (total * 60) + number;
        }

        return TimeSpan.FromSeconds(total);
    }

    // Groq reads the format from the file name.
    private static string FileName(string path) =>
        "episode" + (Path.GetExtension(path) is { Length: > 0 } extension ? extension.ToLowerInvariant() : ".mp3");

    private static string MimeType(string path) => Path.GetExtension(path).ToLowerInvariant() switch
    {
        ".m4a" or ".mp4" => "audio/m4a",
        ".m4v" => "video/mp4",
        ".mov" => "video/quicktime",
        ".webm" => "video/webm",
        ".aac" => "audio/aac",
        ".ogg" => "audio/ogg",
        ".opus" => "audio/opus",
        ".wav" => "audio/wav",
        ".flac" => "audio/flac",
        _ => "audio/mpeg",
    };

    private static string ToSrt(IReadOnlyList<SubtitleCue> cues)
    {
        var srt = new StringBuilder();
        for (var i = 0; i < cues.Count; i++)
        {
            srt.Append(i + 1).Append('\n')
                .Append(Stamp(cues[i].Start)).Append(" --> ").Append(Stamp(cues[i].End)).Append('\n')
                .Append(cues[i].Text.Replace("\n", " ")).Append("\n\n");
        }

        return srt.ToString();
    }

    private static string Stamp(TimeSpan t) =>
        string.Create(CultureInfo.InvariantCulture, $"{(int)t.TotalHours:00}:{t.Minutes:00}:{t.Seconds:00},{t.Milliseconds:000}");
}
