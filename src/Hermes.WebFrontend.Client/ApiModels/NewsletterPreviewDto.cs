namespace Hermes.WebFrontend.Client.ApiModels;

/// <summary>
/// What a newsletter would contain if it were sent now.
/// </summary>
public sealed class NewsletterPreviewDto
{
    /// <summary>Gets or sets the subject of the mail.</summary>
    public string Subject { get; set; } = string.Empty;

    /// <summary>Gets or sets the articles. If there are none, no mail would be sent.</summary>
    public List<NewsletterPreviewArticleDto> Articles { get; set; } = [];
}
