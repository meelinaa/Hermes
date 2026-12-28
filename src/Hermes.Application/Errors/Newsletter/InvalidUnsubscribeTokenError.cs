namespace Hermes.Application.Errors.Newsletter;

/// <summary>
/// Error representing an unsubscribe link whose token is missing, incomplete, or not signed by Hermes.
/// Maps to HTTP 400 Bad Request.
/// </summary>
/// <remarks>
/// Initializes a new instance of the <see cref="InvalidUnsubscribeTokenError"/> class.
/// </remarks>
public sealed class InvalidUnsubscribeTokenError() : DomainError("The unsubscribe link is invalid.")
{
}
