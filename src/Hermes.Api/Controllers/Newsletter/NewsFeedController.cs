using FluentResults;
using Hermes.Api.Http;
using Hermes.Application.DTOs.NewsArticle;
using Hermes.Application.Ports.Inbound;
using Hermes.Domain.ValueObjects;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace Hermes.Api.Controllers.Newsletter;

/// <summary>
/// Exposes endpoints for real-time news feed queries and previewing newsletter digest articles.
/// </summary>
[Authorize]
[ApiController]
[Route("api/v1/news")]
public class NewsFeedController(IArticleFetchingService articleFetchingService) : ControllerBase
{
    /// <summary>
    /// Fetches live news articles matching the supplied search criteria for real-time feed exploration.
    /// </summary>
    /// <param name="request">The news preview filter criteria.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>
    /// A list of matching news articles, which may be empty, or one of these problems:
    /// 400 Bad Request if the news API cannot answer the search, e.g. because it needs a keyword,
    /// 429 Too Many Requests with a <c>Retry-After</c> header if the daily limit of the user or of all users is reached, or
    /// 503 Service Unavailable if the news API does not work or its key is missing.
    /// </returns>
    [HttpPost("preview")]
    [EnableRateLimiting("NewsPreviewPolicy")]
    [ProducesResponseType<IReadOnlyList<NewsArticle>>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status503ServiceUnavailable, Description = "The news API does not work, or its key is missing.")]
    public async Task<ActionResult<IReadOnlyList<NewsArticle>>> GetNewsPreview(
        [FromBody] NewsPreviewRequestDto request,
        CancellationToken cancellationToken = default)
    {
        if (!this.TryGetCurrentUserId(out int userId))
            return this.UnauthorizedProblem("Missing user identity.");

        Result<IReadOnlyList<NewsArticle>> result = await articleFetchingService
            .FetchPreviewArticlesAsync(new UserId(userId), request, cancellationToken);

        return result.IsSuccess ? Ok(result.Value) : this.ToProblemResult(result.Errors.First());
    }
}
