using Hangfire.Dashboard;
using Hermes.Api.Hosting;
using Hermes.Api.Options;
using Xunit;

namespace Hermes.UnitTests.Api.Hosting;

/// <summary>
/// Who may use the Hangfire dashboard. The integration tests check the dashboard itself.
/// </summary>
public sealed class HangfireDashboardAccessTests
{
    [Fact]
    public void ChooseAccess_Should_AskForPassword_When_PasswordIsSet()
    {
        HangfireDashboardOptions options = new() { Password = "0123456789abcdef" };

        Assert.IsType<HangfireDashboardPasswordFilter>(HangfireDashboardExtensions.ChooseAccess(options, isDevelopment: false));
        Assert.IsType<HangfireDashboardPasswordFilter>(HangfireDashboardExtensions.ChooseAccess(options, isDevelopment: true));
    }

    [Fact]
    public void ChooseAccess_Should_OnlyAllowThisComputer_When_DevelopmentHasNoPassword()
    {
        Assert.IsType<LocalRequestsOnlyAuthorizationFilter>(HangfireDashboardExtensions.ChooseAccess(new HangfireDashboardOptions(), isDevelopment: true));
    }

    [Fact]
    public void ChooseAccess_Should_TurnDashboardOff_When_ProductionHasNoPassword()
    {
        Assert.Null(HangfireDashboardExtensions.ChooseAccess(new HangfireDashboardOptions(), isDevelopment: false));
    }

    [Theory]
    [InlineData("Basic YWRtaW46c2VjcmV0", "admin:secret")]
    [InlineData("basic YWRtaW46c2VjcmV0", "admin:secret")]
    // Base64 ignores spaces.
    [InlineData("Basic  YWRtaW46c2VjcmV0 ", "admin:secret")]
    // The password may contain colons. Only the first one separates it from the user name.
    [InlineData("Basic YWRtaW46c2U6Y3JldA==", "admin:se:cret")]
    // Browsers send UTF-8 because the dashboard asks for it.
    [InlineData("Basic w6RkbWluOnPDvMOfOg==", "ädmin:süß:")]
    public void ReadCredentials_Should_ReturnUserAndPassword(string header, string expected)
    {
        Assert.Equal(expected, HangfireDashboardPasswordFilter.ReadCredentials(header));
    }

    [Theory]
    [InlineData("")]
    [InlineData("Bearer YWRtaW46c2VjcmV0")]
    [InlineData("BasicYWRtaW46c2VjcmV0")]
    [InlineData("Basic not base64!")]
    public void ReadCredentials_Should_ReturnNull_When_HeaderHasNoCredentials(string header)
    {
        Assert.Null(HangfireDashboardPasswordFilter.ReadCredentials(header));
    }

    [Fact]
    public void ReadCredentials_Should_ReturnNull_When_TextIsNotUtf8()
    {
        string header = "Basic " + Convert.ToBase64String([0x61, 0x3A, 0xFF, 0xFE]);

        Assert.Null(HangfireDashboardPasswordFilter.ReadCredentials(header));
    }
}
