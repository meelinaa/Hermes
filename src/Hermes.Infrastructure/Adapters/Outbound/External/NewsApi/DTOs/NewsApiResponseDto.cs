using System.Text.Json.Serialization;

namespace Hermes.Infrastructure.Adapters.Outbound.External.NewsApi.DTOs;

/// <summary>
/// Data transfer object representing the response payload from News API providers (NewsAPI.org and NewsData.io).
/// </summary>
public sealed class NewsApiResponseDto
{
    /// <summary>
    /// Gets or sets the response status string ("ok", "success", or error status).
    /// </summary>
    [JsonPropertyName("status")]
    public string? Status { get; set; }

    /// <summary>
    /// Gets or sets the total number of matching results available.
    /// </summary>
    [JsonPropertyName("totalResults")]
    public int TotalResults { get; set; }

    /// <summary>
    /// Gets or sets the collection of article items from NewsAPI.org.
    /// </summary>
    [JsonPropertyName("articles")]
    public IEnumerable<NewsApiArticleDto>? Articles { get; set; }

    /// <summary>
    /// Gets or sets the collection of article result items from NewsData.io.
    /// </summary>
    [JsonPropertyName("results")]
    public IEnumerable<NewsApiArticleDto>? Results { get; set; }

    /// <summary>
    /// Gets all articles returned in either response format.
    /// </summary>
    [JsonIgnore]
    public IEnumerable<NewsApiArticleDto> AllArticles => Articles ?? Results ?? [];
}
