namespace Hermes.WebFrontend.Client.Resources;

/// <summary>
/// Fills the placeholders of texts. If a value is more than text, e.g. a link, use <see cref="FormattedText"/>.
/// </summary>
public static class TextExtensions
{
    /// <summary>
    /// Replaces the placeholders of a text, e.g. "{0}".
    /// </summary>
    /// <param name="text">The text, e.g. from <see cref="Texts"/>.</param>
    /// <param name="values">The values, starting with the one for "{0}".</param>
    /// <returns>The complete text.</returns>
    public static string With(this string text, params object?[] values) => string.Format(CultureInfo.CurrentCulture, text, values);
}
