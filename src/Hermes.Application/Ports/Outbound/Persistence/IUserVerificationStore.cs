using Hermes.Domain.Enums;
using Hermes.Domain.Services;
using Hermes.Domain.ValueObjects;

namespace Hermes.Application.Ports.Outbound.Persistence;

/// <summary>
/// Outbound port for email verification codes, links for a new password, their completion state, and the limits for
/// these mails.
/// </summary>
public interface IUserVerificationStore
{
    /// <summary>
    /// Stores a new verification code and records its mail. Must be called right before sending. Succeeds only if
    /// the user still has the address (otherwise a code sent to the old address could confirm a new one)
    /// and <see cref="VerificationMailLimit"/> allows another mail. Parallel calls cannot exceed the limit.
    /// </summary>
    /// <param name="userId">The unique identifier of the user to challenge.</param>
    /// <param name="recipient">The address the code is sent to.</param>
    /// <param name="verificationCode">The generated verification code.</param>
    /// <param name="expiresAtUtc">The UTC expiration timestamp for the challenge.</param>
    /// <param name="nowUtc">The current time (UTC).</param>
    /// <param name="cancellationToken">A token to observe while waiting for the async operation to complete.</param>
    /// <returns>Whether the mail may be sent. If not, nothing was stored.</returns>
    ValueTask<VerificationMailReservation> TryReserveVerificationMailAsync(
        UserId userId,
        Email recipient,
        string verificationCode,
        DateTime expiresAtUtc,
        DateTime nowUtc,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Removes the record of a mail that could not be sent, so it does not count towards the limit.
    /// </summary>
    /// <param name="mailId">The recorded mail (see <see cref="VerificationMailReservation.MailId"/>).</param>
    /// <param name="cancellationToken">A token to observe while waiting for the async operation to complete.</param>
    ValueTask ReleaseVerificationMailAsync(long mailId, CancellationToken cancellationToken = default);

    /// <summary>
    /// Returns how long to wait until another verification mail may be sent. This is only early feedback for the user;
    /// <see cref="TryReserveVerificationMailAsync"/> is what enforces the limit.
    /// </summary>
    /// <param name="userId">The user requesting the mail.</param>
    /// <param name="recipient">The address the mail would be sent to.</param>
    /// <param name="nowUtc">The current time (UTC).</param>
    /// <param name="cancellationToken">A token to observe while waiting for the async operation to complete.</param>
    /// <param name="kind">What the mail is for. Each kind has its own limits.</param>
    /// <returns>The remaining wait time, or <see langword="null"/> if a mail may be sent now.</returns>
    ValueTask<TimeSpan?> GetVerificationMailWaitTimeAsync(
        UserId userId,
        Email recipient,
        DateTime nowUtc,
        CancellationToken cancellationToken = default,
        VerificationMailKind kind = VerificationMailKind.EmailVerification);

    /// <summary>
    /// Stores the hash of a new link for a new password and records its mail, like
    /// <see cref="TryReserveVerificationMailAsync"/>, but with the limits of <see cref="VerificationMailKind.PasswordReset"/>.
    /// The new link replaces older ones.
    /// </summary>
    /// <param name="userId">The user who gets the link.</param>
    /// <param name="recipient">The address the link is sent to.</param>
    /// <param name="tokenHash">The hash of the secret in the link.</param>
    /// <param name="expiresAtUtc">Until when the link works (UTC).</param>
    /// <param name="nowUtc">The current time (UTC).</param>
    /// <param name="cancellationToken">A token to observe while waiting for the async operation to complete.</param>
    /// <returns>Whether the mail may be sent. If not, nothing was stored.</returns>
    ValueTask<VerificationMailReservation> TryReservePasswordResetMailAsync(
        UserId userId,
        Email recipient,
        string tokenHash,
        DateTime expiresAtUtc,
        DateTime nowUtc,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Sets the new password, but only while the checked link is still the latest one and has not expired. This increases
    /// the password version, so all sessions end, discards the link and a pending verification code, and marks the address
    /// as verified. Two requests with the same link cannot both succeed.
    /// </summary>
    /// <param name="userId">The user.</param>
    /// <param name="checkedTokenHash">The stored hash that the secret from the link was compared with.</param>
    /// <param name="passwordHash">The BCrypt hash of the new password.</param>
    /// <param name="nowUtc">The current time (UTC).</param>
    /// <param name="cancellationToken">A token to observe while waiting for the async operation to complete.</param>
    /// <returns><see langword="true"/> if the password was set.</returns>
    ValueTask<bool> TryCompletePasswordResetAsync(
        UserId userId,
        string checkedTokenHash,
        string passwordHash,
        DateTime nowUtc,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Deletes the records of all verification mails sent at or before the given time.
    /// </summary>
    /// <param name="cutoffUtc">The cutoff time (UTC).</param>
    /// <param name="cancellationToken">A token to observe while waiting for the async operation to complete.</param>
    /// <returns>The number of deleted records.</returns>
    ValueTask<int> DeleteVerificationMailsUpToAsync(DateTime cutoffUtc, CancellationToken cancellationToken = default);

    /// <summary>
    /// Marks the user's email address as verified and discards the code, but only while the checked code is still the current one.
    /// Changing the address discards the code, so an address that is changed in parallel can never end up verified.
    /// </summary>
    /// <param name="userId">The unique identifier of the user.</param>
    /// <param name="checkedVerificationCode">The stored code (exactly as persisted) that the user's input was compared with.</param>
    /// <param name="cancellationToken">A token to observe while waiting for the async operation to complete.</param>
    /// <returns><see langword="true"/> if the address is now verified; <see langword="false"/> if the code was replaced or discarded meanwhile.</returns>
    ValueTask<bool> TryCompleteUserEmailVerificationAsync(
        UserId userId,
        string checkedVerificationCode,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Atomically consumes one attempt against the currently issued verification code.
    /// Must be called <b>before</b> comparing the code, so parallel guesses cannot exceed the limit.
    /// </summary>
    /// <param name="userId">The user whose verification code is being checked.</param>
    /// <param name="maxAttempts">The maximum number of attempts per issued code.</param>
    /// <param name="cancellationToken">A token to observe while waiting for the async operation to complete.</param>
    /// <returns><see langword="true"/> if an attempt was granted; <see langword="false"/> if no code is issued or the limit is reached.</returns>
    ValueTask<bool> TryConsumeVerificationAttemptAsync(UserId userId, int maxAttempts, CancellationToken cancellationToken = default);
}
