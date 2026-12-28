// Hangfire stores this type with its namespace, so the namespace does not contain the folder "Jobs" (JobContractTests).
namespace Hermes.Application.Ports.Inbound;

/// <summary>
/// Inbound port that transitions abandoned pending notification records to failed,
/// preventing stuck-pending states from silently swallowing digests.
/// </summary>
public interface IStaleNotificationReaper
{
    /// <summary>
    /// Executes one cleanup cycle.
    /// </summary>
    /// <param name="cancellationToken">A token to observe while waiting for the async operation to complete.</param>
    /// <returns>The number of notifications that were reaped.</returns>
    Task<int> RunAsync(CancellationToken cancellationToken = default);
}
