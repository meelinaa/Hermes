using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using FluentResults;
using Hermes.Application.Errors;
using Hermes.Application.Ports.Inbound;
using Hermes.Domain.Entities;
using Hermes.Domain.ValueObjects;
using Hermes.Application.Ports.Outbound.Persistence;
using Hermes.Application.Ports.Outbound.Messaging;
using Hermes.Application.Ports.Outbound.Security;

namespace Hermes.Application.Services.Users;

/// <summary>
/// Service implementation for managing two-factor email verification challenges and validating verification OTP codes.
/// Follows ISP by depending on segregated <see cref="IUserAuthStore"/> and <see cref="IUserVerificationStore"/> ports.
/// </summary>
public sealed class UserVerificationService(
    IUserAuthStore authStore,
    IUserVerificationStore verificationStore,
    IVerificationMailJobService verificationMailJobTrigger,
    IVerificationCodeHasher codeHasher,
    TimeProvider timeProvider) : IUserVerificationService
{
    /// <summary>
    /// Enqueues a background job to send a verification email with a numeric challenge code to the specified address.
    /// </summary>
    /// <param name="email">The user email address to verify.</param>
    /// <param name="cancellationToken">A token to observe while waiting for the async operation to complete.</param>
    /// <returns>A <see cref="Result"/> indicating success or a domain error.</returns>
    public async Task<Result> SendVerificationMailAsync(string email, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(email))
            return Result.Fail(new ValidationError("Email cannot be null or whitespace."));

        Email normalized;
        try
        {
            normalized = Email.Parse(email);
        }
        catch (Exception ex)
        {
            return Result.Fail(new ValidationError(ex.Message));
        }

        User? user = await authStore.GetUserEntityForAuthenticationByEmailAsync(normalized.Value, cancellationToken).ConfigureAwait(false);
        if (user is null)
            return Result.Fail(new UserNotFoundError(normalized.Value, isEmail: true));
        if (user.IsEmailVerified)
            return Result.Fail(new EmailAlreadyVerifiedError());

        // Tells the user right away that no mail will be sent. The worker enforces the limit.
        TimeSpan? waitTime = await verificationStore
            .GetVerificationMailWaitTimeAsync(user.Id, user.Email, timeProvider.GetUtcNow().UtcDateTime, cancellationToken)
            .ConfigureAwait(false);
        if (waitTime is { } retryAfter)
            return Result.Fail(new VerificationMailLimitReachedError(retryAfter));

        verificationMailJobTrigger.EnqueueSendVerificationMail(user.Id);
        return Result.Ok();
    }

    /// <summary>
    /// Validates a user-supplied 6-digit verification code against the stored challenge, ensuring code equality and non-expiration.
    /// </summary>
    /// <param name="userId">The unique identifier of the user completing verification.</param>
    /// <param name="code">The 6-digit integer verification code.</param>
    /// <param name="cancellationToken">A token to observe while waiting for the async operation to complete.</param>
    /// <returns>A <see cref="Result"/> indicating success or a domain error.</returns>
    public async Task<Result> CheckVerificationCodeAsync(UserId userId, int code, CancellationToken cancellationToken = default)
    {
        if (userId.Value <= 0)
            return Result.Fail(new ValidationError("User id must be positive."));
        if (code is < 0 or > 999_999)
            return Result.Fail(new ValidationError("Verification code must be a six-digit value."));

        User? user = await authStore.GetUserEntityForAuthenticationByIdAsync(userId, cancellationToken).ConfigureAwait(false);
        if (user is null)
            return Result.Fail(new UserNotFoundError(userId.Value));

        string? stored = user.TwoFactorCode;
        DateTime? expiry = user.TwoFactorExpiry;
        if (string.IsNullOrWhiteSpace(stored) || !expiry.HasValue)
            return Result.Fail(new VerificationCodeMismatchError());

        DateTime expiresUtc = expiry.Value.Kind == DateTimeKind.Unspecified
            ? DateTime.SpecifyKind(expiry.Value, DateTimeKind.Utc)
            : expiry.Value.ToUniversalTime();

        if (timeProvider.GetUtcNow().UtcDateTime >= expiresUtc)
            return Result.Fail(new VerificationCodeMismatchError("Verification code has expired."));

        // Brute-force protection: consume the attempt atomically before comparing, so even parallel guesses
        // get at most User.MAX_VERIFICATION_ATTEMPTS tries per issued code (10^6 possible codes).
        bool attemptGranted = await verificationStore
            .TryConsumeVerificationAttemptAsync(userId, User.MAX_VERIFICATION_ATTEMPTS, cancellationToken)
            .ConfigureAwait(false);
        if (!attemptGranted)
            return Result.Fail(new VerificationCodeMismatchError("Too many failed attempts. Request a new verification code."));

        string hash = codeHasher.Hash(userId, code.ToString("D6", CultureInfo.InvariantCulture));
        if (!CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(stored), Encoding.UTF8.GetBytes(hash)))
            return Result.Fail(new VerificationCodeMismatchError());

        bool completed = await verificationStore
            .TryCompleteUserEmailVerificationAsync(userId, stored, cancellationToken)
            .ConfigureAwait(false);

        // False if the code was replaced or the address changed since it was loaded: the check above no longer applies.
        return completed ? Result.Ok() : Result.Fail(new VerificationCodeMismatchError());
    }
}
