using FluentResults;

namespace Hermes.Application.Errors;

/// <summary>
/// Base class for all domain and application errors represented as FluentResults error objects.
/// </summary>
public abstract class DomainError : Error
{
    /// <summary>
    /// Initializes a new instance of the <see cref="DomainError"/> class with the specified error message.
    /// </summary>
    /// <param name="message">The human-readable message describing the error.</param>
    protected DomainError(string message) : base(message)
    {
    }
}

/// <summary>
/// Error representing a collision when an email address is already registered in the system.
/// Maps to HTTP 409 Conflict with custom Problem Type (https://hermes.dev/problems/email-already-exists).
/// </summary>
public sealed class DuplicateEmailError : DomainError
{
    /// <summary>
    /// Initializes a new instance of the <see cref="DuplicateEmailError"/> class.
    /// </summary>
    /// <param name="email">The duplicate email address.</param>
    public DuplicateEmailError(string email)
        : base($"A user with email '{email}' already exists.")
    {
    }
}

/// <summary>
/// Error representing an authentication failure when the provided current password does not match the stored hash.
/// Maps to HTTP 400 Bad Request with custom Problem Type (https://hermes.dev/problems/wrong-current-password).
/// </summary>
public sealed class InvalidCurrentPasswordError : DomainError
{
    /// <summary>
    /// Initializes a new instance of the <see cref="InvalidCurrentPasswordError"/> class.
    /// </summary>
    public InvalidCurrentPasswordError()
        : base("Current password verification failed.")
    {
    }
}

/// <summary>
/// Error representing a failure to locate a user by identifier or email.
/// Maps to HTTP 404 Not Found.
/// </summary>
public sealed class UserNotFoundError : DomainError
{
    /// <summary>
    /// Initializes a new instance of the <see cref="UserNotFoundError"/> class for an identifier.
    /// </summary>
    /// <param name="userId">The missing user identifier.</param>
    public UserNotFoundError(int userId)
        : base($"User with id '{userId}' not found.")
    {
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="UserNotFoundError"/> class for an email address.
    /// </summary>
    /// <param name="email">The address that no user has.</param>
    public UserNotFoundError(string email)
        : base($"User with email '{email}' not found.")
    {
    }
}

/// <summary>
/// Error representing invalid login credentials (wrong username or password).
/// Maps to HTTP 401 Unauthorized.
/// </summary>
public sealed class InvalidCredentialsError : DomainError
{
    /// <summary>
    /// Initializes a new instance of the <see cref="InvalidCredentialsError"/> class.
    /// </summary>
    public InvalidCredentialsError()
        : base("Invalid login or password.")
    {
    }
}

/// <summary>
/// Error representing a revoked or compromised refresh token replay attack.
/// Maps to HTTP 401 Unauthorized.
/// </summary>
public sealed class TokenCompromisedError : DomainError
{
    /// <summary>
    /// Initializes a new instance of the <see cref="TokenCompromisedError"/> class.
    /// </summary>
    /// <param name="message">The security revocation message.</param>
    public TokenCompromisedError(string message)
        : base(message)
    {
    }
}

/// <summary>
/// Error representing a business or input validation failure.
/// Maps to HTTP 400 Bad Request.
/// </summary>
public sealed class ValidationError : DomainError
{
    /// <summary>
    /// Initializes a new instance of the <see cref="ValidationError"/> class.
    /// </summary>
    /// <param name="message">The validation failure message.</param>
    public ValidationError(string message)
        : base(message)
    {
    }
}

/// <summary>
/// Error representing a request for a verification code although the email address is already verified.
/// Maps to HTTP 409 Conflict with custom Problem Type (https://hermes.dev/problems/email-already-verified).
/// </summary>
public sealed class EmailAlreadyVerifiedError : DomainError
{
    /// <summary>
    /// Initializes a new instance of the <see cref="EmailAlreadyVerifiedError"/> class.
    /// </summary>
    public EmailAlreadyVerifiedError()
        : base("The email address is already verified.")
    {
    }
}

/// <summary>
/// Error representing a link for a new password that is wrong, expired, already used, or replaced by a newer one.
/// Maps to HTTP 400 with custom Problem Type (https://hermes.dev/problems/password-reset-link-invalid). Not 401, because the
/// website would then treat the session as ended.
/// </summary>
public sealed class InvalidPasswordResetLinkError : DomainError
{
    /// <summary>
    /// Initializes a new instance of the <see cref="InvalidPasswordResetLinkError"/> class.
    /// </summary>
    public InvalidPasswordResetLinkError()
        : base("The link for a new password is not valid any more. Request a new one.")
    {
    }
}

/// <summary>
/// Error representing an action that requires a verified email address, such as activating a newsletter subscription.
/// Maps to HTTP 403 Forbidden with custom Problem Type (https://hermes.dev/problems/email-not-verified).
/// </summary>
public sealed class EmailNotVerifiedError : DomainError
{
    /// <summary>
    /// Initializes a new instance of the <see cref="EmailNotVerifiedError"/> class.
    /// </summary>
    public EmailNotVerifiedError()
        : base("Verify your email address before activating a newsletter subscription.")
    {
    }
}

/// <summary>
/// Error representing a newsletter subscription that does not exist or belongs to another user. Both look the same, so users
/// cannot find out which subscriptions exist. Maps to HTTP 404 Not Found.
/// </summary>
public sealed class SubscriptionNotFoundError : DomainError
{
    /// <summary>
    /// Initializes a new instance of the <see cref="SubscriptionNotFoundError"/> class.
    /// </summary>
    public SubscriptionNotFoundError()
        : base("Newsletter subscription not found.")
    {
    }
}

/// <summary>
/// Error representing an attempt to create more newsletter subscriptions than allowed per user.
/// Maps to HTTP 409 Conflict with custom Problem Type (https://hermes.dev/problems/subscription-limit-reached).
/// </summary>
public sealed class SubscriptionLimitReachedError : DomainError
{
    /// <summary>
    /// Initializes a new instance of the <see cref="SubscriptionLimitReachedError"/> class.
    /// </summary>
    /// <param name="maxSubscriptions">The maximum number of subscriptions per user.</param>
    public SubscriptionLimitReachedError(int maxSubscriptions)
        : base($"You can have at most {maxSubscriptions} newsletter subscriptions. Delete one to create a new one.")
    {
    }
}

/// <summary>
/// Error representing an unsubscribe link whose token is missing, incomplete, or not signed by Hermes.
/// Maps to HTTP 400 Bad Request.
/// </summary>
public sealed class InvalidUnsubscribeTokenError : DomainError
{
    /// <summary>
    /// Initializes a new instance of the <see cref="InvalidUnsubscribeTokenError"/> class.
    /// </summary>
    public InvalidUnsubscribeTokenError()
        : base("The unsubscribe link is invalid.")
    {
    }
}

/// <summary>
/// Error representing a request for another verification mail although too many were sent recently.
/// Maps to HTTP 429 Too Many Requests with a <c>Retry-After</c> header and custom Problem Type
/// (https://hermes.dev/problems/verification-mail-limit-reached).
/// </summary>
public sealed class VerificationMailLimitReachedError : DomainError
{
    /// <summary>
    /// Initializes a new instance of the <see cref="VerificationMailLimitReachedError"/> class.
    /// </summary>
    /// <param name="retryAfter">How long to wait until the next mail may be sent.</param>
    public VerificationMailLimitReachedError(TimeSpan retryAfter)
        : base("Too many verification emails were sent recently. Please try again later.")
    {
        RetryAfter = retryAfter;
    }

