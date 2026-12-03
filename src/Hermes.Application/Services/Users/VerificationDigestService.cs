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
using Hermes.Domain.Entities;
using Hermes.Domain.ValueObjects;
using Hermes.Application.Ports.Outbound.Persistence;
using Hermes.Application.Ports.Outbound.Notifications;
using Hermes.Application.Ports.Outbound.Security;
using Hermes.Domain.Services;

namespace Hermes.Application.Services.Users;

public sealed class VerificationDigestService(
    IUserStore users,
    IUserVerificationStore verification,
    IEmailProvider emailSender,
    IVerificationRenderer verificationRenderer,
    IOptions<HermesSiteUrlsOptions> siteUrlsOptions,
    IVerificationCodeHasher codeHasher,
    IOptions<NewsletterOptions> newsletterOptions,
    TimeProvider timeProvider,
    ILogger<VerificationDigestService> logger,
    HermesMetrics? metrics = null) : IVerificationDigestService
{
    public const int VERIFICATION_CODE_VALIDITY_MINUTES = 15;

    private const string SettingsEndpointPath = "/user-settings";
    private const string VerificationEmailSubject = "Hermes — Konto-Verifizierung";
    private const int MaxOtpValueExclusive = 1_000_000;

    private readonly IEmailProvider _emailSender = emailSender ?? throw new ArgumentNullException(nameof(emailSender));
    private readonly IVerificationCodeHasher _codeHasher = codeHasher ?? throw new ArgumentNullException(nameof(codeHasher));
    private readonly IOptions<HermesSiteUrlsOptions> _siteUrlsOptions = siteUrlsOptions ?? throw new ArgumentNullException(nameof(siteUrlsOptions));
    private readonly IUserStore _users = users ?? throw new ArgumentNullException(nameof(users));
    private readonly IUserVerificationStore _verification = verification ?? throw new ArgumentNullException(nameof(verification));
    private readonly IVerificationRenderer _verificationRenderer = verificationRenderer ?? throw new ArgumentNullException(nameof(verificationRenderer));

    public async Task<Result<bool>> SendAsync(UserId userId, CancellationToken cancellationToken = default)
    {
        if (userId.Value <= 0)
            return Result.Fail("User ID must be positive.");

        // The address may have been verified since the job was queued.
        User? user = await _users.GetUserEntityByIdAsync(userId, cancellationToken);
        if (user is null || string.IsNullOrWhiteSpace(user.Email.Value) || user.IsEmailVerified)
            return Result.Ok(false);

        // If a job runs again after its mail was sent, e.g. because the worker crashed, it has to send a new code. The old one
        // is unknown, because only its hash is stored. The mail says that only the latest code is valid.
        string code = GenerateNumericVerificationCode();
        DateTime nowUtc = timeProvider.GetUtcNow().UtcDateTime;
        DateTime expiresAt = nowUtc.AddMinutes(VERIFICATION_CODE_VALIDITY_MINUTES);

        VerificationMailReservation reservation = await _verification
            .TryReserveVerificationMailAsync(
                userId, user.Email, _codeHasher.Hash(userId, code), expiresAt, nowUtc, cancellationToken);
        if (reservation.MailId is not { } mailId)
        {
            // Either the limit is reached, or the address changed after it was loaded (that change queued its own mail).
            if (reservation.RetryAfter is { } retryAfter)
            {
                logger.LogVerificationMailLimitReached(userId.Value, retryAfter);
                Metrics.RecordMail(HermesMetrics.VERIFICATION_MAIL, HermesMetrics.LIMITED);
            }

            return Result.Ok(false);
        }

        try
        {
            await SendMailAsync(user, code, nowUtc, cancellationToken);
        }
        catch
        {
            // The mail failed, so it must not count. Otherwise the cooldown would also block the job's retry.
            Metrics.RecordMail(HermesMetrics.VERIFICATION_MAIL, HermesMetrics.FAILED);
            await _verification.ReleaseVerificationMailAsync(mailId, CancellationToken.None);
            throw;
        }

        Metrics.RecordMail(HermesMetrics.VERIFICATION_MAIL, HermesMetrics.SENT);
        return Result.Ok(true);
    }

    private HermesMetrics Metrics { get; } = metrics ?? HermesMetrics.Shared;

    private async Task SendMailAsync(User user, string code, DateTime nowUtc, CancellationToken cancellationToken)
    {
        HermesSiteUrlsOptions site = _siteUrlsOptions.Value;
        VerificationRenderRequest renderRequest = new(
            LocalTime: TimeZoneInfo.ConvertTimeFromUtc(nowUtc, UserTimeZone.Resolve(user.TimeZoneId, newsletterOptions.Value.GetTimeZone())),
            RecipientEmail: user.Email!.Value.Trim(),
            VerificationCode: code,
            SupportEmail: site.SupportEmail.Trim(),
            SettingsUrl: $"{site.PublicBaseUrl.TrimEnd('/')}{SettingsEndpointPath}");

        EmailBodyDto emailBody = _verificationRenderer.Render(renderRequest);

        string emailSubject = VerificationEmailSubject;

        // The address may belong to somebody else, so the recipient has no name either (M31).
        await _emailSender
            .SendAsync(
                new EmailMessageDto(
                    new EmailRecipientDto(user.Email!.Value.Trim()),
                    emailSubject,
                    emailBody),
                cancellationToken);
    }

    private static string GenerateNumericVerificationCode()
    {
        int randomNumber = RandomNumberGenerator.GetInt32(0, MaxOtpValueExclusive);
        return randomNumber.ToString("D6", CultureInfo.InvariantCulture);
    }
}
