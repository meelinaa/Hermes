namespace Hermes.Api.Hosting.Support.OpenApi;

/// <summary>
/// Only shows the API description to clients that send the key. For all others, there is no description (404).
/// </summary>
/// <param name="options">The key, and the header that contains it.</param>
internal sealed class DocumentationKeyFilter(HermesOpenApiOptions options) : IEndpointFilter
{
    private readonly byte[] _expected = Hash(options.DocumentationApiKey);

    /// <inheritdoc />
    public async ValueTask<object?> InvokeAsync(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
    {
        byte[] key = Hash(context.HttpContext.Request.Headers[options.DocumentationApiKeyHeader].ToString());
        return CryptographicOperations.FixedTimeEquals(key, _expected) ? await next(context) : Results.NotFound();
    }

    /// <summary>
    /// All hashes have the same length, so comparing them always takes the same time.
    /// </summary>
    private static byte[] Hash(string key) => SHA256.HashData(Encoding.UTF8.GetBytes(key));
}
