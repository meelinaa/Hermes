namespace Hermes.Notifications.Adapters.Outbound.Rendering.Builders;

/// <summary>
/// Creates the plain text of mails.
/// </summary>
internal static class PlainText
{
    /// <summary>Line between two parts of a mail.</summary>
    public const string SEPARATOR = "----------------------------------------";

    private const string NEW_LINE = "\r\n";

    /// <summary>
    /// Joins paragraphs and leaves out empty lines.
    /// </summary>
    /// <param name="paragraphs">
    /// The lines of each paragraph. As in HTML, line breaks and several spaces within them become a single space. Otherwise,
    /// the text of an article could look like another part of the mail, e.g. like the link for unsubscribing.
    /// </param>
    public static string Join(IEnumerable<string?[]> paragraphs) =>
        string.Join(
            NEW_LINE + NEW_LINE,
            paragraphs.Select(paragraph => string.Join(NEW_LINE, paragraph.Select(ToLine).Where(line => line.Length > 0)))) + NEW_LINE;

    private static string ToLine(string? value) =>
        string.Join(' ', (value ?? string.Empty).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
}
