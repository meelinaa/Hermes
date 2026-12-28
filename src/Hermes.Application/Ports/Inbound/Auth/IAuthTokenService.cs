namespace Hermes.Application.Ports.Inbound.Auth;

/// <summary>
/// Inbound port for sessions: issues, renews, and ends them.
/// </summary>
public interface IAuthTokenService
{
    Task<Result<AuthTokensResultDto>> IssueTokensAsync(
        UserId userId, string? email, string? name, int passwordVersion, CancellationToken cancellationToken = default);

    Task<Result<AuthTokensResultDto>> RotateAsync(string refreshTokenPlain, CancellationToken cancellationToken = default);
    Task<Result> TryRevokeRefreshForUserAsync(string refreshTokenPlain, UserId userId, CancellationToken cancellationToken = default);
    Task<Result> RevokeAllForUserAsync(UserId userId, CancellationToken cancellationToken = default);
}
