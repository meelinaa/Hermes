namespace Hermes.WebFrontend.Client.ViewModels;

/// <summary>
/// Describes the chosen values of a filter in one line, e.g. "Englisch, Deutsch".
/// </summary>
internal static class SelectionSummary
{
    /// <summary>
    /// Returns the labels of the chosen values in alphabetical order, or the text for no choice.
    /// </summary>
    /// <param name="selected">The chosen values.</param>
    /// <param name="label">The German label of a value.</param>
    /// <param name="emptyText">The text if nothing is chosen.</param>
    public static string Create<T>(HashSet<T> selected, Func<T, string> label, string emptyText) =>
        selected.Count == 0 ? emptyText : string.Join(", ", selected.OrderBy(label).Select(label));
}
