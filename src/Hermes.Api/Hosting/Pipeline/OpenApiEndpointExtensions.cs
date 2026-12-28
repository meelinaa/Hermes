namespace Hermes.Api.Hosting.Pipeline;

/// <summary>
/// The address of the API description (OpenAPI).
/// </summary>
public static class OpenApiEndpointExtensions
{
    /// <summary>
    /// Offers the API description. Outside of development, it must be turned on, and clients must send the key. Otherwise, the
    /// response is the same as if there were no description. The check belongs to the endpoint, so it applies to every path.
    /// </summary>
    /// <param name="app">The API.</param>
    public static void MapHermesOpenApi(this WebApplication app)
    {
        HermesOpenApiOptions options = app.Services.GetRequiredService<IOptions<HermesOpenApiOptions>>().Value;
        if (app.Environment.IsDevelopment())
            app.MapOpenApi(options.RoutePattern);
        else if (options.MapInProduction)
            app.MapOpenApi(options.RoutePattern).AddEndpointFilter(new DocumentationKeyFilter(options));
    }
}
