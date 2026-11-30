using FluentResults;
using Hermes.Application.Errors;
using Hermes.Application.Services.Users;
using Hermes.Domain.Entities;
using Hermes.Domain.ValueObjects;
using Microsoft.Extensions.Time.Testing;
using Moq;
using Xunit;
using Hermes.Application.Ports.Outbound.Persistence;
using Hermes.Application.Ports.Outbound.Messaging;
using Hermes.Application.Ports.Outbound.Security;

namespace Hermes.UnitTests.Application.Services.Users;

/// <summary>
/// Contains unit tests for <see cref="UserVerificationService"/>,
/// testing two-factor challenge dispatching, numeric OTP validation boundaries,
/// and verification comparisons with FluentResults.
/// </summary>
public sealed class UserVerificationServiceTests
{
    /// <summary>Repository mock that grants verification attempts unless a test overrides it.</summary>
    private static Mock<IUserRepository> CreateRepositoryMock()
    {
        Mock<IUserRepository> db = new();
        db.Setup(store => store.TryConsumeVerificationAttemptAsync(It.IsAny<UserId>(), It.IsAny<int>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(true);
        return db;
    }

    private static UserVerificationService CreateService(
        IUserRepository db,
        IVerificationMailJobService? trigger = null,
        TimeProvider? timeProvider = null)
    {
        Mock<IVerificationCodeHasher> hasher = new();
        hasher.Setup(codeHasher => codeHasher.Hash(It.IsAny<UserId>(), It.IsAny<string>()))
            .Returns((UserId userId, string code) => Hash(userId.Value, code));
        return new(db, db, trigger ?? Mock.Of<IVerificationMailJobService>(), hasher.Object, timeProvider ?? TimeProvider.System);
    }

    /// <summary>Shows which user and code a hash is for.</summary>
    private static string Hash(int userId, string code) => $"hash of {code} for {userId}";

    /// <summary>
    /// Tests that <see cref="UserVerificationService.SendVerificationMailAsync"/> enqueues a background job
    /// to send a verification email when the user exists for the given normalized address.
    /// </summary>
    [Fact]
    public async Task SendVerificationMailAsync_Should_EnqueueJob_WhenUserExists()
    {
        // Arrange
        Mock<IUserRepository> db = CreateRepositoryMock();
        db.Setup(dataStore => dataStore.GetUserEntityForAuthenticationByEmailAsync("u@test.dev", It.IsAny<CancellationToken>()))
            .ReturnsAsync(new User { Id = new UserId(42), Email = Email.Parse("u@test.dev") });

        Mock<IVerificationMailJobService> trigger = new();
        trigger.Setup(jobTrigger => jobTrigger.EnqueueSendVerificationMail(new UserId(42))).Returns("job-1");

        UserVerificationService sut = CreateService(db.Object, trigger.Object);

        // Act
        Result result = await sut.SendVerificationMailAsync("  U@Test.dev ", CancellationToken.None);

        // Assert
        Assert.True(result.IsSuccess);
        trigger.Verify(jobTrigger => jobTrigger.EnqueueSendVerificationMail(new UserId(42)), Times.Once);
    }

    /// <summary>
    /// Tests that no code is sent if the address is already verified (L21).
    /// </summary>
    [Fact]
    public async Task SendVerificationMailAsync_Should_Fail_When_EmailIsAlreadyVerified()
    {
        // Arrange
        Mock<IUserRepository> db = CreateRepositoryMock();
        db.Setup(store => store.GetUserEntityForAuthenticationByEmailAsync("u@test.dev", It.IsAny<CancellationToken>()))
            .ReturnsAsync(new User { Id = new UserId(42), Email = Email.Parse("u@test.dev"), IsEmailVerified = true });
        Mock<IVerificationMailJobService> trigger = new();

        // Act
        Result result = await CreateService(db.Object, trigger.Object).SendVerificationMailAsync("u@test.dev", CancellationToken.None);

        // Assert
        Assert.IsType<EmailAlreadyVerifiedError>(Assert.Single(result.Errors));
        trigger.VerifyNoOtherCalls();
    }

    /// <summary>
    /// Tests that the user is told how long to wait if too many mails were sent recently (M22), and no job is queued.
    /// </summary>
    [Fact]
    public async Task SendVerificationMailAsync_Should_ReturnWaitTime_When_TooManyMailsWereSent()
    {
        // Arrange
        DateTimeOffset now = new(2026, 12, 1, 12, 0, 0, TimeSpan.Zero);
        Email email = Email.Parse("u@test.dev");
        Mock<IUserRepository> db = CreateRepositoryMock();
        db.Setup(store => store.GetUserEntityForAuthenticationByEmailAsync("u@test.dev", It.IsAny<CancellationToken>()))
            .ReturnsAsync(new User { Id = new UserId(42), Email = email });
        db.Setup(store => store.GetVerificationMailWaitTimeAsync(new UserId(42), email, now.UtcDateTime, It.IsAny<CancellationToken>()))
            .ReturnsAsync(TimeSpan.FromSeconds(42));
        Mock<IVerificationMailJobService> trigger = new();
        UserVerificationService sut = CreateService(db.Object, trigger.Object, timeProvider: new FakeTimeProvider(now));

        // Act
        Result result = await sut.SendVerificationMailAsync("u@test.dev", CancellationToken.None);

        // Assert
        VerificationMailLimitReachedError error = Assert.IsType<VerificationMailLimitReachedError>(Assert.Single(result.Errors));
        Assert.Equal(TimeSpan.FromSeconds(42), error.RetryAfter);
        trigger.Verify(jobTrigger => jobTrigger.EnqueueSendVerificationMail(It.IsAny<UserId>()), Times.Never);
    }

    /// <summary>
    /// Tests that <see cref="UserVerificationService.SendVerificationMailAsync"/> returns a <see cref="UserNotFoundError"/>
    /// when the requested email address is not registered in the system.
    /// </summary>
    [Fact]
    public async Task SendVerificationMailAsync_Should_ReturnUserNotFound_WhenEmailUnknown()
    {
        // Arrange
        Mock<IUserRepository> db = CreateRepositoryMock();
        db.Setup(dataStore => dataStore.GetUserEntityForAuthenticationByEmailAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((User?)null);

        UserVerificationService sut = CreateService(db.Object);

        // Act
        Result result = await sut.SendVerificationMailAsync("ghost@test.dev", CancellationToken.None);

        // Assert
        Assert.True(result.IsFailed);
        Assert.IsType<UserNotFoundError>(result.Errors.First());
    }

    /// <summary>
    /// Tests that <see cref="UserVerificationService.SendVerificationMailAsync"/> returns a <see cref="ValidationError"/>
    /// when the provided email string is null, empty, or whitespace.
    /// </summary>
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public async Task SendVerificationMailAsync_Should_RejectBlankEmail(string? blankEmail)
    {
        // Arrange
        UserVerificationService sut = CreateService(Mock.Of<IUserRepository>());

        // Act
        Result result = await sut.SendVerificationMailAsync(blankEmail!, CancellationToken.None);

        // Assert
        Assert.True(result.IsFailed);
        Assert.IsType<ValidationError>(result.Errors.First());
    }

    /// <summary>
    /// Tests that <see cref="UserVerificationService.CheckVerificationCodeAsync"/> rejects codes outside the 6-digit boundary [0, 999999].
    /// </summary>
    [Theory]
    [InlineData(-1)]
    [InlineData(1_000_000)]
    [InlineData(1_234_567)]
    public async Task CheckVerificationCodeAsync_Should_RejectInvalidCode(int invalidCode)
    {
        // Arrange
        UserVerificationService sut = CreateService(Mock.Of<IUserRepository>());

        // Act
        Result result = await sut.CheckVerificationCodeAsync(new UserId(1), invalidCode);

        // Assert
        Assert.True(result.IsFailed);
        Assert.IsType<ValidationError>(result.Errors.First());
    }

    /// <summary>
    /// Tests that <see cref="UserVerificationService.CheckVerificationCodeAsync"/> rejects non-positive user identifiers.
    /// </summary>
    [Theory]
    [InlineData(0)]
    [InlineData(-3)]
    public async Task CheckVerificationCodeAsync_Should_RejectInvalidUserId(int invalidUserId)
    {
        // Arrange
        UserVerificationService sut = CreateService(Mock.Of<IUserRepository>());

        // Act
        Result result = await sut.CheckVerificationCodeAsync(new UserId(invalidUserId), 123456);

        // Assert
        Assert.True(result.IsFailed);
        Assert.IsType<ValidationError>(result.Errors.First());
    }

    /// <summary>
    /// Tests that <see cref="UserVerificationService.CheckVerificationCodeAsync"/> returns <see cref="UserNotFoundError"/>
    /// when the user record does not exist in the database.
    /// </summary>
    [Fact]
    public async Task CheckVerificationCodeAsync_Should_ReturnUserNotFound_WhenUserMissing()
    {
        // Arrange
        Mock<IUserRepository> db = CreateRepositoryMock();
        db.Setup(dataStore => dataStore.GetUserEntityForAuthenticationByIdAsync(new UserId(5), It.IsAny<CancellationToken>()))
            .ReturnsAsync((User?)null);

        UserVerificationService sut = CreateService(db.Object);

        // Act
        Result result = await sut.CheckVerificationCodeAsync(new UserId(5), 123456);

        // Assert
        Assert.True(result.IsFailed);
        Assert.IsType<UserNotFoundError>(result.Errors.First());
    }

    /// <summary>
    /// Tests that <see cref="UserVerificationService.CheckVerificationCodeAsync"/> returns <see cref="VerificationCodeMismatchError"/>
    /// when the user has no active challenge code or expiration timestamp stored.
    /// </summary>
    [Theory]
    [InlineData(null, null)]
    [InlineData("123456", null)]
    [InlineData(null, "2026-08-16T12:00:00Z")]
    [InlineData("   ", "2026-08-16T12:00:00Z")]
    public async Task CheckVerificationCodeAsync_Should_ReturnVerificationCodeMismatch_WhenNoChallengeStored(string? code, string? expiryIso)
    {
        // Arrange
        DateTime? expiry = expiryIso != null ? DateTime.Parse(expiryIso) : null;
        Mock<IUserRepository> db = CreateRepositoryMock();
        db.Setup(dataStore => dataStore.GetUserEntityForAuthenticationByIdAsync(new UserId(1), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new User { Id = new UserId(1), TwoFactorCode = code, TwoFactorExpiry = expiry });

        UserVerificationService sut = CreateService(db.Object);

        // Act
        Result result = await sut.CheckVerificationCodeAsync(new UserId(1), 123456);

        // Assert
        Assert.True(result.IsFailed);
        Assert.IsType<VerificationCodeMismatchError>(result.Errors.First());
    }

    /// <summary>
    /// Tests that <see cref="UserVerificationService.CheckVerificationCodeAsync"/> returns <see cref="VerificationCodeMismatchError"/>
    /// when the challenge code has expired (tested with FakeTimeProvider and Unspecified DateTimeKind).
    /// </summary>
    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public async Task CheckVerificationCodeAsync_Should_ReturnVerificationCodeMismatch_WhenExpired(int secondsUntilExpiry)
    {
        // Arrange
        var now = new DateTime(2026, 8, 16, 12, 0, 0, DateTimeKind.Utc);
        var timeProvider = new FakeTimeProvider(now);

        Mock<IUserRepository> db = CreateRepositoryMock();
        db.Setup(dataStore => dataStore.GetUserEntityForAuthenticationByIdAsync(new UserId(1), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new User
            {
                Id = new UserId(1),
                TwoFactorCode = Hash(1, "123456"),
                TwoFactorExpiry = DateTime.SpecifyKind(now.AddSeconds(secondsUntilExpiry), DateTimeKind.Unspecified),
            });
        db.Setup(store => store.TryCompleteUserEmailVerificationAsync(new UserId(1), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(true);

        UserVerificationService sut = CreateService(db.Object, timeProvider: timeProvider);

        // Act
        Result result = await sut.CheckVerificationCodeAsync(new UserId(1), 123456);

        // Assert
        Assert.Equal("Verification code has expired.", Assert.IsType<VerificationCodeMismatchError>(Assert.Single(result.Errors)).Message);
    }

    /// <summary>
    /// Tests that <see cref="UserVerificationService.CheckVerificationCodeAsync"/> returns <see cref="VerificationCodeMismatchError"/>
    /// when the code does not match the stored hash.
    /// </summary>
    [Fact]
    public async Task CheckVerificationCodeAsync_Should_ReturnVerificationCodeMismatch_WhenCodeWrong()
    {
        // Arrange
        Mock<IUserRepository> db = CreateRepositoryMock();
        db.Setup(dataStore => dataStore.GetUserEntityForAuthenticationByIdAsync(new UserId(1), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new User
            {
                Id = new UserId(1),
                TwoFactorCode = Hash(1, "999999"),
                TwoFactorExpiry = DateTime.UtcNow.AddMinutes(10),
            });

        UserVerificationService sut = CreateService(db.Object);

        // Act
        Result result = await sut.CheckVerificationCodeAsync(new UserId(1), 123456);

        // Assert
        Assert.True(result.IsFailed);
        Assert.IsType<VerificationCodeMismatchError>(result.Errors.First());
    }

    /// <summary>
    /// Tests that once the attempt limit for the issued code is reached, even the correct code is rejected
    /// and verification is not completed (H4 brute-force protection).
    /// </summary>
    [Fact]
    public async Task CheckVerificationCodeAsync_Should_RejectEvenCorrectCode_When_AttemptLimitReached()
    {
        // Arrange
        Mock<IUserRepository> db = CreateRepositoryMock();
        db.Setup(store => store.GetUserEntityForAuthenticationByIdAsync(new UserId(4), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new User
            {
                Id = new UserId(4),
                TwoFactorCode = Hash(4, "123456"),
                TwoFactorExpiry = DateTime.UtcNow.AddMinutes(10),
            });
        db.Setup(store => store.TryConsumeVerificationAttemptAsync(new UserId(4), User.MAX_VERIFICATION_ATTEMPTS, It.IsAny<CancellationToken>()))
            .ReturnsAsync(false);

        UserVerificationService sut = CreateService(db.Object);

        // Act
        Result result = await sut.CheckVerificationCodeAsync(new UserId(4), 123456);

        // Assert
        Assert.True(result.IsFailed);
        VerificationCodeMismatchError error = Assert.IsType<VerificationCodeMismatchError>(result.Errors.First());
        Assert.Contains("Too many failed attempts", error.Message);
        db.Verify(store => store.TryCompleteUserEmailVerificationAsync(It.IsAny<UserId>(), It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    /// <summary>
    /// Tests that the attempt is consumed before the code is compared, so it also counts for a wrong guess.
    /// </summary>
    [Fact]
    public async Task CheckVerificationCodeAsync_Should_ConsumeAttempt_When_CodeIsWrong()
    {
        // Arrange
        Mock<IUserRepository> db = CreateRepositoryMock();
        db.Setup(store => store.GetUserEntityForAuthenticationByIdAsync(new UserId(5), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new User
            {
                Id = new UserId(5),
                TwoFactorCode = Hash(5, "999999"),
                TwoFactorExpiry = DateTime.UtcNow.AddMinutes(10),
            });

        UserVerificationService sut = CreateService(db.Object);

        // Act
        await sut.CheckVerificationCodeAsync(new UserId(5), 111111);

        // Assert
        db.Verify(store => store.TryConsumeVerificationAttemptAsync(new UserId(5), User.MAX_VERIFICATION_ATTEMPTS, It.IsAny<CancellationToken>()), Times.Once);
    }

    /// <summary>
    /// Tests that <see cref="UserVerificationService.CheckVerificationCodeAsync"/> completes verification
    /// when the code (formatted with leading zeros) matches the hashed challenge.
    /// </summary>
    [Theory]
    [InlineData(0, "000000")]
    [InlineData(7, "000007")]
    [InlineData(123456, "123456")]
    [InlineData(999999, "999999")]
    public async Task CheckVerificationCodeAsync_Should_CompleteVerification_WhenCodeAndExpiryValid(int code, string formattedCode)
    {
        // Arrange
        Mock<IUserRepository> db = CreateRepositoryMock();
        db.Setup(dataStore => dataStore.GetUserEntityForAuthenticationByIdAsync(new UserId(8), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new User
            {
                Id = new UserId(8),
                TwoFactorCode = Hash(8, formattedCode),
                TwoFactorExpiry = DateTime.UtcNow.AddMinutes(5),
            });
        db.Setup(dataStore => dataStore.TryCompleteUserEmailVerificationAsync(new UserId(8), It.IsAny<string>(), It.IsAny<CancellationToken>())).ReturnsAsync(true);

        UserVerificationService sut = CreateService(db.Object);

        // Act
        Result result = await sut.CheckVerificationCodeAsync(new UserId(8), code);

        // Assert
        Assert.True(result.IsSuccess);
        db.Verify(dataStore => dataStore.TryCompleteUserEmailVerificationAsync(new UserId(8), It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Once);
    }

    /// <summary>
    /// Tests that a correct code fails if it was discarded after it was loaded, e.g. because the address changed in parallel (M4).
    /// Completion must refer to exactly the stored value that the input was compared with.
    /// </summary>
    [Fact]
    public async Task CheckVerificationCodeAsync_Should_Fail_When_CodeWasDiscardedInParallel()
    {
        // Arrange
        string storedCode = Hash(9, "123456");
        Mock<IUserRepository> db = CreateRepositoryMock();
        db.Setup(store => store.GetUserEntityForAuthenticationByIdAsync(new UserId(9), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new User
            {
                Id = new UserId(9),
                TwoFactorCode = storedCode,
                TwoFactorExpiry = DateTime.UtcNow.AddMinutes(5),
            });
        db.Setup(store => store.TryCompleteUserEmailVerificationAsync(new UserId(9), storedCode, It.IsAny<CancellationToken>()))
            .ReturnsAsync(false);

        UserVerificationService sut = CreateService(db.Object);

        // Act
        Result result = await sut.CheckVerificationCodeAsync(new UserId(9), 123456);

        // Assert
        Assert.True(result.IsFailed);
        Assert.IsType<VerificationCodeMismatchError>(result.Errors.First());
        db.Verify(store => store.TryCompleteUserEmailVerificationAsync(new UserId(9), storedCode, It.IsAny<CancellationToken>()), Times.Once);
    }

    /// <summary>
    /// Tests that the stored code must be the hash of the entered code for the same user (L21). Codes that were not hashed
    /// used to be accepted as well.
    /// </summary>
    [Theory]
    [InlineData("123456")]
    [InlineData("hash of 123456 for 3")]
    [InlineData("HASH OF 123456 FOR 2")]
    public async Task CheckVerificationCodeAsync_Should_Fail_When_StoredCodeIsNotTheHashForThisUser(string storedCode)
    {
        // Arrange
        Mock<IUserRepository> db = CreateRepositoryMock();
        db.Setup(store => store.GetUserEntityForAuthenticationByIdAsync(new UserId(2), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new User
            {
                Id = new UserId(2),
                TwoFactorCode = storedCode,
                TwoFactorExpiry = DateTime.UtcNow.AddMinutes(5),
            });

        // Act
        Result result = await CreateService(db.Object).CheckVerificationCodeAsync(new UserId(2), 123456);

        // Assert
        Assert.IsType<VerificationCodeMismatchError>(Assert.Single(result.Errors));
        db.Verify(store => store.TryCompleteUserEmailVerificationAsync(It.IsAny<UserId>(), It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
    }
}

