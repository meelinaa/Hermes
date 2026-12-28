namespace Hermes.Api.Hosting.DependencyInjection;

/// <summary>
/// Adds the support for a reverse proxy in front of the API.
/// </summary>
public static class ForwardedHeadersServiceCollectionExtensions
{
    /// <summary>
    /// Reads the address of the client and whether it uses HTTPS from <c>X-Forwarded-For</c> and <c>X-Forwarded-Proto</c>, e.g.
    /// for the rate limits. Only trusted proxies may send these headers: this computer, <c>ForwardedHeaders:KnownProxies</c>
    /// (IP addresses), and <c>ForwardedHeaders:KnownNetworks</c> (CIDR). Otherwise, clients could pretend to be somebody else.
    /// </summary>
    /// <param name="services">The service collection.</param>
    /// <param name="configuration">The settings of the API.</param>
    /// <returns>The same service collection for chaining.</returns>
    public static IServiceCollection AddHermesForwardedHeaders(this IServiceCollection services, IConfiguration configuration)
    {
        string[] knownProxies = configuration.GetSection("ForwardedHeaders:KnownProxies").Get<string[]>() ?? [];
        string[] knownNetworks = configuration.GetSection("ForwardedHeaders:KnownNetworks").Get<string[]>() ?? [];

        return services.Configure<ForwardedHeadersOptions>(options =>
        {
            options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
            options.ForwardLimit = 1;

            foreach (string proxy in knownProxies.Where(proxy => !string.IsNullOrWhiteSpace(proxy)))
                options.KnownProxies.Add(IPAddress.Parse(proxy.Trim()));

            foreach (string network in knownNetworks.Where(network => !string.IsNullOrWhiteSpace(network)))
                options.KnownIPNetworks.Add(System.Net.IPNetwork.Parse(network.Trim()));
        });
    }
}
