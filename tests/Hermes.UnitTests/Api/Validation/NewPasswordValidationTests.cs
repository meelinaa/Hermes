using Hermes.Api.Validators.Auth;
using Hermes.Api.Validators.Users;
using Hermes.Application.DTOs.Login;
using Hermes.Application.DTOs.User;
using Hermes.Infrastructure.Adapters.Outbound.Security;
using Xunit;

namespace Hermes.UnitTests.Api.Validation;

/// <summary>
/// Tests that the same rules apply to passwords when registering and when changing them (M5).
/// </summary>
public sealed class NewPasswordValidationTests
{
    public static TheoryData<string, bool> Passwords => new()
    {
        { "1234567", false },
        { "12345678", true },
        { "       a", true },
        { "        ", false },
        { new string('x', 72), true },
        { new string('x', 73), false },
        { new string('ä', 36), true },
        { new string('ä', 37), false },
        { string.Concat(Enumerable.Repeat("😀", 18)), true },
        { string.Concat(Enumerable.Repeat("😀", 19)), false },
    };

    /// <summary>
    /// Tests the limits: at least 8 characters, not only spaces, and at most 72 bytes. An umlaut has two bytes, an emoji four.
    /// </summary>
    [Theory]
    [MemberData(nameof(Passwords))]
    public void NewPassword_Should_FollowSameRulesEverywhere(string password, bool isValid)
    {
        RegisterUserRequestDto registration = new() { Name = "Name", Email = "test@example.com", Password = password };
        UserProfileUpdateRequestDto update = new()
        {
            Id = 1,
            Name = "Name",
            Email = "test@example.com",
            NewPassword = password,
            CurrentPassword = "current",
        };

        Assert.Equal(isValid, new RegisterUserRequestValidator().Validate(registration).IsValid);
        Assert.Equal(isValid, new UserProfileUpdateRequestValidator().Validate(update).IsValid);
        Assert.Equal(isValid, new PasswordResetRequestValidator().Validate(
            new PasswordResetRequestDto { UserId = 1, Token = new string('a', 43), NewPassword = password }).IsValid);
    }

    /// <summary>
    /// Shows the reason for the limit: BCrypt ignores everything after 72 bytes, so any ending would be accepted.
    /// </summary>
    [Fact]
    public void BCrypt_Should_IgnoreEverythingAfter72Bytes()
    {
        BCryptPasswordHasher hasher = new();
        string start = new('x', 72);

        string hash = hasher.HashPassword(start + "secret ending");

        Assert.True(hasher.VerifyPassword(start + "other ending", hash));
        Assert.False(hasher.VerifyPassword(start[1..] + "secret ending", hash));
    }
}
