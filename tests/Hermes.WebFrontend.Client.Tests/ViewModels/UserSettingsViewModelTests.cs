namespace Hermes.WebFrontend.Client.Tests.ViewModels;

/// <summary>
/// Unit tests verifying in <see cref="UserSettingsViewModel"/> how the profile is loaded, checked, and saved.
/// </summary>
public sealed class UserSettingsViewModelTests
{
    private readonly Mock<IUserApiClient> _userApiMock = new();
    private readonly FakeWebsite _website = new(FakeWebsite.Erika);
    private readonly UserProfileRefreshStore _profileRefresh = new(NullLogger<UserProfileRefreshStore>.Instance);
    private readonly Mock<IToastNotificationService> _toastMock = new();
    private readonly FakeTimeProvider _time = new();

    private UserSettingsViewModel CreateSut() =>
        new(
            _userApiMock.Object,
            _website.Session,
            _profileRefresh,
            _toastMock.Object,
            new EmailVerificationViewModel(_userApiMock.Object, _profileRefresh, _toastMock.Object, _time));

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
    /// Tests that the profile only counts as loaded if it was. While loading, it used to say that the address was not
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
    /// Tests that the page knows whether there are unsaved changes. The current password is not one.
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
    /// Tests that the app notices typos in a new address right away. An address that has not been changed may be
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
    /// Tests that a new password that breaks the rules is never ignored or sent, even if it only consists of spaces.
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
    /// Tests that passwords are sent exactly as entered, including spaces.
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
                problemType: HermesProblemTypeConstants.WRONG_CURRENT_PASSWORD));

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
    /// Tests that a new email address needs the password, but the same address with other capital letters does not.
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
    /// Tests that the dialog uses the saved address, because codes are not sent to a new one before it is saved, and that the
    /// page shows right away that the address is verified.
    /// </summary>
    [Fact]
    public async Task Verification_Should_UseSavedEmail_AndUpdateProfile()
    {
        // Arrange
        UserSettingsViewModel sut = await CreateLoadedSutAsync();
        SetupCodes();
        _userApiMock.Setup(api => api.ConfirmEmailVerificationCodeAsync(42, "123456", It.IsAny<CancellationToken>()))
            .ReturnsAsync(ApiResult<UserScopeDto>.Success(
                new UserScopeDto { UserId = 42, Name = "Erika", Email = "erika@test.de", IsEmailVerified = true }));
        sut.ProfileEmail = "new@test.de";

        // Act
        await sut.OpenVerificationAsync();
        string email = sut.Verification.Email;
        sut.Verification.Code = "123456";
        await sut.Verification.ConfirmAsync();

        // Assert
        Assert.Equal(("erika@test.de", true), (email, sut.ProfileEmailVerified));
    }

    /// <summary>
    /// Tests that nothing of the last visit is left when the page is opened again. The countdown does not update a page
    /// that is closed.
    /// </summary>
    [Fact]
    public async Task Close_Should_ResetErrorsAndDialog()
    {
        // Arrange
        UserSettingsViewModel sut = await CreateLoadedSutAsync();
        SetupCodes();
        sut.ProfileName = "";
        await sut.UpdateProfileAsync();
        Assert.NotNull(sut.SaveError);
        sut.CurrentPasswordError = "Reason";
        await sut.OpenVerificationAsync();
        Assert.True(sut.Verification.IsOpen);

        // Act
        sut.Close();
        int updates = 0;
        sut.StateChanged += () => updates++;
        _time.Advance(TimeSpan.FromSeconds(10));

        // Assert
        Assert.Equal((null, null, false, 0), (sut.SaveError, sut.CurrentPasswordError, sut.Verification.IsOpen, updates));
    }

    private void SetupCodes() =>
        _userApiMock.Setup(api => api.SendEmailVerificationCodeAsync(42, It.IsAny<CancellationToken>()))
            .ReturnsAsync(ApiResult<SendVerificationMailResponseDto>.Success(new SendVerificationMailResponseDto(42, "erika@test.de")));
}
