namespace Hermes.WebFrontend.Client.ViewModels;

/// <summary>
/// The chosen values of a news filter, e.g. the languages. The filter is not used if nothing is chosen.
/// </summary>
/// <param name="label">Returns the label of a value.</param>
/// <param name="emptyText">Returns the summary if nothing is chosen.</param>
public sealed class FilterSelection<T>(Func<T, string> label, Func<string> emptyText)
    where T : struct, Enum
{
    /// <summary>Gets the chosen values.</summary>
    public HashSet<T> Items { get; } = [];

    /// <summary>Gets the labels of the chosen values in alphabetical order, e.g. "Deutsch, Englisch".</summary>
    public string Summary => Items.Count == 0 ? emptyText() : string.Join(", ", Items.OrderBy(label).Select(label));

    /// <summary>
    /// Adds or removes a value.
    /// </summary>
    /// <param name="item">The value.</param>
    /// <param name="isSelected">Whether the value is chosen now.</param>
    public void Toggle(T item, bool isSelected)
    {
        if (isSelected)
            Items.Add(item);
        else
            Items.Remove(item);
    }

    /// <summary>
    /// Replaces all chosen values.
    /// </summary>
    /// <param name="items">The new values, or <see langword="null"/> for none.</param>
    public void Replace(IEnumerable<T>? items)
    {
        Items.Clear();
        Items.UnionWith(items ?? []);
    }

    /// <summary>
    /// Returns the chosen values for a request to the API.
    /// </summary>
    /// <returns>The values, or <see langword="null"/> if the filter is not used.</returns>
    public List<T>? ToRequest() => Items.Count == 0 ? null : [.. Items];
}
