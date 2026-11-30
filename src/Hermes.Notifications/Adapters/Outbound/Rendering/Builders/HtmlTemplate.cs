using System.Net;
using System.Text.RegularExpressions;

namespace Hermes.Notifications.Adapters.Outbound.Rendering.Builders;

/// <summary>
/// Reads HTML templates and fills their placeholders, e.g. <c>{{TITLE}}</c>.
/// </summary>
internal static partial class HtmlTemplate
{
    private const string TEMPLATES = "Hermes.Notifications.Adapters.Outbound.Rendering.Templates.";

    /// <summary>
    /// Reads a template. It is part of the program and never changes while it runs, so reading it once is enough.
    /// </summary>
    /// <param name="fileName">The file name, e.g. "Verification.html".</param>
    /// <exception cref="InvalidOperationException">There is no such template.</exception>
    public static string Read(string fileName)
    {
        using Stream stream = typeof(HtmlTemplate).Assembly.GetManifestResourceStream(TEMPLATES + fileName)
            ?? throw new InvalidOperationException($"There is no template {fileName}.");
        using StreamReader reader = new(stream);
        return reader.ReadToEnd();
    }

    /// <summary>
    /// Replaces all placeholders with their HTML-encoded values in a single pass. Placeholders within the values, e.g. in the
    /// title of an article, stay normal text.
    /// </summary>
    /// <exception cref="InvalidOperationException">There is no value for a placeholder.</exception>
    public static string Fill(string template, IReadOnlyDictionary<string, string?> values) =>
        PlaceholderRegex().Replace(template, match => values.TryGetValue(match.Groups[1].Value, out string? value)
            ? WebUtility.HtmlEncode(value) ?? string.Empty
            : throw new InvalidOperationException($"There is no value for the placeholder {match.Value}."));

    [GeneratedRegex(@"\{\{(\w+)\}\}")]
    private static partial Regex PlaceholderRegex();
}
