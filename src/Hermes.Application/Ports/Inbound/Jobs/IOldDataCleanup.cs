// Hangfire stores this type with its namespace, so the namespace does not contain the folder "Jobs" (JobContractTests).
namespace Hermes.Application.Ports.Inbound;

/// <summary>
/// Inbound port that deletes data that nobody needs anymore. Otherwise, some tables would grow forever, and they also
/// contain personal data.
/// </summary>
public interface IOldDataCleanup
{
    /// <summary>
    /// Executes one cleanup cycle.
    /// </summary>
    /// <param name="cancellationToken">A token to observe while waiting for the async operation to complete.</param>
    Task RunAsync(CancellationToken cancellationToken = default);
}
