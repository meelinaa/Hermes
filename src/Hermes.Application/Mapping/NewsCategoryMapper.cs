using Hermes.Domain.Enums;

namespace Hermes.Application.Mapping;

/// <summary>
/// Returns the names that the news API uses for categories.
/// </summary>
public static class NewsCategoryMapper
{
    /// <param name="category">The category.</param>
    /// <returns>For example "technology".</returns>
    public static string ToApiString(NewsCategory category) => category.ToString().ToLowerInvariant();
}
