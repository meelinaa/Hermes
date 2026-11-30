using Hermes.Api.Constants;
using Hermes.Api.Middleware;
using Hermes.Domain.Exceptions;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.WebUtilities;
using Moq;
using Xunit;

namespace Hermes.UnitTests.Api.Middleware;

/// <summary>
/// Contains unit tests for <see cref="GlobalExceptionHandler"/>: the status code and content of the response for each
/// exception.
/// </summary>
public sealed class GlobalExceptionHandlerTests
{
    private const string MESSAGE = "The message";

    private sealed class OtherDomainException(string message) : DomainException(message);

    private static async Task<(HttpResponse Response, ProblemDetails Problem)> HandleAsync(Exception exception)
    {
        ProblemDetails? problem = null;
        Mock<IProblemDetailsService> writer = new();
        writer.Setup(service => service.WriteAsync(It.IsAny<ProblemDetailsContext>()))
            .Callback((ProblemDetailsContext context) => problem = context.ProblemDetails)
            .Returns(ValueTask.CompletedTask);
        DefaultHttpContext httpContext = new();

        Assert.True(await new GlobalExceptionHandler(writer.Object).TryHandleAsync(httpContext, exception, CancellationToken.None));
        return (httpContext.Response, Assert.IsType<ProblemDetails>(problem));
    }

    /// <summary>
    /// Tests domain errors. The more specific ones have their own status and title. All others are 400 and use their message
    /// as the title.
    /// </summary>
    [Theory]
    [InlineData(typeof(UserNotFoundException), StatusCodes.Status404NotFound, "User not found.")]
    [InlineData(typeof(DomainValidationException), StatusCodes.Status400BadRequest, MESSAGE)]
    [InlineData(typeof(InvalidEmailException), StatusCodes.Status400BadRequest, MESSAGE)]
    [InlineData(typeof(OtherDomainException), StatusCodes.Status400BadRequest, MESSAGE)]
    public async Task TryHandleAsync_Should_ReturnStatusAndTitle_When_DomainErrorOccurs(Type exceptionType, int status, string title)
    {
        Exception exception = (Exception)Activator.CreateInstance(exceptionType, MESSAGE)!;

        (HttpResponse response, ProblemDetails problem) = await HandleAsync(exception);

        Assert.Equal((status, "application/problem+json"), (response.StatusCode, response.ContentType));
        Assert.Equal(((int?)status, title, null, null), (problem.Status, problem.Title, problem.Detail, problem.Type));
    }

    /// <summary>
    /// Tests that an email address of another user has its own problem type, so the frontend can explain it (F16). This
    /// handles changing the address, and two users who register it at the same time.
    /// </summary>
    [Fact]
    public async Task TryHandleAsync_Should_ReturnProblemType_When_EmailAlreadyExists()
    {
        (HttpResponse response, ProblemDetails problem) = await HandleAsync(new EmailAlreadyExistsException());

        Assert.Equal(StatusCodes.Status409Conflict, response.StatusCode);
        Assert.Equal((HermesProblemTypeConstants.EMAIL_ALREADY_EXISTS, "Email already exists"), (problem.Type, problem.Title));
    }

    /// <summary>
    /// Tests that requests that cannot be read are not reported as errors of the API, e.g. if they are too large (H10).
    /// </summary>
    [Theory]
    [InlineData(StatusCodes.Status400BadRequest)]
    [InlineData(StatusCodes.Status413PayloadTooLarge)]
    public async Task TryHandleAsync_Should_ReturnStatus_When_RequestCannotBeRead(int status)
    {
        (HttpResponse response, ProblemDetails problem) = await HandleAsync(new BadHttpRequestException("Details", status));

        Assert.Equal((status, (int?)status), (response.StatusCode, problem.Status));
        Assert.Equal((ReasonPhrases.GetReasonPhrase(status), null), (problem.Title, problem.Detail));
    }

    /// <summary>
    /// Tests that unexpected errors do not reveal any details.
    /// </summary>
    [Fact]
    public async Task TryHandleAsync_Should_HideDetails_When_ErrorIsUnexpected()
    {
        (HttpResponse response, ProblemDetails problem) = await HandleAsync(new InvalidOperationException("Secret connection string"));

        Assert.Equal(StatusCodes.Status500InternalServerError, response.StatusCode);
        Assert.Equal(
            ((int?)StatusCodes.Status500InternalServerError, "An error occurred.", null, null),
            (problem.Status, problem.Title, problem.Detail, problem.Type));
    }
}
