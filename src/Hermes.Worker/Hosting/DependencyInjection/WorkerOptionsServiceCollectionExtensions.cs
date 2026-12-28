namespace Hermes.Worker.Hosting.DependencyInjection;

/// <summary>
/// Adds the options that the use cases of the worker need.
/// </summary>
public static class WorkerOptionsServiceCollectionExtensions
{
    /// <summary>
    /// Reads the options from the settings. If one is not valid, the worker does not start.
    /// </summary>
    /// <param name="services">The service collection.</param>
    /// <returns>The same service collection for chaining.</returns>
    public static IServiceCollection AddHermesWorkerOptions(this IServiceCollection services)
    {
        services.AddOptions<EmailOptions>().BindConfiguration(EmailOptions.SECTION_NAME).ValidateDataAnnotations().ValidateOnStart();
        services.AddHermesNewsApiOptions().ValidateDataAnnotations().ValidateOnStart();
        services.AddOptions<HermesSiteUrlsOptions>().BindConfiguration(HermesSiteUrlsOptions.SECTION_NAME).ValidateDataAnnotations().ValidateOnStart();
        services.AddOptions<NewsletterOptions>().BindConfiguration(NewsletterOptions.SECTION_NAME).ValidateDataAnnotations().ValidateOnStart();
        services.AddOptions<UnsubscribeOptions>()
            .BindConfiguration(UnsubscribeOptions.SECTION_NAME)
            .ValidateDataAnnotations()
            .RejectPublishedSigningKey($"{UnsubscribeOptions.SECTION_NAME}:{nameof(UnsubscribeOptions.SigningKey)}", options => options.SigningKey)
            .ValidateOnStart();
        return services;
    }
}
