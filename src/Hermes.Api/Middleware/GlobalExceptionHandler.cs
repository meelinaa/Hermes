using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Mvc;
using Serilog;

using Hermes.Api.Constants;
using Hermes.Domain.Exceptions;

namespace Hermes.Api.Middleware;

/// <summary>
/// Converts unhandled exceptions to RFC 7807 problem responses. ASP.NET Core handles requests that the client canceled
/// itself, so they do not get here.
/// </summary>
public sealed class GlobalExceptionHandler(IProblemDetailsService problemDetailsService) : IExceptionHandler
{
    /// <inheritdoc />
    public async ValueTask<bool> TryHandleAsync(HttpContext httpContext, Exception exception, CancellationToken cancellationToken)
    {
        // More specific types must come before DomainException, which covers all other domain errors.
        ProblemDetails problem = exception switch
        {
            EmailAlreadyExistsException => new ProblemDetails
            {
                Type = HermesProblemTypeConstants.EMAIL_ALREADY_EXISTS,
                Title = "Email already exists",
                Status = StatusCodes.Status409Conflict
            },
            UserNotFoundException => CreateProblem(StatusCodes.Status404NotFound, "User not found."),
            NewsletterSubscriptionNotFoundException => CreateProblem(StatusCodes.Status404NotFound, "Newsletter subscription not found."),
            NewsletterSubscriptionAccessDeniedException => CreateProblem(StatusCodes.Status403Forbidden, "Newsletter subscription access denied."),
            DomainException => CreateProblem(StatusCodes.Status400BadRequest, exception.Message),
            _ => CreateProblem(StatusCodes.Status500InternalServerError, "An error occurred.")
        };

        if (problem.Status == StatusCodes.Status500InternalServerError)
            Log.Error(exception, "Unhandled exception");

        httpContext.Response.ContentType = "application/problem+json";
        httpContext.Response.StatusCode = problem.Status!.Value;
        await problemDetailsService.WriteAsync(new ProblemDetailsContext { HttpContext = httpContext, ProblemDetails = problem });
        return true;
    }

    private static ProblemDetails CreateProblem(int status, string title) => new() { Status = status, Title = title };
}
