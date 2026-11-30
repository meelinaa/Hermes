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
    /// Tests that different spellings of an address share one limit (M32). This includes dots and everything after "+",
    /// which many providers ignore. Different addresses have their own limit.
    /// </summary>
    [Theory]
    [InlineData("  PAT.Smith@Example.ORG ", true)]
    [InlineData("patsmith@example.org", true)]
    [InlineData("pat.smith+1@example.org", true)]
    [InlineData("p.a.t.s.m.i.t.h+1+2@example.org", true)]
    [InlineData("pam.smith@example.org", false)]
    [InlineData("pat.smith1@example.org", false)]
    [InlineData("pat.smith@example.com", false)]
    [InlineData("pat.smith@exampleorg", false)]
    public void HashRecipient_Should_OnlyMatchSameMailbox(string address, bool isSame)
    {
        // Act
        string hash = VerificationMail.HashRecipient(Email.Parse(address));

        // Assert
        Assert.Equal(isSame, hash == VerificationMail.HashRecipient(Email.Parse("pat.smith@example.org")));
    }

    /// <summary>
    /// Tests that both spellings of an international domain share one limit (M32), because it is the same domain. An
    /// invalid domain of an older account must not cause an error.
    /// </summary>
    [Theory]
    [InlineData("pat@müller.example", "pat@xn--mller-kva.example", true)]
    [InlineData("pat@straße.example", "pat@xn--strae-oqa.example", true)]
    [InlineData("pat@müller.example", "pat@muller.example", false)]
    [InlineData("pat@-müller.example", "pat@-müller.example", true)]
    [InlineData("pat@-müller.example", "pat@-möller.example", false)]
    public void HashRecipient_Should_Match_When_DomainIsTheSame(string first, string second, bool isSame)
    {
        // Act
        string firstHash = VerificationMail.HashRecipient(Email.Parse(first));
        string secondHash = VerificationMail.HashRecipient(Email.Parse(second));

        // Assert
        Assert.Equal(isSame, firstHash == secondHash);
    }

    /// <summary>
    /// Tests that similar addresses (L39) do not share a limit.
    /// </summary>
    [Fact]
    public void HashRecipient_Should_Differ_When_AddressesAreSimilar()
    {
        Assert.NotEqual(
            VerificationMail.HashRecipient(Email.Parse("strasse@example.org")),
            VerificationMail.HashRecipient(Email.Parse("straße@example.org")));
    }
}
