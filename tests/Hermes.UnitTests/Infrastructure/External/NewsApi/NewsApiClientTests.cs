using System.Net;
using System.Text.Json;
using Hermes.Application.DTOs.NewsArticle;
using Hermes.Application.Options.External;
using Hermes.Application.Ports.Outbound.External;
using Hermes.Infrastructure;
using Hermes.Infrastructure.Adapters.Outbound.External.NewsApi.Client;
using Hermes.UnitTests.TestHelpers;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Xunit;

namespace Hermes.UnitTests.Infrastructure.External.NewsApi;

/// <summary>
/// Contains unit tests for <see cref="NewsApiClient"/> with its real registration, including automatic retries. Only the
/// network access is replaced.
/// </summary>
public sealed class NewsApiClientTests : IAsyncDisposable
{
    private const string API_KEY = "secret-12345";

    private static readonly NewsArticleQueryDto _query = new() { Keywords = ["klima"] };

    private readonly FakeNetwork _network = new();
    private readonly CapturingLogger<NewsApiClient> _logger = new();
    private readonly ServiceProvider _services;

    public NewsApiClientTests()
    {
        ServiceCollection services = new();
        services.AddLogging();
        services.AddSingleton<ILogger<NewsApiClient>>(_logger);
        services.Configure<NewsApiOptions>(options => options.Key = $" {API_KEY} ");
        services
            .AddHermesNewsApiClient(new HttpResilienceOptions { MaxRetryAttempts = 2, BaseDelayMilliseconds = 1 })
            .ConfigurePrimaryHttpMessageHandler(() => _network);
        _services = services.BuildServiceProvider();
    }

    public ValueTask DisposeAsync() => _services.DisposeAsync();

    private INewsArticleProvider CreateSut() => _services.GetRequiredService<INewsArticleProvider>();

    /// <summary>Returns the given responses in order, and then the last one again and again. Records each request.</summary>
    private sealed class FakeNetwork : HttpMessageHandler
    {
        public List<(HttpStatusCode Status, string Body)> Responses { get; } = [(HttpStatusCode.OK, """{ "status": "ok", "articles": [] }""")];

        public List<(string Url, string? ApiKey)> Requests { get; } = [];

