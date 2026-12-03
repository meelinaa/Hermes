using Hermes.UnitTests.TestHelpers;
using System.Text.RegularExpressions;
using FluentResults;
using Hermes.Application.DTOs.Email;
using Hermes.Application.Observability;
using Hermes.Application.Options.External;
using Hermes.Application.Options.Newsletter;
using Hermes.Application.Ports.Outbound.Notifications;
using Hermes.Application.Ports.Outbound.Persistence;
using Hermes.Application.Ports.Outbound.Security;
using Hermes.Application.Services.Users;
using Hermes.Domain.Entities;
using Hermes.Domain.ValueObjects;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using Moq;
using Xunit;

namespace Hermes.UnitTests.Application.Services.Users;

/// <summary>
/// The worker part of "forgot password" (<see cref="PasswordResetDigestService"/>).
/// </summary>
public sealed partial class PasswordResetDigestServiceTests
{
    private static readonly DateTime Now = new(2026, 12, 3, 12, 0, 0, DateTimeKind.Utc);
    private static readonly User Erika = new() { Id = new UserId(42), Email = Email.Parse("erika@example.test"), Name = "Erika" };

    private readonly Mock<IUserPorts> _users = new();
    private readonly Mock<IEmailProvider> _mails = new();
    private PasswordResetRenderRequest? _rendered;
    private string? _storedHash;
    private DateTime? _storedExpiry;

    public PasswordResetDigestServiceTests()
    {
        _users.Setup(u => u.GetUserEntityByIdAsync(Erika.Id, It.IsAny<CancellationToken>())).ReturnsAsync(Erika);
        SetReservation(VerificationMailReservation.Reserved(7));
    }

    /// <summary>
    /// The link contains the user and a new secret of 43 characters behind "#". Only its hash is stored, it works for 60
    /// minutes, and the mail has no name.
    /// </summary>
    [Fact]
    public async Task SendAsync_Should_SendLinkWithNewSecret()
    {
        // Act
        Result<bool> result = await CreateSut().SendAsync(Erika.Id);

        // Assert
        Assert.True(result.Value);
        System.Text.RegularExpressions.Match link = ResetLink().Match(_rendered!.ResetUrl);
        Assert.True(link.Success, _rendered.ResetUrl);
        Assert.Equal(("42", 43), (link.Groups["user"].Value, link.Groups["token"].Value.Length));
        Assert.Equal($"hash of {link.Groups["token"].Value} for 42", _storedHash);
        Assert.Equal(Now.AddMinutes(60), _storedExpiry);
        Assert.Equal((60, "erika@example.test", "support@example.test"), (_rendered.ValidMinutes, _rendered.RecipientEmail, _rendered.SupportEmail));
        _mails.Verify(m => m.SendAsync(
            It.Is<EmailMessageDto>(mail => mail.Subject == "Hermes — Neues Passwort" && mail.To.Address == "erika@example.test" && mail.To.DisplayName == null),
            It.IsAny<CancellationToken>()), Times.Once);
    }

    /// <summary>
    /// The date in the mail is in the time zone of the user: 12:00 UTC is 07:00 in New York.
    /// </summary>
    [Fact]
    public async Task SendAsync_Should_UseTimeZoneOfUser()
    {
        // Arrange
        User user = new() { Id = Erika.Id, Email = Erika.Email, Name = Erika.Name };
        user.ChangeTimeZone("America/New_York");
        _users.Setup(u => u.GetUserEntityByIdAsync(user.Id, It.IsAny<CancellationToken>())).ReturnsAsync(user);

        // Act
        await CreateSut().SendAsync(user.Id);

        // Assert
        Assert.Equal(new DateTime(2026, 12, 3, 7, 0, 0), _rendered!.LocalTime);
    }

    [Fact]
    public async Task SendAsync_Should_CreateNewSecretEachTime()
    {
        PasswordResetDigestService sut = CreateSut();

        await sut.SendAsync(Erika.Id);
        string first = _rendered!.ResetUrl;
        await sut.SendAsync(Erika.Id);

        Assert.NotEqual(first, _rendered.ResetUrl);
    }

