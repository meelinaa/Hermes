using Hermes.Application.Options.Email;
using Hermes.Application.Ports.Outbound.Notifications;
using Hermes.Notifications.Adapters.Outbound.Email;
using Hermes.Notifications.Adapters.Outbound.Rendering.Services;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;

namespace Hermes.Notifications;

/// <summary>
/// Registers the notification adapters (SMTP delivery and HTML rendering) for the application's outbound ports.
/// </summary>
public static class DependencyInjection
{
    /// <summary>
    /// Registers <see cref="IEmailProvider"/>, <see cref="INewsletterHtmlService"/>, and <see cref="IVerificationHtmlService"/>.
    /// Requires <see cref="EmailOptions"/> to be bound by the host and an <c>"smtp-retry"</c> resilience pipeline to be registered.
    /// </summary>
    /// <param name="services">The service collection.</param>
    /// <returns>The same service collection for chaining.</returns>
    public static IServiceCollection AddHermesNotifications(this IServiceCollection services)
    {
        services.TryAddSingleton(sp => sp.GetRequiredService<IOptions<EmailOptions>>().Value);
        services.TryAddSingleton<IEmailProvider, SmtpEmailClient>();
        services.TryAddSingleton<INewsletterHtmlService, NewsletterHtmlService>();
        services.TryAddSingleton<IVerificationHtmlService, VerificationHtmlService>();
        return services;
    }
}
