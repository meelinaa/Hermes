using Hermes.Domain.ValueObjects;

namespace Hermes.Domain.Events;

/// <summary>
/// Domain event emitted when a user changes their primary email address.
/// </summary>
/// <param name="UserId">The unique identifier of the user.</param>
public sealed record UserEmailChangedEvent(UserId UserId) : IDomainEvent;
