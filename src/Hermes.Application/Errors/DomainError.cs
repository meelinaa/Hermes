namespace Hermes.Application.Errors;

/// <summary>
/// Base class for all domain and application errors represented as FluentResults error objects.
/// </summary>
/// <remarks>
/// Initializes a new instance of the <see cref="DomainError"/> class with the specified error message.
/// </remarks>
/// <param name="message">The human-readable message describing the error.</param>
public abstract class DomainError(string message) : Error(message)
{
}
