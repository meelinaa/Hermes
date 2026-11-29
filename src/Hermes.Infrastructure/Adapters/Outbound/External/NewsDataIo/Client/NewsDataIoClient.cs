using System.Net.Http;
using System.Text.Json;
using System.Text.RegularExpressions;
using Hermes.Application.DTOs.NewsArticle;
using Hermes.Infrastructure.Adapters.Outbound.External.NewsDataIo.Builders;
using Hermes.Infrastructure.Adapters.Outbound.External.NewsDataIo.DTOs;
using Microsoft.Extensions.Logging;
using Hermes.Application.Ports.Outbound.External;

namespace Hermes.Infrastructure.Adapters.Outbound.External.NewsDataIo.Client;

/// <summary>
/// HTTP client adapter for retrieving latest news articles from external news APIs (NewsAPI.org &amp; NewsData.io)
/// with robust error handling, API key sanitization, and structured failure logging. Callers check the daily limit first
/// (<see cref="Hermes.Application.Ports.Outbound.Persistence.INewsApiUsageStore"/>).
/// </summary>
public sealed class NewsDataIoClient : INewsArticleProvider
{
    private static readonly Regex ApiKeyQueryRegex = new(@"([?&]apiKey=)[^&]+", RegexOptions.Compiled | RegexOptions.IgnoreCase);

    private readonly HttpClient _httpClient;
    private readonly ILogger<NewsDataIoClient> _logger;

    /// <summary>
    /// Initializes a new instance of the <see cref="NewsDataIoClient"/> class.
    /// </summary>
    /// <param name="httpClient">The HTTP client instance.</param>
    /// <param name="logger">The structured logger.</param>
    public NewsDataIoClient(
        HttpClient httpClient,
        ILogger<NewsDataIoClient> logger)
    {
        _httpClient = httpClient ?? throw new ArgumentNullException(nameof(httpClient));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
    }

    /// <summary>
    /// Fetches latest articles for the supplied query and maps the results into domain models.
    /// </summary>
    /// <param name="query">The news article query criteria.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A list of fetched news articles.</returns>
    /// <exception cref="HttpRequestException">Thrown when the external news provider returns a non-success HTTP status code.</exception>
    public async Task<IReadOnlyList<NewsArticle>> GetLatestAsync(NewsArticleQueryDto query, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(query);

        ApiUrlPartsDto urlParts = new()
        {
            ApiKey = query.ApiKey,
            Countries = query.Countries,
            Languages = query.Languages,
            Categories = query.Categories,
            Q = query.KeywordsQuery,
            Timezone = query.Timezone,
            Image = query.Image,
            RemoveDuplicate = query.RemoveDuplicate,
            Sort = query.Sort,
            ExcludeField = query.ExcludeField
        };

        string url = NewsDataIoUrlUtility.Build(urlParts);
        string sanitizedUrl = SanitizeUrl(url);

        using HttpRequestMessage requestMessage = new(HttpMethod.Get, url);
        requestMessage.Headers.Add("User-Agent", "Hermes-News-App/1.0");
        if (!string.IsNullOrWhiteSpace(query.ApiKey))
        {
            requestMessage.Headers.Add("X-Api-Key", query.ApiKey);
        }

        HttpResponseMessage response = await _httpClient.SendAsync(requestMessage, cancellationToken).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
        {
            string errorBody = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            _logger.LogError(
                "News provider API returned error status {StatusCode} ({ReasonPhrase}). Request: {SanitizedUrl}, Body: {ErrorBody}",
                (int)response.StatusCode,
                response.ReasonPhrase,
                sanitizedUrl,
                errorBody);

            throw new HttpRequestException(
                $"News provider API returned error status {(int)response.StatusCode} ({response.ReasonPhrase}): {errorBody}",
                null,
                response.StatusCode);
        }

        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        NewsDataIoDto? dto = await JsonSerializer.DeserializeAsync<NewsDataIoDto>(stream, cancellationToken: cancellationToken).ConfigureAwait(false);
        if (dto is null)
            return [];

        List<NewsArticle> articles = [];
        foreach (ResultsDto resultItem in dto.AllArticles)
        {
            string? link = resultItem.ResolvedLink;
            if (string.IsNullOrWhiteSpace(link) || string.IsNullOrWhiteSpace(resultItem.Title))
                continue;

            List<string>? categories = resultItem.Category;
            if ((categories is null || categories.Count == 0) && resultItem.Source?.Name != null)
            {
                categories = [resultItem.Source.Name];
            }

            articles.Add(new NewsArticle(
                resultItem.ArticleId ?? link,
                link,
                resultItem.Title,
                resultItem.Description,
                categories,
                resultItem.ResolvedImageUrl));
        }

        return articles;
    }

    /// <summary>
    /// Redacts sensitive API key credentials from URL strings before logging or exception generation.
    /// </summary>
    /// <param name="rawUrl">The raw URL potentially containing plain-text API key queries.</param>
    /// <returns>A sanitized URL string with the API key redacted.</returns>
    private static string SanitizeUrl(string rawUrl)
    {
        if (string.IsNullOrWhiteSpace(rawUrl))
            return string.Empty;

        return ApiKeyQueryRegex.Replace(rawUrl, "$1***");
    }
}
