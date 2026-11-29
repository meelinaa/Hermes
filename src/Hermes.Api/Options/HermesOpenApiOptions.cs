using System.ComponentModel.DataAnnotations;

namespace Hermes.Api.Options;

/// <summary>
/// Options for the API description (OpenAPI). In development, it is always available. Elsewhere, it is off by default and
/// always needs a key.
/// </summary>
public sealed class HermesOpenApiOptions : IValidatableObject
{
    /// <summary>
    /// Configuration section name in appsettings.json.
    /// </summary>
    public const string SECTION_NAME = "OpenApi";

    /// <summary>
    /// OpenAPI document identifier name (defaults to "v1").
    /// </summary>
    [Required]
    public string DocumentName { get; set; } = "v1";

    /// <summary>
    /// Route pattern template for exposing the OpenAPI JSON document.
    /// </summary>
    [Required]
    public string RoutePattern { get; set; } = "openapi/{documentName}.json";

    /// <summary>
    /// Also offers the API description outside of development. This requires <see cref="DocumentationApiKey"/>.
    /// </summary>
    public bool MapInProduction { get; set; }

    /// <summary>
    /// Secret key that clients must send outside of development.
    /// </summary>
    public string DocumentationApiKey { get; set; } = "";

    /// <summary>
    /// HTTP header name used for transmitting the documentation access key.
    /// </summary>
    [Required]
    public string DocumentationApiKeyHeader { get; set; } = "X-Hermes-Documentation-Key";

    /// <inheritdoc />
    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (MapInProduction && string.IsNullOrWhiteSpace(DocumentationApiKey))
        {
            yield return new ValidationResult(
                "OpenApi:DocumentationApiKey is required if OpenApi:MapInProduction is on. Otherwise, the API description would be public.",
                [nameof(DocumentationApiKey)]);
        }
    }
}
