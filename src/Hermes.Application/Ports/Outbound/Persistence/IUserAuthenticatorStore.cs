using Hermes.Domain.ValueObjects;

namespace Hermes.Application.Ports.Outbound.Persistence;

/// <summary>
/// Reads and changes the two-factor sign-in of a user.
/// </summary>
public interface IUserAuthenticatorStore
{
    /// <summary>
    /// Reads the current state.
    /// </summary>
    /// <param name="userId">The user.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>The state, or <see langword="null"/> if the user does not exist.</returns>
    ValueTask<AuthenticatorState?> GetAsync(UserId userId, CancellationToken cancellationToken = default);

    /// <summary>
    /// Saves a new state, but only if nothing changed it since it was read. So two sign-ins with the same code at the same
    /// moment cannot both succeed, and no wrong code is lost.
    /// </summary>
    /// <param name="userId">The user.</param>
    /// <param name="expectedVersion">The <see cref="AuthenticatorState.Version"/> that was read.</param>
    /// <param name="state">The new state. Its version is ignored.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>Whether it was saved. If not, read it again and start over.</returns>
    ValueTask<bool> TryUpdateAsync(UserId userId, int expectedVersion, AuthenticatorState state, CancellationToken cancellationToken = default);
}
