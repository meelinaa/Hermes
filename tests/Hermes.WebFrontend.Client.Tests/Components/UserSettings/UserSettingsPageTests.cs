namespace Hermes.WebFrontend.Client.Tests.Components.UserSettings;

/// <summary>
/// bUnit tests verifying that the parts of the profile page work together.
/// </summary>
public sealed class UserSettingsPageTests : BunitContext
{
    private readonly Mock<IUserApiClient> _api = new();

    public UserSettingsPageTests()
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
        _api.Setup(api => api.GetUserProfileAsync(42, It.IsAny<CancellationToken>()))
            .ReturnsAsync(ApiResult<UserScopeDto>.Success(new UserScopeDto { UserId = 42, Name = "Erika", Email = "erika@test.de", TimeZone = "Asia/Tokyo" }));
        _api.Setup(api => api.SendEmailVerificationCodeAsync(42, It.IsAny<CancellationToken>()))
            .ReturnsAsync(ApiResult<SendVerificationMailResponseDto>.Failure("Not sent"));
        UserSession session = new FakeWebsite(FakeWebsite.Erika).Session;
        Services.AddSingleton(session);
        Services.AddSingleton(Mock.Of<IToastNotificationService>());
        Services.AddSingleton(_api.Object);
        Services.AddSingleton(TimeProvider.System);
        Services.AddSingleton(new UserProfileRefreshStore(NullLogger<UserProfileRefreshStore>.Instance));
        Services.AddSingleton<EmailVerificationViewModel>();
        Services.AddSingleton<UserSettingsViewModel>();
        Services.AddTransient<SessionsViewModel>();
        Services.AddTransient<DeleteAccountViewModel>();
        Services.AddTransient<TimeZoneSettingsViewModel>();
        Mock<IAuthenticatorApiClient> authenticator = new();
        authenticator.Setup(api => api.GetStatusAsync(42, It.IsAny<CancellationToken>()))
            .ReturnsAsync(ApiResult<AuthenticatorStatusDto>.Success(new AuthenticatorStatusDto(false, 0)));
        Services.AddTransient(_ => new AuthenticatorSettingsViewModel(authenticator.Object));
    }

    private IRenderedComponent<ProfilePage> RenderLoadedPage()
    {
        IRenderedComponent<ProfilePage> page = Render<ProfilePage>();
        page.WaitForElement("#pf-email");
        return page;
    }

    /// <summary>
    /// The time zone appears once the profile is loaded, with the one that the API uses.
    /// </summary>
    [Fact]
    public void TimeZone_Should_BeShown_When_ProfileIsLoaded()
    {
        IRenderedComponent<ProfilePage> page = RenderLoadedPage();

        Assert.Equal("Asia/Tokyo", page.Find("#pf-time-zone").GetAttribute("value"));
    }

    /// <summary>
    /// Tests that the page shows nothing about the user before it knows them, and that the user can try again if the
    /// profile cannot be loaded.
    /// </summary>
    [Fact]
    public void Profile_Should_OnlyBeShown_When_Loaded()
    {
        // Arrange
        TaskCompletionSource<ApiResult<UserScopeDto>> response = new();
        _api.Setup(api => api.GetUserProfileAsync(42, It.IsAny<CancellationToken>())).Returns(() => response.Task);

        // Act & Assert: loading
        IRenderedComponent<ProfilePage> page = Render<ProfilePage>();
        Assert.Equal("Dein Profil wird geladen …", page.Find("[role=status]").TextContent);
        Assert.DoesNotContain("erifiziert", page.Markup);

        // Act & Assert: error
        response.SetResult(ApiResult<UserScopeDto>.Failure("Reason"));
        page.WaitForAssertion(() => Assert.Contains("Reason", page.Find("[role=alert]").TextContent));

        // Act & Assert: try again
        response = new();
        page.Find("[role=alert] button").Click();
        page.WaitForAssertion(() => Assert.Empty(page.FindAll("[role=alert]")));
        Assert.Equal("Dein Profil wird geladen …", page.Find("[role=status]").TextContent);
        response.SetResult(ApiResult<UserScopeDto>.Success(new UserScopeDto { UserId = 42, Name = "Erika", IsEmailVerified = true }));
        Assert.Equal("Verifiziert", page.WaitForElement(".user-profile-email-badge").TextContent);
    }

    /// <summary>
    /// Tests that the button for saving always shows whether all required inputs are complete. It is not in the same
    /// component as the inputs, so it used to be outdated.
    /// </summary>
    [Fact]
    public void Button_Should_ShowWhetherInputsAreComplete()
    {
        // Arrange
        IRenderedComponent<ProfilePage> page = RenderLoadedPage();
        Assert.True(IsActive());

        // Act & Assert: a new address needs the password
        page.Find("#pf-email").Input("new@test.de");
        Assert.False(IsActive());
        page.Find("#pf-current-pw").Input("secret");
        Assert.True(IsActive());

        // Act & Assert: the new password must meet the rules
        page.Find("#pf-new-pw").Input("short");
        Assert.False(IsActive());
        page.Find("#pf-new-pw").Input("New_Password_1!");
        Assert.True(IsActive());

        // Act & Assert: the name is required
        page.Find("#pf-name").Input("");
        Assert.False(IsActive());

        bool IsActive()
        {
            IElement button = page.Find(".user-profile-submit");
            Assert.Equal("Profil aktualisieren", button.TextContent.Trim());

            // It always works and explains what is missing, so screen readers must not say that it is disabled.
            Assert.Equal((false, false), (button.HasAttribute("disabled"), button.HasAttribute("aria-disabled")));
            return !button.ClassList.Contains("user-profile-submit--inactive");
        }
    }

    /// <summary>
    /// Tests that changes are not lost by accident, e.g. after clicking on a link.
    /// </summary>
    [Fact]
    public async Task Changes_Should_Stay_When_UserOpensAnotherPage()
    {
        // Arrange
        NavigationManager navigation = Services.GetRequiredService<NavigationManager>();
        IRenderedComponent<ProfilePage> page = RenderLoadedPage();
        page.Find("#pf-name").Input("Max");

        // Act
        await page.InvokeAsync(() => navigation.NavigateTo("/feed"));

        // Assert
        Assert.Equal("Änderungen verwerfen?", page.WaitForElement(".hermes-dialog__title").TextContent);
        Assert.Equal("http://localhost/", navigation.Uri);
    }

    /// <summary>
    /// Tests that no passwords are left when the page is opened again, e.g. after going back. Otherwise, the dialog
    /// would still be open with the password, so somebody else could delete the account with one click.
    /// </summary>
    [Fact]
    public async Task Passwords_Should_BeForgotten_When_PageIsClosed()
    {
        // Arrange
        IRenderedComponent<ProfilePage> page = RenderLoadedPage();
        page.Find("#pf-current-pw").Input("secret");
        page.Find("#pf-new-pw").Input("New_Password_1!");
        page.Find(".user-profile-delete-account__btn").Click();
        page.Find("#delete-account-pw").Input("secret");
        page.Find(".user-profile-verify-btn--cta").Click();

        // Act
        await DisposeComponentsAsync();
        page = RenderLoadedPage();

        // Assert
        Assert.Equal(("", ""), (page.Find("#pf-current-pw").GetAttribute("value"), page.Find("#pf-new-pw").GetAttribute("value")));
        Assert.Empty(page.FindAll(".hermes-dialog__header"));
        page.Find(".user-profile-delete-account__btn").Click();
        Assert.Equal("", page.Find("#delete-account-pw").GetAttribute("value"));
    }
}
