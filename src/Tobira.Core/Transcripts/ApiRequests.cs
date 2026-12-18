namespace Tobira.Core.Transcripts;

/// <summary>Sends a request to an online service, waiting and trying again while it is busy.</summary>
internal static class ApiRequests
{
    private const int MaxRetries = 3;
    private static readonly TimeSpan MaxDelay = TimeSpan.FromSeconds(60);

    /// <remarks><paramref name="create"/> builds a fresh request for every attempt.</remarks>
    public static async Task<HttpResponseMessage> SendAsync(
        HttpClient http, Func<HttpRequestMessage> create, Func<TimeSpan, CancellationToken, Task> wait,
        CancellationToken cancellationToken)
    {
        for (var attempt = 0; ; attempt++)
        {
            var delay = TimeSpan.FromSeconds(1 << attempt);
            using var request = create();
            try
            {
                var response = await http.SendAsync(request, cancellationToken).ConfigureAwait(false);
                var code = (int)response.StatusCode;
                if ((code != 408 && code != 429 && code < 500) || attempt == MaxRetries)
                {
                    return response;
                }

                if (response.Headers.RetryAfter?.Delta is { } asked && asked > delay)
                {
                    delay = asked < MaxDelay ? asked : MaxDelay;
                }

                response.Dispose();
            }
            catch (Exception ex) when (attempt < MaxRetries && !cancellationToken.IsCancellationRequested
                && ex is HttpRequestException or TaskCanceledException)
            {
                // A dropped connection or a timeout is retried like a busy server.
            }

            await wait(delay, cancellationToken).ConfigureAwait(false);
        }
    }
}
