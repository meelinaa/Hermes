using Hermes.Api.Http;
using Hermes.Application.DTOs.Login;
using Hermes.Application.DTOs.Security;
using Hermes.Application.Ports.Inbound;
using Hermes.Domain.ValueObjects;
using FluentResults;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace Hermes.Api.Controllers.Auth;

/// <summary>
/// Exposes authentication flows to client applications, enabling session establishment, 
/// token rotation, and secure logout.
/// </summary>
[ApiController]
[Route("api/v1/auth")]
public class AuthController(IUserAuthenticationService authService) : ControllerBase
{
    /// <summary>
    /// Establishes a new authenticated session for the user upon successful credential verification.
    /// Uses rate limiting to mitigate credential stuffing and brute-force attacks.
    /// </summary>
    [AllowAnonymous]
    [HttpPost("login")]
    [EnableRateLimiting("AuthLoginPolicy")]
    public async Task<IActionResult> Login(
        [FromBody] LoginRequestDto request,
        [FromServices] IAuthTokenService authTokens,
        CancellationToken cancellationToken)
    {
        Result<LoginResultDto> loginResult = await authService.LoginAsync(request.NameOrEmail, request.Password, cancellationToken).ConfigureAwait(false);
        if (loginResult.IsFailed)
            return this.ToProblemResult(loginResult.Errors.First());

        LoginResultDto result = loginResult.Value;
        if (!result.Success)
            return this.UnauthorizedProblem(result.ErrorMessage);

        Result<AuthTokensResultDto> tokensResult = await authTokens.IssueTokensAsync(new UserId(result.UserId!.Value), result.Email, result.Name, cancellationToken).ConfigureAwait(false);
        if (tokensResult.IsFailed)
            return this.ToProblemResult(tokensResult.Errors.First());
        
        AuthTokensResultDto tokens = tokensResult.Value;
        LoginResponseDto body = new(
            Success: true,
            UserId: result.UserId!.Value,
            AccessToken: tokens.AccessToken,
            TokenType: "Bearer",
            ExpiresAt: tokens.AccessTokenExpiresAtUtc,
            RefreshToken: tokens.RefreshToken,
            RefreshTokenExpiresAt: tokens.RefreshTokenExpiresAtUtc);
        return Ok(body);
    }

    /// <summary>
    /// Extends an active user session by exchanging a valid refresh token for a fresh JWT.
    /// Protects against token theft via strict rotation policies in the underlying service layer.
    /// </summary>
    [AllowAnonymous]
    [HttpPost("refresh")]
    [EnableRateLimiting("AuthRefreshPolicy")]
    public async Task<IActionResult> Refresh(
        [FromBody] RefreshRequestDto request,
        [FromServices] IAuthTokenService authTokens,
        CancellationToken cancellationToken)
    {
        Result<AuthTokensResultDto> nextResult = await authTokens.RotateAsync(request.RefreshToken, cancellationToken).ConfigureAwait(false);
        if (nextResult.IsFailed)
            return this.UnauthorizedProblem(nextResult.Errors.First().Message);
            
        AuthTokensResultDto next = nextResult.Value;

        RefreshResponseDto body = new(
            Success: true,
            AccessToken: next.AccessToken,
            TokenType: "Bearer",
            ExpiresAt: next.AccessTokenExpiresAtUtc,
            RefreshToken: next.RefreshToken,
            RefreshTokenExpiresAt: next.RefreshTokenExpiresAtUtc);
        return Ok(body);
    }

    /// <summary>
    /// Ends the session the given refresh token belongs to, even if the token has been replaced since. Other sessions are not affected.
    /// Without a refresh token, all sessions of the user end ("sign out on all devices").
    /// Access tokens that were already issued remain valid until they expire.
    /// </summary>
    [Authorize]
    [HttpPost("logout")]
    public async Task<IActionResult> Logout(
        [FromBody] LogoutRequestDto? body,
        [FromServices] IAuthTokenService authTokens,
        CancellationToken cancellationToken)
    {
        if (!this.TryGetCurrentUserId(out int userId))
            return this.UnauthorizedProblem("Missing user identity.");

        if (string.IsNullOrWhiteSpace(body?.RefreshToken))
        {
            await authTokens.RevokeAllForUserAsync(new UserId(userId), cancellationToken).ConfigureAwait(false);
            return NoContent();
        }

        Result revokeResult = await authTokens.TryRevokeRefreshForUserAsync(body.RefreshToken, new UserId(userId), cancellationToken).ConfigureAwait(false);
        if (revokeResult.IsFailed)
            return this.UnauthorizedProblem("Invalid refresh token.");

        return NoContent();
    }
}
