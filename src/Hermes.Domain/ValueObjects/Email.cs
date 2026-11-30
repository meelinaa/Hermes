using System.Globalization;
using System.Net.Mail;
using System.Text;
using Hermes.Domain.Exceptions;

namespace Hermes.Domain.ValueObjects;

/// <summary>
/// Strongly typed domain value object representing a validated, normalized (lowercase, trimmed) email address.
/// Guards against null/empty default struct state and invalid email structures.
/// </summary>
public readonly record struct Email
{
    /// <summary>The maximum number of characters. Longer addresses cannot receive mails (RFC 5321).</summary>
    public const int MAX_LENGTH = 254;

    private const int MAX_DOMAIN_LABEL_LENGTH = 63;

    private static readonly IdnMapping _idn = new();

    private readonly string? _value;

    /// <summary>
    /// Gets the normalized string value of the email address, or an empty string if in uninitialized default state.
    /// </summary>
    public string Value => _value ?? string.Empty;

    /// <summary>
    /// Gets a value indicating whether the email instance is uninitialized or empty.
    /// </summary>
    public bool IsEmpty => string.IsNullOrEmpty(_value);

    /// <summary>
    /// Private constructor enforcing instantiation exclusively through <see cref="Parse"/>.
    /// </summary>
    /// <param name="value">The normalized email string.</param>
    private Email(string value) => _value = value;

    /// <summary>
    /// Parses, trims, normalizes, and validates an input string into a valid <see cref="Email"/> value object. This is
    /// also for addresses that are already in use. Use <see cref="ParseNew"/> for new ones.
    /// </summary>
    /// <param name="input">The raw email string to parse.</param>
    /// <returns>A validated <see cref="Email"/> instance in lowercase.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="input"/> is null.</exception>
    /// <exception cref="InvalidEmailException">Thrown when <paramref name="input"/> is empty, exceeds <see cref="MAX_LENGTH"/>, or is malformed.</exception>
    public static Email Parse(string? input)
    {
        ArgumentNullException.ThrowIfNull(input);
        string trimmed = input.Trim();
        if (trimmed.Length == 0)
            throw new InvalidEmailException("E-mail cannot be empty.");

        string v = trimmed.ToLowerInvariant();
        if (v.Length > MAX_LENGTH)
            throw new InvalidEmailException("E-mail is too long.");

        int at = v.IndexOf('@');
        if (at <= 0 || at == v.Length - 1 || v.AsSpan(at + 1).IndexOf('@') >= 0)
            throw new InvalidEmailException("Invalid e-mail format.");

        return new Email(v);
    }

    /// <summary>
    /// Parses the address of a new account, or the new address of an existing one (see <see cref="CanBeUsed"/>).
    /// </summary>
    /// <param name="input">The address.</param>
    /// <returns>The address in lowercase.</returns>
    /// <exception cref="ArgumentNullException">The address is null.</exception>
    /// <exception cref="InvalidEmailException">The address is empty, too long, or cannot be used.</exception>
    public static Email ParseNew(string? input)
    {
        Email email = Parse(input);
        return CanBeUsed(email.Value) ? email : throw new InvalidEmailException("Invalid e-mail format.");
    }

    /// <summary>
    /// Checks whether mails can be sent to an address and arrive at exactly this address. For example, mails to
    /// "max@example.com (text)" and "max@example.com." arrive at "max@example.com". With such spellings, somebody could
    /// have any number of accounts with the same address and bypass its limits. Letters of all languages are allowed.
    /// </summary>
    /// <param name="input">The address. Spaces at the start and end, and capital letters, do not matter.</param>
    /// <returns><see langword="true"/> if users can choose this address.</returns>
    public static bool CanBeUsed(string? input)
    {
        string address = input?.Trim().ToLowerInvariant() ?? string.Empty;

        // The parser removes names and comments, so it must return exactly the same text. It allows quotation marks
        // ("max"@example.com is the same as max@example.com) and a dot at the end of both parts.
        return MailAddress.TryCreate(address, out MailAddress? parsed)
            && parsed.Address == address
            && !address.Contains('"')
            && !parsed.User.EndsWith('.')
            && IsDomain(parsed.Host);
    }

    /// <summary>
    /// Returns the spelling of a domain without international characters, e.g. "xn--mller-kva.example" for
    /// "müller.example". Both are the same domain.
    /// </summary>
    /// <param name="domain">The domain.</param>
    /// <returns>
    /// The domain, or <see langword="null"/> if it is invalid. This includes characters that are replaced or removed when
    /// a mail is sent, e.g. wide letters or invisible characters.
    /// </returns>
    internal static string? ToAsciiDomain(string domain)
    {
        if (Ascii.IsValid(domain))
            return domain;

        try
        {
            string ascii = _idn.GetAscii(domain);
            return _idn.GetUnicode(ascii) == domain ? ascii : null;
        }
        catch (ArgumentException)
        {
            return null;
        }
    }

    /// <summary>
    /// Checks a domain. IP addresses in brackets are not domains.
    /// </summary>
    private static bool IsDomain(string host) =>
        ToAsciiDomain(host) is { } domain
        && domain.Split('.').All(label =>
            label.Length is > 0 and <= MAX_DOMAIN_LABEL_LENGTH
            && !label.StartsWith('-')
            && !label.EndsWith('-')
            && label.All(character => char.IsAsciiLetterOrDigit(character) || character == '-'));

    /// <summary>Implicit conversion from Email value object to its underlying string value.</summary>
    public static implicit operator string(Email email) => email.Value;

    /// <summary>Implicit conversion from a string to an Email value object via <see cref="Parse"/>.</summary>
    public static implicit operator Email(string value) => Parse(value);

    /// <inheritdoc />
    public override string ToString() => Value;
}
