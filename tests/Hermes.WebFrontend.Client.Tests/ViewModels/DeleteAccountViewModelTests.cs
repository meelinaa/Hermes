namespace Hermes.WebFrontend.Client.Tests.ViewModels;

/// <summary>
/// Unit tests verifying in <see cref="DeleteAccountViewModel"/> that an account is only deleted with the password.
/// </summary>
public sealed class DeleteAccountViewModelTests
{
    private readonly Mock<IUserApiClient> _userApiMock = new();
    private readonly FakeWebsite _website = new(FakeWebsite.Erika);
    private readonly DeleteAccountViewModel _sut;

    public DeleteAccountViewModelTests() => _sut = new DeleteAccountViewModel(_userApiMock.Object, _website.Session);

    [Fact]
    public async Task ConfirmAsync_Should_DeleteAccount_AndSignOut()
    {
        // Arrange
        _sut.Open();
        _sut.Password = "secret";
        _userApiMock.Setup(u => u.DeleteAccountAsync(5, "secret", It.IsAny<CancellationToken>()))
            .ReturnsAsync(ApiResult.Success());

        // Act
        bool success = await _sut.ConfirmAsync(5);

        // Assert
        Assert.True(success);
        Assert.Equal((false, ""), (_sut.IsOpen, _sut.Password));
        _userApiMock.Verify(u => u.DeleteAccountAsync(5, "secret", It.IsAny<CancellationToken>()), Times.Once);
        Assert.Equal(["DELETE /session"], _website.Requests);
    }

    /// <summary>
    /// Tests that the account is not deleted without the correct password, and that the user can try again.
    /// </summary>
    [Theory]
    [InlineData("", "Gib dein Passwort ein.")]
    [InlineData("wrong", "Das Passwort ist falsch.")]
    public async Task ConfirmAsync_Should_ShowError_When_PasswordIsMissingOrWrong(string password, string expectedError)
    {
        // Arrange
        _sut.Open();
        _sut.Password = password;
        _userApiMock.Setup(api => api.DeleteAccountAsync(5, "wrong", It.IsAny<CancellationToken>()))
            .ReturnsAsync(ApiResult.Failure("Das Passwort ist falsch."));

        // Act
        bool isDeleted = await _sut.ConfirmAsync(5);

        // Assert
        Assert.Equal((false, true, false), (isDeleted, _sut.IsOpen, _sut.IsDeleting));
        Assert.Equal(expectedError, _sut.Error);
        _userApiMock.Verify(
            api => api.DeleteAccountAsync(5, password, It.IsAny<CancellationToken>()), password.Length == 0 ? Times.Never : Times.Once);
        Assert.Empty(_website.Requests);
    }

    /// <summary>
    /// Tests that the account is only deleted once, e.g. if the user presses Enter twice, and that the dialog stays open
    /// meanwhile.
    /// </summary>
    [Fact]
    public async Task ConfirmAsync_Should_IgnoreOtherActions_While_Running()
    {
        // Arrange
        _sut.Open();
        _sut.Password = "secret";
        TaskCompletionSource<ApiResult> response = new();
        _userApiMock.Setup(api => api.DeleteAccountAsync(5, "secret", It.IsAny<CancellationToken>())).Returns(response.Task);

        // Act
        Task<bool> delete = _sut.ConfirmAsync(5);
        Task<bool> deleteAgain = _sut.ConfirmAsync(5);
        _sut.Close();

        // Assert
        Assert.Equal((true, "secret"), (_sut.IsOpen, _sut.Password));
        response.SetResult(ApiResult.Success());
        bool[] results = await Task.WhenAll(delete, deleteAgain);
        Assert.Equal([true, false], results);
        _userApiMock.Verify(api => api.DeleteAccountAsync(5, "secret", It.IsAny<CancellationToken>()), Times.Once);
    }

    /// <summary>
    /// Tests that the entered password is forgotten when the dialog is closed. Otherwise, it would still be there when
    /// somebody else opens the dialog.
    /// </summary>
    [Fact]
    public void Close_Should_ForgetPassword()
    {
        // Arrange
        _sut.Open();
        _sut.Password = "secret";

        // Act
        _sut.Close();

        // Assert
        Assert.Equal((false, ""), (_sut.IsOpen, _sut.Password));
    }
}
