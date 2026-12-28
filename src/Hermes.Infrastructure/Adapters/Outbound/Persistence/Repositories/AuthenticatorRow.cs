namespace Hermes.Infrastructure.Adapters.Outbound.Persistence.Repositories;

/// <summary>
/// The columns of the two-factor sign-in of a user, as <see cref="UserAuthenticatorRepository"/> reads them.
/// </summary>
internal sealed record AuthenticatorRow(
    int AuthenticatorVersion,
    string? AuthenticatorSecret,
    string? AuthenticatorPendingSecret,
    long? AuthenticatorLastTimeStep,
    int AuthenticatorFailedAttempts,
    DateTime? AuthenticatorLockedUntilUtc,
    string? AuthenticatorRecoveryCodes);
