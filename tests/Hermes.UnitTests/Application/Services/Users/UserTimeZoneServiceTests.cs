using FluentResults;
using Hermes.Application.Errors;
using Hermes.Application.Ports.Outbound.Persistence;
using Hermes.Application.Services.Users;
using Hermes.Domain.ValueObjects;
using Microsoft.Extensions.Time.Testing;
using Moq;
using Xunit;

namespace Hermes.UnitTests.Application.Services.Users;

/// <summary>
/// Changing the time zone of a user (<see cref="UserTimeZoneService"/>).
/// </summary>
public sealed class UserTimeZoneServiceTests
{
    private static readonly DateTime _now = new(2026, 12, 3, 12, 0, 0, DateTimeKind.Utc);

    private readonly Mock<IUserTimeZoneStore> _users = new();
    private readonly FakeTimeProvider _time = new(_now);

    private UserTimeZoneService CreateSut() => new(_users.Object, _time);

    [Fact]
    public async Task ChangeAsync_Should_StoreTimeZoneAndPlanAgain()
    {
        // Arrange
        _users.Setup(store => store.TryChangeTimeZoneAsync(new UserId(7), "America/New_York", It.IsAny<TimeZoneInfo>(), _now, It.IsAny<CancellationToken>()))
            .ReturnsAsync(true);

        // Act
        Result result = await CreateSut().ChangeAsync(new UserId(7), "America/New_York");

        // Assert
        Assert.True(result.IsSuccess);
        _users.Verify(store => store.TryChangeTimeZoneAsync(
            new UserId(7), "America/New_York", It.Is<TimeZoneInfo>(zone => zone.Id == "America/New_York"), _now, It.IsAny<CancellationToken>()));
    }

    [Theory]
    [InlineData("Europe/Atlantis")]
    [InlineData("W. Europe Standard Time")]
    [InlineData("")]
    public async Task ChangeAsync_Should_Fail_When_TimeZoneIsUnknown(string timeZoneId)
    {
        Result result = await CreateSut().ChangeAsync(new UserId(7), timeZoneId);

        Assert.IsType<ValidationError>(Assert.Single(result.Errors));
        _users.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task ChangeAsync_Should_Fail_When_UserDoesNotExist()
    {
        _users.Setup(store => store.TryChangeTimeZoneAsync(It.IsAny<UserId>(), It.IsAny<string>(), It.IsAny<TimeZoneInfo>(), It.IsAny<DateTime>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(false);

        Result result = await CreateSut().ChangeAsync(new UserId(7), "Europe/Berlin");

        Assert.IsType<UserNotFoundError>(Assert.Single(result.Errors));
    }
}
