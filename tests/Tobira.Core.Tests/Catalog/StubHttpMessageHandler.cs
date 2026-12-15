using System.Net;
using System.Text;

namespace Tobira.Core.Tests.Catalog;

internal sealed record RecordedRequest(
    Uri Uri,
    string? IfNoneMatch,
    string? IfModifiedSince,
    string? UserAgent);

/// <summary>
/// Deterministic HTTP stub: records every request and replays queued responses.
/// The last queued response is reused when the queue runs dry.
/// </summary>
internal sealed class StubHttpMessageHandler : HttpMessageHandler
{
    private readonly List<Func<HttpResponseMessage>> _responses = new();

    public List<RecordedRequest> Recorded { get; } = new();

    public int CallCount => Recorded.Count;

    public IReadOnlyList<Uri> Requests => Recorded.Select(r => r.Uri).ToList();

    public StubHttpMessageHandler Enqueue(Func<HttpResponseMessage> factory)
    {
        _responses.Add(factory);
        return this;
    }

    public StubHttpMessageHandler EnqueueJson(string body)
    {
        _responses.Add(() => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(body, Encoding.UTF8, "application/json"),
        });
        return this;
    }

    public StubHttpMessageHandler EnqueueStatus(
        HttpStatusCode status,
        string? etag = null,
        string? lastModified = null)
    {
        _responses.Add(() =>
        {
            var content = new StringContent("{}", Encoding.UTF8, "application/json");
            var response = new HttpResponseMessage(status) { Content = content };

            // .NET models ETag as a response header and Last-Modified as a content header;
            // each rejects the other location.
            if (etag is not null)
            {
                response.Headers.TryAddWithoutValidation("ETag", etag);
            }

            if (lastModified is not null)
            {
                content.Headers.TryAddWithoutValidation("Last-Modified", lastModified);
            }

            return response;
        });
        return this;
    }

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        Recorded.Add(new RecordedRequest(
            request.RequestUri!,
            request.Headers.TryGetValues("If-None-Match", out var noneMatch) ? noneMatch.FirstOrDefault() : null,
            request.Headers.TryGetValues("If-Modified-Since", out var modified) ? modified.FirstOrDefault() : null,
            request.Headers.TryGetValues("User-Agent", out var agent) ? agent.FirstOrDefault() : null));

        if (_responses.Count == 0)
        {
            throw new InvalidOperationException("No stubbed responses left.");
        }

        var factory = _responses[0];
        if (_responses.Count > 1)
        {
            _responses.RemoveAt(0);
        }

        return Task.FromResult(factory());
    }
}
