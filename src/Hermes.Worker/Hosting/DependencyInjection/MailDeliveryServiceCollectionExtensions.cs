namespace Hermes.Worker.Hosting.DependencyInjection;

/// <summary>
/// Adds the mails.
/// </summary>
public static class MailDeliveryServiceCollectionExtensions
{
    /// <summary>
    /// Adds the templates and the client for the mail server. It repeats mails after temporary problems, and does not send
    /// too many at once.
    /// </summary>
    /// <param name="services">The service collection.</param>
    /// <returns>The same service collection for chaining.</returns>
    public static IServiceCollection AddHermesMailDelivery(this IServiceCollection services)
    {
        services.AddHermesNotifications();

        // The time limit applies to all attempts together. Each attempt counts towards the rate limit.
        services.AddResiliencePipeline(SmtpEmailClient.PIPELINE_NAME, (pipeline, context) => pipeline
            .AddTimeout(TimeSpan.FromMinutes(1))
            .AddRetry(new RetryStrategyOptions
            {
                ShouldHandle = new PredicateBuilder().Handle<Exception>(SmtpErrors.IsTemporary),
                MaxRetryAttempts = 3,
                Delay = TimeSpan.FromSeconds(context.ServiceProvider.GetRequiredService<EmailOptions>().RetryDelaySeconds),
                BackoffType = DelayBackoffType.Exponential,
            })
            .AddRateLimiter(SharedRateLimiterFactory.Create(context.ServiceProvider, "smtp_global_ratelimit")));

        return services;
    }
}
