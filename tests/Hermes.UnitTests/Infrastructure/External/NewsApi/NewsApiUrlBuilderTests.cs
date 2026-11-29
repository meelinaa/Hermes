using Hermes.Application.DTOs.NewsArticle;
using Hermes.Application.Mapping;
using Hermes.Application.Ports.Outbound.External;
using Hermes.Domain.Enums;
using Hermes.Infrastructure.Adapters.Outbound.External.NewsApi.Builders;
using Xunit;

namespace Hermes.UnitTests.Infrastructure.External.NewsApi;

/// <summary>
/// Contains unit tests for <see cref="NewsApiUrlBuilder"/>: which endpoint and filters it uses, and which queries NewsAPI
/// cannot answer (M13).
/// </summary>
public sealed class NewsApiUrlBuilderTests
{
    private const string HEADLINES = "https://newsapi.org/v2/top-headlines";
    private const string EVERYTHING = "https://newsapi.org/v2/everything";

    /// <summary>Creates a query from comma-separated values.</summary>
    private static NewsArticleQueryDto CreateQuery(string keywords = "", string categories = "", string languages = "", string countries = "") => new()
    {
        Keywords = Split(keywords),
        Categories = Split(categories),
        Languages = Split(languages),
        Countries = Split(countries)
    };

    private static string[] Split(string values) => values.Split(',', StringSplitOptions.RemoveEmptyEntries);

    /// <summary>
    /// Tests that headlines are only used for English: by category, for the US, or both. The other endpoint cannot filter by
    /// them.
    /// </summary>
    [Theory]
    [InlineData("", "technology", "", "", "category=technology")]
    [InlineData("", "", "", "us", "country=us")]
    [InlineData("ai", "technology", "en", "us", "country=us&category=technology&q=ai")]
    [InlineData("ai", "science,sports", "", "", "category=science&q=ai")]
    [InlineData("ai", "", "", "de,us", "country=us&q=ai")]
    public void Build_Should_UseHeadlines_When_FiltersAreSupportedInEnglish(
        string keywords, string categories, string languages, string countries, string expectedFilters)
    {
        (NewsQuerySupport support, string? url) = NewsApiUrlBuilder.Build(CreateQuery(keywords, categories, languages, countries));

        Assert.Equal(NewsQuerySupport.Supported, support);
        Assert.Equal($"{HEADLINES}?{expectedFilters}&pageSize=30", url);
    }

    /// <summary>
    /// Tests that all other searches use the endpoint that can filter by language. Countries use their main language, but
    /// selected languages take precedence. Unsupported values are skipped if another one is supported.
    /// </summary>
    [Theory]
    [InlineData("", "", "", "")]
    [InlineData("", "de", "", "&language=de")]
    [InlineData("", "", "de", "&language=de")]
    [InlineData("technology", "", "at", "&language=de")]
    [InlineData("technology", "de", "us", "&language=de")]
    [InlineData("", "fr", "de", "&language=fr")]
    [InlineData("", "en", "gb", "&language=en")]
    [InlineData("", "", "gb", "&language=en")]
    [InlineData("", "pl,es", "", "&language=es")]
    [InlineData("", "", "jp,it", "&language=it")]
    [InlineData("", "ur", "", "&language=ud")]
    public void Build_Should_FilterByLanguage_When_HeadlinesCannotBeUsed(
        string categories, string languages, string countries, string expectedLanguage)
    {
        (NewsQuerySupport support, string? url) = NewsApiUrlBuilder.Build(CreateQuery("klima", categories, languages, countries));

        Assert.Equal(NewsQuerySupport.Supported, support);
        Assert.Equal($"{EVERYTHING}?q=klima{expectedLanguage}&sortBy=publishedAt&pageSize=30", url);
    }

    /// <summary>
    /// Tests the queries that NewsAPI cannot answer, or that would never find anything.
    /// </summary>
    [Theory]
    [InlineData("", "", "", "", NewsQuerySupport.KeywordRequired)]
    [InlineData("\"", "", "", "", NewsQuerySupport.KeywordRequired)]
    [InlineData("", "", "de", "", NewsQuerySupport.KeywordRequired)]
    [InlineData("", "", "en", "", NewsQuerySupport.KeywordRequired)]
    [InlineData("", "", "", "de", NewsQuerySupport.KeywordRequired)]
    [InlineData("", "technology", "de", "", NewsQuerySupport.KeywordRequired)]
    [InlineData("", "technology", "", "gb", NewsQuerySupport.KeywordRequired)]
    [InlineData("", "technology", "de", "us", NewsQuerySupport.KeywordRequired)]
    [InlineData("klima", "", "pl", "", NewsQuerySupport.UnsupportedFilter)]
    [InlineData("klima", "technology", "pl", "us", NewsQuerySupport.UnsupportedFilter)]
    [InlineData("klima", "", "", "jp", NewsQuerySupport.UnsupportedFilter)]
    [InlineData("klima", "", "", "be", NewsQuerySupport.UnsupportedFilter)]
    public void Build_Should_ReturnReason_When_NewsApiCannotAnswer(
        string keywords, string categories, string languages, string countries, NewsQuerySupport expected)
    {
        Assert.Equal((expected, null), NewsApiUrlBuilder.Build(CreateQuery(keywords, categories, languages, countries)));
    }

