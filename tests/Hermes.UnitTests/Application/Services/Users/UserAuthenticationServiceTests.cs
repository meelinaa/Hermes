using FluentResults;
using Hermes.Application.DTOs.Login;
using Hermes.Application.DTOs.User;
using Hermes.Application.Errors;
using Hermes.Application.Services.Users;
using Hermes.Domain.Entities;
using Hermes.Domain.ValueObjects;
using Moq;
using Xunit;
using Hermes.Application.Ports.Outbound.Persistence;
using Hermes.Application.Ports.Outbound.Security;

namespace Hermes.UnitTests.Application.Services.Users;

/// <summary>
/// Contains unit tests for <see cref="UserAuthenticationService"/>,
/// testing user self-registration, BCrypt-verified logins, profile updates, and session token invalidation.
/// </summary>
public sealed class UserAuthenticationServiceTests
{
    private static UserAuthenticationService CreateService(IUserRepository db, IPasswordHasher? passwordHasher = null) =>
        new(db, db, passwordHasher ?? new Hermes.Infrastructure.Adapters.Outbound.Security.BCryptPasswordHasher(workFactor: 4));

    /// <summary>
    /// Creates a database that only contains user 5. It is loaded again each time, like in a real database.
    /// </summary>
    /// <param name="passwordHash">The hash of the user's password.</param>
    /// <param name="canSave">Whether changes can be saved, because the password is still the same.</param>
    private static Mock<IUserRepository> CreateDatabase(string passwordHash, bool canSave = true)
    {
        User CreateUser() => new()
        {
            Id = new UserId(5), Email = Email.Parse("user@test.dev"), Name = "User", PasswordHash = passwordHash, PasswordVersion = 3
        };
        Mock<IUserRepository> db = new();
        db.Setup(store => store.GetUserEntityByIdAsync(new UserId(5), It.IsAny<CancellationToken>())).ReturnsAsync(CreateUser);
        db.Setup(store => store.GetUserForUpdateAsync(new UserId(5), It.IsAny<CancellationToken>())).ReturnsAsync(CreateUser);
        db.Setup(store => store.TryUpdateUserAsync(It.IsAny<User>(), It.IsAny<CancellationToken>())).ReturnsAsync(canSave);
        db.Setup(store => store.TryDeleteUserAsync(new UserId(5), 3, It.IsAny<CancellationToken>())).ReturnsAsync(canSave);
        return db;
    }

    /// <summary>
    /// Tests that <see cref="UserAuthenticationService.RegisterUserAsync"/> normalizes email addresses,
    /// hashes the plaintext password via BCrypt, and sets user ID from the database response.
    /// </summary>
    [Fact]
    public async Task RegisterUserAsync_Should_NormalizeEmail_AndStoreOnlyBcryptHashOfPassword()
    {
        // Arrange
        Mock<IUserRepository> db = new();
        db.Setup(dataStore => dataStore.SetUserAsync(It.IsAny<User>(), It.IsAny<CancellationToken>()))
            .Callback<User, CancellationToken>((u, _) => u.Id = new UserId(100))
            .Returns(ValueTask.CompletedTask);

        UserAuthenticationService sut = CreateService(db.Object);
        RegisterUserRequestDto user = new()
        {
            Name = "Tester",
            Email = "  Hello@Test.COM ",
            Password = "plain-secret",
        };

        // Act
        Result<UserScopeDto> result = await sut.RegisterUserAsync(user);

        // Assert
        Assert.True(result.IsSuccess);
        Assert.Equal(("hello@test.com", false), (result.Value.Email, result.Value.IsEmailVerified));
        db.Verify(dataStore => dataStore.SetUserAsync(
            It.Is<User>(registeredUser => BCrypt.Net.BCrypt.Verify("plain-secret", registeredUser.PasswordHash)),
            It.IsAny<CancellationToken>()), Times.Once);
        Assert.Equal(100, result.Value.UserId);
    }

