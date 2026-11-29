using Hermes.Domain.ValueObjects;

namespace Hermes.Application.Ports.Outbound.Security;

/// <summary>
/// Outbound port for the signed tokens in unsubscribe links.
/// A token authorizes exactly one action: unsubscribing one user from one newsletter subscription. It does not expire,
/// because the link in an old mail must keep working.
/// </summary>
public interface IUnsubscribeTokenProvider
{
    /// <summary>
    /// Creates a URL-safe token for the given subscription.
    /// </summary>
    /// <param name="userId">The owner of the subscription.</param>
    /// <param name="newsletterId">The newsletter subscription.</param>
    /// <returns>The signed token.</returns>
    string CreateToken(UserId userId, NewsletterId newsletterId);

    /// <summary>
    /// Validates the signature of a token and reads the subscription it was created for.
    /// </summary>
    /// <param name="token">The token from the link. Untrusted input.</param>
    /// <param name="userId">The owner of the subscription if the token is valid.</param>
    /// <param name="newsletterId">The newsletter subscription if the token is valid.</param>
    /// <returns><see langword="true"/> if the token is valid; otherwise <see langword="false"/>.</returns>
    bool TryReadToken(string? token, out UserId userId, out NewsletterId newsletterId);
}
