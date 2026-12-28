namespace Hermes.Domain.Services;

/// <summary>
/// Limits how often verification mails are sent, so Hermes cannot be used to flood other people's inboxes.
/// Applies separately to each user and to each address.
/// </summary>
public static class VerificationMailLimit
{
    /// <summary>Maximum number of mails within <see cref="Window"/>.</summary>
    public const int MAX_MAILS_PER_WINDOW = 10;

    /// <summary>Minimum time between two mails.</summary>
    public static readonly TimeSpan Cooldown = TimeSpan.FromSeconds(60);

    /// <summary>Sliding period in which at most <see cref="MAX_MAILS_PER_WINDOW"/> mails are sent. Older mails no longer count.</summary>
    public static readonly TimeSpan Window = TimeSpan.FromHours(24);

    /// <summary>
    /// Calculates how long to wait until the next mail may be sent.
    /// </summary>
    /// <param name="sentAtUtc">When previous mails were sent (UTC), in any order. Mails older than <see cref="Window"/> are ignored.</param>
    /// <param name="nowUtc">The current time (UTC).</param>
    /// <returns>The remaining wait time, or <see langword="null"/> if a mail may be sent now.</returns>
    public static TimeSpan? GetWaitTime(IEnumerable<DateTime> sentAtUtc, DateTime nowUtc)
    {
        ArgumentNullException.ThrowIfNull(sentAtUtc);

        List<DateTime> newestFirst = [.. sentAtUtc.Where(sentAt => sentAt > nowUtc - Window).OrderDescending()];
        if (newestFirst.Count == 0)
            return null;

        DateTime allowedAt = newestFirst[0] + Cooldown;
        if (newestFirst.Count >= MAX_MAILS_PER_WINDOW)
        {
            // The limit is free again once this mail is older than the window.
            DateTime windowFreeAt = newestFirst[MAX_MAILS_PER_WINDOW - 1] + Window;
            if (windowFreeAt > allowedAt)
                allowedAt = windowFreeAt;
        }

        return allowedAt > nowUtc ? allowedAt - nowUtc : null;
    }
}
