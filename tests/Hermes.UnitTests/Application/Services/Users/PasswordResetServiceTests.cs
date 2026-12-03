using Hermes.UnitTests.TestHelpers;
using FluentResults;
using Hermes.Application.DTOs.User;
using Hermes.Application.Errors;
using Hermes.Application.Ports.Outbound.Messaging;
using Hermes.Application.Ports.Outbound.Persistence;
using Hermes.Application.Ports.Outbound.Security;
using Hermes.Application.Services.Users;
using Hermes.Domain.Entities;
using Hermes.Domain.ValueObjects;
using Microsoft.Extensions.Time.Testing;
using Moq;
using Xunit;

namespace Hermes.UnitTests.Application.Services.Users;

/// <summary>
/// "Forgot password" in the API (<see cref="PasswordResetService"/>). The database part is tested with MySQL in
/// <c>PasswordResetIntegrationTests</c>.
/// </summary>
public sealed class PasswordResetServiceTests
{
    private static readonly DateTime Now = new(2026, 12, 3, 12, 0, 0, DateTimeKind.Utc);
    private const string TOKEN = "AbCdEfGhIjKlMnOpQrStUvWxYz0123456789-_abcde";

    private readonly Mock<IUserPorts> _users = new();
    private readonly Mock<IPasswordResetMailJobService> _jobs = new();
    private readonly Mock<IPasswordHasher> _passwords = new();

    private PasswordResetService CreateSut()
    {
        Mock<IPasswordResetTokenHasher> hasher = new();
        hasher.Setup(h => h.Hash(It.IsAny<UserId>(), It.IsAny<string>())).Returns((UserId user, string token) => $"{user.Value}:{token}".ToUpperInvariant());
        _passwords.Setup(p => p.HashPassword(It.IsAny<string>())).Returns((string password) => $"bcrypt({password})");
        return new PasswordResetService(_users.Object, _users.Object, _jobs.Object, hasher.Object, _passwords.Object, new FakeTimeProvider(Now));
    }

    [Fact]
    public async Task RequestAsync_Should_QueueMailForAccount()
    {
        _users.Setup(u => u.GetUserByEmailAsync("erika@example.test", It.IsAny<CancellationToken>()))
            .ReturnsAsync(new UserScopeDto { UserId = 42 });

        await CreateSut().RequestAsync(Email.Parse("erika@example.test"));

        _jobs.Verify(j => j.EnqueueSendPasswordResetMail(new UserId(42)), Times.Once);
    }

    /// <summary>
    /// Without an account, a job that does nothing is queued, so both answers take the same time.
    /// </summary>
    [Fact]
    public async Task RequestAsync_Should_QueueEmptyJob_When_ThereIsNoAccount()
    {
        await CreateSut().RequestAsync(Email.Parse("nobody@example.test"));

        _jobs.Verify(j => j.EnqueueSendPasswordResetMail(null), Times.Once);
        _jobs.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task ResetAsync_Should_SetPassword_When_LinkIsRight()
    {
        // Arrange
        SetUser(hash: $"42:{TOKEN}".ToUpperInvariant(), expiresAtUtc: Now.AddMinutes(1));
        _users.Setup(u => u.TryCompletePasswordResetAsync(new UserId(42), $"42:{TOKEN}".ToUpperInvariant(), "bcrypt(Neues_Passwort1!)", Now, It.IsAny<CancellationToken>()))
            .ReturnsAsync(true);

        // Act
        Result result = await CreateSut().ResetAsync(new UserId(42), TOKEN, "Neues_Passwort1!");

        // Assert
        Assert.True(result.IsSuccess);
    }

    [Theory]
    [InlineData("wrong", 1)]
    [InlineData(TOKEN, 0)]
    [InlineData(TOKEN, -1)]
    public async Task ResetAsync_Should_Fail_When_LinkIsWrongOrExpired(string token, int minutesLeft)
    {
        // Arrange
        SetUser(hash: $"42:{TOKEN}".ToUpperInvariant(), expiresAtUtc: Now.AddMinutes(minutesLeft));

        // Act
        Result result = await CreateSut().ResetAsync(new UserId(42), token, "Neues_Passwort1!");

        // Assert
        Assert.IsType<InvalidPasswordResetLinkError>(Assert.Single(result.Errors));
        _users.Verify(u => u.TryCompletePasswordResetAsync(It.IsAny<UserId>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<DateTime>(), It.IsAny<CancellationToken>()), Times.Never);
        _passwords.Verify(p => p.HashPassword(It.IsAny<string>()), Times.Never);
    }

    [Fact]
    public async Task ResetAsync_Should_Fail_When_ThereIsNoLink()
    {
        SetUser(hash: null, expiresAtUtc: null);

        Result result = await CreateSut().ResetAsync(new UserId(42), TOKEN, "Neues_Passwort1!");

        Assert.IsType<InvalidPasswordResetLinkError>(Assert.Single(result.Errors));
    }

    [Fact]
    public async Task ResetAsync_Should_Fail_When_UserDoesNotExist()
    {
        Result result = await CreateSut().ResetAsync(new UserId(42), TOKEN, "Neues_Passwort1!");

        Assert.IsType<InvalidPasswordResetLinkError>(Assert.Single(result.Errors));
    }

    /// <summary>
    /// Another request with the same link, or a newer link, came first. Then this one must not set its password.
    /// </summary>
    [Fact]
    public async Task ResetAsync_Should_Fail_When_LinkWasUsedMeanwhile()
    {
        SetUser(hash: $"42:{TOKEN}".ToUpperInvariant(), expiresAtUtc: Now.AddMinutes(30));
        _users.Setup(u => u.TryCompletePasswordResetAsync(It.IsAny<UserId>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<DateTime>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(false);

        Result result = await CreateSut().ResetAsync(new UserId(42), TOKEN, "Neues_Passwort1!");

        Assert.IsType<InvalidPasswordResetLinkError>(Assert.Single(result.Errors));
    }

    private void SetUser(string? hash, DateTime? expiresAtUtc) =>
        _users.Setup(u => u.GetUserEntityByIdAsync(new UserId(42), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new User
            {
                Id = new UserId(42),
                Email = Email.Parse("erika@example.test"),
                PasswordResetTokenHash = hash,
                PasswordResetExpiresAtUtc = expiresAtUtc,
            });
}
