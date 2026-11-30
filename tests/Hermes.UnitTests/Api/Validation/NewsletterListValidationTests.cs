using FluentValidation;
using Hermes.Api.Validators.Newsletter;
using Hermes.Application.DTOs.NewsArticle;
using Hermes.Application.DTOs.NewsletterSubscription;
using Hermes.Domain.Enums;
using Xunit;

namespace Hermes.UnitTests.Api.Validation;

/// <summary>
/// Tests the lists of newsletters and live searches. Without a limit, a small request could store many megabytes and need
/// a lot of memory (H10). Each list has at most one error. Errors for all values would also need a lot of memory.
/// </summary>
public sealed class NewsletterListValidationTests
{
    private static readonly List<TimeOnly> _times = [new(8, 0)];

    /// <summary>
    /// Tests that lists can contain all known values, but not more values than that and no unknown ones.
    /// </summary>
    [Theory]
    [InlineData(0, false, true)]
    [InlineData(1, false, false)]
    [InlineData(0, true, false)]
    [InlineData(100_000, true, false)]
    public void Lists_Should_ContainAsManyValuesAsThereAre_AndOnlyKnownOnes(int tooMany, bool hasUnknownValue, bool isValid)
    {
        // Arrange
        List<Weekdays> weekdays = CreateList<Weekdays>(tooMany, hasUnknownValue);
        List<NewsCategory> categories = CreateList<NewsCategory>(tooMany, hasUnknownValue);
        List<Language> languages = CreateList<Language>(tooMany, hasUnknownValue);
        List<Country> countries = CreateList<Country>(tooMany, hasUnknownValue);

        // Act
        string createErrors = GetErrors(new CreateNewsletterSubscriptionRequestValidator(), new CreateNewsletterSubscriptionRequestDto
        {
            SendOnWeekdays = weekdays, SendAtTimes = _times, Category = categories, Languages = languages, Countries = countries
        });
        string updateErrors = GetErrors(new UpdateNewsletterSubscriptionRequestValidator(), new UpdateNewsletterSubscriptionRequestDto
        {
            Id = 1, SendOnWeekdays = weekdays, SendAtTimes = _times, Category = categories, Languages = languages, Countries = countries
        });
        string previewErrors = GetErrors(new NewsPreviewRequestValidator(), new NewsPreviewRequestDto
        {
            Categories = categories, Languages = languages, Countries = countries
        });

        // Assert
        string expected = isValid ? "" : "Category, Countries, Languages, SendOnWeekdays";
        Assert.Equal((expected, expected), (createErrors, updateErrors));
        Assert.Equal(isValid ? "" : "Categories, Countries, Languages", previewErrors);
    }

    /// <summary>
    /// Tests the number and the length of keywords, even if only the last one is too long or empty.
    /// </summary>
    [Theory]
    [InlineData(20, 'a', 100, true)]
    [InlineData(21, 'a', 1, false)]
    [InlineData(2, 'a', 101, false)]
    [InlineData(2, 'a', 0, false)]
    [InlineData(2, ' ', 1, false)]
    [InlineData(100_000, 'a', 0, false)]
    public void Keywords_Should_HaveLimits(int count, char letter, int length, bool isValid)
    {
        // Arrange
        List<string> keywords = [.. Enumerable.Repeat("ai", count - 1), new string(letter, length)];

        // Act
        string createErrors = GetErrors(new CreateNewsletterSubscriptionRequestValidator(), new CreateNewsletterSubscriptionRequestDto
        {
            SendOnWeekdays = [Weekdays.Monday], SendAtTimes = _times, Keywords = keywords
        });
        string updateErrors = GetErrors(new UpdateNewsletterSubscriptionRequestValidator(), new UpdateNewsletterSubscriptionRequestDto
        {
            Id = 1, SendOnWeekdays = [Weekdays.Monday], SendAtTimes = _times, Keywords = keywords
        });

        // Assert
        string expected = isValid ? "" : "Keywords";
        Assert.Equal((expected, expected), (createErrors, updateErrors));
    }

    private static List<T> CreateList<T>(int tooMany, bool hasUnknownValue) where T : struct, Enum
    {
        T[] known = Enum.GetValues<T>();
        List<T> list = [.. known, .. Enumerable.Repeat(known[0], tooMany)];
        if (hasUnknownValue)
            list[^1] = (T)Enum.ToObject(typeof(T), 999);
        return list;
    }

    /// <returns>The names of all invalid inputs, once for each error.</returns>
    private static string GetErrors<T>(IValidator<T> validator, T request) =>
        string.Join(", ", validator.Validate(request).Errors.Select(error => error.PropertyName).Order(StringComparer.Ordinal));
}
