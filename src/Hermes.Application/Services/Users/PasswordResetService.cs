using System.Security.Cryptography;
using System.Text;
using FluentResults;

using Hermes.Application.DTOs.User;
using Hermes.Application.Errors;
using Hermes.Application.Ports.Inbound;
using Hermes.Application.Ports.Outbound.Messaging;
using Hermes.Application.Ports.Outbound.Persistence;
using Hermes.Application.Ports.Outbound.Security;
using Hermes.Domain.Entities;
using Hermes.Domain.ValueObjects;

namespace Hermes.Application.Services.Users;

/// <summary>
/// "Forgot password" in the API. The worker creates and sends the link (see <see cref="PasswordResetDigestService"/>).
/// </summary>
public sealed class PasswordResetService(
    IUserStore users,
    IUserVerificationStore verification,
    IPasswordResetMailJobService mailJobs,
    IPasswordResetTokenHasher tokenHasher,
    IPasswordHasher passwordHasher,
    TimeProvider timeProvider) : IPasswordResetService
{
    /// <inheritdoc />
    public async Task RequestAsync(Email email, CancellationToken cancellationToken = default)
    {
        UserScopeDto? user = await users.GetUserByEmailAsync(email.Value, cancellationToken);

        // Without an account, a job that does nothing is queued. Both take the same time, and the limits apply in the worker,
        // so the answer never shows whether the address has an account.
        mailJobs.EnqueueSendPasswordResetMail(user is null ? null : new UserId(user.UserId));
    }

    /// <inheritdoc />
    public async Task<Result> ResetAsync(UserId userId, string token, string newPassword, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(token);
        ArgumentNullException.ThrowIfNull(newPassword);

        User? user = await users.GetUserEntityByIdAsync(userId, cancellationToken);
        DateTime nowUtc = timeProvider.GetUtcNow().UtcDateTime;
        if (user?.PasswordResetTokenHash is not { } storedHash
            || user.PasswordResetExpiresAtUtc is not { } expiresAtUtc
            || expiresAtUtc <= nowUtc
            || !CryptographicOperations.FixedTimeEquals(
                Encoding.ASCII.GetBytes(tokenHasher.Hash(userId, token)), Encoding.ASCII.GetBytes(storedHash)))
        {
            return Result.Fail(new InvalidPasswordResetLinkError());
        }

        // Only succeeds while this link is still the latest one, so the same link cannot be used twice.
        string passwordHash = passwordHasher.HashPassword(newPassword);
        return await verification.TryCompletePasswordResetAsync(userId, storedHash, passwordHash, nowUtc, cancellationToken)
            ? Result.Ok()
            : Result.Fail(new InvalidPasswordResetLinkError());
    }
}
