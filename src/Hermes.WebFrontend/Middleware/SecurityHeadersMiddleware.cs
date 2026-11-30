using System.Globalization;
using System.Security.Cryptography;

namespace Hermes.WebFrontend.Middleware;

/// <summary>
/// Middleware that attaches hardened HTTP security headers and Content-Security-Policy (CSP) tailored for Blazor WebAssembly applications.
/// Mitigates XSS, clickjacking, MIME-sniffing, and data exfiltration while permitting WebAssembly execution and inline styles.
/// Scripts must come from the website itself. The only inline script is Blazor's import map, which needs the nonce of the
/// response (see <see cref="CspNonceExtensions.GetCspNonce"/>).
/// </summary>
public sealed class SecurityHeadersMiddleware(RequestDelegate next, IHostEnvironment environment)
{
    private const string CSP_POLICY =
        "default-src 'self'; " +
        "script-src 'self' 'wasm-unsafe-eval' 'nonce-{0}'; " +
        "style-src 'self' 'unsafe-inline'; " +
        "img-src 'self' data: https:; " +
        "font-src 'self' data:; " +
        "connect-src 'self'{1}; " +
        "frame-ancestors 'none'; " +
        "object-src 'none'; " +
        "base-uri 'self';";

    private const string PERMISSIONS_POLICY = "accelerometer=(), camera=(), geolocation=(), gyroscope=(), magnetometer=(), microphone=(), payment=(), usb=()";
    private const string HSTS_POLICY = "max-age=31536000; includeSubDomains";

    /// <summary>
    /// The app only connects to the website, which also forwards its API requests. Hot reload needs a WebSocket as well.
    /// </summary>
    private readonly string _moreConnections = environment.IsDevelopment() ? " ws://localhost:* wss://localhost:*" : string.Empty;

    /// <summary>
    /// Attaches security headers to all outgoing responses.
    /// </summary>
    /// <param name="context">The current HTTP context.</param>
    /// <returns>A Task representing the asynchronous middleware execution.</returns>
    public async Task InvokeAsync(HttpContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        // Not set right away, because the error page starts with empty headers.
        context.Response.OnStarting(() =>
        {
            AddHeaders(context);
            return Task.CompletedTask;
        });

        await next(context);
    }

    private void AddHeaders(HttpContext context)
    {
        IHeaderDictionary headers = context.Response.Headers;

        headers.TryAdd("X-Content-Type-Options", "nosniff");
        headers.TryAdd("X-Frame-Options", "DENY");
        headers.TryAdd("Referrer-Policy", "strict-origin-when-cross-origin");
        headers.TryAdd("X-XSS-Protection", "0");
        headers.TryAdd("Permissions-Policy", PERMISSIONS_POLICY);
        headers.TryAdd("Content-Security-Policy", string.Format(CultureInfo.InvariantCulture, CSP_POLICY, context.GetCspNonce(), _moreConnections));

        if (context.Request.IsHttps)
        {
            headers.TryAdd("Strict-Transport-Security", HSTS_POLICY);
        }
    }
}

/// <summary>
/// Provides the nonce for inline scripts that the Content-Security-Policy allows.
/// </summary>
public static class CspNonceExtensions
{
    private static readonly object _itemKey = new();

    /// <summary>
    /// Returns the nonce of this response. It is random and only valid for this response, so attackers cannot use it for
    /// their own scripts.
    /// </summary>
    /// <param name="context">The current HTTP context.</param>
    public static string GetCspNonce(this HttpContext context)
    {
        if (context.Items[_itemKey] is string nonce)
            return nonce;

        nonce = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));
        context.Items[_itemKey] = nonce;
        return nonce;
    }
}
