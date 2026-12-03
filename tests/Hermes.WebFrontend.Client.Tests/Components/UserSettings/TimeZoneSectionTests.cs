using Bunit;
using Hermes.WebFrontend.Client.ApiModels;
using Hermes.WebFrontend.Client.Components.UserSettings;
using Hermes.WebFrontend.Client.Services.Api;
using Hermes.WebFrontend.Client.Services.TimeZones;
using Hermes.WebFrontend.Client.ViewModels;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using Moq;
using Xunit;

namespace Hermes.WebFrontend.Client.Tests.Components.UserSettings;

/// <summary>
/// The time zone in the profile (<see cref="TimeZoneSection"/>).
/// </summary>
public sealed class TimeZoneSectionTests : BunitContext
{
    private readonly Mock<IUserApiClient> _api = new();

    private IRenderedComponent<TimeZoneSection> RenderSection(string browserTimeZone, string savedTimeZone = "Europe/Berlin")
    {
        FakeTimeProvider time = new();
        time.SetLocalTimeZone(TimeZoneInfo.FindSystemTimeZoneById(browserTimeZone));
        Services.AddTransient(_ => new TimeZoneSettingsViewModel(_api.Object, time));
        return Render<TimeZoneSection>(parameters => parameters
            .Add(section => section.UserId, 42)
            .Add(section => section.SavedTimeZone, savedTimeZone));
    }

    [Fact]
    public void Section_Should_ShowSavedTimeZone_WithoutHint_When_BrowserIsInTheSame()
    {
        IRenderedComponent<TimeZoneSection> section = RenderSection("Europe/Berlin");

        Assert.Equal("Europe/Berlin", section.Find("#pf-time-zone").GetAttribute("value"));
        Assert.Contains(section.FindAll("#pf-time-zone option"), option => option.TextContent == "America/New_York");
        Assert.DoesNotContain("Dein Browser", section.Markup, StringComparison.Ordinal);
        Assert.Contains("user-profile-submit--inactive", section.Find("button[type=submit]").ClassList);
    }

    /// <summary>
    /// After moving, users can take the time zone of the browser with one click. The API plans the newsletters again.
    /// </summary>
    [Fact]
    public async Task Section_Should_SaveTimeZoneOfBrowser_When_UserTakesIt()
    {
        // Arrange
        _api.Setup(api => api.ChangeTimeZoneAsync(42, "America/New_York", It.IsAny<CancellationToken>()))
            .ReturnsAsync(ApiResult<UserScopeDto>.Success(new UserScopeDto { UserId = 42, TimeZone = "America/New_York" }));
        IRenderedComponent<TimeZoneSection> section = RenderSection("America/New_York");
        Assert.Contains("Dein Browser ist in der Zeitzone America/New_York.", section.Find(".user-profile-field-hint").TextContent);

        // Act
        section.Find(".user-profile-field-hint button").Click();
        await section.Find("form").SubmitAsync();

        // Assert
        _api.Verify(api => api.ChangeTimeZoneAsync(42, "America/New_York", It.IsAny<CancellationToken>()), Times.Once);
        Assert.Equal(
            "Gespeichert. Deine Newsletter kommen jetzt zu ihren Uhrzeiten in America/New_York.",
            section.Find("[role=status]").TextContent);
        Assert.Equal("America/New_York", section.Find("#pf-time-zone").GetAttribute("value"));
        Assert.DoesNotContain("Dein Browser", section.Markup, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Section_Should_ShowError_And_KeepChoice_When_SavingFails()
    {
        _api.Setup(api => api.ChangeTimeZoneAsync(42, "Asia/Tokyo", It.IsAny<CancellationToken>()))
            .ReturnsAsync(ApiResult<UserScopeDto>.Failure("Hermes ist gerade nicht erreichbar."));
        IRenderedComponent<TimeZoneSection> section = RenderSection("Europe/Berlin");

        section.Find("#pf-time-zone").Change("Asia/Tokyo");
        await section.Find("form").SubmitAsync();

        Assert.Equal("Hermes ist gerade nicht erreichbar.", section.Find("[role=alert]").TextContent);
        Assert.Equal("Asia/Tokyo", section.Find("#pf-time-zone").GetAttribute("value"));
    }

    /// <summary>
    /// The button stays usable for the keyboard, but sends nothing while the time zone is the same.
    /// </summary>
    [Fact]
    public async Task Section_Should_SendNothing_When_TimeZoneIsTheSame()
    {
        IRenderedComponent<TimeZoneSection> section = RenderSection("Europe/Berlin");

        await section.Find("form").SubmitAsync();

        _api.VerifyNoOtherCalls();
        Assert.Empty(section.FindAll("[role=status]"));
    }

    [Fact]
    public void IanaTimeZones_Should_ListKnownNamesOnce_InOrder()
    {
        IReadOnlyList<string> zones = IanaTimeZones.GetAll("Europe/Berlin", null, "");

        Assert.Contains("Europe/Berlin", zones);
        Assert.Contains("America/New_York", zones);
        Assert.Equal(zones.Order(StringComparer.Ordinal), zones);
        Assert.Equal(zones.Distinct(), zones);
        Assert.DoesNotContain(zones, zone => zone.Contains("Standard Time", StringComparison.Ordinal));
    }

    /// <summary>
    /// On Windows, .NET outside the browser uses Windows names. The API only accepts IANA names.
    /// </summary>
    [Fact]
    public void IanaTimeZones_Should_ReturnIanaName()
    {
        Assert.Equal("Europe/Berlin", IanaTimeZones.GetId(TimeZoneInfo.FindSystemTimeZoneById("Europe/Berlin")));
        if (OperatingSystem.IsWindows())
            Assert.Equal("Europe/Berlin", IanaTimeZones.GetId(TimeZoneInfo.FindSystemTimeZoneById("W. Europe Standard Time")));
    }
}