    /// <summary>
    /// Tests that quotes keep words together and turn special characters and NewsAPI's operators into normal text. Quotes
    /// inside a keyword are removed, because they would end the quoted text.
    /// </summary>
    [Theory]
    [InlineData("klima", "klima")]
    [InlineData("klima,Öl", "klima OR Öl")]
    [InlineData("künstliche Intelligenz,KI", "\"künstliche Intelligenz\" OR KI")]
    [InlineData("C#,NOT,not", "\"C#\" OR \"NOT\" OR not")]
    [InlineData("-bitcoin,(a)", "\"-bitcoin\" OR \"(a)\"")]
    [InlineData("say \"hi\",\",  ", "\"say hi\"")]
    public void Build_Should_CombineKeywords(string keywords, string expected)
    {
        string? url = NewsApiUrlBuilder.Build(CreateQuery(keywords)).Url;

        Assert.Equal($"{EVERYTHING}?q={Uri.EscapeDataString(expected)}&sortBy=publishedAt&pageSize=30", url);
    }

    /// <summary>
    /// Tests that keywords never exceed NewsAPI's limit of 500 characters, even after they have been escaped ("ü" becomes
    /// "%C3%BC"). A subscription can have 20 keywords with 100 characters each. Shorter keywords after one that is too long
    /// are still used.
    /// </summary>
    [Fact]
    public void Build_Should_LeaveOutKeywords_When_TheyExceedTheLimit()
    {
        string[] letters = [.. Enumerable.Range(0, 20).Select(i => new string((char)('a' + i), 100))];
        string[] keywords = [.. letters.Take(3), new string('ü', 30), .. letters.Skip(3), "ö", "x"];

        string? url = NewsApiUrlBuilder.Build(new NewsArticleQueryDto { Keywords = keywords }).Url;

        string escaped = url!.Split("?q=")[1].Split('&')[0];
        Assert.Equal(
            string.Join(" OR ", [.. letters.Take(4), "ö", "x"]),
            Uri.UnescapeDataString(escaped));
        Assert.InRange(escaped.Length, 400, 500);
    }

    /// <summary>
    /// Tests that each Hermes category becomes one of NewsAPI's seven categories. NewsAPI does not know the others.
    /// </summary>
    [Fact]
    public void Build_Should_OnlyUseNewsApiCategories()
    {
        string[] newsApiCategories = ["business", "entertainment", "general", "health", "science", "sports", "technology"];

        string[] used =
        [
            .. Enum.GetValues<NewsCategory>()
                .Select(category => NewsApiUrlBuilder.Build(CreateQuery(categories: NewsCategoryMapper.ToApiString(category))).Url)
                .Select(url => url!.Split("category=")[1].Split('&')[0])
        ];

        Assert.Equal(newsApiCategories, used.Distinct().Order());
        Assert.Equal("general", used[(int)NewsCategory.Crime]);
        Assert.Equal("sports", used[(int)NewsCategory.Sports]);
    }

    /// <summary>
    /// Tests that the codes for languages and countries match the Hermes enums. A typo would make a language or country
    /// unsupported without anyone noticing.
    /// </summary>
    [Fact]
    public void Build_Should_SupportExpectedNumberOfLanguagesAndCountries()
    {
        int languages = Enum.GetValues<Language>().Count(language =>
            NewsApiUrlBuilder.Build(CreateQuery("klima", languages: LanguageIsoCodeMapper.ToIso639Code(language))).Support == NewsQuerySupport.Supported);
        int countries = Enum.GetValues<Country>().Count(country =>
            NewsApiUrlBuilder.Build(CreateQuery("klima", countries: CountryIsoCodeMapper.ToIso3166Alpha2(country))).Support == NewsQuerySupport.Supported);

        Assert.Equal(14, languages);
        Assert.Equal(40, countries);
    }
}
