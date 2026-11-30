using Hangfire;
using Hermes.Application;
using Hermes.Application.Ports.Inbound;
using Hermes.Application.Services.NotificationLogs;
using Hermes.Infrastructure;
using Hermes.Infrastructure.Adapters.Outbound.Persistence.Data;
using Hermes.Notifications;
using Hermes.Notifications.Adapters.Outbound.Email;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Moq;
using Polly;
using Xunit;

namespace Hermes.UnitTests.Architecture;

/// <summary>
/// Verifies that the DI modules of the adapter projects provide every outbound port required by the use-case groups
/// each host composes. Uses <see cref="ServiceProviderOptions.ValidateOnBuild"/> so a missing registration fails here
/// instead of at runtime. Host-owned services (Hangfire storage/clients, HTTP context) are stubbed.
/// </summary>
public sealed class CompositionRootTests
{
    private const string DUMMY_CONNECTION = "Server=localhost;Database=dummy;Uid=root;Pwd=;";

    private static readonly ServiceProviderOptions StrictValidation = new()
    {
        ValidateOnBuild = true,
        ValidateScopes = true,
    };

    [Fact]
    public void ApiModules_Should_Satisfy_All_Interactive_UseCases()
    {
        // Arrange
        ServiceCollection services = CreateHostBaseline();
        services.AddSingleton(Mock.Of<IHttpContextAccessor>());

        services.AddHermesPersistence(DUMMY_CONNECTION, HermesMySqlServerVersionConstants.PinnedMysql84);
        services.AddHermesSecurityAdapters();
        services.AddHermesHangfireJobAdapters();
        services.AddHermesNewsApiClient();
        services.AddHermesInteractiveUseCases();

        // Act
        using ServiceProvider provider = services.BuildServiceProvider(StrictValidation);
        using IServiceScope scope = provider.CreateScope();

        // Assert
        Assert.NotNull(scope.ServiceProvider.GetRequiredService<IUserService>());
        Assert.NotNull(scope.ServiceProvider.GetRequiredService<IUserAuthenticationService>());
        Assert.NotNull(scope.ServiceProvider.GetRequiredService<IUserVerificationService>());
        Assert.NotNull(scope.ServiceProvider.GetRequiredService<IAuthTokenService>());
        Assert.NotNull(scope.ServiceProvider.GetRequiredService<INewsletterSubscriptionService>());
        Assert.NotNull(scope.ServiceProvider.GetRequiredService<INewsletterUnsubscribeService>());
        Assert.NotNull(scope.ServiceProvider.GetRequiredService<IArticleFetchingService>());
        Assert.NotNull(scope.ServiceProvider.GetRequiredService<IOutboxMessageProcessor>());
    }

    [Fact]
    public void WorkerModules_Should_Satisfy_All_Background_UseCases()
    {
        // Arrange
        ServiceCollection services = CreateHostBaseline();
        services.AddResiliencePipeline(SmtpEmailClient.PIPELINE_NAME, _ => { });

        services.AddHermesPersistence(DUMMY_CONNECTION, HermesMySqlServerVersionConstants.PinnedMysql84);
        services.AddHermesSecurityAdapters();
        services.AddHermesHangfireJobAdapters();
        services.AddHermesNotifications();
        services.AddHermesNewsApiClient();
        services.AddHermesBackgroundUseCases();

        // Act
        using ServiceProvider provider = services.BuildServiceProvider(StrictValidation);
        using IServiceScope scope = provider.CreateScope();

        // Assert
        Assert.NotNull(scope.ServiceProvider.GetRequiredService<NotificationJobService>());
        Assert.NotNull(scope.ServiceProvider.GetRequiredService<INewsletterSchedulerRunner>());
        Assert.NotNull(scope.ServiceProvider.GetRequiredService<IStaleNotificationReaper>());
        Assert.NotNull(scope.ServiceProvider.GetRequiredService<IVerificationMailCleanup>());
        Assert.NotNull(scope.ServiceProvider.GetRequiredService<IOldDataCleanup>());
        Assert.NotNull(scope.ServiceProvider.GetRequiredService<INewsletterDigestService>());
        Assert.NotNull(scope.ServiceProvider.GetRequiredService<IVerificationDigestService>());
        Assert.NotNull(scope.ServiceProvider.GetRequiredService<IOutboxMessageProcessor>());
    }

    [Fact]
    public void ApplicationCore_Should_Register_DomainEventHandlers_Only_Once_When_Both_UseCase_Groups_Are_Added()
    {
        // Arrange
        ServiceCollection services = new();

        // Act
        services.AddHermesInteractiveUseCases();
        services.AddHermesBackgroundUseCases();

        // Assert
        Assert.Single(services, d => d.ServiceType == typeof(IDomainEventHandler<Hermes.Domain.Events.UserRegisteredEvent>));
        Assert.Single(services, d => d.ServiceType == typeof(IDomainEventHandler<Hermes.Domain.Events.UserEmailChangedEvent>));
        Assert.Single(services, d => d.ServiceType == typeof(IOutboxMessageProcessor));
    }

    /// <summary>
    /// Services every host provides itself: logging, options infrastructure, and Hangfire client primitives.
    /// </summary>
    private static ServiceCollection CreateHostBaseline()
    {
        ServiceCollection services = new();
        services.AddLogging();
        services.AddOptions();
        services.AddSingleton<IConfiguration>(new ConfigurationBuilder().Build());
        services.AddSingleton(Mock.Of<JobStorage>());
        services.AddSingleton(Mock.Of<IBackgroundJobClient>());
        return services;
    }
}
