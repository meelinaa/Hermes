using Hermes.Api;
using Hermes.Application.Options.Auth;
using Hermes.Infrastructure.Adapters.Outbound.Security;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using Moq;
using Xunit;

namespace Hermes.UnitTests.Api.Integration;

/// <summary>
/// Tests that the real API does not start with a signing key that has been published (M18).
/// </summary>
[Collection(nameof(ApiHostCollection))]
public sealed class PublishedSigningKeyTests
{
    private const string PUBLISHED_KEY = "DEV_LOCAL_SIGNING_KEY_MIN_32_CHARS_LONG_SECRET";

    [Theory]
    [InlineData("Jwt:SigningKey")]
    [InlineData("Unsubscribe:SigningKey")]
    public void Api_Should_NotStart_When_SigningKeyIsPublished(string setting)
    {
        // Arrange
        using InMemoryApiWebApplicationFactory factory = new();
        using WebApplicationFactory<ApiWebApplicationMarker> api = factory.WithWebHostBuilder(
            builder => builder.UseSetting(setting, PUBLISHED_KEY));

        // Act
        OptionsValidationException exception = Assert.Throws<OptionsValidationException>(() => api.CreateClient());

        // Assert
        Assert.Contains($"{setting} has been published", exception.Message);
        Assert.DoesNotContain(PUBLISHED_KEY, exception.Message);
    }

    /// <summary>
    /// Tests that published keys are only allowed in development, even with spaces around them. Other keys are always allowed.
    /// </summary>
    [Theory]
    [InlineData(PUBLISHED_KEY, "Production", false)]
    [InlineData(" " + PUBLISHED_KEY + " ", "Staging", false)]
    [InlineData(PUBLISHED_KEY, "Development", true)]
    [InlineData(PUBLISHED_KEY + "!", "Production", true)]
    [InlineData(null, "Production", true)]
    public void RejectPublishedSigningKey_Should_OnlyAllowPublishedKeysInDevelopment(string? signingKey, string environment, bool isAllowed)
    {
        // Arrange
        ServiceCollection services = new();
        services.AddSingleton(Mock.Of<IHostEnvironment>(e => e.EnvironmentName == environment));
        services.AddOptions<JwtOptions>()
            .Configure(options => options.SigningKey = signingKey!)
            .RejectPublishedSigningKey("Jwt:SigningKey", options => options.SigningKey);
        using ServiceProvider provider = services.BuildServiceProvider();

        // Act
        Exception? exception = Record.Exception(() => provider.GetRequiredService<IOptions<JwtOptions>>().Value);

        // Assert
        Assert.Equal(isAllowed, exception is null);
        Assert.True(exception is null or OptionsValidationException);
    }
}
