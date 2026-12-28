// Hangfire stores this type with its namespace, so the namespace does not contain the folder "Jobs" (JobContractTests).
namespace Hermes.Application.Ports.Inbound;

/// <summary>
/// Inbound port for one scheduler tick: resolves newsletter subscriptions due in the current minute slot
/// and queues one digest delivery job per due subscription.
/// Driven by the recurring background job in the worker host (and triggered on demand after subscription changes).
/// </summary>
public interface INewsletterSchedulerRunner
{
    /// <summary>
    /// Executes a single scheduling run for the current wall-clock minute.
    /// </summary>
    /// <param name="cancellationToken">A token to observe while waiting for the async operation to complete.</param>
    Task RunAsync(CancellationToken cancellationToken = default);
}