    /// <summary>
    /// Gets how long to wait until the next mail may be sent.
    /// </summary>
    public TimeSpan RetryAfter { get; }
}

/// <summary>
/// Error representing a live news search after the daily limit has been reached, either for the user or for all users.
/// Maps to HTTP 429 Too Many Requests with a <c>Retry-After</c> header and custom Problem Type
/// (https://hermes.dev/problems/news-preview-limit-reached).
/// </summary>
public sealed class NewsPreviewLimitReachedError : DomainError
{
    /// <summary>
    /// Initializes a new instance of the <see cref="NewsPreviewLimitReachedError"/> class.
    /// </summary>
    /// <param name="retryAfter">How long to wait until the limit is reset.</param>
    public NewsPreviewLimitReachedError(TimeSpan retryAfter)
        : base("The daily limit for live news searches has been reached. Please try again later.")
    {
        RetryAfter = retryAfter;
    }

    /// <summary>
    /// Gets how long to wait until the limit is reset.
    /// </summary>
    public TimeSpan RetryAfter { get; }
}

/// <summary>
/// Error representing a live news search that failed because the news API did not work or its key is missing. The log
/// contains the reason. Maps to HTTP 503 Service Unavailable with custom Problem Type
/// (https://hermes.dev/problems/news-search-unavailable).
/// </summary>
public sealed class NewsSearchUnavailableError : DomainError
{
    /// <summary>
    /// Initializes a new instance of the <see cref="NewsSearchUnavailableError"/> class.
    /// </summary>
    public NewsSearchUnavailableError()
        : base("Live news searches are currently unavailable. Please try again later.")
    {
    }
}

/// <summary>
/// Error representing a live news search or an active subscription that needs a keyword, because the news API cannot answer
/// it without one. Maps to HTTP 400 Bad Request with custom Problem Type
/// (https://hermes.dev/problems/news-keyword-required).
/// </summary>
public sealed class NewsKeywordRequiredError : DomainError
{
    /// <summary>
    /// Initializes a new instance of the <see cref="NewsKeywordRequiredError"/> class.
    /// </summary>
    public NewsKeywordRequiredError()
        : base("At least one keyword is required. Without a keyword, only categories and the US are supported, in English.")
    {
    }
}

/// <summary>
/// Error representing a live news search or an active subscription with languages or countries that the news API does not
/// support, even with a keyword. Maps to HTTP 400 Bad Request with custom Problem Type
/// (https://hermes.dev/problems/unsupported-news-filter).
/// </summary>
public sealed class UnsupportedNewsFilterError : DomainError
{
    /// <summary>
    /// Initializes a new instance of the <see cref="UnsupportedNewsFilterError"/> class.
    /// </summary>
    public UnsupportedNewsFilterError()
        : base("The news API does not support the selected languages or countries.")
    {
    }
}

/// <summary>
/// Error representing an invalid, expired, or missing two-factor email verification code.
/// Maps to HTTP 400 Bad Request.
/// </summary>
public sealed class VerificationCodeMismatchError : DomainError
{
    /// <summary>
    /// Initializes a new instance of the <see cref="VerificationCodeMismatchError"/> class.
    /// </summary>
    /// <param name="message">Optional custom message describing the verification mismatch.</param>
    public VerificationCodeMismatchError(string message = "Verification code does not match, has expired, or is missing.")
        : base(message)
    {
    }
}


/// <summary>
/// The password is right, but the user has turned on two-factor sign-in and has not entered a code from the authenticator
/// app yet. Maps to HTTP 401 with custom Problem Type (https://hermes.dev/problems/two-factor-required).
/// </summary>
public sealed class TwoFactorRequiredError : DomainError
{
    /// <summary>
    /// Initializes a new instance of the <see cref="TwoFactorRequiredError"/> class.
    /// </summary>
    public TwoFactorRequiredError()
        : base("Enter the code from your authenticator app or a recovery code.")
    {
    }
}

/// <summary>
/// The code from the authenticator app or the recovery code is wrong, too old, or already used. Maps to HTTP 400 with custom
/// Problem Type (https://hermes.dev/problems/invalid-two-factor-code). Not 401, so the website does not end the session when
/// this happens in the settings.
/// </summary>
public sealed class InvalidTwoFactorCodeError : DomainError
{
    /// <summary>
    /// Initializes a new instance of the <see cref="InvalidTwoFactorCodeError"/> class.
    /// </summary>
    public InvalidTwoFactorCodeError()
        : base("The code is wrong, too old, or was already used.")
    {
    }
}

/// <summary>
/// Too many wrong codes in a row. Maps to HTTP 429 with custom Problem Type (https://hermes.dev/problems/two-factor-locked)
/// and a <c>Retry-After</c> header.
/// </summary>
public sealed class TwoFactorLockedError : DomainError
{
    /// <summary>
    /// Initializes a new instance of the <see cref="TwoFactorLockedError"/> class.
    /// </summary>
    /// <param name="retryAfter">How long to wait until codes are checked again.</param>
    public TwoFactorLockedError(TimeSpan retryAfter)
        : base("Too many wrong codes. Please try again later.")
    {
        RetryAfter = retryAfter;
    }

    /// <summary>How long to wait until codes are checked again.</summary>
    public TimeSpan RetryAfter { get; }
}

/// <summary>
/// Two-factor sign-in is already on, so it cannot be set up again. Maps to HTTP 409 with custom Problem Type
/// (https://hermes.dev/problems/authenticator-already-enabled).
/// </summary>
public sealed class AuthenticatorAlreadyEnabledError : DomainError
{
    /// <summary>
    /// Initializes a new instance of the <see cref="AuthenticatorAlreadyEnabledError"/> class.
    /// </summary>
    public AuthenticatorAlreadyEnabledError()
        : base("Two-factor sign-in is already turned on.")
    {
    }
}

/// <summary>
/// Two-factor sign-in is off, or its setup has not been started. Maps to HTTP 409 with custom Problem Type
/// (https://hermes.dev/problems/authenticator-not-enabled).
/// </summary>
public sealed class AuthenticatorNotEnabledError : DomainError
{
    /// <summary>
    /// Initializes a new instance of the <see cref="AuthenticatorNotEnabledError"/> class.
    /// </summary>
    /// <param name="message">What is missing.</param>
    public AuthenticatorNotEnabledError(string message)
        : base(message)
    {
    }
}
