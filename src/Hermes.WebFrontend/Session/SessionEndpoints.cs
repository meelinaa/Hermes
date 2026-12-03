using System.Text.Json;
using Hermes.WebFrontend.Client.Model;
using Hermes.WebFrontend.Client.Services.Auth;
using Hermes.WebFrontend.Hosting;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;

namespace Hermes.WebFrontend.Session;

/// <summary>
/// The endpoints with which the app signs in and out and finds out who is signed in. They never return any tokens.
/// </summary>
public static class SessionEndpoints
{
    /// <summary>
    /// Registers the services for <see cref="MapHermesSession"/> and <see cref="AccessTokenMiddleware"/>. Requires
    /// <see cref="ApiProxyExtensions.AddHermesApiProxy"/>.
    /// </summary>
    /// <param name="services">The service collection.</param>
    /// <returns>The same service collection for chaining.</returns>
    public static IServiceCollection AddHermesSession(this IServiceCollection services)
    {
        services.AddOptions<SessionOptions>().BindConfiguration(SessionOptions.SECTION_NAME).ValidateDataAnnotations().ValidateOnStart();
        services.TryAddSingleton(TimeProvider.System);
        services.AddSingleton<SessionService>();
        services
            .AddHttpClient(SessionService.HTTP_CLIENT_NAME, (provider, client) =>
            {
                string apiBaseUrl = provider.GetRequiredService<IOptions<ApiProxyOptions>>().Value.ApiBaseUrl!;
                client.BaseAddress = new Uri(apiBaseUrl.TrimEnd('/') + "/");
                client.Timeout = ApiProxyExtensions.ApiTimeout;
            })
            .ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler { UseCookies = false, AllowAutoRedirect = false });
        return services;
    }

    /// <summary>
    /// Adds the endpoints below "/session". They only accept requests of the app (see <see cref="AppHeader"/>).
    /// </summary>
    /// <param name="app">The website.</param>
    public static void MapHermesSession(this WebApplication app)
    {
        RouteGroupBuilder session = app.MapGroup("/session")
            .AllowAnonymous()
            .WithMetadata(new SkipStatusCodePagesAttribute());
        session.AddEndpointFilter(async (invocation, next) =>
        {
            HttpContext context = invocation.HttpContext;
            context.Response.Headers.CacheControl = "no-store";
            if (!AccessTokenMiddleware.IsFromApp(context.Request))
                return Results.BadRequest();

            try
            {
                return await next(invocation);
            }
            catch (Exception exception) when (exception is HttpRequestException or OperationCanceledException or JsonException)
            {
                // The API is not available or returned an invalid response. The proxy uses the same status code.
                return Results.StatusCode(StatusCodes.Status502BadGateway);
            }
        });

        session.MapGet("", GetUser);
        session.MapPost("", SignInAsync);
        session.MapPost("/renew", RenewAsync);
        session.MapDelete("", SignOutAsync);
        session.MapDelete("/all", SignOutEverywhereAsync);
    }

    /// <summary>
    /// Returns who is signed in, or 204 if nobody is. This only needs the cookies, so it also works without the API.
    /// </summary>
    private static IResult GetUser(HttpContext context) =>
        SessionCookies.Get(context.Request) is (string accessToken, string)
            && AccessToken.TryRead(accessToken)?.GetUser() is { } user
                ? Results.Ok(user)
                : Results.NoContent();

    /// <summary>
    /// Signs in. Errors of the API stay unchanged, so the app can show the reason, e.g. a wrong password.
    /// </summary>
    private static async Task<IResult> SignInAsync(
        SignInRequest credentials, HttpContext context, SessionService sessions, CancellationToken cancellationToken)
    {
        (SessionUserDto? user, HttpResponseMessage? rejection) = await sessions.SignInAsync(context, credentials, cancellationToken);
        if (rejection is null)
            return Results.Ok(user);

        using (rejection)
        {
            if (rejection.Headers.RetryAfter is { } retryAfter)
                context.Response.Headers.RetryAfter = retryAfter.ToString();
            return Results.Text(
                await rejection.Content.ReadAsStringAsync(cancellationToken),
                rejection.Content.Headers.ContentType?.ToString(),
                statusCode: (int)rejection.StatusCode);
        }
    }

    /// <summary>
    /// Renews the tokens even if they have not expired yet. The app needs this if the API rejects them earlier. Returns the
    /// user, 204 if the session has ended, or 503 if this is not clear for now.
    /// </summary>
    private static async Task<IResult> RenewAsync(HttpContext context, SessionService sessions) =>
        await sessions.RenewAsync(context) switch
        {
            (SessionStatus.Unavailable, _) => Results.StatusCode(StatusCodes.Status503ServiceUnavailable),
            (_, string accessToken) => Results.Ok(AccessToken.TryRead(accessToken)?.GetUser()),
            _ => Results.NoContent(),
        };

    /// <summary>
    /// Signs out on this device, even if the API is not available.
    /// </summary>
    private static async Task<IResult> SignOutAsync(HttpContext context, SessionService sessions, CancellationToken cancellationToken)
    {
        await sessions.TryEndSessionsAsync(context, allSessions: false, cancellationToken);
        SessionCookies.Delete(context);
        return Results.NoContent();
    }

    /// <summary>
    /// Signs out on all devices. If this fails, the visitor stays signed in and can try again, instead of wrongly assuming
    /// that all sessions have ended.
    /// </summary>
    private static async Task<IResult> SignOutEverywhereAsync(HttpContext context, SessionService sessions, CancellationToken cancellationToken)
    {
        if (!await sessions.TryEndSessionsAsync(context, allSessions: true, cancellationToken))
            return Results.StatusCode(StatusCodes.Status503ServiceUnavailable);

        SessionCookies.Delete(context);
        return Results.NoContent();
    }
}

/// <summary>
/// The email address and the password for signing in, and the code for two-factor sign-in if the user has turned it on. The
/// API checks all of them.
/// </summary>
internal sealed record SignInRequest(string? Email, string? Password, string? TwoFactorCode = null);
