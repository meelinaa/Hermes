using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;

using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Options;
using Microsoft.OpenApi;

using Hermes.Api.Constants;
using Hermes.Api.Options;
using Hermes.Application.DTOs.Login;
using Hermes.Application.Options.Auth;
using Hermes.Application.Options.Common;

namespace Hermes.Api.Hosting;

/// <summary>
/// Extension methods for registering OpenAPI document generators, operation transformers, and schema examples.
/// </summary>
public static class HermesOpenApiServiceExtensions
{
    /// <summary>
    /// Registers OpenAPI documentation generation services and custom document/operation transformers.
    /// </summary>
    /// <param name="services">The service collection instance.</param>
    /// <param name="configuration">The application configuration root.</param>
    /// <returns>The updated service collection instance.</returns>
    public static IServiceCollection AddHermesOpenApiDocument(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddOptions<HermesOpenApiOptions>().BindConfiguration(HermesOpenApiOptions.SECTION_NAME).ValidateDataAnnotations().ValidateOnStart();

        string documentName = configuration.GetSection(HermesOpenApiOptions.SECTION_NAME)
            .Get<HermesOpenApiOptions>()?.DocumentName ?? "v1";

        services.AddOpenApi(documentName, options =>
        {
            options.AddDocumentTransformer((document, context, cancellationToken) =>
                ApplyDocumentAsync(document, context, configuration, cancellationToken));
            options.AddOperationTransformer(ApplyOperationAsync);
            options.AddSchemaTransformer(ApplySchemaExamplesAsync);
        });

        return services;
    }

    /// <summary>
    /// Offers the API description. Outside of development, it must be turned on, and clients must send the key. Otherwise, the
    /// response is the same as if there were no description. The check belongs to the endpoint, so it applies to every path.
    /// </summary>
    /// <param name="app">The API.</param>
    public static void MapHermesOpenApi(this WebApplication app)
    {
        HermesOpenApiOptions options = app.Services.GetRequiredService<IOptions<HermesOpenApiOptions>>().Value;
        if (app.Environment.IsDevelopment())
        {
            app.MapOpenApi(options.RoutePattern);
        }
        else if (options.MapInProduction)
        {
            byte[] expectedKey = HashKey(options.DocumentationApiKey);
            app.MapOpenApi(options.RoutePattern).AddEndpointFilter(async (context, next) =>
            {
                byte[] key = HashKey(context.HttpContext.Request.Headers[options.DocumentationApiKeyHeader].ToString());
                return CryptographicOperations.FixedTimeEquals(key, expectedKey) ? await next(context) : Results.NotFound();
            });
        }
    }

    /// <summary>
    /// All hashes have the same length, so comparing them always takes the same time.
    /// </summary>
    private static byte[] HashKey(string key) => SHA256.HashData(Encoding.UTF8.GetBytes(key));

    /// <summary>
    /// Applies global document metadata, API title, description, and security schemes to the OpenAPI document.
    /// </summary>
    private static async Task ApplyDocumentAsync(
        OpenApiDocument document,
        OpenApiDocumentTransformerContext context,
        IConfiguration configuration,
        CancellationToken cancellationToken)
    {
        IConfigurationSection jwt = configuration.GetSection(JwtOptions.SECTION_NAME);
        string issuer = jwt["Issuer"] ?? "Hermes";
        string audience = jwt["Audience"] ?? "Hermes.Api";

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
        components.Schemas ??= new Dictionary<string, IOpenApiSchema>();

        components.SecuritySchemes["Bearer"] = new OpenApiSecurityScheme
        {
            Type = SecuritySchemeType.Http,
            Scheme = "bearer",
            BearerFormat = "JWT",
            Description = $"HS256 JWT issued by this API. Issuer: `{issuer}`, Audience: `{audience}`."
        };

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

    /// <summary>
    /// Adds the errors that do not depend on what an endpoint does. The actions declare all others. All errors have the same
    /// format, and all other bodies are JSON.
    /// </summary>
    private static Task ApplyOperationAsync(
        OpenApiOperation operation,
        OpenApiOperationTransformerContext context,
        CancellationToken cancellationToken)
    {
        if (context.Document is not { } document)
            return Task.CompletedTask;

        IList<object> metadata = context.Description.ActionDescriptor.EndpointMetadata;
        List<IAuthorizeData> rules = [.. metadata.OfType<IAuthorizeData>()];
        Dictionary<string, IOpenApiResponse> responses = new(operation.Responses ?? []);
        AddError("400", "The values are invalid, or something else prevents the request (see `type`).");
        AddError("default", "Any other error, e.g. because the request is too large (413).");
        if (rules.Count > 0 && !metadata.OfType<IAllowAnonymous>().Any())
        {
            operation.Security ??= [];
            operation.Security.Add(new OpenApiSecurityRequirement { [new OpenApiSecuritySchemeReference("Bearer", document, null)] = [] });
            AddError("401", "The access token is missing or not valid.");
        }

        if (rules.Any(rule => rule.Policy is HermesAuthorizationPolicyConstants.OWN_USER_ROUTE_ID
                or HermesAuthorizationPolicyConstants.OWN_USER_ROUTE_USER_ID))
            AddError("403", "The data belongs to another user.");

        if (metadata.OfType<EnableRateLimitingAttribute>().Any())
            AddError("429", "Too many requests. `Retry-After` contains the number of seconds to wait.");

        operation.Responses = [];
        foreach ((string status, IOpenApiResponse response) in responses.OrderBy(entry => entry.Key, StringComparer.Ordinal))
        {
            if (status is "default" || status[0] is '4' or '5')
            {
                string schema = status == "400" ? nameof(ValidationProblemDetails) : nameof(ProblemDetails);
                ((OpenApiResponse)response).Content = new Dictionary<string, OpenApiMediaType>
                {
                    ["application/problem+json"] = new() { Schema = new OpenApiSchemaReference(schema, document, null) }
                };
            }

            operation.Responses[status] = response;
            KeepOnlyJson(response.Content);
        }

        KeepOnlyJson(operation.RequestBody?.Content);
        return Task.CompletedTask;

        void AddError(string status, string description) => responses.TryAdd(status, new OpenApiResponse { Description = description });
    }

    /// <summary>
    /// Removes formats that nobody needs. ASP.NET Core also adds e.g. "text/plain", which the API does not use for objects.
    /// </summary>
    private static void KeepOnlyJson(IDictionary<string, OpenApiMediaType>? formats)
    {
        foreach (string format in formats?.Keys.Except(["application/json", "application/problem+json"]).ToList() ?? [])
            formats!.Remove(format);
    }

    private static Task ApplySchemaExamplesAsync(OpenApiSchema schema, OpenApiSchemaTransformerContext context, CancellationToken _)
    {
        Type? type = context.JsonTypeInfo?.Type;
        if (type == typeof(LoginRequestDto))
        {
            schema.Examples =
            [
                new JsonObject
                {
                    ["email"] = "max@example.com",
                    ["password"] = "(plain password)"
                }
            ];
            return Task.CompletedTask;
        }

        if (type == typeof(RefreshRequestDto))
        {
            schema.Examples = [new JsonObject { ["refreshToken"] = "(opaque refresh token from login)" }];
            return Task.CompletedTask;
        }

        if (type == typeof(LogoutRequestDto))
        {
            schema.Examples = [new JsonObject { ["refreshToken"] = "(optional; omit to revoke all sessions)" }];
            return Task.CompletedTask;
        }

        return Task.CompletedTask;
    }
}
