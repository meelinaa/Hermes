using Hermes.WebFrontend.Client.ApiModels;

namespace Hermes.WebFrontend.Client.Services.Api;

/// <summary>
/// Strongly typed client interface for registration. <c>UserSession</c> signs users in and out.
/// </summary>
public interface IAuthApiClient
{
    /// <summary>
    /// Dispatches a new user registration request to the API.
    /// </summary>
    /// <param name="request">The registration payload.</param>
    /// <param name="cancellationToken">A token to observe while waiting for the task to complete.</param>
    /// <returns>An API result containing registered user details on success.</returns>
    Task<ApiResult<UserScopeDto>> RegisterAsync(RegisterRequestDto request, CancellationToken cancellationToken = default);
}
