using System.Text.Json;
using Hermes.Domain.Events;
using Hermes.Application.Ports.Outbound.Persistence;

namespace Hermes.Infrastructure.Adapters.Outbound.Persistence.Outbox;

/// <summary>
/// System.Text.Json based adapter for <see cref="IDomainEventSerializer"/>.
/// Also provides the matching write-side <see cref="Serialize"/> used when domain events are stored in the outbox.
/// </summary>
public sealed class JsonDomainEventSerializer : IDomainEventSerializer
{
    /// <summary>
    /// Serializes a domain event into its persisted type name and JSON payload.
    /// </summary>
    /// <param name="domainEvent">The event to serialize.</param>
    /// <returns>The assembly-qualified type name and JSON content.</returns>
    public static (string TypeName, string Content) Serialize(IDomainEvent domainEvent)
    {
        ArgumentNullException.ThrowIfNull(domainEvent);
        Type type = domainEvent.GetType();
        string typeName = type.AssemblyQualifiedName ?? type.FullName ?? type.Name;
        return (typeName, JsonSerializer.Serialize(domainEvent, type));
    }

    /// <inheritdoc />
    public Type? ResolveEventType(string typeName)
    {
        Type? type = Type.GetType(typeName);
        if (type != null)
            return type;

        // Fallback search across AppDomain assemblies (e.g. Hermes.Domain)
        foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies())
        {
            type = assembly.GetType(typeName);
            if (type != null)
                return type;

            type = assembly.GetTypes().FirstOrDefault(t => t.Name == typeName || t.FullName == typeName);
            if (type != null)
                return type;
        }

        return null;
    }

    /// <inheritdoc />
    public IDomainEvent? Deserialize(string content, Type eventType) =>
        JsonSerializer.Deserialize(content, eventType) as IDomainEvent;
}
