using Hermes.Domain.Entities;
using Hermes.Domain.Events;
using Hermes.Domain.Exceptions;
using Hermes.Domain.ValueObjects;
using Xunit;

namespace Hermes.UnitTests.Domain.Entities;

/// <summary>
/// Contains comprehensive unit tests for the <see cref="User"/> aggregate root,
/// verifying state transitions, domain invariants, and domain event dispatching.
/// </summary>
public sealed class UserTests
{
    /// <summary>
    /// Tests that the factory method <see cref="User.Create"/> successfully instantiates a new user,
    /// sets initial state (unverified email), and registers a <see cref="UserRegisteredEvent"/>.
    /// </summary>
    [Fact]
    public void Create_Should_InitializePropertiesAndAddDomainEvent_WhenParametersAreValid()
    {
        // Arrange
        string name = "  Max Mustermann  ";
        Email email = Email.Parse("max@hermes.de");
        string passwordHash = "$2a$11$samplebcryptpasswordhash";

        // Act
        User user = User.Create(name, email, passwordHash);

        // Assert
        Assert.Equal("Max Mustermann", user.Name);
        Assert.Equal(email, user.Email);
        Assert.Equal(passwordHash, user.PasswordHash);
        Assert.False(user.IsEmailVerified);
        Assert.Null(user.TwoFactorCode);
        Assert.Null(user.TwoFactorExpiry);
        Assert.Empty(user.NewsletterSubscriptions);
        Assert.Empty(user.NotificationLogs);
        Assert.Empty(user.RefreshTokens);

        Assert.IsType<UserRegisteredEvent>(Assert.Single(user.DomainEvents));

        // Saved events must not be saved again with the next change.
        user.ClearDomainEvents();
        Assert.Empty(user.DomainEvents);
    }

    /// <summary>
    /// Tests that <see cref="User.Create"/> throws a <see cref="DomainValidationException"/>
    /// when the user name is null, empty, or whitespace.
    /// </summary>
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void Create_Should_ThrowDomainValidationException_WhenNameIsNullOrWhitespace(string? invalidName)
    {
        // Arrange
        Email email = Email.Parse("user@hermes.de");
        string passwordHash = "hash123";

        // Act & Assert
        var ex = Assert.Throws<DomainValidationException>(() => User.Create(invalidName!, email, passwordHash));
        Assert.Contains("Name is required", ex.Message);
    }

    /// <summary>
    /// Tests that <see cref="User.Create"/> throws a <see cref="DomainValidationException"/>
    /// when the password hash is null, empty, or whitespace.
    /// </summary>
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void Create_Should_ThrowDomainValidationException_WhenPasswordHashIsNullOrWhitespace(string? invalidHash)
    {
        // Arrange
        Email email = Email.Parse("user@hermes.de");

        // Act & Assert
        var ex = Assert.Throws<DomainValidationException>(() => User.Create("Valid Name", email, invalidHash!));
        Assert.Contains("PasswordHash is required", ex.Message);
    }

    /// <summary>
    /// Tests that <see cref="User.Rename"/> updates the name and trims extraneous whitespace.
    /// </summary>
    [Fact]
    public void Rename_Should_UpdateNameAndTrimWhitespace()
    {
        // Arrange
        User sut = new() { Name = "Old Name" };

        // Act
        sut.Rename("  New Name  ");

        // Assert
        Assert.Equal("New Name", sut.Name);
    }

    /// <summary>
    /// Tests that <see cref="User.Rename"/> throws a <see cref="DomainValidationException"/>
    /// when the new name is null or whitespace.
    /// </summary>
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void Rename_Should_ThrowArgumentException_WhenNameIsNullOrWhitespace(string? invalidName)
    {
        // Arrange
        User sut = new() { Name = "Valid Name" };

        // Act & Assert
        DomainValidationException ex = Assert.Throws<DomainValidationException>(() => sut.Rename(invalidName!));
        Assert.Contains("Name is required", ex.Message);
    }

    /// <summary>
    /// Tests that <see cref="User.ChangePrimaryEmail"/> resets email verification to false
    /// and dispatches a <see cref="UserEmailChangedEvent"/> when the new email differs from the previous one.
    /// </summary>
    [Fact]
    public void ChangePrimaryEmail_Should_UpdateEmailAndResetVerification_WhenEmailIsDifferent()
    {
        // Arrange
        User sut = new() { Id = new UserId(7), Email = Email.Parse("old@example.com"), IsEmailVerified = true };
        Email newEmail = Email.Parse("new@example.com");

        // Act
        sut.ChangePrimaryEmail(newEmail);

        // Assert
        Assert.Equal("new@example.com", sut.Email);
        Assert.False(sut.IsEmailVerified);
        Assert.Equal(new UserEmailChangedEvent(new UserId(7)), Assert.Single(sut.DomainEvents));
    }

    /// <summary>
    /// Tests that <see cref="User.ChangePrimaryEmail"/> does not reset verification status
    /// and does not dispatch a domain event when the new email equals the current email (case-insensitive).
    /// </summary>
    [Fact]
    public void ChangePrimaryEmail_Should_NotResetVerificationOrAddEvent_WhenEmailIsSame()
    {
        // Arrange
        User sut = new() { Email = Email.Parse("same@example.com"), IsEmailVerified = true };
        Email newEmail = Email.Parse("SAME@example.com");

        // Act
        sut.ChangePrimaryEmail(newEmail);

        // Assert
        Assert.Equal("same@example.com", sut.Email);
        Assert.True(sut.IsEmailVerified);
        Assert.Empty(sut.DomainEvents);
    }

