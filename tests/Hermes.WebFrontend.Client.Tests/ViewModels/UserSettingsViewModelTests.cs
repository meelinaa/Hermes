using Hermes.WebFrontend.Client.ApiModels;
using Hermes.WebFrontend.Client.Services.Api;
using Hermes.WebFrontend.Client.Services.Notifications;
using Hermes.WebFrontend.Client.Services.User;
using Hermes.WebFrontend.Client.Tests.Infrastructure;
using Hermes.WebFrontend.Client.ViewModels;
using Microsoft.Extensions.Time.Testing;
using Moq;
using Xunit;

namespace Hermes.WebFrontend.Client.Tests.ViewModels;

/// <summary>
/// Unit tests verifying profile state manipulation, validation, and modal workflows in <see cref="UserSettingsViewModel"/>.
/// </summary>
public sealed class UserSettingsViewModelTests
{
    private readonly Mock<IUserApiClient> _userApiMock = new();
    private readonly FakeWebsite _website = new(FakeWebsite.Erika);
    private readonly UserProfileRefreshStore _profileRefresh = new();
    private readonly Mock<IToastNotificationService> _toastMock = new();
    private readonly FakeTimeProvider _time = new();

    private UserSettingsViewModel CreateSut() =>
        new(_userApiMock.Object, _website.Session, _profileRefresh, _toastMock.Object, _time);

    /// <summary>Loads Erika's profile.</summary>
    private async Task<UserSettingsViewModel> CreateLoadedSutAsync(string email = "erika@test.de")
    {
        _userApiMock.Setup(api => api.GetUserProfileAsync(42, It.IsAny<CancellationToken>()))
            .ReturnsAsync(ApiResult<UserScopeDto>.Success(new UserScopeDto { UserId = 42, Name = "Erika", Email = email }));
        UserSettingsViewModel sut = CreateSut();
        await sut.LoadAsync();
        return sut;
    }

    /// <summary>
    /// Tests that the profile only counts as loaded if it was (F17). While loading, it used to say that the address was not
    /// verified, also to users with a verified one.
    /// </summary>
    [Fact]
    public async Task LoadAsync_Should_LoadProfileOfSignedInUser()
    {
        // Arrange
        UserSettingsViewModel sut = CreateSut();
        TaskCompletionSource<ApiResult<UserScopeDto>> response = new();
        _userApiMock.Setup(u => u.GetUserProfileAsync(42, It.IsAny<CancellationToken>())).Returns(response.Task);

        // Act & Assert: loading
        Task load = sut.LoadAsync();
        Assert.Equal((false, null), (sut.IsLoaded, sut.LoadError));

        // Act & Assert: loaded
        response.SetResult(ApiResult<UserScopeDto>.Success(
            new UserScopeDto { UserId = 42, Name = "Erika", Email = "erika@test.de", IsEmailVerified = true }));
        await load;
        Assert.Equal((true, null, 42), (sut.IsLoaded, sut.LoadError, sut.ProfileUserId));
        Assert.Equal(("Erika", "erika@test.de", true), (sut.ProfileName, sut.ProfileEmail, sut.ProfileEmailVerified));
    }

    /// <summary>
    /// Tests that the user learns why the profile cannot be loaded, until trying again is successful.
    /// </summary>
    [Fact]
    public async Task LoadAsync_Should_ShowError_UntilLoadingIsSuccessful()
    {
        // Arrange
        UserSettingsViewModel sut = CreateSut();
        _userApiMock.SetupSequence(u => u.GetUserProfileAsync(42, It.IsAny<CancellationToken>()))
            .ReturnsAsync(ApiResult<UserScopeDto>.Failure("Reason"))
            .ReturnsAsync(ApiResult<UserScopeDto>.Success(new UserScopeDto { UserId = 42, Name = "Erika" }));

        // Act & Assert
        await sut.LoadAsync();
        Assert.Equal((false, "Reason"), (sut.IsLoaded, sut.LoadError));
        await sut.LoadAsync();
        Assert.Equal((true, null), (sut.IsLoaded, sut.LoadError));
    }

    [Fact]
    public async Task LoadAsync_Should_AskToSignIn_When_NobodyIsSignedIn()
    {
        // Arrange
        _website.User = null;
        UserSettingsViewModel sut = CreateSut();

        // Act
        await sut.LoadAsync();

        // Assert
        Assert.Equal((false, "Bitte erneut anmelden."), (sut.IsLoaded, sut.LoadError));
        _userApiMock.VerifyNoOtherCalls();
    }

