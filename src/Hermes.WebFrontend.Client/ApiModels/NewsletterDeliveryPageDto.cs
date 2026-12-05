namespace Hermes.WebFrontend.Client.ApiModels;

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
