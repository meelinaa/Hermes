namespace Hermes.Api.Hosting.Support.OpenApi;

/// <summary>
/// Adds the general part of the API description: the title, how to sign in, and the format of all errors.
/// </summary>
/// <param name="jwtOptions">The issuer and the audience of the access tokens.</param>
internal sealed class DocumentInfoTransformer(IOptions<JwtOptions> jwtOptions) : IOpenApiDocumentTransformer
{
    /// <inheritdoc />
    public async Task TransformAsync(OpenApiDocument document, OpenApiDocumentTransformerContext context, CancellationToken cancellationToken)
    {
        string issuer = jwtOptions.Value.Issuer;
        string audience = jwtOptions.Value.Audience;

        document.Info = new OpenApiInfo
        {
            Title = "Hermes API",
            Version = context.DocumentName,
            Description =
                $"JWT access tokens: HS256, issuer `{issuer}`, audience `{audience}`. " +
                "Send `Authorization: Bearer <accessToken>` on protected routes. " +
                "Errors use `application/problem+json` (RFC 7807). Shared models: " +
                "`ProblemDetails` for most failures, `ValidationProblemDetails` (and `errors`) for FluentValidation."
        };

        OpenApiComponents components = document.Components ??= new OpenApiComponents();
        components.SecuritySchemes ??= new Dictionary<string, IOpenApiSecurityScheme>();
        components.SecuritySchemes["Bearer"] = new OpenApiSecurityScheme
        {
            Type = SecuritySchemeType.Http,
            Scheme = "bearer",
            BearerFormat = "JWT",
            Description = $"HS256 JWT issued by this API. Issuer: `{issuer}`, Audience: `{audience}`."
        };

        components.Schemas ??= new Dictionary<string, IOpenApiSchema>();
        foreach (Type problem in new[] { typeof(ProblemDetails), typeof(ValidationProblemDetails) })
        {
            OpenApiSchema schema = await context.GetOrCreateSchemaAsync(problem, null, cancellationToken);
            schema.Properties ??= new Dictionary<string, IOpenApiSchema>();
            schema.Properties["traceId"] = new OpenApiSchema
            {
                Type = JsonSchemaType.String,
                Description = "Also part of all log entries of this request."
            };
            components.Schemas[problem.Name] = schema;
        }
    }
}
