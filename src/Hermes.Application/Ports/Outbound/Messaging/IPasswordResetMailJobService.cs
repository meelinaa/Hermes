using Hermes.Domain.ValueObjects;

namespace Hermes.Application.Ports.Outbound.Messaging;

/// <summary>
/// Queues the mail with a link for a new password. The worker creates the link, so it is never stored in the queue.
/// </summary>
public interface IPasswordResetMailJobService
{
    /// <summary>
    /// Queues the mail for a user, or a job that does nothing if there is no such user. Both take the same time, so the
    /// answer does not show whether an account exists.
    /// </summary>
    /// <param name="userId">The user, or <see langword="null"/> if there is no account with the address.</param>
    /// <returns>The id of the job.</returns>
    string? EnqueueSendPasswordResetMail(UserId? userId);
}
