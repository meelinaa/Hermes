namespace Hermes.WebFrontend.Client.Tests.ViewModels;

/// <summary>
/// Unit tests verifying state management, filter mutations, and save workflows in <see cref="LiveFeedViewModel"/>.
/// </summary>
public sealed class LiveFeedViewModelTests
{
    private readonly Mock<INewsFeedApiClient> _newsFeedApiMock = new();
    private readonly Mock<IToastNotificationService> _toastMock = new();
    private readonly FakeWebsite _api = new();
    private readonly LiveFeedViewModel _sut;

    public LiveFeedViewModelTests()
    {
        _sut = new LiveFeedViewModel(
            _newsFeedApiMock.Object,
            new NewsSubscriptionApiClient(_api.Api),
            new FakeWebsite(FakeWebsite.Erika).Session,
            _toastMock.Object);
    }

    /// <summary>Lets the API find one article, and returns the filters of all searches.</summary>
    private List<NewsPreviewRequestDto> CollectSearches()
    {
        List<NewsPreviewRequestDto> searches = [];
        _newsFeedApiMock
            .Setup(api => api.GetPreviewArticlesAsync(Moq.Capture.In(searches), It.IsAny<CancellationToken>()))
            .ReturnsAsync(ApiResult<IReadOnlyList<NewsArticleDto>>.Success([new() { ArticleId = "1", Title = "News" }]));
        return searches;
    }

    private static void AssertLatestNews(NewsPreviewRequestDto search)
    {
        Assert.Equal([Language.German], search.Languages!);
        Assert.Equal((null, null, null), (search.Keywords, search.Categories, search.Countries));
    }

    /// <summary>
    /// Tests that the feed starts with the latest news and no selected filters. Words that were typed but not searched for
    /// have no influence on them. Without filters, the button loads them again.
    /// </summary>
    [Fact]
    public async Task InitializeAsync_Should_LoadLatestNews()
    {
        // Arrange
        List<NewsPreviewRequestDto> searches = CollectSearches();
        _sut.Keywords = "Not searched for";

        // Act
        await _sut.InitializeAsync();
        _sut.Keywords = " ";
        await _sut.LoadArticlesAsync();

        // Assert
        Assert.Equal(2, searches.Count);
        Assert.All(searches, AssertLatestNews);
        Assert.Single(_sut.Articles);
        Assert.Empty(_sut.SelectedLanguages);
        Assert.Equal((true, false, null), (_sut.ShowsLatestNews, _sut.IsLoading, _sut.ErrorMessage));
    }

    /// <summary>
    /// Tests that users who come back to the page still see their search, without another request.
    /// </summary>
    [Fact]
    public async Task InitializeAsync_Should_KeepSearch_When_UserComesBack()
    {
        // Arrange
        List<NewsPreviewRequestDto> searches = CollectSearches();
        _sut.Keywords = "Klima";
        await _sut.LoadArticlesAsync();

        // Act
        await _sut.InitializeAsync();

        // Assert
        Assert.Equal("Klima", Assert.Single(searches).Keywords);
        Assert.Equal((false, "Klima"), (_sut.ShowsLatestNews, _sut.Keywords));
        Assert.Single(_sut.Articles);
    }

