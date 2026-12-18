using System.Net;
using Tobira.Core.Transcripts;

namespace Tobira.Core.Tests;

public sealed class TranslationServiceTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "tobira-ts-" + Guid.NewGuid().ToString("N"));

    private sealed class Fake(string body, HttpStatusCode status = HttpStatusCode.OK) : HttpMessageHandler
    {
        public List<Uri> Urls { get; } = new();

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Urls.Add(request.RequestUri!);
            return Task.FromResult(new HttpResponseMessage(status) { Content = new StringContent(body) });
        }
    }

    private async Task<List<string>> Run(Fake fake, TranslationService service)
    {
        var got = new List<string>();
        using var http = new HttpClient(fake, disposeHandler: false);
        var translator = new LineTranslator(http, _dir, () => service, (_, _) => Task.CompletedTask);
        await translator.TranslateAsync(["one", "two"], "es", 0, (_, t) => got.Add(t));
        return got;
    }

    [Theory]
    [InlineData(TranslationService.DeepL, """{"translations":[{"text":"uno"},{"text":"dos"}]}""")]
    [InlineData(TranslationService.Gemini, """{"candidates":[{"content":{"parts":[{"text":"{\"lines\":[\"uno\",\"dos\"]}"}]}}]}""")]
    [InlineData(TranslationService.Groq, """{"choices":[{"message":{"content":"{\"lines\":[\"uno\",\"dos\"]}"}}]}""")]
    public async Task ReadsTheAnswerOfEachService(string provider, string body) =>
        Assert.Equal(["uno", "dos"], await Run(new Fake(body), new TranslationService(provider, "key")));

    [Fact]
    public async Task FreeDeepLKeysUseTheFreeHost()
    {
        var fake = new Fake("""{"translations":[{"text":"uno"},{"text":"dos"}]}""");
        await Run(fake, new TranslationService(TranslationService.DeepL, "key:fx"));
        Assert.Equal("api-free.deepl.com", fake.Urls[0].Host);
    }

    [Theory]
    [InlineData(HttpStatusCode.TooManyRequests, TranslationError.RateLimited)]
    [InlineData(HttpStatusCode.Unauthorized, TranslationError.InvalidKey)]
    public async Task SaysWhyItFailed(HttpStatusCode status, TranslationError kind)
    {
        var error = await Assert.ThrowsAsync<TranslationException>(
            () => Run(new Fake("{}", status), new TranslationService(TranslationService.Groq, "key")));
        Assert.Equal(kind, error.Kind);
    }

    [Fact]
    public async Task AMissingKeySendsNothing()
    {
        var fake = new Fake("{}");
        var error = await Assert.ThrowsAsync<TranslationException>(
            () => Run(fake, new TranslationService(TranslationService.DeepL)));
        Assert.Equal(TranslationError.NoKey, error.Kind);
        Assert.Empty(fake.Urls);
    }

    public void Dispose()
    {
        if (Directory.Exists(_dir))
        {
            Directory.Delete(_dir, recursive: true);
        }
    }
}
