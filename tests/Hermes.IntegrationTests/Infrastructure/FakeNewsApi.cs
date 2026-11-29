using System.Net;
using System.Net.Http.Json;

namespace Hermes.IntegrationTests.Infrastructure;

/// <summary>
/// Answers the requests of the real news API client. It can reject requests or hold back its answers.
/// </summary>
internal sealed class FakeNewsApi : HttpMessageHandler
{
    public const string ARTICLE_TITLE = "Überschrift aus der News-API";

    private int _requestCount;

    public int RequestCount => Volatile.Read(ref _requestCount);

    /// <summary>
    /// Rejects requests with 401, which the client does not retry.
    /// </summary>
    public bool IsFailing { get; set; }

    /// <summary>
    /// Holds back all answers until this task has completed.
    /// </summary>
    public Task Release { get; set; } = Task.CompletedTask;

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        Interlocked.Increment(ref _requestCount);
        await Release.WaitAsync(cancellationToken);

        if (IsFailing)
            return new HttpResponseMessage(HttpStatusCode.Unauthorized);

        return new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = JsonContent.Create(new
            {
                status = "ok",
                totalResults = 1,
                articles = new[] { new { title = ARTICLE_TITLE, url = "https://news.example.com/1", description = "Beschreibung" } },
            }),
        };
    }
}
