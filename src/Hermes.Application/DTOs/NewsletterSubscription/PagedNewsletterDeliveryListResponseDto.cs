namespace Hermes.Application.DTOs.NewsletterSubscription;

/// <summary>
/// One page of the deliveries of a newsletter, newest first.
/// </summary>
/// <param name="Items">The deliveries on this page.</param>
/// <param name="Page">The number of this page, starting with 1.</param>
/// <param name="PageSize">The most deliveries on one page.</param>
/// <param name="HasNextPage">Whether there are older deliveries.</param>
public sealed record PagedNewsletterDeliveryListResponseDto(
    IReadOnlyList<NewsletterDeliveryResponseDto> Items,
    int Page,
    int PageSize,
    bool HasNextPage);
