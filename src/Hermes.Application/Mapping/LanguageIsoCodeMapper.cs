using System.Collections.Frozen;
using System.Reflection;
using Hermes.Domain.Enums;
using Hermes.Domain.Enums.Attributes;

namespace Hermes.Application.Mapping;

/// <summary>
/// High-performance mapper from <see cref="Language"/> enum values to ISO 639-1 two-letter codes.
/// Uses immutable <see cref="FrozenDictionary{TKey, TValue}"/> for zero-allocation, O(1) hash lookups.
/// </summary>
public static class LanguageIsoCodeMapper
{
    private static readonly FrozenDictionary<Language, string> _toCode = BuildForward();

    /// <summary>
    /// Converts a <see cref="Language"/> enum value to its corresponding ISO 639-1 two-letter lowercase string code.
    /// </summary>
    /// <param name="language">The domain language enum value.</param>
    /// <returns>The ISO 639-1 code (e.g. "de", "en").</returns>
    public static string ToIso639Code(Language language)
    {
        if (!_toCode.TryGetValue(language, out string? code))
            throw new InvalidOperationException($"No ISO 639-1 code defined for {language}.");

        return code;
    }

    /// <summary>
    /// Builds the forward mapping from Language enum values to ISO 639-1 codes via reflection.
    /// </summary>
    /// <returns>A frozen dictionary of Language to ISO code.</returns>
    private static FrozenDictionary<Language, string> BuildForward()
    {
        Dictionary<Language, string> map = [];
        foreach (Language value in Enum.GetValues<Language>())
        {
            FieldInfo? field = typeof(Language).GetField(value.ToString());
            LanguageIsoCodeAttribute? attr = field?.GetCustomAttribute<LanguageIsoCodeAttribute>();
            if (attr is null)
                throw new InvalidOperationException($"Language.{value} is missing [{nameof(LanguageIsoCodeAttribute)}].");

            map[value] = attr.Code;
        }

        return map.ToFrozenDictionary();
    }
}
