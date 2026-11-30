using Hermes.WebFrontend.Client.Services.Notifications;
using Microsoft.Extensions.Time.Testing;
using Xunit;

namespace Hermes.WebFrontend.Client.Tests.Services;

/// <summary>
/// Unit tests verifying which messages <see cref="ToastNotificationService"/> shows, and for how long.
/// </summary>
public sealed class ToastNotificationServiceTests : IDisposable
{
    private static readonly TimeSpan _moment = TimeSpan.FromMilliseconds(1);

    private readonly FakeTimeProvider _time = new();
    private readonly ToastNotificationService _sut;

    public ToastNotificationServiceTests() => _sut = new ToastNotificationService(_time);

    public void Dispose() => _sut.Dispose();

    [Fact]
    public void Show_Should_AddMessage_AndRaiseOnChange()
    {
        // Arrange
        int changes = 0;
        _sut.OnChange += () => changes++;

        // Act
        _sut.Show(" Text ", " Title ", ToastNotificationLevel.Warning);

        // Assert
        ToastMessage toast = Assert.Single(_sut.Toasts);
        Assert.Equal(("Text", "Title", ToastNotificationLevel.Warning, 1), (toast.Message, toast.Title, toast.Level, changes));
    }

    [Fact]
    public void Show_Should_IgnoreBlankMessages()
    {
        _sut.Show("   ");

        Assert.Empty(_sut.Toasts);
    }

    [Fact]
    public void OtherShowMethods_Should_UseTheirLevel()
    {
        _sut.ShowSuccess("1", "Title");
        _sut.ShowError("2", "Title");
        _sut.ShowWarning("3", "Title");
        _sut.ShowInfo("4", "Title");

        Assert.Equal(
            [ToastNotificationLevel.Success, ToastNotificationLevel.Error, ToastNotificationLevel.Warning, ToastNotificationLevel.Info],
            _sut.Toasts.Select(toast => toast.Level));
    }

    /// <summary>
    /// Tests that errors stay until the user closes them (A11Y-6). Nobody should miss them, e.g. people who need more time for
    /// reading. All messages used to disappear after 4 or 5 seconds.
    /// </summary>
    [Theory]
    [InlineData(ToastNotificationLevel.Success, false)]
    [InlineData(ToastNotificationLevel.Info, false)]
    [InlineData(ToastNotificationLevel.Warning, false)]
    [InlineData(ToastNotificationLevel.Error, true)]
    public void Messages_Should_Disappear_Unless_TheyAreErrors(ToastNotificationLevel level, bool stays)
    {
        // Arrange
        _sut.Show("Text", level: level);
        int changes = 0;
        _sut.OnChange += () => changes++;

        // Act & Assert
        _time.Advance(ToastNotificationService.DisplayTime - _moment);
        Assert.Equal((1, 0), (_sut.Toasts.Count, changes));
        _time.Advance(_moment);
        Assert.Equal(stays ? (1, 0) : (0, 1), (_sut.Toasts.Count, changes));
    }

    /// <summary>
    /// Tests that messages stay while the user reads them, also new ones. Then, each one stays for its whole time once more.
    /// </summary>
    [Fact]
    public void Messages_Should_Stay_While_Paused()
    {
        // Act & Assert: paused
        _sut.Show("First");
        _time.Advance(ToastNotificationService.DisplayTime - _moment);
        _sut.Pause();
        _sut.Show("Second");
        _time.Advance(TimeSpan.FromHours(1));
        Assert.Equal(2, _sut.Toasts.Count);

        // Act & Assert: not paused anymore
        _sut.Resume();
        _time.Advance(ToastNotificationService.DisplayTime - _moment);
        Assert.Equal(2, _sut.Toasts.Count);
        _time.Advance(_moment);
        Assert.Empty(_sut.Toasts);
    }

    /// <summary>
    /// Tests that the time only starts again after a pause, so messages cannot stay longer by accident.
    /// </summary>
    [Fact]
    public void Resume_Should_DoNothing_When_NotPaused()
    {
        // Arrange
        _sut.Show("Text");
        _time.Advance(ToastNotificationService.DisplayTime - _moment);

        // Act
        _sut.Resume();
        _time.Advance(_moment);

        // Assert
        Assert.Empty(_sut.Toasts);
    }

    /// <summary>
    /// Tests that the same message only appears once, e.g. if the same error occurs again. Otherwise, errors could cover the
    /// whole page, because they stay. It counts as new, so screen readers read it again.
    /// </summary>
    [Fact]
    public void Show_Should_ReplaceSameMessage()
    {
        // Arrange
        _sut.ShowInfo("Text", "Title");
        _sut.ShowError("Text", "Title");
        _sut.ShowInfo("Text");
        _sut.ShowInfo("Other text", "Title");
        Guid id = _sut.Toasts[0].Id;
        _time.Advance(ToastNotificationService.DisplayTime - _moment);

        // Act
        _sut.ShowInfo("Text", "Title");

        // Assert: it replaces only the first one and stays for the whole time
        Assert.Equal(4, _sut.Toasts.Count);
        ToastMessage last = _sut.Toasts[^1];
        Assert.Equal(("Text", "Title", ToastNotificationLevel.Info), (last.Message, last.Title, last.Level));
        Assert.DoesNotContain(id, _sut.Toasts.Select(toast => toast.Id));
        _time.Advance(_moment);
        Assert.Equal([ToastNotificationLevel.Error, ToastNotificationLevel.Info], _sut.Toasts.Select(toast => toast.Level));
    }

    [Fact]
    public void Dismiss_Should_OnlyRemoveThisMessage()
    {
        // Arrange
        _sut.ShowError("First");
        _sut.ShowError("Second");
        int changes = 0;
        _sut.OnChange += () => changes++;

        // Act
        Guid id = _sut.Toasts[0].Id;
        _sut.Dismiss(id);
        _sut.Dismiss(id);

        // Assert
        Assert.Equal(("Second", 1), (Assert.Single(_sut.Toasts).Message, changes));
    }
}
