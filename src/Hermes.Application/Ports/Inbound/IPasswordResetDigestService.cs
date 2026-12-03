using FluentResults;
using Hermes.Domain.ValueObjects;

namespace Hermes.Application.Ports.Inbound;

/// <summary>
/// Runs in the worker: creates the link for a new password and sends it.
/// </summary>
public interface IPasswordResetDigestService
{
    /// <summary>
    /// Sends a new link, unless the user no longer exists or the limit for these mails is reached.
    /// </summary>
    /// <param name="userId">The user.</param>
    /// <param name="cancellationToken">A token to observe while waiting for the async operation to complete.</param>
    /// <returns>Whether a mail was sent.</returns>
    Task<Result<bool>> SendAsync(UserId userId, CancellationToken cancellationToken = default);
}