    /// <summary>
    /// Tests that the page knows whether there are unsaved changes (F17). The current password is not one.
    /// </summary>
    [Fact]
    public async Task HasChanges_Should_NoticeAllInputs()
    {
        // Arrange
        Assert.False(CreateSut().HasChanges);
        UserSettingsViewModel sut = await CreateLoadedSutAsync();
        sut.CurrentPassword = "secret";
        Assert.False(sut.HasChanges);

        // Act & Assert
        AssertChange(() => sut.ProfileName = "Max", () => sut.ProfileName = " Erika ");
        AssertChange(() => sut.ProfileEmail = "new@test.de", () => sut.ProfileEmail = " erika@test.de ");
        AssertChange(() => sut.NewPassword = "a", () => sut.NewPassword = "");

        // Act & Assert: closing the page discards them
        sut.ProfileName = "Max";
        sut.Close();
        Assert.False(sut.HasChanges);

        void AssertChange(Action change, Action undo)
        {
            change();
            Assert.True(sut.HasChanges);
            undo();
            Assert.False(sut.HasChanges);
        }
    }

    /// <summary>
    /// Tests that the app notices typos in a new address right away (M32). An address that has not been changed may be
    /// unusual, because the account still works.
    /// </summary>
    [Theory]
    [InlineData("erika@test.de", "erika@test,de", false)]
    [InlineData("erika@test.de", "erika muster@test.de", false)]
    [InlineData("\"erika\" @test.de", " \"Erika\" @test.de ", true)]
    [InlineData("erika@test.de", " new@test.de ", true)]
    public async Task UpdateProfileAsync_Should_OnlySend_When_NewAddressIsValid(string saved, string entered, bool isSent)
    {
        // Arrange
        UserSettingsViewModel sut = await CreateLoadedSutAsync(saved);
        sut.ProfileEmail = entered;
        sut.CurrentPassword = "CurrentPassword123!";
        _userApiMock.Setup(u => u.UpdateUserAsync(It.IsAny<UserProfileUpdateRequestDto>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(ApiResult<UserScopeDto>.Success(new UserScopeDto()));
        Assert.Equal(isSent, sut.CanSaveProfile);

        // Act
        bool success = await sut.UpdateProfileAsync();

        // Assert
        Assert.Equal((isSent, isSent ? null : "Bitte eine gültige E-Mail-Adresse eingeben."), (success, sut.SaveError));
        _userApiMock.Verify(
            u => u.UpdateUserAsync(It.IsAny<UserProfileUpdateRequestDto>(), It.IsAny<CancellationToken>()),
            Times.Exactly(isSent ? 1 : 0));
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
        Assert.Contains("erfüllt nicht alle Anforderungen", sut.SaveError);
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
        Assert.Contains("erfüllt nicht alle Anforderungen", sut.SaveError);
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
        Assert.Null(sut.SaveError);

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
        UserSettingsViewModel sut = await CreateLoadedSutAsync();
        string? sentPassword = "nothing sent";
        _userApiMock.Setup(api => api.UpdateUserAsync(It.IsAny<UserProfileUpdateRequestDto>(), It.IsAny<CancellationToken>()))
            .Callback((UserProfileUpdateRequestDto request, CancellationToken _) => sentPassword = request.CurrentPassword)
            .ReturnsAsync((UserProfileUpdateRequestDto request, CancellationToken _) =>
                ApiResult<UserScopeDto>.Success(new UserScopeDto { UserId = 42, Name = "Erika", Email = request.Email }));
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
        Assert.Equal((true, null), (success, sut.SaveError));
        _toastMock.Verify(t => t.ShowSuccess("Profil erfolgreich gespeichert.", "Profil"), Times.Once);
        Assert.Equal(string.Empty, sut.CurrentPassword);
        Assert.Equal(string.Empty, sut.NewPassword);
    }

    /// <summary>
    /// Tests that opening the dialog sends a code, but that users have to wait for another one, also after closing the
    /// dialog. The countdown follows the clock instead of counting (F17). It used to stop when the browser paused the page,
    /// e.g. while the user opened the mail on a phone. It also took three times as long as the API requires.
    /// </summary>
    [Fact]
    public async Task OpenEmailVerificationModalAsync_Should_SendOneCodePerMinute()
    {
        // Arrange
        UserSettingsViewModel sut = await CreateLoadedSutAsync();
        _userApiMock.Setup(api => api.SendEmailVerificationCodeAsync(42, It.IsAny<CancellationToken>()))
            .ReturnsAsync(ApiResult<SendVerificationMailResponseDto>.Success(new SendVerificationMailResponseDto(42, "erika@test.de")));

        // Act & Assert: the first code
        await sut.OpenEmailVerificationModalAsync();
        Assert.Equal((true, 60, "Neuer Code in 1:00"), (sut.ShowVerificationModal, sut.SecondsUntilNextCode, sut.GetSendCodeText()));

        // Act & Assert: no second code yet
        sut.CloseEmailVerificationModal();
        _time.Advance(TimeSpan.FromSeconds(59.5));
        await sut.OpenEmailVerificationModalAsync();
        Assert.Equal((null, "Neuer Code in 0:01"), (sut.VerificationSendError, sut.GetSendCodeText()));
        VerifyCodes(1);

        // Act & Assert: the second code
        _time.Advance(TimeSpan.FromSeconds(0.5));
        Assert.Equal((0, "Neuen Code senden"), (sut.SecondsUntilNextCode, sut.GetSendCodeText()));
        await sut.SendVerificationCodeAsync();
        VerifyCodes(2);

        void VerifyCodes(int count) =>
            _userApiMock.Verify(api => api.SendEmailVerificationCodeAsync(42, It.IsAny<CancellationToken>()), Times.Exactly(count));
    }

    /// <summary>
    /// Tests that the countdown is shown every second, but only while the dialog is open. It continues when the dialog opens
    /// again.
    /// </summary>
    [Fact]
    public async Task Countdown_Should_OnlyUpdatePage_While_DialogIsOpen()
    {
        // Arrange
        UserSettingsViewModel sut = await CreateLoadedSutAsync();
        _userApiMock.Setup(api => api.SendEmailVerificationCodeAsync(42, It.IsAny<CancellationToken>()))
            .ReturnsAsync(ApiResult<SendVerificationMailResponseDto>.Success(new SendVerificationMailResponseDto(42, "erika@test.de")));
        await sut.OpenEmailVerificationModalAsync();
        int updates = 0;
        sut.StateChanged += () => updates++;

        // Act & Assert: open
        _time.Advance(TimeSpan.FromSeconds(3));
        Assert.Equal(3, updates);

        // Act & Assert: the last update shows that the countdown has ended
        _time.Advance(TimeSpan.FromSeconds(57));
        Assert.Equal((4, 0), (updates, sut.SecondsUntilNextCode));
        _time.Advance(TimeSpan.FromSeconds(10));
        Assert.Equal(4, updates);

        // Act & Assert: closed
        await sut.SendVerificationCodeAsync();
        sut.CloseEmailVerificationModal();
        updates = 0;
        _time.Advance(TimeSpan.FromSeconds(10));
        Assert.Equal(0, updates);

        // Act & Assert: open again
        await sut.OpenEmailVerificationModalAsync();
        updates = 0;
        _time.Advance(TimeSpan.FromSeconds(3));
        Assert.Equal((3, 47), (updates, sut.SecondsUntilNextCode));
    }

    /// <summary>
    /// Tests that nothing of the last visit is left when the page is opened again (F17). The countdown does not update a page
    /// that is closed.
    /// </summary>
    [Fact]
    public async Task Close_Should_ResetErrorsAndDialog()
    {
        // Arrange
        UserSettingsViewModel sut = await CreateLoadedSutAsync();
        _userApiMock.Setup(api => api.SendEmailVerificationCodeAsync(42, It.IsAny<CancellationToken>()))
            .ReturnsAsync(ApiResult<SendVerificationMailResponseDto>.Success(new SendVerificationMailResponseDto(42, "erika@test.de")));
        sut.ProfileName = "";
        await sut.UpdateProfileAsync();
        Assert.NotNull(sut.SaveError);
        sut.CurrentPasswordError = "Reason";
        await sut.OpenEmailVerificationModalAsync();
        int updates = 0;
        sut.StateChanged += () => updates++;

        // Act
        sut.Close();
        _time.Advance(TimeSpan.FromSeconds(10));

        // Assert
        Assert.Equal((null, null, false, 0), (sut.SaveError, sut.CurrentPasswordError, sut.ShowVerificationModal, updates));
    }

    /// <summary>
    /// Tests that it is not an error if a code has just been sent (F17), e.g. automatically after registering. Users only see
    /// the countdown. If they have to wait for hours, a message is easier to understand.
    /// </summary>
    [Theory]
    [InlineData(45, null, "Neuer Code in 0:45")]
    [InlineData(7_200, "Reason", "Neuen Code senden")]
    public async Task SendVerificationCodeAsync_Should_OnlyShowCountdown_When_CodeWasJustSent(
        int retryAfterSeconds, string? expectedError, string expectedText)
    {
        // Arrange
        UserSettingsViewModel sut = await CreateLoadedSutAsync();
        SetupFailure(HermesApiProblemTypeConstants.VERIFICATION_MAIL_LIMIT_REACHED, TimeSpan.FromSeconds(retryAfterSeconds));

        // Act
        await sut.OpenEmailVerificationModalAsync();

        // Assert
        Assert.Equal(
            (expectedError, expectedText, retryAfterSeconds, false),
            (sut.VerificationSendError, sut.GetSendCodeText(), sut.SecondsUntilNextCode, sut.IsSendingCode));
    }

    /// <summary>
    /// Tests that other errors are shown, and that the user can try again right away.
    /// </summary>
    [Fact]
    public async Task SendVerificationCodeAsync_Should_ShowOtherErrors()
    {
        // Arrange
        UserSettingsViewModel sut = await CreateLoadedSutAsync();
        SetupFailure(problemType: null, retryAfter: null);

        // Act
        await sut.OpenEmailVerificationModalAsync();

        // Assert
        Assert.Equal(("Reason", 0, "Neuen Code senden"), (sut.VerificationSendError, sut.SecondsUntilNextCode, sut.GetSendCodeText()));
    }

    /// <summary>
    /// Tests that only one code is sent at a time, e.g. after clicking twice. The test also ends if this does not work.
    /// </summary>
    [Fact]
    public async Task SendVerificationCodeAsync_Should_IgnoreSecondCall_While_Running()
    {
        // Arrange
        UserSettingsViewModel sut = await CreateLoadedSutAsync();
        TaskCompletionSource<ApiResult<SendVerificationMailResponseDto>> response = new();
        _userApiMock.Setup(api => api.SendEmailVerificationCodeAsync(42, It.IsAny<CancellationToken>())).Returns(response.Task);

        // Act
        Task send = sut.SendVerificationCodeAsync();
        string text = sut.GetSendCodeText();
        Task sendAgain = sut.SendVerificationCodeAsync();
        response.SetResult(ApiResult<SendVerificationMailResponseDto>.Failure("Reason"));
        await Task.WhenAll(send, sendAgain);

        // Assert
        Assert.Equal("Wird gesendet…", text);
        _userApiMock.Verify(api => api.SendEmailVerificationCodeAsync(42, It.IsAny<CancellationToken>()), Times.Once);
    }

    private void SetupFailure(string? problemType, TimeSpan? retryAfter) =>
        _userApiMock.Setup(api => api.SendEmailVerificationCodeAsync(42, It.IsAny<CancellationToken>()))
            .ReturnsAsync(ApiResult<SendVerificationMailResponseDto>.Failure("Reason", problemType) with { RetryAfter = retryAfter });

    /// <summary>
    /// Tests that the code can contain spaces, e.g. after copying it from the mail.
    /// </summary>
    [Fact]
    public async Task ConfirmVerificationCodeAsync_Should_VerifyEmail_AndCloseModal()
    {
        // Arrange
        UserSettingsViewModel sut = CreateSut();
        typeof(UserSettingsViewModel).GetProperty("ProfileUserId")!.SetValue(sut, 5);
        sut.ShowVerificationModal = true;
        sut.VerificationCodeInput = " 123 456 ";

        UserScopeDto verifiedScope = new() { UserId = 5, Email = "verified@test.de", Name = "Name", IsEmailVerified = true };
        _userApiMock.Setup(u => u.ConfirmEmailVerificationCodeAsync(5, "123456", It.IsAny<CancellationToken>()))
            .ReturnsAsync(ApiResult<UserScopeDto>.Success(verifiedScope));

        // Act
        bool success = await sut.ConfirmVerificationCodeAsync();

        // Assert
        Assert.True(success);
        Assert.False(sut.ShowVerificationModal);
        Assert.True(sut.ProfileEmailVerified);
        _toastMock.Verify(t => t.ShowSuccess("E-Mail-Adresse wurde erfolgreich verifiziert.", "E-Mail"), Times.Once);
    }

    /// <summary>
    /// Tests that the user learns what to do if the code is missing or wrong, and can try again.
    /// </summary>
    [Theory]
    [InlineData(" ", "Gib den Code aus der E-Mail ein.")]
    [InlineData("654321", "Der Code ist falsch oder nicht mehr gültig. Prüfe ihn, oder fordere einen neuen an.")]
    public async Task ConfirmVerificationCodeAsync_Should_ShowError_When_CodeIsMissingOrWrong(string code, string expectedError)
    {
        // Arrange
        UserSettingsViewModel sut = await CreateLoadedSutAsync();
        _userApiMock.Setup(api => api.ConfirmEmailVerificationCodeAsync(42, "654321", It.IsAny<CancellationToken>()))
            .ReturnsAsync(ApiResult<UserScopeDto>.Failure("Other text", statusCode: 400));
        sut.ShowVerificationModal = true;
        sut.VerificationCodeInput = code;

        // Act
        bool success = await sut.ConfirmVerificationCodeAsync();

        // Assert
        Assert.Equal(
            (false, true, false, expectedError),
            (success, sut.ShowVerificationModal, sut.ConfirmCodeBusy, sut.VerificationCodeError));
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
