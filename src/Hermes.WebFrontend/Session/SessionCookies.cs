namespace Hermes.WebFrontend.Session;

/// <summary>
/// Stores the visitor's tokens in cookies. Scripts cannot read them (HttpOnly), and browsers never send them with requests
/// from other websites (SameSite=Strict). With HTTPS, they are only sent encrypted (Secure), and the prefix "__Host-Http-"
/// prevents subdomains and scripts from setting them. These are the recommendations of RFC 10017, section 6.1.3.2.
/// </summary>
internal static class SessionCookies
{
    private const string ACCESS = "hermes-access";
    private const string REFRESH = "hermes-refresh";

    /// <returns>The tokens. Each is <see langword="null"/> if the visitor has no such cookie, or if it is empty.</returns>
    public static (string? AccessToken, string? RefreshToken) Get(HttpRequest request) =>
        (Get(request, ACCESS), Get(request, REFRESH));

    /// <summary>
    /// Stores new tokens. Both cookies remain for the same time, because the access token also says who is signed in. The
    /// website replaces it before it expires.
    /// </summary>
    /// <param name="context">The current request.</param>
    /// <param name="tokens">The tokens from the API.</param>
    /// <param name="idleTimeout">After this time without any activity, visitors have to sign in again.</param>
    /// <param name="now">The current time.</param>
    public static void Set(HttpContext context, SessionTokens tokens, TimeSpan idleTimeout, DateTimeOffset now)
    {
        TimeSpan refreshLifetime = tokens.RefreshTokenExpiresAt - now;
        CookieOptions options = CreateOptions(context.Request);

        // Max-Age and not Expires, because the clock of the visitor may be wrong.
        options.MaxAge = refreshLifetime < idleTimeout ? refreshLifetime : idleTimeout;
        context.Response.Cookies.Append(GetFullName(context.Request, ACCESS), tokens.AccessToken, options);
        context.Response.Cookies.Append(GetFullName(context.Request, REFRESH), tokens.RefreshToken, options);
    }

    public static void Delete(HttpContext context)
    {
        CookieOptions options = CreateOptions(context.Request);
        context.Response.Cookies.Delete(GetFullName(context.Request, ACCESS), options);
        context.Response.Cookies.Delete(GetFullName(context.Request, REFRESH), options);
    }

    private static string? Get(HttpRequest request, string name) => request.Cookies[GetFullName(request, name)];

    private static CookieOptions CreateOptions(HttpRequest request) => new()
    {
        HttpOnly = true,
        IsEssential = true,
        Path = "/",
        SameSite = SameSiteMode.Strict,
        Secure = request.IsHttps,
    };

    private static string GetFullName(HttpRequest request, string name) => request.IsHttps ? "__Host-Http-" + name : name;
}
