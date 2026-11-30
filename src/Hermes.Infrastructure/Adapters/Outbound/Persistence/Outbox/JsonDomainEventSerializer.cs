using System.Text.Json;
using Hermes.Application.Ports.Outbound.Persistence;
using Hermes.Domain.Events;

namespace Hermes.Infrastructure.Adapters.Outbound.Persistence.Outbox;

/// <summary>
/// Stores domain events as JSON in the outbox and restores them.
/// </summary>
internal sealed class JsonDomainEventSerializer : IDomainEventSerializer
{
    // Type names come from the database, so only these types can be created. Pending messages contain their names, so the
    // names must not change.
    private static readonly Dictionary<string, Type> _eventTypes = typeof(IDomainEvent).Assembly.GetTypes()
        .Where(type => type.IsClass && type.IsAssignableTo(typeof(IDomainEvent)))
        .ToDictionary(type => type.Name);

    /// <summary>
    /// Converts an event for the outbox.
    /// </summary>
    /// <param name="domainEvent">The event.</param>
    /// <returns>The name of the event and its content as JSON.</returns>
    public static (string TypeName, string Content) Serialize(IDomainEvent domainEvent)
    {
        Type type = domainEvent.GetType();
        return (type.Name, JsonSerializer.Serialize(domainEvent, type));
    }

    /// <inheritdoc />
    public IDomainEvent Deserialize(string typeName, string content)
    {
        // Older versions stored the full name, e.g. "Hermes.Domain.Events.UserRegisteredEvent, Hermes.Domain, Version=1.0.0.0".
        string name = typeName.Split(',')[0].Split('.')[^1];
        if (!_eventTypes.TryGetValue(name, out Type? type))
            throw new InvalidOperationException($"The event '{typeName}' is unknown.");

        return (IDomainEvent?)JsonSerializer.Deserialize(content, type)
            ?? throw new InvalidOperationException($"The event '{typeName}' has no content.");
    }
}
