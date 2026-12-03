using Hermes.WebFrontend.Client.ApiModels;

namespace Hermes.WebFrontend.Client.Services.Api;

/// <inheritdoc />
public sealed class AuthenticatorApiClient(HermesApiClient api) : IAuthenticatorApiClient
{
    /// <inheritdoc />
    public Task<ApiResult<AuthenticatorStatusDto>> GetStatusAsync(int userId, CancellationToken cancellationToken = default) =>
        api.SendAsync<AuthenticatorStatusDto>(HttpMethod.Get, $"users/{userId}/authenticator", cancellationToken: cancellationToken);

    /// <inheritdoc />
    public Task<ApiResult<AuthenticatorSetupDto>> StartSetupAsync(int userId, string currentPassword, CancellationToken cancellationToken = default) =>
        api.SendAsync<AuthenticatorSetupDto>(
            HttpMethod.Post, $"users/{userId}/authenticator/setups", new AuthenticatorSetupRequestDto(currentPassword), cancellationToken);

    /// <inheritdoc />
    public Task<ApiResult<RecoveryCodesDto>> EnableAsync(int userId, string code, CancellationToken cancellationToken = default) =>
        api.SendAsync<RecoveryCodesDto>(
            HttpMethod.Post, $"users/{userId}/authenticator/activations", new AuthenticatorCodeRequestDto(code), cancellationToken);

    /// <inheritdoc />
    public Task<ApiResult> DisableAsync(int userId, string currentPassword, string code, CancellationToken cancellationToken = default) =>
        api.SendAsync(
            HttpMethod.Post, $"users/{userId}/authenticator/deactivations", new AuthenticatorConfirmationRequestDto(currentPassword, code), cancellationToken);

    /// <inheritdoc />
    public Task<ApiResult<RecoveryCodesDto>> ReplaceRecoveryCodesAsync(
        int userId, string currentPassword, string code, CancellationToken cancellationToken = default) =>
        api.SendAsync<RecoveryCodesDto>(
            HttpMethod.Post, $"users/{userId}/authenticator/recovery-codes", new AuthenticatorConfirmationRequestDto(currentPassword, code), cancellationToken);
}
