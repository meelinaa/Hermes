using System.Collections.Frozen;
using System.Reflection;
using Hermes.Domain.Enums;
using Hermes.Domain.Enums.Attributes;

namespace Hermes.Application.Mapping;

/// <summary>
/// High-performance mapper from <see cref="Country"/> enum values to ISO 3166-1 alpha-2 country codes.
/// Uses immutable <see cref="FrozenDictionary{TKey, TValue}"/> for zero-allocation, O(1) hash lookups.
/// </summary>
public static class CountryIsoCodeMapper
{
    private static readonly FrozenDictionary<Country, string> _toCode = BuildForward();

    /// <summary>
    /// Converts a <see cref="Country"/> enum value to its corresponding ISO 3166-1 alpha-2 two-letter lowercase string code.
    /// </summary>
    /// <param name="country">The domain country enum value.</param>
    /// <returns>The ISO 3166-1 alpha-2 code (e.g. "de", "us").</returns>
    public static string ToIso3166Alpha2(Country country)
    {
        if (!_toCode.TryGetValue(country, out string? code))
            throw new InvalidOperationException($"No ISO 3166-1 code defined for {country}.");

        return code;
    }

    /// <summary>
    /// Builds the forward mapping from Country enum values to ISO 3166-1 alpha-2 codes via reflection.
    /// </summary>
    /// <returns>A frozen dictionary of Country to ISO code.</returns>
    private static FrozenDictionary<Country, string> BuildForward()
    {
        Dictionary<Country, string> map = [];
        foreach (Country value in Enum.GetValues<Country>())
        {
            FieldInfo? field = typeof(Country).GetField(value.ToString());
            CountryIsoCodeAttribute? attr = field?.GetCustomAttribute<CountryIsoCodeAttribute>();
            if (attr is null)
                throw new InvalidOperationException($"Country.{value} is missing [{nameof(CountryIsoCodeAttribute)}].");

            map[value] = attr.Code;
        }

        return map.ToFrozenDictionary();
    }
}
