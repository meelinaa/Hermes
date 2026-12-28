namespace Hermes.Application.Ports.Inbound.Users;

/// <summary>
/// Inbound port for reading profiles.
/// </summary>
public interface IUserService
{
    Task<Result<UserScopeDto>> GetUserByEmailAsync(string email, CancellationToken cancellationToken = default);

    Task<Result<UserScopeDto>> GetUserByIdAsync(UserId id, CancellationToken cancellationToken = default);
}
