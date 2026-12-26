namespace Hermes.UnitTests.Infrastructure.External.NewsApi;

/// <summary>
/// Contains unit tests for <see cref="NewsApiUrlBuilder"/>: which endpoint and filters it uses, and which queries NewsAPI
/// cannot answer (M13).
/// </summary>
public sealed class NewsApiUrlBuilderTests
{
    private const string HEADLINES = "https://newsapi.org/v2/top-headlines";
    private const string EVERYTHING = "https://newsapi.org/v2/everything";

    /// <summary>Creates a query from comma-separated values. Categories, languages, and countries are names of the enums.</summary>
    private static NewsArticleQueryDto CreateQuery(string keywords = "", string categories = "", string languages = "", string countries = "") => new()
    {
        Keywords = Split(keywords),
        Categories = Parse<NewsCategory>(categories),
        Languages = Parse<Language>(languages),
        Countries = Parse<Country>(countries)
    };

    private static string[] Split(string values) => values.Split(',', StringSplitOptions.RemoveEmptyEntries);

    private static TEnum[] Parse<TEnum>(string values)
        where TEnum : struct, Enum => [.. Split(values).Select(value => Enum.Parse<TEnum>(value, ignoreCase: true))];

    /// <summary>
    /// Tests that headlines are only used for English: by category, for the US, or both. The other endpoint cannot filter by
    /// them.
    /// </summary>
    [Theory]
    [InlineData("", "technology", "", "", "category=technology")]
    [InlineData("", "", "", "USA", "country=us")]
    [InlineData("ai", "technology", "English", "USA", "country=us&category=technology&q=ai")]
    [InlineData("ai", "science,sports", "", "", "category=science&q=ai")]
    [InlineData("ai", "", "", "Germany,USA", "country=us&q=ai")]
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
    [InlineData("", "German", "", "&language=de")]
    [InlineData("", "", "Germany", "&language=de")]
    [InlineData("technology", "", "Austria", "&language=de")]
    [InlineData("technology", "German", "USA", "&language=de")]
    [InlineData("", "French", "Germany", "&language=fr")]
    [InlineData("", "English", "UnitedKingdom", "&language=en")]
    [InlineData("", "", "UnitedKingdom", "&language=en")]
    [InlineData("", "Polish,Spanish", "", "&language=es")]
    [InlineData("", "", "Japan,Italy", "&language=it")]
    [InlineData("", "Urdu", "", "&language=ud")]
    public void Build_Should_FilterByLanguage_When_HeadlinesCannotBeUsed(
        string categories, string languages, string countries, string expectedLanguage)
    {
        (NewsQuerySupport support, string? url) = NewsApiUrlBuilder.Build(CreateQuery("klima", categories, languages, countries));

        Assert.Equal(NewsQuerySupport.Supported, support);
        Assert.Equal($"{EVERYTHING}?q=klima{expectedLanguage}&sortBy=publishedAt&pageSize=30", url);
    }

    /// <summary>
    /// Tests that the latest news need nothing but a language. The live feed starts like this. There are no headlines in German,
    /// so the search uses a list of German websites instead.
    /// </summary>
    [Theory]
    [InlineData("English", HEADLINES + "?country=us&pageSize=30")]
    [InlineData("Polish,English", HEADLINES + "?country=us&pageSize=30")]
    [InlineData("German", EVERYTHING + "?domains=tagesschau.de%2Cspiegel.de%2Czeit.de%2Cn-tv.de%2Cwelt.de&language=de&sortBy=publishedAt&pageSize=30")]
    public void Build_Should_FindLatestNews_When_OnlyLanguageIsSelected(string languages, string expectedUrl)
    {
        Assert.Equal((NewsQuerySupport.Supported, expectedUrl), NewsApiUrlBuilder.Build(CreateQuery(languages: languages)));
    }

    /// <summary>
    /// Tests the queries that NewsAPI cannot answer, or that would never find anything.
    /// </summary>
    [Theory]
    [InlineData("", "", "", "", NewsQuerySupport.KeywordRequired)]
    [InlineData("\"", "", "", "", NewsQuerySupport.KeywordRequired)]
    [InlineData("\"", "", "German", "", NewsQuerySupport.KeywordRequired)]
    [InlineData("", "", "French", "", NewsQuerySupport.KeywordRequired)]
    [InlineData("", "", "French,German", "", NewsQuerySupport.KeywordRequired)]
    [InlineData("", "", "German", "Germany", NewsQuerySupport.KeywordRequired)]
    [InlineData("", "", "", "Germany", NewsQuerySupport.KeywordRequired)]
    [InlineData("", "technology", "German", "", NewsQuerySupport.KeywordRequired)]
    [InlineData("", "technology", "", "UnitedKingdom", NewsQuerySupport.KeywordRequired)]
    [InlineData("", "technology", "German", "USA", NewsQuerySupport.KeywordRequired)]
    [InlineData("klima", "", "Polish", "", NewsQuerySupport.UnsupportedFilter)]
    [InlineData("klima", "technology", "Polish", "USA", NewsQuerySupport.UnsupportedFilter)]
    [InlineData("klima", "", "", "Japan", NewsQuerySupport.UnsupportedFilter)]
    [InlineData("klima", "", "", "Belgium", NewsQuerySupport.UnsupportedFilter)]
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
                .Select(category => NewsApiUrlBuilder.Build(new NewsArticleQueryDto { Categories = [category] }).Url)
                .Select(url => url!.Split("category=")[1].Split('&')[0])
        ];

        Assert.Equal(newsApiCategories, used.Distinct().Order());
        Assert.Equal("general", used[(int)NewsCategory.Crime]);
        Assert.Equal("sports", used[(int)NewsCategory.Sports]);
    }

    /// <summary>
    /// Tests that NewsAPI supports 14 languages and 40 countries of Hermes. A missing case in <see cref="NewsApiFilterMapper"/>
    /// would make a language or country unsupported without anyone noticing.
    /// </summary>
    [Fact]
    public void Build_Should_SupportExpectedNumberOfLanguagesAndCountries()
    {
        int languages = Enum.GetValues<Language>().Count(language =>
            NewsApiUrlBuilder.Build(new NewsArticleQueryDto { Keywords = ["klima"], Languages = [language] }).Support == NewsQuerySupport.Supported);
        int countries = Enum.GetValues<Country>().Count(country =>
            NewsApiUrlBuilder.Build(new NewsArticleQueryDto { Keywords = ["klima"], Countries = [country] }).Support == NewsQuerySupport.Supported);

        Assert.Equal(14, languages);
        Assert.Equal(40, countries);
    }

    /// <summary>
    /// Tests that the enums contain exactly the languages and categories in the documentation of NewsAPI, written like there.
    /// </summary>
    [Fact]
    public void Enums_Should_MatchNewsApiDocumentation()
    {
        Assert.Equal(
            "ar de en es fr he it nl no pt ru sv ud zh",
            string.Join(' ', Enum.GetValues<NewsApiLanguage>().Select(NewsApiFilterMapper.ToParameter)));
        Assert.Equal(
            "business entertainment general health science sports technology",
            string.Join(' ', Enum.GetValues<NewsApiCategory>().Select(NewsApiFilterMapper.ToParameter)));
    }
}
