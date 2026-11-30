using Hermes.Domain.Exceptions;
using Hermes.Domain.ValueObjects;
using MimeKit;
using Xunit;

namespace Hermes.UnitTests.Domain.ValueObjects;

/// <summary>
/// Contains unit tests for the <see cref="Email"/> value object,
/// verifying RFC-conformant string parsing, normalization, length boundaries, and implicit conversions.
/// </summary>
public sealed class EmailTests
{
    private const string LABEL_WITH_63_CHARACTERS = "a23456789-123456789-123456789-123456789-123456789-123456789-123";

    /// <summary>
    /// Tests that <see cref="Email.Parse"/> trims whitespace and lowercases the email address.
    /// </summary>
    [Theory]
    [InlineData("test@example.com", "test@example.com")]
    [InlineData(" TEST@EXAMPLE.COM ", "test@example.com")]
    [InlineData("first.last+tag@sub.domain.org", "first.last+tag@sub.domain.org")]
    public void Parse_Should_ReturnEmail_WithTrimmedAndLowercasedValue(string input, string expected)
    {
        // Act
        Email result = Email.Parse(input);

        // Assert
        Assert.Equal(expected, result.Value);
        Assert.Equal(expected, result.ToString());
    }

    /// <summary>
    /// Tests that <see cref="Email.Parse"/> throws an <see cref="ArgumentNullException"/> when input is null.
    /// </summary>
    [Fact]
    public void Parse_Should_ThrowArgumentNullException_WhenInputIsNull()
    {
        // Act & Assert
        Assert.Throws<ArgumentNullException>(() => Email.Parse(null));
    }

    /// <summary>
    /// Tests that <see cref="Email.Parse"/> throws an <see cref="InvalidEmailException"/> when input is empty or whitespace.
    /// </summary>
    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void Parse_Should_ThrowInvalidEmailException_WhenInputIsEmptyOrWhitespace(string input)
    {
        // Act & Assert
        InvalidEmailException ex = Assert.Throws<InvalidEmailException>(() => Email.Parse(input));
        Assert.Contains("E-mail cannot be empty", ex.Message);
    }

    /// <summary>
    /// Tests that an email with exactly 254 characters (the RFC maximum) parses successfully.
    /// </summary>
    [Fact]
    public void Parse_Should_Succeed_WhenInputIsExactlyMaxLength254()
    {
        // Arrange (245 chars + "@test.com" (9 chars) = 254 chars)
        string maxValidEmail = new string('a', 245) + "@test.com";

        // Act
        Email result = Email.Parse(maxValidEmail);

        // Assert
        Assert.Equal(254, result.Value.Length);
    }

    /// <summary>
    /// Tests that <see cref="Email.Parse"/> throws an <see cref="InvalidEmailException"/> when input exceeds 254 characters.
    /// </summary>
    [Fact]
    public void Parse_Should_ThrowInvalidEmailException_WhenInputExceedsMaxLength()
    {
        // Arrange
        string tooLongEmail = new string('a', 246) + "@test.com"; // Length is 255 (246 + 9)

        // Act & Assert
        InvalidEmailException ex = Assert.Throws<InvalidEmailException>(() => Email.Parse(tooLongEmail));
        Assert.Contains("E-mail is too long", ex.Message);
    }

    /// <summary>
    /// Tests that <see cref="Email.Parse"/> throws an <see cref="InvalidEmailException"/> when the format is invalid.
    /// </summary>
    [Theory]
    [InlineData("test.example.com")]  // Missing @
    [InlineData("@example.com")]      // Starts with @
    [InlineData("test@")]             // Ends with @
    [InlineData("test@@example.com")] // Multiple @
    [InlineData("a@b@c.com")]         // Multiple @
    public void Parse_Should_ThrowInvalidEmailException_WhenFormatIsInvalid(string invalidEmail)
    {
        // Act & Assert
        InvalidEmailException ex = Assert.Throws<InvalidEmailException>(() => Email.Parse(invalidEmail));
        Assert.Contains("Invalid e-mail format", ex.Message);
    }

    /// <summary>
    /// Tests addresses that new accounts can use, including international ones (L39). The mail library must not change
    /// them, or their mails would arrive at another address.
    /// </summary>
    [Theory]
    [InlineData("max@example.com")]
    [InlineData("max.mustermann+news@sub.example.com")]
    [InlineData("o'neil_1@example-domain.com")]
    [InlineData("müller@example.com")]
    [InlineData("info@straße.example")]
    [InlineData("max@" + LABEL_WITH_63_CHARACTERS + ".com")]
    [InlineData("max@localhost")]
    public void ParseNew_Should_AcceptAddress_When_MailsArriveThere(string address)
    {
        // Act
        string input = $" {address.ToUpperInvariant()} ";
        bool canBeUsed = Email.CanBeUsed(input);
        Email email = Email.ParseNew(input);

        // Assert
        Assert.True(canBeUsed);
        Assert.Equal(address, email.Value);
        Assert.Equal(address, new MailboxAddress(string.Empty, address).Address);
    }

