using Hermes.WebFrontend.Client.Services.Auth;
using Microsoft.Net.Http.Headers;

namespace Hermes.WebFrontend.Session;

/// <summary>
/// Adds the visitor's access token to the API requests of the app before they are forwarded. Requests from anywhere else are
/// forwarded without it (see <see cref="AppHeader"/>). Cookies are never forwarded, because the API does not need them.
/// </summary>
internal sealed class AccessTokenMiddleware(RequestDelegate next, SessionService sessions)
{
    public static bool IsFromApp(HttpRequest request) => request.Headers[AppHeader.NAME] == AppHeader.VALUE;

    public async Task InvokeAsync(HttpContext context)
    {
        if (context.Request.Path.StartsWithSegments("/api"))
        {
            if (IsFromApp(context.Request))
            {
                // The response may contain user data and new cookies. Shared caches, e.g. of a CDN, only know that they must
                // not store it if the request has an Authorization header, which browsers no longer send.
                context.Response.Headers.CacheControl = "no-store";

                (SessionStatus status, string? accessToken) = await sessions.GetAccessTokenAsync(context);
                if (status is SessionStatus.Unavailable)
                {
                    // Without a token, the API would respond with 401, and the app would end the session.
                    context.Response.StatusCode = StatusCodes.Status503ServiceUnavailable;
                    return;
                }

                if (accessToken is not null)
                    context.Request.Headers.Authorization = $"Bearer {accessToken}";
            }

            context.Request.Headers.Remove(HeaderNames.Cookie);
        }

        await next(context);
    }
}
