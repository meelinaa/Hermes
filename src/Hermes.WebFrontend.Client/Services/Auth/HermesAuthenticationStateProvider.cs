using System.Globalization;
using System.Security.Claims;
using Hermes.WebFrontend.Client.Model;
using Microsoft.AspNetCore.Components.Authorization;

namespace Hermes.WebFrontend.Client.Services.Auth;

/// <summary>
/// Tells Blazor who is signed in, e.g. for pages that require this.
/// </summary>
public sealed class HermesAuthenticationStateProvider : AuthenticationStateProvider, IDisposable
{
    private readonly UserSession _session;

    public HermesAuthenticationStateProvider(UserSession session)
    {
        _session = session;
        _session.Changed += OnSessionChanged;
    }

    public override async Task<AuthenticationState> GetAuthenticationStateAsync()
    {
        SessionUserDto? user = await _session.GetUserAsync().ConfigureAwait(false);
        if (user is null)
            return new AuthenticationState(new ClaimsPrincipal(new ClaimsIdentity()));

        List<Claim> claims = [new(ClaimTypes.NameIdentifier, user.UserId.ToString(CultureInfo.InvariantCulture))];
        if (!string.IsNullOrWhiteSpace(user.Name))
            claims.Add(new Claim(ClaimTypes.Name, user.Name));

        // Only with an authentication type, the user counts as signed in.
        return new AuthenticationState(new ClaimsPrincipal(new ClaimsIdentity(claims, authenticationType: "Session")));
    }

    public void Dispose() => _session.Changed -= OnSessionChanged;

    // When a session ends, the app restarts. Without this condition, the login page would also appear right before that, and
    // entered text would be lost.
    private void OnSessionChanged(SessionUserDto? previousUser)
    {
        if (previousUser is null)
            NotifyAuthenticationStateChanged(GetAuthenticationStateAsync());
    }
}
