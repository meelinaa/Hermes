using System.Buffers.Text;
using System.Text;

namespace Hermes.WebFrontend.Client.Tests.Infrastructure;

/// <summary>
/// Creates access tokens for tests. The client only reads their payload, so they do not need a real signature.
/// </summary>
public static class TestJwt
{
    /// <summary>Creates a token for user 1 that expires after the given time (negative: already expired).</summary>
    public static string ExpiringIn(TimeSpan lifetime) =>
        $"{Encode("""{"alg":"HS256","typ":"JWT"}""")}.{Encode($$"""{"exp":{{DateTimeOffset.UtcNow.Add(lifetime).ToUnixTimeSeconds()}},"sub":"1"}""")}.signature";

    private static string Encode(string json) => Base64Url.EncodeToString(Encoding.UTF8.GetBytes(json));
}
