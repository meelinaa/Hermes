using Hermes.Application.DTOs.NewsletterSubscription;
using Hermes.Domain.Entities;
using Hermes.Domain.ValueObjects;

namespace Hermes.Application.Ports.Outbound.Persistence;

/// <summary>
/// Outbound port for managing newsletter subscription persistence, retrieval, and pagination.
/// </summary>
public interface INewsletterSubscriptionStore
{
    /// <summary>
    /// Persists a new newsletter subscription unless its owner already has the maximum number of subscriptions.
    /// Counting and inserting are atomic per user, so parallel requests cannot exceed the limit.
    /// </summary>
    /// <param name="news">The newsletter subscription entity to persist.</param>
    /// <param name="maxSubscriptionsPerUser">The maximum number of subscriptions the owner may have, including this one.</param>
    /// <param name="cancellationToken">A token to observe while waiting for the async operation to complete.</param>
    /// <returns><see langword="true"/> if the subscription was stored; <see langword="false"/> if the limit is reached.</returns>
    ValueTask<bool> TrySetNewsAsync(NewsletterSubscription news, int maxSubscriptionsPerUser, CancellationToken cancellationToken = default);

    /// <summary>
    /// Changes a newsletter subscription. Others cannot change it at the same time, so no change gets lost, e.g. when the
    /// user unsubscribes or the worker plans the next newsletter (L7).
    /// </summary>
    /// <param name="userId">The owner user ID.</param>
    /// <param name="id">The newsletter subscription ID.</param>
    /// <param name="change">Changes the latest version. Nothing is saved if it returns <see langword="false"/>.</param>
    /// <param name="cancellationToken">A token to observe while waiting for the async operation to complete.</param>
    /// <returns>
    /// <see langword="false"/> if the subscription does not exist or belongs to another user;
    /// otherwise <see langword="true"/>, even if nothing was saved.
    /// </returns>
    ValueTask<bool> TryChangeNewsAsync(
        UserId userId,
        NewsletterId id,
        Func<NewsletterSubscription, ValueTask<bool>> change,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Pauses a newsletter subscription without touching its other fields, so a parallel slot update by the worker is not overwritten.
    /// </summary>
    /// <param name="userId">The owner user ID.</param>
    /// <param name="id">The newsletter subscription ID.</param>
    /// <param name="cancellationToken">A token to observe while waiting for the async operation to complete.</param>
    /// <returns>
    /// <see langword="true"/> if the subscription was active and is now paused;
    /// <see langword="false"/> if it was already paused, does not exist, or belongs to another user.
    /// </returns>
    ValueTask<bool> TryDisableNewsAsync(UserId userId, NewsletterId id, CancellationToken cancellationToken = default);

    /// <summary>
    /// Deletes a newsletter subscription.
    /// </summary>
    /// <param name="userId">The owner user ID.</param>
    /// <param name="id">The newsletter subscription ID.</param>
    /// <param name="cancellationToken">A token to observe while waiting for the async operation to complete.</param>
    /// <returns><see langword="false"/> if the subscription does not exist or belongs to another user.</returns>
    ValueTask<bool> TryDeleteNewsAsync(UserId userId, NewsletterId id, CancellationToken cancellationToken = default);

    /// <summary>
    /// Retrieves a paged list of newsletter subscriptions matching the query parameters.
    /// </summary>
    /// <param name="query">The query and pagination parameters.</param>
    /// <param name="cancellationToken">A token to observe while waiting for the async operation to complete.</param>
    /// <returns>A DTO containing items and pagination metadata.</returns>
    ValueTask<NewsletterSubscriptionListResultDto> GetNewsListAsync(NewsletterSubscriptionListQueryDto query, CancellationToken cancellationToken = default);

    /// <summary>
    /// Retrieves a newsletter subscription by ID for a specific user.
    /// </summary>
    /// <param name="userId">The owner user ID.</param>
    /// <param name="id">The newsletter subscription ID.</param>
    /// <param name="cancellationToken">A token to observe while waiting for the async operation to complete.</param>
    /// <returns>The newsletter subscription or null if not found.</returns>
    ValueTask<NewsletterSubscription?> GetNewsByIdAsync(UserId userId, NewsletterId id, CancellationToken cancellationToken = default);

    /// <summary>
    /// Deletes all newsletter subscriptions belonging to a specified user.
    /// </summary>
    /// <param name="userId">The owner user ID.</param>
    /// <param name="cancellationToken">A token to observe while waiting for the async operation to complete.</param>
    /// <returns>The count of deleted subscriptions.</returns>
    ValueTask<int> DeleteAllNewsByUserAsync(UserId userId, CancellationToken cancellationToken = default);
}
