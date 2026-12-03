using System.Buffers.Text;
using System.Globalization;
using System.Security.Cryptography;
using FluentResults;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

using Hermes.Application.DTOs.Email;
using Hermes.Application.Logging;
using Hermes.Application.Observability;
using Hermes.Application.Options.External;
using Hermes.Application.Options.Newsletter;
using Hermes.Application.Ports.Inbound;
using Hermes.Application.Ports.Outbound.Notifications;
using Hermes.Application.Ports.Outbound.Persistence;
using Hermes.Application.Ports.Outbound.Security;
using Hermes.Domain.Entities;
using Hermes.Domain.ValueObjects;
using Hermes.Domain.Services;

namespace Hermes.Application.Services.Users;

/// <summary>
/// Runs in the worker: creates a link for a new password and sends it. The secret in the link only exists in the memory of
/// the worker and in the mail. The database and the job queue never contain it.
/// </summary>
public sealed class PasswordResetDigestService(
    IUserStore users,
    IUserVerificationStore verification,
    IEmailProvider emailSender,
    IPasswordResetRenderer renderer,
    IOptions<HermesSiteUrlsOptions> siteUrlsOptions,
    IPasswordResetTokenHasher tokenHasher,
    IOptions<NewsletterOptions> newsletterOptions,
    TimeProvider timeProvider,
    ILogger<PasswordResetDigestService> logger,
    HermesMetrics? metrics = null) : IPasswordResetDigestService
{
    /// <summary>How long a link works.</summary>
    public const int LINK_VALIDITY_MINUTES = 60;

    /// <summary>The page of the website where the user enters the new password.</summary>
    public const string RESET_PATH = "/reset-password";

    /// <summary>The subject of the mail.</summary>
    public const string SUBJECT = "Hermes — Neues Passwort";

    /// <summary>256 random bits, so the secret cannot be guessed.</summary>
    private const int TOKEN_BYTES = 32;

    /// <inheritdoc />
    public async Task<Result<bool>> SendAsync(UserId userId, CancellationToken cancellationToken = default)
    {
        if (userId.Value <= 0)
            return Result.Fail("User ID must be positive.");

        // The account may have been deleted since the job was queued.
        User? user = await users.GetUserEntityByIdAsync(userId, cancellationToken);
        if (user is null || string.IsNullOrWhiteSpace(user.Email.Value))
            return Result.Ok(false);

        // Like verification codes: if the job runs again after its mail was sent, it sends a new link, and only the newest
        // one works.
        string token = Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(TOKEN_BYTES));
        DateTime nowUtc = timeProvider.GetUtcNow().UtcDateTime;
        VerificationMailReservation reservation = await verification.TryReservePasswordResetMailAsync(
            userId, user.Email, tokenHasher.Hash(userId, token), nowUtc.AddMinutes(LINK_VALIDITY_MINUTES), nowUtc, cancellationToken);
        if (reservation.MailId is not { } mailId)
        {
            if (reservation.RetryAfter is { } retryAfter)
            {
                logger.LogPasswordResetMailLimitReached(userId.Value, retryAfter);
                Metrics.RecordMail(HermesMetrics.PASSWORD_RESET_MAIL, HermesMetrics.LIMITED);
            }

            return Result.Ok(false);
        }

        try
        {
            await SendMailAsync(user, token, nowUtc, cancellationToken);
        }
        catch
        {
            // The mail failed, so it must not count. Otherwise the cooldown would also block the job's retry.
            Metrics.RecordMail(HermesMetrics.PASSWORD_RESET_MAIL, HermesMetrics.FAILED);
            await verification.ReleaseVerificationMailAsync(mailId, CancellationToken.None);
            throw;
        }

        Metrics.RecordMail(HermesMetrics.PASSWORD_RESET_MAIL, HermesMetrics.SENT);
        return Result.Ok(true);
    }

    private HermesMetrics Metrics { get; } = metrics ?? HermesMetrics.Shared;

    /// <summary>
    /// Returns the link for the mail. The user and the secret are behind "#", so browsers never send them to a server: they
    /// appear in no log and in no Referer header.
    /// </summary>
    /// <param name="publicBaseUrl">The public address of the website.</param>
    /// <param name="userId">The user.</param>
    /// <param name="token">The secret.</param>
    /// <returns>The link.</returns>
    public static string BuildResetUrl(string publicBaseUrl, UserId userId, string token) =>
        string.Create(CultureInfo.InvariantCulture, $"{publicBaseUrl.TrimEnd('/')}{RESET_PATH}#user={userId.Value}&token={token}");

    private async Task SendMailAsync(User user, string token, DateTime nowUtc, CancellationToken cancellationToken)
    {
        HermesSiteUrlsOptions site = siteUrlsOptions.Value;
        string recipient = user.Email.Value.Trim();
        EmailBodyDto body = renderer.Render(new PasswordResetRenderRequest(
            LocalTime: TimeZoneInfo.ConvertTimeFromUtc(nowUtc, UserTimeZone.Resolve(user.TimeZoneId, newsletterOptions.Value.GetTimeZone())),
            RecipientEmail: recipient,
            ResetUrl: BuildResetUrl(site.PublicBaseUrl, user.Id, token),
            ValidMinutes: LINK_VALIDITY_MINUTES,
            SupportEmail: site.SupportEmail.Trim()));

        // The address may belong to somebody else, so the recipient has no name (M31).
        await emailSender.SendAsync(new EmailMessageDto(new EmailRecipientDto(recipient), SUBJECT, body), cancellationToken);
    }
}
