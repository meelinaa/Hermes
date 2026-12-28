namespace Hermes.Api.Hosting.Support.OpenApi;

/// <summary>
/// Adds the errors that do not depend on what an endpoint does. The actions declare all others. All errors have the same
/// format, and all other bodies are JSON.
/// </summary>
internal sealed class ErrorResponseTransformer : IOpenApiOperationTransformer
{
    /// <inheritdoc />
    public Task TransformAsync(OpenApiOperation operation, OpenApiOperationTransformerContext context, CancellationToken cancellationToken)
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
                ((OpenApiResponse)response).Content = CreateProblemContent(status, document);

            operation.Responses[status] = response;
            KeepOnlyJson(response.Content);
        }

        KeepOnlyJson(operation.RequestBody?.Content);
        return Task.CompletedTask;

        void AddError(string status, string description) => responses.TryAdd(status, new OpenApiResponse { Description = description });
    }

    private static Dictionary<string, OpenApiMediaType> CreateProblemContent(string status, OpenApiDocument document)
    {
        string schema = status == "400" ? nameof(ValidationProblemDetails) : nameof(ProblemDetails);
        return new() { ["application/problem+json"] = new() { Schema = new OpenApiSchemaReference(schema, document, null) } };
    }

    /// <summary>
    /// Removes formats that nobody needs. ASP.NET Core also adds e.g. "text/plain", which the API does not use for objects.
    /// </summary>
    private static void KeepOnlyJson(IDictionary<string, OpenApiMediaType>? formats)
    {
        foreach (string format in formats?.Keys.Except(["application/json", "application/problem+json"]).ToList() ?? [])
            formats!.Remove(format);
    }
}
