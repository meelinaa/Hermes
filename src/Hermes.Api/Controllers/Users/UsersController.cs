using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

using Hermes.Api.Constants;
using Hermes.Api.Http;
using Hermes.Api.Mapping.Users;
using Hermes.Application.DTOs.User;
using Hermes.Application.Ports.Inbound;
using Hermes.Domain.ValueObjects;
using FluentResults;
using Microsoft.Extensions.Options;
using Hermes.Application.Options.Newsletter;

namespace Hermes.Api.Controllers.Users;

/// <summary>
/// Provides lifecycle management for user accounts.
/// Handles self-registration, profile updates, account deletion, and email address verification workflows.
/// </summary>
[Authorize]
[ApiController]
[Route("api/v1/users")]
public class UsersController(
    IUserService userService,
    IUserAuthenticationService authService,
    IUserVerificationService verificationService,
    IUserTimeZoneService timeZoneService,
    IOptions<NewsletterOptions> newsletterOptions) : ControllerBase
{
    /// <summary>The time zone for users without their own.</summary>
    private TimeZoneInfo ServerTimeZone => newsletterOptions.Value.GetTimeZone();

    /// <summary>
    /// Creates a new user identity and provisions their initial data structures.
    /// Acts as the public entry point for new customers to join the platform.
    /// Returns 201 Created with the Location header pointing to the created user resource,
    /// or 409 Conflict if a user with the requested email already exists.
    /// </summary>
    /// <param name="request">The registration payload containing name, email, and password.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A 201 Created result containing the created user profile.</returns>
    [AllowAnonymous]
    [HttpPost]
    [EnableRateLimiting("AuthRegisterPolicy")]
    [ProducesResponseType<UserResponseDto>(StatusCodes.Status201Created)]
    [ProducesResponseType(StatusCodes.Status409Conflict, Description = "Another user already has this email address.")]
    public async Task<ActionResult<UserResponseDto>> SetNewUser([FromBody] RegisterUserRequestDto request, CancellationToken cancellationToken)
    {
        Result<UserScopeDto> registerResult = await authService.RegisterUserAsync(request, cancellationToken);
        if (registerResult.IsFailed)
            return this.ToProblemResult(registerResult.Errors.First());

        UserResponseDto response = registerResult.Value.ToUserResponse(ServerTimeZone);
        return CreatedAtAction(nameof(GetUserById), new { id = registerResult.Value.UserId }, response);
    }

    /// <summary>
    /// Applies changes to a user's master record. A new email address or password needs the current password.
    /// Automatically revokes email verification status if the email address is changed.
    /// Enforces IDOR authorization matching caller identity against route parameter id.
    /// </summary>
    /// <param name="id">The target user ID in the URL path.</param>
    /// <param name="request">The updated profile payload.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The updated user profile response.</returns>
    [Authorize(Policy = HermesAuthorizationPolicyConstants.OWN_USER_ROUTE_ID)]
    [EnableRateLimiting("PasswordCheckPolicy")]
    [HttpPut("{id:int}")]
    [ProducesResponseType<UserResponseDto>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound, Description = "The user does not exist.")]
    [ProducesResponseType(StatusCodes.Status409Conflict, Description = "Another user already has this email address.")]
    public async Task<ActionResult<UserResponseDto>> UpdateUser(int id, [FromBody] UserProfileUpdateRequestDto request, CancellationToken cancellationToken)
    {
        if (id != request.Id)
            request.Id = id;

        if (this.WhenCannotAccessUser(id) is { } denied)
            return denied;

        Result updateResult = await authService.UpdateUserAsync(id, request.Name, request.Email, request.NewPassword, request.CurrentPassword, cancellationToken);
        if (updateResult.IsFailed)
            return this.ToProblemResult(updateResult.Errors.First());

        Result<UserScopeDto> updatedResult = await userService.GetUserByIdAsync(new UserId(id), cancellationToken);
        return updatedResult.IsFailed ? this.ToProblemResult(updatedResult.Errors.First()) : Ok(updatedResult.Value.ToUserResponse(ServerTimeZone));
    }

    /// <summary>
    /// Changes the time zone in which the send times of the user's newsletters apply, and plans them again. A newsletter that
    /// is already due is still sent. The dates in the mails of the user use it, too.
    /// </summary>
    /// <param name="id">The target user ID in the URL path.</param>
    /// <param name="request">The IANA name of the time zone.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The user profile with the new time zone, or 400 for an unknown time zone.</returns>
    [Authorize(Policy = HermesAuthorizationPolicyConstants.OWN_USER_ROUTE_ID)]
    [EnableRateLimiting("SensitiveWritePolicy")]
    [HttpPut("{id:int}/time-zone")]
    [ProducesResponseType<UserResponseDto>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound, Description = "The user does not exist.")]
    public async Task<ActionResult<UserResponseDto>> ChangeTimeZone(int id, [FromBody] UserTimeZoneRequestDto request, CancellationToken cancellationToken)
    {
        if (this.WhenCannotAccessUser(id) is { } denied)
            return denied;

        Result changeResult = await timeZoneService.ChangeAsync(new UserId(id), request.TimeZone, cancellationToken);
        if (changeResult.IsFailed)
            return this.ToProblemResult(changeResult.Errors.First());

        Result<UserScopeDto> updatedResult = await userService.GetUserByIdAsync(new UserId(id), cancellationToken);
        return updatedResult.IsFailed ? this.ToProblemResult(updatedResult.Errors.First()) : Ok(updatedResult.Value.ToUserResponse(ServerTimeZone));
    }

    /// <summary>
    /// Permanently removes a user and their cascaded data (e.g. subscriptions, tokens) from the system.
    /// Satisfies right-to-be-forgotten GDPR requirements and returns 204 No Content upon success. Needs the current
    /// password. This is a POST request, because DELETE requests should not have a body.
    /// </summary>
    /// <param name="id">The target user ID in the URL path.</param>
    /// <param name="request">The user's current password.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A 204 No Content result.</returns>
    [Authorize(Policy = HermesAuthorizationPolicyConstants.OWN_USER_ROUTE_ID)]
    [EnableRateLimiting("PasswordCheckPolicy")]
    [HttpPost("{id:int}/deletions")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status404NotFound, Description = "The user does not exist.")]
    public async Task<ActionResult> DeleteUser(int id, [FromBody] DeleteUserRequestDto request, CancellationToken cancellationToken)
    {
        Result result = await authService.DeleteUserAsync(id, request.CurrentPassword, cancellationToken);
        return result.IsFailed ? this.ToProblemResult(result.Errors.First()) : NoContent();
    }

    /// <summary>
    /// Fetches the user's current state to synchronize client applications.
    /// Typically called upon application startup to restore session context.
    /// </summary>
    /// <param name="id">The user ID in the route path.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The user profile response DTO.</returns>
    [Authorize(Policy = HermesAuthorizationPolicyConstants.OWN_USER_ROUTE_ID)]
    [HttpGet("{id:int}")]
    [ProducesResponseType<UserResponseDto>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound, Description = "The user does not exist.")]
    public async Task<ActionResult<UserResponseDto>> GetUserById(int id, CancellationToken cancellationToken)
    {
        Result<UserScopeDto> userResult = await userService.GetUserByIdAsync(new UserId(id), cancellationToken);
        return userResult.IsFailed ? this.ToProblemResult(userResult.Errors.First()) : Ok(userResult.Value.ToUserResponse(ServerTimeZone));
    }

    /// <summary>
    /// Looks up a user account by email query parameter for the currently authenticated caller.
    /// Returns 404 if the address does not belong to the signed-in user, no matter whether anyone else uses it.
    /// </summary>
    /// <param name="email">The email address query string.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The matching user profile response.</returns>
    [HttpGet]
    [ProducesResponseType<UserResponseDto>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound, Description = "The address does not belong to the signed-in user.")]
    public async Task<ActionResult<UserResponseDto>> GetUserByEmail([FromQuery] string email, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(email))
            return this.BadRequestProblem("Query parameter 'email' is required.");

        if (!this.TryGetCurrentUserId(out int currentUserId))
            return this.UnauthorizedProblem("Missing user identity.");

        Result<UserScopeDto> userResult = await userService.GetUserByEmailAsync(email, cancellationToken);

        // Same response for unknown and foreign addresses, so users cannot find out who has an account.
        if (userResult.IsFailed || userResult.Value.UserId != currentUserId)
            return this.NotFoundProblem();

        return Ok(userResult.Value.ToUserResponse(ServerTimeZone));
    }

    /// <summary>
    /// Dispatches an email containing a 6-digit OTP to prove domain ownership.
    /// Returns 202 Accepted when the verification email delivery task is enqueued.
    /// Returns 409 Conflict if the address is already verified.
    /// Returns 429 Too Many Requests with a Retry-After header if too many verification mails were sent recently.
    /// This limit is stored in the database and also covers mails triggered by registration and email changes.
    /// </summary>
    /// <param name="id">The target user ID.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A 202 Accepted response with verification dispatch metadata.</returns>
    [Authorize(Policy = HermesAuthorizationPolicyConstants.OWN_USER_ROUTE_ID)]
    [EnableRateLimiting("VerifyMailPolicy")]
    [HttpPost("{id:int}/email-verifications")]
    [ProducesResponseType<SendVerificationMailResponseDto>(StatusCodes.Status202Accepted)]
    [ProducesResponseType(StatusCodes.Status404NotFound, Description = "The user does not exist.")]
    [ProducesResponseType(StatusCodes.Status409Conflict, Description = "The address is already verified.")]
    public async Task<ActionResult<SendVerificationMailResponseDto>> SendVerificationMail(int id, CancellationToken cancellationToken)
    {
        Result<UserScopeDto> userResult = await userService.GetUserByIdAsync(new UserId(id), cancellationToken);
        if (userResult.IsFailed || string.IsNullOrWhiteSpace(userResult.Value.Email))
            return this.NotFoundProblem();

        Result sendResult = await verificationService.SendVerificationMailAsync(userResult.Value.Email, cancellationToken);
        if (sendResult.IsFailed)
            return this.ToProblemResult(sendResult.Errors.First());

        return Accepted(new SendVerificationMailResponseDto(id, userResult.Value.Email));
    }

    /// <summary>
    /// Consumes the OTP provided via email to mark the account as verified.
    /// Unlocks platform features that require a confirmed email address.
    /// </summary>
    /// <param name="id">The target user ID in the route path.</param>
    /// <param name="request">The verification code payload.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The updated user profile reflecting the verified email status.</returns>
    [Authorize(Policy = HermesAuthorizationPolicyConstants.OWN_USER_ROUTE_ID)]
    [EnableRateLimiting("VerifyCodePolicy")]
    [HttpPost("{id:int}/email-verifications/confirmations")]
    [ProducesResponseType<UserResponseDto>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound, Description = "The user does not exist.")]
    public async Task<ActionResult<UserResponseDto>> CheckVerificationCode(int id, [FromBody] UserVerificationCodeRequestDto request, CancellationToken cancellationToken)
    {
        if (request.UserId != id)
            request.UserId = id;

        if (this.WhenCannotAccessUser(id) is { } denied)
            return denied;

        Result checkResult = await verificationService.CheckVerificationCodeAsync(new UserId(id), request.Code, cancellationToken);
        if (checkResult.IsFailed)
            return this.ToProblemResult(checkResult.Errors.First());

        Result<UserScopeDto> refreshedResult = await userService.GetUserByIdAsync(new UserId(id), cancellationToken);
        return refreshedResult.IsFailed ? this.ToProblemResult(refreshedResult.Errors.First()) : Ok(refreshedResult.Value.ToUserResponse(ServerTimeZone));
    }
}
