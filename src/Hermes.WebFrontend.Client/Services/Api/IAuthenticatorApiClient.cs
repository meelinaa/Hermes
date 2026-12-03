using Hermes.WebFrontend.Client.ApiModels;

namespace Hermes.WebFrontend.Client.Services.Api;

/// <summary>
/// The endpoints for two-factor sign-in with an authenticator app.
/// </summary>
public interface IAuthenticatorApiClient
{
    /// <summary>Returns whether two-factor sign-in is on.</summary>
    Task<ApiResult<AuthenticatorStatusDto>> GetStatusAsync(int userId, CancellationToken cancellationToken = default);

    /// <summary>Starts the setup and returns the secret for the app.</summary>
    Task<ApiResult<AuthenticatorSetupDto>> StartSetupAsync(int userId, string currentPassword, CancellationToken cancellationToken = default);

    /// <summary>Turns it on with the first code from the app and returns the recovery codes.</summary>
    Task<ApiResult<RecoveryCodesDto>> EnableAsync(int userId, string code, CancellationToken cancellationToken = default);

    /// <summary>Turns it off.</summary>
    Task<ApiResult> DisableAsync(int userId, string currentPassword, string code, CancellationToken cancellationToken = default);

    /// <summary>Replaces the recovery codes with new ones.</summary>
    Task<ApiResult<RecoveryCodesDto>> ReplaceRecoveryCodesAsync(int userId, string currentPassword, string code, CancellationToken cancellationToken = default);
}
