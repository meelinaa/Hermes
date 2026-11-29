using FluentResults;
using Hermes.Application.Errors;
using Hermes.Application.Logging;
using Hermes.Application.Ports.Inbound;
using Hermes.Application.Ports.Outbound.Persistence;
using Hermes.Application.Ports.Outbound.Security;
using Hermes.Domain.ValueObjects;
using Microsoft.Extensions.Logging;

namespace Hermes.Application.Services.Newsletter;

/// <summary>
/// Use case behind the signed unsubscribe link in newsletter mails.
/// The database is only accessed after the signature was validated, so guessing tokens is cheap to reject.
/// </summary>
public sealed class NewsletterUnsubscribeService(
    IUnsubscribeTokenProvider unsubscribeTokens,
    INewsletterSubscriptionStore newsletterSubscriptions,
    ILogger<NewsletterUnsubscribeService> logger) : INewsletterUnsubscribeService
{
    /// <inheritdoc />
    public Result<NewsletterId> CheckToken(string? token) =>
        unsubscribeTokens.TryReadToken(token, out _, out NewsletterId newsletterId)
            ? Result.Ok(newsletterId)
            : Result.Fail(new InvalidUnsubscribeTokenError());

    /// <inheritdoc />
    public async ValueTask<Result<NewsletterId>> UnsubscribeAsync(string? token, CancellationToken cancellationToken = default)
    {
        if (!unsubscribeTokens.TryReadToken(token, out UserId userId, out NewsletterId newsletterId))
            return Result.Fail(new InvalidUnsubscribeTokenError());

        bool wasActive = await newsletterSubscriptions
            .TryDisableNewsAsync(userId, newsletterId, cancellationToken)
            .ConfigureAwait(false);

        logger.LogNewsletterUnsubscribed(userId.Value, newsletterId.Value, wasActive);
        return Result.Ok(newsletterId);
    }
}