    [Fact]
    public async Task LoadArticlesAsync_Should_Query_Api_And_Populate_Articles_Matching_Filters()
    {
        // Arrange
        List<NewsArticleDto> articles =
        [
            new() { ArticleId = "1", Title = "Tech News", Category = ["technology"] }
        ];

        _newsFeedApiMock
            .Setup(api => api.GetPreviewArticlesAsync(It.IsAny<NewsPreviewRequestDto>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(ApiResult<IReadOnlyList<NewsArticleDto>>.Success(articles));

        _sut.SelectedCategories.Add(NewsCategory.Technology);

        // Act
        await _sut.LoadArticlesAsync();

        // Assert
        Assert.False(_sut.ShowsLatestNews);
        Assert.Single(_sut.Articles);
        Assert.Equal("Tech News", _sut.Articles[0].Title);
        Assert.False(_sut.IsLoading);
        Assert.Null(_sut.ErrorMessage);
    }

    /// <summary>
    /// Tests that a running search is not started again (F11), e.g. by pressing Enter twice.
    /// </summary>
    [Fact]
    public async Task LoadArticlesAsync_Should_IgnoreSecondCall_When_SearchIsRunning()
    {
        // Arrange
        TaskCompletionSource<ApiResult<IReadOnlyList<NewsArticleDto>>> response = new();
        _newsFeedApiMock
            .Setup(api => api.GetPreviewArticlesAsync(It.IsAny<NewsPreviewRequestDto>(), It.IsAny<CancellationToken>()))
            .Returns(response.Task);

        // Act
        Task first = _sut.LoadArticlesAsync();
        Task second = _sut.LoadArticlesAsync();
        response.SetResult(ApiResult<IReadOnlyList<NewsArticleDto>>.Success([]));
        await Task.WhenAll(first, second);

        // Assert
        _newsFeedApiMock.Verify(
            api => api.GetPreviewArticlesAsync(It.IsAny<NewsPreviewRequestDto>(), It.IsAny<CancellationToken>()),
            Times.Once);
    }

    /// <summary>
    /// Tests that the user sees why a search failed. The next successful search removes the message.
    /// </summary>
    [Fact]
    public async Task LoadArticlesAsync_Should_ShowError_UntilNextSearch()
    {
        // Arrange
        _newsFeedApiMock
            .SetupSequence(api => api.GetPreviewArticlesAsync(It.IsAny<NewsPreviewRequestDto>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(ApiResult<IReadOnlyList<NewsArticleDto>>.Failure("Reason"))
            .ReturnsAsync(ApiResult<IReadOnlyList<NewsArticleDto>>.Success([]));

        // Act & Assert
        await _sut.LoadArticlesAsync();
        Assert.Equal(("Reason", false), (_sut.ErrorMessage, _sut.IsLoading));
        await _sut.LoadArticlesAsync();
        Assert.Null(_sut.ErrorMessage);
    }

    /// <summary>
    /// Tests that the dialog is closed after the search has been saved as a newsletter.
    /// </summary>
    [Fact]
    public async Task SaveAsSubscriptionAsync_Should_CloseDialog_When_Successful()
    {
        // Arrange
        _api.Answer("""{ "userId": 42, "subscriptionId": 99 }""");
        _sut.Keywords = "Klima";
        _sut.OpenSaveModal();

        // Act
        await _sut.SaveAsSubscriptionAsync();

        // Assert
        Assert.Equal((false, false, null), (_sut.ShowSaveModal, _sut.IsSaving, _sut.SaveError));
        Assert.StartsWith("""POST /api/v1/users/42/newsletter-subscriptions {"keywords":["Klima"],""", Assert.Single(_api.Requests));
        _toastMock.Verify(t => t.ShowSuccess(It.IsAny<string>(), "Abonnement aktiv"), Times.Once);
    }

    /// <summary>
    /// Tests that the dialog checks the inputs like the newsletter form does (F17).
    /// </summary>
    [Fact]
    public async Task SaveAsSubscriptionAsync_Should_ShowError_When_InputsAreNotValid()
    {
        // Arrange
        _sut.OpenSaveModal();
        _sut.SetSubscriptionTime(0, "");

        // Act
        await _sut.SaveAsSubscriptionAsync();

        // Assert
        Assert.Equal((true, false, "Gib mindestens eine Uhrzeit an."), (_sut.ShowSaveModal, _sut.IsSaving, _sut.SaveError));
        Assert.Empty(_api.Requests);
    }

    /// <summary>
    /// Tests that the dialog stays open and shows the error if saving fails (F16). It used to show raw texts. There is no
    /// other message, because it would be behind the dialog.
    /// </summary>
    [Fact]
    public async Task SaveAsSubscriptionAsync_Should_ShowErrorInDialog_When_Failing()
    {
        // Arrange
        _api.Fail("offline");
        _sut.OpenSaveModal();

        // Act
        await _sut.SaveAsSubscriptionAsync();

        // Assert
        Assert.Equal((true, false, ConnectionProblem.Message), (_sut.ShowSaveModal, _sut.IsSaving, _sut.SaveError));
        _toastMock.VerifyNoOtherCalls();
    }

    [Fact]
    public void ToggleCategory_Should_Add_And_Remove_Category()
    {
        // Act - Add
        _sut.ToggleCategory(NewsCategory.Science, true);
        Assert.Contains(NewsCategory.Science, _sut.SelectedCategories);

        // Act - Remove
        _sut.ToggleCategory(NewsCategory.Science, false);
        Assert.DoesNotContain(NewsCategory.Science, _sut.SelectedCategories);
    }

    [Fact]
    public void ToggleLanguage_And_ToggleCountry_Should_Update_Filter_Sets()
    {
        // Act - Languages
        _sut.ToggleLanguage(Language.German, true);
        Assert.Contains(Language.German, _sut.SelectedLanguages);
        _sut.ToggleLanguage(Language.German, false);
        Assert.DoesNotContain(Language.German, _sut.SelectedLanguages);

        // Act - Countries
        _sut.ToggleCountry(Country.Germany, true);
        Assert.Contains(Country.Germany, _sut.SelectedCountries);
        _sut.ToggleCountry(Country.Germany, false);
        Assert.DoesNotContain(Country.Germany, _sut.SelectedCountries);
    }

    /// <summary>
    /// Tests that a newsletter from the latest news gets their language. Without any filter, it would never find anything.
    /// </summary>
    [Fact]
    public async Task SaveAsSubscriptionAsync_Should_SaveLanguage_When_FeedShowsLatestNews()
    {
        // Arrange
        _api.Answer("""{ "userId": 42, "subscriptionId": 99 }""");

        // Act
        await _sut.SaveAsSubscriptionAsync();

        // Assert
        Assert.Null(_sut.SaveError);
        Assert.Contains(""","languages":["german"],""", Assert.Single(_api.Requests));
    }

    [Fact]
    public async Task ClearFiltersAsync_Should_RemoveAllFiltersAndLoadLatestNews()
    {
        // Arrange
        List<NewsPreviewRequestDto> searches = CollectSearches();
        _sut.Keywords = "Quantum";
        _sut.SelectedCategories.Add(NewsCategory.Technology);
        _sut.SelectedLanguages.Add(Language.English);
        _sut.SelectedCountries.Add(Country.USA);

        // Act
        await _sut.ClearFiltersAsync();

        // Assert
        Assert.Empty(_sut.Keywords);
        Assert.Empty(_sut.SelectedCategories);
        Assert.Empty(_sut.SelectedLanguages);
        Assert.Empty(_sut.SelectedCountries);
        AssertLatestNews(Assert.Single(searches));
        Assert.True(_sut.ShowsLatestNews);
    }

    [Fact]
    public void OpenSaveModal_And_CloseSaveModal_Should_Control_Modal_State()
    {
        // Act - Open
        _sut.OpenSaveModal();
        Assert.True(_sut.ShowSaveModal);

        // Act - Close
        _sut.CloseSaveModal();
        Assert.False(_sut.ShowSaveModal);
    }

    [Fact]
    public void Add_And_Remove_SubscriptionTimeSlot_Should_Update_Time_List()
    {
        // Arrange initial state has 1 time slot ("08:00")
        Assert.Single(_sut.SubscriptionTimes);

        // Act - Add
        _sut.AddSubscriptionTimeSlot();
        Assert.Equal(2, _sut.SubscriptionTimes.Count);

        // Act - Edit
        _sut.SetSubscriptionTime(1, "18:00");
        Assert.Equal("18:00", _sut.SubscriptionTimes[1]);

        // Act - Remove
        _sut.RemoveSubscriptionTimeSlot(1);
        Assert.Single(_sut.SubscriptionTimes);
    }
}
