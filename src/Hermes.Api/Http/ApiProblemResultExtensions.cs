using System.Globalization;
using FluentResults;
using Hermes.Application.Errors;
using Hermes.Api.Constants;
using Microsoft.AspNetCore.Mvc;

namespace Hermes.Api.Http;

/// <summary>
/// Extension methods for <see cref="ControllerBase"/> to produce standardized RFC 7231 Problem Details responses.
/// </summary>
public static class ApiProblemResultExtensions
{
    private const string RFC_7231 = "https://tools.ietf.org/html/rfc7231";

    /// <summary>
    /// Maps a strongly-typed domain error (<see cref="IError"/>) to an appropriate RFC Problem Details <see cref="ActionResult"/> via pattern matching.
    /// Eliminates error-prone string parsing in API controllers.
    /// </summary>
    /// <param name="controller">The controller instance generating the response.</param>
    /// <param name="error">The domain error to map.</param>
    /// <returns>An <see cref="ActionResult"/> corresponding to the semantic HTTP error status code.</returns>
    public static ActionResult ToProblemResult(this ControllerBase controller, IError error)
    {
        ArgumentNullException.ThrowIfNull(controller);
        ArgumentNullException.ThrowIfNull(error);

        return error switch
        {
            DuplicateEmailError duplicate => controller.EmailAlreadyExistsProblem(duplicate.Message),
            InvalidCurrentPasswordError wrongPass => controller.WrongCurrentPasswordProblem(wrongPass.Message),
            UserNotFoundError notFound => controller.NotFoundProblem(notFound.Message),
            SubscriptionNotFoundError => controller.NotFoundProblem(),
            InvalidCredentialsError unauthorized => controller.UnauthorizedProblem(unauthorized.Message),
            TokenCompromisedError compromised => controller.UnauthorizedProblem(compromised.Message),
            VerificationCodeMismatchError mismatch => controller.BadRequestProblem(mismatch.Message),
            InvalidPasswordResetLinkError invalidLink => controller.PasswordResetLinkInvalidProblem(invalidLink.Message),
            EmailAlreadyVerifiedError alreadyVerified => controller.EmailAlreadyVerifiedProblem(alreadyVerified.Message),
            EmailNotVerifiedError notVerified => controller.EmailNotVerifiedProblem(notVerified.Message),
            SubscriptionLimitReachedError limitReached => controller.SubscriptionLimitReachedProblem(limitReached.Message),
            VerificationMailLimitReachedError mailLimit => controller.VerificationMailLimitReachedProblem(mailLimit.Message, mailLimit.RetryAfter),
            NewsPreviewLimitReachedError previewLimit => controller.NewsPreviewLimitReachedProblem(previewLimit.Message, previewLimit.RetryAfter),
            NewsSearchUnavailableError unavailable => controller.NewsSearchUnavailableProblem(unavailable.Message),
            NewsKeywordRequiredError keywordRequired => controller.NewsKeywordRequiredProblem(keywordRequired.Message),
            UnsupportedNewsFilterError unsupported => controller.UnsupportedNewsFilterProblem(unsupported.Message),
            TwoFactorRequiredError required => controller.Problem(
                detail: required.Message, statusCode: StatusCodes.Status401Unauthorized, title: "Two-factor code required", type: HermesProblemTypeConstants.TWO_FACTOR_REQUIRED),
            InvalidTwoFactorCodeError invalidCode => controller.Problem(
                detail: invalidCode.Message, statusCode: StatusCodes.Status400BadRequest, title: "Invalid two-factor code", type: HermesProblemTypeConstants.INVALID_TWO_FACTOR_CODE),
            TwoFactorLockedError locked => controller.TooManyRequestsProblem(
                locked.Message, locked.RetryAfter, "Too many wrong codes", HermesProblemTypeConstants.TWO_FACTOR_LOCKED),
            AuthenticatorAlreadyEnabledError alreadyEnabled => controller.Problem(
                detail: alreadyEnabled.Message, statusCode: StatusCodes.Status409Conflict, title: "Two-factor sign-in already on", type: HermesProblemTypeConstants.AUTHENTICATOR_ALREADY_ENABLED),
            AuthenticatorNotEnabledError notEnabled => controller.Problem(
                detail: notEnabled.Message, statusCode: StatusCodes.Status409Conflict, title: "Two-factor sign-in not on", type: HermesProblemTypeConstants.AUTHENTICATOR_NOT_ENABLED),
            _ => controller.BadRequestProblem(error.Message)
        };
    }

