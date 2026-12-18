using System.Net;
using Tobira.Core.Transcripts;

namespace Tobira.Core.Tests.Transcripts;

public sealed class GroqTranscriberTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("groq").FullName;

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    private sealed class Fake(HttpStatusCode status) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(new HttpResponseMessage(status)
            {
                Content = new StringContent("""{"segments":[{"start":1.5,"end":3.0,"text":" Hola "}]}"""),
            });
    }

    private Task<string> Transcribe(HttpStatusCode status)
    {
        var path = Path.Combine(_folder, "a.mp3");
        File.WriteAllBytes(path, [1, 2, 3, 4]);
        return CloudTranscriber.TranscribeAsync(
            new HttpClient(new Fake(status)), "k", TranscriptionModels.Find("whisper-large-v3-turbo"), path,
            wait: (_, _) => Task.CompletedTask);
    }

    [Fact]
    public async Task TurnsSegmentsIntoSubtitles() =>
        Assert.Contains("00:00:01,500 --> 00:00:03,000\nHola", await Transcribe(HttpStatusCode.OK));

    [Theory]
    [InlineData(HttpStatusCode.TooManyRequests, TranscriptionError.Quota)]
    [InlineData(HttpStatusCode.RequestEntityTooLarge, TranscriptionError.TooLarge)]
    public async Task SaysWhyItFailed(HttpStatusCode status, TranscriptionError kind)
    {
        var error = await Assert.ThrowsAsync<CloudTranscriptionException>(() => Transcribe(status));
        Assert.Equal(kind, error.Kind);
    }
}
