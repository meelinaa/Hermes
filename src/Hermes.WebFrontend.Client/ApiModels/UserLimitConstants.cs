namespace Hermes.WebFrontend.Client.ApiModels;

/// <summary>
/// Limits for users mirrored from the API, so the app does not offer values that the API rejects. There is none for
/// passwords, because browsers would cut off a long one that was pasted, without telling the user.
/// </summary>
public static class UserLimitConstants
{
    /// <summary>Maximum number of characters of the name.</summary>
    public const int MAX_NAME_LENGTH = 100;

    /// <summary>Maximum number of characters of the email address.</summary>
    public const int MAX_EMAIL_LENGTH = 255;
}
