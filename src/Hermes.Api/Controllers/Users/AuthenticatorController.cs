using FluentResults;
using Hermes.Api.Constants;
using Hermes.Api.Http;
using Hermes.Application.DTOs.Authenticator;
using Hermes.Application.Ports.Inbound;
using Hermes.Domain.ValueObjects;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace Hermes.Api.Controllers.Users;

/// <summary>
/// Two-factor sign-in with an authenticator app (TOTP, e.g. Google Authenticator, Microsoft Authenticator, or 1Password).
/// Once it is on, signing in needs the password and a code from the app or one of the recovery codes.
/// </summary>
[ApiController]
[Route("api/v1/users/{id:int}/authenticator")]
[Authorize(Policy = HermesAuthorizationPolicyConstants.OWN_USER_ROUTE_ID)]
public class AuthenticatorController(IAuthenticatorService authenticator) : ControllerBase
{
    /// <summary>
    /// Returns whether two-factor sign-in is on, and how many recovery codes are left.
    /// </summary>
    /// <param name="id">The user.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    [HttpGet]
    [ProducesResponseType<AuthenticatorStatusDto>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound, Description = "The user does not exist.")]
    public async Task<ActionResult<AuthenticatorStatusDto>> GetStatus(int id, CancellationToken cancellationToken)
    {
        Result<AuthenticatorStatusDto> result = await authenticator.GetStatusAsync(new UserId(id), cancellationToken);
        return result.IsFailed ? this.ToProblemResult(result.Errors[0]) : Ok(result.Value);
    }

    /// <summary>
    /// Starts the setup: returns a new secret for the authenticator app, as text and as an <c>otpauth://</c> address for a
    /// QR code. Signing in needs no code until the first code is confirmed. Starting again replaces the secret.
    /// </summary>
    /// <param name="id">The user.</param>
    /// <param name="request">The current password.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    [HttpPost("setups")]
    [EnableRateLimiting("PasswordCheckPolicy")]
    [ProducesResponseType<AuthenticatorSetupDto>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest, Description = "The password is wrong (`wrong-current-password`).")]
    [ProducesResponseType(StatusCodes.Status404NotFound, Description = "The user does not exist.")]
    [ProducesResponseType(StatusCodes.Status409Conflict, Description = "Two-factor sign-in is already on (`authenticator-already-enabled`).")]
    public async Task<ActionResult<AuthenticatorSetupDto>> StartSetup(int id, [FromBody] AuthenticatorSetupRequestDto request, CancellationToken cancellationToken)
    {
        Result<AuthenticatorSetupDto> result = await authenticator.StartSetupAsync(new UserId(id), request.CurrentPassword, cancellationToken);
        return result.IsFailed ? this.ToProblemResult(result.Errors[0]) : Ok(result.Value);
    }

    /// <summary>
    /// Turns on two-factor sign-in with the first code from the app. Returns 10 recovery codes, which are only shown once.
    /// </summary>
    /// <param name="id">The user.</param>
    /// <param name="request">The code from the app.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    [HttpPost("activations")]
    [EnableRateLimiting("VerifyCodePolicy")]
    [ProducesResponseType<RecoveryCodesDto>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest, Description = "The code is wrong or too old (`invalid-two-factor-code`).")]
    [ProducesResponseType(StatusCodes.Status404NotFound, Description = "The user does not exist.")]
    [ProducesResponseType(StatusCodes.Status409Conflict, Description = "Two-factor sign-in is already on, or the setup was not started (`authenticator-already-enabled`, `authenticator-not-enabled`).")]
    public async Task<ActionResult<RecoveryCodesDto>> Enable(int id, [FromBody] AuthenticatorCodeRequestDto request, CancellationToken cancellationToken)
    {
        Result<IReadOnlyList<string>> result = await authenticator.EnableAsync(new UserId(id), request.Code, cancellationToken);
        return result.IsFailed ? this.ToProblemResult(result.Errors[0]) : Ok(new RecoveryCodesDto(result.Value));
    }

    /// <summary>
    /// Turns off two-factor sign-in. Needs the password and a code from the app or a recovery code. Wrong codes count, as
    /// when signing in.
    /// </summary>
    /// <param name="id">The user.</param>
    /// <param name="request">The current password and a code.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    [HttpPost("deactivations")]
    [EnableRateLimiting("PasswordCheckPolicy")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status400BadRequest, Description = "The password or the code is wrong (`wrong-current-password`, `invalid-two-factor-code`).")]
    [ProducesResponseType(StatusCodes.Status404NotFound, Description = "The user does not exist.")]
    [ProducesResponseType(StatusCodes.Status409Conflict, Description = "Two-factor sign-in is off (`authenticator-not-enabled`).")]
    [ProducesResponseType(StatusCodes.Status429TooManyRequests, Description = "Too many requests, or too many wrong codes (`two-factor-locked`).")]
    public async Task<ActionResult> Disable(int id, [FromBody] AuthenticatorConfirmationRequestDto request, CancellationToken cancellationToken)
    {
        Result result = await authenticator.DisableAsync(new UserId(id), request.CurrentPassword, request.Code, cancellationToken);
        return result.IsFailed ? this.ToProblemResult(result.Errors[0]) : NoContent();
    }

    /// <summary>
    /// Replaces all recovery codes with 10 new ones, e.g. after some were used. Needs the password and a code from the app or
    /// a recovery code.
    /// </summary>
    /// <param name="id">The user.</param>
    /// <param name="request">The current password and a code.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    [HttpPost("recovery-codes")]
    [EnableRateLimiting("PasswordCheckPolicy")]
    [ProducesResponseType<RecoveryCodesDto>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest, Description = "The password or the code is wrong (`wrong-current-password`, `invalid-two-factor-code`).")]
    [ProducesResponseType(StatusCodes.Status404NotFound, Description = "The user does not exist.")]
    [ProducesResponseType(StatusCodes.Status409Conflict, Description = "Two-factor sign-in is off (`authenticator-not-enabled`).")]
    [ProducesResponseType(StatusCodes.Status429TooManyRequests, Description = "Too many requests, or too many wrong codes (`two-factor-locked`).")]
    public async Task<ActionResult<RecoveryCodesDto>> ReplaceRecoveryCodes(
        int id, [FromBody] AuthenticatorConfirmationRequestDto request, CancellationToken cancellationToken)
    {
        Result<IReadOnlyList<string>> result = await authenticator.ReplaceRecoveryCodesAsync(
            new UserId(id), request.CurrentPassword, request.Code, cancellationToken);
        return result.IsFailed ? this.ToProblemResult(result.Errors[0]) : Ok(new RecoveryCodesDto(result.Value));
    }
}
