namespace Hermes.WebFrontend.Client.Tests.Components.UI;

/// <summary>
/// bUnit tests verifying exception interception, error card display, and recovery in <see cref="HermesErrorBoundary"/>.
/// </summary>
public sealed class HermesErrorBoundaryTests : BunitContext
{
    [Fact]
    public void Renders_ChildContent_When_NoException()
    {
        // Act
        IRenderedComponent<HermesErrorBoundary> cut = Render<HermesErrorBoundary>(parameters => parameters
            .AddChildContent<FaultyChildComponent>(child => child.Add(c => c.ShouldThrow, false)));

        // Assert
        Assert.Contains("Inhalt erfolgreich gerendert", cut.Markup, StringComparison.Ordinal);
        Assert.Empty(cut.FindAll("div.hermes-error-boundary-card"));
    }

    /// <summary>
    /// Tests that the user sees an explanation instead of the raw text (F16), which is in the browser's console.
    /// </summary>
    [Fact]
    public void Renders_ErrorCard_When_ExceptionThrown()
    {
        // Act
        IRenderedComponent<HermesErrorBoundary> cut = Render<HermesErrorBoundary>(parameters => parameters
            .AddChildContent<FaultyChildComponent>(child => child.Add(c => c.ShouldThrow, true)));

        // Assert
        Assert.Contains("Ein unerwarteter Fehler ist aufgetreten", cut.Markup, StringComparison.Ordinal);
        Assert.DoesNotContain("Raw text", cut.Markup, StringComparison.Ordinal);
        Assert.Single(cut.FindAll("div.hermes-error-boundary-card"));
    }

    /// <summary>
    /// Tests that the error disappears when the user opens another page (F16). It used to stay on all pages until the user
    /// clicked on one of its buttons, so the navigation did not seem to work.
    /// </summary>
    [Fact]
    public void Renders_ChildContent_When_UserOpensAnotherPage()
    {
        // Arrange
        IRenderedComponent<HermesErrorBoundary> cut = Render<HermesErrorBoundary>(parameters => parameters
            .AddChildContent<FaultyChildComponent>(child => child.Add(c => c.ShouldThrow, true)));

        // Act
        cut.Render(parameters => parameters.AddChildContent("<h1>Another page</h1>"));

        // Assert
        Assert.Equal("Another page", cut.Find("h1").TextContent);
        Assert.Empty(cut.FindAll("div.hermes-error-boundary-card"));
    }
}
