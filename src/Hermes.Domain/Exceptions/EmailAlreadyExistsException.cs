namespace Hermes.Domain.Exceptions;

/// <summary>Another user already has this email address. The API returns 409.</summary>
public sealed class EmailAlreadyExistsException()
    : DomainException("This email address is already registered. Please use a different email address.");
