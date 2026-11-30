using System.Security.Claims;
using Hermes.WebFrontend.Client.Model;
using Hermes.WebFrontend.Client.Services.Auth;
using Hermes.WebFrontend.Client.Tests.Infrastructure;
using Microsoft.AspNetCore.Components.Authorization;
using Xunit;

namespace Hermes.WebFrontend.Client.Tests.Services;

/// <summary>
/// Unit tests verifying that <see cref="HermesAuthenticationStateProvider"/> always says who is signed in according to the
/// website (F8).
/// </summary>
public sealed class HermesAuthenticationStateProviderTests
{
    /// <summary>
    /// Tests that users count as signed in, also if they have no name.
    /// </summary>
    [Theory]
    [InlineData("Erika", "Erika")]
    [InlineData(" ", null)]
    [InlineData(null, null)]
    public async Task User_Should_BeSignedIn(string? name, string? expectedName)
    {
        // Arrange
        using HermesAuthenticationStateProvider sut = new(new FakeWebsite(new SessionUserDto(42, name)).Session);

        // Act
        ClaimsPrincipal user = (await sut.GetAuthenticationStateAsync()).User;

        // Assert
        Assert.True(user.Identity?.IsAuthenticated);
        Assert.Equal(("42", expectedName), (user.FindFirst(ClaimTypes.NameIdentifier)?.Value, user.Identity?.Name));
    }

    /// <summary>
    /// Tests that nobody counts as signed in if the website says so.
    /// </summary>
    [Fact]
    public async Task Nobody_Should_BeSignedIn_When_WebsiteKnowsNoUser()
    {
        // Arrange
        using HermesAuthenticationStateProvider sut = new(new FakeWebsite().Session);

        // Act
        ClaimsPrincipal user = (await sut.GetAuthenticationStateAsync()).User;

        // Assert
        Assert.False(user.Identity?.IsAuthenticated);
    }

    /// <summary>
    /// Tests that Blazor learns immediately if the user signs in. If the session ends, the app restarts instead. Otherwise,
    /// the login page would appear twice, and text that was entered in between would be lost (F15).
    /// </summary>
    [Fact]
    public async Task Blazor_Should_OnlyBeNotified_When_UserSignsIn()
    {
        // Arrange
        FakeWebsite website = new();
        List<bool> isSignedIn = [];
        HermesAuthenticationStateProvider sut = new(website.Session);
        sut.AuthenticationStateChanged += async state => isSignedIn.Add((await state).User.Identity!.IsAuthenticated);

        // Act & Assert: sign in and out
        await website.Session.SignInAsync(new());
        await website.Session.TrySignOutAsync();
        Assert.Equal([true], isSignedIn);

        // Act & Assert: the provider no longer listens after it was disposed
        sut.Dispose();
        await website.Session.SignInAsync(new());
        Assert.Equal([true], isSignedIn);
    }
}
