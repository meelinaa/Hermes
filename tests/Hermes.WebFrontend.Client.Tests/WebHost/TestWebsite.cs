using System.Net;
using Hermes.WebFrontend.Middleware;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;

namespace Hermes.WebFrontend.Client.Tests.WebHost;

/// <summary>
/// Creates the real website for tests.
/// </summary>
internal static class TestWebsite
{
    /// <summary>The address of all visitors.</summary>
    public static readonly IPAddress Visitor = IPAddress.Parse("203.0.113.5");

    /// <summary>Creates the website with the address of the API and more settings.</summary>
    public static WebApplicationFactory<SecurityHeadersMiddleware> CreateWebsite(
        this WebApplicationFactory<SecurityHeadersMiddleware> factory, string apiAddress, params (string Name, string Value)[] settings) =>
        factory.WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Development");
            builder.UseSetting("ApiBaseUrl", apiAddress);
            foreach ((string name, string value) in settings)
                builder.UseSetting(name, value);
            builder.ConfigureServices(services => services.AddSingleton<IStartupFilter, VisitorFilter>());
        });

    /// <summary>Creates a browser that neither follows redirects nor stores cookies.</summary>
    public static HttpClient CreateBrowser(
        this WebApplicationFactory<SecurityHeadersMiddleware> website, string address = "https://localhost") =>
        website.CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri(address),
            AllowAutoRedirect = false,
            HandleCookies = false,
        });

    /// <summary>
    /// Adds the visitor's address to each request, because the test server has no network connection.
    /// </summary>
    private sealed class VisitorFilter : IStartupFilter
    {
        public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
        {
            app.Use((context, continuation) =>
            {
                context.Connection.RemoteIpAddress = Visitor;
                return continuation(context);
            });
            next(app);
        };
    }
}
