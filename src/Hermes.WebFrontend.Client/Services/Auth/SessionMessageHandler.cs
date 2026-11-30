using System.Net;

namespace Hermes.WebFrontend.Client.Services.Auth;

/// <summary>
/// Handles API requests that are rejected although the website added the access token. The token may have become invalid
/// before it expired, e.g. because the API has a new signing key. So the request is sent once more with a new token. If the
/// API rejects that one as well, the session ends. Otherwise, the user would stay signed in but only see errors.
/// </summary>
public sealed class SessionMessageHandler(UserSession session) : DelegatingHandler
{
    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        HttpResponseMessage response = await base.SendAsync(request, cancellationToken).ConfigureAwait(false);
        if (response.StatusCode != HttpStatusCode.Unauthorized || !await session.TryRenewAsync(cancellationToken).ConfigureAwait(false))
            return response;

        response.Dispose();
        response = await base.SendAsync(request, cancellationToken).ConfigureAwait(false);
        if (response.StatusCode == HttpStatusCode.Unauthorized)
            await session.TrySignOutAsync().ConfigureAwait(false);

        return response;
    }
}
