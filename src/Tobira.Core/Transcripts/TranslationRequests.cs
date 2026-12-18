using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Tobira.Core.Transcripts;

public enum TranslationError { Other, NoKey, InvalidKey, RateLimited }

public sealed class TranslationException(string message, Exception? inner = null, TranslationError kind = TranslationError.Other)
    : Exception(message, inner)
{
    public TranslationError Kind { get; } = kind;
}

/// <summary>The service that translates, and its API key when it needs one.</summary>
public sealed record TranslationService(string Provider, string? Key = null)
{
    public const string Google = "google";
    public const string DeepL = "deepl";
    public const string Gemini = "gemini";
    public const string Groq = "groq";

    public static readonly IReadOnlyList<string> Providers = [Google, DeepL, Gemini, Groq];
}

/// <summary>One translation request to each supported service. Every answer has one entry per line sent.</summary>
internal static class TranslationRequests
{
    public static async Task<string[]> SendAsync(
        HttpClient http, TranslationService service, string[] texts, string language,
        Func<TimeSpan, CancellationToken, Task> wait, CancellationToken cancellationToken)
    {
        if (service.Provider != TranslationService.Google && string.IsNullOrEmpty(service.Key))
        {
            throw new TranslationException("No API key saved.", kind: TranslationError.NoKey);
        }

        string[] lines;
        try
        {
            using var response = await ApiRequests
                .SendAsync(http, () => Build(service, texts, language), wait, cancellationToken).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                throw new TranslationException($"HTTP {(int)response.StatusCode}", kind: Kind(service, response.StatusCode));
            }

            using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false));
            lines = Read(service.Provider, json.RootElement);
        }
        catch (Exception ex) when (ex is HttpRequestException or JsonException or InvalidOperationException
            or IndexOutOfRangeException or KeyNotFoundException
            || (ex is TaskCanceledException && !cancellationToken.IsCancellationRequested))
        {
            throw new TranslationException("The translation request failed.", ex);
        }

        if (texts.Length == 1)
        {
            return [string.Join(' ', lines).Replace('\n', ' ').Trim()];
        }

        if (lines.Length == texts.Length)
        {
            return lines.Select(l => l.Trim()).ToArray();
        }

        // The service merged or split lines; halves keep every translation under its own line.
        var middle = texts.Length / 2;
        var left = await SendAsync(http, service, texts[..middle], language, wait, cancellationToken).ConfigureAwait(false);
        var right = await SendAsync(http, service, texts[middle..], language, wait, cancellationToken).ConfigureAwait(false);
        return [.. left, .. right];
    }

    /// <summary>True when DeepL accepts the key; asking for the usage costs no characters.</summary>
    public static async Task<bool> VerifyDeepLKeyAsync(HttpClient http, string apiKey, CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, $"https://{DeepLHost(apiKey)}/v2/usage");
        request.Headers.Add("Authorization", "DeepL-Auth-Key " + apiKey);
        using var response = await http.SendAsync(request, cancellationToken).ConfigureAwait(false);
        if (response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
        {
            return false;
        }

        response.EnsureSuccessStatusCode();
        return true;
    }

    // Free keys end in ":fx" and only work against the free host.
    private static string DeepLHost(string key) =>
        key.EndsWith(":fx", StringComparison.Ordinal) ? "api-free.deepl.com" : "api.deepl.com";

    private static TranslationError Kind(TranslationService service, HttpStatusCode status) => (int)status switch
    {
        // DeepL answers 456 once the character allowance is used up.
        429 or 456 => TranslationError.RateLimited,
        401 or 403 when service.Provider != TranslationService.Google => TranslationError.InvalidKey,
        _ => TranslationError.Other,
    };

    private static HttpRequestMessage Build(TranslationService service, string[] texts, string language)
    {
        switch (service.Provider)
        {
            case TranslationService.DeepL:
            {
                var request = Post($"https://{DeepLHost(service.Key!)}/v2/translate", new JsonObject
                {
                    ["text"] = Array(texts),
                    ["target_lang"] = DeepLLanguage(language),
                });
                request.Headers.Add("Authorization", "DeepL-Auth-Key " + service.Key);
                return request;
            }

            case TranslationService.Gemini:
            {
                var request = Post(
                    "https://generativelanguage.googleapis.com/v1beta/models/gemini-3.5-flash-lite:generateContent",
                    new JsonObject
                    {
                        ["contents"] = new JsonArray(new JsonObject
                        {
                            ["parts"] = new JsonArray(new JsonObject { ["text"] = Prompt(texts, language) }),
                        }),
                        ["generationConfig"] = new JsonObject { ["responseMimeType"] = "application/json" },
                    });
                request.Headers.Add("x-goog-api-key", service.Key);
                return request;
            }

            case TranslationService.Groq:
            {
                var request = Post("https://api.groq.com/openai/v1/chat/completions", new JsonObject
                {
                    ["model"] = "openai/gpt-oss-120b",
                    ["reasoning_effort"] = "low",
                    ["response_format"] = new JsonObject { ["type"] = "json_object" },
                    ["messages"] = new JsonArray(new JsonObject { ["role"] = "user", ["content"] = Prompt(texts, language) }),
                });
                request.Headers.Add("Authorization", "Bearer " + service.Key);
                return request;
            }

            default:
            {
                var request = new HttpRequestMessage(
                    HttpMethod.Post,
                    "https://translate.googleapis.com/translate_a/single?client=gtx&sl=auto&dt=t&tl=" + Uri.EscapeDataString(language))
                {
                    Content = new FormUrlEncodedContent([new("q", string.Join('\n', texts))]),
                };
                // Google answers 429 to requests without a User-Agent, and now and then to valid ones.
                request.Headers.UserAgent.ParseAdd("Mozilla/5.0 (compatible; Tobira/1.0)");
                return request;
            }
        }
    }

    private static string[] Read(string provider, JsonElement root)
    {
        switch (provider)
        {
            case TranslationService.DeepL:
                return root.GetProperty("translations").EnumerateArray()
                    .Select(t => t.GetProperty("text").GetString() ?? string.Empty).ToArray();

            case TranslationService.Gemini:
                return ReadLines(string.Concat(root.GetProperty("candidates")[0].GetProperty("content").GetProperty("parts")
                    .EnumerateArray().Select(p => p.TryGetProperty("text", out var t) ? t.GetString() : null)));

            case TranslationService.Groq:
                return ReadLines(root.GetProperty("choices")[0].GetProperty("message").GetProperty("content").GetString()!);

            default:
                var text = new StringBuilder();
                foreach (var segment in root[0].EnumerateArray())
                {
                    if (segment[0].ValueKind == JsonValueKind.String)
                    {
                        text.Append(segment[0].GetString());
                    }
                }

                return text.ToString().Trim('\r', '\n').Split('\n');
        }
    }

    private static string[] ReadLines(string answer)
    {
        using var json = JsonDocument.Parse(answer);
        return json.RootElement.GetProperty("lines").EnumerateArray().Select(l => l.GetString() ?? string.Empty).ToArray();
    }

    private static string Prompt(string[] texts, string language) =>
        $"Translate each of these subtitle lines into the language with code \"{language}\". "
        + "Keep their number and order, and never merge or split lines. "
        + "Answer only with JSON of the form {\"lines\": [\"...\"]}.\n"
        + new JsonObject { ["lines"] = Array(texts) }.ToJsonString();

    private static JsonArray Array(string[] texts) => new(texts.Select(t => (JsonNode)JsonValue.Create(t)!).ToArray());

    private static HttpRequestMessage Post(string url, JsonObject body) => new(HttpMethod.Post, url)
    {
        Content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json"),
    };

    private static string DeepLLanguage(string language) => language switch
    {
        "en" => "EN-US",
        "pt" => "PT-BR",
        "zh-CN" => "ZH-HANS",
        _ => language.ToUpperInvariant(),
    };
}
