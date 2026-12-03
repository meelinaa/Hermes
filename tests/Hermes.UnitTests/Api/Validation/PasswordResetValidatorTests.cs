using Hermes.Api.Validators.Auth;
using Hermes.Application.DTOs.Login;
using Xunit;

namespace Hermes.UnitTests.Api.Validation;

/// <summary>
/// Validation of "forgot password". The rules for the new password are in <see cref="NewPasswordValidationTests"/>.
/// </summary>
public sealed class PasswordResetValidatorTests
{
    private const string TOKEN = "AbCdEfGhIjKlMnOpQrStUvWxYz0123456789-_abcde";

    [Theory]
    [InlineData("erika@example.test", true)]
    [InlineData("Erika@Example.TEST", true)]
    [InlineData("", false)]
    [InlineData("erika", false)]
    [InlineData("erika@", false)]
    public void MailRequest_Should_NeedAnAddress(string email, bool isValid) =>
        Assert.Equal(isValid, new PasswordResetMailRequestValidator().Validate(new PasswordResetMailRequestDto { Email = email }).IsValid);

    [Fact]
    public void MailRequest_Should_RejectTooLongAddress() =>
        Assert.False(new PasswordResetMailRequestValidator().Validate(
            new PasswordResetMailRequestDto { Email = new string('a', 245) + "@example.de" }).IsValid);

    /// <summary>
    /// The secret has 43 characters of Base64Url (32 random bytes).
    /// </summary>
    [Theory]
    [InlineData(TOKEN, 1, true)]
    [InlineData(TOKEN, 0, false)]
    [InlineData("", 1, false)]
    [InlineData("AbCdEfGhIjKlMnOpQrStUvWxYz0123456789-_abcd", 1, false)]
    [InlineData("AbCdEfGhIjKlMnOpQrStUvWxYz0123456789-_abcdef", 1, false)]
    [InlineData("AbCdEfGhIjKlMnOpQrStUvWxYz0123456789+/abcde", 1, false)]
    [InlineData("AbCdEfGhIjKlMnOpQrStUvWxYz0123456789 _abcde", 1, false)]
    public void Reset_Should_NeedUserAndSecret(string token, int userId, bool isValid) =>
        Assert.Equal(isValid, new PasswordResetRequestValidator().Validate(
            new PasswordResetRequestDto { UserId = userId, Token = token, NewPassword = "Neues_Passwort1!" }).IsValid);
}
