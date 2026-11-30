using System.Text.RegularExpressions;
using FluentResults;
using Hermes.Application.DTOs.Email;
using Hermes.Application.Options.External;
using Hermes.Application.Options.Newsletter;
using Hermes.Application.Ports.Inbound;
using Hermes.Application.Services.Users;
using Hermes.Domain.Entities;
using Hermes.Domain.ValueObjects;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using Moq;
using Xunit;
using Hermes.Application.Ports.Outbound.Persistence;
using Hermes.Application.Ports.Outbound.Notifications;
using Hermes.Application.Ports.Outbound.Security;

namespace Hermes.UnitTests.Application.Services.Users;

/// <summary>
/// Contains unit tests for <see cref="VerificationDigestService"/> and its logging decorator,
/// verifying verification code generation, challenge hashing, site URL configuration fallbacks, and email rendering.
/// </summary>
public sealed class VerificationDigestServiceTests
{
    private const long MAIL_ID = 77;

    private static Mock<IUserRepository> CreateRepository(User user, VerificationMailReservation reservation)
    {
        Mock<IUserRepository> db = new();
        db.Setup(store => store.GetUserEntityByIdAsync(user.Id, It.IsAny<CancellationToken>())).ReturnsAsync(user);
        db.Setup(store => store.TryReserveVerificationMailAsync(
                user.Id, user.Email, It.IsAny<string>(), It.IsAny<DateTime>(), It.IsAny<DateTime>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(reservation);
        return db;
    }

    private static VerificationDigestService CreateSut(
        IUserRepository db,
        IEmailProvider? emailSender = null,
        IVerificationHtmlService? verificationRenderer = null,
        HermesSiteUrlsOptions? siteUrls = null,
        TimeProvider? timeProvider = null)
    {
        if (verificationRenderer is null)
        {
            Mock<IVerificationHtmlService> rendererMock = new();
            rendererMock
                .Setup(r => r.RenderVerificationAsync(It.IsAny<VerificationRenderRequest>(), It.IsAny<CancellationToken>()))
                .Returns<VerificationRenderRequest, CancellationToken>((req, _) =>
                    Task.FromResult($"<html>code={req.VerificationCode} email={req.RecipientEmail} support={req.SupportEmail} settings={req.SettingsUrl}</html>"));
            verificationRenderer = rendererMock.Object;
        }

        IOptions<HermesSiteUrlsOptions> site = Options.Create(siteUrls ?? new HermesSiteUrlsOptions
        {
            PublicBaseUrl = "https://test.example/",
            SupportEmail = Email.Parse("support@test.example"),
        });
        Mock<IVerificationCodeHasher> hasher = new();
        hasher.Setup(codeHasher => codeHasher.Hash(It.IsAny<UserId>(), It.IsAny<string>()))
            .Returns((UserId userId, string code) => $"hash of {code} for {userId.Value}");
        return new VerificationDigestService(
            db,
            emailSender ?? Mock.Of<IEmailProvider>(),
            verificationRenderer,
            site,
            hasher.Object,
            Options.Create(new NewsletterOptions()),
            timeProvider ?? TimeProvider.System,
            NullLogger<VerificationDigestService>.Instance);
    }

    /// <summary>
    /// Tests that constructor throws <see cref="ArgumentNullException"/> when dependencies are null.
    /// </summary>
    [Fact]
    public void Constructor_Should_ThrowArgumentNullException_WhenRequiredDependenciesNull()
    {
        // Arrange
        var dummyUsers = Mock.Of<IUserRepository>();
        var dummyMail = Mock.Of<IEmailProvider>();
        var dummyHtml = Mock.Of<IVerificationHtmlService>();
        var dummySite = Options.Create(new HermesSiteUrlsOptions());
        var dummyHasher = Mock.Of<IVerificationCodeHasher>();
        var dummyNewsletter = Options.Create(new NewsletterOptions());
        var dummyTime = TimeProvider.System;
        var dummyLogger = NullLogger<VerificationDigestService>.Instance;

        // Act & Assert
        Assert.Throws<ArgumentNullException>(() => new VerificationDigestService(null!, dummyMail, dummyHtml, dummySite, dummyHasher, dummyNewsletter, dummyTime, dummyLogger));
        Assert.Throws<ArgumentNullException>(() => new VerificationDigestService(dummyUsers, null!, dummyHtml, dummySite, dummyHasher, dummyNewsletter, dummyTime, dummyLogger));
        Assert.Throws<ArgumentNullException>(() => new VerificationDigestService(dummyUsers, dummyMail, null!, dummySite, dummyHasher, dummyNewsletter, dummyTime, dummyLogger));
        Assert.Throws<ArgumentNullException>(() => new VerificationDigestService(dummyUsers, dummyMail, dummyHtml, null!, dummyHasher, dummyNewsletter, dummyTime, dummyLogger));
        Assert.Throws<ArgumentNullException>(() => new VerificationDigestService(dummyUsers, dummyMail, dummyHtml, dummySite, null!, dummyNewsletter, dummyTime, dummyLogger));
    }

    /// <summary>
    /// Tests that <see cref="VerificationDigestService.SendAsync"/> fails when passed a non-positive user ID.
    /// </summary>
    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public async Task SendAsync_Should_Fail_WhenUserIdNotPositive(int invalidId)
    {
        // Arrange
        var sut = CreateSut(Mock.Of<IUserRepository>());

        // Act
        var result = await sut.SendAsync(new UserId(invalidId));

        // Assert
        Assert.True(result.IsFailed);
        Assert.Contains("User ID must be positive", result.Errors[0].Message);
    }

    /// <summary>
    /// Tests that <see cref="VerificationDigestService.SendAsync"/> returns Ok(false) when the user record does not exist.
    /// </summary>
    [Fact]
    public async Task SendAsync_Should_ReturnFalse_WhenUserMissing()
    {
        // Arrange
        Mock<IUserRepository> db = new();
        db.Setup(dataStore => dataStore.GetUserEntityByIdAsync(new UserId(3), It.IsAny<CancellationToken>())).ReturnsAsync((User?)null);
        Mock<IEmailProvider> mail = new();
        var sut = CreateSut(db.Object, mail.Object);

        // Act
        var result = await sut.SendAsync(new UserId(3));

        // Assert
        Assert.True(result.IsSuccess);
        Assert.False(result.Value);
        mail.Verify(emailSender => emailSender.SendAsync(It.IsAny<EmailMessageDto>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    /// <summary>
    /// Tests that <see cref="VerificationDigestService.SendAsync"/> returns Ok(false) when the user has an empty email address.
    /// </summary>
    [Fact]
    public async Task SendAsync_Should_ReturnFalse_WhenUserEmailIsBlank()
    {
        // Arrange
        User userWithEmptyEmail = new() { Id = new UserId(4), Name = "NoEmail" };
        Mock<IUserRepository> db = new();
        db.Setup(dataStore => dataStore.GetUserEntityByIdAsync(new UserId(4), It.IsAny<CancellationToken>())).ReturnsAsync(userWithEmptyEmail);
        Mock<IEmailProvider> mail = new();
        var sut = CreateSut(db.Object, mail.Object);

        // Act
        var result = await sut.SendAsync(new UserId(4));

        // Assert
        Assert.True(result.IsSuccess);
        Assert.False(result.Value);
        mail.Verify(emailSender => emailSender.SendAsync(It.IsAny<EmailMessageDto>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    /// <summary>
    /// Tests that no code is sent if the address has been verified since the job was queued (L21).
    /// </summary>
    [Fact]
    public async Task SendAsync_Should_ReturnFalse_When_EmailIsAlreadyVerified()
    {
        // Arrange
        User user = new() { Id = new UserId(5), Name = "Pat", Email = Email.Parse("pat@test.dev"), IsEmailVerified = true };
        Mock<IUserRepository> db = CreateRepository(user, VerificationMailReservation.Reserved(MAIL_ID));
        Mock<IEmailProvider> mail = new();

        // Act
        Result<bool> result = await CreateSut(db.Object, mail.Object).SendAsync(user.Id);

        // Assert
        Assert.False(result.Value);
        mail.VerifyNoOtherCalls();
        db.Verify(store => store.TryReserveVerificationMailAsync(
            It.IsAny<UserId>(), It.IsAny<Email>(), It.IsAny<string>(), It.IsAny<DateTime>(), It.IsAny<DateTime>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    /// <summary>
    /// Tests that <see cref="VerificationDigestService.SendAsync"/> generates a 6-digit challenge,
    /// persists its hash in the database, and sends the verification email.
    /// </summary>
    [Fact]
    public async Task SendAsync_Should_PersistChallenge_AndSendMail_WhenUserValid()
    {
        // Arrange
        User user = new() { Id = new UserId(10), Name = "Pat", Email = Email.Parse("pat@test.dev") };
        DateTimeOffset now = new(2026, 12, 1, 12, 0, 0, TimeSpan.Zero);
        Mock<IUserRepository> db = new();
        db.Setup(dataStore => dataStore.GetUserEntityByIdAsync(new UserId(10), It.IsAny<CancellationToken>())).ReturnsAsync(user);
        string? capturedCode = null;
        db.Setup(dataStore => dataStore.TryReserveVerificationMailAsync(
                new UserId(10), user.Email, It.IsAny<string>(), now.UtcDateTime.AddMinutes(15), now.UtcDateTime, It.IsAny<CancellationToken>()))
            .Callback<UserId, Email, string, DateTime, DateTime, CancellationToken>((_, _, code, _, _, _) => capturedCode = code)
            .ReturnsAsync(VerificationMailReservation.Reserved(MAIL_ID));

        string? sentCode = null;
        Mock<IEmailProvider> mail = new();
        mail.Setup(emailSender => emailSender.SendAsync(It.IsAny<EmailMessageDto>(), It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask)
            .Callback<EmailMessageDto, CancellationToken>((msg, _) =>
            {
                sentCode = Regex.Match(msg.Body, "code=([0-9]{6}) ").Groups[1].Value;
                Assert.Equal("Hermes — Konto-Verifizierung", msg.Subject);
                Assert.Contains("pat@test.dev", msg.Body, StringComparison.OrdinalIgnoreCase);
                Assert.Equal("Pat", msg.To.DisplayName);
            });

        var sut = CreateSut(db.Object, mail.Object, timeProvider: new FakeTimeProvider(now));

        // Act
        var result = await sut.SendAsync(new UserId(10));

        // Assert
        Assert.True(result.IsSuccess);
        Assert.True(result.Value);
        Assert.Matches("^[0-9]{6}$", sentCode);
        Assert.Equal($"hash of {sentCode} for 10", capturedCode);
        mail.Verify(emailSender => emailSender.SendAsync(It.IsAny<EmailMessageDto>(), It.IsAny<CancellationToken>()), Times.Once);
        db.Verify(store => store.ReleaseVerificationMailAsync(It.IsAny<long>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    /// <summary>
    /// Tests that no mail is sent if the address changed in parallel (M4) or too many mails were sent recently (M22).
    /// </summary>
    [Theory]
    [InlineData(VerificationMailReservationStatus.AddressChanged)]
    [InlineData(VerificationMailReservationStatus.LimitReached)]
    public async Task SendAsync_Should_NotSendMail_When_NothingWasReserved(VerificationMailReservationStatus status)
    {
        // Arrange
        User user = new() { Id = new UserId(12), Name = "Pat", Email = Email.Parse("old@test.dev") };
        Mock<IUserRepository> db = CreateRepository(user, status == VerificationMailReservationStatus.LimitReached
            ? VerificationMailReservation.LimitReached(TimeSpan.FromSeconds(30))
            : VerificationMailReservation.AddressChanged());
        Mock<IEmailProvider> mail = new();
        VerificationDigestService sut = CreateSut(db.Object, mail.Object);

        // Act
        Result<bool> result = await sut.SendAsync(new UserId(12));

        // Assert
        Assert.True(result.IsSuccess);
        Assert.False(result.Value);
        mail.Verify(sender => sender.SendAsync(It.IsAny<EmailMessageDto>(), It.IsAny<CancellationToken>()), Times.Never);
        db.Verify(store => store.ReleaseVerificationMailAsync(It.IsAny<long>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    /// <summary>
    /// Tests that a failed mail does not count towards the limit (M22) and the error still reaches Hangfire, so the retry
    /// is not blocked. The release must not use the job's token, because it may already be canceled.
    /// </summary>
    [Fact]
    public async Task SendAsync_Should_ReleaseMailAndRethrow_When_SendingFails()
    {
        // Arrange
        using CancellationTokenSource cts = new();
        User user = new() { Id = new UserId(13), Name = "Pat", Email = Email.Parse("pat@test.dev") };
        Mock<IUserRepository> db = CreateRepository(user, VerificationMailReservation.Reserved(MAIL_ID));
        Mock<IEmailProvider> mail = new();
        mail.Setup(sender => sender.SendAsync(It.IsAny<EmailMessageDto>(), It.IsAny<CancellationToken>()))
            .Callback(cts.Cancel)
            .ThrowsAsync(new InvalidOperationException("SMTP down"));
        VerificationDigestService sut = CreateSut(db.Object, mail.Object);

        // Act & Assert
        InvalidOperationException error = await Assert.ThrowsAsync<InvalidOperationException>(() => sut.SendAsync(user.Id, cts.Token));
        Assert.Equal("SMTP down", error.Message);
        db.Verify(store => store.ReleaseVerificationMailAsync(MAIL_ID, CancellationToken.None), Times.Once);
    }

    /// <summary>
    /// Tests that a mail that cannot be rendered does not count towards the limit either (M22).
    /// </summary>
    [Fact]
    public async Task SendAsync_Should_ReleaseMail_When_RenderingFails()
    {
        // Arrange
        User user = new() { Id = new UserId(14), Name = "Pat", Email = Email.Parse("pat@test.dev") };
        Mock<IUserRepository> db = CreateRepository(user, VerificationMailReservation.Reserved(MAIL_ID));
        Mock<IVerificationHtmlService> renderer = new();
        renderer.Setup(r => r.RenderVerificationAsync(It.IsAny<VerificationRenderRequest>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException("template missing"));
        VerificationDigestService sut = CreateSut(db.Object, verificationRenderer: renderer.Object);

        // Act & Assert
        await Assert.ThrowsAsync<InvalidOperationException>(() => sut.SendAsync(user.Id));
        db.Verify(store => store.ReleaseVerificationMailAsync(MAIL_ID, CancellationToken.None), Times.Once);
    }

    /// <summary>
    /// Tests that each code has six digits, because the API always compares six. About one in ten codes starts with a zero, so
    /// 200 codes are enough to notice if they were missing.
    /// </summary>
    [Fact]
    public async Task SendAsync_Should_AlwaysUseSixDigits()
    {
        // Arrange
        User user = new() { Id = new UserId(16), Name = "Pat", Email = Email.Parse("pat@test.dev") };
        List<string> codes = [];
        Mock<IVerificationHtmlService> renderer = new();
        renderer.Setup(service => service.RenderVerificationAsync(It.IsAny<VerificationRenderRequest>(), It.IsAny<CancellationToken>()))
            .Callback((VerificationRenderRequest request, CancellationToken _) => codes.Add(request.VerificationCode))
            .ReturnsAsync("<html>");
        VerificationDigestService sut = CreateSut(
            CreateRepository(user, VerificationMailReservation.Reserved(MAIL_ID)).Object, verificationRenderer: renderer.Object);

        // Act
        for (int i = 0; i < 200; i++)
            await sut.SendAsync(user.Id);

        // Assert
        Assert.Equal(200, codes.Count);
        Assert.All(codes, code => Assert.Matches("^[0-9]{6}$", code));
    }

    /// <summary>
    /// Tests that the mail has the date in German time (L33), not in UTC. There is no display name if the user name is empty.
    /// </summary>
    [Fact]
    public async Task SendAsync_Should_UseLocalDate_AndNoEmptyDisplayName()
    {
        // Arrange
        User user = new() { Id = new UserId(15), Name = "", Email = Email.Parse("no-name@test.dev") };
        Mock<IUserRepository> db = CreateRepository(user, VerificationMailReservation.Reserved(MAIL_ID));

        VerificationRenderRequest? capturedRequest = null;
        Mock<IVerificationHtmlService> renderer = new();
        renderer.Setup(r => r.RenderVerificationAsync(It.IsAny<VerificationRenderRequest>(), It.IsAny<CancellationToken>()))
            .Callback<VerificationRenderRequest, CancellationToken>((req, _) => capturedRequest = req)
            .ReturnsAsync("<html>rendered</html>");

        EmailMessageDto? capturedEmail = null;
        Mock<IEmailProvider> mail = new();
        mail.Setup(m => m.SendAsync(It.IsAny<EmailMessageDto>(), It.IsAny<CancellationToken>()))
            .Callback<EmailMessageDto, CancellationToken>((m, _) => capturedEmail = m)
            .Returns(Task.CompletedTask);

        FakeTimeProvider timeProvider = new(new DateTimeOffset(2026, 11, 29, 23, 30, 0, TimeSpan.Zero));
        var sut = CreateSut(db.Object, mail.Object, renderer.Object, timeProvider: timeProvider);

        // Act
        var result = await sut.SendAsync(new UserId(15));

        // Assert
        Assert.True(result.IsSuccess);
        Assert.True(result.Value);
        Assert.NotNull(capturedRequest);
        Assert.Equal(new DateTime(2026, 11, 30, 0, 30, 0), capturedRequest!.LocalTime);
        Assert.Equal("https://test.example/user-settings", capturedRequest.SettingsUrl);
        Assert.NotNull(capturedEmail);
        Assert.Null(capturedEmail!.To.DisplayName);
    }
}

/// <summary>
/// Contains unit tests for <see cref="VerificationDigestLoggingDecorator"/>, verifying logging and error passthrough.
/// </summary>
public sealed class VerificationDigestLoggingDecoratorTests
{
    public static TheoryData<Result<bool>> Results => [Result.Ok(true), Result.Ok(false), Result.Fail("SMTP down")];

    /// <summary>
    /// Tests that all results are returned unchanged, and not only logged.
    /// </summary>
    [Theory]
    [MemberData(nameof(Results), DisableDiscoveryEnumeration = true)]
    public async Task SendAsync_Should_ReturnResult(Result<bool> expected)
    {
        // Arrange
        Mock<IVerificationDigestService> inner = new();
        inner.Setup(service => service.SendAsync(It.IsAny<UserId>(), It.IsAny<CancellationToken>())).ReturnsAsync(expected);
        VerificationDigestLoggingDecorator sut = new(inner.Object, Mock.Of<ILogger<VerificationDigestLoggingDecorator>>());

        // Act & Assert
        Assert.Same(expected, await sut.SendAsync(new UserId(1)));
    }

    /// <summary>
    /// Tests that unhandled exceptions from the inner service are logged and rethrown.
    /// </summary>
    [Fact]
    public async Task SendAsync_Should_LogAndThrow_WhenInnerThrows()
    {
        // Arrange
        Mock<IVerificationDigestService> inner = new();
        inner.Setup(i => i.SendAsync(It.IsAny<UserId>(), It.IsAny<CancellationToken>())).ThrowsAsync(new InvalidOperationException("SMTP down"));
        var sut = new VerificationDigestLoggingDecorator(inner.Object, Mock.Of<ILogger<VerificationDigestLoggingDecorator>>());

        // Act & Assert
        await Assert.ThrowsAsync<InvalidOperationException>(() => sut.SendAsync(new UserId(1)));
    }

    /// <summary>
    /// Tests that Hangfire notices a canceled job, so it runs again after the worker has restarted.
    /// </summary>
    [Fact]
    public async Task SendAsync_Should_Rethrow_When_Canceled()
    {
        Mock<IVerificationDigestService> inner = new();
        inner.Setup(service => service.SendAsync(It.IsAny<UserId>(), It.IsAny<CancellationToken>())).ThrowsAsync(new OperationCanceledException());
        VerificationDigestLoggingDecorator sut = new(inner.Object, Mock.Of<ILogger<VerificationDigestLoggingDecorator>>());

        await Assert.ThrowsAsync<OperationCanceledException>(() => sut.SendAsync(new UserId(1)));
    }
}
