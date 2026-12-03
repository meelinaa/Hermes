namespace Hermes.WebFrontend.Client.ApiModels;

/// <summary>
/// One planned delivery of a newsletter and what became of it.
/// </summary>
public sealed class NewsletterDeliveryDto
{
    /// <summary>Gets or sets the planned time in UTC.</summary>
    public DateTime ScheduledAtUtc { get; set; }

    /// <summary>Gets or sets when the mail was sent, in UTC.</summary>
    public DateTime? SentAtUtc { get; set; }

    /// <summary>Gets or sets "Sent", "Skipped", "Failed", or "Pending".</summary>
    public string Status { get; set; } = string.Empty;

    /// <summary>Gets or sets how many attempts failed.</summary>
    public int FailedAttempts { get; set; }
}

/// <summary>
/// One page of deliveries, newest first.
/// </summary>
public sealed class NewsletterDeliveryPageDto
{
    /// <summary>Gets or sets the deliveries on this page.</summary>
    public List<NewsletterDeliveryDto> Items { get; set; } = [];

    /// <summary>Gets or sets the number of this page, starting with 1.</summary>
    public int Page { get; set; }

    /// <summary>Gets or sets the most deliveries on one page.</summary>
    public int PageSize { get; set; }

    /// <summary>Gets or sets whether there are older deliveries.</summary>
    public bool HasNextPage { get; set; }
}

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
