namespace Hermes.Application.Ports.Inbound.Newsletter;

/// <summary>
/// Inbound port for the newsletters of a user: creating, changing, pausing, and deleting them.
/// </summary>
public interface INewsletterSubscriptionService
{
    Task<Result<NewsletterId>> SetNewsAsync(NewsletterSubscription news, CancellationToken cancellationToken = default);

    /// <summary>
    /// Replaces the filters and the schedule of a subscription, and its state if the request contains one. Plans its next
    /// newsletter if necessary. Parallel changes run one after another, so none of them gets lost.
    /// </summary>
    /// <returns>
    /// Success, or an error if the subscription was not found or may not be active. Nothing is saved in this case.
    /// </returns>
    Task<Result> UpdateNewsAsync(
        UserId userId,
        NewsletterId id,
        UpdateNewsletterSubscriptionRequestDto request,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Turns a subscription on or off without changing anything else. Parallel changes run one after another.
    /// </summary>
    /// <returns>
    /// Success, or an error if the subscription was not found or may not be active. Nothing is saved in this case.
    /// </returns>
    Task<Result> SetNewsEnabledAsync(UserId userId, NewsletterId id, bool isEnabled, CancellationToken cancellationToken = default);

    /// <summary>
    /// Deletes a subscription.
    /// </summary>
    /// <returns>Success, or an error if the subscription was not found.</returns>
    Task<Result> DeleteNewsAsync(UserId userId, NewsletterId id, CancellationToken cancellationToken = default);

    Task<Result<NewsletterSubscription>> GetNewsByIdAsync(UserId userId, NewsletterId id, CancellationToken cancellationToken = default);

    Task<Result<NewsletterSubscriptionListResultDto>> GetNewsListAsync(NewsletterSubscriptionListQueryDto query, CancellationToken cancellationToken = default);

    Task<Result<int>> DeleteAllNewsByUserAsync(UserId userId, CancellationToken cancellationToken = default);
}
