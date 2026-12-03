using FluentResults;
using Hermes.Application.DTOs.Authenticator;
using Hermes.Domain.ValueObjects;

namespace Hermes.Application.Ports.Inbound;

/// <summary>
/// Two-factor sign-in with an authenticator app (TOTP) and recovery codes.
/// </summary>
public interface IAuthenticatorService
{
    /// <summary>
    /// Returns whether two-factor sign-in is on.
    /// </summary>
    Task<Result<AuthenticatorStatusDto>> GetStatusAsync(UserId userId, CancellationToken cancellationToken = default);

    /// <summary>
    /// Creates a new secret for an authenticator app. Signing in does not need a code until <see cref="EnableAsync"/>.
    /// Starting again replaces the secret.
    /// </summary>
    /// <param name="userId">The user.</param>
    /// <param name="currentPassword">The password, because somebody else at an unlocked computer could otherwise lock the user out.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    Task<Result<AuthenticatorSetupDto>> StartSetupAsync(UserId userId, string currentPassword, CancellationToken cancellationToken = default);

    /// <summary>
    /// Turns on two-factor sign-in with the first code from the app, which shows that it was set up correctly.
    /// </summary>
    /// <returns>The new recovery codes. They are only shown once.</returns>
    Task<Result<IReadOnlyList<string>>> EnableAsync(UserId userId, string code, CancellationToken cancellationToken = default);

    /// <summary>
    /// Turns off two-factor sign-in. Needs the password and a code or a recovery code.
    /// </summary>
    Task<Result> DisableAsync(UserId userId, string currentPassword, string code, CancellationToken cancellationToken = default);

    /// <summary>
    /// Replaces all recovery codes with new ones. Needs the password and a code or a recovery code.
    /// </summary>
    /// <returns>The new recovery codes. They are only shown once.</returns>
    Task<Result<IReadOnlyList<string>>> ReplaceRecoveryCodesAsync(
        UserId userId, string currentPassword, string code, CancellationToken cancellationToken = default);

    /// <summary>
    /// Checks the code of a sign-in after the password was right. Users without two-factor sign-in need no code.
    /// </summary>
    /// <param name="userId">The user.</param>
    /// <param name="code">The code from the app, a recovery code, or <see langword="null"/>.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>
    /// Success, <see cref="Errors.TwoFactorRequiredError"/> without a code, <see cref="Errors.InvalidTwoFactorCodeError"/>,
    /// or <see cref="Errors.TwoFactorLockedError"/>.
    /// </returns>
    Task<Result> CheckSignInCodeAsync(UserId userId, string? code, CancellationToken cancellationToken = default);
}
