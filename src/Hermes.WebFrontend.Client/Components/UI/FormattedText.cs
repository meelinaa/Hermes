namespace Hermes.WebFrontend.Client.Components.UI;

/// <summary>
/// Shows a sentence with a placeholder that is more than text, e.g. a link or an emphasized word. So the whole sentence can be
/// translated, even if the other language has another word order.
/// </summary>
public sealed partial class FormattedText : ComponentBase
{
    /// <summary>The sentence, e.g. "Tippe auf {0}, um eine anzulegen."</summary>
    [Parameter, EditorRequired]
    public string Text { get; set; } = string.Empty;

    /// <summary>The content for a placeholder. It gets the number of the placeholder, e.g. 0 for "{0}".</summary>
    [Parameter, EditorRequired]
    public RenderFragment<int> ChildContent { get; set; } = null!;

    protected override void BuildRenderTree(RenderTreeBuilder builder)
    {
        // The texts and the numbers of the placeholders take turns.
        string[] parts = Placeholder().Split(Text);
        for (int i = 0; i < parts.Length; i++)
        {
            if (i % 2 == 0)
                builder.AddContent(0, parts[i]);
            else
                builder.AddContent(1, ChildContent(int.Parse(parts[i], CultureInfo.InvariantCulture)));
        }
    }

    [GeneratedRegex("[{]([0-9])[}]")]
    private static partial Regex Placeholder();
}
