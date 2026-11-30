using Hermes.Api;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Options;
using Xunit;

namespace Hermes.UnitTests.Api.Integration;

/// <summary>
/// Tests that the API does not start with invalid settings. The worker uses the same code for the news API.
/// </summary>
[Collection(nameof(ApiHostCollection))]
public sealed class InvalidSettingsTests
{
    /// <summary>
    /// Tests single values, and values that do not fit together. By default, an attempt to reach the news API takes up to
    /// 10 seconds, all attempts together up to 20 seconds, and there can be up to 100 entries per page.
    /// </summary>
    [Theory]
    [InlineData("HttpResilience:MaxRetryAttempts", "11", "MaxRetryAttempts")]
    [InlineData("HttpResilience:AttemptTimeoutSeconds", "30", "Total request timeout")]
    [InlineData("HttpResilience:CircuitBreakerSamplingDurationSeconds", "19", "sampling duration")]
    [InlineData("Pagination:MaxPageSize", "0", "MaxPageSize")]
    [InlineData("Pagination:DefaultPageSize", "101", "DefaultPageSize must not be greater")]
    public void Api_Should_NotStart_When_SettingIsInvalid(string setting, string value, string expectedMessage)
    {
        // Arrange
        using InMemoryApiWebApplicationFactory factory = new();
        using WebApplicationFactory<ApiWebApplicationMarker> api = factory.WithWebHostBuilder(
            builder => builder.UseSetting(setting, value));

        // Act
        OptionsValidationException exception = Assert.Throws<OptionsValidationException>(() => api.CreateClient());

        // Assert
        Assert.Contains(expectedMessage, exception.Message, StringComparison.OrdinalIgnoreCase);
    }
}
