namespace Hermes.Api.Hosting.DependencyInjection;

/// <summary>
/// Adds the API description (OpenAPI).
/// </summary>
public static class OpenApiServiceCollectionExtensions
{
    /// <summary>
    /// Creates the API description from the controllers and completes it, e.g. with the errors that every action can return.
    /// </summary>
    /// <param name="services">The service collection.</param>
    /// <param name="configuration">The settings of the API.</param>
    /// <returns>The same service collection for chaining.</returns>
    public static IServiceCollection AddHermesOpenApi(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddOptions<HermesOpenApiOptions>().BindConfiguration(HermesOpenApiOptions.SECTION_NAME).ValidateDataAnnotations().ValidateOnStart();

        string documentName = configuration.GetSection(HermesOpenApiOptions.SECTION_NAME).Get<HermesOpenApiOptions>()?.DocumentName ?? "v1";

        return services.AddOpenApi(documentName, options => options
            .AddDocumentTransformer<DocumentInfoTransformer>()
            .AddOperationTransformer<ErrorResponseTransformer>()
            .AddSchemaTransformer<SchemaExampleTransformer>());
    }
}
