using System.Net;
using System.Text.Json;
using Tobira.Core.Transcripts;

namespace Tobira.Core.Tests;

public sealed class LineTranslatorTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "tobira-tr-" + Guid.NewGuid().ToString("N"));

    private sealed class Fake(Func<string, string> answer, HttpStatusCode status = HttpStatusCode.OK) : HttpMessageHandler
    {
        public int Calls { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Calls++;
            var form = await request.Content!.ReadAsStringAsync(cancellationToken);
            var q = Uri.UnescapeDataString(form[2..].Replace('+', ' '));
            var json = JsonSerializer.Serialize(new object[] { new object[] { new object[] { answer(q), q } } });
            return new HttpResponseMessage(status) { Content = new StringContent(json) };
        }
    }

    private async Task<Dictionary<int, string>> Run(Fake fake, params string[] lines)
    {
        var got = new Dictionary<int, string>();
        using var http = new HttpClient(fake, disposeHandler: false);
        await new LineTranslator(http, _dir, wait: (_, _) => Task.CompletedTask).TranslateAsync(lines, "es", 0, (i, t) => got[i] = t);
        return got;
    }

    [Fact]
    public async Task KeepsEachTranslationOnItsLine()
    {
        var got = await Run(new Fake(q => q.ToUpperInvariant()), "one", "", "two");
        Assert.Equal("ONE", got[0]);
        Assert.Equal("TWO", got[2]);
        Assert.False(got.ContainsKey(1));
    }

    [Fact]
    public async Task SplitsTheBatchWhenLinesAreMerged()
    {
        var fake = new Fake(q => q.ToUpperInvariant().Replace('\n', ' '));
        var got = await Run(fake, "one", "two");
        Assert.Equal("ONE", got[0]);
        Assert.Equal("TWO", got[1]);
        Assert.Equal(3, fake.Calls);
    }

    private sealed class Scripted(Func<int, string, bool> fails) : HttpMessageHandler
    {
        private int _calls;

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var form = await request.Content!.ReadAsStringAsync(cancellationToken);
            var q = Uri.UnescapeDataString(form[2..].Replace('+', ' '));
            if (fails(++_calls, q))
            {
                return new HttpResponseMessage(HttpStatusCode.ServiceUnavailable);
            }

            var json = System.Text.Json.JsonSerializer.Serialize(new object[] { new object[] { new object[] { q.ToUpperInvariant() } } });
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(json) };
        }
    }

    [Fact]
    public async Task RetriesAPassingServerError()
    {
        using var http = new HttpClient(new Scripted((call, _) => call == 1));
        var got = new List<string>();
        await new LineTranslator(http, _dir, wait: (_, _) => Task.CompletedTask).TranslateAsync(["hola"], "en", 0, (_, t) => got.Add(t));
        Assert.Equal(["HOLA"], got);
    }

    [Fact]
    public async Task OneBadBatchDoesNotStopTheOthers()
    {
        var lines = Enumerable.Range(0, 80).Select(i => i < 40 ? "bad" : "good").ToArray();
        using var http = new HttpClient(new Scripted((_, q) => q.Contains("bad")));
        var got = new List<int>();
        var translator = new LineTranslator(http, _dir, wait: (_, _) => Task.CompletedTask);
        await Assert.ThrowsAsync<TranslationException>(() => translator.TranslateAsync(lines, "es", 0, (i, _) => got.Add(i)));
        Assert.Equal(Enumerable.Range(40, 40), got);
    }

    [Fact]
    public async Task SecondRunComesFromTheCache()
    {
        var fake = new Fake(q => q.ToUpperInvariant());
        await Run(fake, "one", "two");
        await Run(fake, "one", "two");
        Assert.Equal(1, fake.Calls);
    }

    [Fact]
    public async Task HttpFailureBecomesTranslationException() =>
        await Assert.ThrowsAsync<TranslationException>(() => Run(new Fake(q => q, HttpStatusCode.TooManyRequests), "one"));

    public void Dispose()
    {
        if (Directory.Exists(_dir))
        {
            Directory.Delete(_dir, recursive: true);
        }
    }
}
