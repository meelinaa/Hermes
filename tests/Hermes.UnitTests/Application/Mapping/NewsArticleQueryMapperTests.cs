using Hermes.Application.DTOs.NewsArticle;
using Hermes.Application.Mapping;
using Hermes.Domain.Entities;
using Hermes.Domain.Enums;
using Hermes.Domain.ValueObjects;
using Xunit;

namespace Hermes.UnitTests.Application.Mapping;

/// <summary>
/// Contains unit tests for <see cref="NewsArticleQueryMapper"/>.
/// </summary>
public sealed class NewsArticleQueryMapperTests
{
    /// <summary>
    /// Tests that a live search and a subscription with the same filters use the same query, so newsletters contain what the
    /// live search shows. Keywords can have several words. Empty ones are ignored.
    /// </summary>
    [Fact]
    public void FromRequest_Should_CreateSameQueryAsSubscription()
    {
        // Arrange
        List<NewsCategory> categories = [NewsCategory.Technology, NewsCategory.Science];
        NewsPreviewRequestDto request = new()
        {
            Keywords = " künstliche Intelligenz ,KI;; Klima, ",
            Categories = categories,
            Languages = [Language.German],
            Countries = [Country.Germany, Country.USA]
        };
        NewsletterSubscription subscription = NewsletterSubscription.CreateForUser(new UserId(1));
        subscription.UpdateFilters(["künstliche Intelligenz", "KI", "Klima"], categories, [Language.German], [Country.Germany, Country.USA]);

        // Act
        NewsArticleQueryDto[] queries = [NewsArticleQueryMapper.FromRequest(request), NewsArticleQueryMapper.FromSubscription(subscription)];

        // Assert
        Assert.All(queries, query =>
        {
            Assert.Equal(["künstliche Intelligenz", "KI", "Klima"], query.Keywords);
            Assert.Equal(["technology", "science"], query.Categories);
            Assert.Equal(["de"], query.Languages);
            Assert.Equal(["de", "us"], query.Countries);
        });
    }

    /// <summary>
    /// Tests that missing filters become empty lists.
    /// </summary>
    [Fact]
    public void Query_Should_BeEmpty_When_FiltersAreMissing()
    {
        NewsArticleQueryDto[] queries =
        [
            NewsArticleQueryMapper.FromRequest(new NewsPreviewRequestDto()),
            NewsArticleQueryMapper.FromSubscription(NewsletterSubscription.CreateForUser(new UserId(1)))
        ];

        Assert.All(queries, query => Assert.Equal(
            (0, 0, 0, 0), (query.Keywords.Count, query.Categories.Count, query.Languages.Count, query.Countries.Count)));
    }
}
