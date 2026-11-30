using Hermes.Application.Options.Email;
using Hermes.UnitTests.TestHelpers;
using Hermes.Worker.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Moq;
using Xunit;

namespace Hermes.UnitTests.Worker;

/// <summary>
/// Verifies what the worker logs about the mail server on startup.
/// </summary>
public sealed class SmtpSettingsLogTests
{
    /// <summary>
    /// Tests that the worker warns if it would send the password without encryption (M14), but never logs the password.
    /// Local mail servers like MailHog need neither.
    /// </summary>
    [Theory]
    [InlineData(false, "user", 1)]
    [InlineData(false, "", 0)]
    [InlineData(true, "user", 0)]
    public void Worker_Should_Warn_When_PasswordWouldNotBeEncrypted(bool enableSsl, string username, int expectedWarnings)
    {
        // Arrange
        CapturingLogger<SmtpSettingsLogTests> logger = new();
        ServiceCollection services = new();
        services.AddSingleton(Mock.Of<ILoggerFactory>(factory => factory.CreateLogger(It.IsAny<string>()) == logger));
        services.AddSingleton(new EmailOptions
        {
            Host = "mail.example.com",
            Port = 587,
            EnableSsl = enableSsl,
            Username = username,
            Password = "secret-password",
            DefaultFromAddress = "hermes@example.com",
        });
        using ServiceProvider provider = services.BuildServiceProvider();

        // Act
        Mock.Of<IHost>(host => host.Services == provider).LogSmtpDevHints();

        // Assert
        Assert.Equal(expectedWarnings, logger.Entries.Count(entry => entry.Level == LogLevel.Warning));
        Assert.Contains(logger.Entries, entry => entry.Message.Contains("mail.example.com:587"));
        Assert.DoesNotContain(logger.Entries, entry => entry.Message.Contains("secret-password"));
    }
}
