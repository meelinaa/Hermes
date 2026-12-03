using FluentResults;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Options;

using Hermes.Api.Constants;
using Hermes.Api.Http;
using Hermes.Application.DTOs.NewsletterSubscription;
using Hermes.Application.Options.Common;
using Hermes.Application.Ports.Inbound;
using Hermes.Domain.ValueObjects;

namespace Hermes.Api.Controllers.Newsletter;

/// <summary>
/// Shows what a newsletter has sent and what it would send now.
/// </summary>
[Authorize]
[ApiController]
[Route("api/v1/users")]
public class NewsletterActivityController(
    INewsletterActivityService activity,
    IOptions<PaginationOptions> paginationOptions) : ControllerBase
{
    /// <summary>
    /// Returns the deliveries of a newsletter, the latest planned time first. They are kept for 90 days.
    /// </summary>
    /// <param name="userId">The owner in the URL. It must match the signed-in user.</param>
    /// <param name="newsId">The newsletter.</param>
    /// <param name="page">The page, starting with 1.</param>
    /// <param name="pageSize">The most deliveries on one page. Larger values are reduced to the largest allowed one.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>One page of deliveries, 400 for an invalid page, or 404 if the user has no such newsletter.</returns>
    [Authorize(Policy = HermesAuthorizationPolicyConstants.OWN_USER_ROUTE_USER_ID)]
    [HttpGet("{userId:int}/newsletter-subscriptions/{newsId:int}/deliveries")]
    [ProducesResponseType<PagedNewsletterDeliveryListResponseDto>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound, Description = "The user has no such subscription.")]
    public async Task<ActionResult<PagedNewsletterDeliveryListResponseDto>> GetDeliveries(
        int userId,
        int newsId,
        [FromQuery] int page = 1,
        [FromQuery] int? pageSize = null,
        CancellationToken cancellationToken = default)
    {
        PaginationOptions options = paginationOptions.Value;
        int size = pageSize ?? options.DefaultPageSize;
        if (size < 1)
            ModelState.AddModelError(nameof(pageSize), "Page size must be at least 1.");
        if (page < 1)
            ModelState.AddModelError(nameof(page), "Page must be at least 1.");
        if (!ModelState.IsValid)
            return ValidationProblem(ModelState);

        Result<PagedNewsletterDeliveryListResponseDto> result = await activity.GetDeliveriesAsync(
            new UserId(userId), new NewsletterId(newsId), page, Math.Min(size, options.MaxPageSize), cancellationToken);
        return result.IsSuccess ? Ok(result.Value) : this.ToProblemResult(result.Errors.First());
    }

    /// <summary>
    /// Returns what the newsletter would contain if it were sent now: the same articles, chosen in the same way. If there are
    /// none, no mail would be sent. It counts as a live search, so it has the same limits as <c>POST /api/v1/news/preview</c>.
    /// </summary>
    /// <param name="userId">The owner in the URL. It must match the signed-in user.</param>
    /// <param name="newsId">The newsletter.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>
    /// The preview, or one of these problems: 400 if the news API cannot answer the filters of the newsletter, 404 if the user
    /// has no such newsletter, 429 with a <c>Retry-After</c> header if the daily limit is reached, or 503 if the news API does
    /// not work.
    /// </returns>
    [Authorize(Policy = HermesAuthorizationPolicyConstants.OWN_USER_ROUTE_USER_ID)]
    [EnableRateLimiting("NewsPreviewPolicy")]
    [HttpGet("{userId:int}/newsletter-subscriptions/{newsId:int}/preview")]
    [ProducesResponseType<NewsletterPreviewResponseDto>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound, Description = "The user has no such subscription.")]
    [ProducesResponseType(StatusCodes.Status503ServiceUnavailable, Description = "The news API does not work, or its key is missing.")]
    public async Task<ActionResult<NewsletterPreviewResponseDto>> GetPreview(int userId, int newsId, CancellationToken cancellationToken)
    {
        Result<NewsletterPreviewResponseDto> result = await activity.GetPreviewAsync(new UserId(userId), new NewsletterId(newsId), cancellationToken);
        return result.IsSuccess ? Ok(result.Value) : this.ToProblemResult(result.Errors.First());
    }
}
