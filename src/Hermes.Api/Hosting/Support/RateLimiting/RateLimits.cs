namespace Hermes.Api.Hosting.Support.RateLimiting;

/// <summary>
/// How many requests each rate limit allows.
/// </summary>
internal static class RateLimits
{
    /// <summary>Requests per minute and IP address for each policy.</summary>
    public static readonly IReadOnlyDictionary<string, int> PermitsPerMinute = new Dictionary<string, int>
    {
        [RateLimitPolicyConstants.AUTH_LOGIN] = 8,
        [RateLimitPolicyConstants.AUTH_REGISTER] = 10,
        [RateLimitPolicyConstants.AUTH_REFRESH] = 30,
        [RateLimitPolicyConstants.VERIFY_CODE] = 10,
        [RateLimitPolicyConstants.VERIFY_MAIL] = 8,

        // The worker also limits the mails per account and address. This only slows down sending many requests.
        [RateLimitPolicyConstants.PASSWORD_RESET_MAIL] = 5,
        [RateLimitPolicyConstants.PASSWORD_RESET] = 10,

        // As strict as signing in. Otherwise, somebody could guess the password faster with an open session.
        [RateLimitPolicyConstants.PASSWORD_CHECK] = 8,
        [RateLimitPolicyConstants.SENSITIVE_WRITE] = 120,
        [RateLimitPolicyConstants.NEWS_PREVIEW] = 30,

        // Also limits attempts to guess the password. It is generous, because the open dashboard asks for new numbers
        // every two seconds.
        [RateLimitPolicyConstants.HANGFIRE_DASHBOARD] = 120,
    };
}
