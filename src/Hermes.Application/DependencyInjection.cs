using Hermes.Application.EventHandlers;
using Hermes.Application.Observability;
using Hermes.Application.Ports.Inbound;
using Hermes.Application.Services.Maintenance;
using Hermes.Application.Services.Newsletter;
using Hermes.Application.Services.NotificationLogs;
using Hermes.Application.Services.Outbox;
using Hermes.Application.Services.Security;
using Hermes.Application.Services.Users;
using Hermes.Domain.Events;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Hermes.Application;

/// <summary>
/// Registers application use cases (inbound port implementations) in the DI container.
/// Hosts pick the use-case groups they drive; outbound ports must be provided by adapter modules.
/// </summary>
public static class DependencyInjection
{
    /// <summary>
    /// Registers the use cases driven by interactive clients (REST API): accounts, authentication,
    /// subscriptions, unsubscribe links, notification logs, and the live news feed. Includes <see cref="AddHermesApplicationCore"/>.
    /// </summary>
    /// <param name="services">The service collection.</param>
    /// <returns>The same service collection for chaining.</returns>
    public static IServiceCollection AddHermesInteractiveUseCases(this IServiceCollection services)
    {
        services.AddHermesApplicationCore();

        services.TryAddScoped<IUserService, UserService>();
        services.TryAddScoped<IUserAuthenticationService, UserAuthenticationService>();
        services.TryAddScoped<IUserVerificationService, UserVerificationService>();
        services.TryAddScoped<IPasswordResetService, PasswordResetService>();
        services.TryAddScoped<IUserTimeZoneService, UserTimeZoneService>();
        services.TryAddScoped<IAuthenticatorService, AuthenticatorService>();
        services.TryAddScoped<IAuthTokenService, AuthTokenService>();
        services.TryAddScoped<INewsletterSubscriptionService, NewsletterSubscriptionService>();
        services.TryAddScoped<INewsletterUnsubscribeService, NewsletterUnsubscribeService>();
        services.TryAddScoped<IArticleFetchingService, ArticleFetchingService>();
        services.TryAddScoped<INewsletterActivityService, NewsletterActivityService>();

        return services;
    }

    /// <summary>
    /// Registers the use cases driven by background jobs (worker): scheduler tick, digest and verification
    /// delivery, and cleanup of stale notifications and old verification mail records.
    /// Includes <see cref="AddHermesApplicationCore"/>.
    /// </summary>
    /// <param name="services">The service collection.</param>
    /// <returns>The same service collection for chaining.</returns>
    public static IServiceCollection AddHermesBackgroundUseCases(this IServiceCollection services)
    {
        services.AddHermesApplicationCore();

        services.TryAddScoped<IArticleFetchingService, ArticleFetchingService>();

        services.TryAddScoped<NewsletterDigestService>();
        services.TryAddScoped<INewsletterDigestService>(provider =>
            ActivatorUtilities.CreateInstance<NewsletterDigestLoggingDecorator>(provider, provider.GetRequiredService<NewsletterDigestService>()));

        services.TryAddScoped<VerificationDigestService>();
        services.TryAddScoped<IVerificationDigestService>(provider =>
            ActivatorUtilities.CreateInstance<VerificationDigestLoggingDecorator>(provider, provider.GetRequiredService<VerificationDigestService>()));
        services.TryAddScoped<IPasswordResetDigestService, PasswordResetDigestService>();

        services.TryAddScoped<INewsletterScheduleService, NewsletterScheduleService>();
        services.TryAddScoped<NotificationJobService>();
        services.TryAddScoped<INewsletterSchedulerRunner, NewsletterSchedulerService>();
        services.TryAddScoped<IStaleNotificationReaper, StaleNotificationReaperService>();
        services.TryAddScoped<IVerificationMailCleanup, VerificationMailCleanupService>();
        services.TryAddScoped<IOldDataCleanup, OldDataCleanupService>();

        return services;
    }

    /// <summary>
    /// Registers building blocks shared by every host: domain event handlers, outbox processing, and the system clock.
    /// Safe to call multiple times.
    /// </summary>
    /// <param name="services">The service collection.</param>
    /// <returns>The same service collection for chaining.</returns>
    public static IServiceCollection AddHermesApplicationCore(this IServiceCollection services)
    {
        services.TryAddSingleton(TimeProvider.System);

        // One meter for the whole process, so OpenTelemetry does not report the same values twice. It is never disposed.
        services.TryAddSingleton(HermesMetrics.Shared);

        services.TryAddEnumerable(ServiceDescriptor.Scoped<IDomainEventHandler<UserRegisteredEvent>, UserRegisteredEventHandler>());
        services.TryAddEnumerable(ServiceDescriptor.Scoped<IDomainEventHandler<UserEmailChangedEvent>, UserEmailChangedEventHandler>());
        services.TryAddScoped<IOutboxMessageProcessor, OutboxMessageProcessor>();

        return services;
    }
}
