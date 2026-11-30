using System.Net;
using System.Net.Http.Json;
using Hermes.WebFrontend.Client.ApiModels;
using Hermes.WebFrontend.Client.Model;
using Hermes.WebFrontend.Client.Services.Api;
using Hermes.WebFrontend.Client.Services.Auth;
using Hermes.WebFrontend.Client.Tests.Infrastructure;
using Xunit;

namespace Hermes.WebFrontend.Client.Tests.Services;

/// <summary>
/// Unit tests verifying how <see cref="UserSession"/> signs users in and out and learns who is signed in.
/// </summary>
public sealed class UserSessionTests
{
    private static readonly LoginRequestDto _credentials = new() { Email = "erika@example.com", Password = "secret" };

    private readonly FakeWebsite _website = new(FakeWebsite.Erika);

    /// <summary>Who was signed in before each change.</summary>
    private readonly List<SessionUserDto?> _changes = [];

    public UserSessionTests() => _website.Session.Changed += _changes.Add;

    /// <summary>
    /// Tests that the website is only asked once, also if several parts of a page need the user at the same time.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task GetUserAsync_Should_AskOnlyOnce(bool isSignedIn)
    {
        // Arrange
        _website.User = isSignedIn ? FakeWebsite.Erika : null;

        // Act
        SessionUserDto?[] users = await Task.WhenAll(_website.Session.GetUserAsync(), _website.Session.GetUserAsync());
        SessionUserDto? later = await _website.Session.GetUserAsync();

        // Assert
        Assert.All([.. users, later], user => Assert.Equal(_website.User, user));
        Assert.Equal(["GET /session"], _website.Requests);
        Assert.Empty(_changes);
    }

    /// <summary>
    /// Tests that the website is asked again until it works, but not too often. The user must not count as signed out
    /// meanwhile, because Blazor would remember this (F25).
    /// </summary>
    [Theory(Timeout = 10_000)]
    [InlineData("offline")]
    [InlineData("timeout")]
    [InlineData("html")]
    [InlineData("502")]
    public async Task GetUserAsync_Should_TryAgain_When_WebsiteFails(string problem)
    {
        // Arrange
        _website.Fail(problem, times: 2);

        // Act
        SessionUserDto? user = await _website.Session.GetUserAsync();

        // Assert
        Assert.Equal(FakeWebsite.Erika, user);
        Assert.Equal(Enumerable.Repeat("GET /session", 3), _website.Requests);
        Assert.Equal(Enumerable.Repeat(TimeSpan.FromSeconds(2), 2), _website.Delays);
        Assert.Empty(_changes);
    }

