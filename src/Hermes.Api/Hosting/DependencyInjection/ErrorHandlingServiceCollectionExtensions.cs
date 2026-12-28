namespace Hermes.Api.Hosting.DependencyInjection;

/// <summary>
/// Adds the error responses.
/// </summary>
public static class ErrorHandlingServiceCollectionExtensions
{
    /// <summary>
    /// Makes all errors use the same format (<c>application/problem+json</c>), also unexpected ones.
    /// </summary>
    /// <param name="services">The service collection.</param>
    /// <returns>The same service collection for chaining.</returns>
    public static IServiceCollection AddHermesErrorHandling(this IServiceCollection services) =>
        services
            .AddProblemDetails()
            .AddExceptionHandler<GlobalExceptionHandler>();
}
