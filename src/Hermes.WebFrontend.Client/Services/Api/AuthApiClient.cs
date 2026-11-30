using Hermes.WebFrontend.Client.ApiModels;

namespace Hermes.WebFrontend.Client.Services.Api;

/// <summary>
/// Sends requests to the API for creating accounts. Signing in is part of the session.
/// </summary>
public sealed class AuthApiClient(HermesApiClient api) : IAuthApiClient
{
    /// <inheritdoc />
    public Task<ApiResult<UserScopeDto>> RegisterAsync(RegisterRequestDto request, CancellationToken cancellationToken = default) =>
        api.SendAsync<UserScopeDto>(HttpMethod.Post, "users", request, cancellationToken);
}
