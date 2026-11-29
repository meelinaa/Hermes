using Hermes.Domain.Entities;
using Hermes.Domain.ValueObjects;
using Xunit;

namespace Hermes.UnitTests.Domain.Entities;

/// <summary>
/// Contains unit tests for <see cref="VerificationMail"/>.
/// </summary>
public sealed class VerificationMailTests
{
    /// <summary>
    /// Tests that the record keeps who triggered the mail and when, but only the hash of the address.
    /// </summary>
    [Fact]
    public void Create_Should_StoreOnlyHashOfAddress()
    {
        // Arrange
        DateTime sentAt = new(2026, 12, 1, 12, 0, 0, DateTimeKind.Utc);

        // Act
        VerificationMail mail = VerificationMail.Create(new UserId(7), Email.Parse("pat@example.org"), sentAt);

        // Assert
        Assert.Equal(new UserId(7), mail.UserId);
        Assert.Equal(sentAt, mail.SentAtUtc);
        Assert.Matches("^[0-9A-F]{64}$", mail.RecipientHash);
        Assert.Equal(VerificationMail.HashRecipient(Email.Parse("pat@example.org")), mail.RecipientHash);
    }

    /// <summary>
    /// Tests that different spellings of an address share one limit, but different addresses do not.
    /// </summary>
    [Fact]
    public void HashRecipient_Should_OnlyMatchSameAddress()
    {
        // Act
        string hash = VerificationMail.HashRecipient(Email.Parse("pat@example.org"));

        // Assert
        Assert.Equal(hash, VerificationMail.HashRecipient(Email.Parse("  PAT@Example.ORG ")));
        Assert.NotEqual(hash, VerificationMail.HashRecipient(Email.Parse("pam@example.org")));
        Assert.NotEqual(
            VerificationMail.HashRecipient(Email.Parse("strasse@example.org")),
            VerificationMail.HashRecipient(Email.Parse("straße@example.org")));
    }
}
