using System.Security.Cryptography;
using System.Text;
using Hangfire.Dashboard;

namespace Hermes.Api.Hosting;

/// <summary>
/// Lets visitors into the Hangfire dashboard if they send the user name and password from
/// <see cref="Options.HangfireDashboardOptions"/> (HTTP Basic authentication). Otherwise, the browser asks for them.
/// </summary>
internal sealed class HangfireDashboardPasswordFilter(string userName, string password) : IDashboardAuthorizationFilter
{
    private const string SCHEME = "Basic ";

    private static readonly UTF8Encoding StrictUtf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    private readonly byte[] _expected = Hash(userName + ":" + password);

    /// <inheritdoc />
    public bool Authorize(DashboardContext context)
    {
        HttpContext httpContext = context.GetHttpContext();
        string? credentials = ReadCredentials(httpContext.Request.Headers.Authorization.ToString());
        if (credentials is not null && CryptographicOperations.FixedTimeEquals(Hash(credentials), _expected))
            return true;

        // Hangfire then answers with 401. This header makes the browser ask for the user name and password.
        httpContext.Response.Headers.WWWAuthenticate = "Basic realm=\"Hermes Hangfire\", charset=\"UTF-8\"";
        return false;
    }

    /// <summary>
    /// Reads <c>user:password</c> from an <c>Authorization</c> header with the Basic scheme.
    /// </summary>
    /// <param name="header">The value of the header.</param>
    /// <returns>The user name and password, or <see langword="null"/> if the header does not contain them.</returns>
    internal static string? ReadCredentials(string header)
    {
        if (!header.StartsWith(SCHEME, StringComparison.OrdinalIgnoreCase))
            return null;

        try
        {
            return StrictUtf8.GetString(Convert.FromBase64String(header[SCHEME.Length..]));
        }
        catch (FormatException)
        {
            return null;
        }
        catch (DecoderFallbackException)
        {
            return null;
        }
    }

    /// <summary>
    /// All hashes have the same length, so comparing them always takes the same time.
    /// </summary>
    private static byte[] Hash(string text) => SHA256.HashData(Encoding.UTF8.GetBytes(text));
}
