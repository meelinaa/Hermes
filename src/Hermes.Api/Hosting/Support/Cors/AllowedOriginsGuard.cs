namespace Hermes.Api.Hosting.Support.Cors;

/// <summary>
/// Checks which websites may call the API in production.
/// </summary>
internal static class AllowedOriginsGuard
{
    /// <summary>
    /// Stops the start of the API if an address is not an exact one with HTTPS. Only this computer may use HTTP.
    /// </summary>
    /// <param name="origins">The addresses from <c>Cors:AllowedOrigins</c>.</param>
    public static void EnsureSafeForProduction(IEnumerable<string> origins)
    {
        foreach (string origin in origins)
        {
            if (string.IsNullOrWhiteSpace(origin))
                throw new InvalidOperationException("Cors:AllowedOrigins cannot contain blank entries.");

            string trimmed = origin.Trim();
            if (trimmed.Contains('*', StringComparison.Ordinal))
            {
                throw new InvalidOperationException(
                    "Cors:AllowedOrigins must list explicit HTTPS (or localhost HTTP) origins in Production; wildcards are not permitted.");
            }

            if (!Uri.TryCreate(trimmed, UriKind.Absolute, out Uri? uri))
                throw new InvalidOperationException($"Cors:AllowedOrigins value '{trimmed}' is not a valid absolute URI.");

            bool isLocalHttp = uri.Scheme == Uri.UriSchemeHttp && string.Equals(uri.Host, "localhost", StringComparison.OrdinalIgnoreCase);
            if (uri.Scheme != Uri.UriSchemeHttps && !isLocalHttp)
            {
                throw new InvalidOperationException(
                    $"Cors:AllowedOrigins in Production expects https origins (http is only permitted for localhost). Got: '{trimmed}'.");
            }
        }
    }
}