    /// <summary>
    /// Tests that an invalid address is a validation error like other invalid inputs (L19). It used to cause an exception,
    /// because the wrong type was caught. This also applies to addresses at which no mails arrive (M32).
    /// </summary>
    [Theory]
    [InlineData("invalid")]
    [InlineData("max muster@test.dev")]
    [InlineData("user@test.dev (text)")]
    public async Task RegisterAndUpdate_Should_Fail_WhenEmailIsInvalid(string email)
    {
        // Arrange
        UserAuthenticationService sut = CreateService(CreateDatabase("hash").Object);

        // Act
        Result<UserScopeDto> registration = await sut.RegisterUserAsync(
            new RegisterUserRequestDto { Name = "Tester", Email = email, Password = "secret" });
        Result update = await sut.UpdateUserAsync(5, "User", email, newPasswordPlain: null);

        // Assert
        Assert.All([registration.Errors, update.Errors], errors =>
            Assert.Equal("Invalid e-mail format.", Assert.IsType<ValidationError>(Assert.Single(errors)).Message));
    }

    /// <summary>
    /// Tests that <see cref="UserAuthenticationService.RegisterUserAsync"/> returns a validation error when the request DTO is null.
    /// </summary>
    [Fact]
    public async Task RegisterUserAsync_Should_Fail_WhenRequestIsNull()
    {
        // Arrange
        UserAuthenticationService sut = CreateService(Mock.Of<IUserRepository>());

        // Act
        Result<UserScopeDto> result = await sut.RegisterUserAsync(null!);

        // Assert
        Assert.True(result.IsFailed);
        Assert.Contains("Request cannot be null", result.Errors[0].Message);
    }

