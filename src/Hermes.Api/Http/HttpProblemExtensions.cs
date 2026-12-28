namespace Hermes.Api.Http;

/// <summary>
/// Creates responses for general HTTP errors as problem details. Errors of the use cases have their own types, see
/// <see cref="ApiProblemResultExtensions"/>.
/// </summary>
public static class HttpProblemExtensions
{
    private const string RFC_7231 = "https://tools.ietf.org/html/rfc7231";

    /// <summary>
    /// Creates a response with the status code 400: the request is not valid.
    /// </summary>
    /// <param name="controller">The controller that responds.</param>
    /// <param name="detail">What is wrong.</param>
    /// <returns>The response.</returns>
    public static ActionResult BadRequestProblem(this ControllerBase controller, string detail) =>
        controller.Problem(detail, statusCode: StatusCodes.Status400BadRequest, title: "Bad Request", type: $"{RFC_7231}#section-6.5.1");

    /// <summary>
    /// Creates a response with the status code 401: nobody is signed in, or the credentials are wrong.
    /// </summary>
    /// <param name="controller">The controller that responds.</param>
    /// <param name="detail">The reason, or <see langword="null"/>.</param>
    /// <returns>The response.</returns>
    public static ActionResult UnauthorizedProblem(this ControllerBase controller, string? detail = null) =>
        controller.Problem(detail, statusCode: StatusCodes.Status401Unauthorized, title: "Unauthorized", type: $"{RFC_7231}#section-6.5.2");

    /// <summary>
    /// Creates a response with the status code 403: the user is not allowed to do this.
    /// </summary>
    /// <param name="controller">The controller that responds.</param>
    /// <param name="detail">The reason, or <see langword="null"/>.</param>
    /// <returns>The response.</returns>
    public static ActionResult ForbiddenProblem(this ControllerBase controller, string? detail = null) =>
        controller.Problem(detail, statusCode: StatusCodes.Status403Forbidden, title: "Forbidden", type: $"{RFC_7231}#section-6.5.3");

    /// <summary>
    /// Creates a response with the status code 404: what the client asks for does not exist.
    /// </summary>
    /// <param name="controller">The controller that responds.</param>
    /// <param name="detail">What is missing, or <see langword="null"/>.</param>
    /// <returns>The response.</returns>
    public static ActionResult NotFoundProblem(this ControllerBase controller, string? detail = null) =>
        controller.Problem(detail, statusCode: StatusCodes.Status404NotFound, title: "Not Found", type: $"{RFC_7231}#section-6.5.4");
}
