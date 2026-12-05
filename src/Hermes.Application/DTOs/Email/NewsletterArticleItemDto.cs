namespace Hermes.Application.DTOs.Email;

/// <summary>
/// Represents a single article to be rendered inside a newsletter digest e-mail.
/// </summary>
/// <param name="Category">The article's category label.</param>
/// <param name="Title">The article headline.</param>
/// <param name="Content">A short excerpt or summary of the article.</param>
/// <param name="Url">The URL to the full article. If it is empty, the article has no link.</param>
/// <param name="ImageUrl">The URL of the article's thumbnail image. If it is empty, the article has no image.</param>
public sealed record NewsletterArticleItemDto(
    string Category,
    string Title,
    string Content,
    string Url,
    string ImageUrl);
