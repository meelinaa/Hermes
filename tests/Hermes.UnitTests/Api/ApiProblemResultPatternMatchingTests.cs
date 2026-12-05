namespace Hermes.UnitTests.Api;

public sealed class ApiProblemResultPatternMatchingTests
{
    private sealed class TestController : ControllerBase
    {
    }

    private readonly TestController _controller = new();

    [Fact]
    public void ToProblemResult_DuplicateEmailError_Returns_Conflict409_With_CustomType()
    {
        DuplicateEmailError error = new DuplicateEmailError("test@hermes.dev");
        ActionResult result = _controller.ToProblemResult(error);

        ObjectResult objectResult = Assert.IsType<ObjectResult>(result);
        Assert.Equal(StatusCodes.Status409Conflict, objectResult.StatusCode);
        ProblemDetails problem = Assert.IsType<ProblemDetails>(objectResult.Value);
        Assert.Equal(HermesProblemTypeConstants.EMAIL_ALREADY_EXISTS, problem.Type);
        Assert.Contains("test@hermes.dev", problem.Detail);
    }

    [Fact]
    public void ToProblemResult_InvalidCurrentPasswordError_Returns_BadRequest400_With_CustomType()
    {
        InvalidCurrentPasswordError error = new InvalidCurrentPasswordError();
        ActionResult result = _controller.ToProblemResult(error);

        ObjectResult objectResult = Assert.IsType<ObjectResult>(result);
        Assert.Equal(StatusCodes.Status400BadRequest, objectResult.StatusCode);
        ProblemDetails problem = Assert.IsType<ProblemDetails>(objectResult.Value);
        Assert.Equal(HermesProblemTypeConstants.WRONG_CURRENT_PASSWORD, problem.Type);
    }

    [Fact]
    public void ToProblemResult_UserNotFoundError_Returns_NotFound404()
    {
        UserNotFoundError error = new UserNotFoundError(99);
        ActionResult result = _controller.ToProblemResult(error);

        ObjectResult objectResult = Assert.IsType<ObjectResult>(result);
        Assert.Equal(StatusCodes.Status404NotFound, objectResult.StatusCode);
        ProblemDetails problem = Assert.IsType<ProblemDetails>(objectResult.Value);
        Assert.Equal("Not Found", problem.Title);
    }

    /// <summary>
    /// Tests that the response is the same as for other missing resources, without any details.
    /// </summary>
    [Fact]
    public void ToProblemResult_SubscriptionNotFoundError_Returns_NotFound404_WithoutDetail()
    {
        ActionResult result = _controller.ToProblemResult(new SubscriptionNotFoundError());

        ProblemDetails problem = Assert.IsType<ProblemDetails>(Assert.IsType<ObjectResult>(result).Value);
        Assert.Equal((404, null), (problem.Status, problem.Detail));
    }

    [Fact]
    public void ToProblemResult_InvalidCredentialsError_Returns_Unauthorized401()
    {
        InvalidCredentialsError error = new InvalidCredentialsError();
        ActionResult result = _controller.ToProblemResult(error);

        ObjectResult objectResult = Assert.IsType<ObjectResult>(result);
        Assert.Equal(StatusCodes.Status401Unauthorized, objectResult.StatusCode);
        ProblemDetails problem = Assert.IsType<ProblemDetails>(objectResult.Value);
        Assert.Equal("Unauthorized", problem.Title);
    }

    [Fact]
    public void ToProblemResult_TokenCompromisedError_Returns_Unauthorized401()
    {
        TokenCompromisedError error = new TokenCompromisedError("Token revoked");
        ActionResult result = _controller.ToProblemResult(error);

        ObjectResult objectResult = Assert.IsType<ObjectResult>(result);
        Assert.Equal(StatusCodes.Status401Unauthorized, objectResult.StatusCode);
        ProblemDetails problem = Assert.IsType<ProblemDetails>(objectResult.Value);
        Assert.Equal("Unauthorized", problem.Title);
    }

    [Fact]
    public void ToProblemResult_EmailNotVerifiedError_Returns_Forbidden403_With_CustomType()
    {
        ActionResult result = _controller.ToProblemResult(new EmailNotVerifiedError());

        ObjectResult objectResult = Assert.IsType<ObjectResult>(result);
        Assert.Equal(StatusCodes.Status403Forbidden, objectResult.StatusCode);
        ProblemDetails problem = Assert.IsType<ProblemDetails>(objectResult.Value);
        Assert.Equal(HermesProblemTypeConstants.EMAIL_NOT_VERIFIED, problem.Type);
    }

