using System.ComponentModel.DataAnnotations;
using System.Text.Json;
using Hermes.Application.Options.Auth;
using Hermes.Application.Options.External;
using Hermes.Application.Options.Newsletter;
using Hermes.UnitTests.TestHelpers;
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

    /// <summary>
    /// Tests that the links and addresses in mails do not belong to other people by default (L34). They used to lead to
    /// hermes.de, and replies went to test.com. example.com is reserved for examples (RFC 2606).
    /// </summary>
    [Theory]
    [InlineData("Hermes.Api")]
    [InlineData("Hermes.Worker")]
    public void LinksAndAddresses_Should_NotBelongToOthers_ByDefault(string project)
    {
        JsonElement settings = JsonDocument.Parse(RepositoryFiles.Read("src", project, "appsettings.json")).RootElement;
        JsonElement site = settings.GetProperty("HermesSite");

        Assert.Equal("localhost", new Uri(site.GetProperty("PublicBaseUrl").GetString()!).Host);
        Assert.Equal("localhost", new Uri(site.GetProperty("ApiBaseUrl").GetString()!).Host);
        Assert.EndsWith("@example.com", site.GetProperty("SupportEmail").GetString());
        if (settings.TryGetProperty("Email", out JsonElement email))
        {
            Assert.EndsWith("@example.com", email.GetProperty("DefaultFromAddress").GetString());
            Assert.EndsWith("@example.com", email.GetProperty("DefaultReplyToAddress").GetString());
        }
    }

    private static bool IsValid(object options) =>
        Validator.TryValidateObject(options, new ValidationContext(options), [], validateAllProperties: true);
}
