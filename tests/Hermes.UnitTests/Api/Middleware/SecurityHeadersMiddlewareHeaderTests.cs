using Hermes.Api.Middleware;
using Microsoft.AspNetCore.Http;
using Xunit;

namespace Hermes.UnitTests.Api.Middleware;

/// <summary>
/// Contains unit tests for <see cref="SecurityHeadersMiddleware"/>.
/// </summary>
public sealed class SecurityHeadersMiddlewareHeaderTests
{
    /// <summary>
    /// Tests that security headers (nosniff, DENY, CSP, etc.) are injected into all HTTP responses.
    /// </summary>
    [Fact]
    public async Task InvokeAsync_Should_AttachSecurityHeaders()
    {
        // Arrange
        DefaultHttpContext context = new();
        context.Request.IsHttps = false;

        SecurityHeadersMiddleware middleware = new(_ => Task.CompletedTask);

        // Act
        await middleware.InvokeAsync(context);

        // Assert
        Assert.Equal("nosniff", context.Response.Headers["X-Content-Type-Options"]);
        Assert.Equal("DENY", context.Response.Headers["X-Frame-Options"]);
        Assert.Equal("strict-origin-when-cross-origin", context.Response.Headers["Referrer-Policy"]);
        Assert.Equal("0", context.Response.Headers["X-XSS-Protection"]);
        Assert.False(context.Response.Headers.ContainsKey("Strict-Transport-Security"));
    }

    /// <summary>
    /// Only the Hangfire dashboard may show images from <c>data:</c> and add the style of its charts.
    /// </summary>
    [Theory]
    [InlineData("/hangfire", true)]
    [InlineData("/hangfire/jobs/enqueued", true)]
    [InlineData("/HANGFIRE/recurring", true)]
    [InlineData("/hangfirex", false)]
    [InlineData("/api/v1/users/1", false)]
    [InlineData("/", false)]
    public async Task InvokeAsync_Should_OnlyRelaxContentSecurityPolicy_ForTheDashboard(string path, bool isDashboard)
    {
        DefaultHttpContext context = new();
        context.Request.Path = path;
        SecurityHeadersMiddleware middleware = new(_ => Task.CompletedTask);

        await middleware.InvokeAsync(context);

        string policy = context.Response.Headers.ContentSecurityPolicy.ToString();
        Assert.Equal(isDashboard, policy == SecurityHeadersMiddleware.DASHBOARD_CSP_POLICY);
        Assert.Equal(isDashboard, policy.Contains("data:", StringComparison.Ordinal));
        Assert.Contains("default-src 'self'; ", policy, StringComparison.Ordinal);
        Assert.Contains("frame-ancestors 'none'", policy, StringComparison.Ordinal);
        Assert.DoesNotContain("unsafe-inline", policy, StringComparison.Ordinal);
        Assert.DoesNotContain("unsafe-eval", policy, StringComparison.Ordinal);
        Assert.DoesNotContain("script-src", policy, StringComparison.Ordinal);
    }

    /// <summary>
    /// Tests that Strict-Transport-Security header is attached when the request is served over HTTPS.
    /// </summary>
    [Fact]
    public async Task InvokeAsync_Should_AttachHstsHeader_WhenRequestIsHttps()
    {
        // Arrange
        DefaultHttpContext context = new();
        context.Request.IsHttps = true;

        SecurityHeadersMiddleware middleware = new(_ => Task.CompletedTask);

        // Act
        await middleware.InvokeAsync(context);

        // Assert
        Assert.True(context.Response.Headers.ContainsKey("Strict-Transport-Security"));
        Assert.Equal("max-age=31536000; includeSubDomains", context.Response.Headers["Strict-Transport-Security"]);
    }
}
