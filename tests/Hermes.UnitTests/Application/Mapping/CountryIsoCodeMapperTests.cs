using Hermes.Domain.Enums;
using Xunit;
using Hermes.Application.Mapping;

namespace Hermes.UnitTests.Application.Mapping;

/// <summary>
/// Contains unit tests for <see cref="CountryIsoCodeMapper"/>, which returns ISO 3166-1 alpha-2 codes.
/// </summary>
public sealed class CountryIsoCodeMapperTests
{
    /// <summary>
    /// Tests that <see cref="CountryIsoCodeMapper.ToIso3166Alpha2"/> correctly translates country enum members to lowercase two-letter ISO codes.
    /// </summary>
    /// <param name="country">The country enum value.</param>
    /// <param name="expectedCode">The expected ISO alpha-2 string.</param>
    [Theory]
    [InlineData(Country.Germany, "de")]
    [InlineData(Country.USA, "us")]
    [InlineData(Country.UnitedKingdom, "gb")]
    [InlineData(Country.France, "fr")]
    [InlineData(Country.Italy, "it")]
    [InlineData(Country.Spain, "es")]
    [InlineData(Country.Austria, "at")]
    [InlineData(Country.Switzerland, "ch")]
    [InlineData(Country.Netherlands, "nl")]
    [InlineData(Country.Poland, "pl")]
    public void ToIso3166Alpha2_Should_ReturnLowercaseIsoCode(Country country, string expectedCode)
    {
        // Act
        string code = CountryIsoCodeMapper.ToIso3166Alpha2(country);

        // Assert
        Assert.Equal(expectedCode, code);
    }

    /// <summary>
    /// Tests that each country has its own code with two letters.
    /// </summary>
    [Fact]
    public void ToIso3166Alpha2_Should_BeUnique()
    {
        List<string> codes = [.. Enum.GetValues<Country>().Select(CountryIsoCodeMapper.ToIso3166Alpha2)];

        Assert.All(codes, code => Assert.Matches("^[a-z]{2}$", code));
        Assert.Distinct(codes);
    }
}