    /// <summary>
    /// Tests that <see cref="UserAuthenticationService.RegisterUserAsync"/> rejects a whitespace-only display name.
    /// </summary>
    [Fact]
    public async Task RegisterUserAsync_Should_RejectWhitespaceOnlyDisplayName()
    {
        // Arrange
        Mock<IUserRepository> db = new();
        UserAuthenticationService sut = CreateService(db.Object);
        RegisterUserRequestDto user = new() { Name = "   ", Email = "ok@test.dev", Password = "pw" };

        // Act
        Result<UserScopeDto> result = await sut.RegisterUserAsync(user);

        // Assert
        Assert.True(result.IsFailed);
        Assert.Contains("User name is required", result.Errors[0].Message);
        db.Verify(dataStore => dataStore.SetUserAsync(It.IsAny<User>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    /// <summary>
    /// Tests that <see cref="UserAuthenticationService.RegisterUserAsync"/> fails when email is missing or whitespace.
    /// </summary>
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public async Task RegisterUserAsync_Should_Fail_WhenEmailIsNullOrWhitespace(string? email)
    {
        // Arrange
        UserAuthenticationService sut = CreateService(Mock.Of<IUserRepository>());
        RegisterUserRequestDto user = new() { Name = "Max", Email = email!, Password = "pw" };

        // Act
        Result<UserScopeDto> result = await sut.RegisterUserAsync(user);

        // Assert
        Assert.True(result.IsFailed);
        Assert.Contains("email is required", result.Errors[0].Message, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Tests that <see cref="UserAuthenticationService.RegisterUserAsync"/> returns a duplicate email error
    /// when the requested email already exists in the system.
    /// </summary>
    [Fact]
    public async Task RegisterUserAsync_Should_Fail_WhenEmailAlreadyExists()
    {
        // Arrange
        Mock<IUserRepository> db = new();
        db.Setup(repo => repo.GetUserByEmailAsync("existing@hermes.de", It.IsAny<CancellationToken>()))
            .ReturnsAsync(new UserScopeDto { UserId = 5, Email = "existing@hermes.de", Name = "Existing" });

        UserAuthenticationService sut = CreateService(db.Object);
        RegisterUserRequestDto user = new() { Name = "New", Email = "existing@hermes.de", Password = "pw" };

        // Act
        Result<UserScopeDto> result = await sut.RegisterUserAsync(user);

        // Assert
        Assert.True(result.IsFailed);
        Assert.IsType<DuplicateEmailError>(result.Errors.First());
    }

    /// <summary>
    /// Tests that <see cref="UserAuthenticationService.RegisterUserAsync"/> fails when the persistence layer does not assign a positive user ID.
    /// </summary>
    [Fact]
    public async Task RegisterUserAsync_Should_Fail_WhenDatabaseLeavesIdAtZero()
    {
        // Arrange
        Mock<IUserRepository> db = new();
        db.Setup(dataStore => dataStore.SetUserAsync(It.IsAny<User>(), It.IsAny<CancellationToken>())).Returns(ValueTask.CompletedTask);

        UserAuthenticationService sut = CreateService(db.Object);
        RegisterUserRequestDto user = new() { Name = "A", Email = "a@b.c", Password = "x" };

        // Act
        Result<UserScopeDto> result = await sut.RegisterUserAsync(user);

        // Assert
        Assert.True(result.IsFailed);
        Assert.Contains("Failed to create user", result.Errors[0].Message);
    }

    /// <summary>
    /// Tests that <see cref="UserAuthenticationService.LoginAsync"/> fails when the identifier argument is blank.
    /// </summary>
    [Fact]
    public async Task LoginAsync_Should_Fail_WhenIdentifierBlank()
    {
        // Arrange
        UserAuthenticationService sut = CreateService(Mock.Of<IUserRepository>());

        // Act
        Result<LoginResultDto> result = await sut.LoginAsync("   ", "pw");

        // Assert
        Assert.True(result.IsFailed);
        Assert.Contains("required", result.Errors[0].Message, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Tests that <see cref="UserAuthenticationService.LoginAsync"/> fails when the password argument is blank.
    /// </summary>
    [Fact]
    public async Task LoginAsync_Should_Fail_WhenPasswordBlank()
    {
        // Arrange
        UserAuthenticationService sut = CreateService(Mock.Of<IUserRepository>());

        // Act
        Result<LoginResultDto> result = await sut.LoginAsync("user", "");

        // Assert
        Assert.True(result.IsFailed);
        Assert.Contains("required", result.Errors[0].Message, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Tests that <see cref="UserAuthenticationService.LoginAsync"/> routes lookup to the email repository method
    /// when the identifier contains an '@' character.
    /// </summary>
    [Fact]
    public async Task LoginAsync_Should_LookupByEmail_WhenIdentifierContainsAtSign()
    {
        // Arrange
        string hash = BCrypt.Net.BCrypt.HashPassword("good");
        Mock<IUserRepository> db = new();
        db.Setup(dataStore => dataStore.GetUserEntityForAuthenticationByEmailAsync("me@test.dev", It.IsAny<CancellationToken>()))
            .ReturnsAsync(new User
            {
                Id = new UserId(3), Email = Email.Parse("me@test.dev"), PasswordHash = hash, PasswordVersion = 4, Name = "Me"
            });

        UserAuthenticationService sut = CreateService(db.Object);

        // Act
        Result<LoginResultDto> result = await sut.LoginAsync(" me@test.dev ", "good");

        // Assert
        Assert.True(result.IsSuccess);
        Assert.Equal(new LoginResultDto(new UserId(3), "me@test.dev", "Me", PasswordVersion: 4), result.Value);
    }

    /// <summary>
    /// Tests that an older hash is replaced as soon as the user signs in with the correct password. This is not a new
    /// password, so it has the same version.
    /// </summary>
    [Theory]
    [InlineData("good", true, true)]
    [InlineData("good", false, false)]
    [InlineData("wrong", true, false)]
    public async Task LoginAsync_Should_ReplaceOlderHash(string password, bool isOlderHash, bool isReplaced)
    {
        // Arrange
        Mock<IUserRepository> db = new();
        db.Setup(store => store.GetUserEntityForAuthenticationByEmailAsync("me@test.dev", It.IsAny<CancellationToken>()))
            .ReturnsAsync(new User
            {
                Id = new UserId(3), Email = Email.Parse("me@test.dev"), PasswordHash = "old hash", PasswordVersion = 4, Name = "Me"
            });
        Mock<IPasswordHasher> hasher = new();
        hasher.Setup(h => h.VerifyPassword("good", "old hash")).Returns(true);
        hasher.Setup(h => h.NeedsRehash("old hash")).Returns(isOlderHash);
        hasher.Setup(h => h.HashPassword("good")).Returns("new hash");

        // Act
        Result<LoginResultDto> result = await CreateService(db.Object, hasher.Object).LoginAsync("me@test.dev", password);

        // Assert
        Assert.Equal(password == "good" ? 4 : null, result.ValueOrDefault?.PasswordVersion);
        db.Verify(
            store => store.ReplacePasswordHashAsync(new UserId(3), "old hash", "new hash", It.IsAny<CancellationToken>()),
            isReplaced ? Times.Once : Times.Never);
    }

    /// <summary>
    /// Tests that an unknown address is rejected in the same way and takes as long as a wrong password (M19). Otherwise, the
    /// response would reveal which addresses have an account. Most of the time is needed for the password hash.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task LoginAsync_Should_NotRevealWhetherAccountExists(bool accountExists)
    {
        // Arrange
        Mock<IUserRepository> db = new();
        db.Setup(dataStore => dataStore.GetUserEntityForAuthenticationByEmailAsync("bob@test.dev", It.IsAny<CancellationToken>()))
            .ReturnsAsync(accountExists ? new User { Id = new UserId(1), PasswordHash = "hash", Name = "bob", Email = Email.Parse("bob@test.dev") } : null);
        Mock<IPasswordHasher> hasher = new();
        UserAuthenticationService sut = CreateService(db.Object, hasher.Object);

        // Act
        Result<LoginResultDto> result = await sut.LoginAsync("bob@test.dev", "wrong");

        // Assert
        Assert.IsType<InvalidCredentialsError>(Assert.Single(result.Errors));
        Assert.Single(hasher.Invocations);
    }

    /// <summary>
    /// Tests that names cannot be used to sign in (M19). Several users can have the same one, so it was not clear whose
    /// account was meant.
    /// </summary>
    [Fact]
    public async Task LoginAsync_Should_NotAcceptName()
    {
        // Arrange
        Mock<IUserRepository> db = new();
        db.Setup(dataStore => dataStore.GetUserEntityForAuthenticationByEmailAsync("alice", It.IsAny<CancellationToken>()))
            .ReturnsAsync((User?)null);
        UserAuthenticationService sut = CreateService(db.Object);

        // Act
        Result<LoginResultDto> result = await sut.LoginAsync("alice", "pw");

        // Assert
        Assert.IsType<InvalidCredentialsError>(Assert.Single(result.Errors));
        Assert.Equal(nameof(IUserRepository.GetUserEntityForAuthenticationByEmailAsync), Assert.Single(db.Invocations).Method.Name);
    }

    /// <summary>
    /// Tests that <see cref="UserAuthenticationService.LoginAsync"/> fails when the stored password hash is empty.
    /// </summary>
    [Fact]
    public async Task LoginAsync_Should_Fail_WhenStoredPasswordHashIsEmpty()
    {
        // Arrange
        Mock<IUserRepository> db = new();
        db.Setup(dataStore => dataStore.GetUserEntityForAuthenticationByEmailAsync("bob@test.dev", It.IsAny<CancellationToken>()))
            .ReturnsAsync(new User { Id = new UserId(1), Name = "bob", Email = Email.Parse("b@c.d"), PasswordHash = "" });
        UserAuthenticationService sut = CreateService(db.Object);

        // Act
        Result<LoginResultDto> result = await sut.LoginAsync("bob@test.dev", "pw");

        // Assert
        Assert.True(result.IsFailed);
        Assert.IsType<InvalidCredentialsError>(result.Errors.First());
    }

    /// <summary>
    /// Tests that <see cref="UserAuthenticationService.LoginAsync"/> catches format/parsing exceptions
    /// from corrupted BCrypt hashes and cleanly fails with <see cref="InvalidCredentialsError"/>.
    /// </summary>
    [Fact]
    public async Task LoginAsync_Should_Fail_WhenBCryptThrowsExceptionForCorruptHash()
    {
        // Arrange
        Mock<IUserRepository> db = new();
        db.Setup(dataStore => dataStore.GetUserEntityForAuthenticationByEmailAsync("bob@test.dev", It.IsAny<CancellationToken>()))
            .ReturnsAsync(new User { Id = new UserId(1), Name = "bob", Email = Email.Parse("b@c.d"), PasswordHash = "invalid_hash_format" });
        UserAuthenticationService sut = CreateService(db.Object);

        // Act
        Result<LoginResultDto> result = await sut.LoginAsync("bob@test.dev", "pw");

        // Assert
        Assert.True(result.IsFailed);
        Assert.IsType<InvalidCredentialsError>(result.Errors.First());
    }

    /// <summary>
    /// Tests that <see cref="UserAuthenticationService.UpdateUserAsync"/> hashes the new password
    /// when the current password has been verified.
    /// </summary>
    [Fact]
    public async Task UpdateUserAsync_Should_HashNewPassword_WhenCurrentPasswordVerified()
    {
        // Arrange
        Mock<IUserRepository> db = CreateDatabase(BCrypt.Net.BCrypt.HashPassword("oldpw"));

        // Act
        Result result = await CreateService(db.Object).UpdateUserAsync(
            userId: 5, name: " New Name ", email: "user@test.dev", newPasswordPlain: "new-secret", currentPasswordPlain: "oldpw");

        // Assert: the new version ends all sessions
        Assert.True(result.IsSuccess);
        db.Verify(
            store => store.TryUpdateUserAsync(
                It.Is<User>(user => user.Name == "New Name"
                    && user.PasswordVersion == 4
                    && BCrypt.Net.BCrypt.Verify("new-secret", user.PasswordHash)),
                It.IsAny<CancellationToken>()),
            Times.Once);
    }

    /// <summary>
    /// Tests that <see cref="UserAuthenticationService.UpdateUserAsync"/> fails when name is missing or whitespace.
    /// </summary>
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public async Task UpdateUserAsync_Should_Fail_WhenNameIsNullOrWhitespace(string? name)
    {
        // Arrange
        UserAuthenticationService sut = CreateService(Mock.Of<IUserRepository>());

        // Act
        Result result = await sut.UpdateUserAsync(userId: 1, name: name!, email: "a@b.c", newPasswordPlain: null);

        // Assert
        Assert.True(result.IsFailed);
        Assert.Contains("Name is required", result.Errors[0].Message);
    }

    /// <summary>
    /// Tests that <see cref="UserAuthenticationService.UpdateUserAsync"/> fails when email is missing or whitespace.
    /// </summary>
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public async Task UpdateUserAsync_Should_Fail_WhenEmailIsNullOrWhitespace(string? email)
    {
        // Arrange
        UserAuthenticationService sut = CreateService(Mock.Of<IUserRepository>());

        // Act
        Result result = await sut.UpdateUserAsync(userId: 1, name: "Max", email: email!, newPasswordPlain: null);

        // Assert
        Assert.True(result.IsFailed);
        Assert.Contains("Email is required", result.Errors[0].Message);
    }

    /// <summary>
    /// Tests that a new email address (M27) or password needs the current password, because both are needed to sign in. An
    /// invalid hash does not match any password.
    /// </summary>
    [Theory]
    [InlineData("new@test.dev", null)]
    [InlineData("user@test.dev", "new-secret")]
    public async Task UpdateUserAsync_Should_NeedCurrentPassword_WhenChangingEmailOrPassword(string email, string? newPassword)
    {
        // Arrange
        Mock<IUserRepository> db = CreateDatabase(BCrypt.Net.BCrypt.HashPassword("secret"));
        Mock<IUserRepository> invalidDb = CreateDatabase("invalid hash");
        UserAuthenticationService sut = CreateService(db.Object);

        // Act
        Result missing = await sut.UpdateUserAsync(5, "User", email, newPassword, currentPasswordPlain: null);
        Result empty = await sut.UpdateUserAsync(5, "User", email, newPassword, currentPasswordPlain: "");
        Result wrong = await sut.UpdateUserAsync(5, "User", email, newPassword, currentPasswordPlain: "wrong");
        Result invalid = await CreateService(invalidDb.Object).UpdateUserAsync(5, "User", email, newPassword, currentPasswordPlain: "secret");

        // Assert: nothing was saved until the password was correct
        Assert.All([missing, empty], result => Assert.IsType<ValidationError>(Assert.Single(result.Errors)));
        Assert.All([wrong, invalid], result => Assert.IsType<InvalidCurrentPasswordError>(Assert.Single(result.Errors)));
        db.Verify(store => store.TryUpdateUserAsync(It.IsAny<User>(), It.IsAny<CancellationToken>()), Times.Never);
        invalidDb.Verify(store => store.TryUpdateUserAsync(It.IsAny<User>(), It.IsAny<CancellationToken>()), Times.Never);

        Result correct = await sut.UpdateUserAsync(5, "User", email, newPassword, currentPasswordPlain: "secret");
        Assert.True(correct.IsSuccess);
        db.Verify(store => store.TryUpdateUserAsync(It.Is<User>(user => user.Email.Value == email), It.IsAny<CancellationToken>()), Times.Once);
    }

    /// <summary>
    /// Tests that a new name does not need the password, and that nothing else is changed (M30). The same address with
    /// capital letters is not a different one.
    /// </summary>
    [Theory]
    [InlineData("user@test.dev", null)]
    [InlineData(" USER@Test.dev ", "")]
    public async Task UpdateUserAsync_Should_OnlyChangeName_When_EverythingElseIsTheSame(string email, string? newPassword)
    {
        // Arrange
        Mock<IUserRepository> db = CreateDatabase("hash");

        // Act
        Result result = await CreateService(db.Object).UpdateUserAsync(5, " New Name ", email, newPassword);

        // Assert
        Assert.True(result.IsSuccess);
        db.Verify(store => store.RenameUserAsync(new UserId(5), "New Name", It.IsAny<CancellationToken>()), Times.Once);
        db.Verify(store => store.TryUpdateUserAsync(It.IsAny<User>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    /// <summary>
    /// Tests that changes and deletions fail if the user has been deleted or has a new password in the meantime (M30).
    /// </summary>
    [Theory]
    [InlineData(true, typeof(InvalidCurrentPasswordError))]
    [InlineData(false, typeof(UserNotFoundError))]
    public async Task Changes_Should_Fail_When_PasswordIsNoLongerValid(bool userExists, Type expectedError)
    {
        // Arrange
        Mock<IUserRepository> db = CreateDatabase(BCrypt.Net.BCrypt.HashPassword("secret"), canSave: false);
        db.Setup(store => store.GetUserByIdAsync(new UserId(5), It.IsAny<CancellationToken>()))
            .ReturnsAsync(userExists ? new UserScopeDto { UserId = 5 } : null);
        UserAuthenticationService sut = CreateService(db.Object);

        // Act
        Result update = await sut.UpdateUserAsync(5, "User", "new@test.dev", newPasswordPlain: null, currentPasswordPlain: "secret");
        Result deletion = await sut.DeleteUserAsync(5, "secret");

        // Assert
        Assert.All([update, deletion], result => Assert.IsType(expectedError, Assert.Single(result.Errors)));
    }

    /// <summary>
    /// Tests that the user is only deleted with the correct password (F12).
    /// </summary>
    [Theory]
    [InlineData("secret", null)]
    [InlineData("wrong", typeof(InvalidCurrentPasswordError))]
    [InlineData("", typeof(ValidationError))]
    public async Task DeleteUserAsync_Should_NeedCurrentPassword(string password, Type? expectedError)
    {
        // Arrange
        Mock<IUserRepository> db = CreateDatabase(BCrypt.Net.BCrypt.HashPassword("secret"));

        // Act
        Result result = await CreateService(db.Object).DeleteUserAsync(5, password);

        // Assert
        Assert.Equal(expectedError, result.Errors.SingleOrDefault()?.GetType());
        db.Verify(
            store => store.TryDeleteUserAsync(new UserId(5), 3, It.IsAny<CancellationToken>()),
            expectedError is null ? Times.Once : Times.Never);
    }

    /// <summary>
    /// Tests that deleting a missing user fails.
    /// </summary>
    [Fact]
    public async Task DeleteUserAsync_Should_Fail_WhenUserIsMissing()
    {
        // Act
        Result result = await CreateService(new Mock<IUserRepository>().Object).DeleteUserAsync(404, "secret");

        // Assert
        Assert.IsType<UserNotFoundError>(Assert.Single(result.Errors));
    }

    /// <summary>
    /// Tests that <see cref="UserAuthenticationService.UpdateUserAsync"/> fails when the target user is not found.
    /// </summary>
    [Fact]
    public async Task UpdateUserAsync_Should_Fail_WhenChangingPassword_AndUserMissing()
    {
        // Arrange
        Mock<IUserRepository> db = new();
        db.Setup(store => store.GetUserForUpdateAsync(new UserId(404), It.IsAny<CancellationToken>()))
            .ReturnsAsync((User?)null);

        UserAuthenticationService sut = CreateService(db.Object);

        // Act
        Result result = await sut.UpdateUserAsync(userId: 404, name: "N", email: "a@b.c", newPasswordPlain: "new-Valid_9!", currentPasswordPlain: "old");

        // Assert
        Assert.True(result.IsFailed);
        Assert.IsType<UserNotFoundError>(result.Errors.First());
    }
}
