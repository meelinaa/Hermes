using Hermes.Api.Validators.Auth;
using Hermes.Application.DTOs.Login;
using Xunit;

namespace Hermes.UnitTests.Api.Validation;

public sealed class RefreshRequestValidatorTests
{
    [Theory]
    [InlineData(null, false)]
    [InlineData("", false)]
    [InlineData(" ", false)]
    [InlineData("token", true)]
    public void RefreshToken_Should_NotBeEmpty(string? refreshToken, bool isValid) =>
        Assert.Equal(isValid, new RefreshRequestValidator().Validate(new RefreshRequestDto { RefreshToken = refreshToken! }).IsValid);
}
