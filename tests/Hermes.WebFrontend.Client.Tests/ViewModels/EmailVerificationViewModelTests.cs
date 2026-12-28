namespace Hermes.WebFrontend.Client.Tests.ViewModels;

/// <summary>
/// Unit tests verifying in <see cref="EmailVerificationViewModel"/> that codes are sent and checked, and how long users have
/// to wait for another one.
/// </summary>
public sealed class EmailVerificationViewModelTests
{
    private const string EMAIL = "erika@test.de";

    private readonly Mock<IUserApiClient> _userApiMock = new();
    private readonly Mock<IToastNotificationService> _toastMock = new();
    private readonly FakeTimeProvider _time = new();
    private readonly EmailVerificationViewModel _sut;

    public EmailVerificationViewModelTests()
    {
        _sut = new EmailVerificationViewModel(
            _userApiMock.Object, new UserProfileRefreshStore(NullLogger<UserProfileRefreshStore>.Instance), _toastMock.Object, _time);
        _userApiMock.Setup(api => api.SendEmailVerificationCodeAsync(42, It.IsAny<CancellationToken>()))
            .ReturnsAsync(ApiResult<SendVerificationMailResponseDto>.Success(new SendVerificationMailResponseDto(42, EMAIL)));
    }

    /// <summary>
    /// Tests that opening the dialog sends a code, but that users have to wait for another one, also after closing the
    /// dialog. The countdown follows the clock instead of counting. It used to stop when the browser paused the page,
    /// e.g. while the user opened the mail on a phone. It also took three times as long as the API requires.
    /// </summary>
    [Fact]
    public async Task OpenAsync_Should_SendOneCodePerMinute()
    {
        // Act & Assert: the first code
        await _sut.OpenAsync(42, EMAIL);
        Assert.Equal((true, 60, "Neuer Code in 1:00"), (_sut.IsOpen, _sut.SecondsUntilNextCode, _sut.SendButtonText));

        // Act & Assert: no second code yet
        _sut.Close();
        _time.Advance(TimeSpan.FromSeconds(59.5));
        await _sut.OpenAsync(42, EMAIL);
        Assert.Equal((null, "Neuer Code in 0:01"), (_sut.SendError, _sut.SendButtonText));
        VerifyCodes(1);

        // Act & Assert: the second code
        _time.Advance(TimeSpan.FromSeconds(0.5));
        Assert.Equal((0, "Neuen Code senden"), (_sut.SecondsUntilNextCode, _sut.SendButtonText));
        await _sut.SendCodeAsync();
        VerifyCodes(2);
    }

    /// <summary>
    /// Tests that the countdown is shown every second, but only while the dialog is open. It continues when the dialog opens
    /// again.
    /// </summary>
    [Fact]
    public async Task Countdown_Should_OnlyUpdatePage_While_DialogIsOpen()
    {
        // Arrange
        await _sut.OpenAsync(42, EMAIL);
        int updates = 0;
        _sut.StateChanged += () => updates++;

        // Act & Assert: open
        _time.Advance(TimeSpan.FromSeconds(3));
        Assert.Equal(3, updates);

        // Act & Assert: the last update shows that the countdown has ended
        _time.Advance(TimeSpan.FromSeconds(57));
        Assert.Equal((4, 0), (updates, _sut.SecondsUntilNextCode));
        _time.Advance(TimeSpan.FromSeconds(10));
        Assert.Equal(4, updates);

        // Act & Assert: closed
        await _sut.SendCodeAsync();
        _sut.Close();
        updates = 0;
        _time.Advance(TimeSpan.FromSeconds(10));
        Assert.Equal(0, updates);

        // Act & Assert: open again
        await _sut.OpenAsync(42, EMAIL);
        updates = 0;
        _time.Advance(TimeSpan.FromSeconds(3));
        Assert.Equal((3, 47), (updates, _sut.SecondsUntilNextCode));
    }

    /// <summary>
    /// Tests that it is not an error if a code has just been sent, e.g. automatically after registering. Users only see
    /// the countdown. If they have to wait for hours, a message is easier to understand.
    /// </summary>
    [Theory]
    [InlineData(45, null, "Neuer Code in 0:45")]
    [InlineData(7_200, "Reason", "Neuen Code senden")]
    public async Task SendCodeAsync_Should_OnlyShowCountdown_When_CodeWasJustSent(
        int retryAfterSeconds, string? expectedError, string expectedText)
    {
        // Arrange
        SetupFailure(HermesProblemTypeConstants.VERIFICATION_MAIL_LIMIT_REACHED, TimeSpan.FromSeconds(retryAfterSeconds));

        // Act
        await _sut.OpenAsync(42, EMAIL);

        // Assert
        Assert.Equal(
            (expectedError, expectedText, retryAfterSeconds, false),
            (_sut.SendError, _sut.SendButtonText, _sut.SecondsUntilNextCode, _sut.IsSending));
    }

