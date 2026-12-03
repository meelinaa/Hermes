using FluentResults;
using Hermes.Application.DTOs.NewsletterSubscription;
using Hermes.Domain.ValueObjects;

namespace Hermes.Application.Ports.Inbound;

/// <summary>
/// Shows what a newsletter has sent and what it would send now.
/// </summary>
public interface INewsletterActivityService
{
    /// <summary>
    /// Returns the deliveries of a newsletter of this user, newest first. They are kept for 90 days.
    /// </summary>
    /// <param name="userId">The owner.</param>
    /// <param name="newsId">The newsletter.</param>
    /// <param name="page">The page, starting with 1.</param>
    /// <param name="pageSize">The most deliveries on one page.</param>
    /// <param name="cancellationToken">A cancellation token.</param>
    /// <returns>The page, or a <c>SubscriptionNotFoundError</c> if the user has no such newsletter.</returns>
    Task<Result<PagedNewsletterDeliveryListResponseDto>> GetDeliveriesAsync(
        UserId userId,
        NewsletterId newsId,
        int page,
        int pageSize,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Returns what the newsletter would contain if it were sent now. This counts as a live search for the daily limits of
    /// the news API.
    /// </summary>
    /// <param name="userId">The owner.</param>
    /// <param name="newsId">The newsletter.</param>
    /// <param name="cancellationToken">A cancellation token.</param>
    /// <returns>
    /// The preview, a <c>SubscriptionNotFoundError</c> if the user has no such newsletter, or the errors of a live search.
    /// </returns>
    Task<Result<NewsletterPreviewResponseDto>> GetPreviewAsync(
        UserId userId,
        NewsletterId newsId,
        CancellationToken cancellationToken = default);
}
