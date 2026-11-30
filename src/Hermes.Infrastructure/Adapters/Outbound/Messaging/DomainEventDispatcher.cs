using System.Reflection;
using Hermes.Application.Ports.Inbound;
using Hermes.Application.Ports.Outbound.Messaging;
using Hermes.Domain.Events;
using Microsoft.Extensions.DependencyInjection;

namespace Hermes.Infrastructure.Adapters.Outbound.Messaging;

/// <summary>
/// Lightweight domain event dispatcher that resolves and invokes registered <see cref="IDomainEventHandler{TEvent}"/> instances via DI.
/// Decouples domain event dispatching from external messaging libraries.
/// </summary>
public sealed class DomainEventDispatcher(IServiceProvider serviceProvider) : IDomainEventDispatcher
{
    /// <summary>
    /// Dispatches a domain event to all registered domain event handlers in the service provider.
    /// </summary>
    /// <param name="domainEvent">The domain event to dispatch.</param>
    /// <param name="cancellationToken">A token to observe while waiting for the async operation to complete.</param>
    /// <returns>A Task representing the asynchronous dispatch operation.</returns>
    public async Task DispatchAsync(IDomainEvent domainEvent, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(domainEvent);

        Type handlerType = typeof(IDomainEventHandler<>).MakeGenericType(domainEvent.GetType());
        MethodInfo handleAsync = handlerType.GetMethod(nameof(IDomainEventHandler<IDomainEvent>.HandleAsync))!;
        foreach (object? handler in serviceProvider.GetServices(handlerType))
        {
            // Without the flag, errors would be wrapped, and the outbox would only contain the text of the wrapper.
            object? handling = handleAsync.Invoke(
                handler, BindingFlags.DoNotWrapExceptions, binder: null, [domainEvent, cancellationToken], culture: null);
            await ((Task)handling!).ConfigureAwait(false);
        }
    }
}
