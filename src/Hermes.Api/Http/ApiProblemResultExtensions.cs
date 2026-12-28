namespace Hermes.Api.Http;

/// <summary>
/// Turns the errors of the use cases into responses.
/// </summary>
public static class ApiProblemResultExtensions
{
    /// <summary>
    /// Returns the response for an error: its status code, and a type that clients can recognize. The text only explains the
    /// error to people.
    /// </summary>
    /// <param name="controller">The controller that responds.</param>
    /// <param name="error">The error of the use case.</param>
    /// <returns>The response as problem details.</returns>
    public static ActionResult ToProblemResult(this ControllerBase controller, IError error)
    {
        ArgumentNullException.ThrowIfNull(controller);
        ArgumentNullException.ThrowIfNull(error);

        return error switch
        {
            // Sign-in and account
            InvalidCredentialsError or TokenCompromisedError => controller.UnauthorizedProblem(error.Message),
            InvalidCurrentPasswordError =>
                Problem(StatusCodes.Status400BadRequest, "Invalid current password", HermesProblemTypeConstants.WRONG_CURRENT_PASSWORD),

            // Not 401, because the website would then treat the session as ended.
            InvalidPasswordResetLinkError =>
                Problem(StatusCodes.Status400BadRequest, "Password reset link invalid", HermesProblemTypeConstants.PASSWORD_RESET_LINK_INVALID),
            UserNotFoundError => controller.NotFoundProblem(error.Message),
            DuplicateEmailError =>
                Problem(StatusCodes.Status409Conflict, "Email already exists", HermesProblemTypeConstants.EMAIL_ALREADY_EXISTS),

            // Verification of the email address
            VerificationCodeMismatchError => controller.BadRequestProblem(error.Message),
            EmailAlreadyVerifiedError =>
                Problem(StatusCodes.Status409Conflict, "Email already verified", HermesProblemTypeConstants.EMAIL_ALREADY_VERIFIED),
            EmailNotVerifiedError =>
                Problem(StatusCodes.Status403Forbidden, "Email not verified", HermesProblemTypeConstants.EMAIL_NOT_VERIFIED),
            VerificationMailLimitReachedError limit =>
                TooManyRequests(limit.RetryAfter, "Too many verification emails", HermesProblemTypeConstants.VERIFICATION_MAIL_LIMIT_REACHED),

            // Two-factor sign-in
            TwoFactorRequiredError =>
                Problem(StatusCodes.Status401Unauthorized, "Two-factor code required", HermesProblemTypeConstants.TWO_FACTOR_REQUIRED),
            InvalidTwoFactorCodeError =>
                Problem(StatusCodes.Status400BadRequest, "Invalid two-factor code", HermesProblemTypeConstants.INVALID_TWO_FACTOR_CODE),
            TwoFactorLockedError locked =>
                TooManyRequests(locked.RetryAfter, "Too many wrong codes", HermesProblemTypeConstants.TWO_FACTOR_LOCKED),
            AuthenticatorAlreadyEnabledError =>
                Problem(StatusCodes.Status409Conflict, "Two-factor sign-in already on", HermesProblemTypeConstants.AUTHENTICATOR_ALREADY_ENABLED),
            AuthenticatorNotEnabledError =>
                Problem(StatusCodes.Status409Conflict, "Two-factor sign-in not on", HermesProblemTypeConstants.AUTHENTICATOR_NOT_ENABLED),

            // Newsletters and news
            SubscriptionNotFoundError => controller.NotFoundProblem(),
            SubscriptionLimitReachedError =>
                Problem(StatusCodes.Status409Conflict, "Subscription limit reached", HermesProblemTypeConstants.SUBSCRIPTION_LIMIT_REACHED),
            NewsKeywordRequiredError =>
                Problem(StatusCodes.Status400BadRequest, "Keyword required", HermesProblemTypeConstants.NEWS_KEYWORD_REQUIRED),
            UnsupportedNewsFilterError =>
                Problem(StatusCodes.Status400BadRequest, "Unsupported filter", HermesProblemTypeConstants.UNSUPPORTED_NEWS_FILTER),
            NewsPreviewLimitReachedError limit =>
                TooManyRequests(limit.RetryAfter, "Live search limit reached", HermesProblemTypeConstants.NEWS_PREVIEW_LIMIT_REACHED),
            NewsSearchUnavailableError =>
                Problem(StatusCodes.Status503ServiceUnavailable, "Live search unavailable", HermesProblemTypeConstants.NEWS_SEARCH_UNAVAILABLE),

            _ => controller.BadRequestProblem(error.Message)
        };

        ActionResult Problem(int statusCode, string title, string type) =>
            controller.Problem(detail: error.Message, statusCode: statusCode, title: title, type: type);

        // Clients must wait for the given time, in seconds and rounded up.
        ActionResult TooManyRequests(TimeSpan retryAfter, string title, string type)
        {
            int seconds = Math.Max(1, (int)Math.Ceiling(retryAfter.TotalSeconds));
            controller.Response.Headers.RetryAfter = seconds.ToString(CultureInfo.InvariantCulture);
            return Problem(StatusCodes.Status429TooManyRequests, title, type);
        }
    }
}
