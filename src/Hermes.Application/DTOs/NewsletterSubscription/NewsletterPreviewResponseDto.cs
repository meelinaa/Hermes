using Hermes.Application.DTOs.Email;

namespace Hermes.Application.DTOs.NewsletterSubscription;

/// <summary>
/// What a newsletter would contain if it were sent now: the same articles, chosen in the same way.
/// </summary>
/// <param name="Subject">The subject of the mail.</param>
/// <param name="Articles">The articles. If there are none, no mail would be sent.</param>
public sealed record NewsletterPreviewResponseDto(string Subject, IReadOnlyList<NewsletterArticleItemDto> Articles);
