namespace Hermes.Infrastructure.Adapters.Outbound.External.NewsApi.DTOs;

/// <summary>
/// An article from NewsAPI.org.
/// </summary>
public sealed class NewsApiArticleDto
{
    /// <summary>
    /// Gets or sets the publication.
    /// </summary>
    [JsonPropertyName("source")]
    public NewsApiSourceDto? Source { get; set; }

    /// <summary>
    /// Gets or sets the title.
    /// </summary>
    [JsonPropertyName("title")]
    public string? Title { get; set; }

    /// <summary>
    /// Gets or sets the description.
    /// </summary>
    [JsonPropertyName("description")]
    public string? Description { get; set; }

    /// <summary>
    /// Gets or sets the URL of the article.
    /// </summary>
    [JsonPropertyName("url")]
    public string? Url { get; set; }

    /// <summary>
    /// Gets or sets the URL of the image.
    /// </summary>
    [JsonPropertyName("urlToImage")]
    public string? UrlToImage { get; set; }
}
