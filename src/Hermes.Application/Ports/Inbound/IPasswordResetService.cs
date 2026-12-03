using FluentResults;
using Hermes.Domain.ValueObjects;

namespace Hermes.Application.Ports.Inbound;

/// <summary>
/// "Forgot password": sends a link for a new password and sets the new password.
/// </summary>
public interface IPasswordResetService
{
    /// <summary>
    /// Queues the mail if an account has this address. The result is the same either way, so nobody learns which addresses
    /// have an account.
    /// </summary>
    /// <param name="email">The address that the user entered.</param>
    /// <param name="cancellationToken">A token to observe while waiting for the async operation to complete.</param>
    Task RequestAsync(Email email, CancellationToken cancellationToken = default);

    /// <summary>
    /// Sets the new password if the secret from the link is right and not expired. This ends all sessions of the user, and
    /// the address counts as verified, because the user could read the mail.
    /// </summary>
    /// <param name="userId">The user from the link.</param>
    /// <param name="token">The secret from the link.</param>
    /// <param name="newPassword">The new password.</param>
    /// <param name="cancellationToken">A token to observe while waiting for the async operation to complete.</param>
    /// <returns>Success, or an <see cref="Errors.InvalidPasswordResetLinkError"/>.</returns>
    Task<Result> ResetAsync(UserId userId, string token, string newPassword, CancellationToken cancellationToken = default);
}
