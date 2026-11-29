using System.ComponentModel.DataAnnotations;
using Hermes.Application.Options.Auth;
using Hermes.Application.Options.External;
using Hermes.Application.Options.Newsletter;
using Xunit;

namespace Hermes.UnitTests.Application.Configuration;

/// <summary>
/// Verifies the signing keys and the options needed for unsubscribe links. The hosts validate them on startup, so a wrong
/// configuration stops the host instead of sending mails with unusable links.
/// </summary>
public sealed class UnsubscribeConfigurationTests
{
    /// <summary>
    /// Tests that both signing keys are required and must have at least 32 characters.
    /// </summary>
    [Theory]
    [InlineData(null, false)]
    [InlineData("", false)]
    [InlineData("                                ", false)]
    [InlineData("1234567890123456789012345678901", false)]
    [InlineData("12345678901234567890123456789012", true)]
    public void SigningKey_Should_HaveAtLeast32Characters(string? signingKey, bool isValid)
    {
        Assert.Equal(isValid, IsValid(new UnsubscribeOptions { SigningKey = signingKey! }));
        Assert.Equal(isValid, IsValid(new JwtOptions { Issuer = "Hermes", Audience = "Hermes.Api", SigningKey = signingKey! }));
    }

    /// <summary>
    /// Tests that the API URL must use HTTPS, as required for one-click unsubscribe (RFC 8058), except on localhost.
    /// </summary>
    [Theory]
    [InlineData("https://api.hermes.example", true)]
    [InlineData("https://api.hermes.example/base/", true)]
    [InlineData("http://localhost:5165", true)]
    [InlineData("http://127.0.0.1:5165", true)]
    [InlineData("http://api.hermes.example", false)]
    [InlineData("ftp://api.hermes.example", false)]
    [InlineData("api.hermes.example", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void ApiBaseUrl_Should_BeHttpsOrLocalhost(string? apiBaseUrl, bool isValid)
    {
        HermesSiteUrlsOptions options = new()
        {
            PublicBaseUrl = "https://hermes.example",
            ApiBaseUrl = apiBaseUrl!,
            SupportEmail = "support@hermes.example",
        };

        Assert.Equal(isValid, IsValid(options));
    }

    private static bool IsValid(object options) =>
        Validator.TryValidateObject(options, new ValidationContext(options), [], validateAllProperties: true);
}
