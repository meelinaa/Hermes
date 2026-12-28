namespace Hermes.Application.Ports.Outbound.Persistence;

/// <summary>
/// Everything about the two-factor sign-in of a user (see <see cref="IUserAuthenticatorStore"/>).
/// </summary>
/// <param name="Version">Increases with each change. A change is only saved if it is still the same.</param>
/// <param name="Secret">The encrypted secret of the authenticator app, or <see langword="null"/> if it is off.</param>
/// <param name="PendingSecret">The encrypted secret of an app that is being set up.</param>
/// <param name="LastTimeStep">The period of the last accepted code.</param>
/// <param name="FailedAttempts">Wrong codes in a row.</param>
/// <param name="LockedUntilUtc">Until when codes are not checked after too many wrong ones.</param>
/// <param name="RecoveryCodeHashes">The hashes of the unused recovery codes.</param>
public sealed record AuthenticatorState(
    int Version,
    string? Secret,
    string? PendingSecret,
    long? LastTimeStep,
    int FailedAttempts,
    DateTime? LockedUntilUtc,
    IReadOnlyList<string> RecoveryCodeHashes)
{
    /// <summary>Whether signing in needs a code.</summary>
    public bool IsEnabled => Secret is not null;
}
