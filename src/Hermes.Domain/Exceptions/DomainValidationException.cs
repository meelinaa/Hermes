
namespace Hermes.Domain.Exceptions;

/// <summary>
/// Thrown when an aggregate root or entity fails domain validation rules.
/// </summary>
public sealed class DomainValidationException(string message) : DomainException(message)
{
}
