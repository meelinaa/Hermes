using FluentValidation;
using FluentValidation.Results;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Abstractions;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Options;
using Moq;
using Xunit;

using Hermes.Api.Filters;
using Hermes.Api.Validators.Auth;

namespace Hermes.UnitTests.Api.Filters;

public sealed class AutoValidationFilterEdgeCaseTests
{
    private static readonly IOptions<ApiBehaviorOptions> _options = Options.Create(new ApiBehaviorOptions
    {
        InvalidModelStateResponseFactory = context => new BadRequestObjectResult(new ValidationProblemDetails(context.ModelState))
    });

    public sealed class DummyDto { }

    private static ActionExecutingContext CreateContext(object? argument, IServiceProvider serviceProvider)
    {
        DefaultHttpContext httpContext = new() { RequestServices = serviceProvider };
        ActionContext actionContext = new(httpContext, new RouteData(), new ActionDescriptor());
        ActionExecutingContext context = new(
            actionContext,
            new List<IFilterMetadata>(),
            new Dictionary<string, object?>(),
            new object());

        if (argument != null)
        {
            context.ActionArguments["dummy"] = argument;
        }

        return context;
    }

    // [B]OUNDARY: Null action arguments bypass validation and proceed to next delegate
    [Fact]
    public async Task OnActionExecutionAsync_Should_CallNext_When_ArgumentIsNull()
    {
        // Arrange
        AutoValidationFilter sut = new(_options);
        Mock<IServiceProvider> serviceProviderMock = new();
        ActionExecutingContext context = CreateContext(null, serviceProviderMock.Object);
        bool nextCalled = false;
        ActionExecutionDelegate next = () =>
        {
            nextCalled = true;
            return Task.FromResult(new ActionExecutedContext(context, new List<IFilterMetadata>(), new object()));
        };

        // Act
        await sut.OnActionExecutionAsync(context, next);

        // Assert
        Assert.True(nextCalled);
        Assert.Null(context.Result);
    }

    // [B]OUNDARY: Action argument without registered FluentValidation validator proceeds to next delegate
    [Fact]
    public async Task OnActionExecutionAsync_Should_CallNext_When_ValidatorIsNotFound()
    {
        // Arrange
        AutoValidationFilter sut = new(_options);
        Mock<IServiceProvider> serviceProviderMock = new();
        serviceProviderMock.Setup(x => x.GetService(typeof(IValidator<DummyDto>))).Returns((object?)null);

        ActionExecutingContext context = CreateContext(new DummyDto(), serviceProviderMock.Object);
        bool nextCalled = false;
        ActionExecutionDelegate next = () =>
        {
            nextCalled = true;
            return Task.FromResult(new ActionExecutedContext(context, new List<IFilterMetadata>(), new object()));
        };

        // Act
        await sut.OnActionExecutionAsync(context, next);

        // Assert
        Assert.True(nextCalled);
        Assert.Null(context.Result);
    }

    // [R]IGHT: Successful validation proceeds to next delegate with valid model state
    [Fact]
    public async Task OnActionExecutionAsync_Should_CallNext_When_ValidationSucceeds()
    {
        // Arrange
        AutoValidationFilter sut = new(_options);
        DummyDto dummyDto = new();

        Mock<IValidator<DummyDto>> validatorMock = new();
        validatorMock.Setup(x => x.ValidateAsync(It.IsAny<IValidationContext>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ValidationResult());

        Mock<IServiceProvider> serviceProviderMock = new();
        serviceProviderMock.Setup(x => x.GetService(typeof(IValidator<DummyDto>)))
            .Returns(validatorMock.Object);

        ActionExecutingContext context = CreateContext(dummyDto, serviceProviderMock.Object);
        bool nextCalled = false;
        ActionExecutionDelegate next = () =>
        {
            nextCalled = true;
            return Task.FromResult(new ActionExecutedContext(context, new List<IFilterMetadata>(), new object()));
        };

        // Act
        await sut.OnActionExecutionAsync(context, next);

        // Assert
        Assert.True(nextCalled);
        Assert.Null(context.Result);
        Assert.True(context.ModelState.IsValid);
    }

    // [E]RROR: Validation failure short-circuits pipeline with HTTP 400 BadRequest ValidationProblemDetails
    [Fact]
    public async Task OnActionExecutionAsync_Should_ShortCircuitWithBadRequest_When_ValidationFails()
    {
        // Arrange
        AutoValidationFilter sut = new(_options);
        DummyDto dummyDto = new();

        ValidationResult validationResult = new(new[]
        {
            new ValidationFailure("Property", "Error message")
        });

        Mock<IValidator<DummyDto>> validatorMock = new();
        validatorMock.Setup(x => x.ValidateAsync(It.IsAny<IValidationContext>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(validationResult);

        Mock<IServiceProvider> serviceProviderMock = new();
        serviceProviderMock.Setup(x => x.GetService(typeof(IValidator<DummyDto>)))
            .Returns(validatorMock.Object);

        ActionExecutingContext context = CreateContext(dummyDto, serviceProviderMock.Object);
        bool nextCalled = false;
        ActionExecutionDelegate next = () =>
        {
            nextCalled = true;
            return Task.FromResult(new ActionExecutedContext(context, new List<IFilterMetadata>(), new object()));
        };

        // Act
        await sut.OnActionExecutionAsync(context, next);

        // Assert
        Assert.False(nextCalled, "next delegate should not be called when validation fails");
        Assert.False(context.ModelState.IsValid);

        BadRequestObjectResult? badRequestResult = context.Result as BadRequestObjectResult;
        Assert.NotNull(badRequestResult);

        ValidationProblemDetails? problemDetails = badRequestResult.Value as ValidationProblemDetails;
        Assert.NotNull(problemDetails);
        Assert.True(problemDetails.Errors.ContainsKey("Property"));
        Assert.Equal("Error message", problemDetails.Errors["Property"][0]);
    }
}
