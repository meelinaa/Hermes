using Bunit;
using Hermes.WebFrontend.Client.Components.UI;
using Xunit;

namespace Hermes.WebFrontend.Client.Tests.Components.UI;

/// <summary>
/// bUnit tests verifying when <see cref="HermesDialog"/> opens and closes the native dialog. The browser tests verify that
/// it can be used with the keyboard (A11Y-4).
/// </summary>
public sealed class HermesDialogTests : BunitContext
{
    private const string OPEN = "hermesDialog.open";
    private const string CLOSE = "hermesDialog.close";

    private int _closeRequests;

    public HermesDialogTests()
    {
        JSInterop.SetupVoid(OPEN, _ => true).SetVoidResult();
        JSInterop.SetupVoid(CLOSE, _ => true).SetVoidResult();
    }

    private IEnumerable<string> ScriptCalls => JSInterop.Invocations.Select(call => call.Identifier);

    private IRenderedComponent<HermesDialog> RenderDialog(bool isOpen, bool isBusy = false) =>
        Render<HermesDialog>(parameters => parameters
            .Add(dialog => dialog.Title, "Title")
            .Add(dialog => dialog.IsOpen, isOpen)
            .Add(dialog => dialog.IsBusy, isBusy)
            .Add(dialog => dialog.OnClose, () => _closeRequests++)
            .AddChildContent("<p>Content</p>"));

    /// <summary>Simulates the event after the native dialog was closed, e.g. with Escape.</summary>
    private static void TriggerClosed(IRenderedComponent<HermesDialog> dialog) =>
        dialog.Find("dialog").TriggerEvent("onclose", EventArgs.Empty);

    /// <summary>
    /// Tests that the dialog opens and closes with its parameter, has a name for screen readers, and only has content while
    /// it is open. The event after closing is not a request to close it.
    /// </summary>
    [Fact]
    public void Dialog_Should_OpenAndClose_With_Parameter()
    {
        // Act & Assert: closed
        IRenderedComponent<HermesDialog> dialog = RenderDialog(isOpen: false);
        Assert.Empty(dialog.FindAll("p"));
        Assert.Empty(ScriptCalls);

        // Act & Assert: open
        dialog.Render(parameters => parameters.Add(d => d.IsOpen, true));
        Assert.Equal("Content", dialog.Find("p").TextContent);
        Assert.Equal("Title", dialog.Find("#" + dialog.Find("dialog").GetAttribute("aria-labelledby")).TextContent);
        Assert.Equal([OPEN], ScriptCalls);

        // Act & Assert: closed again
        dialog.Render(parameters => parameters.Add(d => d.IsOpen, false));
        TriggerClosed(dialog);
        Assert.Empty(dialog.FindAll("p"));
        Assert.Equal([OPEN, CLOSE], ScriptCalls);
        Assert.Equal(0, _closeRequests);
    }

    /// <summary>
    /// Tests that the user can close the dialog with the button or with Escape.
    /// </summary>
    [Fact]
    public void Dialog_Should_RequestClosing_When_UserClosesIt()
    {
        // Arrange
        IRenderedComponent<HermesDialog> dialog = RenderDialog(isOpen: true);

        // Act & Assert: button
        dialog.Find("button").Click();
        Assert.Equal(1, _closeRequests);

        // Act & Assert: Escape
        TriggerClosed(dialog);
        Assert.Equal(2, _closeRequests);
    }

    /// <summary>
    /// Tests that the dialog cannot be closed while it is busy. Browsers always allow this after pressing Escape twice, so
    /// it opens again.
    /// </summary>
    [Fact]
    public void Dialog_Should_OpenAgain_When_ClosedWhileBusy()
    {
        // Arrange
        IRenderedComponent<HermesDialog> dialog = RenderDialog(isOpen: true, isBusy: true);

        // Act
        TriggerClosed(dialog);

        // Assert
        Assert.Equal(0, _closeRequests);
        Assert.Equal([OPEN, OPEN], ScriptCalls);
        Assert.True(dialog.Find("button").HasAttribute("disabled"));
    }
}
