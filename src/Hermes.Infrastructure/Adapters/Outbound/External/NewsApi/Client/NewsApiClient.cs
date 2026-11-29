using System.Text.Json;
using Hermes.Application.DTOs.NewsArticle;
using Hermes.Application.Options.External;
using Hermes.Application.Ports.Outbound.External;
using Hermes.Infrastructure.Adapters.Outbound.External.NewsApi.Builders;
using Hermes.Infrastructure.Adapters.Outbound.External.NewsApi.DTOs;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Hermes.Infrastructure.Adapters.Outbound.External.NewsApi.Client;

/// <summary>
/// Fetches articles from NewsAPI.org. The API key is only sent in a header, as NewsAPI recommends, so it cannot end up in
/// logs together with the URL. Callers check the daily limit first
/// (<see cref="Hermes.Application.Ports.Outbound.Persistence.INewsApiUsageStore"/>).
/// </summary>
public sealed class NewsApiClient(
    HttpClient httpClient,
    IOptions<NewsApiOptions> options,
    ILogger<NewsApiClient> logger) : INewsArticleProvider
{
    /// <inheritdoc />
    public NewsQuerySupport GetSupport(NewsArticleQueryDto query) => NewsApiUrlBuilder.Build(query).Support;

    /// <inheritdoc />
    /// <exception cref="ArgumentException">NewsAPI does not support the query.</exception>
    /// <exception cref="HttpRequestException">NewsAPI could not be reached or returned an error.</exception>
    /// <exception cref="JsonException">NewsAPI returned an invalid response.</exception>
    public async Task<IReadOnlyList<NewsArticle>> GetLatestAsync(NewsArticleQueryDto query, CancellationToken cancellationToken = default)
    {
        string url = NewsApiUrlBuilder.Build(query).Url
            ?? throw new ArgumentException("NewsAPI does not support this query.", nameof(query));

        using HttpRequestMessage request = new(HttpMethod.Get, url);
        request.Headers.Add("User-Agent", "Hermes-News-App/1.0");
        request.Headers.Add("X-Api-Key", options.Value.Key?.Trim());

        using HttpResponseMessage response = await httpClient.SendAsync(request, cancellationToken).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
        {
            string errorBody = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            logger.LogError(
                "NewsAPI returned status {StatusCode} ({ReasonPhrase}). Request: {Url}, Body: {ErrorBody}",
                (int)response.StatusCode,
                response.ReasonPhrase,
                url,
                errorBody);

            throw new HttpRequestException(
                $"NewsAPI returned status {(int)response.StatusCode} ({response.ReasonPhrase}): {errorBody}",
                null,
                response.StatusCode);
        }

        await using Stream stream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        NewsApiResponseDto? content = await JsonSerializer
            .DeserializeAsync<NewsApiResponseDto>(stream, cancellationToken: cancellationToken)
            .ConfigureAwait(false);

        List<NewsArticle> articles = [];
        foreach (NewsApiArticleDto article in content?.Articles ?? [])
        {
            // Links like "javascript:" could run code, and images loaded without encryption could be read or replaced by others.
            string? link = ToUrl(article.Url, Uri.UriSchemeHttps, Uri.UriSchemeHttp);
            if (link is null || string.IsNullOrWhiteSpace(article.Title))
                continue;

            articles.Add(new NewsArticle(
                ArticleId: link,
                Link: link,
                Title: article.Title,
                Description: article.Description,
                Category: article.Source?.Name is { } source ? [source] : null,
                ImageUrl: ToUrl(article.UrlToImage, Uri.UriSchemeHttps)));
        }

        return articles;
    }

    /// <summary>
    /// Returns the URL if it is complete and has one of the schemes, otherwise null. Special characters are escaped, so
    /// browsers and mail programs cannot read it differently.
    /// </summary>
    private static string? ToUrl(string? text, params string[] allowedSchemes) =>
        Uri.TryCreate(text, UriKind.Absolute, out Uri? url) && allowedSchemes.Contains(url.Scheme) ? url.AbsoluteUri : null;
}
