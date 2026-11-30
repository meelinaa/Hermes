using FluentResults;
using Hermes.Application.DTOs.NewsletterSubscription;
using Hermes.Domain.Entities;
using Hermes.Domain.ValueObjects;

namespace Hermes.Application.Ports.Inbound;

public interface INewsletterSubscriptionService
{
    ValueTask<Result<NewsletterId>> SetNewsAsync(NewsletterSubscription news, CancellationToken cancellationToken = default);

    /// <summary>
    /// Changes a subscription and plans its next newsletter if necessary. Parallel changes run one after another, so none of
    /// them gets lost (L7).
    /// </summary>
    /// <returns>
    /// Success, or an error if the subscription was not found or may not be active. Nothing is saved in this case.
    /// </returns>
    ValueTask<Result> ChangeNewsAsync(
        UserId userId,
        NewsletterId id,
        Action<NewsletterSubscription> change,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Deletes a subscription.
    /// </summary>
    /// <returns>Success, or an error if the subscription was not found.</returns>
    ValueTask<Result> DeleteNewsAsync(UserId userId, NewsletterId id, CancellationToken cancellationToken = default);

    ValueTask<Result<NewsletterSubscription>> GetNewsByIdAsync(UserId userId, NewsletterId id, CancellationToken cancellationToken = default);


    ValueTask<Result<NewsletterSubscriptionListResultDto>> GetNewsListAsync(NewsletterSubscriptionListQueryDto query, CancellationToken cancellationToken = default);

    ValueTask<Result<int>> DeleteAllNewsByUserAsync(UserId userId, CancellationToken cancellationToken = default);
}
