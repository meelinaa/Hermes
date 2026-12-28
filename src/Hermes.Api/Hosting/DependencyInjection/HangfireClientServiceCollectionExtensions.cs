namespace Hermes.Api.Hosting.DependencyInjection;

/// <summary>
/// Adds the Hangfire client.
/// </summary>
public static class HangfireClientServiceCollectionExtensions
{
    /// <summary>
    /// Lets the API create jobs. It does not run them: <c>Hermes.Worker</c> does this and uses the same storage.
    /// </summary>
    /// <param name="services">The service collection.</param>
    /// <param name="configuration">The settings of the API.</param>
    /// <returns>The same service collection for chaining.</returns>
    public static IServiceCollection AddHermesHangfireClient(this IServiceCollection services, IConfiguration configuration)
    {
        // The jobs get the correlation ID of the request that created them.
        services.AddHttpContextAccessor();

        return services.AddHangfire((provider, hangfire) => hangfire
            .UseSimpleAssemblyNameTypeSerializer()
            .UseRecommendedSerializerSettings()
            .UseStorage(HangfireJobStorageFactory.Create(configuration))
            .UseFilter(new CorrelationIdClientFilter(provider.GetRequiredService<IHttpContextAccessor>()))
            .UseFilter(new HangfireTraceContextClientFilter()));
    }
}
