using System.Text.Json;
using Hermes.Domain.Events;

namespace Hermes.Application.Ports.Outbound.Persistence;

/// <summary>
/// Outbound port that restores domain events from the outbox. It keeps their format (type names, JSON) out of the
/// application layer.
/// </summary>
public interface IDomainEventSerializer
{
    /// <summary>
    /// Restores a domain event. Only known events can be restored, because the type name comes from the database.
    /// </summary>
    /// <param name="typeName">The stored type name.</param>
    /// <param name="content">The stored content.</param>
    /// <returns>The event.</returns>
    /// <exception cref="InvalidOperationException">The event is unknown or has no content.</exception>
    /// <exception cref="JsonException">The content is invalid.</exception>
    IDomainEvent Deserialize(string typeName, string content);
}