    /// <summary>
    /// Tests that changing the address discards a pending code, so a code sent to the old address cannot confirm the new one (M4).
    /// </summary>
    [Fact]
    public void ChangePrimaryEmail_Should_ClearPendingTwoFactorCode_When_EmailIsDifferent()
    {
        // Arrange
        User sut = new()
        {
            Email = Email.Parse("old@example.com"),
            TwoFactorCode = "HASH",
            TwoFactorExpiry = new DateTime(2026, 12, 1, 8, 15, 0, DateTimeKind.Utc),
            VerificationFailedAttempts = 1
        };

        // Act
        bool hasChanged = sut.ChangePrimaryEmail(Email.Parse("new@example.com"));

        // Assert
        Assert.True(hasChanged);
        Assert.Null(sut.TwoFactorCode);
        Assert.Null(sut.TwoFactorExpiry);
        Assert.Equal(0, sut.VerificationFailedAttempts);
    }

    /// <summary>
    /// Tests that saving the profile with an unchanged address keeps a pending code usable.
    /// </summary>
    [Fact]
    public void ChangePrimaryEmail_Should_KeepPendingTwoFactorCode_When_EmailIsSame()
    {
        // Arrange
        User sut = new() { Email = Email.Parse("same@example.com"), TwoFactorCode = "HASH" };

        // Act
        bool hasChanged = sut.ChangePrimaryEmail(Email.Parse("same@example.com"));

        // Assert
        Assert.False(hasChanged);
        Assert.Equal("HASH", sut.TwoFactorCode);
    }

    /// <summary>
    /// Tests that <see cref="User.ReplacePasswordHash"/> replaces the stored hash and increases the version, so everything
    /// that is based on the old password is not valid any more.
    /// </summary>
    [Fact]
    public void ReplacePasswordHash_Should_UpdatePasswordHash()
    {
        // Arrange
        User sut = new() { PasswordHash = "old-hash", PasswordVersion = 3 };

        // Act
        sut.ReplacePasswordHash("new-hash");

        // Assert
        Assert.Equal(("new-hash", 4), (sut.PasswordHash, sut.PasswordVersion));
    }

    /// <summary>
    /// Tests that <see cref="User.ReplacePasswordHash"/> throws a <see cref="DomainValidationException"/>
    /// when the new hash is null, empty, or whitespace.
    /// </summary>
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void ReplacePasswordHash_Should_ThrowDomainValidationException_WhenHashIsNullOrWhitespace(string? invalidHash)
    {
        // Arrange
        User sut = User.Create("N", Email.Parse("a@b.c"), "hash");

        // Act & Assert
        var ex = Assert.Throws<DomainValidationException>(() => sut.ReplacePasswordHash(invalidHash!));
        Assert.Contains("Password hash cannot be empty", ex.Message);
    }

    /// <summary>
    /// A link for a new password proves access to the address it was sent to. After another address or another password,
    /// it must not work any more.
    /// </summary>
    [Theory]
    [InlineData("other@example.com", false)]
    [InlineData("same@example.com", true)]
    public void ChangePrimaryEmail_Should_DiscardPasswordResetLink_WhenAddressChanges(string address, bool keepsLink)
    {
        // Arrange
        User sut = new()
        {
            Email = Email.Parse("same@example.com"),
            PasswordResetTokenHash = "HASH",
            PasswordResetExpiresAtUtc = new DateTime(2026, 12, 3, 13, 0, 0, DateTimeKind.Utc),
        };

        // Act
        sut.ChangePrimaryEmail(Email.Parse(address));

        // Assert
        Assert.Equal(keepsLink, sut.PasswordResetTokenHash is not null);
        Assert.Equal(keepsLink, sut.PasswordResetExpiresAtUtc is not null);
    }

    [Fact]
    public void ReplacePasswordHash_Should_DiscardPasswordResetLink()
    {
        // Arrange
        User sut = new() { PasswordResetTokenHash = "HASH", PasswordResetExpiresAtUtc = new DateTime(2026, 12, 3, 13, 0, 0, DateTimeKind.Utc) };

        // Act
        sut.ReplacePasswordHash("bcrypt");

        // Assert
        Assert.Null(sut.PasswordResetTokenHash);
        Assert.Null(sut.PasswordResetExpiresAtUtc);
        Assert.Equal(1, sut.PasswordVersion);
    }
    [Fact]
    public void ChangeTimeZone_Should_StoreIanaName()
    {
        User user = User.Create("Erika", Email.Parse("erika@example.com"), "hash");

        user.ChangeTimeZone("America/New_York");

        Assert.Equal("America/New_York", user.TimeZoneId);
    }

    [Theory]
    [InlineData("W. Europe Standard Time")]
    [InlineData("Europe/Atlantis")]
    [InlineData("")]
    public void ChangeTimeZone_Should_Throw_When_TimeZoneIsUnknown(string timeZoneId)
    {
        User user = User.Create("Erika", Email.Parse("erika@example.com"), "hash");

        Assert.Throws<DomainValidationException>(() => user.ChangeTimeZone(timeZoneId));
        Assert.Null(user.TimeZoneId);
    }
}
