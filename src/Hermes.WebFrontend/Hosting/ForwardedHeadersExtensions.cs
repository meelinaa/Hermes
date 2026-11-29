using System.Net;
using Microsoft.AspNetCore.HttpOverrides;

namespace Hermes.WebFrontend.Hosting;

/// <summary>
/// Supports proxies in front of the website, e.g. one that handles HTTPS.
/// </summary>
public static class ForwardedHeadersExtensions
{
    /// <summary>
    /// Uses the address of the visitor and the scheme (HTTPS) that a trusted proxy sends. Only proxies on this computer,
    /// <c>ForwardedHeaders:KnownProxies</c> (IP addresses), and <c>ForwardedHeaders:KnownNetworks</c> (CIDR) are trusted,
    /// as in the API. Otherwise, visitors could send another address.
    /// </summary>
    /// <param name="services">The service collection.</param>
    /// <param name="configuration">The settings of the website.</param>
    /// <returns>The same service collection for chaining.</returns>
    public static IServiceCollection AddHermesForwardedHeaders(this IServiceCollection services, IConfiguration configuration) =>
        services.Configure<ForwardedHeadersOptions>(options =>
        {
            options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
            foreach (string proxy in configuration.GetSection("ForwardedHeaders:KnownProxies").Get<string[]>() ?? [])
                options.KnownProxies.Add(IPAddress.Parse(proxy));
            foreach (string network in configuration.GetSection("ForwardedHeaders:KnownNetworks").Get<string[]>() ?? [])
                options.KnownIPNetworks.Add(System.Net.IPNetwork.Parse(network));
        });
}
