using Hermes.WebFrontend.Client.ApiModels;

namespace Hermes.WebFrontend.Client.Services.Api;

/// <summary>
/// Sends requests to the API for the user's own account.
/// </summary>
public sealed class UserApiClient(HermesApiClient api) : IUserApiClient
{
    /// <inheritdoc />
    public Task<ApiResult<UserScopeDto>> GetUserProfileAsync(int userId, CancellationToken cancellationToken = default) =>
        api.SendAsync<UserScopeDto>(HttpMethod.Get, $"users/{userId}", cancellationToken: cancellationToken);

    /// <inheritdoc />
    public Task<ApiResult<UserScopeDto>> UpdateUserAsync(UserProfileUpdateRequestDto request, CancellationToken cancellationToken = default) =>
        api.SendAsync<UserScopeDto>(HttpMethod.Put, $"users/{request.Id}", request, cancellationToken);

    /// <inheritdoc />
    public Task<ApiResult<UserScopeDto>> ChangeTimeZoneAsync(int userId, string timeZone, CancellationToken cancellationToken = default) =>
        api.SendAsync<UserScopeDto>(HttpMethod.Put, $"users/{userId}/time-zone", new UserTimeZoneRequestDto { TimeZone = timeZone }, cancellationToken);

    /// <inheritdoc />
    public Task<ApiResult<SendVerificationMailResponseDto>> SendEmailVerificationCodeAsync(int userId, CancellationToken cancellationToken = default) =>
        api.SendAsync<SendVerificationMailResponseDto>(HttpMethod.Post, $"users/{userId}/email-verifications", cancellationToken: cancellationToken);

    /// <inheritdoc />
    public Task<ApiResult<UserScopeDto>> ConfirmEmailVerificationCodeAsync(int userId, string code, CancellationToken cancellationToken = default) =>
        api.SendAsync<UserScopeDto>(
            HttpMethod.Post,
            $"users/{userId}/email-verifications/confirmations",
            new UserVerificationCodeRequestDto(userId, code),
            cancellationToken);

    /// <inheritdoc />
    public Task<ApiResult> DeleteAccountAsync(int userId, string currentPassword, CancellationToken cancellationToken = default) =>
        api.SendAsync(HttpMethod.Post, $"users/{userId}/deletions", new DeleteUserRequestDto(currentPassword), cancellationToken);
}
