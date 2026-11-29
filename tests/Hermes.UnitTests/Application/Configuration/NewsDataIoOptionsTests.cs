using System.ComponentModel.DataAnnotations;
using Hermes.Application.Options.External;
using Xunit;

namespace Hermes.UnitTests.Application.Configuration;

/// <summary>
/// Verifies the news API options. The worker validates them on startup, so it stops instead of failing at every newsletter.
/// </summary>
public sealed class NewsDataIoOptionsTests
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
        NewsDataIoOptions options = new() { Key = key };
        if (demoMode is { } value)
            options.DemoMode = value;

        Assert.Equal(isValid, Validator.TryValidateObject(options, new ValidationContext(options), [], validateAllProperties: true));
    }
}