    /// <summary>
    /// Tests that other errors are shown, and that the user can try again right away.
    /// </summary>
    [Fact]
    public async Task SendCodeAsync_Should_ShowOtherErrors()
    {
        // Arrange
        SetupFailure(problemType: null, retryAfter: null);

        // Act
        await _sut.OpenAsync(42, EMAIL);

        // Assert
        Assert.Equal(("Reason", 0, "Neuen Code senden"), (_sut.SendError, _sut.SecondsUntilNextCode, _sut.SendButtonText));
    }

    /// <summary>
    /// Tests that only one code is sent at a time, e.g. after clicking twice. The test also ends if this does not work.
    /// </summary>
    [Fact]
    public async Task SendCodeAsync_Should_IgnoreSecondCall_While_Running()
    {
        // Arrange
        TaskCompletionSource<ApiResult<SendVerificationMailResponseDto>> response = new();
        _userApiMock.Setup(api => api.SendEmailVerificationCodeAsync(42, It.IsAny<CancellationToken>())).Returns(response.Task);

        // Act
        Task send = _sut.OpenAsync(42, EMAIL);
        string text = _sut.SendButtonText;
        Task sendAgain = _sut.SendCodeAsync();
        response.SetResult(ApiResult<SendVerificationMailResponseDto>.Failure("Reason"));
        await Task.WhenAll(send, sendAgain);

        // Assert
        Assert.Equal("Wird gesendet…", text);
        VerifyCodes(1);
    }

    /// <summary>
    /// Tests that the code can contain spaces, e.g. after copying it from the mail.
    /// </summary>
    [Fact]
    public async Task ConfirmAsync_Should_VerifyEmail_AndCloseDialog()
    {
        // Arrange
        UserScopeDto verifiedUser = new() { UserId = 42, Email = EMAIL, Name = "Erika", IsEmailVerified = true };
        _userApiMock.Setup(api => api.ConfirmEmailVerificationCodeAsync(42, "123456", It.IsAny<CancellationToken>()))
            .ReturnsAsync(ApiResult<UserScopeDto>.Success(verifiedUser));
        List<UserScopeDto> verified = [];
        _sut.Verified += verified.Add;
        await _sut.OpenAsync(42, EMAIL);
        _sut.Code = " 123 456 ";

        // Act
        bool success = await _sut.ConfirmAsync();

        // Assert
        Assert.Equal((true, false, ""), (success, _sut.IsOpen, _sut.Code));
        Assert.Same(verifiedUser, Assert.Single(verified));
        _toastMock.Verify(t => t.ShowSuccess("E-Mail-Adresse wurde erfolgreich verifiziert.", "E-Mail"), Times.Once);
    }

    /// <summary>
    /// Tests that the user learns what to do if the code is missing or wrong, and can try again.
    /// </summary>
    [Theory]
    [InlineData(" ", "Gib den Code aus der E-Mail ein.")]
    [InlineData("654321", "Der Code ist falsch oder nicht mehr gültig. Prüfe ihn, oder fordere einen neuen an.")]
    public async Task ConfirmAsync_Should_ShowError_When_CodeIsMissingOrWrong(string code, string expectedError)
    {
        // Arrange
        _userApiMock.Setup(api => api.ConfirmEmailVerificationCodeAsync(42, "654321", It.IsAny<CancellationToken>()))
            .ReturnsAsync(ApiResult<UserScopeDto>.Failure("Other text", statusCode: 400));
        await _sut.OpenAsync(42, EMAIL);
        _sut.Code = code;

        // Act
        bool success = await _sut.ConfirmAsync();

        // Assert
        Assert.Equal((false, true, false, expectedError), (success, _sut.IsOpen, _sut.IsConfirming, _sut.CodeError));
    }

    private void SetupFailure(string? problemType, TimeSpan? retryAfter) =>
        _userApiMock.Setup(api => api.SendEmailVerificationCodeAsync(42, It.IsAny<CancellationToken>()))
            .ReturnsAsync(ApiResult<SendVerificationMailResponseDto>.Failure("Reason", problemType) with { RetryAfter = retryAfter });

    private void VerifyCodes(int count) =>
        _userApiMock.Verify(api => api.SendEmailVerificationCodeAsync(42, It.IsAny<CancellationToken>()), Times.Exactly(count));
}
