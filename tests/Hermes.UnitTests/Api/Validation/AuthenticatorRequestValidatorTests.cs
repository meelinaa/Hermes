using FluentValidation.TestHelper;
using Hermes.Api.Validators.Auth;
using Hermes.Api.Validators.Users;
using Hermes.Application.DTOs.Authenticator;
using Hermes.Application.DTOs.Login;
using Xunit;

namespace Hermes.UnitTests.Api.Validation;

/// <summary>
/// The requests of two-factor sign-in, and the code when signing in.
/// </summary>
public sealed class AuthenticatorRequestValidatorTests
{
    /// <summary>
    /// A recovery code with dashes and spaces still fits. Much longer texts are rejected before they are checked.
    /// </summary>
    [Theory]
    [InlineData(null, true)]
    [InlineData("123456", true)]
    [InlineData(" abcd - efgh - ijkl - mnop    ", true)]
    [InlineData("123456789012345678901234567890123", false)]
    public void Login_Should_LimitCode(string? code, bool isValid)
    {
        TestValidationResult<LoginRequestDto> result = new LoginRequestValidator()
            .TestValidate(new LoginRequestDto { Email = "user@example.com", Password = "pw", TwoFactorCode = code });

        Assert.Equal(isValid, result.IsValid);
        if (!isValid)
            result.ShouldHaveValidationErrorFor(request => request.TwoFactorCode);
    }

    [Theory]
    [InlineData("", false)]
    [InlineData("pw", true)]
    public void Setup_Should_NeedPassword(string password, bool isValid) =>
        Assert.Equal(isValid, new AuthenticatorSetupRequestValidator().TestValidate(new AuthenticatorSetupRequestDto { CurrentPassword = password }).IsValid);

    [Theory]
    [InlineData("", false)]
    [InlineData("123456", true)]
    [InlineData("12345678901234567890123456789012", true)]
    [InlineData("123456789012345678901234567890123", false)]
    public void Activation_Should_NeedCodeOfSensibleLength(string code, bool isValid) =>
        Assert.Equal(isValid, new AuthenticatorCodeRequestValidator().TestValidate(new AuthenticatorCodeRequestDto { Code = code }).IsValid);

    [Theory]
    [InlineData("pw", "123456", true)]
    [InlineData("", "123456", false)]
    [InlineData("pw", "", false)]
    [InlineData("pw", "123456789012345678901234567890123", false)]
    public void Confirmation_Should_NeedPasswordAndCode(string password, string code, bool isValid) =>
        Assert.Equal(
            isValid,
            new AuthenticatorConfirmationRequestValidator().TestValidate(new AuthenticatorConfirmationRequestDto { CurrentPassword = password, Code = code }).IsValid);
}
