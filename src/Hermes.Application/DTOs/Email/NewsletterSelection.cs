namespace Hermes.Application.DTOs.Email;

/// <summary>
/// The articles of a newsletter, chosen in the same way for the mail and for the preview.
/// </summary>
/// <param name="Articles">The articles in the order of the newsletter.</param>
/// <param name="HasMadeUpArticles">Whether one of them is made up (demo mode). The subject then says so.</param>
public sealed record NewsletterSelection(IReadOnlyList<NewsletterArticleItemDto> Articles, bool HasMadeUpArticles);
