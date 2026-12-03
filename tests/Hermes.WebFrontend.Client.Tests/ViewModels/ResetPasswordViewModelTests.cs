using Hermes.WebFrontend.Client.ApiModels;
using Hermes.WebFrontend.Client.Services.Api;
using Hermes.WebFrontend.Client.ViewModels;
using Moq;
using Xunit;

namespace Hermes.WebFrontend.Client.Tests.ViewModels;

/// <summary>
/// Tests <see cref="ResetPasswordViewModel"/> without the page.
/// </summary>
public sealed class ResetPasswordViewModelTests
{
    private const string TOKEN = "AbCdEfGhIjKlMnOpQrStUvWxYz0123456789-_abcde";

    private readonly Mock<IAuthApiClient> _authApi = new();

    /// <summary>
    /// The page no longer shows the password afterwards, but it must not stay in the memory of the app either.
    /// </summary>
    [Fact]
    public async Task SaveAsync_Should_ForgetPassword_When_Saved()
    {
        // Arrange
        _authApi.Setup(api => api.ResetPasswordAsync(It.IsAny<PasswordResetRequestDto>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(ApiResult.Success());
        ResetPasswordViewModel sut = new(_authApi.Object);
        sut.ReadLink($"#user=42&token={TOKEN}");
        sut.Password = "Neues_Passwort1!";

        // Act
        await sut.SaveAsync();

        // Assert
        Assert.True(sut.IsDone);
        Assert.Equal(string.Empty, sut.Password);
    }

    /// <summary>
    /// After an error, users can correct and send it again.
    /// </summary>
    [Fact]
    public async Task SaveAsync_Should_KeepPassword_When_SavingFails()
    {
        // Arrange
        _authApi.Setup(api => api.ResetPasswordAsync(It.IsAny<PasswordResetRequestDto>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(ApiResult.Failure("offline"));
        ResetPasswordViewModel sut = new(_authApi.Object);
        sut.ReadLink($"#user=42&token={TOKEN}");
        sut.Password = "Neues_Passwort1!";

        // Act
        await sut.SaveAsync();

        // Assert
        Assert.False(sut.IsDone);
        Assert.Equal("Neues_Passwort1!", sut.Password);
    }
}