    /// <summary>
    /// Tests that both spellings of an international domain can be used, because browsers convert it. Mails are sent to
    /// the same address.
    /// </summary>
    [Theory]
    [InlineData("info@müller.example")]
    [InlineData("info@xn--mller-kva.example")]
    public void ParseNew_Should_AcceptBothSpellings_When_DomainIsInternational(string address)
    {
        // Act
        Email email = Email.ParseNew(address);

        // Assert
        Assert.Equal(address, email.Value);
        Assert.Equal("info@xn--mller-kva.example", new MailboxAddress(string.Empty, address).GetAddress(idnEncode: true));
    }

    /// <summary>
    /// Tests addresses that new accounts cannot use (M32). Mails to the first ones are never sent, e.g. because of a typo.
    /// Mails to the others arrive at another address, so somebody could use any number of spellings of the same address.
    /// Accounts that already use such an address still work.
    /// </summary>
    [Theory]
    [InlineData("max muster@example.com")]
    [InlineData("max@example,com")]
    [InlineData("max@example..com")]
    [InlineData("max.@example.com")]
    [InlineData("max@-example.com")]
    [InlineData("max@example-.com")]
    [InlineData("max@exam_ple.com")]
    [InlineData("max@mü_ller.com")]
    [InlineData("max@-müller.com")]
    [InlineData("max@" + LABEL_WITH_63_CHARACTERS + "4.com")]
    [InlineData("max@example.com.")]
    [InlineData("max@example.com (text)")]
    [InlineData("max(text)@example.com")]
    [InlineData("max\r\n@example.com")]
    [InlineData("max <max@example.com>")]
    [InlineData("\"max\"@example.com")]
    [InlineData("max@[127.0.0.1]")]
    [InlineData("max@ｅxample.com")] // wide letter
    [InlineData("max@exam­ple.com")] // invisible character
    [InlineData("max@example。com")] // another kind of dot
    public void ParseNew_Should_RejectAddress_When_MailsDoNotArriveThere(string address)
    {
        // Act
        InvalidEmailException exception = Assert.Throws<InvalidEmailException>(() => Email.ParseNew(address));

        // Assert
        Assert.Equal("Invalid e-mail format.", exception.Message);
        Assert.Equal(address, Email.Parse(address).Value);
    }

    /// <summary>
    /// Tests that a missing address cannot be used.
    /// </summary>
    [Theory]
    [InlineData(null)]
    [InlineData(" ")]
    public void CanBeUsed_Should_ReturnFalse_When_AddressIsMissing(string? address)
    {
        Assert.False(Email.CanBeUsed(address));
    }

    /// <summary>
    /// Tests many random addresses, always the same ones. The mail library must not change or reject any accepted one.
    /// </summary>
    [Fact]
    public void CanBeUsed_Should_OnlyAcceptAddresses_When_MailLibraryDoesNotChangeThem()
    {
        // Arrange
        const string USUAL = "abc012.-_+";
        const string UNUSUAL = "'!#%&*/=?^`{|}~()<>[]\\,;:\"@ \t\r\n\0üß̈­​ｅ。";
        Random random = new(1);

        // Act & Assert
        int accepted = 0;
        for (int i = 0; i < 20_000; i++)
        {
            string address = $"{CreatePart()}@{CreatePart()}{(random.Next(2) == 0 ? ".example" : "")}".Trim();
            if (!Email.CanBeUsed(address))
                continue;

            accepted++;
            Assert.Equal(address, new MailboxAddress(string.Empty, address).Address);
        }

        Assert.InRange(accepted, 1_000, 19_000);

        string CreatePart()
        {
            char[] part = new char[random.Next(1, 8)];
            for (int i = 0; i < part.Length; i++)
                part[i] = random.Next(10) == 0 ? UNUSUAL[random.Next(UNUSUAL.Length)] : USUAL[random.Next(USUAL.Length)];
            return new string(part);
        }
    }

    /// <summary>
    /// Tests implicit conversion operators between <see cref="Email"/> and <see cref="string"/>.
    /// </summary>
    [Fact]
    public void ImplicitConversions_Should_ConvertBetweenEmailAndString()
    {
        // Act
        Email email = "user@hermes.de";
        string emailString = email;

        // Assert
        Assert.Equal("user@hermes.de", email.Value);
        Assert.Equal("user@hermes.de", emailString);
    }
}
