using Hermes.WebFrontend.Client.ApiModels;

namespace Hermes.WebFrontend.Client.Services.Api;

/// <summary>
/// Strongly typed client interface for registration and "forgot password". <c>UserSession</c> signs users in and out.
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

    /// <summary>
    /// Asks for a mail with a link for a new password. The API answers the same way for every address.
    /// </summary>
    /// <param name="email">The address of the account.</param>
    /// <param name="cancellationToken">A token to observe while waiting for the task to complete.</param>
    Task<ApiResult> RequestPasswordResetAsync(string email, CancellationToken cancellationToken = default);

    /// <summary>
    /// Sets a new password with the user and the secret from the link.
    /// </summary>
    /// <param name="request">The user, the secret, and the new password.</param>
    /// <param name="cancellationToken">A token to observe while waiting for the task to complete.</param>
    Task<ApiResult> ResetPasswordAsync(PasswordResetRequestDto request, CancellationToken cancellationToken = default);
}
