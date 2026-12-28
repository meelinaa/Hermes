namespace Hermes.Application.Errors.Auth;

/// <summary>
/// Error representing a link for a new password that is wrong, expired, already used, or replaced by a newer one.
/// Maps to HTTP 400 with custom Problem Type (https://hermes.dev/problems/password-reset-link-invalid). Not 401, because the
/// website would then treat the session as ended.
/// </summary>
/// <remarks>
/// Initializes a new instance of the <see cref="InvalidPasswordResetLinkError"/> class.
/// </remarks>
public sealed class InvalidPasswordResetLinkError() : DomainError("The link for a new password is not valid any more. Request a new one.")
{
}
