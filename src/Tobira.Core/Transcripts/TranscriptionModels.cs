namespace Tobira.Core.Transcripts;

/// <summary>A model with a free tier that can turn audio into timed text.</summary>
/// <param name="Id">Model code in the service's API.</param>
/// <param name="Provider">The service that runs it: <see cref="TranslationService.Gemini"/> or <see cref="TranslationService.Groq"/>.</param>
/// <param name="Dedicated">Speech-to-text model with exact timestamps; otherwise a general audio model.</param>
/// <param name="MaxSegmentSeconds">Longest piece of audio sent in one request.</param>
public sealed record TranscriptionModel(string Id, string Provider, bool Dedicated, int MaxSegmentSeconds);

public static class TranscriptionModels
{
    // Gemini checked against its API documentation on 2026-12-15 (D-040), Groq on 2026-12-22.
    // Groq's free plan takes files up to 25 MB: ten minutes stay below that even at 320 kbps.
    public static readonly IReadOnlyList<TranscriptionModel> All =
    [
        new("gemini-transcribe-1", TranslationService.Gemini, true, 3600),
        new("gemini-3.5-transcribe", TranslationService.Gemini, true, 1500),
        new("gemini-3.8-flash", TranslationService.Gemini, false, 600),
        new("gemini-3.5-flash-lite", TranslationService.Gemini, false, 600),
        new("whisper-large-v3-turbo", TranslationService.Groq, true, 600),
        new("whisper-large-v3", TranslationService.Groq, true, 600),
    ];

    public static TranscriptionModel Default => All[0];

    public static TranscriptionModel Find(string? id) => All.FirstOrDefault(m => m.Id == id) ?? Default;
}
