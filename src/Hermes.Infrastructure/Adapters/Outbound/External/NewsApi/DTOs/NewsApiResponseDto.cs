using System.Text.Json.Serialization;

namespace Hermes.Infrastructure.Adapters.Outbound.External.NewsApi.DTOs;

/// <summary>
/// The parts of a successful response from NewsAPI.org that Hermes uses.
/// </summary>
public sealed class NewsApiResponseDto
{
    /// <summary>
    /// Gets or sets the articles.
    /// </summary>
    [JsonPropertyName("articles")]
    public IReadOnlyList<NewsApiArticleDto>? Articles { get; set; }
}
