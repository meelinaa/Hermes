using Hermes.Application.DTOs.NewsArticle;
using Hermes.Domain.Entities;
using Hermes.Domain.Enums;

namespace Hermes.Application.Mapping;

/// <summary>
/// Creates the same query for a live search and for a subscription with the same filters, so that newsletters contain what
/// the live search shows.
/// </summary>
public static class NewsArticleQueryMapper
{
    /// <summary>
    /// Creates the query for a live search. Search terms are separated by commas or semicolons, as in the subscription
    /// editor. Spaces do not separate them, so a term can have several words.
    /// </summary>
    /// <param name="request">The filters of the live search.</param>
    /// <returns>The query.</returns>
    public static NewsArticleQueryDto FromRequest(NewsPreviewRequestDto request)
    {
        ArgumentNullException.ThrowIfNull(request);
        return Create(request.Keywords?.Split([',', ';']), request.Categories, request.Languages, request.Countries);
    }

    /// <summary>
    /// Creates the query for the newsletters of a subscription.
    /// </summary>
    /// <param name="subscription">The subscription.</param>
    /// <returns>The query.</returns>
    public static NewsArticleQueryDto FromSubscription(NewsletterSubscription subscription)
    {
        ArgumentNullException.ThrowIfNull(subscription);
        return Create(subscription.Keywords, subscription.Category, subscription.Languages, subscription.Countries);
    }

    private static NewsArticleQueryDto Create(
        IEnumerable<string>? keywords,
        IEnumerable<NewsCategory>? categories,
        IEnumerable<Language>? languages,
        IEnumerable<Country>? countries) => new()
        {
            Keywords = [.. (keywords ?? []).Select(keyword => keyword.Trim()).Where(keyword => keyword.Length > 0)],
            Categories = [.. (categories ?? []).Select(NewsCategoryMapper.ToApiString)],
            Languages = [.. (languages ?? []).Select(LanguageIsoCodeMapper.ToIso639Code)],
            Countries = [.. (countries ?? []).Select(CountryIsoCodeMapper.ToIso3166Alpha2)]
        };
}