    /// <summary>
    /// Generates an HTTP 400 Bad Request ProblemDetails response with specified detail message.
    /// </summary>
    /// <param name="controller">The controller instance.</param>
    /// <param name="detail">Detailed description of the validation or request error.</param>
    /// <returns>An <see cref="ActionResult"/> configured as HTTP 400 ProblemDetails.</returns>
    public static ActionResult BadRequestProblem(this ControllerBase controller, string detail) =>
        controller.Problem(
            title: "Bad Request",
            detail: detail,
            statusCode: StatusCodes.Status400BadRequest,
            type: $"{RFC_7231}#section-6.5.1");

    /// <summary>
    /// Generates an HTTP 404 Not Found ProblemDetails response.
    /// </summary>
    /// <param name="controller">The controller instance.</param>
    /// <param name="detail">Optional detailed explanation of the missing resource.</param>
    /// <returns>An <see cref="ActionResult"/> configured as HTTP 404 ProblemDetails.</returns>
    public static ActionResult NotFoundProblem(this ControllerBase controller, string? detail = null) =>
        controller.Problem(
            title: "Not Found",
            detail: detail,
            statusCode: StatusCodes.Status404NotFound,
            type: $"{RFC_7231}#section-6.5.4");

    /// <summary>
    /// Generates an HTTP 401 Unauthorized ProblemDetails response.
    /// </summary>
    /// <param name="controller">The controller instance.</param>
    /// <param name="detail">Optional detailed explanation of authentication failure.</param>
    /// <returns>An <see cref="ActionResult"/> configured as HTTP 401 ProblemDetails.</returns>
    public static ActionResult UnauthorizedProblem(this ControllerBase controller, string? detail = null) =>
        controller.Problem(
            title: "Unauthorized",
            detail: detail,
            statusCode: StatusCodes.Status401Unauthorized,
            type: $"{RFC_7231}#section-6.5.2");

    /// <summary>
    /// Generates an HTTP 403 Forbidden ProblemDetails response.
    /// </summary>
    /// <param name="controller">The controller instance.</param>
    /// <param name="detail">Optional detailed explanation of authorization refusal.</param>
    /// <returns>An <see cref="ActionResult"/> configured as HTTP 403 ProblemDetails.</returns>
    public static ActionResult ForbiddenProblem(this ControllerBase controller, string? detail = null) =>
        controller.Problem(
            title: "Forbidden",
            detail: detail,
            statusCode: StatusCodes.Status403Forbidden,
            type: $"{RFC_7231}#section-6.5.3");

    /// <summary>
    /// Generates a domain-specific HTTP 400 Bad Request ProblemDetails response indicating invalid current password verification.
    /// </summary>
    /// <param name="controller">The controller instance.</param>
    /// <param name="detail">Detailed description of the password validation failure.</param>
    /// <returns>An <see cref="ActionResult"/> configured with custom Hermes problem type for wrong current password.</returns>
    public static ActionResult WrongCurrentPasswordProblem(this ControllerBase controller, string detail) =>
        controller.Problem(
            detail: detail,
            statusCode: StatusCodes.Status400BadRequest,
            title: "Invalid current password",
            type: HermesProblemTypeConstants.WRONG_CURRENT_PASSWORD);

