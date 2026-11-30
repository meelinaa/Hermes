using FluentValidation.TestHelper;
using Hermes.Api.Validators.Auth;
using Hermes.Application.DTOs.Login;
using Xunit;

namespace Hermes.UnitTests.Api.Validation;

public sealed class LoginRequestValidatorTests
{
    private readonly LoginRequestValidator _sut = new();

    // [R]IGHT: Valid login request with non-empty email and password passes validation
    [Fact]
    public void Should_NotHaveError_When_RequestIsValid()
    {
        // Arrange
        LoginRequestDto request = new() { Email = "user@example.com", Password = "ValidPassword" };

        // Act
        TestValidationResult<LoginRequestDto> result = _sut.TestValidate(request);

        // Assert
        result.ShouldNotHaveAnyValidationErrors();
    }

    // [B]OUNDARY: Null, empty, or whitespace email produces validation error
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void Should_HaveError_When_EmailIsMissing(string? invalidEmail)
    {
        // Arrange
        LoginRequestDto request = new() { Email = invalidEmail!, Password = "ValidPassword" };

        // Act
        TestValidationResult<LoginRequestDto> result = _sut.TestValidate(request);

        // Assert
        result.ShouldHaveValidationErrorFor(x => x.Email);
    }

    // [B]OUNDARY: Null, empty, or whitespace Password produces validation error
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void Should_HaveError_When_PasswordIsMissing(string? invalidPassword)
    {
        // Arrange
        LoginRequestDto request = new() { Email = "user@example.com", Password = invalidPassword! };

        // Act
        TestValidationResult<LoginRequestDto> result = _sut.TestValidate(request);

        // Assert
        result.ShouldHaveValidationErrorFor(x => x.Password);
    }
}


