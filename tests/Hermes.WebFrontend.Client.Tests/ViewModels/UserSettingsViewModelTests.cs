using Hermes.WebFrontend.Client.ApiModels;
using Hermes.WebFrontend.Client.Services.Api;
using Hermes.WebFrontend.Client.Services.User;
using Hermes.WebFrontend.Client.Tests.Infrastructure;
using Hermes.WebFrontend.Client.ViewModels;
using Moq;
using Xunit;

namespace Hermes.WebFrontend.Client.Tests.ViewModels;

/// <summary>
/// Unit tests verifying profile state manipulation, validation, and modal workflows in <see cref="UserSettingsViewModel"/>.
/// </summary>
using Hermes.WebFrontend.Client.Services.Notifications;

public sealed class UserSettingsViewModelTests
{
    private readonly Mock<IUserApiClient> _userApiMock = new();
    private readonly FakeWebsite _website = new(FakeWebsite.Erika);
    private readonly UserProfileRefreshStore _profileRefresh = new();
    private readonly Mock<IToastNotificationService> _toastMock = new();

    private UserSettingsViewModel CreateSut() =>
        new(_userApiMock.Object, _website.Session, _profileRefresh, _toastMock.Object);

    [Fact]
    public async Task InitializeAsync_Should_LoadProfileOfSignedInUser()
    {
        // Arrange
        UserSettingsViewModel sut = CreateSut();
        _userApiMock.Setup(u => u.GetUserProfileAsync(42, It.IsAny<CancellationToken>()))
            .ReturnsAsync(ApiResult<UserScopeDto>.Success(new UserScopeDto { UserId = 42, Name = "Erika" }));

        // Act
        await sut.InitializeAsync();

        // Assert
        Assert.Equal((42, "Erika"), (sut.ProfileUserId, sut.ProfileName));
    }

