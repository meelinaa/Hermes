using System.Net;
using System.Text;
using Bunit;
using Bunit.TestDoubles;
using Hermes.WebFrontend.Client.ApiModels;
using Hermes.WebFrontend.Client.Pages;
using Hermes.WebFrontend.Client.Tests.Infrastructure;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Hermes.WebFrontend.Client.Tests.Pages;

/// <summary>
/// "Forgot password": the page that asks for the mail, and the page that sets the new password with the link from the mail.
/// </summary>
public sealed class PasswordResetPageTests : BunitContext
{
    private const string TOKEN = "AbCdEfGhIjKlMnOpQrStUvWxYz0123456789-_abcde";

    private readonly FakeWebsite _website = new();

    public PasswordResetPageTests()
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
        Services.AddHermesClientServices(new Uri("http://localhost/"));
        Services.AddSingleton(_website.Session);
        Services.ConfigureHttpClientDefaults(client => client.ConfigurePrimaryHttpMessageHandler(() => _website));
    }

    private BunitNavigationManager Navigation => (BunitNavigationManager)Services.GetRequiredService<NavigationManager>();

    [Fact]
    public void Login_Should_LinkToForgotPassword() =>
        Assert.Equal("/forgot-password", Render<Login>().Find(".hermes-auth-forgot a").GetAttribute("href"));

    /// <summary>
    /// The page says the same for every address, so nobody learns which ones have an account.
    /// </summary>
    [Fact]
    public async Task ForgotPassword_Should_ConfirmRequest()
    {
        // Arrange
        _website.Answer("", HttpStatusCode.Accepted);
        IRenderedComponent<ForgotPassword> page = Render<ForgotPassword>();
        page.Find("#forgot-email").Input(" erika@example.test ");

        // Act
        await page.Find("form").SubmitAsync();

        // Assert
        Assert.Equal(["POST /api/v1/auth/password-reset-mails {\"email\":\"erika@example.test\"}"], _website.Requests);
        Assert.Contains("Wenn es ein Konto mit erika@example.test gibt, haben wir dir einen Link geschickt.", page.Find("[role=status]").TextContent);
        Assert.Empty(page.FindAll("form"));
    }

    [Fact]
    public async Task ForgotPassword_Should_AskForAddress_When_InputIsNoAddress()
    {
        IRenderedComponent<ForgotPassword> page = Render<ForgotPassword>();
        page.Find("#forgot-email").Input("erika");

        await page.Find("form").SubmitAsync();

        Assert.Equal("Bitte gib die E-Mail-Adresse deines Kontos ein.", page.Find("[role=alert]").TextContent);
        Assert.Empty(_website.Requests);
    }

    [Fact]
    public async Task ForgotPassword_Should_ShowError_When_RequestFails()
    {
        _website.Fail("TooManyRequests");
        IRenderedComponent<ForgotPassword> page = Render<ForgotPassword>();
        page.Find("#forgot-email").Input("erika@example.test");

        await page.Find("form").SubmitAsync();

        Assert.NotEmpty(page.Find("[role=alert]").TextContent);
        Assert.NotNull(page.Find("form"));
    }

    /// <summary>
    /// The page reads the user and the secret behind "#" and removes them from the address and the history of the browser.
    /// </summary>
    [Fact]
    public async Task ResetPassword_Should_SetNewPassword_AndRemoveSecretFromAddress()
    {
        // Arrange
        Navigation.NavigateTo($"/reset-password#user=42&token={TOKEN}");
        _website.Answer("", HttpStatusCode.NoContent);
        IRenderedComponent<ResetPassword> page = Render<ResetPassword>();
        Assert.Equal("http://localhost/reset-password", Navigation.Uri);
        Assert.Equal("/reset-password", Assert.Single(Navigation.History).Uri);
        Assert.True(page.Find("button[type=submit]").HasAttribute("disabled"));

        // Act
        page.Find("#reset-password").Input("Neues_Passwort1!");
        await page.Find("form").SubmitAsync();

        // Assert
        Assert.Equal(
            [$"POST /api/v1/auth/password-resets {{\"userId\":42,\"token\":\"{TOKEN}\",\"newPassword\":\"Neues_Passwort1!\"}}"],
            _website.Requests);
        Assert.Contains("Dein neues Passwort ist gespeichert.", page.Find("[role=status]").TextContent);
        Assert.Equal("/login", page.Find("a.hermes-auth-submit--link").GetAttribute("href"));
        Assert.Empty(page.FindAll("input"));
    }

    /// <summary>
    /// Browsers do not load the page again if only the part behind "#" changes, e.g. when the link from a newer mail is
    /// opened in the same tab. The page must still use it.
    /// </summary>
    [Fact]
    public async Task ResetPassword_Should_UseNewerLink_OpenedOnTheSamePage()
    {
        // Arrange: the first link does not work any more
        Navigation.NavigateTo($"/reset-password#user=42&token={TOKEN}");
        _website.Respond = () => Task.FromResult(new HttpResponseMessage(HttpStatusCode.BadRequest)
        {
            Content = new StringContent(
                $$"""{ "type": "{{HermesApiProblemTypeConstants.PASSWORD_RESET_LINK_INVALID}}" }""",
                Encoding.UTF8,
                "application/problem+json"),
        });
        IRenderedComponent<ResetPassword> page = Render<ResetPassword>();
        page.Find(".password-toggle").Click();
        page.Find("#reset-password").Input("Neues_Passwort1!");
        await page.Find("form").SubmitAsync();
        Assert.Empty(page.FindAll("form"));

        // Act
        string newerToken = TOKEN.Replace('A', 'B');
        Navigation.NavigateTo($"/reset-password#user=42&token={newerToken}");

        // Assert: a new form without the old password and error, and without the secret in the address
        page.WaitForAssertion(() => Assert.Equal("", page.Find("#reset-password").GetAttribute("value") ?? ""));
        Assert.Equal("password", page.Find("#reset-password").GetAttribute("type"));
        Assert.Empty(page.FindAll("[role=alert]"));
        Assert.Equal("http://localhost/reset-password", Navigation.Uri);

        _website.Answer("", HttpStatusCode.NoContent);
        page.Find("#reset-password").Input("Neues_Passwort2!");
        await page.Find("form").SubmitAsync();
        Assert.EndsWith($"{{\"userId\":42,\"token\":\"{newerToken}\",\"newPassword\":\"Neues_Passwort2!\"}}", _website.Requests[^1]);
    }

    [Theory]
    [InlineData("/reset-password")]
    [InlineData("/reset-password#user=42")]
    [InlineData("/reset-password#token=abc")]
    [InlineData("/reset-password#user=x&token=abc")]
    [InlineData("/reset-password#user=0&token=abc")]
    public void ResetPassword_Should_OfferNewLink_When_LinkIsIncomplete(string address)
    {
        Navigation.NavigateTo(address);

        IRenderedComponent<ResetPassword> page = Render<ResetPassword>();

        Assert.Contains("Dieser Link ist unvollständig.", page.Find("[role=alert]").TextContent);
        Assert.Equal("/forgot-password", page.Find("a.hermes-auth-submit--link").GetAttribute("href"));
        Assert.Empty(page.FindAll("form"));
    }

    [Fact]
    public async Task ResetPassword_Should_OfferNewLink_When_LinkDoesNotWorkAnyMore()
    {
        // Arrange
        Navigation.NavigateTo($"/reset-password#user=42&token={TOKEN}");
        _website.Respond = () => Task.FromResult(new HttpResponseMessage(HttpStatusCode.BadRequest)
        {
            Content = new StringContent(
                $$"""{ "type": "{{HermesApiProblemTypeConstants.PASSWORD_RESET_LINK_INVALID}}", "detail": "English detail" }""",
                Encoding.UTF8,
                "application/problem+json"),
        });
        IRenderedComponent<ResetPassword> page = Render<ResetPassword>();
        page.Find("#reset-password").Input("Neues_Passwort1!");

        // Act
        await page.Find("form").SubmitAsync();

        // Assert
        Assert.StartsWith("Dieser Link funktioniert nicht mehr.", page.Find("[role=alert]").TextContent.Trim());
        Assert.Equal("/forgot-password", page.Find("a.hermes-auth-submit--link").GetAttribute("href"));
    }

    [Fact]
    public async Task ResetPassword_Should_KeepForm_When_ConnectionFails()
    {
        Navigation.NavigateTo($"/reset-password#user=42&token={TOKEN}");
        _website.Fail("offline");
        IRenderedComponent<ResetPassword> page = Render<ResetPassword>();
        page.Find("#reset-password").Input("Neues_Passwort1!");

        await page.Find("form").SubmitAsync();

        Assert.NotEmpty(page.Find("[role=alert]").TextContent);
        Assert.NotNull(page.Find("#reset-password"));
    }

    [Fact]
    public void ResetPassword_Should_ShowPasswordOnlyWhenRequested()
    {
        Navigation.NavigateTo($"/reset-password#user=42&token={TOKEN}");
        IRenderedComponent<ResetPassword> page = Render<ResetPassword>();
        Assert.Equal("password", page.Find("#reset-password").GetAttribute("type"));

        page.Find(".password-toggle").Click();

        Assert.Equal("text", page.Find("#reset-password").GetAttribute("type"));
    }
}
