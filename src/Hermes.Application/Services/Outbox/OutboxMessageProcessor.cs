using Hermes.Application.Ports.Inbound;
using Hermes.Application.Ports.Outbound.Messaging;
using Hermes.Application.Ports.Outbound.Persistence;
using Hermes.Domain.Entities;
using Hermes.Domain.Events;
using Microsoft.Extensions.Logging;

namespace Hermes.Application.Services.Outbox;

/// <summary>
/// Use cases for the transactional outbox. It stores domain events together with the changes that caused them, so they do
/// not get lost if their handlers cannot run right away. In rare cases, an event is handled more than once.
/// </summary>
public sealed class OutboxMessageProcessor(
    IOutboxStore outboxStore,
    IDomainEventSerializer serializer,
    IDomainEventDispatcher dispatcher,
    TimeProvider timeProvider,
    ILogger<OutboxMessageProcessor> logger) : IOutboxMessageProcessor
{
    /// <summary>
    /// Messages that failed this many times are not processed any more.
    /// </summary>
    public const int MAX_RETRY_COUNT = 5;

    /// <summary>
    /// New events are handled right after they have been saved. So only older messages are processed here. Otherwise, the
    /// same event could be handled twice.
    /// </summary>
    public static readonly TimeSpan MinAge = TimeSpan.FromSeconds(30);

    /// <summary>
    /// How long finished messages are kept, e.g. to find the cause of a problem.
    /// </summary>
    public static readonly TimeSpan Retention = TimeSpan.FromDays(7);

    /// <inheritdoc />
    public async Task<int> ProcessPendingMessagesAsync(int batchSize = 20, CancellationToken cancellationToken = default)
    {
        int processedCount = 0;
        await outboxStore.ProcessPendingAsync(
            batchSize,
            MAX_RETRY_COUNT,
            timeProvider.GetUtcNow().UtcDateTime - MinAge,
            async message =>
            {
                if (await TryProcessAsync(message, cancellationToken).ConfigureAwait(false))
                    processedCount++;
            },
            cancellationToken).ConfigureAwait(false);
        return processedCount;
    }

    /// <inheritdoc />
    public Task<int> DeleteFinishedMessagesAsync(CancellationToken cancellationToken = default) =>
        outboxStore.DeleteFinishedAsync(timeProvider.GetUtcNow().UtcDateTime - Retention, MAX_RETRY_COUNT, cancellationToken);

    private async Task<bool> TryProcessAsync(OutboxMessage message, CancellationToken cancellationToken)
    {
        try
        {
            IDomainEvent domainEvent = serializer.Deserialize(message.Type, message.Content);
            await dispatcher.DispatchAsync(domainEvent, cancellationToken).ConfigureAwait(false);
            message.MarkProcessed(timeProvider.GetUtcNow().UtcDateTime);
            return true;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // The worker stops, so the message stays pending.
            return false;
        }
        catch (Exception exception)
        {
            logger.LogError(
                exception,
                "Outbox message {MessageId} ({EventType}) failed in attempt {Attempt} of {MaxAttempts}.",
                message.Id,
                message.Type,
                message.RetryCount + 1,
                MAX_RETRY_COUNT);
            message.MarkFailed(exception.Message);
            return false;
        }
    }
}
