namespace Hermes.Domain.Exceptions;

/// <summary>A user does not exist. The API returns 404.</summary>
public sealed class UserNotFoundException(string message) : DomainException(message);
