namespace Hermes.WebFrontend.Client.Tests.Components.UI;

/// <summary>
/// Helper throwing component used to simulate runtime rendering faults.
/// </summary>
public sealed class FaultyChildComponent : ComponentBase
{
    [Parameter] public bool ShouldThrow { get; set; }

    protected override void BuildRenderTree(RenderTreeBuilder builder)
    {
        if (ShouldThrow)
            throw new InvalidOperationException("Raw text");

        builder.AddMarkupContent(0, "<div id=\"child-ok\">Inhalt erfolgreich gerendert</div>");
    }
}
