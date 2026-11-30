using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;
using Yarp.ReverseProxy.Forwarder;
using Yarp.ReverseProxy.Transforms;

namespace Hermes.WebFrontend.Hosting;

/// <summary>
/// Makes the API available through the website. Browsers therefore only need the address of the website, and the API does
/// not have to be public.
/// </summary>
public static class ApiProxyExtensions
{
    /// <summary>
    /// The API stops after 30 seconds and returns an error with a description, so the website waits a bit longer.
    /// </summary>
    internal static readonly TimeSpan ApiTimeout = TimeSpan.FromSeconds(40);

    private static readonly ForwarderRequestConfig _requestConfig = new() { ActivityTimeout = ApiTimeout };

    /// <summary>
    /// Registers the services for <see cref="MapHermesApi"/>, which uses and checks the address of the API on startup.
    /// </summary>
    /// <param name="services">The service collection.</param>
    /// <returns>The same service collection for chaining.</returns>
    public static IServiceCollection AddHermesApiProxy(this IServiceCollection services)
    {
        services.AddHttpForwarder();
        services.AddOptions<ApiProxyOptions>()
            .Configure<IConfiguration>((options, configuration) => options.ApiBaseUrl = configuration[nameof(ApiProxyOptions.ApiBaseUrl)])
            .Validate(
                options => Uri.TryCreate(options.ApiBaseUrl, UriKind.Absolute, out Uri? url) && url.Scheme is "http" or "https",
                "ApiBaseUrl must be the address where the website reaches the API, e.g. http://localhost:5165.");
        return services;
    }

    /// <summary>
    /// Forwards all requests that start with "/api" to the API. The API limits requests per address, so it gets the address
    /// of the visitor. "Set" replaces values that visitors send themselves.
    /// </summary>
    /// <param name="app">The website.</param>
    public static void MapHermesApi(this WebApplication app) =>
        app.MapForwarder(
                "/api/{**path}",
                app.Services.GetRequiredService<IOptions<ApiProxyOptions>>().Value.ApiBaseUrl!,
                _requestConfig,
                transforms => transforms.AddXForwarded(ForwardedTransformActions.Set))
            .AllowAnonymous()
            // Otherwise, empty error responses of the API would be replaced with the page for unknown addresses.
            .WithMetadata(new SkipStatusCodePagesAttribute());
}

/// <summary>
/// Settings for <see cref="ApiProxyExtensions"/>.
/// </summary>
public sealed class ApiProxyOptions
{
    /// <summary>
    /// The address where the website reaches the API. Only the website needs it, not the browser.
    /// </summary>
    public string? ApiBaseUrl { get; set; }
}
