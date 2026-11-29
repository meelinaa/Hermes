using System.Net;
using Hermes.WebFrontend.Middleware;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Logging;
using Xunit;

namespace Hermes.WebFrontend.Client.Tests.WebHost;

/// <summary>
/// Tests <see cref="SecurityHeadersMiddleware"/> with a small real server.
/// </summary>
public sealed class SecurityHeadersMiddlewareTests
{
    /// <summary>
    /// Tests that the error page also has the security headers. ASP.NET Core removes all headers before it creates this page.
    /// </summary>
    [Fact]
    public async Task Error_page_has_security_headers()
    {
        // Arrange
        WebApplicationBuilder builder = WebApplication.CreateBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.UseTestServer();
        await using WebApplication app = builder.Build();
        app.UseMiddleware<SecurityHeadersMiddleware>();
        app.UseExceptionHandler(error => error.Run(context => context.Response.WriteAsync("Error page")));
        app.Run(_ => throw new InvalidOperationException("Test"));
        await app.StartAsync();

        // Act
        using HttpResponseMessage response = await app.GetTestClient().GetAsync("/");

        // Assert
        Assert.Equal((HttpStatusCode.InternalServerError, "Error page"), (response.StatusCode, await response.Content.ReadAsStringAsync()));
        Assert.Equal("nosniff", Assert.Single(response.Headers.GetValues("X-Content-Type-Options")));
        Assert.Contains("script-src 'self'", Assert.Single(response.Headers.GetValues("Content-Security-Policy")));
    }
}
