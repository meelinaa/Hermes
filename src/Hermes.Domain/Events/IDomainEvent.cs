namespace Hermes.Domain.Events;

/// <summary>
/// Pure POCO marker interface for all domain events emitted by domain entities and aggregates.
/// Completely decoupled from third-party messaging libraries and frameworks.
/// Events must not contain personal data, because their outbox messages remain for a while after an account has been
/// deleted. Their class names are stored as well, so they must not change.
/// </summary>
public interface IDomainEvent
{
}
