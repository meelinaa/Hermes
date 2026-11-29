using System.Net;
using System.Net.Http.Json;

namespace Hermes.IntegrationTests.Infrastructure;

/// <summary>
/// Answers the requests of the real news API client. It can find nothing, fail, or hold back its answers.
/// </summary>
internal sealed class FakeNewsApi : HttpMessageHandler
{
    public const string ARTICLE_TITLE = "Überschrift aus der News-API";

    private int _requestCount;

    public int RequestCount => Volatile.Read(ref _requestCount);

    public Uri? LastUrl { get; private set; }

    public string? LastApiKey { get; private set; }

    /// <summary>
    /// Finds no articles.
    /// </summary>
    public bool IsEmpty { get; set; }

    /// <summary>
    /// Rejects requests with 401, which the client does not retry.
    /// </summary>
    public bool IsFailing { get; set; }

    /// <summary>
    /// Fails like a broken network connection, which the client retries.
    /// </summary>
    public bool IsUnreachable { get; set; }

    /// <summary>
    /// Holds back all answers until this task has completed.
    /// </summary>
    public Task Release { get; set; } = Task.CompletedTask;

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        Interlocked.Increment(ref _requestCount);
        LastUrl = request.RequestUri;
        LastApiKey = request.Headers.TryGetValues("X-Api-Key", out IEnumerable<string>? keys) ? keys.Single() : null;
        await Release.WaitAsync(cancellationToken);

        if (IsUnreachable)
            throw new HttpRequestException("The news API is not reachable.");

        if (IsFailing)
            return new HttpResponseMessage(HttpStatusCode.Unauthorized);

        var article = new { title = ARTICLE_TITLE, url = "https://news.example.com/1", description = "Beschreibung" };
        return new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = JsonContent.Create(new
            {
                status = "ok",
                totalResults = IsEmpty ? 0 : 1,
                articles = IsEmpty ? [] : new[] { article },
            }),
        };
    }
}
