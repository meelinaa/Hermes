using FluentResults;
using Hermes.Application.Ports.Inbound;
using Hermes.Domain.ValueObjects;

namespace Hermes.Application.Services.NotificationLogs;

/// <summary>
/// Application job service responsible for delegating background notification execution (digest sending & verification mail sending).
/// The background job system only notices exceptions, so failed results become a <see cref="PermanentJobFailureException"/>.
/// </summary>
public sealed class NotificationJobService(
    INewsletterDigestService newsletterDigestService,
    IVerificationDigestService verificationDigestService)
{
    /// <summary>
    /// Executes the sending of a news digest asynchronously for the specified user and news article.
    /// </summary>
    /// <param name="userId">The ID of the target user.</param>
    /// <param name="newsId">The ID of the target news article.</param>
    /// <param name="digestSlotStartUtc">The UTC timestamp of the digest slot.</param>
    /// <param name="cancellationToken">Cancellation token for async operations.</param>
    /// <returns>A task representing the asynchronous operation.</returns>
    /// <exception cref="PermanentJobFailureException">Sending failed, and a retry would fail as well.</exception>
    public async Task SendNewsDigestAsync(UserId userId, NewsletterId newsId, DateTime digestSlotStartUtc, CancellationToken cancellationToken = default)
        => ThrowIfFailed(await newsletterDigestService.SendAsync(userId, newsId, digestSlotStartUtc, cancellationToken).ConfigureAwait(false));

    /// <summary>
    /// Executes the sending of a user verification email asynchronously.
    /// </summary>
    /// <param name="userId">The ID of the user to verify.</param>
    /// <param name="cancellationToken">Cancellation token for async operations.</param>
    /// <returns>A task representing the asynchronous operation.</returns>
    /// <exception cref="PermanentJobFailureException">Sending failed, and a retry would fail as well.</exception>
    public async Task SendVerificationMailAsync(UserId userId, CancellationToken cancellationToken = default)
        => ThrowIfFailed(await verificationDigestService.SendAsync(userId, cancellationToken).ConfigureAwait(false));

    private static void ThrowIfFailed(Result<bool> result)
    {
        if (result.IsFailed)
            throw new PermanentJobFailureException(string.Join(" ", result.Errors.Select(error => error.Message)));
    }
}
