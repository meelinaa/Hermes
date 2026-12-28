namespace Hermes.Api.Hosting.Support.OpenApi;

/// <summary>
/// Adds examples to the requests for signing in and out.
/// </summary>
internal sealed class SchemaExampleTransformer : IOpenApiSchemaTransformer
{
    /// <inheritdoc />
    public Task TransformAsync(OpenApiSchema schema, OpenApiSchemaTransformerContext context, CancellationToken cancellationToken)
    {
        Type type = context.JsonTypeInfo.Type;
        if (type == typeof(LoginRequestDto))
            schema.Examples = [new JsonObject { ["email"] = "max@example.com", ["password"] = "(plain password)" }];
        else if (type == typeof(RefreshRequestDto))
            schema.Examples = [new JsonObject { ["refreshToken"] = "(opaque refresh token from login)" }];
        else if (type == typeof(LogoutRequestDto))
            schema.Examples = [new JsonObject { ["refreshToken"] = "(optional; omit to revoke all sessions)" }];

        return Task.CompletedTask;
    }
}
