using System.ComponentModel.DataAnnotations;

namespace Hermes.Application.Options.External;

/// <summary>
/// Configuration options for public site URLs and support contact endpoints used in email template links.
/// </summary>
public sealed class HermesSiteUrlsOptions : IValidatableObject
{
    public const string SECTION_NAME = "HermesSite";

    /// <summary>Public URL of the web frontend, e.g. for the settings link.</summary>
    [Required]
    [Url]
    public string PublicBaseUrl { get; set; } = null!;

    /// <summary>
    /// Public URL of the API. Browsers and mail providers of the recipients must be able to reach it,
    /// because the unsubscribe link points to it.
    /// </summary>
    [Required]
    [Url]
    public string ApiBaseUrl { get; set; } = null!;

    [Required]
    [EmailAddress]
    public string SupportEmail { get; set; } = null!;

    /// <summary>
    /// Requires HTTPS for <see cref="ApiBaseUrl"/>, except on localhost: RFC 8058 only allows HTTPS links for
    /// one-click unsubscribe, so mail clients would ignore an HTTP link.
    /// </summary>
    /// <param name="validationContext">The validation context.</param>
    /// <returns>The validation errors.</returns>
    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (!Uri.TryCreate(ApiBaseUrl, UriKind.Absolute, out Uri? apiBaseUrl)
            || (apiBaseUrl.Scheme != Uri.UriSchemeHttps && !apiBaseUrl.IsLoopback))
        {
            yield return new ValidationResult(
                "HermesSite:ApiBaseUrl must be an https URL (http is only allowed for localhost).",
                [nameof(ApiBaseUrl)]);
        }
    }
}
