using System.ComponentModel.DataAnnotations;
using Hermes.Application.Options.External;
using Hermes.Infrastructure;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Xunit;

namespace Hermes.UnitTests.Application.Configuration;

/// <summary>
/// Verifies the news API options. The worker validates them on startup, so it stops instead of failing at every newsletter.
/// </summary>
public sealed class NewsApiOptionsTests
{
    /// <summary>
    /// Tests that the API key is only optional in demo mode, and that demo mode is off by default (M24).
    /// </summary>
    [Theory]
    [InlineData(null, null, false)]
    [InlineData("", null, false)]
    [InlineData("   ", false, false)]
    [InlineData("key", null, true)]
    [InlineData(null, true, true)]
    [InlineData("key", true, true)]
    public void Key_Should_OnlyBeOptionalInDemoMode(string? key, bool? demoMode, bool isValid)
    {
        NewsApiOptions options = new() { Key = key };
        if (demoMode is { } value)
            options.DemoMode = value;

        Assert.Equal(isValid, Validator.TryValidateObject(options, new ValidationContext(options), [], validateAllProperties: true));
    }

    /// <summary>
    /// Tests that settings with the former section name still work and that the new name takes precedence (M13).
    /// </summary>
    [Theory]
    [InlineData("former-key", null, "former-key")]
    [InlineData(null, "new-key", "new-key")]
    [InlineData("former-key", "new-key", "new-key")]
    public void Key_Should_UseFormerSection_When_NewOneIsMissing(string? formerKey, string? newKey, string expectedKey)
    {
        // Arrange
        Dictionary<string, string?> settings = new() { ["NewsDataIo:MaxDailyRequests"] = "42" };
        if (formerKey is not null)
            settings["NewsDataIo:Key"] = formerKey;
        if (newKey is not null)
            settings["NewsApi:Key"] = newKey;
        ServiceCollection services = new();
        services.AddSingleton<IConfiguration>(new ConfigurationBuilder().AddInMemoryCollection(settings).Build());
        services.AddHermesNewsApiOptions();
        using ServiceProvider provider = services.BuildServiceProvider();

        // Act
        NewsApiOptions options = provider.GetRequiredService<IOptions<NewsApiOptions>>().Value;

        // Assert
        Assert.Equal(expectedKey, options.Key);
        Assert.Equal(42, options.MaxDailyRequests);
    }
}
