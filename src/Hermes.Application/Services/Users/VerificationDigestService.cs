using System.Globalization;
using System.Security.Cryptography;
using FluentResults;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

using Hermes.Application.DTOs.Email;
using Hermes.Application.Logging;
using Hermes.Application.Options.External;
using Hermes.Application.Options.Newsletter;
using Hermes.Application.Ports.Inbound;
using Hermes.Domain.Entities;
using Hermes.Domain.ValueObjects;
using Hermes.Application.Ports.Outbound.Persistence;
using Hermes.Application.Ports.Outbound.Notifications;
using Hermes.Application.Ports.Outbound.Security;

namespace Hermes.Application.Services.Users;

public sealed class VerificationDigestService(
    IUserRepository users,
    IEmailProvider emailSender,
    IVerificationHtmlService verificationRenderer,
    IOptions<HermesSiteUrlsOptions> siteUrlsOptions,
    IVerificationCodeHasher codeHasher,
    IOptions<NewsletterOptions> newsletterOptions,
    TimeProvider timeProvider,
    ILogger<VerificationDigestService> logger) : IVerificationDigestService
{
    public const int VERIFICATION_CODE_VALIDITY_MINUTES = 15;

    private const string SettingsEndpointPath = "/user-settings";
    private const string VerificationEmailSubject = "Hermes — Konto-Verifizierung";
    private const int MaxOtpValueExclusive = 1_000_000;

    private readonly IEmailProvider _emailSender = emailSender ?? throw new ArgumentNullException(nameof(emailSender));
    private readonly IVerificationCodeHasher _codeHasher = codeHasher ?? throw new ArgumentNullException(nameof(codeHasher));
    private readonly IOptions<HermesSiteUrlsOptions> _siteUrlsOptions = siteUrlsOptions ?? throw new ArgumentNullException(nameof(siteUrlsOptions));
    private readonly IUserRepository _users = users ?? throw new ArgumentNullException(nameof(users));
    private readonly IVerificationHtmlService _verificationRenderer = verificationRenderer ?? throw new ArgumentNullException(nameof(verificationRenderer));

    public async Task<Result<bool>> SendAsync(UserId userId, CancellationToken cancellationToken = default)
    {
        if (userId.Value <= 0)
            return Result.Fail("User ID must be positive.");

        // The address may have been verified since the job was queued.
        User? user = await _users.GetUserEntityByIdAsync(userId, cancellationToken).ConfigureAwait(false);
        if (user is null || string.IsNullOrWhiteSpace(user.Email.Value) || user.IsEmailVerified)
            return Result.Ok(false);

        // If a job runs again after its mail was sent, e.g. because the worker crashed, it has to send a new code. The old one
        // is unknown, because only its hash is stored. The mail says that only the latest code is valid.
        string code = GenerateNumericVerificationCode();
        DateTime nowUtc = timeProvider.GetUtcNow().UtcDateTime;
        DateTime expiresAt = nowUtc.AddMinutes(VERIFICATION_CODE_VALIDITY_MINUTES);

        VerificationMailReservation reservation = await _users
            .TryReserveVerificationMailAsync(
                userId, user.Email, _codeHasher.Hash(userId, code), expiresAt, nowUtc, cancellationToken)
            .ConfigureAwait(false);
        if (reservation.MailId is not { } mailId)
        {
            // Either the limit is reached, or the address changed after it was loaded (that change queued its own mail).
            if (reservation.RetryAfter is { } retryAfter)
                logger.LogVerificationMailLimitReached(userId.Value, retryAfter);
            return Result.Ok(false);
        }

        try
        {
            await SendMailAsync(user, code, nowUtc, cancellationToken).ConfigureAwait(false);
        }
        catch
        {
            // The mail failed, so it must not count. Otherwise the cooldown would also block the job's retry.
            await _users.ReleaseVerificationMailAsync(mailId, CancellationToken.None).ConfigureAwait(false);
            throw;
        }

        return Result.Ok(true);
    }

    private async Task SendMailAsync(User user, string code, DateTime nowUtc, CancellationToken cancellationToken)
    {
        HermesSiteUrlsOptions site = _siteUrlsOptions.Value;
        VerificationRenderRequest renderRequest = new(
            UserDisplayName: user.Name,
            LocalTime: TimeZoneInfo.ConvertTimeFromUtc(nowUtc, newsletterOptions.Value.GetTimeZone()),
            RecipientEmail: user.Email!.Value.Trim(),
            VerificationCode: code,
            SupportEmail: site.SupportEmail.Trim(),
            SettingsUrl: $"{site.PublicBaseUrl.TrimEnd('/')}{SettingsEndpointPath}");

        string emailBody = await _verificationRenderer
            .RenderVerificationAsync(renderRequest, cancellationToken)
            .ConfigureAwait(false);

        string emailSubject = VerificationEmailSubject;

        await _emailSender
            .SendAsync(
                new EmailMessageDto(
                    new EmailRecipientDto(user.Email!.Value.Trim(), string.IsNullOrWhiteSpace(user.Name) ? null : user.Name),
                    emailSubject,
                    emailBody),
                cancellationToken)
            .ConfigureAwait(false);
    }

    private static string GenerateNumericVerificationCode()
    {
        int randomNumber = RandomNumberGenerator.GetInt32(0, MaxOtpValueExclusive);
        return randomNumber.ToString("D6", CultureInfo.InvariantCulture);
    }
}