    [Fact]
    public void ToProblemResult_EmailAlreadyVerifiedError_Returns_Conflict409_With_CustomType()
    {
        ActionResult result = _controller.ToProblemResult(new EmailAlreadyVerifiedError());

        ProblemDetails problem = Assert.IsType<ProblemDetails>(Assert.IsType<ObjectResult>(result).Value);
        Assert.Equal((409, HermesProblemTypeConstants.EMAIL_ALREADY_VERIFIED), (problem.Status, problem.Type));
    }

    [Fact]
    public void ToProblemResult_SubscriptionLimitReachedError_Returns_Conflict409_With_CustomType()
    {
        ActionResult result = _controller.ToProblemResult(new SubscriptionLimitReachedError(10));

        ObjectResult objectResult = Assert.IsType<ObjectResult>(result);
        Assert.Equal(StatusCodes.Status409Conflict, objectResult.StatusCode);
        ProblemDetails problem = Assert.IsType<ProblemDetails>(objectResult.Value);
        Assert.Equal(HermesProblemTypeConstants.SUBSCRIPTION_LIMIT_REACHED, problem.Type);
        Assert.Contains("10", problem.Detail);
    }

    [Theory]
    [InlineData(41.2, "42")]
    [InlineData(60, "60")]
    [InlineData(0.001, "1")]
    [InlineData(86_400, "86400")]
    public void ToProblemResult_VerificationMailLimitReachedError_Returns_429_With_RoundedUp_RetryAfter(double seconds, string expectedRetryAfter)
    {
        TestController controller = new() { ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() } };

        ActionResult result = controller.ToProblemResult(new VerificationMailLimitReachedError(TimeSpan.FromSeconds(seconds)));

        ObjectResult objectResult = Assert.IsType<ObjectResult>(result);
        Assert.Equal(StatusCodes.Status429TooManyRequests, objectResult.StatusCode);
        ProblemDetails problem = Assert.IsType<ProblemDetails>(objectResult.Value);
        Assert.Equal(HermesProblemTypeConstants.VERIFICATION_MAIL_LIMIT_REACHED, problem.Type);
        Assert.Equal(expectedRetryAfter, controller.Response.Headers.RetryAfter.ToString());
    }

    [Fact]
    public void ToProblemResult_NewsSearchUnavailableError_Returns_503_With_CustomType()
    {
        ActionResult result = _controller.ToProblemResult(new NewsSearchUnavailableError());

        ObjectResult objectResult = Assert.IsType<ObjectResult>(result);
        Assert.Equal(StatusCodes.Status503ServiceUnavailable, objectResult.StatusCode);
        ProblemDetails problem = Assert.IsType<ProblemDetails>(objectResult.Value);
        Assert.Equal(HermesProblemTypeConstants.NEWS_SEARCH_UNAVAILABLE, problem.Type);
    }

    [Fact]
    public void ToProblemResult_NewsKeywordRequiredError_Returns_BadRequest400_With_CustomType()
    {
        ActionResult result = _controller.ToProblemResult(new NewsKeywordRequiredError());

        ObjectResult objectResult = Assert.IsType<ObjectResult>(result);
        Assert.Equal(StatusCodes.Status400BadRequest, objectResult.StatusCode);
        ProblemDetails problem = Assert.IsType<ProblemDetails>(objectResult.Value);
        Assert.Equal(HermesProblemTypeConstants.NEWS_KEYWORD_REQUIRED, problem.Type);
    }

    [Fact]
    public void ToProblemResult_UnsupportedNewsFilterError_Returns_BadRequest400_With_CustomType()
    {
        ActionResult result = _controller.ToProblemResult(new UnsupportedNewsFilterError());

        ObjectResult objectResult = Assert.IsType<ObjectResult>(result);
        Assert.Equal(StatusCodes.Status400BadRequest, objectResult.StatusCode);
        ProblemDetails problem = Assert.IsType<ProblemDetails>(objectResult.Value);
        Assert.Equal(HermesProblemTypeConstants.UNSUPPORTED_NEWS_FILTER, problem.Type);
    }

    [Fact]
    public void ToProblemResult_GenericError_Returns_BadRequest400()
    {
        Error error = new Error("Generic validation issue");
        ActionResult result = _controller.ToProblemResult(error);

        ObjectResult objectResult = Assert.IsType<ObjectResult>(result);
        Assert.Equal(StatusCodes.Status400BadRequest, objectResult.StatusCode);
        ProblemDetails problem = Assert.IsType<ProblemDetails>(objectResult.Value);
        Assert.Equal("Bad Request", problem.Title);
    }
}
