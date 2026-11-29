using System.Security.Cryptography;
using System.Text;
using Hermes.Domain.Services;
using Hermes.Domain.ValueObjects;

namespace Hermes.Domain.Entities;

/// <summary>
/// Records one verification mail, so <see cref="VerificationMailLimit"/> can be applied per user and per address.
/// </summary>
/// <remarks>
/// Deliberately not linked to the user: the limit must survive deleting the account. Otherwise, repeatedly registering and
/// deleting an account with someone else's address would send them a mail each time.
/// To keep as little personal data as possible, only a hash of the address is stored, and records are deleted
/// once they no longer count towards the limit.
/// </remarks>
public class VerificationMail
{
    /// <summary>
    /// Private parameterless constructor required by EF Core.
    /// </summary>
    private VerificationMail() { }

    /// <summary>Gets the unique identifier.</summary>
    public long Id { get; private set; }

    /// <summary>Gets the user who triggered the mail. The user may have been deleted since.</summary>
    public UserId UserId { get; private set; }

    /// <summary>Gets the hash of the address the mail was sent to (see <see cref="HashRecipient"/>).</summary>
    public string RecipientHash { get; private set; } = string.Empty;

    /// <summary>Gets when the mail was sent (UTC).</summary>
    public DateTime SentAtUtc { get; private set; }

    /// <summary>
    /// Creates a record for a verification mail.
    /// </summary>
    /// <param name="userId">The user who triggered the mail.</param>
    /// <param name="recipient">The address the mail is sent to. Only its hash is stored.</param>
    /// <param name="sentAtUtc">When the mail is sent (UTC).</param>
    /// <returns>The new record.</returns>
    public static VerificationMail Create(UserId userId, Email recipient, DateTime sentAtUtc) => new()
    {
        UserId = userId,
        RecipientHash = HashRecipient(recipient),
        SentAtUtc = sentAtUtc
    };

    /// <summary>
    /// Returns the value an address is stored and looked up by: its SHA-256 hash as 64 uppercase hex characters.
    /// </summary>
    /// <param name="recipient">The address.</param>
    /// <returns>The hash.</returns>
    public static string HashRecipient(Email recipient) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(recipient.Value)));
}
