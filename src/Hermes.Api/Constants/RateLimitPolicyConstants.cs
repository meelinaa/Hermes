namespace Hermes.Api.Constants;

/// <summary>
/// Names of the rate limits. <see cref="RateLimits"/> contains how many requests each one allows.
/// </summary>
public static class RateLimitPolicyConstants
{
    /// <summary>Signing in.</summary>
    public const string AUTH_LOGIN = "AuthLoginPolicy";

    /// <summary>Creating an account.</summary>
    public const string AUTH_REGISTER = "AuthRegisterPolicy";

    /// <summary>Getting a new access token.</summary>
    public const string AUTH_REFRESH = "AuthRefreshPolicy";

    /// <summary>Checking a code from a mail or from an authenticator app.</summary>
    public const string VERIFY_CODE = "VerifyCodePolicy";

    /// <summary>Requesting another verification mail.</summary>
    public const string VERIFY_MAIL = "VerifyMailPolicy";

    /// <summary>Requesting a mail for a new password.</summary>
    public const string PASSWORD_RESET_MAIL = "PasswordResetMailPolicy";

    /// <summary>Setting a new password with the link from the mail.</summary>
    public const string PASSWORD_RESET = "PasswordResetPolicy";

    /// <summary>Changes that need the current password.</summary>
    public const string PASSWORD_CHECK = "PasswordCheckPolicy";

    /// <summary>Changes to the user's own data that need no password.</summary>
    public const string SENSITIVE_WRITE = "SensitiveWritePolicy";

    /// <summary>Searching for news.</summary>
    public const string NEWS_PREVIEW = "NewsPreviewPolicy";

    /// <summary>All pages of the Hangfire dashboard.</summary>
    public const string HANGFIRE_DASHBOARD = "HangfireDashboardPolicy";
}
