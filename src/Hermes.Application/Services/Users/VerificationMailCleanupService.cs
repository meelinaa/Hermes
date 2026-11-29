using Hermes.Application.Ports.Inbound;
using Hermes.Application.Ports.Outbound.Persistence;
using Hermes.Domain.Services;

namespace Hermes.Application.Services.Users;

/// <summary>
/// Use case that deletes verification mail records older than <see cref="VerificationMailLimit.Window"/>.
/// </summary>
public sealed class VerificationMailCleanupService(
    IUserVerificationStore verificationStore,
    TimeProvider timeProvider) : IVerificationMailCleanup
{
    /// <inheritdoc />
    public async Task<int> RunAsync(CancellationToken cancellationToken = default) =>
        await verificationStore
            .DeleteVerificationMailsUpToAsync(timeProvider.GetUtcNow().UtcDateTime - VerificationMailLimit.Window, cancellationToken)
            .ConfigureAwait(false);
}
