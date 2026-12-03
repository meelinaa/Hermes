using System.Text;
using AngleSharp.Dom;
using Bunit;
using Hermes.WebFrontend.Client.ApiModels;
using Hermes.WebFrontend.Client.Components.UserSettings;
using Hermes.WebFrontend.Client.Services.Api;
using Hermes.WebFrontend.Client.ViewModels;
using Microsoft.Extensions.DependencyInjection;
using Moq;
using Net.Codecrete.QrCodeGenerator;
using Xunit;

namespace Hermes.WebFrontend.Client.Tests.Components.UserSettings;

/// <summary>
/// bUnit tests of two-factor sign-in in the profile (<see cref="AuthenticatorSection"/>).
/// </summary>
public sealed class AuthenticatorSectionTests : BunitContext
{
    private const string URI = "otpauth://totp/Hermes:erika%40test.de?secret=JBSWY3DPEHPK3PXPJBSWY3DPEHPK3PXP&issuer=Hermes&algorithm=SHA1&digits=6&period=30";
    private static readonly string[] Codes = [.. Enumerable.Range(0, 10).Select(index => $"AAAA-BBBB-CCCC-DDD{(char)('A' + index)}")];

    private readonly Mock<IAuthenticatorApiClient> _api = new();

    public AuthenticatorSectionTests()
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
        SetStatus(isEnabled: false, codesLeft: 0);
        Services.AddTransient(_ => new AuthenticatorSettingsViewModel(_api.Object));
    }

    /// <summary>
    /// The whole setup: the password, then the QR code and the key for typing it in, then the first code, then the
    /// recovery codes, which are only shown once and can be saved as a file.
    /// </summary>
    [Fact]
    public void Setup_Should_ShowQrCodeAndThenRecoveryCodes()
    {
        // Arrange
        _api.Setup(api => api.StartSetupAsync(42, "Secret123!", It.IsAny<CancellationToken>()))
            .ReturnsAsync(ApiResult<AuthenticatorSetupDto>.Success(new AuthenticatorSetupDto("JBSWY3DPEHPK3PXPJBSWY3DPEHPK3PXP", URI)));
        _api.Setup(api => api.EnableAsync(42, "123456", It.IsAny<CancellationToken>()))
            .ReturnsAsync(ApiResult<RecoveryCodesDto>.Success(new RecoveryCodesDto(Codes)));
        IRenderedComponent<AuthenticatorSection> section = RenderLoaded();
        Assert.Contains("Ausgeschaltet.", section.Find("[data-testid=authenticator-status]").TextContent);

        // Act & Assert: password
        Click(section, "Einrichten");
        section.Find("#authenticator-password").Input("Secret123!");
        section.Find("form").Submit();

        // Act & Assert: QR code and key
        IElement image = section.Find("img.authenticator-qr");
        string svg = QrCode.EncodeText(URI, QrCode.Ecc.Medium).ToSvgString(4);
        Assert.Equal("data:image/svg+xml;base64," + Convert.ToBase64String(Encoding.UTF8.GetBytes(svg)), image.GetAttribute("src"));
        Assert.Equal("QR-Code für deine Authenticator-App", image.GetAttribute("alt"));
        Assert.Equal("JBSW Y3DP EHPK 3PXP JBSW Y3DP EHPK 3PXP", section.Find("[data-testid=authenticator-secret]").TextContent);
        Assert.Equal(URI, section.Find(".authenticator-setup a").GetAttribute("href"));
        section.Find("#authenticator-code").Input(" 123456 ");
        section.Find("form").Submit();

        // Act & Assert: recovery codes
        Assert.Equal(Codes, section.FindAll(".authenticator-codes li").Select(item => item.TextContent));
        string file = Uri.UnescapeDataString(section.Find("a[download]").GetAttribute("href")!["data:text/plain;charset=utf-8,".Length..]);
        Assert.All(Codes, code => Assert.Contains(code + "\r\n", file));
        Assert.Empty(section.FindAll("img.authenticator-qr"));
        Click(section, "Ich habe sie gespeichert");
        Assert.Contains("Du hast noch 10 Wiederherstellungscodes", section.Find("[data-testid=authenticator-status]").TextContent);
        Assert.Empty(section.FindAll(".authenticator-codes"));
    }

    /// <summary>
    /// A wrong password or code shows the reason. A wrong code is cleared, so the next one can be typed right away.
    /// Nothing is sent without a password or a code.
    /// </summary>
    [Fact]
    public void Setup_Should_ShowErrors_AndClearWrongCode()
    {
        // Arrange
        _api.Setup(api => api.StartSetupAsync(42, "wrong", It.IsAny<CancellationToken>()))
            .ReturnsAsync(ApiResult<AuthenticatorSetupDto>.Failure("Das Passwort ist falsch.", HermesApiProblemTypeConstants.WRONG_CURRENT_PASSWORD, 400));
        _api.Setup(api => api.StartSetupAsync(42, "Secret123!", It.IsAny<CancellationToken>()))
            .ReturnsAsync(ApiResult<AuthenticatorSetupDto>.Success(new AuthenticatorSetupDto("JBSWY3DPEHPK3PXP", URI)));
        _api.Setup(api => api.EnableAsync(42, "000000", It.IsAny<CancellationToken>()))
            .ReturnsAsync(ApiResult<RecoveryCodesDto>.Failure("Der Code stimmt nicht.", HermesApiProblemTypeConstants.INVALID_TWO_FACTOR_CODE, 400));
        IRenderedComponent<AuthenticatorSection> section = RenderLoaded();
        Click(section, "Einrichten");

        // Act & Assert
        section.Find("form").Submit();
        Assert.Equal("Bitte gib dein Passwort ein.", section.Find("[role=alert]").TextContent);
        section.Find("#authenticator-password").Input("wrong");
        section.Find("form").Submit();
        Assert.Equal("Das Passwort ist falsch.", section.Find("[role=alert]").TextContent);
        section.Find("#authenticator-password").Input("Secret123!");
        section.Find("form").Submit();
        section.Find("form").Submit();
        Assert.Equal("Bitte gib den 6-stelligen Code aus deiner App ein.", section.Find("[role=alert]").TextContent);
        section.Find("#authenticator-code").Input("000000");
        section.Find("form").Submit();
        Assert.Equal("Der Code stimmt nicht.", section.Find("[role=alert]").TextContent);
        Assert.Equal(string.Empty, section.Find("#authenticator-code").GetAttribute("value"));
        _api.Verify(api => api.EnableAsync(42, It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Once);
    }

    /// <summary>
    /// Canceling the setup forgets the QR code and the key.
    /// </summary>
    [Fact]
    public void Cancel_Should_ForgetSecret()
    {
        _api.Setup(api => api.StartSetupAsync(42, "Secret123!", It.IsAny<CancellationToken>()))
            .ReturnsAsync(ApiResult<AuthenticatorSetupDto>.Success(new AuthenticatorSetupDto("JBSWY3DPEHPK3PXP", URI)));
        IRenderedComponent<AuthenticatorSection> section = RenderLoaded();
        Click(section, "Einrichten");
        section.Find("#authenticator-password").Input("Secret123!");
        section.Find("form").Submit();

        Click(section, "Abbrechen");

        Assert.Empty(section.FindAll("img, [data-testid=authenticator-secret]"));
        Assert.Contains("Ausgeschaltet.", section.Find("[data-testid=authenticator-status]").TextContent);
    }

    /// <summary>
    /// Turning it off needs the password and a code. Afterwards, the section shows that the password is enough.
    /// </summary>
    [Fact]
    public void Disable_Should_NeedPasswordAndCode()
    {
        // Arrange
        SetStatus(isEnabled: true, codesLeft: 1);
        _api.Setup(api => api.DisableAsync(42, "Secret123!", "AAAA-BBBB-CCCC-DDDD", It.IsAny<CancellationToken>()))
            .ReturnsAsync(ApiResult.Success());
        IRenderedComponent<AuthenticatorSection> section = RenderLoaded();
        Assert.Contains("Du hast noch 1 Wiederherstellungscode,", section.Find("[data-testid=authenticator-status]").TextContent);

        // Act
        Click(section, "Ausschalten");
        section.Find("#authenticator-password").Input("Secret123!");
        section.Find("form").Submit();
        string error = section.Find("[role=alert]").TextContent;
        section.Find("#authenticator-code").Input("AAAA-BBBB-CCCC-DDDD");
        section.Find("form").Submit();

        // Assert
        Assert.Equal("Bitte gib dein Passwort und einen Code aus deiner App oder einen Wiederherstellungscode ein.", error);
        Assert.Contains("Ausgeschaltet.", section.Find("[data-testid=authenticator-status]").TextContent);
        Assert.Equal("Die Zwei-Faktor-Anmeldung ist ausgeschaltet. Zum Anmelden reicht jetzt dein Passwort.", section.Find("[role=status]").TextContent);
    }

    /// <summary>
    /// New recovery codes need the password and a code, and are shown once.
    /// </summary>
    [Fact]
    public void ReplaceRecoveryCodes_Should_ShowNewCodes()
    {
        SetStatus(isEnabled: true, codesLeft: 2);
        _api.Setup(api => api.ReplaceRecoveryCodesAsync(42, "Secret123!", "123456", It.IsAny<CancellationToken>()))
            .ReturnsAsync(ApiResult<RecoveryCodesDto>.Success(new RecoveryCodesDto(Codes)));
        IRenderedComponent<AuthenticatorSection> section = RenderLoaded();

        Click(section, "Neue Wiederherstellungscodes");
        section.Find("#authenticator-password").Input("Secret123!");
        section.Find("#authenticator-code").Input("123456");
        section.Find("form").Submit();

        Assert.Equal(10, section.FindAll(".authenticator-codes li").Count);
        Assert.Equal("Deine alten Wiederherstellungscodes gelten nicht mehr.", section.Find("[role=status]").TextContent);
    }

    /// <summary>
    /// If the status cannot be loaded, the section says so and can try again.
    /// </summary>
    [Fact]
    public void LoadError_Should_OfferRetry()
    {
        _api.SetupSequence(api => api.GetStatusAsync(42, It.IsAny<CancellationToken>()))
            .ReturnsAsync(ApiResult<AuthenticatorStatusDto>.Failure("Keine Verbindung."))
            .ReturnsAsync(ApiResult<AuthenticatorStatusDto>.Success(new AuthenticatorStatusDto(false, 0)));
        IRenderedComponent<AuthenticatorSection> section = Render<AuthenticatorSection>(parameters => parameters.Add(component => component.UserId, 42));
        Assert.Contains("Keine Verbindung.", section.Markup);

        section.Find("button").Click();

        section.WaitForAssertion(() => Assert.Contains("Ausgeschaltet.", section.Find("[data-testid=authenticator-status]").TextContent));
    }

    private IRenderedComponent<AuthenticatorSection> RenderLoaded()
    {
        IRenderedComponent<AuthenticatorSection> section = Render<AuthenticatorSection>(parameters => parameters.Add(component => component.UserId, 42));
        section.WaitForElement("[data-testid=authenticator-status]");
        return section;
    }

    private void SetStatus(bool isEnabled, int codesLeft) =>
        _api.Setup(api => api.GetStatusAsync(42, It.IsAny<CancellationToken>()))
            .ReturnsAsync(ApiResult<AuthenticatorStatusDto>.Success(new AuthenticatorStatusDto(isEnabled, codesLeft)));

    private static void Click(IRenderedComponent<AuthenticatorSection> section, string text) =>
        section.FindAll("button").Single(button => button.TextContent.Trim() == text).Click();
}
