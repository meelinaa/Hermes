using Hermes.WebFrontend.Client.ApiModels;

namespace Hermes.WebFrontend.Client.Services.Api;

/// <summary>
/// Sends requests to the API for creating accounts and for new passwords. Signing in is part of the session.
/// </summary>
public sealed class AuthApiClient(HermesApiClient api) : IAuthApiClient
{
    /// <inheritdoc />
    public Task<ApiResult<UserScopeDto>> RegisterAsync(RegisterRequestDto request, CancellationToken cancellationToken = default) =>
        api.SendAsync<UserScopeDto>(HttpMethod.Post, "users", request, cancellationToken);

    /// <inheritdoc />
    public Task<ApiResult> RequestPasswordResetAsync(string email, CancellationToken cancellationToken = default) =>
        api.SendAsync(HttpMethod.Post, "auth/password-reset-mails", new PasswordResetMailRequestDto { Email = email }, cancellationToken);

    /// <inheritdoc />
    public Task<ApiResult> ResetPasswordAsync(PasswordResetRequestDto request, CancellationToken cancellationToken = default) =>
        api.SendAsync(HttpMethod.Post, "auth/password-resets", request, cancellationToken);
}
