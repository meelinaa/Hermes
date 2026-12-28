namespace Hermes.Worker.Hosting.DependencyInjection;

/// <summary>
/// Adds the Hangfire servers, which run the jobs.
/// </summary>
public static class HangfireServerServiceCollectionExtensions
{
    /// <summary>
    /// Adds one server for newsletters and one for all other jobs. So many newsletters never delay mails with codes.
    /// </summary>
    /// <param name="services">The service collection.</param>
    /// <param name="configuration">The settings of the worker.</param>
    /// <returns>The same service collection for chaining.</returns>
    public static IServiceCollection AddHermesHangfireServers(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddHangfire(hangfire => hangfire
            .UseSimpleAssemblyNameTypeSerializer()
            .UseRecommendedSerializerSettings()
            .UseStorage(HangfireJobStorageFactory.Create(configuration))
            .UseFilter(new AutomaticRetryAttribute
            {
                Attempts = 3,
                OnAttemptsExceeded = AttemptsExceededAction.Fail,
                ExceptOn = [typeof(PermanentJobFailureException), typeof(EmailRejectedException)],
            })
            .UseFilter(new NewsletterQueueFilter())
            .UseFilter(new CorrelationIdServerFilter())
            .UseFilter(new HangfireTraceContextServerFilter()));

        // Only one of the servers has to run the schedulers.
        services.AddHangfireServer(options => options.WorkerCount = 5);
        services.AddHangfireServer(options =>
        {
            options.Queues = [NewsletterQueueFilter.QUEUE_NAME];
            options.WorkerCount = 10;
            options.IsLightweightServer = true;
        });
        return services;
    }
}
