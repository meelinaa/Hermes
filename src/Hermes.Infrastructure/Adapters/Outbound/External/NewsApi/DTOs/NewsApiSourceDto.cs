namespace Hermes.Infrastructure.Adapters.Outbound.External.NewsApi.DTOs;

/// <summary>
/// The publication an article comes from.
/// </summary>
public sealed class NewsApiSourceDto
{
    /// <summary>
    /// Gets or sets the name, e.g. "Reuters".
    /// </summary>
    [JsonPropertyName("name")]
    public string? Name { get; set; }
}
