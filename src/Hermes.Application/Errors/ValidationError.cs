namespace Hermes.Application.Errors;

/// <summary>
/// Error representing a business or input validation failure.
/// Maps to HTTP 400 Bad Request.
/// </summary>
/// <remarks>
/// Initializes a new instance of the <see cref="ValidationError"/> class.
/// </remarks>
/// <param name="message">The validation failure message.</param>
public sealed class ValidationError(string message) : DomainError(message)
{
}
