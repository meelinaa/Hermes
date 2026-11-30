using System.Net.Mail;

namespace Hermes.WebFrontend.Client.Services.Auth;

/// <summary>
/// Checks addresses right away, so nobody waits for a mail that cannot be sent because of a typo. The API also checks
/// them and is a little stricter.
/// </summary>
public static class EmailRules
{
    /// <summary>The message for an invalid address.</summary>
    public const string ERROR = "Bitte eine gültige E-Mail-Adresse eingeben.";

    /// <summary>
    /// Checks an address. Spaces at the start and end do not matter.
    /// </summary>
    /// <param name="address">The address that the user has entered.</param>
    /// <returns><see langword="true"/> if mails can probably be sent to this address.</returns>
    public static bool IsValid(string address)
    {
        string trimmed = address.Trim();

        // The parser removes names and comments, so it must return exactly the same text.
        return MailAddress.TryCreate(trimmed, out MailAddress? parsed) && parsed.Address == trimmed;
    }
}