    /// <summary>
    /// Generates an HTTP 409 Conflict ProblemDetails response when another user already has the email address.
    /// </summary>
    /// <param name="controller">The controller instance.</param>
    /// <param name="detail">Detailed description including the email address.</param>
    /// <returns>An <see cref="ActionResult"/> configured with the custom Hermes problem type.</returns>
    public static ActionResult EmailAlreadyExistsProblem(this ControllerBase controller, string detail) =>
        controller.Problem(
            detail: detail,
            statusCode: StatusCodes.Status409Conflict,
            title: "Email already exists",
            type: HermesProblemTypeConstants.EMAIL_ALREADY_EXISTS);

    /// <summary>
    /// Generates an HTTP 400 response for a link for a new password that does not work any more. Not 401, because the website
    /// would then treat the session as ended.
    /// </summary>
    /// <param name="controller">The controller instance.</param>
    /// <param name="detail">Detailed description.</param>
    /// <returns>An <see cref="ActionResult"/> configured as HTTP 400 ProblemDetails.</returns>
    public static ActionResult PasswordResetLinkInvalidProblem(this ControllerBase controller, string detail) =>
        controller.Problem(
            detail: detail,
            statusCode: StatusCodes.Status400BadRequest,
            title: "Password reset link invalid",
            type: HermesProblemTypeConstants.PASSWORD_RESET_LINK_INVALID);

    /// <summary>
    /// Generates an HTTP 409 Conflict ProblemDetails response when a code is requested for an address that is already verified.
    /// </summary>
    /// <param name="controller">The controller instance.</param>
    /// <param name="detail">Detailed description of the conflict.</param>
    /// <returns>An <see cref="ActionResult"/> configured with the custom Hermes problem type.</returns>
    public static ActionResult EmailAlreadyVerifiedProblem(this ControllerBase controller, string detail) =>
        controller.Problem(
            detail: detail,
            statusCode: StatusCodes.Status409Conflict,
            title: "Email already verified",
            type: HermesProblemTypeConstants.EMAIL_ALREADY_VERIFIED);

    /// <summary>
    /// Generates an HTTP 403 Forbidden ProblemDetails response for actions that require a verified email address.
    /// </summary>
    /// <param name="controller">The controller instance.</param>
    /// <param name="detail">Detailed description of what requires verification.</param>
    /// <returns>An <see cref="ActionResult"/> configured with the custom Hermes problem type.</returns>
    public static ActionResult EmailNotVerifiedProblem(this ControllerBase controller, string detail) =>
        controller.Problem(
            detail: detail,
            statusCode: StatusCodes.Status403Forbidden,
            title: "Email not verified",
            type: HermesProblemTypeConstants.EMAIL_NOT_VERIFIED);

    /// <summary>
    /// Generates an HTTP 409 Conflict ProblemDetails response when a user already has the maximum number of subscriptions.
    /// </summary>
    /// <param name="controller">The controller instance.</param>
    /// <param name="detail">Detailed description including the limit.</param>
    /// <returns>An <see cref="ActionResult"/> configured with the custom Hermes problem type.</returns>
    public static ActionResult SubscriptionLimitReachedProblem(this ControllerBase controller, string detail) =>
        controller.Problem(
            detail: detail,
            statusCode: StatusCodes.Status409Conflict,
            title: "Subscription limit reached",
            type: HermesProblemTypeConstants.SUBSCRIPTION_LIMIT_REACHED);

    /// <summary>
    /// Generates an HTTP 429 Too Many Requests ProblemDetails response with a <c>Retry-After</c> header (seconds, rounded up)
    /// when too many verification mails were sent recently.
    /// </summary>
    /// <param name="controller">The controller instance.</param>
    /// <param name="detail">Detailed description of the limit.</param>
    /// <param name="retryAfter">How long to wait until the next mail may be sent.</param>
    /// <returns>An <see cref="ActionResult"/> configured with the custom Hermes problem type.</returns>
    public static ActionResult VerificationMailLimitReachedProblem(this ControllerBase controller, string detail, TimeSpan retryAfter) =>
        controller.TooManyRequestsProblem(
            detail, retryAfter, "Too many verification emails", HermesProblemTypeConstants.VERIFICATION_MAIL_LIMIT_REACHED);

