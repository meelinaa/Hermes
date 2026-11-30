using Hermes.Domain.Enums;
using Xunit;
using Hermes.Application.Mapping;

namespace Hermes.UnitTests.Application.Mapping;

/// <summary>
/// Contains unit tests for <see cref="LanguageIsoCodeMapper"/>, which returns ISO 639-1 codes.
/// </summary>
public sealed class LanguageIsoCodeMapperTests
{
    /// <summary>
    /// Tests that <see cref="LanguageIsoCodeMapper.ToIso639Code"/> converts language enum members into lowercase two-letter ISO strings.
    /// </summary>
    /// <param name="language">The language enum value.</param>
    /// <param name="expectedCode">The expected ISO 639-1 code string.</param>
    [Theory]
    [InlineData(Language.German, "de")]
    [InlineData(Language.English, "en")]
    [InlineData(Language.French, "fr")]
    [InlineData(Language.Spanish, "es")]
    [InlineData(Language.Italian, "it")]
    [InlineData(Language.Portuguese, "pt")]
    [InlineData(Language.Dutch, "nl")]
    [InlineData(Language.Polish, "pl")]
    public void ToIso639Code_Should_ReturnLowercaseIsoCode(Language language, string expectedCode)
    {
        // Act
        string code = LanguageIsoCodeMapper.ToIso639Code(language);

        // Assert
        Assert.Equal(expectedCode, code);
    }

    /// <summary>
    /// Tests that each language has its own code with two letters.
    /// </summary>
    [Fact]
    public void ToIso639Code_Should_BeUnique()
    {
        List<string> codes = [.. Enum.GetValues<Language>().Select(LanguageIsoCodeMapper.ToIso639Code)];

        Assert.All(codes, code => Assert.Matches("^[a-z]{2}$", code));
        Assert.Distinct(codes);
    }
}