        public void Returns(params (HttpStatusCode Status, string Body)[] responses)
        {
            Responses.Clear();
            Responses.AddRange(responses);
        }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Requests.Add((request.RequestUri!.AbsoluteUri, request.Headers.GetValues("X-Api-Key").Single()));
            (HttpStatusCode status, string body) = Responses[Math.Min(Requests.Count, Responses.Count) - 1];
            return Task.FromResult(new HttpResponseMessage(status) { Content = new StringContent(body) });
        }
    }

    /// <summary>
    /// Tests that all fields are read and that articles without a link or title are left out.
    /// </summary>
    [Fact]
    public async Task GetLatestAsync_Should_ReturnCompleteArticles()
    {
        // Arrange
        _network.Returns((HttpStatusCode.OK, """
            {
                "status": "ok",
                "totalResults": 4,
                "articles": [
                    {
                        "source": { "id": null, "name": "Example News" },
                        "title": "Title",
                        "description": "Description",
                        "url": "https://example.com/1",
                        "urlToImage": "https://example.com/1.jpg"
                    },
                    { "title": "Only a title and link", "url": "https://example.com/2" },
                    { "title": "No link" },
                    { "title": " ", "url": "https://example.com/4" }
                ]
            }
            """));

        // Act
        IReadOnlyList<NewsArticle> articles = await CreateSut().GetLatestAsync(_query);

        // Assert
        Assert.Equal(2, articles.Count);
        Assert.Equal(("https://example.com/1", "Title", "Description", "https://example.com/1.jpg", false),
            (articles[0].Link, articles[0].Title, articles[0].Description, articles[0].ImageUrl, articles[0].IsDemo));
        Assert.Equal(["Example News"], articles[0].Category);
        Assert.Equal(("https://example.com/2", null, null), (articles[1].Link, articles[1].Category, articles[1].ImageUrl));
    }

    /// <summary>
    /// Tests that the API key is only sent as a header, because URLs can end up in logs (L14). Spaces around it are removed.
    /// </summary>
    [Fact]
    public async Task GetLatestAsync_Should_OnlySendApiKeyAsHeader()
    {
        Assert.Empty(await CreateSut().GetLatestAsync(_query));

        (string url, string? apiKey) = Assert.Single(_network.Requests);
        Assert.Equal("https://newsapi.org/v2/everything?q=klima&sortBy=publishedAt&pageSize=30", url);
        Assert.Equal(API_KEY, apiKey);
    }

    /// <summary>
    /// Tests that errors that a retry cannot fix fail right away. The exception and the log contain the reason but not the
    /// API key.
    /// </summary>
    [Theory]
    [InlineData(HttpStatusCode.BadRequest)]
    [InlineData(HttpStatusCode.Unauthorized)]
    public async Task GetLatestAsync_Should_FailWithoutRetry_When_RequestIsRejected(HttpStatusCode status)
    {
        // Arrange
        _network.Returns((status, """{ "status": "error", "message": "The reason" }"""));

        // Act
        HttpRequestException exception = await Assert.ThrowsAsync<HttpRequestException>(() => CreateSut().GetLatestAsync(_query));

        // Assert
        Assert.Equal(status, exception.StatusCode);
        Assert.Single(_network.Requests);
        (LogLevel level, string message, _) = Assert.Single(_logger.Entries);
        Assert.Equal(LogLevel.Error, level);
        Assert.All([exception.Message, message], text =>
        {
            Assert.Contains("The reason", text);
            Assert.DoesNotContain(API_KEY, text);
        });
    }

    /// <summary>
    /// Tests that temporary errors are retried, but only as often as configured.
    /// </summary>
    [Fact]
    public async Task GetLatestAsync_Should_Retry_When_ErrorIsTemporary()
    {
        // Act & Assert 1: the retry works
        _network.Returns(
            (HttpStatusCode.ServiceUnavailable, "{}"),
            (HttpStatusCode.OK, """{ "articles": [{ "title": "Title", "url": "https://example.com/1" }] }"""));
        Assert.Single(await CreateSut().GetLatestAsync(_query));
        Assert.Equal(2, _network.Requests.Count);

        // Act & Assert 2: all attempts fail
        _network.Requests.Clear();
        _network.Returns((HttpStatusCode.TooManyRequests, "{}"));
        HttpRequestException exception = await Assert.ThrowsAsync<HttpRequestException>(() => CreateSut().GetLatestAsync(_query));
        Assert.Equal(HttpStatusCode.TooManyRequests, exception.StatusCode);
        Assert.Equal(3, _network.Requests.Count);
    }

    /// <summary>
    /// Tests that an invalid response is an error and does not look like a search without results. Without any articles, the
    /// list is empty.
    /// </summary>
    [Fact]
    public async Task GetLatestAsync_Should_Throw_When_ResponseIsInvalid()
    {
        _network.Returns((HttpStatusCode.OK, "<html>Login</html>"), (HttpStatusCode.OK, """{ "status": "ok" }"""));

        await Assert.ThrowsAsync<JsonException>(() => CreateSut().GetLatestAsync(_query));
        Assert.Empty(await CreateSut().GetLatestAsync(_query));
    }

    /// <summary>
    /// Tests that no request is sent for a query that NewsAPI cannot answer.
    /// </summary>
    [Fact]
    public async Task GetLatestAsync_Should_NotSendRequest_When_QueryIsNotSupported()
    {
        // Arrange
        INewsArticleProvider sut = CreateSut();
        NewsArticleQueryDto query = new() { Languages = ["de"] };

        // Act & Assert
        Assert.Equal(NewsQuerySupport.Supported, sut.GetSupport(_query));
        Assert.Equal(NewsQuerySupport.KeywordRequired, sut.GetSupport(query));
        await Assert.ThrowsAsync<ArgumentException>(() => sut.GetLatestAsync(query));
        Assert.Empty(_network.Requests);
    }
}