    [Fact]
    public async Task InitializeAsync_Should_AskToSignIn_When_NobodyIsSignedIn()
    {
        // Arrange
        _website.User = null;
        UserSettingsViewModel sut = CreateSut();

        // Act
        await sut.InitializeAsync();

        // Assert
        Assert.Equal("Benutzer konnte nicht ermittelt werden. Bitte erneut anmelden.", sut.ProfileFeedback);
        _userApiMock.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task LoadProfileAsync_Should_PopulateProperties_When_ApiSucceeds()
    {
        // Arrange
        UserSettingsViewModel sut = CreateSut();
        typeof(UserSettingsViewModel).GetProperty("ProfileUserId")!.SetValue(sut, 5);

        UserScopeDto userDto = new() { UserId = 5, Email = "user@test.de", Name = "Test User", IsEmailVerified = true };
        _userApiMock.Setup(u => u.GetUserProfileAsync(5, It.IsAny<CancellationToken>()))
            .ReturnsAsync(ApiResult<UserScopeDto>.Success(userDto));

        // Act
        await sut.LoadProfileAsync();

        // Assert
        Assert.Equal("Test User", sut.ProfileName);
        Assert.Equal("user@test.de", sut.ProfileEmail);
        Assert.True(sut.ProfileEmailVerified);
        Assert.Null(sut.ProfileFeedback);
    }

    [Fact]
    public async Task UpdateProfileAsync_Should_Reject_When_NewPasswordViolatesComplexity()
    {
        // Arrange
        UserSettingsViewModel sut = CreateSut();
        typeof(UserSettingsViewModel).GetProperty("ProfileUserId")!.SetValue(sut, 5);
        sut.ProfileName = "Name";
        sut.ProfileEmail = "mail@test.de";
        sut.CurrentPassword = "CurrentPassword123!";
        sut.NewPassword = "weak";

        // Act
        bool success = await sut.UpdateProfileAsync();

        // Assert
        Assert.False(success);
        Assert.Contains("erfüllt nicht alle Anforderungen", sut.ProfileFeedback);
        _userApiMock.Verify(u => u.UpdateUserAsync(It.IsAny<UserProfileUpdateRequestDto>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    /// <summary>
    /// Tests that a new password that breaks the rules is never ignored or sent (M5), even if it only consists of spaces.
    /// </summary>
    [Theory]
    [InlineData("          ")]
    [InlineData("Aa1!xxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxx")]
    public async Task UpdateProfileAsync_Should_Reject_When_NewPasswordIsSpacesOrTooLong(string newPassword)
    {
        // Arrange
        UserSettingsViewModel sut = CreateSut();
        typeof(UserSettingsViewModel).GetProperty("ProfileUserId")!.SetValue(sut, 5);
        sut.ProfileName = "Name";
        sut.ProfileEmail = "mail@test.de";
        sut.CurrentPassword = "CurrentPassword123!";
        sut.NewPassword = newPassword;

        // Act
        bool success = await sut.UpdateProfileAsync();

        // Assert
        Assert.False(success);
        Assert.False(sut.CanSaveProfile);
        Assert.Contains("erfüllt nicht alle Anforderungen", sut.ProfileFeedback);
        _userApiMock.Verify(u => u.UpdateUserAsync(It.IsAny<UserProfileUpdateRequestDto>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    /// <summary>
    /// Tests that passwords are sent exactly as entered, including spaces (M5).
    /// </summary>
    [Fact]
    public async Task UpdateProfileAsync_Should_SendPasswordsAsEntered()
    {
        // Arrange
        UserSettingsViewModel sut = CreateSut();
        typeof(UserSettingsViewModel).GetProperty("ProfileUserId")!.SetValue(sut, 5);
        sut.ProfileName = "Name";
        sut.ProfileEmail = "mail@test.de";
        sut.CurrentPassword = "   ";
        sut.NewPassword = " NewPassword123! ";
        UserProfileUpdateRequestDto? sent = null;
        _userApiMock.Setup(u => u.UpdateUserAsync(It.IsAny<UserProfileUpdateRequestDto>(), It.IsAny<CancellationToken>()))
            .Callback((UserProfileUpdateRequestDto request, CancellationToken _) => sent = request)
            .ReturnsAsync(ApiResult<UserScopeDto>.Success(new UserScopeDto()));

        // Act
        bool success = sut.CanSaveProfile && await sut.UpdateProfileAsync();

        // Assert
        Assert.True(success);
        Assert.Equal(("   ", " NewPassword123! "), (sent!.CurrentPassword, sent.NewPassword));
    }

    [Fact]
    public async Task UpdateProfileAsync_Should_SetCurrentPasswordError_When_CurrentPasswordIsWrong()
    {
        // Arrange
        UserSettingsViewModel sut = CreateSut();
        typeof(UserSettingsViewModel).GetProperty("ProfileUserId")!.SetValue(sut, 5);
        sut.ProfileName = "Name";
        sut.ProfileEmail = "mail@test.de";
        sut.CurrentPassword = "WrongCurrentPassword123!";
        sut.NewPassword = "NewValidPassword123!";

        _userApiMock.Setup(u => u.UpdateUserAsync(It.IsAny<UserProfileUpdateRequestDto>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(ApiResult<UserScopeDto>.Failure(
                "Das aktuelle Passwort ist falsch.",
                problemType: HermesApiProblemTypeConstants.WRONG_CURRENT_PASSWORD));

        // Act
        bool success = await sut.UpdateProfileAsync();

        // Assert
        Assert.False(success);
        Assert.Equal("Das aktuelle Passwort ist falsch.", sut.CurrentPasswordError);
        Assert.Null(sut.ProfileFeedback);

        // The error disappears as soon as the user changes the password.
        sut.CurrentPassword = "Another_Password_1!";
        Assert.Null(sut.CurrentPasswordError);
    }

    /// <summary>
    /// Tests that a new email address needs the password (M27), but the same address with other capital letters does not.
    /// After saving, the new address is the current one.
    /// </summary>
    [Theory]
    [InlineData("erika@test.de", "", true)]
    [InlineData(" ERIKA@test.de ", "", true)]
    [InlineData("new@test.de", "", false)]
    [InlineData("new@test.de", "secret", true)]
    public async Task UpdateProfileAsync_Should_NeedPassword_When_EmailChanges(string email, string password, bool isAllowed)
    {
        // Arrange
        UserSettingsViewModel sut = CreateSut();
        _userApiMock.Setup(api => api.GetUserProfileAsync(42, It.IsAny<CancellationToken>()))
            .ReturnsAsync(ApiResult<UserScopeDto>.Success(new UserScopeDto { UserId = 42, Name = "Erika", Email = "erika@test.de" }));
        string? sentPassword = "nothing sent";
        _userApiMock.Setup(api => api.UpdateUserAsync(It.IsAny<UserProfileUpdateRequestDto>(), It.IsAny<CancellationToken>()))
            .Callback((UserProfileUpdateRequestDto request, CancellationToken _) => sentPassword = request.CurrentPassword)
            .ReturnsAsync((UserProfileUpdateRequestDto request, CancellationToken _) =>
                ApiResult<UserScopeDto>.Success(new UserScopeDto { UserId = 42, Name = "Erika", Email = request.Email }));
        await sut.InitializeAsync();
        sut.ProfileEmail = email;
        sut.CurrentPassword = password;

        // Act
        bool canSave = sut.CanSaveProfile;
        bool isSaved = await sut.UpdateProfileAsync();

        // Assert
        Assert.Equal((isAllowed, isAllowed), (canSave, isSaved));
        Assert.Equal(isAllowed ? null : "Gib dein aktuelles Passwort ein, um deine E-Mail-Adresse oder dein Passwort zu ändern.", sut.CurrentPasswordError);
        Assert.Equal(isAllowed ? (password.Length == 0 ? null : password) : "nothing sent", sentPassword);
        Assert.Equal(!isAllowed, sut.NeedsCurrentPassword);
    }

    [Fact]
    public async Task UpdateProfileAsync_Should_Succeed_When_Valid()
    {
        // Arrange
        UserSettingsViewModel sut = CreateSut();
        typeof(UserSettingsViewModel).GetProperty("ProfileUserId")!.SetValue(sut, 5);
        sut.ProfileName = "Updated Name";
        sut.ProfileEmail = "updated@test.de";
        sut.CurrentPassword = "OldPassword123!";
        sut.NewPassword = "NewPassword123!";

        UserScopeDto updatedScope = new() { UserId = 5, Email = "updated@test.de", Name = "Updated Name", IsEmailVerified = true };
        _userApiMock.Setup(u => u.UpdateUserAsync(It.IsAny<UserProfileUpdateRequestDto>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(ApiResult<UserScopeDto>.Success(updatedScope));

        // Act
        bool success = await sut.UpdateProfileAsync();

        // Assert
        Assert.True(success);
        Assert.Equal("Profil gespeichert.", sut.ProfileFeedback);
        Assert.Equal(string.Empty, sut.CurrentPassword);
        Assert.Equal(string.Empty, sut.NewPassword);
    }

    [Fact]
    public async Task ConfirmVerificationCodeAsync_Should_VerifyEmail_AndCloseModal()
    {
        // Arrange
        UserSettingsViewModel sut = CreateSut();
        typeof(UserSettingsViewModel).GetProperty("ProfileUserId")!.SetValue(sut, 5);
        sut.ShowVerificationModal = true;
        sut.VerificationCodeInput = "123456";

        UserScopeDto verifiedScope = new() { UserId = 5, Email = "verified@test.de", Name = "Name", IsEmailVerified = true };
        _userApiMock.Setup(u => u.ConfirmEmailVerificationCodeAsync(5, "123456", It.IsAny<CancellationToken>()))
            .ReturnsAsync(ApiResult<UserScopeDto>.Success(verifiedScope));

        // Act
        bool success = await sut.ConfirmVerificationCodeAsync();

        // Assert
        Assert.True(success);
        Assert.False(sut.ShowVerificationModal);
        Assert.True(sut.ProfileEmailVerified);
        Assert.Equal("E-Mail-Adresse wurde verifiziert.", sut.ProfileFeedback);
    }

    [Fact]
    public async Task ConfirmDeleteAccountAsync_Should_DeleteAccount_AndSignOut()
    {
        // Arrange
        UserSettingsViewModel sut = CreateSut();
        typeof(UserSettingsViewModel).GetProperty("ProfileUserId")!.SetValue(sut, 5);
        sut.OpenDeleteAccountModal();
        sut.DeleteAccountPassword = "secret";

        _userApiMock.Setup(u => u.DeleteAccountAsync(5, "secret", It.IsAny<CancellationToken>()))
            .ReturnsAsync(ApiResult.Success());

        // Act
        bool success = await sut.ConfirmDeleteAccountAsync();

        // Assert
        Assert.True(success);
        Assert.Equal((false, ""), (sut.ShowDeleteAccountModal, sut.DeleteAccountPassword));
        _userApiMock.Verify(u => u.DeleteAccountAsync(5, "secret", It.IsAny<CancellationToken>()), Times.Once);
        Assert.Equal(["DELETE /session"], _website.Requests);
    }

    /// <summary>
    /// Tests that the account is not deleted without the correct password (F12), and that the user can try again.
    /// </summary>
    [Theory]
    [InlineData("", "Gib dein Passwort ein.")]
    [InlineData("wrong", "Das Passwort ist falsch.")]
    public async Task ConfirmDeleteAccountAsync_Should_ShowError_When_PasswordIsMissingOrWrong(string password, string expectedError)
    {
        // Arrange
        UserSettingsViewModel sut = CreateSut();
        typeof(UserSettingsViewModel).GetProperty("ProfileUserId")!.SetValue(sut, 5);
        sut.OpenDeleteAccountModal();
        sut.DeleteAccountPassword = password;
        _userApiMock.Setup(api => api.DeleteAccountAsync(5, "wrong", It.IsAny<CancellationToken>()))
            .ReturnsAsync(ApiResult.Failure("Das Passwort ist falsch."));

        // Act
        bool isDeleted = await sut.ConfirmDeleteAccountAsync();

        // Assert
        Assert.Equal((false, true, false), (isDeleted, sut.ShowDeleteAccountModal, sut.DeleteAccountBusy));
        Assert.Equal(expectedError, sut.DeleteAccountError);
        _userApiMock.Verify(
            api => api.DeleteAccountAsync(5, password, It.IsAny<CancellationToken>()), password.Length == 0 ? Times.Never : Times.Once);
        Assert.Empty(_website.Requests);
    }

    /// <summary>
    /// Tests that the account is only deleted once, e.g. if the user presses Enter twice, and that the dialog stays open
    /// meanwhile.
    /// </summary>
    [Fact]
    public async Task ConfirmDeleteAccountAsync_Should_IgnoreOtherActions_While_Running()
    {
        // Arrange
        UserSettingsViewModel sut = CreateSut();
        typeof(UserSettingsViewModel).GetProperty("ProfileUserId")!.SetValue(sut, 5);
        sut.OpenDeleteAccountModal();
        sut.DeleteAccountPassword = "secret";
        TaskCompletionSource<ApiResult> response = new();
        _userApiMock.Setup(api => api.DeleteAccountAsync(5, "secret", It.IsAny<CancellationToken>())).Returns(response.Task);

        // Act
        Task<bool> delete = sut.ConfirmDeleteAccountAsync();
        Task<bool> deleteAgain = sut.ConfirmDeleteAccountAsync();
        sut.CloseDeleteAccountModal();

        // Assert
        Assert.Equal((true, "secret"), (sut.ShowDeleteAccountModal, sut.DeleteAccountPassword));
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
    public void CloseDeleteAccountModal_Should_ForgetPassword()
    {
        // Arrange
        UserSettingsViewModel sut = CreateSut();
        sut.OpenDeleteAccountModal();
        sut.DeleteAccountPassword = "secret";

        // Act
        sut.CloseDeleteAccountModal();

        // Assert
        Assert.Equal("", sut.DeleteAccountPassword);
    }
}
