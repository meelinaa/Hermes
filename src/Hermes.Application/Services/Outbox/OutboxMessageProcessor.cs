using Hermes.Application.Ports.Inbound;
using Hermes.Domain.Entities;
using Hermes.Domain.Events;
using Microsoft.Extensions.Logging;
using Hermes.Application.Ports.Outbound.Persistence;
using Hermes.Application.Ports.Outbound.Messaging;

namespace Hermes.Application.Services.Outbox;

/// <summary>
/// Use case that polls and processes pending transactional outbox messages.
/// Ensures at-least-once delivery of domain events by publishing them to registered handlers.
/// Persistence and payload format are delegated to the <see cref="IOutboxStore"/> and <see cref="IDomainEventSerializer"/> ports.
/// </summary>
public sealed class OutboxMessageProcessor(
    IOutboxStore outboxStore,
    IDomainEventSerializer serializer,
    IDomainEventDispatcher dispatcher,
    ILogger<OutboxMessageProcessor> logger) : IOutboxMessageProcessor
{
    /// <summary>
    /// Messages that failed this many times are no longer picked up (dead-lettered).
    /// </summary>
    public const int MAX_RETRY_COUNT = 5;

    /// <summary>
    /// Reads unhandled outbox records, deserializes the domain event payload, and invokes the domain event dispatcher.
    /// Marks records as processed upon success or records error details upon failure.
    /// </summary>
    /// <param name="batchSize">The maximum number of records to process per batch execution.</param>
    /// <param name="cancellationToken">A token to observe while waiting for the async operation to complete.</param>
    /// <returns>The number of outbox messages successfully dispatched in this invocation.</returns>
    public async Task<int> ProcessPendingMessagesAsync(int batchSize = 20, CancellationToken cancellationToken = default)
    {
        IReadOnlyList<OutboxMessage> pendingMessages = await outboxStore
            .GetPendingAsync(batchSize, MAX_RETRY_COUNT, cancellationToken)
            .ConfigureAwait(false);

        if (pendingMessages.Count == 0)
            return 0;

        int processedCount = 0;
        DateTime nowUtc = DateTime.UtcNow;

        foreach (OutboxMessage message in pendingMessages)
        {
            try
            {
                Type? eventType = serializer.ResolveEventType(message.Type);
                if (eventType is null)
                {
                    logger.LogError("Could not resolve domain event type '{TypeName}' for outbox message {MessageId}", message.Type, message.Id);
                    message.MarkFailed($"Could not resolve type '{message.Type}'");
                    continue;
                }

                IDomainEvent? domainEvent = serializer.Deserialize(message.Content, eventType);
                if (domainEvent is null)
                {
                    logger.LogError("Failed to deserialize outbox message {MessageId} into IDomainEvent", message.Id);
                    message.MarkFailed("Deserialization did not produce an IDomainEvent instance");
                    continue;
                }

                await dispatcher.DispatchAsync(domainEvent, cancellationToken).ConfigureAwait(false);
                message.MarkProcessed(nowUtc);
                processedCount++;
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Error occurred while processing outbox message {MessageId} for event '{TypeName}'", message.Id, message.Type);
                message.MarkFailed(ex.Message);
            }
        }

        await outboxStore.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return processedCount;
    }
}
