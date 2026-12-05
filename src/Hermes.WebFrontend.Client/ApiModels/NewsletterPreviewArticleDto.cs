namespace Hermes.WebFrontend.Client.ApiModels;

/// <summary>
/// An article as it appears in the mail.
/// </summary>
public sealed class NewsletterPreviewArticleDto
{
    /// <summary>Gets or sets the category, or "Demo" for a made-up article.</summary>
    public string Category { get; set; } = string.Empty;

    /// <summary>Gets or sets the title.</summary>
    public string Title { get; set; } = string.Empty;

    /// <summary>Gets or sets the text, shortened like in the mail.</summary>
    public string Content { get; set; } = string.Empty;

    /// <summary>Gets or sets the address of the article, or an empty text.</summary>
    public string Url { get; set; } = string.Empty;

    /// <summary>Gets or sets the address of the image, or an empty text.</summary>
    public string ImageUrl { get; set; } = string.Empty;
}
