// Hangfire stores this type with its namespace, so the namespace does not contain the folder "Jobs" (JobContractTests).
namespace Hermes.Application.Ports.Inbound;

/// <summary>
/// Inbound port that deletes verification mail records once they no longer count towards the limit,
/// so address hashes are not kept longer than needed.
/// </summary>
public interface IVerificationMailCleanup
{
    /// <summary>
    /// Executes one cleanup cycle.
    /// </summary>
    /// <param name="cancellationToken">A token to observe while waiting for the async operation to complete.</param>
    /// <returns>The number of deleted records.</returns>
    Task<int> RunAsync(CancellationToken cancellationToken = default);
}
