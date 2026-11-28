using Hermes.Domain.Events;

namespace Hermes.Application.Ports.Outbound.Persistence;

/// <summary>
/// Outbound port that converts persisted outbox payloads back into <see cref="IDomainEvent"/> instances.
/// Keeps the wire format (type naming, JSON) out of the application layer.
/// </summary>
public interface IDomainEventSerializer
{
    /// <summary>
    /// Resolves the CLR type of a stored domain event from its persisted type name.
    /// </summary>
    /// <param name="typeName">The assembly-qualified name, full name, or simple name stored with the outbox message.</param>
    /// <returns>The resolved type, or <see langword="null"/> when it cannot be resolved.</returns>
    Type? ResolveEventType(string typeName);

    /// <summary>
    /// Deserializes a stored payload into a domain event of the given type.
    /// </summary>
    /// <param name="content">The serialized event payload.</param>
    /// <param name="eventType">The CLR type previously resolved via <see cref="ResolveEventType"/>.</param>
    /// <returns>The domain event, or <see langword="null"/> when the payload does not produce an <see cref="IDomainEvent"/>.</returns>
    IDomainEvent? Deserialize(string content, Type eventType);
}