    /// <summary>
    /// Generates an HTTP 429 Too Many Requests ProblemDetails response with a <c>Retry-After</c> header (seconds, rounded up)
    /// when the daily limit for live news searches is reached.
    /// </summary>
    /// <param name="controller">The controller instance.</param>
    /// <param name="detail">Detailed description of the limit.</param>
    /// <param name="retryAfter">How long to wait until the limit is reset.</param>
    /// <returns>An <see cref="ActionResult"/> configured with the custom Hermes problem type.</returns>
    public static ActionResult NewsPreviewLimitReachedProblem(this ControllerBase controller, string detail, TimeSpan retryAfter) =>
        controller.TooManyRequestsProblem(
            detail, retryAfter, "Live search limit reached", HermesProblemTypeConstants.NEWS_PREVIEW_LIMIT_REACHED);

    /// <summary>
    /// Generates an HTTP 503 Service Unavailable ProblemDetails response for a live news search that failed because the news
    /// API did not work or its key is missing.
    /// </summary>
    /// <param name="controller">The controller instance.</param>
    /// <param name="detail">Description for the caller. The reason is only in the log.</param>
    /// <returns>An <see cref="ActionResult"/> configured with the custom Hermes problem type.</returns>
    public static ActionResult NewsSearchUnavailableProblem(this ControllerBase controller, string detail) =>
        controller.Problem(
            detail: detail,
            statusCode: StatusCodes.Status503ServiceUnavailable,
            title: "Live search unavailable",
            type: HermesProblemTypeConstants.NEWS_SEARCH_UNAVAILABLE);

    /// <summary>
    /// Generates an HTTP 400 Bad Request ProblemDetails response for a live news search or an active subscription that needs
    /// a keyword.
    /// </summary>
    /// <param name="controller">The controller instance.</param>
    /// <param name="detail">Description of what is possible without a keyword.</param>
    /// <returns>An <see cref="ActionResult"/> configured with the custom Hermes problem type.</returns>
    public static ActionResult NewsKeywordRequiredProblem(this ControllerBase controller, string detail) =>
        controller.Problem(
            detail: detail,
            statusCode: StatusCodes.Status400BadRequest,
            title: "Keyword required",
            type: HermesProblemTypeConstants.NEWS_KEYWORD_REQUIRED);

    /// <summary>
    /// Generates an HTTP 400 Bad Request ProblemDetails response for a live news search or an active subscription with
    /// languages or countries that are not supported.
    /// </summary>
    /// <param name="controller">The controller instance.</param>
    /// <param name="detail">Description of the problem.</param>
    /// <returns>An <see cref="ActionResult"/> configured with the custom Hermes problem type.</returns>
    public static ActionResult UnsupportedNewsFilterProblem(this ControllerBase controller, string detail) =>
        controller.Problem(
            detail: detail,
            statusCode: StatusCodes.Status400BadRequest,
            title: "Unsupported filter",
            type: HermesProblemTypeConstants.UNSUPPORTED_NEWS_FILTER);

    private static ActionResult TooManyRequestsProblem(
        this ControllerBase controller, string detail, TimeSpan retryAfter, string title, string type)
    {
        int retryAfterSeconds = Math.Max(1, (int)Math.Ceiling(retryAfter.TotalSeconds));
        controller.Response.Headers.RetryAfter = retryAfterSeconds.ToString(CultureInfo.InvariantCulture);

        return controller.Problem(detail: detail, statusCode: StatusCodes.Status429TooManyRequests, title: title, type: type);
    }
}
