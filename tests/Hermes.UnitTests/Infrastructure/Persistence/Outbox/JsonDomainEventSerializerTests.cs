using Hermes.Domain.Events;
using Hermes.Domain.ValueObjects;
using Hermes.Infrastructure.Adapters.Outbound.Persistence.Outbox;
using Xunit;

namespace Hermes.UnitTests.Infrastructure.Persistence.Outbox;

/// <summary>
/// Contains unit tests for <see cref="JsonDomainEventSerializer"/> and the rules for all domain events.
/// </summary>
public sealed class JsonDomainEventSerializerTests
{
    private static readonly Type[] _eventTypes =
        [.. typeof(IDomainEvent).Assembly.GetTypes().Where(type => type.IsClass && type.IsAssignableTo(typeof(IDomainEvent)))];

    /// <summary>
    /// Tests that events can be stored and restored.
    /// </summary>
    [Fact]
    public void Events_Should_StayTheSame_When_StoredAndRestored()
    {
        IDomainEvent[] events = [new UserRegisteredEvent(new UserId(42)), new UserEmailChangedEvent(new UserId(43))];

        Assert.Equal(_eventTypes.Length, events.Length);
        Assert.All(events, domainEvent =>
        {
            (string typeName, string content) = JsonDomainEventSerializer.Serialize(domainEvent);
            Assert.Equal(domainEvent, new JsonDomainEventSerializer().Deserialize(typeName, content));
        });
    }

    /// <summary>
    /// Tests that the names of events do not change, because pending messages contain them. Namespaces may change (M16).
    /// </summary>
    [Fact]
    public void EventNames_Should_NotChange() =>
        Assert.Equal(["UserEmailChangedEvent", "UserRegisteredEvent"], _eventTypes.Select(type => type.Name).Order());

    /// <summary>
    /// Tests that events only contain IDs. Their messages remain for a while after an account has been deleted, so they
    /// must not contain personal data (L16).
    /// </summary>
    [Fact]
    public void Events_Should_OnlyContainIds() =>
        Assert.All(
            _eventTypes.SelectMany(type => type.GetProperties()),
            property => Assert.EndsWith("Id", property.PropertyType.Name));

    /// <summary>
    /// Tests that only events can be restored (M16). The type name comes from the database. Previously, it could create
    /// objects of any class, even those outside of Hermes.
    /// </summary>
    [Theory]
    [InlineData("System.IO.FileInfo, System.IO.FileSystem")]
    [InlineData("System.Diagnostics.Process")]
    [InlineData("Hermes.Domain.Entities.User, Hermes.Domain")]
    [InlineData("Hermes.Domain.Events.IDomainEvent, Hermes.Domain")]
    [InlineData("userregisteredevent")]
    [InlineData("")]
    public void Deserialize_Should_RejectUnknownTypes(string typeName)
    {
        InvalidOperationException exception = Assert.Throws<InvalidOperationException>(
            () => new JsonDomainEventSerializer().Deserialize(typeName, "{}"));

        Assert.Contains("is unknown", exception.Message);
    }
}