    /// <summary>
    /// Tests that somebody who no longer needs the user does not keep asking the website, e.g. because their page was closed.
    /// </summary>
    [Fact]
    public async Task GetUserAsync_Should_StopTrying_When_Canceled()
    {
        // Arrange: only the first request fails, so the test also ends if the code keeps trying
        using CancellationTokenSource closePage = new();
        _website.Fail("offline", times: 1);
        Func<Task<HttpResponseMessage>> fail = _website.Respond!;
        _website.Respond = () =>
        {
            closePage.Cancel();
            return fail();
        };

        // Act & Assert
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => _website.Session.GetUserAsync(closePage.Token));
        Assert.Single(_website.Requests);
    }

    /// <summary>
    /// Tests that others still get the user if one caller no longer needs it, e.g. because its page was closed.
    /// </summary>
    [Fact]
    public async Task GetUserAsync_Should_OnlyStopWaiting_When_Canceled()
    {
        // Arrange
        TaskCompletionSource<HttpResponseMessage> response = new();
        _website.Respond = () => response.Task;
        using CancellationTokenSource closePage = new();

        // Act
        Task<SessionUserDto?> canceled = _website.Session.GetUserAsync(closePage.Token);
        Task<SessionUserDto?> waiting = _website.Session.GetUserAsync();
        await closePage.CancelAsync();
        response.SetResult(new HttpResponseMessage { Content = JsonContent.Create(FakeWebsite.Erika) });

        // Assert
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => canceled);
        Assert.Equal(FakeWebsite.Erika, await waiting);
        Assert.Single(_website.Requests);
    }

    /// <summary>
    /// Tests that the user is known after signing in without asking the website again.
    /// </summary>
    [Fact]
    public async Task SignInAsync_Should_RememberUser()
    {
        // Act
        ApiResult result = await _website.Session.SignInAsync(_credentials);
        SessionUserDto? user = await _website.Session.GetUserAsync();

        // Assert
        Assert.True(result.IsSuccess);
        Assert.Equal(FakeWebsite.Erika, user);
        Assert.Equal(["""POST /session {"email":"erika@example.com","password":"secret"}"""], _website.Requests);
        Assert.Equal([null], _changes);
    }

    /// <summary>
    /// Tests that the user learns why signing in was not possible. Wrong credentials have their own German message.
    /// </summary>
    [Theory]
    [InlineData(HttpStatusCode.Unauthorized, "E-Mail-Adresse oder Passwort ist falsch.")]
    [InlineData(HttpStatusCode.TooManyRequests, "Das waren zu viele Versuche. Bitte versuche es etwas später noch einmal.")]
    public async Task SignInAsync_Should_ReturnReason_When_Rejected(HttpStatusCode status, string expectedMessage)
    {
        // Arrange
        _website.Answer("""{ "detail": "English text of the API" }""", status);

        // Act
        ApiResult result = await _website.Session.SignInAsync(_credentials);

        // Assert
        Assert.Equal((false, expectedMessage, (int)status), (result.IsSuccess, result.ErrorMessage, result.StatusCode));
        Assert.Empty(_changes);
    }

    /// <summary>
    /// Tests that the user gets a helpful message if signing in is not possible for now.
    /// </summary>
    [Theory]
    [InlineData("offline")]
    [InlineData("timeout")]
    [InlineData("html")]
    [InlineData("502")]
    public async Task SignInAsync_Should_ReturnMessage_When_WebsiteFails(string problem)
    {
        // Arrange
        _website.Fail(problem);

        // Act
        ApiResult result = await _website.Session.SignInAsync(_credentials);

        // Assert
        Assert.False(result.IsSuccess);
        Assert.Equal("Hermes ist gerade nicht erreichbar. Bitte versuche es in ein paar Minuten noch einmal.", result.ErrorMessage);
        Assert.Empty(_changes);
    }

    /// <summary>
    /// Tests that the user is only signed out if the website says that the session has ended, not because of other problems.
    /// </summary>
    [Theory]
    [InlineData("OK", true, true)]
    [InlineData("NoContent", false, false)]
    [InlineData("ServiceUnavailable", false, true)]
    [InlineData("offline", false, true)]
    [InlineData("timeout", false, true)]
    public async Task TryRenewAsync_Should_OnlySignOut_When_SessionHasEnded(string response, bool expectedSuccess, bool expectedSignedIn)
    {
        // Arrange
        await _website.Session.GetUserAsync();
        _website.Fail(response);

        // Act
        bool success = await _website.Session.TryRenewAsync();

        // Assert
        Assert.Equal((expectedSuccess, expectedSignedIn), (success, await _website.Session.GetUserAsync() is not null));
        Assert.Equal(["GET /session", "POST /session/renew"], _website.Requests);
        Assert.Equal(expectedSignedIn ? [] : new[] { FakeWebsite.Erika }, _changes);
    }

    /// <summary>
    /// Tests signing out on this device and on all devices.
    /// </summary>
    [Theory]
    [InlineData(false, "DELETE /session")]
    [InlineData(true, "DELETE /session/all")]
    public async Task SigningOut_Should_EndSession(bool everywhere, string expectedRequest)
    {
        // Arrange
        await _website.Session.GetUserAsync();

        // Act
        bool success = await SignOutAsync(everywhere);

        // Assert
        Assert.True(success);
        Assert.Null(await _website.Session.GetUserAsync());
        Assert.Equal(["GET /session", expectedRequest], _website.Requests);
        Assert.Equal([FakeWebsite.Erika], _changes);
    }

    /// <summary>
    /// Tests that the user stays signed in if signing out fails. Only the website can delete the cookies, so the user would
    /// be signed in again after reloading the page.
    /// </summary>
    [Theory]
    [InlineData(false, "offline")]
    [InlineData(false, "timeout")]
    [InlineData(false, "502")]
    [InlineData(true, "offline")]
    [InlineData(true, "503")]
    public async Task SigningOut_Should_KeepUser_When_WebsiteFails(bool everywhere, string problem)
    {
        // Arrange
        await _website.Session.GetUserAsync();
        _website.Fail(problem);

        // Act
        bool success = await SignOutAsync(everywhere);

        // Assert
        Assert.False(success);
        Assert.Equal(FakeWebsite.Erika, await _website.Session.GetUserAsync());
        Assert.Empty(_changes);
    }

    /// <summary>
    /// Tests that the app learns if somebody signed in or out in another tab (F4). A new name of the same user is not a
    /// change, because the app would restart, and entered text would be lost.
    /// </summary>
    [Theory]
    [InlineData(null, null, true)]
    [InlineData(43, "Max", true)]
    [InlineData(42, "Erika M.", false)]
    [InlineData(42, "Erika", false)]
    public async Task CheckAsync_Should_NoticeChangesInOtherTabs(int? userId, string? name, bool expectsChange)
    {
        // Arrange
        await _website.Session.GetUserAsync();
        _website.User = userId is null ? null : new SessionUserDto(userId.Value, name);

        // Act
        await _website.Session.CheckAsync();

        // Assert
        Assert.Equal(_website.User, await _website.Session.GetUserAsync());
        Assert.Equal(["GET /session", "GET /session"], _website.Requests);
        Assert.Equal(expectsChange ? new[] { FakeWebsite.Erika } : [], _changes);
    }

    /// <summary>
    /// Tests that the user stays signed in if the check fails.
    /// </summary>
    [Theory]
    [InlineData("offline")]
    [InlineData("timeout")]
    [InlineData("html")]
    [InlineData("502")]
    public async Task CheckAsync_Should_KeepUser_When_WebsiteFails(string problem)
    {
        // Arrange
        await _website.Session.GetUserAsync();
        _website.Fail(problem);

        // Act
        await _website.Session.CheckAsync();

        // Assert
        Assert.Equal(FakeWebsite.Erika, await _website.Session.GetUserAsync());
        Assert.Empty(_changes);
    }

    /// <summary>
    /// Tests that an old answer does not sign the user out again. The website may have sent it before they signed in.
    /// </summary>
    [Fact]
    public async Task CheckAsync_Should_IgnoreAnswer_When_UserSignsInMeanwhile()
    {
        // Arrange
        TaskCompletionSource<HttpResponseMessage> oldAnswer = new();
        _website.Respond = () => oldAnswer.Task;
        Task check = _website.Session.CheckAsync();
        _website.Respond = null;
        await _website.Session.SignInAsync(_credentials);

        // Act
        oldAnswer.SetResult(new HttpResponseMessage(HttpStatusCode.NoContent));
        await check;

        // Assert
        Assert.Equal(FakeWebsite.Erika, await _website.Session.GetUserAsync());
        Assert.Equal([null], _changes);
    }

    private Task<bool> SignOutAsync(bool everywhere) =>
        everywhere ? _website.Session.TrySignOutEverywhereAsync() : _website.Session.TrySignOutAsync();
}