    [Fact]
    public async Task SendAsync_Should_SendNothing_When_LimitIsReached()
    {
        SetReservation(VerificationMailReservation.LimitReached(TimeSpan.FromSeconds(30)));

        Result<bool> result = await CreateSut().SendAsync(Erika.Id);

        Assert.False(result.Value);
        _mails.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task SendAsync_Should_SendNothing_When_AddressChanged()
    {
        SetReservation(VerificationMailReservation.AddressChanged());

        Result<bool> result = await CreateSut().SendAsync(Erika.Id);

        Assert.False(result.Value);
        _mails.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task SendAsync_Should_SendNothing_When_AccountIsGone()
    {
        Result<bool> result = await CreateSut().SendAsync(new UserId(9));

        Assert.False(result.Value);
        _mails.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task SendAsync_Should_Fail_When_UserIdIsInvalid()
    {
        Result<bool> result = await CreateSut().SendAsync(new UserId(0));

        Assert.True(result.IsFailed);
    }

    /// <summary>
    /// A mail that could not be sent must not count towards the limit. Otherwise the retry of the job would be blocked.
    /// </summary>
    [Fact]
    public async Task SendAsync_Should_ReleaseRecord_When_MailFails()
    {
        _mails.Setup(m => m.SendAsync(It.IsAny<EmailMessageDto>(), It.IsAny<CancellationToken>())).ThrowsAsync(new IOException("smtp down"));

        await Assert.ThrowsAsync<IOException>(() => CreateSut().SendAsync(Erika.Id));

        _users.Verify(u => u.ReleaseVerificationMailAsync(7, CancellationToken.None), Times.Once);
    }

    /// <summary>
    /// Each mail is counted for the dashboard and the alerts, with its result. A changed address is not counted, because
    /// the change sends its own mail.
    /// </summary>
    [Theory]
    [InlineData("sent", "1 kind=password_reset,result=sent")]
    [InlineData("limit", "1 kind=password_reset,result=limited")]
    [InlineData("failure", "1 kind=password_reset,result=failed")]
    [InlineData("address changed", null)]
    public async Task SendAsync_Should_CountMail(string situation, string? expected)
    {
        // Arrange
        using MetricRecorder recorder = new();
        if (situation == "limit")
            SetReservation(VerificationMailReservation.LimitReached(TimeSpan.FromSeconds(30)));
        else if (situation == "address changed")
            SetReservation(VerificationMailReservation.AddressChanged());
        else if (situation == "failure")
            _mails.Setup(m => m.SendAsync(It.IsAny<EmailMessageDto>(), It.IsAny<CancellationToken>())).ThrowsAsync(new IOException("smtp down"));

        // Act
        Task send = CreateSut(recorder.Metrics).SendAsync(Erika.Id);
        if (situation == "failure")
            await Assert.ThrowsAsync<IOException>(() => send);
        else
            await send;

        // Assert
        Assert.Equal(expected is null ? [] : [expected], recorder.Get("hermes.mails"));
    }

    [Theory]
    [InlineData("https://hermes.example", "https://hermes.example/reset-password#user=42&token=abc")]
    [InlineData("https://hermes.example/", "https://hermes.example/reset-password#user=42&token=abc")]
    public void BuildResetUrl_Should_PutSecretBehindHash(string baseUrl, string expected) =>
        Assert.Equal(expected, PasswordResetDigestService.BuildResetUrl(baseUrl, new UserId(42), "abc"));

    private PasswordResetDigestService CreateSut(HermesMetrics? metrics = null)
    {
        Mock<IPasswordResetRenderer> renderer = new();
        renderer.Setup(r => r.Render(It.IsAny<PasswordResetRenderRequest>()))
            .Returns((PasswordResetRenderRequest request) =>
            {
                _rendered = request;
                return new EmailBodyDto("<html></html>", "text");
            });
        Mock<IPasswordResetTokenHasher> hasher = new();
        hasher.Setup(h => h.Hash(It.IsAny<UserId>(), It.IsAny<string>())).Returns((UserId user, string token) => $"hash of {token} for {user.Value}");
        return new PasswordResetDigestService(
            _users.Object,
            _users.Object,
            _mails.Object,
            renderer.Object,
            Options.Create(new HermesSiteUrlsOptions { PublicBaseUrl = "https://hermes.example/", SupportEmail = Email.Parse("support@example.test") }),
            hasher.Object,
            Options.Create(new NewsletterOptions()),
            new FakeTimeProvider(Now),
            NullLogger<PasswordResetDigestService>.Instance,
            metrics);
    }

    private void SetReservation(VerificationMailReservation reservation) =>
        _users.Setup(u => u.TryReservePasswordResetMailAsync(Erika.Id, Erika.Email, It.IsAny<string>(), It.IsAny<DateTime>(), Now, It.IsAny<CancellationToken>()))
            .Callback((UserId _, Email _, string hash, DateTime expires, DateTime _, CancellationToken _) =>
            {
                _storedHash = hash;
                _storedExpiry = expires;
            })
            .ReturnsAsync(reservation);

    [GeneratedRegex("^https://hermes\\.example/reset-password#user=(?<user>[0-9]+)&token=(?<token>[A-Za-z0-9_-]+)$")]
    private static partial Regex ResetLink();
}
