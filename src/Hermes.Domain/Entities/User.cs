using Hermes.Domain.Exceptions;
using System.Collections.Generic;
using Hermes.Domain.Events;
using Hermes.Domain.Services;
using Hermes.Domain.ValueObjects;

namespace Hermes.Domain.Entities;

public class User : AggregateRoot
{
    private readonly List<NewsletterSubscription> _newsletterSubscriptions = [];
    private readonly List<NotificationLog> _notificationLogs = [];
    private readonly List<RefreshToken> _refreshTokens = [];

    // Internal parameterless constructor for EF Core and Unit Tests
    internal User() { }

    private User(string name, Email email, string passwordHash)
    {
        Name = name;
        Email = email;
        PasswordHash = passwordHash;
        IsEmailVerified = false;

        AddDomainEvent(new UserRegisteredEvent(Id));
    }

    public static User Create(string name, Email email, string passwordHash)
    {
        if (string.IsNullOrWhiteSpace(name))
            throw new DomainValidationException("Name is required.");
        if (string.IsNullOrWhiteSpace(passwordHash))
            throw new DomainValidationException("PasswordHash is required.");

        return new User(name.Trim(), email, passwordHash);
    }

    public UserId Id { get; internal set; }
    public string Name { get; internal set; } = string.Empty;
    public Email Email { get; internal set; } = default!;
    public string PasswordHash { get; internal set; } = string.Empty;

    /// <summary>
    /// Increases with each new password. Everything that is based on an older password is not valid any more: sessions, and
    /// changes that have not been saved yet.
    /// </summary>
    public int PasswordVersion { get; internal set; }

    public bool IsEmailVerified { get; internal set; }
    public string? TwoFactorCode { get; internal set; }
    public DateTime? TwoFactorExpiry { get; internal set; }

    /// <summary>Maximum number of verification code attempts per issued code; afterwards a new code must be requested.</summary>
    public const int MAX_VERIFICATION_ATTEMPTS = 5;

    /// <summary>Number of verification attempts made against the currently issued code (reset when a new code is issued).</summary>
    public int VerificationFailedAttempts { get; internal set; }

    /// <summary>
    /// Hash of the secret in the latest link for a new password, or <see langword="null"/>. The secret itself is only in the
    /// mail. A new link, a new password, and a new address make older links invalid.
    /// </summary>
    public string? PasswordResetTokenHash { get; internal set; }

    /// <summary>Until when the latest link for a new password works (UTC).</summary>
    public DateTime? PasswordResetExpiresAtUtc { get; internal set; }

    /// <summary>
    /// The time zone of the user as an IANA name, e.g. "Europe/Berlin", or <see langword="null"/> for the one of the server.
    /// The send times of the newsletters and the dates in mails use it.
    /// </summary>
    public string? TimeZoneId { get; internal set; }

    /// <summary>
    /// The encrypted secret of the authenticator app, or <see langword="null"/> if signing in only needs the password. Only
    /// the API can decrypt it.
    /// </summary>
    public string? AuthenticatorSecret { get; internal set; }

    /// <summary>
    /// The encrypted secret of an authenticator app that is being set up. It replaces <see cref="AuthenticatorSecret"/> as
    /// soon as the user enters a correct code.
    /// </summary>
    public string? AuthenticatorPendingSecret { get; internal set; }

    /// <summary>The period of the last accepted code (see <see cref="Services.Totp"/>), so it cannot be used again.</summary>
    public long? AuthenticatorLastTimeStep { get; internal set; }

    /// <summary>Wrong codes in a row. Too many of them block signing in for a while.</summary>
    public int AuthenticatorFailedAttempts { get; internal set; }

    /// <summary>Until when signing in is blocked after too many wrong codes (UTC).</summary>
    public DateTime? AuthenticatorLockedUntilUtc { get; internal set; }

    /// <summary>The hashes of the unused recovery codes, separated by spaces.</summary>
    public string? AuthenticatorRecoveryCodes { get; internal set; }

    /// <summary>
    /// Increases with each change of the fields above. A change is only saved if nothing else changed them in the meantime,
    /// e.g. a second sign-in with the same code.
    /// </summary>
    public int AuthenticatorVersion { get; internal set; }

    public IReadOnlyList<NewsletterSubscription> NewsletterSubscriptions => _newsletterSubscriptions.AsReadOnly();
    public IReadOnlyList<NotificationLog> NotificationLogs => _notificationLogs.AsReadOnly();
    public IReadOnlyList<RefreshToken> RefreshTokens => _refreshTokens.AsReadOnly();

    /// <summary>
    /// Updates the user's display name, enforcing non-whitespace constraints.
    /// </summary>
    /// <param name="name">The new display name.</param>
    /// <exception cref="DomainValidationException">Thrown when <paramref name="name"/> is null or whitespace.</exception>
    public void Rename(string name)
    {
        if (string.IsNullOrWhiteSpace(name))
            throw new DomainValidationException("Name is required.");
        Name = name.Trim();
    }

    /// <summary>
    /// Updates the user's primary email address. If the address changed, the new one counts as unverified,
    /// a verification code issued for the old address is discarded, and a <see cref="UserEmailChangedEvent"/> is emitted.
    /// </summary>
    /// <param name="nextEmail">The new primary email value object.</param>
    /// <returns><see langword="true"/> if the address changed; <see langword="false"/> if it stayed the same.</returns>
    public bool ChangePrimaryEmail(Email nextEmail)
    {
        Email previous = Email;
        Email = nextEmail;
        if (string.Equals(previous.Value, nextEmail.Value, StringComparison.OrdinalIgnoreCase))
            return false;

        IsEmailVerified = false;
        // A code proves access to the address it was sent to, so it must never confirm a different one.
        TwoFactorCode = null;
        TwoFactorExpiry = null;
        VerificationFailedAttempts = 0;
        // The same applies to a link for a new password.
        PasswordResetTokenHash = null;
        PasswordResetExpiresAtUtc = null;
        AddDomainEvent(new UserEmailChangedEvent(Id));
        return true;
    }

    /// <summary>
    /// Sets the time zone of the user. The caller must plan the newsletters again, because their times now mean other moments.
    /// </summary>
    /// <param name="timeZoneId">A known IANA name, e.g. "Europe/Berlin".</param>
    /// <exception cref="DomainValidationException">Thrown when the system does not know the time zone.</exception>
    public void ChangeTimeZone(string timeZoneId)
    {
        if (!UserTimeZone.TryFind(timeZoneId, out _))
            throw new DomainValidationException($"Unknown time zone '{timeZoneId}'.");
        TimeZoneId = timeZoneId;
    }

    /// <summary>
    /// Replaces the BCrypt password hash when a user sets a new password. This ends all sessions (see
    /// <see cref="PasswordVersion"/>).
    /// </summary>
    /// <param name="bcryptHash">The newly computed BCrypt hash string.</param>
    /// <exception cref="DomainValidationException">Thrown when <paramref name="bcryptHash"/> is null or whitespace.</exception>
    public void ReplacePasswordHash(string bcryptHash)
    {
        if (string.IsNullOrWhiteSpace(bcryptHash))
            throw new DomainValidationException("Password hash cannot be empty.");
        PasswordHash = bcryptHash;
        PasswordVersion++;

        // A link for a new password must not replace this one.
        PasswordResetTokenHash = null;
        PasswordResetExpiresAtUtc = null;
    }
}
