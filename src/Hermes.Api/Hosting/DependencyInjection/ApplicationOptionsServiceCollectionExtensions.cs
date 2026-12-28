namespace Hermes.Api.Hosting.DependencyInjection;

/// <summary>
/// Adds the options of <c>Hermes.Application</c>. Options that only one part of the API needs are added there, e.g. for JWT.
/// </summary>
public static class ApplicationOptionsServiceCollectionExtensions
{
    /// <summary>
    /// Reads the options from the settings. If one is not valid, the API does not start.
    /// </summary>
    /// <param name="services">The service collection.</param>
    /// <returns>The same service collection for chaining.</returns>
    public static IServiceCollection AddHermesApplicationOptions(this IServiceCollection services)
    {
        services.AddHermesNewsApiOptions();
        services.AddOptions<HermesSiteUrlsOptions>().BindConfiguration(HermesSiteUrlsOptions.SECTION_NAME).ValidateDataAnnotations().ValidateOnStart();
        services.AddOptions<PaginationOptions>().BindConfiguration(PaginationOptions.SECTION_NAME).ValidateDataAnnotations().ValidateOnStart();
        services.AddOptions<NewsletterOptions>().BindConfiguration(NewsletterOptions.SECTION_NAME).ValidateDataAnnotations().ValidateOnStart();
        services.AddOptions<UnsubscribeOptions>()
            .BindConfiguration(UnsubscribeOptions.SECTION_NAME)
            .ValidateDataAnnotations()
            .RejectPublishedSigningKey($"{UnsubscribeOptions.SECTION_NAME}:{nameof(UnsubscribeOptions.SigningKey)}", options => options.SigningKey)
            .ValidateOnStart();
        return services;
    }
}
