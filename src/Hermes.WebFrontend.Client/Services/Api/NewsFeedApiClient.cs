using Hermes.WebFrontend.Client.ApiModels;

namespace Hermes.WebFrontend.Client.Services.Api;

/// <summary>
/// Sends requests to the API for the live search.
/// </summary>
public sealed class NewsFeedApiClient(HermesApiClient api) : INewsFeedApiClient
{
    /// <inheritdoc />
    public Task<ApiResult<IReadOnlyList<NewsArticleDto>>> GetPreviewArticlesAsync(
        NewsPreviewRequestDto request,
        CancellationToken cancellationToken = default) =>
        api.SendAsync<IReadOnlyList<NewsArticleDto>>(HttpMethod.Post, "news/preview", request, cancellationToken);
}
