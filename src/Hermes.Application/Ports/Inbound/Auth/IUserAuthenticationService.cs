namespace Hermes.Application.Ports.Inbound.Auth;

/// <summary>
/// Inbound port for everything that needs a password: registering, signing in, and changing or deleting an account.
/// </summary>
public interface IUserAuthenticationService
{
    Task<Result<UserScopeDto>> RegisterUserAsync(RegisterUserRequestDto request, CancellationToken cancellationToken = default);

    Task<Result<LoginResultDto>> LoginAsync(string email, string password, CancellationToken cancellationToken = default);

    Task<Result> UpdateUserAsync(int userId, string name, string email, string? newPasswordPlain, string? currentPasswordPlain = null, CancellationToken cancellationToken = default);

    Task<Result> DeleteUserAsync(int userId, string currentPassword, CancellationToken cancellationToken = default);
}
