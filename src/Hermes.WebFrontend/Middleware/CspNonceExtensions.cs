namespace Hermes.WebFrontend.Middleware;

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
