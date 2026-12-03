using Hermes.UnitTests.TestHelpers;
using FluentResults;
using Hermes.Application.DTOs.User;
using Hermes.Application.Errors;
using Hermes.Application.Services.Users;
using Hermes.Domain.ValueObjects;
using Moq;
using Xunit;
using Hermes.Application.Ports.Outbound.Persistence;

namespace Hermes.UnitTests.Application.Services.Users;

public sealed class UserServiceTests
{
    private static UserService CreateUserService(IUserPorts db) => new(db);

    [Fact]
    public async Task GetUserByIdAsync_Should_ReturnScope_FromStore()
    {
        UserScopeDto expected = new() { UserId = 3, Email = Email.Parse("e@e.e"), Name = "E" };
        Mock<IUserPorts> db = new();
        db.Setup(dataStore => dataStore.GetUserByIdAsync(new UserId(3), It.IsAny<CancellationToken>())).ReturnsAsync(expected);
        UserService sut = CreateUserService(db.Object);

        Result<UserScopeDto> r = await sut.GetUserByIdAsync(new UserId(3));

        Assert.True(r.IsSuccess);
        Assert.Same(expected, r.Value);
    }

    [Fact]
    public async Task GetUserByEmailAsync_Should_ReturnScope_FromStore_WhenNormalized()
    {
        UserScopeDto expected = new() { UserId = 9, Email = Email.Parse("a@b.c"), Name = "A" };
        Mock<IUserPorts> db = new();
        db.Setup(dataStore => dataStore.GetUserByEmailAsync("a@b.c", It.IsAny<CancellationToken>())).ReturnsAsync(expected);
        UserService sut = CreateUserService(db.Object);

        Result<UserScopeDto> r = await sut.GetUserByEmailAsync("a@b.c");

        Assert.True(r.IsSuccess);
        Assert.Same(expected, r.Value);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public async Task GetUserByIdAsync_Should_RejectNonPositiveId(int invalidId)
    {
        UserService sut = CreateUserService(Mock.Of<IUserPorts>());

        Result<UserScopeDto> r = await sut.GetUserByIdAsync(new UserId(invalidId));

        Assert.IsType<ValidationError>(Assert.Single(r.Errors));
    }

    [Fact]
    public async Task GetUserByEmailAsync_Should_RejectBlankEmail()
    {
        UserService sut = CreateUserService(Mock.Of<IUserPorts>());

        Result<UserScopeDto> r = await sut.GetUserByEmailAsync("  ");

        Assert.True(r.IsFailed);
    }
}
