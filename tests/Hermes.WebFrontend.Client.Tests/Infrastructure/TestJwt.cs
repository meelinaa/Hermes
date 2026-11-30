using System.Buffers.Text;
using System.Text.Json;

namespace Hermes.WebFrontend.Client.Tests.Infrastructure;

/// <summary>
/// Creates access tokens for tests. The website only reads their content, so they do not need a real signature.
/// </summary>
public static class TestJwt
{
    /// <summary>Creates a token that expires after the given time (negative: already expired).</summary>
    public static string Create(TimeSpan lifetime, string? userId = "42", string? name = "Erika") => string.Join('.',
        Encode(new { alg = "HS256", typ = "JWT" }),
        Encode(new { sub = userId, name, exp = DateTimeOffset.UtcNow.Add(lifetime).ToUnixTimeSeconds() }),
        "signature");

    private static string Encode(object part) => Base64Url.EncodeToString(JsonSerializer.SerializeToUtf8Bytes(part));
}
